using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using Kingmaker.Pathfinding;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.Planners;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public class SupportPlan : BasePlan
    {
        protected override string RoleName => "Support";

        public override TurnPlan CreatePlan(Situation situation, TurnState turnState)
        {
            ResetPlannedBuffTracking();

            var actions = new List<PlannedAction>();
            float remainingAP = situation.CurrentAP;
            float remainingMP = situation.CurrentMP;

            var budget = CreateAPBudget(situation, remainingAP);
            if (budget.PostMoveReserved > 0 || budget.TurnEndingReserved > 0)
            {
                Log.Planning.Info($"[Support] {budget}");
            }

            TurnStrategy strategy = EvaluateOrReuseStrategy(situation, turnState, ref budget, "Support", Settings.AIRole.Support);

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
                    Log.Planning.Info($"[Support] Phase 1.55: Switch-First — switching weapon for better effectiveness");
                    return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "Support weapon switch-first", situation);
                }
            }

            HashSet<string> usedKeystoneAbilityGuids;
            bool usedWarpRelay = ExecuteFamiliarSupportPhase(
                actions, situation, turnState, ref remainingAP,
                supportMode: true, out usedKeystoneAbilityGuids);


            var approachStance = PlanApproachStance(situation, preferOffensive: false);
            if (approachStance != null) actions.Add(approachStance);

            // Phase 1.9: abilities with drawbacks, each weighed by its own rule
            actions.AddRange(Planners.DrawbackAbilityPlanner.Plan(situation, ref remainingAP));

            // Heroic Act (party Momentum 175+): the game unlocks it rarely, so take it when it is there.
            var heroicAction = PlanHeroicAct(situation, ref remainingAP);
            if (heroicAction != null) actions.Add(heroicAction);

            float defenseNeed = GetConfidenceDefenseNeed();  // 0.3 ~ 1.5
            int userHealSetting = Math.Max(situation.CharacterSettings?.HealAtHPPercent ?? 50, (int)SC.SupportMinHealAtHPPercent);
            float confidenceModifier = (defenseNeed - 1.0f) * 30f;
            float healThreshold = Math.Max(20f, Math.Min(80f, userHealSetting + confidenceModifier));

            if (situation.FamiliarType == PetType.ServoskullSwarm)
            {
                var vitalitySignal = PlanFamiliarVitalitySignal(situation, ref remainingAP);
                if (vitalitySignal != null)
                {
                    actions.Add(vitalitySignal);
                    Log.Planning.Info($"[Support] Phase 2: Vitality Signal (AoE heal) planned");
                }
            }

            var woundedAlly = TeamBlackboard.Instance.GetMostWoundedAlly();
            if (woundedAlly == null || CombatCache.GetHPPercent(woundedAlly) >= 80f)
            {
                woundedAlly = FindWoundedAlly(situation, healThreshold);
            }
            if (woundedAlly != null)
            {
                var allyHealAction = HealPlanner.PlanAllyHeal(situation, woundedAlly, ref remainingAP, RoleName);
                if (allyHealAction != null)
                {
                    actions.Add(allyHealAction);
                }
                else if (remainingMP > 0)
                {
                    var moveHealActions = HealPlanner.PlanMoveToHeal(situation, woundedAlly, ref remainingAP, remainingMP, RoleName);
                    if (moveHealActions != null)
                    {
                        actions.AddRange(moveHealActions);
                        remainingMP = 0;
                    }
                }
            }

            var woundedAlliesForAoe = situation.Allies
                .Where(a => a != null && a.IsConscious)
                .Where(a => CombatCache.GetHPPercent(a) < healThreshold)
                .ToList();

            if (woundedAlliesForAoe.Count >= 2)
            {
                var aoeHealAction = PlanAoEHeal(situation, ref remainingAP);
                if (aoeHealAction != null)
                {
                    actions.Add(aoeHealAction);
                }
            }

            // Phase 2.9: Navigator opening (Point of Curiosity → Lidless Stare) before buffs spend its AP.
            // A step-in move waits until the buffs below are planned: they are cast from here, where allies
            // are still in range, with the Stare's AP held back; the replan after the move casts the Stare.
            List<PlannedAction> navigatorStepIn = null;
            float navigatorReserveAP = 0f;
            if (!CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
            {
                var opening = Planners.NavigatorComboPlanner.PlanOpening(situation, turnState, ref remainingAP, out float stepInReserve);
                if (opening != null && stepInReserve > 0f)
                {
                    navigatorStepIn = opening;
                    navigatorReserveAP = stepInReserve;
                    remainingAP -= navigatorReserveAP;
                }
                else if (opening != null)
                {
                    actions.AddRange(opening);
                    return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "Support Navigator opening", situation);
                }
            }

            // Buffs, markers and stratagems may only spend what an attack leaves over (the step-in holds its own AP)
            float attackReserve = navigatorStepIn == null
                ? HideAttackAP(situation, ref remainingAP, budget.PostMoveReserved) : 0f;

            if (!situation.HasBuffedThisTurn && !situation.HasPerformedFirstAction)
            {
                var selfBuffAction = PlanBuffWithReservation(situation, ref remainingAP,
                    attackReserve > 0f ? budget.EffectiveReserved - budget.PostMoveReserved : budget.EffectiveReserved);
                if (selfBuffAction != null)
                {
                    actions.Add(selfBuffAction);
                }
            }

            var keystoneOnlyGuids = new HashSet<string>(usedKeystoneAbilityGuids);
            var plannedTurnGrantTargets = new HashSet<string>();
            var plannedBuffTargetPairs = new HashSet<string>();
            var plannedAbilityUseCounts = new Dictionary<string, int>();
            PlanAllyBuffs(actions, situation, ref remainingAP, keystoneOnlyGuids, plannedTurnGrantTargets, plannedBuffTargetPairs, plannedAbilityUseCounts);

            int nearbyAllies = situation.Allies.Count(a =>
                a != null && a.IsConscious &&
                CombatCache.GetDistanceInTiles(situation.Unit, a) <= 6f);

            if (nearbyAllies >= 2)
            {
                var aoeBuffAction = PlanAoEBuff(situation, ref remainingAP);
                if (aoeBuffAction != null)
                {
                    actions.Add(aoeBuffAction);
                }
            }

            var usedPositionalBuffs = new HashSet<string>();
            ExecutePositionalBuffPhase(actions, situation, ref remainingAP, usedPositionalBuffs);

            // Phase 4.6: Stratagem
            var stratagemAction = PlanStratagem(situation, ref remainingAP);
            if (stratagemAction != null)
            {
                actions.Add(stratagemAction);
            }

            if (situation.AvailableMarkers.Count > 0 && situation.BestTarget != null)
            {
                var markerAction = PlanMarker(situation, situation.BestTarget, ref remainingAP);
                if (markerAction != null)
                {
                    actions.Add(markerAction);
                }
            }

            PlanFreeAttackBuffs(actions, situation);

            if (navigatorStepIn != null)
            {
                remainingAP += navigatorReserveAP;
                actions.AddRange(navigatorStepIn);
                return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "Support: buffs, then step in for Lidless Stare", situation);
            }

            if (situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                var debuffAction = PlanDebuff(situation, situation.NearestEnemy, ref remainingAP);
                if (debuffAction != null)
                {
                    actions.Add(debuffAction);
                }
            }

            remainingAP += attackReserve;

            bool didPlanAttack = false;
            var attackContext = new AttackPhaseContext();
            if (CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
                attackContext.HasPendingMove = true;
            var plannedTargetIds = new HashSet<string>();
            var plannedAbilityGuids = new HashSet<string>();
            if (situation.HasLivingEnemies && situation.HasAoEAttacks)
            {
                bool useAoEOptimization = situation.CharacterSettings?.UseAoEOptimization ?? true;
                int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
                bool hasAoEOpportunity = false;

                if (strategy?.ShouldPrioritizeAoE == true)
                {
                    hasAoEOpportunity = true;
                    Log.Planning.Info($"[Support] Phase 5.5: Strategy recommends AoE — bypassing cluster check");
                }
                else if (useAoEOptimization)
                {
                    foreach (var aoEAbility in situation.AvailableAoEAttacks)
                    {
                        float aoERadius = CombatAPI.GetAoERadius(aoEAbility);
                        if (aoERadius <= 0) aoERadius = 5f;
                        var clusters = ClusterDetector.FindClusters(situation.Enemies, aoERadius);
                        if (clusters.Any(c => c.Count >= minEnemies))
                        {
                            hasAoEOpportunity = true;
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Phase 5.5: Cluster found for {aoEAbility.Name} (category={CombatAPI.GetAttackCategory(aoEAbility)})");
                            break;
                        }
                    }
                }
                else
                {
                    int nearbyEnemies = situation.Enemies.Count(e =>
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
                        Log.Planning.Info($"[Support] Phase 5.5: Point-target AOE planned");
                    }

                    if (!didPlanAttack)
                    {
                        var unitAoE = PlanUnitTargetedAoE(situation, ref remainingAP);
                        if (unitAoE != null)
                        {
                            actions.Add(unitAoE);
                            didPlanAttack = true;
                            ExcludePlannedAbilityGuid(unitAoE, situation, plannedAbilityGuids);
                            Log.Planning.Info($"[Support] Phase 5.5b: Unit-targeted AOE planned");
                        }
                    }
                }
            }

            if (!didPlanAttack && remainingAP >= 1f && remainingMP > 0 && situation.HasAoEAttacks
                && !actions.Any(a => a.Type == ActionType.Move))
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

                    Log.Planning.Info($"[Support] Phase 5.5.5: AoE reposition planned");
                }
            }

            if (!actions.Any(a => a.Type == ActionType.Move))
            {
                var clearMPRetreat = PlanPreemptiveRetreatForClearMPAbility(situation, remainingAP, ref remainingMP);
                if (clearMPRetreat != null)
                {
                    actions.Add(clearMPRetreat);
                    Log.Planning.Info($"[Support] Phase 5.8: Preemptive retreat before ClearMP ability");

                    var retreatDest = clearMPRetreat.MoveDestination ?? clearMPRetreat.Target?.Point;
                    if (retreatDest.HasValue)
                    {
                        RecalculateHittableFromDestination(situation, retreatDest.Value);
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool alreadyMoved = actions.Any(a => a.Type == ActionType.Move);
            TacticalEvaluation tacticalEval = null;
            // Nothing to move for when no attack is affordable, or after a move that already brought a target in reach
            if (!alreadyMoved && TacticalOptionEvaluator.CanAffordAttack(situation, remainingAP)
                && !(situation.HasMovedThisTurn && situation.HasHittableEnemies))
            {
                tacticalEval = EvaluateTacticalOptions(situation);
                if (tacticalEval != null && tacticalEval.WasEvaluated)
                {
                    bool shouldMoveBeforeAttack;
                    bool shouldDeferRetreat;
                    var tacticalMoveAction = ApplyTacticalStrategy(tacticalEval, situation,
                        out shouldMoveBeforeAttack, out shouldDeferRetreat);

                    if (tacticalMoveAction != null)
                    {
                        // Attacks here are checked from the current tile, so plan them after the move,
                        // before fallback buffs can spend their AP
                        tacticalMoveAction.ReplanAfter = true;
                        actions.Add(tacticalMoveAction);
                        Log.Planning.Info($"[Support] Phase 5.9: Tactical pre-attack move");
                        return CreatePlanWithSnapshot(actions, TurnPriority.MoveAndAttack, "Support: move, then attack", situation);
                    }
                }
            }

            int attacksPlanned = 0;

            while (budget.CanAfford(0, remainingAP) && situation.HasHittableEnemies && attacksPlanned < MAX_ATTACKS_PER_PLAN)
            {
                var attackAction = PlanSafeRangedAttackFallback(situation, ref remainingAP, ref remainingMP,
                    excludeTargetIds: plannedTargetIds, excludeAbilityGuids: plannedAbilityGuids);
                if (attackAction == null) break;

                actions.Add(attackAction);
                didPlanAttack = true;
                attacksPlanned++;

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
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Phase 6: Allow re-attack on {targetEntity.CharacterName} (only 1 hittable enemy)");
                    }
                }

                if (attackAction.Ability != null && situation.HittableEnemies.Count > 1)
                {
                    var guid = attackAction.Ability.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid))
                        plannedAbilityGuids.Add(guid);
                }
            }


            if (!didPlanAttack)
            {
                var probeTarget = situation.BestTarget ?? situation.HittableEnemies?.FirstOrDefault();
                if (probeTarget != null)
                {
                    SelectBestAttack(situation, probeTarget, null, attackContext);
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] AttackContext probe: {attackContext}");
                }
            }

            HandleHittableMismatch(situation, didPlanAttack, attackContext);

            PlanZeroAPAttacks(actions, situation, plannedAbilityGuids);

            // Phase 7: PostFirstAction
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
                        Log.Planning.Info($"[Support] Phase 7: {postAction.Ability.Name} will restore ~{expectedMP:F0} MP (predicted MP={remainingMP:F1})");
                    }
                }
            }

            ExecuteFallbackBuffsPhase(actions, situation, ref remainingAP, didPlanAttack, tacticalEval,
                tryAllyBuffFirst: false, includeFallbackDebuff: false);

            var oppHealActions = PlanOpportunisticAllyHeal(situation, ref remainingAP, remainingMP);
            if (oppHealActions != null)
            {
                actions.AddRange(oppHealActions);
                remainingMP = 0;
                Log.Planning.Info($"[Support] Phase 7.6: Opportunistic ally heal (2nd chance)");
            }


            bool alreadyHasMoveAction = actions.Any(a => a.Type == ActionType.Move);

            if (remainingMP <= 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Skip safe retreat - no remaining MP after planned abilities");
            }

            if (!alreadyHasMoveAction && remainingMP > 0 && situation.CanMove && situation.PrefersRanged)
            {
                bool needsRetreat = false;
                string retreatReason = "";

                if (situation.NearestEnemy != null && situation.NearestEnemyDistanceTiles < situation.MinSafeDistance * 1.2f)
                {
                    needsRetreat = true;
                    retreatReason = $"enemy too close ({situation.NearestEnemyDistanceTiles:F1}t)";
                }

                if (situation.AvgAllyDistanceToNearestEnemy > 0f)
                {
                    float forwardOffset = situation.GetForwardOffsetFromAllies(situation.Unit.Position);
                    if (forwardOffset > 3f)
                    {
                        needsRetreat = true;
                        retreatReason = $"ahead of party ({forwardOffset:F1}m forward)";
                    }
                }

                if (needsRetreat)
                {
                    var safeRetreatAction = PlanPostActionSafeRetreat(situation);
                    if (safeRetreatAction != null)
                    {
                        actions.Add(safeRetreatAction);
                        alreadyHasMoveAction = true;
                        Log.Planning.Info($"[Support] Post-action safe retreat: {retreatReason}");
                    }
                }
            }

            if (!didPlanAttack && situation.NeedsReposition && situation.MPBuffAbility != null)
            {
                var mpBuff = PlanMPBuffBeforeMove(situation, ref remainingAP, ref remainingMP);
                if (mpBuff != null)
                    actions.Add(mpBuff);
            }

            bool hasMoveInPlan = actions.Any(a => a.Type == ActionType.Move ||
                (a.Type == ActionType.Attack && a.Ability != null && AbilityDatabase.IsGapCloser(a.Ability)));
            bool noAttackNoApproach = situation.PrefersRanged &&
                (situation.AvailableAttacks.Count == 0 || !situation.HasHittableEnemies);
            bool needsMovement = (situation.NeedsReposition || (!didPlanAttack && situation.HasLivingEnemies)) && !noAttackNoApproach;
            bool canMove = situation.CanMove || remainingMP > 0;
            bool hasGapClosers = !situation.PrefersRanged &&
                situation.AvailableAttacks.Any(a => AbilityDatabase.IsGapCloser(a));

            bool needsMoveToAlly = false;
            if (!hasMoveInPlan && canMove && remainingMP > 0 && situation.HasFamiliar &&
                (situation.FamiliarType == PetType.ServoskullSwarm || situation.FamiliarType == PetType.Raven))
            {
                float distToFamiliar = UnityEngine.Vector3.Distance(
                    situation.Unit.Position, situation.FamiliarPosition);
                if (distToFamiliar > 15f)
                {
                    needsMoveToAlly = true;
                    Log.Planning.Info($"[Support] Phase 9: Too far from familiar ({distToFamiliar:F1}m > 15m), moving toward allies");
                }
            }

            if (needsMoveToAlly && remainingMP > 0)
            {
                var moveToAlly = PlanMoveTowardAllies(situation, remainingMP);
                if (moveToAlly != null)
                {
                    actions.Add(moveToAlly);
                    hasMoveInPlan = true;
                    Log.Planning.Info($"[Support] Phase 9: Moving toward allies for buff range");
                }
            }
            else if (!situation.IsExtraTurn && !hasMoveInPlan && needsMovement && ((canMove && remainingMP > 0) || hasGapClosers))
            {
                Log.Planning.Info($"[Support] Phase 9: Trying move (attack planned={didPlanAttack}, predictedMP={remainingMP:F1})");
                bool forceMove = !didPlanAttack && attackContext.ShouldForceMove;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Phase 9: {attackContext}, forceMove={forceMove}");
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
                            Log.Planning.Info($"[Support] Added post-move attack (from destination={moveDestination.HasValue})");
                        }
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
                    Log.Planning.Info($"[Support] Phase 8.7: Tactical reposition (all attacks on cooldown, MP={remainingMP:F1})");
                }
            }

            // Post-attack phase
            if ((situation.HasAttackedThisTurn || didPlanAttack) && remainingAP >= 1f)
            {
                var postAttackActions = PlanPostAttackActions(situation, ref remainingAP, skipMove: hasMoveInPlan);
                actions.AddRange(postAttackActions);
            }

            // No attack came of the AP held back for one: give it to the party after all
            if (attackReserve > 0f && !didPlanAttack && remainingAP >= 1f
                && !CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
            {
                PlanAllyBuffs(actions, situation, ref remainingAP, keystoneOnlyGuids, plannedTurnGrantTargets, plannedBuffTargetPairs, plannedAbilityUseCounts);
            }

            if (remainingAP >= 1f)
            {
                var finalAction = PlanFinalAPUtilization(situation, ref remainingAP);
                if (finalAction != null)
                {
                    actions.Add(finalAction);
                    Log.Planning.Info($"[Support] Phase 10: Final AP utilization - {finalAction.Ability?.Name}");
                }
            }

            int removedAttacks = ValidateAndRemoveUnreachableAttacks(actions, situation, ref didPlanAttack, ref remainingAP);

            if (removedAttacks > 0 && !didPlanAttack)
            {
                bool hasRecoveryMove = actions.Any(a => a.Type == ActionType.Move);
                if (!hasRecoveryMove && situation.HasLivingEnemies && remainingMP > 0)
                {
                    Log.Planning.Info($"[Support] ★ Post-validation recovery: attempting movement (AP={remainingAP:F1}, MP={remainingMP:F1})");
                    var recoveryCtx = new AttackPhaseContext { RangeWasIssue = true };
                    bool bypassCanMoveCheck = !situation.CanMove && remainingMP > 0;
                    var recoveryMove = PlanMoveOrGapCloser(situation, ref remainingAP, true, bypassCanMoveCheck, remainingMP, recoveryCtx);
                    if (recoveryMove != null)
                    {
                        actions.Add(recoveryMove);
                        Log.Planning.Info($"[Support] ★ Post-validation recovery: movement planned");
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
                actions.Add(PlannedAction.EndTurn("Support maintaining position"));
            }

            var priority = DeterminePriority(actions, situation);
            var reasoning = $"Support: {DetermineReasoning(actions, situation)}";

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Plan complete: AP={remainingAP:F1}, MP={remainingMP:F1} (started with {situation.CurrentMP:F1})");

            return CreatePlanWithSnapshot(actions, priority, reasoning, situation);
        }

        #region Support-Specific Methods

        /// <summary>Ally buffs until the AP or the useful (buff, target) pairs run out.</summary>
        private void PlanAllyBuffs(List<PlannedAction> actions, Situation situation, ref float remainingAP,
            HashSet<string> keystoneOnlyGuids, HashSet<string> plannedTurnGrantTargets,
            HashSet<string> plannedBuffTargetPairs, Dictionary<string, int> plannedAbilityUseCounts)
        {
            while (remainingAP >= 1f)
            {
                var allyBuffAction = PlanAllyBuff(situation, ref remainingAP, keystoneOnlyGuids, plannedTurnGrantTargets, plannedBuffTargetPairs, plannedAbilityUseCounts);
                if (allyBuffAction == null) break;

                string buffGuid = allyBuffAction.Ability?.Blueprint?.AssetGuid?.ToString();
                var buffTarget = allyBuffAction.Target?.Entity as BaseUnitEntity;
                string targetId = buffTarget?.UniqueId ?? buffTarget?.CharacterName ?? "unknown";
                if (!string.IsNullOrEmpty(buffGuid))
                {
                    plannedBuffTargetPairs.Add($"{buffGuid}:{targetId}");
                    plannedAbilityUseCounts.TryGetValue(buffGuid, out int count);
                    plannedAbilityUseCounts[buffGuid] = count + 1;
                }

                actions.Add(allyBuffAction);
            }
        }



        private PlannedAction PlanSafeRangedAttackFallback(Situation situation, ref float remainingAP, ref float remainingMP,
            HashSet<string> excludeTargetIds = null, HashSet<string> excludeAbilityGuids = null)
        {
            var rangedAttacks = situation.AvailableAttacks
                .Where(a => !a.IsMelee || !situation.PrefersRanged)
                .Where(a => !AbilityDatabase.IsDangerousAoE(a))
                .Where(a => !IsAbilityExcluded(a, excludeAbilityGuids))
                .OrderBy(a => CombatAPI.GetAbilityAPCost(a))
                .ToList();

            if (rangedAttacks.Count == 0) return null;

            var candidateTargets = new List<BaseUnitEntity>();

            if (situation.BestTarget != null && !IsExcluded(situation.BestTarget, excludeTargetIds))
                candidateTargets.Add(situation.BestTarget);

            foreach (var hittable in situation.HittableEnemies)
            {
                if (hittable != null && !candidateTargets.Contains(hittable) && !IsExcluded(hittable, excludeTargetIds))
                    candidateTargets.Add(hittable);
            }

            if (situation.NearestEnemy != null && !candidateTargets.Contains(situation.NearestEnemy) && !IsExcluded(situation.NearestEnemy, excludeTargetIds))
                candidateTargets.Add(situation.NearestEnemy);

            if (candidateTargets.Count == 0) return null;

            foreach (var target in candidateTargets)
            {
                var targetWrapper = new TargetWrapper(target);

                foreach (var attack in rangedAttacks)
                {
                    float cost = CombatAPI.GetEffectiveAPCost(attack);
                    if (cost > remainingAP) continue;

                    if (attack.Blueprint?.CanTargetFriends == true)
                    {
                        if (!AoESafetyChecker.IsAoESafeForUnitTarget(attack, situation.Unit, target, situation.Allies))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Fallback: Skipping {attack.Name} - ally in scatter zone");
                            continue;
                        }
                    }

                    string reason;
                    if (CombatAPI.CanUseAbilityOn(attack, targetWrapper, out reason))
                    {
                        remainingAP -= cost;

                        float mpCost = CombatAPI.GetAbilityMPCost(attack);
                        remainingMP -= mpCost;
                        if (remainingMP < 0) remainingMP = 0;

                        Log.Planning.Info($"[Support] Fallback attack: {attack.Name} -> {target.CharacterName}");
                        return PlannedAction.Attack(attack, target, $"Safe attack on {target.CharacterName}", cost);
                    }
                }
            }

            return null;
        }

        private PlannedAction PlanMoveTowardAllies(Situation situation, float remainingMP)
        {
            if (remainingMP <= 0) return null;
            //   v3.111.9 sprinkle(Phase 9) push-down.
            if (situation.IsExtraTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] PlanMoveTowardAllies: skip (extra turn)");
                return null;
            }

            var unit = situation.Unit;
            if (unit == null) return null;

            UnityEngine.Vector3 targetPos;
            string moveReason;

            if (situation.HasFamiliar && situation.Familiar != null)
            {
                targetPos = situation.FamiliarPosition;
                var typeName = FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType);
                moveReason = $"Move toward {typeName} for buff range";
            }
            else if (situation.Allies != null && situation.Allies.Any(a => a != null && !a.LifeState.IsDead))
            {
                var livingAllies = situation.Allies.Where(a => a != null && !a.LifeState.IsDead).ToList();
                var centerX = livingAllies.Average(a => a.Position.x);
                var centerY = livingAllies.Average(a => a.Position.y);
                var centerZ = livingAllies.Average(a => a.Position.z);
                targetPos = new UnityEngine.Vector3(centerX, centerY, centerZ);
                moveReason = "Move toward ally cluster";
            }
            else
            {
                return null;
            }

            float currentDist = UnityEngine.Vector3.Distance(unit.Position, targetPos);
            if (currentDist <= 10f)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] Already close to target position ({currentDist:F1}m)");
                return null;
            }

            var tiles = MovementAPI.FindAllReachableTilesSync(unit, remainingMP);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] No reachable tiles for ally approach");
                return null;
            }

            UnityEngine.Vector3? bestPos = null;
            float bestDist = currentDist;

            bool avoidHazardZones = !situation.NeedsAoEEvacuation;

            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                if (!cell.IsCanStand) continue;

                var node = kvp.Key as CustomGridNodeBase;
                if (node == null) continue;

                var pos = node.Vector3Position;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit))
                    continue;

                float dist = UnityEngine.Vector3.Distance(pos, targetPos);

                if (dist < bestDist - 1f)
                {
                    bestDist = dist;
                    bestPos = pos;
                }
            }

            if (bestPos.HasValue)
            {
                float improvement = currentDist - bestDist;
                Log.Planning.Info($"[Support] Move toward allies: {currentDist:F1}m -> {bestDist:F1}m (improvement: {improvement:F1}m)");
                return PlannedAction.Move(bestPos.Value, moveReason);
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Support] No better position toward allies found");
            return null;
        }

        #endregion
    }
}
