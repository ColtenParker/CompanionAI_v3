using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.Planners;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public class TankPlan : BasePlan
    {
        protected override string RoleName => "Tank";

        private static readonly List<AbilityData> _sharedTauntAbilities = new List<AbilityData>(8);
        private static readonly List<BaseUnitEntity> _sharedCandidates = new List<BaseUnitEntity>(16);

        public override TurnPlan CreatePlan(Situation situation, TurnState turnState)
        {
            ResetPlannedBuffTracking();

            var actions = new List<PlannedAction>();
            float remainingAP = situation.CurrentAP;
            float remainingMP = situation.CurrentMP;

            var budget = CreateAPBudget(situation, remainingAP);
            if (budget.PostMoveReserved > 0 || budget.TurnEndingReserved > 0)
            {
                Log.Planning.Info($"[Tank] {budget}");
            }

            TurnStrategy strategy = EvaluateOrReuseStrategy(situation, turnState, ref budget, "Tank", Settings.AIRole.Tank);

            var earlyReturn = ExecuteCommonEarlyPhases(actions, situation, ref remainingAP);
            if (earlyReturn != null) return earlyReturn;

            if (situation.WeaponRotationAvailable
                && (!situation.HasHittableEnemies || ShouldSwitchForEffectiveness(situation))
                && ShouldSwitchFirst(situation))
            {
                var switchActions = PlanWeaponSetRotationAttack(situation, ref remainingAP);
                if (switchActions.Count > 0)
                {
                    actions.AddRange(switchActions);
                    Log.Planning.Info($"[Tank] Phase 1.55: Switch-First — switching weapon for better effectiveness");
                    return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "Tank weapon switch-first", situation);
                }
            }

            HashSet<string> _;
            bool usedWarpRelay = ExecuteFamiliarSupportPhase(
                actions, situation, turnState, ref remainingAP,
                supportMode: false, out _);

            var approachStance = PlanApproachStance(situation, preferOffensive: false);
            if (approachStance != null) actions.Add(approachStance);

            // Phase 1.9: abilities with drawbacks, each weighed by its own rule
            actions.AddRange(Planners.DrawbackAbilityPlanner.Plan(situation, ref remainingAP));

            // Heroic Act (party Momentum 175+): the game unlocks it rarely, so take it when it is there.
            var heroicAction = PlanHeroicAct(situation, ref remainingAP);
            if (heroicAction != null) actions.Add(heroicAction);

            float defenseNeed = GetConfidenceDefenseNeed();  // 0.3 ~ 1.5
            bool needDefense = defenseNeed > 1.0f;

            bool tankNeedsMovement = situation.NeedsReposition ||
                (!situation.HasHittableEnemies && situation.HasLivingEnemies && situation.CanMove);

            if (!situation.HasPerformedFirstAction && needDefense)
            {
                var defenseAction = PlanDefensiveStanceWithReservation(situation, ref remainingAP, budget.EffectiveReserved, tankNeedsMovement);
                if (defenseAction != null)
                {
                    actions.Add(defenseAction);
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 2: Defense stance (defenseNeed={defenseNeed:F2} > 1.0)");
                }
            }
            else if (!needDefense && !situation.HasPerformedFirstAction)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 2: Skipping defense stance (defenseNeed={defenseNeed:F2} <= 1.0)");
            }

            if (!situation.HasBuffedThisTurn && !situation.HasPerformedFirstAction)
            {
                var buffAction = PlanBuffWithReservation(situation, ref remainingAP, budget.EffectiveReserved);
                if (buffAction != null)
                {
                    actions.Add(buffAction);
                }
            }

            PlanFreeAttackBuffs(actions, situation);

            float attackReserve = HideAttackAP(situation, ref remainingAP, budget.PostMoveReserved);
            if (remainingAP >= 1f)
            {
                var allyBuffAction = PlanAllyBuff(situation, ref remainingAP);
                if (allyBuffAction != null)
                {
                    actions.Add(allyBuffAction);
                    Log.Planning.Info($"[Tank] Phase 3.5: Ally buff planned - {allyBuffAction.Ability?.Name} -> {(allyBuffAction.Target?.Entity as BaseUnitEntity)?.CharacterName ?? "unknown"}");
                }
            }

            remainingAP += attackReserve;

            _sharedTauntAbilities.Clear();
            for (int i = 0; i < situation.AvailableBuffs.Count; i++)
            {
                var a = situation.AvailableBuffs[i];
                if (AbilityDatabase.IsTaunt(a))
                    _sharedTauntAbilities.Add(a);
            }
            var tauntAbilities = _sharedTauntAbilities;

            if (tauntAbilities.Count > 0 && situation.HasLivingEnemies)
            {
                var tauntOptions = TauntScorer.EvaluateAllTauntOptions(
                    situation, tauntAbilities, remainingMP);

                var bestOption = tauntOptions.Count > 0 ? tauntOptions[0] : null;

                if (situation.IsExtraTurn && bestOption != null && bestOption.RequiresMove)
                {
                    Log.Planning.Info($"[Tank] SmartTaunt: Skip best option - extra turn + requires move (AP={situation.CurrentAP:F1}, MP={situation.CurrentMP:F1})");
                    bestOption = null;
                    for (int i = 0; i < tauntOptions.Count; i++)
                    {
                        var alt = tauntOptions[i];
                        if (alt != null && !alt.RequiresMove)
                        {
                            bestOption = alt;
                            Log.Planning.Info($"[Tank] SmartTaunt: Falling back to no-move option {alt.Ability.Name}");
                            break;
                        }
                    }
                }

                if (TauntScorer.IsTauntWorthwhile(bestOption))
                {
                    var primaryTauntTarget = situation.NearestEnemy;
                    bool canReserveTaunt = true;

                    if (primaryTauntTarget != null)
                    {
                        if (TeamBlackboard.Instance.IsTauntReserved(primaryTauntTarget))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] SmartTaunt: Skip - {primaryTauntTarget.CharacterName} already reserved for taunt");
                            canReserveTaunt = false;
                        }
                    }

                    if (canReserveTaunt)
                    {
                        Log.Planning.Info($"[Tank] SmartTaunt: {bestOption.Ability.Name} " +
                            $"(enemies={bestOption.EnemiesAffected}, targetingAllies={bestOption.EnemiesTargetingAllies}, " +
                            $"requiresMove={bestOption.RequiresMove}, score={bestOption.Score:F0})");

                        // The move only makes sense with the taunt: neither without the AP or a safe spot
                        float apCost = CombatAPI.GetAbilityAPCost(bestOption.Ability);
                        bool canTaunt = apCost <= remainingAP;

                        if (canTaunt && bestOption.RequiresMove)
                        {
                            if (!situation.NeedsAoEEvacuation &&
                                CombatAPI.IsPositionInHazardZone(bestOption.Position, situation.Unit))
                            {
                                canTaunt = false;
                                Log.Planning.Info($"[Tank] SmartTaunt: Taunt position REJECTED — in hazard zone");
                            }
                            else
                            {
                                var moveAction = PlannedAction.Move(bestOption.Position, "Move for smart taunt");
                                actions.Add(moveAction);
                                remainingMP -= bestOption.MoveCost;
                                Log.Planning.Info($"[Tank] SmartTaunt: Moving to taunt position (cost={bestOption.MoveCost:F1} MP)");
                            }
                        }

                        if (canTaunt)
                        {
                            remainingAP -= apCost;

                            PlannedAction tauntAction;
                            if (bestOption.IsAllyTargetTaunt && bestOption.TargetAlly != null)
                            {
                                tauntAction = PlannedAction.Buff(bestOption.Ability, bestOption.TargetAlly,
                                    $"AllyTaunt - protecting {bestOption.TargetAlly.CharacterName} from {bestOption.EnemiesAffected} enemies", apCost);
                                Log.Planning.Info($"[Tank] AllyTaunt: {bestOption.Ability.Name} -> {bestOption.TargetAlly.CharacterName}");
                            }
                            else if (CombatAPI.IsPointTargetAbility(bestOption.Ability))
                            {
                                tauntAction = PlannedAction.PositionalBuff(
                                    bestOption.Ability, bestOption.TargetPoint,
                                    $"AOE Taunt - {bestOption.EnemiesAffected} enemies ({bestOption.EnemiesTargetingAllies} targeting allies)", apCost);
                            }
                            else
                            {
                                var singleTauntTarget = (bestOption.AffectedEnemies != null && bestOption.AffectedEnemies.Count > 0)
                                    ? bestOption.AffectedEnemies[0]
                                    : primaryTauntTarget;

                                if (singleTauntTarget != null)
                                {
                                    tauntAction = PlannedAction.Buff(bestOption.Ability, singleTauntTarget,
                                        $"Taunt -> {singleTauntTarget.CharacterName} (protecting {bestOption.EnemiesTargetingAllies} allies)", apCost);
                                }
                                else
                                {
                                    Log.Planning.Warn($"[Tank] SmartTaunt: single-target taunt {bestOption.Ability.Name} — no enemy target found, skipping");
                                    tauntAction = null;
                                }
                            }

                            if (tauntAction != null)
                            {
                                tauntAction.ReservedTarget = primaryTauntTarget;
                                if (primaryTauntTarget != null)
                                    TeamBlackboard.Instance.ReserveTaunt(primaryTauntTarget);
                                actions.Add(tauntAction);
                            }
                        }
                    }
                }
                else if (situation.EnemiesTargetingAllies > 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] SmartTaunt: {situation.EnemiesTargetingAllies} enemies targeting allies, but no worthwhile taunt option");
                }
            }

            // Markers, positional buffs and stratagems must leave AP for the attack
            attackReserve = HideAttackAP(situation, ref remainingAP, budget.PostMoveReserved);

            if (situation.AvailableMarkers.Count > 0 && situation.HasHittableEnemies)
            {
                var markerTarget = TargetScorer.SelectBestEnemy(situation.HittableEnemies, situation, Settings.AIRole.Tank)
                    ?? situation.NearestEnemy;

                var threateningEnemy = CollectionHelper.MaxByWhere(
                    situation.Enemies,
                    e => e != null && situation.HittableEnemies.Contains(e) &&
                         TeamBlackboard.Instance.CountAlliesTargeting(e) > 0,
                    e => (float)TeamBlackboard.Instance.CountAlliesTargeting(e));
                if (threateningEnemy != null)
                    markerTarget = threateningEnemy;

                if (markerTarget != null)
                {
                    var markerAction = PlanMarker(situation, markerTarget, ref remainingAP);
                    if (markerAction != null)
                    {
                        actions.Add(markerAction);
                    }
                }
            }

            var usedPositionalBuffs = new HashSet<string>();
            ExecutePositionalBuffPhase(actions, situation, ref remainingAP, usedPositionalBuffs);

            // Phase 4.7: Stratagem
            var stratagemAction = PlanStratagem(situation, ref remainingAP);
            if (stratagemAction != null)
            {
                actions.Add(stratagemAction);
            }

            remainingAP += attackReserve;

            bool didPlanAttack = false;
            var attackContext = new AttackPhaseContext();
            if (CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
                attackContext.HasPendingMove = true;
            var plannedTargetIds = new HashSet<string>();
            var plannedAbilityGuids = new HashSet<string>();

            var selfAoEAction = PlanSelfTargetedAoE(situation, ref remainingAP);
            if (selfAoEAction != null)
            {
                actions.Add(selfAoEAction);
                didPlanAttack = true;
                ExcludePlannedAbilityGuid(selfAoEAction, situation, plannedAbilityGuids);
                Log.Planning.Info($"[Tank] Phase 4.8a: Self-Targeted AOE planned");
            }

            if (!didPlanAttack && remainingAP >= 1f)
            {
                var meleeAoEAction = PlanMeleeAoE(situation, ref remainingAP);
                if (meleeAoEAction != null)
                {
                    actions.Add(meleeAoEAction);
                    didPlanAttack = true;
                    ExcludePlannedAbilityGuid(meleeAoEAction, situation, plannedAbilityGuids);
                    Log.Planning.Info($"[Tank] Phase 4.8b: Melee AOE planned");
                }
            }

            if (!didPlanAttack && situation.HasLivingEnemies && situation.HasAoEAttacks)
            {
                bool useAoEOptimization = situation.CharacterSettings?.UseAoEOptimization ?? true;
                int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
                bool hasAoEOpportunity = false;

                if (strategy?.ShouldPrioritizeAoE == true)
                {
                    hasAoEOpportunity = true;
                    Log.Planning.Info($"[Tank] Phase 4.8c: Strategy recommends AoE — bypassing cluster check");
                }
                else if (useAoEOptimization)
                {
                    foreach (var aoEAbility in situation.AvailableAoEAttacks)
                    {
                        float aoERadius = CombatAPI.GetAoERadius(aoEAbility);
                        if (aoERadius <= 0) aoERadius = 5f;
                        var clusters = ClusterDetector.FindClusters(situation.Enemies, aoERadius);
                        if (CollectionHelper.Any(clusters, c => c.Count >= minEnemies))
                        {
                            hasAoEOpportunity = true;
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 4.8c: Cluster found for {aoEAbility.Name} (category={CombatAPI.GetAttackCategory(aoEAbility)})");
                            break;
                        }
                    }
                }
                else
                {
                    int nearbyEnemies = CollectionHelper.CountWhere(situation.Enemies, e =>
                        e != null && e.IsConscious &&
                        CombatCache.GetDistanceInTiles(situation.Unit, e) <= 6f);
                    hasAoEOpportunity = nearbyEnemies >= minEnemies;
                }

                if (hasAoEOpportunity)
                {
                    var aoE = PlanAoEAttack(situation, ref remainingAP);
                    if (aoE != null)
                    {
                        actions.Add(aoE);
                        didPlanAttack = true;
                        ExcludePlannedAbilityGuid(aoE, situation, plannedAbilityGuids);
                        Log.Planning.Info($"[Tank] Phase 4.8c: Point-target AOE planned");
                    }

                    if (!didPlanAttack)
                    {
                        var unitAoE = PlanUnitTargetedAoE(situation, ref remainingAP);
                        if (unitAoE != null)
                        {
                            actions.Add(unitAoE);
                            didPlanAttack = true;
                            ExcludePlannedAbilityGuid(unitAoE, situation, plannedAbilityGuids);
                            Log.Planning.Info($"[Tank] Phase 4.8c: Unit-targeted AOE planned");
                        }
                    }
                }
            }

            if (!didPlanAttack && remainingAP >= 1f && remainingMP > 0 && situation.HasAoEAttacks
                && !CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
            {
                var (aoEMoveAction, aoEAttackAction) = PlanAoEWithReposition(
                    situation, ref remainingAP, ref remainingMP);
                if (aoEMoveAction != null && aoEAttackAction != null)
                {
                    actions.Add(aoEMoveAction);
                    actions.Add(aoEAttackAction);
                    didPlanAttack = true;
                    ExcludePlannedAbilityGuid(aoEAttackAction, situation, plannedAbilityGuids);

                    var moveDest = aoEMoveAction.MoveDestination ?? aoEMoveAction.Target?.Point;
                    if (moveDest.HasValue)
                        RecalculateHittableFromDestination(situation, moveDest.Value);

                    Log.Planning.Info($"[Tank] Phase 4.8c.5: AoE reposition planned");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // TacticalOptionEvaluator
            // ══════════════════════════════════════════════════════════════
            TacticalEvaluation tacticalEval = EvaluateTacticalOptions(situation);
            if (tacticalEval != null && tacticalEval.WasEvaluated)
            {
                bool shouldMoveBeforeAttack;
                bool shouldDeferRetreat;
                var tacticalMoveAction = ApplyTacticalStrategy(tacticalEval, situation,
                    out shouldMoveBeforeAttack, out shouldDeferRetreat);

                if (tacticalMoveAction != null)
                {
                    if (tacticalEval.ChosenStrategy == TacticalStrategy.MoveToAttack)
                    {
                        PlannedAction gcPreMove;
                        var gcAction = EvaluateGapCloserAsAttack(
                            situation, ref remainingAP, ref remainingMP, out gcPreMove);

                        if (gcAction != null)
                        {
                            if (gcPreMove != null) actions.Add(gcPreMove);
                            actions.Add(gcAction);
                            didPlanAttack = true;
                            Log.Planning.Info($"[Tank] Phase 4.9: GapCloser replaces MoveToAttack{(gcPreMove != null ? " (walk+jump)" : "")}");
                            var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                            if (landingPos.HasValue)
                                RecalculateHittableFromDestination(situation, landingPos.Value);
                        }
                        else
                        {
                            actions.Add(tacticalMoveAction);
                        attackContext.HasPendingMove = true;
                            Log.Planning.Info($"[Tank] Phase 4.9: Tactical pre-attack move");
                        }
                    }
                    else
                    {
                        actions.Add(tacticalMoveAction);
                        attackContext.HasPendingMove = true;
                        Log.Planning.Info($"[Tank] Phase 4.9: Tactical pre-attack move");
                    }
                }
                else if (!situation.HasHittableEnemies)
                {
                    PlannedAction gcPreMove;
                    var gcAction = EvaluateGapCloserAsAttack(
                        situation, ref remainingAP, ref remainingMP, out gcPreMove);

                    if (gcAction != null)
                    {
                        if (gcPreMove != null) actions.Add(gcPreMove);
                        actions.Add(gcAction);
                        didPlanAttack = true;
                        Log.Planning.Info($"[Tank] Phase 4.9: GapCloser as last resort{(gcPreMove != null ? " (walk+jump)" : "")}");
                        var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                        if (landingPos.HasValue)
                            RecalculateHittableFromDestination(situation, landingPos.Value);
                    }
                }
            }

            int attacksPlanned = 0;

            while (budget.CanAfford(0, remainingAP) && situation.HasHittableEnemies && attacksPlanned < MAX_ATTACKS_PER_PLAN)
            {
                _sharedCandidates.Clear();
                for (int i = 0; i < situation.HittableEnemies.Count; i++)
                {
                    var e = situation.HittableEnemies[i];
                    if (e != null && !plannedTargetIds.Contains(e.UniqueId))
                        _sharedCandidates.Add(e);
                }
                var candidates = _sharedCandidates;
                var bestTarget = TargetScorer.SelectBestEnemy(candidates, situation, Settings.AIRole.Tank)
                    ?? situation.NearestEnemy;

                var threateningEnemy = CollectionHelper.MaxByWhere(
                    situation.Enemies,
                    e => e != null && situation.HittableEnemies.Contains(e) &&
                         !plannedTargetIds.Contains(e.UniqueId) &&
                         TeamBlackboard.Instance.CountAlliesTargeting(e) > 0,
                    e => (float)TeamBlackboard.Instance.CountAlliesTargeting(e));

                if (threateningEnemy != null)
                {
                    bestTarget = threateningEnemy;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 5: Priority target {threateningEnemy.CharacterName} (threatening allies)");
                }

                var attackAction = PlanAttack(situation, ref remainingAP, attackContext,
                    preferTarget: bestTarget, excludeTargetIds: plannedTargetIds,
                    excludeAbilityGuids: plannedAbilityGuids);
                if (attackAction == null) break;

                actions.Add(attackAction);
                didPlanAttack = true;
                attacksPlanned++;

                if (attackAction.Ability != null)
                {
                    remainingMP -= CombatAPI.GetAbilityMPCost(attackAction.Ability);
                    if (remainingMP < 0) remainingMP = 0;
                }

                var pushRecovery = TryPlanPushRecoveryGapCloser(situation, attackAction, ref remainingAP, ref remainingMP, budget);
                if (pushRecovery != null)
                    actions.Add(pushRecovery);

                var targetEntity = attackAction.Target?.Entity as BaseUnitEntity;
                if (targetEntity != null)
                {
                    if (situation.HittableEnemies.Count > 1)
                    {
                        plannedTargetIds.Add(targetEntity.UniqueId);
                    }
                    else
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 4: Allow re-attack on {targetEntity.CharacterName} (only 1 hittable enemy)");
                    }
                }

                if (attackAction.Ability != null && situation.HittableEnemies.Count > 1)
                {
                    var guid = attackAction.Ability.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid))
                        plannedAbilityGuids.Add(guid);
                }
            }


            HandleHittableMismatch(situation, didPlanAttack, attackContext);

            PlanZeroAPAttacks(actions, situation, plannedAbilityGuids);

            // Phase 6: PostFirstAction
            if (situation.HasPerformedFirstAction || didPlanAttack)
            {
                var postAction = PlanPostAction(situation, ref remainingAP, didPlanAttack);
                if (postAction != null)
                {
                    actions.Add(postAction);

                    float expectedMP = AbilityDatabase.GetExpectedMPRecovery(postAction.Ability);
                    if (expectedMP > 0)
                    {
                        remainingMP += expectedMP;
                        Log.Planning.Info($"[Tank] Phase 6: {postAction.Ability.Name} will restore ~{expectedMP:F0} MP (predicted MP={remainingMP:F1})");
                    }
                }
            }

            ExecuteFallbackBuffsPhase(actions, situation, ref remainingAP, didPlanAttack, tacticalEval,
                tryAllyBuffFirst: true, includeFallbackDebuff: false);


            if (!didPlanAttack && situation.NeedsReposition && situation.MPBuffAbility != null)
            {
                var mpBuff = PlanMPBuffBeforeMove(situation, ref remainingAP, ref remainingMP);
                if (mpBuff != null)
                    actions.Add(mpBuff);
            }

            bool hasMoveInPlan = CollectionHelper.Any(actions, a => a.Type == ActionType.Move ||
                (a.Type == ActionType.Attack && a.Ability != null && AbilityDatabase.IsGapCloser(a.Ability)));
            bool canMove = situation.CanMove || remainingMP > 0;
            bool hasGapClosers = !situation.PrefersRanged &&
                situation.AvailableAttacks.Any(a => AbilityDatabase.IsGapCloser(a));

            float meleeEngageDistance = 3f;
            bool shouldEngageMelee = !situation.PrefersRanged &&
                                      situation.HasLivingEnemies &&
                                      situation.NearestEnemyDistance > meleeEngageDistance;

            //   offset = avgAllyDistToEnemy - myDistToEnemy
            bool shouldAdvanceToFrontline = false;
            if (situation.HasLivingEnemies && situation.AvgAllyDistanceToNearestEnemy > 0f)
            {
                float forwardOffset = situation.GetForwardOffsetFromAllies(situation.Unit.Position);
                if (forwardOffset < -5f)
                {
                    shouldAdvanceToFrontline = true;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 8: Behind party avg ({forwardOffset:F1}m offset) - should advance");
                }
            }

            bool noAttackNoApproach = situation.PrefersRanged && situation.AvailableAttacks.Count == 0;
            bool needsMovement = ((situation.NeedsReposition || (!didPlanAttack && situation.HasLivingEnemies)) && !noAttackNoApproach) ||
                                 shouldAdvanceToFrontline ||
                                 shouldEngageMelee;

            if (!hasMoveInPlan && needsMovement && ((canMove && remainingMP > 0) || hasGapClosers))
            {
                Log.Planning.Info($"[Tank] Phase 8: Trying move (attack={didPlanAttack}, MP={remainingMP:F1}, " +
                    $"engageMelee={shouldEngageMelee}, advanceFrontline={shouldAdvanceToFrontline}, dist={situation.NearestEnemyDistance:F1}m)");
                bool forceMove = (!didPlanAttack && attackContext.ShouldForceMove) ||
                                 shouldAdvanceToFrontline ||
                                 shouldEngageMelee;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 8: {attackContext}, forceMove={forceMove}");
                bool bypassCanMoveCheck = !situation.CanMove && remainingMP > 0;
                var moveOrGapCloser = PlanMoveOrGapCloser(situation, ref remainingAP, forceMove, bypassCanMoveCheck, remainingMP, attackContext);
                if (moveOrGapCloser != null)
                {
                    actions.Add(moveOrGapCloser);
                    hasMoveInPlan = true;

                    if (budget.PostMoveReserved > 0 && situation.NearestEnemy != null
                        && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
                    {
                        UnityEngine.Vector3? moveDestination = moveOrGapCloser.MoveDestination ?? moveOrGapCloser.Target?.Point;
                        var postMoveAttack = PlanPostMoveAttack(situation, situation.NearestEnemy, ref remainingAP, moveDestination);
                        if (postMoveAttack != null)
                        {
                            actions.Add(postMoveAttack);
                            Log.Planning.Info($"[Tank] Added post-move attack (from destination={moveDestination.HasValue})");
                        }
                    }
                }
            }

            if (!hasMoveInPlan && remainingMP > 0 && situation.CanMove && situation.PrefersRanged)
            {
                bool needsSafeRetreat = false;
                string retreatReason = "";

                if (situation.NearestEnemy != null && situation.NearestEnemyDistanceTiles < situation.MinSafeDistance * 1.2f)
                {
                    needsSafeRetreat = true;
                    retreatReason = $"enemy too close ({situation.NearestEnemyDistanceTiles:F1}t)";
                }

                if (situation.AvgAllyDistanceToNearestEnemy > 0f)
                {
                    float forwardOffset = situation.GetForwardOffsetFromAllies(situation.Unit.Position);
                    if (forwardOffset > 3f)
                    {
                        needsSafeRetreat = true;
                        retreatReason = $"ahead of party ({forwardOffset:F1}m forward)";
                    }
                }

                if (needsSafeRetreat)
                {
                    var safeRetreatAction = PlanPostActionSafeRetreat(situation);
                    if (safeRetreatAction != null)
                    {
                        actions.Add(safeRetreatAction);
                        hasMoveInPlan = true;
                        Log.Planning.Info($"[Tank] Phase 8.5: Post-action safe retreat: {retreatReason}");
                    }
                }
            }

            if (!hasMoveInPlan && noAttackNoApproach && remainingMP > 0 && situation.HasLivingEnemies)
            {
                var tacticalRepos = PlanTacticalReposition(situation, remainingMP);
                if (tacticalRepos != null)
                {
                    actions.Add(tacticalRepos);
                    hasMoveInPlan = true;
                    Log.Planning.Info($"[Tank] Phase 8.7: Tactical reposition (all attacks on cooldown, MP={remainingMP:F1})");
                }
            }

            // Post-attack phase
            if ((situation.HasAttackedThisTurn || didPlanAttack) && remainingAP >= 1f)
            {
                var postAttackActions = PlanPostAttackActions(situation, ref remainingAP, skipMove: hasMoveInPlan);
                actions.AddRange(postAttackActions);
            }

            var oppHealActions = PlanOpportunisticAllyHeal(situation, ref remainingAP, remainingMP);
            if (oppHealActions != null)
            {
                actions.AddRange(oppHealActions);
                remainingMP = 0;
                Log.Planning.Info($"[Tank] Phase 7.0: Opportunistic ally heal");
            }

            if (tankNeedsMovement && !situation.HasPerformedFirstAction && remainingAP >= 1f)
            {
                var deferredDefense = PlanDefensiveStanceWithReservation(situation, ref remainingAP, budget.EffectiveReserved, movementStillNeeded: false);
                if (deferredDefense != null)
                {
                    actions.Add(deferredDefense);
                    Log.Planning.Info($"[Tank] Phase 8.9: Deferred ClearMP defensive stance - {deferredDefense.Ability?.Name}");
                }
            }

            if (remainingAP >= 1f)
            {
                var finalAction = PlanFinalAPUtilization(situation, ref remainingAP);
                if (finalAction != null)
                {
                    actions.Add(finalAction);
                    Log.Planning.Info($"[Tank] Phase 9: Final AP utilization - {finalAction.Ability?.Name}");
                }
            }

            int removedAttacks = ValidateAndRemoveUnreachableAttacks(actions, situation, ref didPlanAttack, ref remainingAP);

            if (removedAttacks > 0 && !didPlanAttack)
            {
                bool hasRecoveryMove = CollectionHelper.Any(actions, a => a.Type == ActionType.Move);
                if (!hasRecoveryMove && situation.HasLivingEnemies && remainingMP > 0)
                {
                    Log.Planning.Info($"[Tank] ★ Post-validation recovery: attempting movement (AP={remainingAP:F1}, MP={remainingMP:F1})");
                    var recoveryCtx = new AttackPhaseContext { RangeWasIssue = true };
                    bool bypassCanMoveCheck = !situation.CanMove && remainingMP > 0;
                    var recoveryMove = PlanMoveOrGapCloser(situation, ref remainingAP, true, bypassCanMoveCheck, remainingMP, recoveryCtx);
                    if (recoveryMove != null)
                    {
                        actions.Add(recoveryMove);
                        Log.Planning.Info($"[Tank] ★ Post-validation recovery: movement planned");
                    }
                }
            }

            var turnEndAction = PlanTurnEndingAbility(situation, ref remainingAP, actions);
            if (turnEndAction != null)
            {
                actions.Add(turnEndAction);
            }

            if (actions.Count == 0)
            {
                actions.Add(PlannedAction.EndTurn("Tank holding position"));
            }

            var priority = DeterminePriority(actions, situation);
            var reasoning = $"Tank: {DetermineReasoning(actions, situation)}";

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Plan complete: AP={remainingAP:F1}, MP={remainingMP:F1} (started with {situation.CurrentMP:F1})");

            return CreatePlanWithSnapshot(actions, priority, reasoning, situation);
        }

        #region Tank-Specific Methods

        private PlannedAction PlanDefensiveStanceWithReservation(Situation situation, ref float remainingAP, float reservedAP, bool movementStillNeeded)
        {
            var target = new TargetWrapper(situation.Unit);

            foreach (var ability in situation.AvailableBuffs)
            {
                var info = AbilityDatabase.GetInfo(ability);
                if (info == null) continue;
                if (info.Timing != AbilityTiming.PreCombatBuff) continue;

                if (!AbilityDatabase.IsDefensiveStance(ability))
                    continue;

                string abilityGuid = ability?.Blueprint?.AssetGuid?.ToString() ?? ability?.Name ?? "";
                if (_plannedBuffGuids.Contains(abilityGuid)) continue;

                if (movementStillNeeded && CombatAPI.AbilityClearsMPAfterUse(ability, situation.Unit))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] Phase 2: Deferred {ability.Name} (ClearMP, movement needed)");
                    continue;
                }

                float cost = CombatAPI.GetAbilityAPCost(ability);

                bool isEssential = IsEssentialBuff(ability, situation);
                if (!CanAffordBuffWithReservation(cost, remainingAP, reservedAP, isEssential))
                    continue;

                if (AllyStateCache.HasBuff(situation.Unit, ability)) continue;

                string factReason;
                if (!CombatAPI.MeetsCasterFactRequirements(ability, out factReason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Tank] DefensiveStance skipped - {factReason}");
                    continue;
                }

                string reason;
                if (CombatAPI.CanUseAbilityOn(ability, target, out reason))
                {
                    remainingAP -= cost;
                    _plannedBuffGuids.Add(abilityGuid);
                    Log.Planning.Info($"[Tank] Defensive stance: {ability.Name}");
                    return PlannedAction.Buff(ability, situation.Unit, "Defensive stance priority", cost);
                }
            }

            return null;
        }


        #endregion
    }
}
