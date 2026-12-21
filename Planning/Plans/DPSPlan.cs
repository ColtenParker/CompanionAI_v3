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
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public class DPSPlan : BasePlan
    {
        protected override string RoleName => "DPS";

        public override TurnPlan CreatePlan(Situation situation, TurnState turnState)
        {
            ResetPlannedBuffTracking();

            var actions = new List<PlannedAction>();
            float remainingAP = situation.CurrentAP;
            float remainingMP = situation.CurrentMP;

            var budget = CreateAPBudget(situation, remainingAP);
            if (budget.PostMoveReserved > 0 || budget.TurnEndingReserved > 0)
            {
                Log.Planning.Info($"[DPS] {budget}");
            }

            bool comboAlreadyApplied = turnState.GetContext<bool>(StrategicContextKeys.ComboPrereqApplied, false);
            string comboTargetId = turnState.GetContext<string>(StrategicContextKeys.ComboTargetId, null);
            bool shouldPrioritizeRetreat = turnState.GetContext<bool>(StrategicContextKeys.DeferredRetreat, false);
            bool bonusWeaponSwitch = turnState.GetContext<bool>(StrategicContextKeys.BonusWeaponSwitch, false);

            var earlyReturn = ExecuteCommonEarlyPhases(actions, situation, ref remainingAP);
            if (earlyReturn != null) return earlyReturn;

            if (situation.WeaponRotationAvailable
                && (!situation.HasHittableEnemies || ShouldSwitchForEffectiveness(situation))
                && ShouldSwitchFirst(situation))
            {
                if (bonusWeaponSwitch && situation.CanMove)
                {
                    Log.Planning.Info($"[DPS] Phase 1.55: Suppressed — bonus weapon switch active, will try MoveToAttack (MP={situation.CurrentMP:F1})");
                }
                else
                {
                    var switchActions = PlanWeaponSetRotationAttack(situation, ref remainingAP);
                    if (switchActions.Count > 0)
                    {
                        actions.AddRange(switchActions);
                        Log.Planning.Info($"[DPS] Phase 1.55: Switch-First — current weapon ineffective, switching before attacks");
                        return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "DPS weapon switch-first", situation);
                    }
                }
            }

            if (situation.WeaponRotationAvailable && situation.HasWeaponSwitchBonus
                && !bonusWeaponSwitch)
            {
                bool hasAnyAttack = situation.AvailableAttacks.Count > 0 || situation.AvailableAoEAttacks.Count > 0;
                bool allBonusOnly = hasAnyAttack;
                if (allBonusOnly)
                {
                    foreach (var atk in situation.AvailableAttacks)
                    {
                        if (!atk.IsOnCooldown || !atk.IsBonusUsage) { allBonusOnly = false; break; }
                    }
                }
                if (allBonusOnly)
                {
                    foreach (var atk in situation.AvailableAoEAttacks)
                    {
                        if (!atk.IsOnCooldown || !atk.IsBonusUsage) { allBonusOnly = false; break; }
                    }
                }

                if (allBonusOnly)
                {
                    var switchActions = PlanWeaponSetRotationAttack(situation, ref remainingAP);
                    if (switchActions.Count > 0)
                    {
                        actions.AddRange(switchActions);
                        turnState.SetContext(StrategicContextKeys.BonusWeaponSwitch, true);
                        Log.Planning.Info($"[DPS] Phase 1.56: All attacks bonus-only — switching weapon for AoE + trigger bonus");
                        return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "DPS bonus weapon switch", situation);
                    }
                }
            }

            TurnStrategy strategy = EvaluateOrReuseStrategy(situation, turnState, ref budget, "DPS");

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool deferRetreat = false;

            TacticalEvaluation tacticalEval = EvaluateTacticalOptions(situation);

            if (tacticalEval != null && tacticalEval.WasEvaluated)
            {
                bool shouldMoveBeforeAttack;
                bool shouldDeferRetreat;
                var tacticalMoveAction = ApplyTacticalStrategy(tacticalEval, situation,
                    out shouldMoveBeforeAttack, out shouldDeferRetreat);

                deferRetreat = shouldDeferRetreat;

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
                            Log.Planning.Info($"[DPS] Phase 1.6: GapCloser replaces MoveToAttack{(gcPreMove != null ? " (walk+jump)" : "")}");

                            var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                            if (landingPos.HasValue)
                                RecalculateHittableFromDestination(situation, landingPos.Value);
                        }
                        else
                        {
                            actions.Add(tacticalMoveAction);
                        }
                    }
                    else
                    {
                        actions.Add(tacticalMoveAction);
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
                        Log.Planning.Info($"[DPS] Phase 1.6: GapCloser as last resort{(gcPreMove != null ? " (walk+jump)" : "")}");

                        var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                        if (landingPos.HasValue)
                            RecalculateHittableFromDestination(situation, landingPos.Value);
                    }
                }

                if (tacticalEval.ChosenStrategy == TacticalStrategy.AttackFromCurrent && ShouldRetreat(situation))
                {
                    var retreatAction = PlanRetreat(situation);
                    if (retreatAction != null)
                    {
                        actions.Add(retreatAction);
                        var retreatDest = retreatAction.MoveDestination ?? retreatAction.Target?.Point;
                        if (retreatDest.HasValue)
                        {
                            RecalculateHittableFromDestination(situation, retreatDest.Value);
                        }
                    }
                }
            }
            else
            {
                if (ShouldRetreat(situation))
                {
                    var retreatAction = PlanRetreat(situation);
                    if (retreatAction != null)
                    {
                        actions.Add(retreatAction);
                        var retreatDest = retreatAction.MoveDestination ?? retreatAction.Target?.Point;
                        if (retreatDest.HasValue)
                        {
                            RecalculateHittableFromDestination(situation, retreatDest.Value);
                        }
                    }
                }
            }

            HashSet<string> _;
            bool usedWarpRelay = ExecuteFamiliarSupportPhase(
                actions, situation, turnState, ref remainingAP,
                supportMode: false, out _);

            var approachStance = PlanApproachStance(situation, preferOffensive: true);
            if (approachStance != null) actions.Add(approachStance);

            // Phase 1.9: abilities with drawbacks, each weighed by its own rule
            actions.AddRange(Planners.DrawbackAbilityPlanner.Plan(situation, ref remainingAP));

            // Phase 2: Heroic Act (Momentum 175+)
            var heroicAction = PlanHeroicAct(situation, ref remainingAP);
            if (heroicAction != null)
            {
                actions.Add(heroicAction);
            }

            bool useKillSimulator = situation.CharacterSettings?.UseKillSimulator ?? true;
            bool didPlanKillSequence = false;

            var plannedTargetIds = new HashSet<string>();
            var plannedAbilityGuids = new HashSet<string>();
            BaseUnitEntity killSequenceTarget = null;

            KillSimulator.KillSequence pendingKillSequence = null;

            if (useKillSimulator && situation.BestTarget != null)
            {
                var killSequence = KillSimulator.FindKillSequence(situation, situation.BestTarget);
                if (killSequence != null && killSequence.IsConfirmedKill && killSequence.APCost <= remainingAP)
                {
                    bool killSeqDeferred = false;

                    int aoeMultiKills = CountAoEConfirmedKills(situation);
                    if (aoeMultiKills >= 2)
                    {
                        killSeqDeferred = true;
                        pendingKillSequence = killSequence;
                        Log.Planning.Info($"[DPS] Phase 3: Multi-kill AoE ({aoeMultiKills} confirmed) overrides Kill Seq — deferring");
                    }
                    else if (strategy?.PrioritizesKillSequence == true)
                    {
                        Log.Planning.Info($"[DPS] Phase 3: Strategy recommends KillSequence — executing directly");
                    }
                    else if (strategy?.ShouldPrioritizeAoE == true)
                    {
                        killSeqDeferred = true;
                        pendingKillSequence = killSequence;
                        Log.Planning.Info($"[DPS] Phase 3: Strategy prioritizes AoE over Kill Seq — deferring");
                    }
                    else
                    {
                        int minEnemiesForAoE = ClusterDetector.MIN_CLUSTER_SIZE;
                        if (situation.HasAoEAttacks && situation.Enemies.Count >= minEnemiesForAoE)
                        {
                            float aoEValue = EstimateAoEValue(situation);
                            if (aoEValue > 0f)
                            {
                                float killValue = CalculateKillValue(killSequence, situation);
                                if (killValue >= aoEValue * 1.1f)
                                {
                                    if (Main.IsDebugEnabled)
                                        Log.Planning.Debug($"[DPS] Phase 3: Kill Seq wins (kill={killValue:F0} >= aoe×1.1={aoEValue * 1.1f:F0})");
                                }
                                else
                                {
                                    killSeqDeferred = true;
                                    pendingKillSequence = killSequence;
                                    Log.Planning.Info($"[DPS] Phase 3: AoE wins over Kill Seq (kill={killValue:F0} < aoe×1.1={aoEValue * 1.1f:F0}) — deferring kill seq to preserve AP for AoE");
                                }
                            }
                        }
                    }

                    if (!killSeqDeferred)
                    {
                        Log.Planning.Info($"[DPS] Phase 3: Kill sequence found for {situation.BestTarget.CharacterName} ({killSequence.Abilities.Count} abilities, {killSequence.TotalDamage:F0} dmg)");

                        float savedAPBeforeKillSeq = remainingAP;
                        int actionsBeforeKillSeq = actions.Count;

                        string killGroupTag = PlannedAction.GROUP_KILL_SEQUENCE + killSequence.Target.UniqueId;

                        foreach (var ability in killSequence.Abilities)
                        {
                            List<string> unavailReasons;
                            if (!CombatAPI.IsAbilityAvailable(ability, out unavailReasons))
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Kill sequence ability no longer available: {ability.Name} ({string.Join(", ", unavailReasons)})");
                                break;
                            }

                            float apCost = CombatAPI.GetAbilityAPCost(ability);
                            if (remainingAP >= apCost)
                            {
                                var timing = AbilityDatabase.GetTiming(ability);
                                if (timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.PreCombatBuff)
                                {
                                    var buffAction = PlannedAction.Buff(ability, situation.Unit, "Kill sequence buff", apCost);
                                    buffAction.GroupTag = killGroupTag;
                                    buffAction.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                                    actions.Add(buffAction);
                                }
                                else
                                {
                                    UnityEngine.Vector3 ksCasterPos = (tacticalEval != null && tacticalEval.ShouldMoveFirst && tacticalEval.MoveDestination.HasValue)
                                        ? tacticalEval.MoveDestination.Value
                                        : situation.Unit.Position;
                                    if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(ability, ksCasterPos, situation.Unit, killSequence.Target, situation.Allies))
                                    {
                                        Log.Planning.Info($"[DPS] Phase 3: Kill sequence BLOCKED by ally safety: {ability.Name} -> {killSequence.Target.CharacterName} (from {(ksCasterPos != situation.Unit.Position ? "destination" : "current")})");
                                        while (actions.Count > actionsBeforeKillSeq)
                                            actions.RemoveAt(actions.Count - 1);
                                        remainingAP = savedAPBeforeKillSeq;
                                        break;
                                    }
                                    var atkAction = PlannedAction.Attack(ability, killSequence.Target, "Kill sequence attack", apCost);
                                    atkAction.GroupTag = killGroupTag;
                                    atkAction.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                                    actions.Add(atkAction);
                                }
                                remainingAP -= apCost;
                            }
                        }

                        if (actions.Count > actionsBeforeKillSeq)
                        {
                            didPlanKillSequence = true;
                            killSequenceTarget = killSequence.Target;
                            if (killSequenceTarget != null)
                            {
                                plannedTargetIds.Add(killSequenceTarget.UniqueId);
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 3: Kill sequence target {killSequenceTarget.CharacterName} added to plannedTargetIds");
                            }
                        }
                    }
                }
            }

            if (!didPlanKillSequence && pendingKillSequence == null)
            {
                var lowHPEnemy = FindLowHPEnemy(situation, 30f);
                if (lowHPEnemy != null)
                {
                    var finisherAction = PlanFinisher(situation, lowHPEnemy, ref remainingAP);
                    if (finisherAction != null)
                    {
                        actions.Add(finisherAction);
                    }
                }
            }

            bool isRetreatMode = TeamBlackboard.Instance.CurrentTactic == TacticalSignal.Retreat;
            bool strategyRecommendsBuff = strategy?.ShouldBuffBeforeAttack == true;

            float lastEnemyAttackReserve = 0f;
            if (situation.HasHittableEnemies && situation.HittableEnemies.Count <= 1)
            {
                float cheapestAttackAP = float.MaxValue;
                var attacks = situation.AvailableAttacks;
                if (attacks != null)
                {
                    for (int i = 0; i < attacks.Count; i++)
                    {
                        float apCost = CombatAPI.GetAbilityAPCost(attacks[i]);
                        if (apCost < cheapestAttackAP) cheapestAttackAP = apCost;
                    }
                }
                if (cheapestAttackAP < float.MaxValue)
                {
                    lastEnemyAttackReserve = cheapestAttackAP;
                    remainingAP -= lastEnemyAttackReserve;
                    Log.Planning.Info($"[DPS] Phase 4: Last enemy reserve — hiding {lastEnemyAttackReserve:F1} AP for guaranteed attack");
                }
            }

            if (!situation.HasPerformedFirstAction && !situation.HasBuffedThisTurn && !isRetreatMode)
            {
                if (strategyRecommendsBuff)
                {
                    var buffAction = strategy.RecommendedBuff != null
                        ? PlanSpecificBuff(situation, strategy.RecommendedBuff, ref remainingAP, budget.EffectiveReserved)
                        : PlanAttackBuffWithReservation(situation, ref remainingAP, budget.EffectiveReserved);
                    if (buffAction != null)
                    {
                        actions.Add(buffAction);
                        Log.Planning.Info($"[DPS] Phase 4: Strategy-guided buff — {buffAction.Ability?.Name} (expected total: {strategy.ExpectedTotalDamage:F0}dmg)");
                    }
                }
                else
                {
                    float aggression = GetConfidenceAggression();  // 0.3 ~ 1.5
                    if (aggression <= 1.2f)
                    {
                        var buffAction = PlanAttackBuffWithReservation(situation, ref remainingAP, budget.EffectiveReserved);
                        if (buffAction != null)
                        {
                            actions.Add(buffAction);
                        }
                    }
                    else
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 4: Skipping buff (no strategy recommendation, aggression={aggression:F2} > 1.2)");
                    }
                }
            }

            PlanFreeAttackBuffs(actions, situation);

            if (lastEnemyAttackReserve <= 0f)
                lastEnemyAttackReserve = HideAttackAP(situation, ref remainingAP, 0f);
            if (!isRetreatMode && remainingAP >= 1f)
            {
                var allyBuffAction = PlanAllyBuff(situation, ref remainingAP);
                if (allyBuffAction != null)
                {
                    actions.Add(allyBuffAction);
                    Log.Planning.Info($"[DPS] Phase 4.1: Ally buff planned - {allyBuffAction.Ability?.Name} -> {(allyBuffAction.Target?.Entity as BaseUnitEntity)?.CharacterName ?? "unknown"}");
                }
            }

            // The AoE, kill-sequence and combo phases below are attacks: give them the AP held back from the buffs
            remainingAP += lastEnemyAttackReserve;
            lastEnemyAttackReserve = 0f;

            bool didPlanAttack = false;
            var attackContext = new AttackPhaseContext();
            if (CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
                attackContext.HasPendingMove = true;

            if (CollectionHelper.Any(actions, a =>
                a.Type == ActionType.Attack && a.Ability != null &&
                AbilityDatabase.IsGapCloser(a.Ability)))
            {
                didPlanAttack = true;
            }


            if (!didPlanAttack && remainingAP >= 1f)
            {
                var meleeAoEAction = PlanMeleeAoE(situation, ref remainingAP);
                if (meleeAoEAction != null)
                {
                    actions.Add(meleeAoEAction);
                    didPlanAttack = true;
                    ExcludePlannedAbilityGuid(meleeAoEAction, situation, plannedAbilityGuids);
                    Log.Planning.Info($"[DPS] Phase 4.3b: Melee AOE planned");
                }
            }

            int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
            if (remainingAP >= 1f && situation.HasAoEAttacks && situation.Enemies.Count >= minEnemies)
            {
                bool hasAoEOpportunity = false;
                bool useAoEOptimization = situation.CharacterSettings?.UseAoEOptimization ?? true;

                if (strategy?.ShouldPrioritizeAoE == true)
                {
                    hasAoEOpportunity = true;
                    Log.Planning.Info($"[DPS] Phase 4.4: Strategy recommends AoE — bypassing cluster check");
                }
                else if (useAoEOptimization)
                {
                    foreach (var aoeAbility in situation.AvailableAoEAttacks)
                    {
                        float aoERadius = CombatAPI.GetAoERadius(aoeAbility);
                        if (aoERadius <= 0) aoERadius = 5f;

                        var clusters = Analysis.ClusterDetector.FindClusters(situation.Enemies, aoERadius);
                        if (clusters.Any(c => c.Count >= minEnemies))
                        {
                            hasAoEOpportunity = true;
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 4.4: Cluster found for {aoeAbility.Name} (radius={aoERadius:F1}m, category={CombatAPI.GetAttackCategory(aoeAbility)})");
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
                    UnityEngine.Vector3? effPos = (tacticalEval != null && tacticalEval.ShouldMoveFirst && tacticalEval.MoveDestination.HasValue)
                        ? tacticalEval.MoveDestination
                        : (UnityEngine.Vector3?)null;

                    var aoE = PlanAoEAttack(situation, ref remainingAP, effPos);
                    if (aoE != null)
                    {
                        actions.Add(aoE);
                        didPlanAttack = true;
                        ExcludePlannedAbilityGuid(aoE, situation, plannedAbilityGuids);
                        Log.Planning.Info($"[DPS] Phase 4.4: Point-target AOE planned{(effPos.HasValue ? " (from destination)" : "")}");
                    }

                    if (!didPlanAttack)
                    {
                        var unitAoE = PlanUnitTargetedAoE(situation, ref remainingAP, effPos);
                        if (unitAoE != null)
                        {
                            actions.Add(unitAoE);
                            didPlanAttack = true;
                            ExcludePlannedAbilityGuid(unitAoE, situation, plannedAbilityGuids);
                            Log.Planning.Info($"[DPS] Phase 4.4b: Unit-targeted AOE planned{(effPos.HasValue ? " (from destination)" : "")}");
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

                    Log.Planning.Info($"[DPS] Phase 4.4.5: AoE reposition planned");
                }
            }

            if (pendingKillSequence != null && !didPlanAttack && !didPlanKillSequence)
            {
                Log.Planning.Info($"[DPS] Phase 3↔4.4: AoE failed — executing deferred kill sequence for {pendingKillSequence.Target?.CharacterName}");

                string killGroupTag = PlannedAction.GROUP_KILL_SEQUENCE + pendingKillSequence.Target.UniqueId;
                int actionsBeforeDeferred = actions.Count;

                foreach (var ability in pendingKillSequence.Abilities)
                {
                    List<string> unavailReasons;
                    if (!CombatAPI.IsAbilityAvailable(ability, out unavailReasons))
                        break;

                    float apCost = CombatAPI.GetAbilityAPCost(ability);
                    if (remainingAP < apCost) break;

                    var timing = AbilityDatabase.GetTiming(ability);
                    PlannedAction action;
                    if (timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.PreCombatBuff)
                    {
                        action = PlannedAction.Buff(ability, situation.Unit, "Deferred kill seq buff", apCost);
                    }
                    else
                    {
                        UnityEngine.Vector3 dksCasterPos = (tacticalEval != null && tacticalEval.ShouldMoveFirst && tacticalEval.MoveDestination.HasValue)
                            ? tacticalEval.MoveDestination.Value
                            : situation.Unit.Position;
                        if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(ability, dksCasterPos, situation.Unit, pendingKillSequence.Target, situation.Allies))
                        {
                            Log.Planning.Info($"[DPS] Deferred kill seq attack BLOCKED by ally safety: {ability.Name} -> {pendingKillSequence.Target.CharacterName} (from {(dksCasterPos != situation.Unit.Position ? "destination" : "current")})");
                            break;
                        }
                        action = PlannedAction.Attack(ability, pendingKillSequence.Target, "Deferred kill seq attack", apCost);
                    }
                    action.GroupTag = killGroupTag;
                    action.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                    actions.Add(action);
                    remainingAP -= apCost;
                }

                if (actions.Count > actionsBeforeDeferred)
                {
                    didPlanKillSequence = true;
                    didPlanAttack = true;
                    killSequenceTarget = pendingKillSequence.Target;
                    if (killSequenceTarget != null)
                        plannedTargetIds.Add(killSequenceTarget.UniqueId);
                }
                pendingKillSequence = null;
            }

            AbilityData comboPrereqAbility = null;
            AbilityData comboFollowUpAbility = null;

            if (comboAlreadyApplied)
            {
                Log.Planning.Info("[DPS] Phase 4.5: Combo prereq already applied (replan) — skipping prereq detection");
                var specialAction = PlanSpecialAbilityWithCombo(situation, ref remainingAP,
                    out comboPrereqAbility, out comboFollowUpAbility);
                comboPrereqAbility = null;
                if (specialAction != null)
                    actions.Add(specialAction);
            }
            else
            {
                var specialAction = PlanSpecialAbilityWithCombo(situation, ref remainingAP,
                    out comboPrereqAbility, out comboFollowUpAbility);
                if (specialAction != null)
                    actions.Add(specialAction);
            }

            // Markers, positional buffs, stratagems and debuffs must leave AP for the Phase 5 attack
            if (!didPlanAttack)
                lastEnemyAttackReserve = HideAttackAP(situation, ref remainingAP, 0f);

            BaseUnitEntity markedTarget = null;
            if (situation.AvailableMarkers.Count > 0 && situation.HasHittableEnemies)
            {
                var markerTarget = FindWeakestEnemy(situation) ?? situation.BestTarget;

                var sharedTarget = TeamBlackboard.Instance.SharedTarget;
                if (sharedTarget != null && markerTarget != null &&
                    situation.HittableEnemies.Contains(sharedTarget) &&
                    !TargetScorer.ConflictsWithBossDuty(sharedTarget, situation, Settings.AIRole.DPS))
                {
                    float bestScore = TargetScorer.ScoreEnemy(markerTarget, situation, Settings.AIRole.DPS);
                    float sharedScore = TargetScorer.ScoreEnemy(sharedTarget, situation, Settings.AIRole.DPS);
                    if (sharedScore >= bestScore * 0.9f)
                        markerTarget = sharedTarget;
                }

                if (markerTarget != null)
                {
                    var markerAction = PlanMarker(situation, markerTarget, ref remainingAP);
                    if (markerAction != null)
                    {
                        actions.Add(markerAction);
                        markedTarget = markerTarget;
                    }
                }
            }

            var usedPositionalBuffs = new HashSet<string>();
            ExecutePositionalBuffPhase(actions, situation, ref remainingAP, usedPositionalBuffs);

            // Phase 4.8: Stratagem
            var stratagemAction = PlanStratagem(situation, ref remainingAP);
            if (stratagemAction != null)
            {
                actions.Add(stratagemAction);
            }

            bool hasMoveBeforeAttack = CollectionHelper.Any(actions, a => a.Type == ActionType.Move);
            if (!hasMoveBeforeAttack)
            {
                var clearMPRetreat = PlanPreemptiveRetreatForClearMPAbility(situation, remainingAP, ref remainingMP);
                if (clearMPRetreat != null)
                {
                    actions.Add(clearMPRetreat);
                    Log.Planning.Info("[DPS] Phase 4.9: Preemptive retreat before ClearMP ability");
                }
            }

            if (strategy?.ShouldDebuffBeforeAttack == true && remainingAP >= 2f &&
                situation.AvailableDebuffs.Count > 0 && situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.BestTarget ?? situation.NearestEnemy, situation.Unit))
            {
                var preAttackDebuff = PlanDebuff(situation, situation.BestTarget ?? situation.NearestEnemy, ref remainingAP);
                if (preAttackDebuff != null)
                {
                    actions.Add(preAttackDebuff);
                    Log.Planning.Info($"[DPS] Phase 4.95: Strategy debuff-before-attack — {preAttackDebuff.Ability?.Name}");
                }
            }

            if (lastEnemyAttackReserve > 0f)
            {
                remainingAP += lastEnemyAttackReserve;
                Log.Planning.Info($"[DPS] Phase 5: Restored {lastEnemyAttackReserve:F1} AP reserved for attack (AP={remainingAP:F1})");
            }

            int attacksPlanned = 0;
            bool usedComboPrereq = false;

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5 entry: AP={remainingAP:F1}, HasHittable={situation.HasHittableEnemies}, " +
                $"HittableCount={situation.HittableEnemies?.Count ?? 0}, AvailableAttacks={situation.AvailableAttacks?.Count ?? 0}");

            if (comboPrereqAbility != null)
            {
                Log.Planning.Info($"[DPS] Phase 5: Combo prerequisite detected - will prioritize {comboPrereqAbility.Name}");
            }

            while (budget.CanAfford(0, remainingAP) && situation.HasHittableEnemies && attacksPlanned < MAX_ATTACKS_PER_PLAN)
            {
                var weakestEnemy = FindWeakestEnemy(situation, plannedTargetIds);
                var preferTarget = weakestEnemy ?? situation.BestTarget;

                var sharedTarget = TeamBlackboard.Instance.SharedTarget;
                if (sharedTarget != null && situation.HittableEnemies.Contains(sharedTarget) &&
                    !plannedTargetIds.Contains(sharedTarget.UniqueId) &&
                    !TargetScorer.ConflictsWithBossDuty(sharedTarget, situation, AIRole.DPS))
                {
                    float bestScore = preferTarget != null ?
                        TargetScorer.ScoreEnemy(preferTarget, situation, AIRole.DPS) : 0f;
                    float sharedScore = TargetScorer.ScoreEnemy(sharedTarget, situation, AIRole.DPS);

                    if (sharedScore >= bestScore * 0.9f)
                    {
                        preferTarget = sharedTarget;
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5: Using SharedTarget {sharedTarget.CharacterName} (score={sharedScore:F0} vs best={bestScore:F0})");
                    }
                    else
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5: Keeping BestTarget {preferTarget?.CharacterName} (SharedTarget {sharedTarget.CharacterName} score={sharedScore:F0} < {bestScore * 0.9f:F0})");
                    }
                }

                if (markedTarget != null && markedTarget.IsConscious &&
                    situation.HittableEnemies.Contains(markedTarget))
                {
                    preferTarget = markedTarget;
                    markedTarget = null;
                    Log.Planning.Info($"[DPS] Phase 5: Forcing attack on marked target {preferTarget.CharacterName}");
                }

                PlannedAction attackAction = null;

                if (comboPrereqAbility != null && !usedComboPrereq)
                {
                    attackAction = PlanAttackWithPreferredAbility(situation, ref remainingAP,
                        preferTarget, comboPrereqAbility, plannedTargetIds);
                    if (attackAction != null)
                    {
                        usedComboPrereq = true;
                        attackAction.GroupTag = PlannedAction.GROUP_COMBO + (comboPrereqAbility.Blueprint?.AssetGuid?.ToString() ?? "prereq");
                        attackAction.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                        Log.Planning.Info($"[DPS] Phase 5: Used combo prerequisite {comboPrereqAbility.Name}");
                    }
                }

                if (attackAction == null)
                {
                    attackAction = PlanAttack(situation, ref remainingAP, attackContext,
                        preferTarget: preferTarget, excludeTargetIds: plannedTargetIds,
                        excludeAbilityGuids: plannedAbilityGuids);
                }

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
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5: Allow re-attack on {targetEntity.CharacterName} (only 1 hittable enemy)");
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
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5 exit: No attacks planned. AP={remainingAP:F1}, HasHittable={situation.HasHittableEnemies}");
            }
            else
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5 exit: {attacksPlanned} attacks planned. AP={remainingAP:F1}");
            }

            HandleHittableMismatch(situation, didPlanAttack, attackContext);

            if (comboFollowUpAbility != null && usedComboPrereq && remainingAP >= 1f)
            {
                float followUpCost = CombatAPI.GetAbilityAPCost(comboFollowUpAbility);
                if (followUpCost <= remainingAP)
                {
                    foreach (var enemy in situation.Enemies)
                    {
                        if (enemy == null || enemy.LifeState.IsDead) continue;
                        if (CombatAPI.IsTargetImmuneToDamage(enemy, situation.Unit)) continue;

                        if (!SpecialAbilityHandler.CanUseSpecialAbilityEffectively(
                            comboFollowUpAbility, enemy, situation.Enemies))
                            continue;

                        var targetWrapper = new TargetWrapper(enemy);
                        string reason;
                        if (CombatAPI.CanUseAbilityOn(comboFollowUpAbility, targetWrapper, out reason))
                        {
                            remainingAP -= followUpCost;
                            var followUpAction = PlannedAction.Attack(comboFollowUpAbility, enemy,
                                $"Combo followup: {comboFollowUpAbility.Name}", followUpCost);
                            followUpAction.GroupTag = PlannedAction.GROUP_COMBO + (comboPrereqAbility.Blueprint?.AssetGuid?.ToString() ?? "prereq");
                            actions.Add(followUpAction);
                            Log.Planning.Info($"[DPS] Phase 5.5: Combo followup {comboFollowUpAbility.Name} -> {enemy.CharacterName}");
                            break;
                        }
                    }
                }
            }

            if (remainingAP >= 1f)
            {
                var selfAoEFallback = PlanSelfTargetedAoE(situation, ref remainingAP);
                if (selfAoEFallback != null)
                {
                    actions.Add(selfAoEFallback);
                    didPlanAttack = true;
                    Log.Planning.Info($"[DPS] Phase 5.7: Self-AoE fallback (BladeDance finisher)");
                }
            }

            PlanZeroAPAttacks(actions, situation, plannedAbilityGuids);


            if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5.6 check: didPlanAttack={didPlanAttack}, HasHittableEnemies={situation.HasHittableEnemies}, " +
                $"NearestEnemy={situation.NearestEnemy?.CharacterName ?? "null"}, Distance={situation.NearestEnemyDistance:F1}m, AP={remainingAP:F1}");

            if (!didPlanAttack && situation.NearestEnemy != null)
            {
                Log.Planning.Info($"[DPS] Phase 5.6: Trying GapCloser as fallback (attack failed)");
                PlannedAction gapCloserPreMove;
                var gapCloserAction = PlanGapCloser(situation, situation.NearestEnemy, ref remainingAP, ref remainingMP, out gapCloserPreMove);
                if (gapCloserAction != null)
                {
                    if (gapCloserPreMove != null) actions.Add(gapCloserPreMove);
                    actions.Add(gapCloserAction);
                    didPlanAttack = true;
                    Log.Planning.Info($"[DPS] GapCloser fallback: {gapCloserAction.Ability?.Name}{(gapCloserPreMove != null ? " (walk+jump)" : "")}");
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5.6: GapCloser returned null");
                }
            }
            else if (didPlanAttack)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5.6: Skipped - already planned attack");
            }
            else
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 5.6: Skipped - NearestEnemy is null");
            }

            // Phase 6: PostFirstAction
            if (situation.HasPerformedFirstAction || didPlanAttack || strategy?.PlansPostAction == true)
            {
                var postAction = PlanPostAction(situation, ref remainingAP, didPlanAttack);
                if (postAction != null)
                {
                    actions.Add(postAction);

                    float expectedMP = AbilityDatabase.GetExpectedMPRecovery(postAction.Ability);
                    if (expectedMP > 0)
                    {
                        remainingMP += expectedMP;
                        Log.Planning.Info($"[DPS] Phase 6: {postAction.Ability.Name} will restore ~{expectedMP:F0} MP (predicted MP={remainingMP:F1})");
                    }
                }
            }

            ExecuteFallbackBuffsPhase(actions, situation, ref remainingAP, didPlanAttack, tacticalEval,
                tryAllyBuffFirst: true, includeFallbackDebuff: true);

            var oppHealActions = PlanOpportunisticAllyHeal(situation, ref remainingAP, remainingMP);
            if (oppHealActions != null)
            {
                actions.AddRange(oppHealActions);
                remainingMP = 0;
                Log.Planning.Info($"[DPS] Phase 7.0: Opportunistic ally heal");
            }


            if (!didPlanAttack && situation.NeedsReposition && situation.MPBuffAbility != null)
            {
                var mpBuff = PlanMPBuffBeforeMove(situation, ref remainingAP, ref remainingMP);
                if (mpBuff != null)
                    actions.Add(mpBuff);
            }

            bool hasMoveInPlan = actions.Any(a => a.Type == ActionType.Move ||
                (a.Type == ActionType.Attack && a.Ability != null && AbilityDatabase.IsGapCloser(a.Ability)));
            bool isRangedInDanger = situation.PrefersRanged && situation.IsInDanger;
            bool noAttackNoApproach = situation.PrefersRanged && situation.AvailableAttacks.Count == 0;
            if (shouldPrioritizeRetreat && situation.HasPerformedFirstAction && situation.PrefersRanged)
            {
                deferRetreat = false;
                isRangedInDanger = true;
                Log.Planning.Info("[DPS] Phase 8: Prioritizing retreat (attack-then-retreat strategy from previous plan)");
            }
            bool needsMovement = ((situation.NeedsReposition || (!didPlanAttack && situation.HasLivingEnemies)) && !noAttackNoApproach) || isRangedInDanger || deferRetreat;
            bool canMove = situation.CanMove || remainingMP > 0;
            bool hasGapClosers = !situation.PrefersRanged &&
                situation.AvailableAttacks.Any(a => AbilityDatabase.IsGapCloser(a));

            if (noAttackNoApproach)
                Log.Planning.Info($"[DPS] Phase 8: Ranged with no available attacks - skipping forward movement");

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 8 check: hasMoveInPlan={hasMoveInPlan}, NeedsReposition={situation.NeedsReposition}, " +
                $"didPlanAttack={didPlanAttack}, needsMovement={needsMovement}, CanMove={canMove}, MP={remainingMP:F1}, IsInDanger={situation.IsInDanger}");

            if (situation.IsExtraTurn && !hasMoveInPlan && needsMovement)
            {
                Log.Planning.Info($"[DPS] Phase 8: Skip reposition — extra turn (AP={situation.CurrentAP:F1}, MP={situation.CurrentMP:F1})");
            }
            else if (!hasMoveInPlan && needsMovement && ((canMove && remainingMP > 0) || hasGapClosers))
            {
                Log.Planning.Info($"[DPS] Phase 8: Trying move (attack planned={didPlanAttack}, predictedMP={remainingMP:F1}, isRangedInDanger={isRangedInDanger}, deferRetreat={deferRetreat})");

                if (deferRetreat)
                {
                    var retreatAction = PlanRetreat(situation);
                    if (retreatAction != null)
                    {
                        actions.Add(retreatAction);
                        hasMoveInPlan = true;
                        Log.Planning.Info($"[DPS] Phase 8: Deferred retreat executed");
                    }
                }

                if (!hasMoveInPlan)
                {
                    bool forceMove = (!didPlanAttack && attackContext.ShouldForceMove) || isRangedInDanger;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Phase 8: {attackContext}, forceMove={forceMove}");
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
                                Log.Planning.Info($"[DPS] Added post-move attack (from destination={moveDestination.HasValue})");
                            }
                        }
                    }
                }
            }

            if (!hasMoveInPlan && remainingMP > 0 && situation.CanMove
                && situation.RangePreference == Settings.RangePreference.PreferRanged)
            {
                bool needsSafeRetreat = false;
                string retreatReason = "";

                if (situation.NearestEnemy != null && situation.NearestEnemyDistanceTiles < situation.MinSafeDistance)
                {
                    needsSafeRetreat = true;
                    retreatReason = $"enemy inside MinSafe ({situation.NearestEnemyDistanceTiles:F1} < {situation.MinSafeDistance:F1})";
                }

                if (needsSafeRetreat)
                {
                    var safeRetreatAction = PlanPostActionSafeRetreat(situation);
                    if (safeRetreatAction != null)
                    {
                        actions.Add(safeRetreatAction);
                        hasMoveInPlan = true;
                        Log.Planning.Info($"[DPS] Phase 8.5: Post-action safe retreat: {retreatReason}");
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
                    Log.Planning.Info($"[DPS] Phase 8.7: Tactical reposition (all attacks on cooldown, MP={remainingMP:F1})");
                }
            }

            // Post-attack phase
            if ((situation.HasAttackedThisTurn || didPlanAttack) && remainingAP >= 1f)
            {
                var postAttackActions = PlanPostAttackActions(situation, ref remainingAP, skipMove: hasMoveInPlan);
                actions.AddRange(postAttackActions);
            }

            if (didPlanAttack && remainingAP >= 1f && situation.AvailableDebuffs.Count > 0 && situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                var debuffAction = PlanDebuff(situation, situation.NearestEnemy, ref remainingAP);
                if (debuffAction != null)
                {
                    actions.Add(debuffAction);
                    Log.Planning.Info($"[DPS] Post-attack debuff: {debuffAction.Ability?.Name}");
                }
            }

            if (remainingAP >= 1f)
            {
                var finalAction = PlanFinalAPUtilization(situation, ref remainingAP);
                if (finalAction != null)
                {
                    actions.Add(finalAction);
                    Log.Planning.Info($"[DPS] Phase 9: Final AP utilization - {finalAction.Ability?.Name}");
                }
            }

            int removedAttacks = ValidateAndRemoveUnreachableAttacks(actions, situation, ref didPlanAttack, ref remainingAP);

            if (removedAttacks > 0 && !didPlanAttack)
            {
                bool hasRecoveryMove = actions.Any(a => a.Type == ActionType.Move);
                if (!hasRecoveryMove && situation.HasLivingEnemies && remainingMP > 0)
                {
                    Log.Planning.Info($"[DPS] ★ Post-validation recovery: attempting movement (AP={remainingAP:F1}, MP={remainingMP:F1})");
                    var recoveryCtx = new AttackPhaseContext { RangeWasIssue = true };
                    bool bypassCanMoveCheck = !situation.CanMove && remainingMP > 0;
                    var recoveryMove = PlanMoveOrGapCloser(situation, ref remainingAP, true, bypassCanMoveCheck, remainingMP, recoveryCtx);
                    if (recoveryMove != null)
                    {
                        actions.Add(recoveryMove);
                        Log.Planning.Info($"[DPS] ★ Post-validation recovery: movement planned");
                    }
                }
            }

            bool weaponSwitchPlanned = false;
            if (situation.WeaponRotationAvailable && didPlanAttack && remainingAP >= 1f
                && situation.HasWeaponSwitchBonus)
            {
                bool shouldSwitch = CanAlternateWeaponReach(situation);
                if (shouldSwitch)
                {
                    var switchActions = PlanWeaponSetRotationAttack(situation, ref remainingAP);
                    if (switchActions.Count > 0)
                    {
                        actions.AddRange(switchActions);
                        weaponSwitchPlanned = true;
                        Log.Planning.Info($"[DPS] Phase 9.5: Switch-After — bonus attack available, switching for additional damage (AP={remainingAP:F1})");
                    }
                }
                else if (Main.IsDebugEnabled)
                {
                    Log.Planning.Debug($"[DPS] Phase 9.5: Skip — alternate weapon can't reach enemies from current position");
                }
            }
            else if (situation.WeaponRotationAvailable && didPlanAttack && remainingAP >= 1f
                && !situation.HasWeaponSwitchBonus && Main.IsDebugEnabled)
            {
                Log.Planning.Debug($"[DPS] Phase 9.5: Skip — no WeaponSetChangedTrigger, weapon switch won't grant bonus attack");
            }

            if (!weaponSwitchPlanned)
            {
                var turnEndAction = PlanTurnEndingAbility(situation, ref remainingAP, actions);
                if (turnEndAction != null)
                {
                    actions.Add(turnEndAction);
                }
            }

            if (actions.Count == 0)
            {
                actions.Add(PlannedAction.EndTurn("DPS no targets"));
            }

            var priority = DeterminePriority(actions, situation);
            var reasoning = $"DPS: {DetermineReasoning(actions, situation)}";

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[DPS] Plan complete: AP={remainingAP:F1}, MP={remainingMP:F1} (started with {situation.CurrentMP:F1})");

            return CreatePlanWithSnapshot(actions, priority, reasoning, situation);
        }

        #region DPS-Specific Methods


        private new PlannedAction PlanFinisher(Situation situation, BaseUnitEntity target, ref float remainingAP)
        {
            var finishers = situation.AvailableAttacks
                .Where(a => AbilityDatabase.IsFinisher(a))
                .ToList();

            if (finishers.Count == 0) return null;

            var targetWrapper = new TargetWrapper(target);

            foreach (var finisher in finishers)
            {
                float cost = CombatAPI.GetEffectiveAPCost(finisher);
                if (cost > remainingAP) continue;

                bool canKill = CombatAPI.CanKillInOneHit(finisher, target);

                string reason;
                if (CombatAPI.CanUseAbilityOn(finisher, targetWrapper, out reason))
                {
                    if (canKill)
                    {
                        remainingAP -= cost;
                        int hp = CombatAPI.GetActualHP(target);
                        var (minDmg, maxDmg, _) = CombatAPI.GetDamagePrediction(finisher, target);
                        Log.Planning.Info($"[DPS] Finisher (KILL): {finisher.Name} -> {target.CharacterName} (HP={hp})");
                        return PlannedAction.Attack(finisher, target, $"Finisher KILL on {target.CharacterName}", cost);
                    }
                }
            }

            foreach (var finisher in finishers)
            {
                float cost = CombatAPI.GetEffectiveAPCost(finisher);
                if (cost > remainingAP) continue;

                string reason;
                if (CombatAPI.CanUseAbilityOn(finisher, targetWrapper, out reason))
                {
                    remainingAP -= cost;
                    Log.Planning.Info($"[DPS] Finisher: {finisher.Name} -> {target.CharacterName}");
                    return PlannedAction.Attack(finisher, target, $"Finisher on {target.CharacterName}", cost);
                }
            }

            return null;
        }

        private new PlannedAction PlanAttackBuffWithReservation(Situation situation, ref float remainingAP, float reservedAP)
        {
            if (situation.AvailableAttacks == null || situation.AvailableAttacks.Count == 0)
            {
                Log.Planning.Debug("[DPS] PlanAttackBuff skipped: No available attacks");
                return null;
            }

            if (!situation.HasHittableEnemies)
            {
                Log.Planning.Debug("[DPS] PlanAttackBuff skipped: No hittable enemies");
                return null;
            }

            var attackBuffs = situation.AvailableBuffs
                .Where(a => {
                    var timing = AbilityDatabase.GetTiming(a);
                    return timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.RighteousFury;
                })
                .ToList();

            if (attackBuffs.Count == 0) return null;

            float effectiveReservedAP = situation.HasHittableEnemies
                ? (situation.PrimaryAttack != null ? CombatAPI.GetAbilityAPCost(situation.PrimaryAttack) : 1f)
                : reservedAP;

            var target = new TargetWrapper(situation.Unit);

            foreach (var buff in attackBuffs)
            {
                if (AbilityDatabase.IsRunAndGun(buff)) continue;
                if (AbilityDatabase.IsPostFirstAction(buff)) continue;

                string buffGuid = buff?.Blueprint?.AssetGuid?.ToString() ?? buff?.Name ?? "";
                if (_plannedBuffGuids.Contains(buffGuid)) continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);

                bool isEssential = IsEssentialBuff(buff, situation);
                if (!CanAffordBuffWithReservation(cost, remainingAP, effectiveReservedAP, isEssential))
                    continue;

                if (AllyStateCache.HasBuff(situation.Unit, buff)) continue;

                string reason;
                if (CombatAPI.CanUseAbilityOn(buff, target, out reason))
                {
                    remainingAP -= cost;
                    _plannedBuffGuids.Add(buffGuid);
                    Log.Planning.Info($"[DPS] Attack buff: {buff.Name}");
                    return PlannedAction.Buff(buff, situation.Unit, "Attack buff before strike", cost);
                }
            }

            return null;
        }

        private PlannedAction PlanSpecialAbilityWithCombo(Situation situation, ref float remainingAP,
            out AbilityData comboPrereqAbility, out AbilityData comboFollowUpAbility)
        {
            comboPrereqAbility = null;
            comboFollowUpAbility = null;

            if (situation.AvailableSpecialAbilities == null || situation.AvailableSpecialAbilities.Count == 0)
                return null;

            var enemies = situation.Enemies;
            if (enemies == null || enemies.Count == 0)
                return null;

            float currentAP = remainingAP;

            var allAttackAbilities = new List<AbilityData>();
            if (situation.AvailableAttacks != null)
                allAttackAbilities.AddRange(situation.AvailableAttacks);
            allAttackAbilities.AddRange(situation.AvailableSpecialAbilities);

            foreach (var ability in situation.AvailableSpecialAbilities)
            {
                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > currentAP) continue;

                foreach (var enemy in enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    if (CombatAPI.IsTargetImmuneToDamage(enemy, situation.Unit)) continue;

                    if (!SpecialAbilityHandler.CanUseSpecialAbilityEffectively(ability, enemy, enemies))
                    {
                        var prereq = SpecialAbilityHandler.GetComboPrerequisite(ability, enemy, allAttackAbilities);
                        if (prereq != null)
                        {
                            comboPrereqAbility = prereq;
                            comboFollowUpAbility = ability;
                            Log.Planning.Info($"[DPS] Phase 4.5: Combo detected - {prereq.Name} → {ability.Name}");
                            continue;
                        }
                        continue;
                    }

                    var targetWrapper = new TargetWrapper(enemy);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(ability, targetWrapper, out reason))
                    {
                        if (!CombatHelpers.IsAttackSafeForTarget(ability, situation.Unit, enemy, situation.Allies))
                        {
                            Log.Planning.Debug($"[DPS] Special ability ally safety blocked: {ability.Name} -> {enemy.CharacterName}");
                            continue;
                        }

                        remainingAP -= cost;

                        string abilityType = AbilityDatabase.IsDOTIntensify(ability) ? "DoT Intensify" :
                                            AbilityDatabase.IsChainEffect(ability) ? "Chain Effect" : "Special";

                        Log.Planning.Info($"[DPS] {abilityType}: {ability.Name} -> {enemy.CharacterName}");
                        return PlannedAction.Attack(ability, enemy, $"{abilityType} on {enemy.CharacterName}", cost);
                    }
                }
            }

            return null;
        }

        private PlannedAction PlanAttackWithPreferredAbility(Situation situation, ref float remainingAP,
            BaseUnitEntity preferTarget, AbilityData preferredAbility, HashSet<string> excludeTargetIds)
        {
            if (preferredAbility == null || preferTarget == null) return null;

            float cost = CombatAPI.GetAbilityAPCost(preferredAbility);
            if (cost > remainingAP) return null;

            if (excludeTargetIds != null && excludeTargetIds.Contains(preferTarget.UniqueId))
            {
                foreach (var enemy in situation.Enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    if (excludeTargetIds.Contains(enemy.UniqueId)) continue;
                    if (CombatAPI.IsTargetImmuneToDamage(enemy, situation.Unit)) continue;

                    var targetWrapper = new TargetWrapper(enemy);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(preferredAbility, targetWrapper, out reason))
                    {
                        remainingAP -= cost;
                        Log.Planning.Info($"[DPS] Preferred ability: {preferredAbility.Name} -> {enemy.CharacterName}");
                        return PlannedAction.Attack(preferredAbility, enemy, $"Combo prereq on {enemy.CharacterName}", cost);
                    }
                }
                return null;
            }

            var target = new TargetWrapper(preferTarget);
            string unavailReason;
            if (CombatAPI.CanUseAbilityOn(preferredAbility, target, out unavailReason))
            {
                remainingAP -= cost;
                Log.Planning.Info($"[DPS] Preferred ability: {preferredAbility.Name} -> {preferTarget.CharacterName}");
                return PlannedAction.Attack(preferredAbility, preferTarget, $"Combo prereq on {preferTarget.CharacterName}", cost);
            }

            return null;
        }

        #endregion

        #region Kill Seq vs AoE Competition (v3.10.0)

        private float CalculateKillValue(KillSimulator.KillSequence killSequence, Situation situation)
        {
            float baseScore = 60f;

            float efficiency = killSequence.APCost > 0 ? killSequence.TotalDamage / killSequence.APCost : 0f;
            float efficiencyScore = Math.Min(efficiency / 5f, 20f);

            float aoeBonus = 0f;
            foreach (var ability in killSequence.Abilities)
            {
                float radius = CombatAPI.GetAoERadius(ability);
                if (radius > 0)
                {
                    int additionalEnemies = 0;
                    foreach (var enemy in situation.Enemies)
                    {
                        if (enemy == null || !enemy.IsConscious) continue;
                        if (enemy == killSequence.Target) continue;
                        if (CombatCache.GetDistanceInTiles(killSequence.Target, enemy) <= radius)
                            additionalEnemies++;
                    }
                    aoeBonus += additionalEnemies * 15f;
                }
            }

            float total = baseScore + efficiencyScore + aoeBonus;
            if (Main.IsDebugEnabled)
                Log.Planning.Debug($"[DPS] KillValue: base={baseScore:F0} + eff={efficiencyScore:F1} + aoe={aoeBonus:F0} = {total:F0}");
            return total;
        }

        private float EstimateAoEValue(Situation situation)
        {
            int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
            float bestValue = 0f;
            string bestAbilityName = null;
            int bestClusterCount = 0;

            foreach (var aoeAbility in situation.AvailableAoEAttacks)
            {
                float apCost = CombatAPI.GetAbilityAPCost(aoeAbility);
                if (apCost > situation.CurrentAP) continue;

                float aoERadius = CombatAPI.GetAoERadius(aoeAbility);
                if (aoERadius <= 0) aoERadius = 5f;

                var clusters = ClusterDetector.FindClusters(situation.Enemies, aoERadius);

                foreach (var cluster in clusters)
                {
                    if (cluster.Count < minEnemies) continue;

                    float totalDamageValue = 0f;
                    foreach (var enemy in cluster.Enemies)
                    {
                        if (enemy == null || !enemy.IsConscious) continue;

                        var (minDmg, maxDmg, _) = CombatAPI.GetDamagePrediction(aoeAbility, enemy);
                        float avgDmg = (minDmg + maxDmg) / 2f;
                        float enemyHP = CombatAPI.GetActualHP(enemy);
                        if (enemyHP <= 0) continue;

                        float damageRatio = avgDmg / enemyHP;
                        if (damageRatio >= 0.8f) totalDamageValue += 40f;
                        else if (damageRatio >= 0.5f) totalDamageValue += 25f;
                        else totalDamageValue += damageRatio * 30f;
                    }

                    float perEnemyBase = 25f * cluster.Count;
                    float apEfficiency = apCost > 0 ? Math.Min(totalDamageValue / apCost, 20f) : 0f;

                    float value = perEnemyBase + totalDamageValue + apEfficiency;
                    if (value > bestValue)
                    {
                        bestValue = value;
                        bestAbilityName = aoeAbility.Name;
                        bestClusterCount = cluster.Count;
                    }
                }
            }

            if (bestValue > 0 && Main.IsDebugEnabled)
                Log.Planning.Debug($"[DPS] AoEValue: best={bestAbilityName} hitting {bestClusterCount} enemies, value={bestValue:F0}");

            return bestValue;
        }

        /// <summary>
        ///
        ///
        /// </summary>
        private int CountAoEConfirmedKills(Situation situation)
        {
            if (situation?.AvailableAoEAttacks == null || situation.AvailableAoEAttacks.Count == 0)
                return 0;

            int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
            int maxKills = 0;

            foreach (var aoeAbility in situation.AvailableAoEAttacks)
            {
                float apCost = CombatAPI.GetAbilityAPCost(aoeAbility);
                if (apCost > situation.CurrentAP) continue;

                float aoERadius = CombatAPI.GetAoERadius(aoeAbility);
                if (aoERadius <= 0) aoERadius = 5f;

                var clusters = ClusterDetector.FindClusters(situation.Enemies, aoERadius);

                foreach (var cluster in clusters)
                {
                    if (cluster.Count < minEnemies) continue;

                    int killsInCluster = 0;
                    foreach (var enemy in cluster.Enemies)
                    {
                        if (enemy == null || !enemy.IsConscious) continue;

                        var (minDmg, maxDmg, _) = CombatAPI.GetDamagePrediction(aoeAbility, enemy);
                        float avgDmg = (minDmg + maxDmg) / 2f;
                        float enemyHP = CombatAPI.GetActualHP(enemy);
                        if (enemyHP <= 0) continue;

                        if (avgDmg >= enemyHP * 0.95f)
                            killsInCluster++;
                    }

                    if (killsInCluster > maxKills)
                        maxKills = killsInCluster;
                }
            }

            if (maxKills >= 2 && Main.IsDebugEnabled)
                Log.Planning.Debug($"[DPS] AoE multi-kill detected: {maxKills} confirmed kills available");

            return maxKills;
        }

        #endregion
    }
}
