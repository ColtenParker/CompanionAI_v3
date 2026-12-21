using System;
using System.Collections.Generic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.Diagnostics;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Planning.Planners;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Common Methods (not delegated)

        protected static void ExcludePlannedAbilityGuid(PlannedAction action, Situation situation, HashSet<string> excludeAbilityGuids)
        {
            if (action?.Ability == null || excludeAbilityGuids == null) return;
            if (situation.HittableEnemies.Count <= 1) return;
            string guid = action.Ability.Blueprint?.AssetGuid?.ToString();
            if (!string.IsNullOrEmpty(guid)) excludeAbilityGuids.Add(guid);
        }

        protected PlannedAction PlanFinalAPUtilization(Situation situation, ref float remainingAP)
        {
            float turnEndingReservedAP = CalculateTurnEndingReservedAP(situation);
            float spendableAP = remainingAP - turnEndingReservedAP;

            if (spendableAP < 1f) return null;

            string unitId = situation.Unit.UniqueId;
            float currentAP = remainingAP;

            foreach (var buff in situation.AvailableBuffs)
            {
                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > spendableAP) continue;

                string abilityId = buff.Blueprint?.AssetGuid?.ToString();
                if (string.IsNullOrEmpty(abilityId)) continue;

                if (AbilityUsageTracker.WasUsedRecently(unitId, abilityId, 1000)) continue;

                if (_plannedBuffGuids.Contains(abilityId))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Phase 9: Skip {buff.Name} (already planned this turn)");
                    continue;
                }

                var timing = AbilityDatabase.GetTiming(buff);
                if (timing == AbilityTiming.PreAttackBuff ||
                    timing == AbilityTiming.HeroicAct ||
                    timing == AbilityTiming.RighteousFury ||
                    timing == AbilityTiming.SelfDamage ||
                    CombatAPI.IsSelfDamagingAbility(buff))
                    continue;

                if (AbilityDatabase.IsTurnEnding(buff)) continue;

                var selfTarget = new TargetWrapper(situation.Unit);
                string reason;
                if (CombatAPI.CanUseAbilityOn(buff, selfTarget, out reason))
                {
                    remainingAP -= cost;
                    _plannedBuffGuids.Add(abilityId);
                    Log.Planning.Info($"[{RoleName}] Phase 9: Final buff - {buff.Name}");
                    return PlannedAction.Buff(buff, situation.Unit, "Final AP buff", cost);
                }
            }

            if (situation.NearestEnemy != null && situation.AvailableDebuffs != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                foreach (var debuff in situation.AvailableDebuffs)
                {
                    float cost = CombatAPI.GetAbilityAPCost(debuff);
                    if (cost > spendableAP) continue;

                    string abilityId = debuff.Blueprint?.AssetGuid?.ToString();
                    if (string.IsNullOrEmpty(abilityId)) continue;

                    if (AbilityUsageTracker.WasUsedRecently(unitId, abilityId, 1000)) continue;

                    if (_plannedBuffGuids.Contains(abilityId))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Phase 9: Skip debuff {debuff.Name} (already planned this turn)");
                        continue;
                    }

                    var target = new TargetWrapper(situation.NearestEnemy);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(debuff, target, out reason))
                    {
                        if (!CombatHelpers.IsAttackSafeForTarget(debuff, situation.Unit, situation.NearestEnemy, situation.Allies))
                        {
                            Log.Planning.Info($"[{RoleName}] Phase 9: Final debuff SKIPPED (AoE unsafe): {debuff.Name} -> {situation.NearestEnemy.CharacterName}");
                            continue;
                        }

                        if (!CombatAPI.WillPointCastReachTarget(debuff, situation.Unit, situation.NearestEnemy))
                        {
                            Log.Planning.Info($"[{RoleName}] Phase 9: Final debuff SKIPPED (target not in pattern): {debuff.Name} -> {situation.NearestEnemy.CharacterName}");
                            continue;
                        }

                        remainingAP -= cost;
                        _plannedBuffGuids.Add(abilityId);
                        Log.Planning.Info($"[{RoleName}] Phase 9: Final debuff - {debuff.Name} -> {situation.NearestEnemy.CharacterName}");
                        return PlannedAction.Attack(debuff, situation.NearestEnemy, "Final AP debuff", cost);
                    }
                }
            }

            if (situation.NearestEnemy != null && situation.AvailableMarkers != null
                && situation.HasHittableEnemies
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                string targetId = situation.NearestEnemy.UniqueId;
                foreach (var marker in situation.AvailableMarkers)
                {
                    float cost = CombatAPI.GetAbilityAPCost(marker);
                    if (cost > spendableAP) continue;

                    string abilityId = marker.Blueprint?.AssetGuid?.ToString();
                    if (string.IsNullOrEmpty(abilityId)) continue;

                    string usageKey = $"{abilityId}:{targetId}";
                    if (AbilityUsageTracker.WasUsedRecently(unitId, usageKey, 5000))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Phase 9: Skipping {marker.Name} - already used on {situation.NearestEnemy.CharacterName}");
                        continue;
                    }

                    if (AbilityUsageTracker.WasUsedRecently(unitId, abilityId, 1000)) continue;

                    if (_plannedBuffGuids.Contains(abilityId))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Phase 9: Skip marker {marker.Name} (already planned this turn)");
                        continue;
                    }

                    var target = new TargetWrapper(situation.NearestEnemy);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(marker, target, out reason))
                    {
                        if (!CombatHelpers.IsAttackSafeForTarget(marker, situation.Unit, situation.NearestEnemy, situation.Allies))
                        {
                            Log.Planning.Info($"[{RoleName}] Phase 9: Final marker SKIPPED (AoE unsafe): {marker.Name} -> {situation.NearestEnemy.CharacterName}");
                            continue;
                        }

                        remainingAP -= cost;
                        _plannedBuffGuids.Add(abilityId);
                        Log.Planning.Info($"[{RoleName}] Phase 9: Final marker - {marker.Name} -> {situation.NearestEnemy.CharacterName}");
                        return PlannedAction.Buff(marker, situation.NearestEnemy, "Final AP marker", cost);
                    }
                }
            }

            return null;
        }

        protected PlannedAction PlanPreemptiveRetreatForClearMPAbility(Situation situation, float remainingAP, ref float remainingMP)
        {
            if (situation.HasMovedThisTurn || !situation.CanMove || situation.CurrentMP <= 0)
                return null;

            var clearMPAbility = CollectionHelper.FirstOrDefault(situation.AvailableAttacks,
                a => CombatAPI.AbilityClearsMPAfterUse(a, situation.Unit));

            if (clearMPAbility == null) return null;

            // The retreat only serves the ability: pointless if the plan can no longer afford it
            if (CombatAPI.GetAbilityAPCost(clearMPAbility) > remainingAP) return null;

            if (!UtilityScorer.ShouldMoveBeforeClearMPAbility(situation, clearMPAbility))
                return null;

            var retreatAction = MovementPlanner.PlanRetreat(situation);
            var retreatDest = retreatAction?.MoveDestination ?? retreatAction?.Target?.Point;
            if (retreatDest.HasValue && !CanReachAnyEnemyFrom(clearMPAbility, retreatDest.Value, situation))
            {
                // A short cone (Lidless Stare) cast from a retreat spot hits nothing: cast it from here instead
                Log.Planning.Info($"[{RoleName}] Preemptive retreat skipped: {clearMPAbility.Name} could not reach an enemy from there");
                return null;
            }
            if (retreatAction != null)
            {
                Log.Planning.Info($"[{RoleName}] ★ Preemptive retreat before {clearMPAbility.Name} (ClearMPAfterUse)");
                remainingMP = 0f;
            }

            return retreatAction;
        }

        /// <summary>True if an enemy is within the ability's reach (pattern radius for directional AoEs) from the position.</summary>
        private static bool CanReachAnyEnemyFrom(AbilityData ability, UnityEngine.Vector3 position, Situation situation)
        {
            float reach = CombatAPI.GetActualIsDirectional(ability)
                ? CombatAPI.GetAoERadius(ability)
                : CombatAPI.GetAbilityRangeInTiles(ability);
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;
                if (CombatAPI.MetersToTiles(UnityEngine.Vector3.Distance(position, enemy.Position)) <= reach) return true;
            }
            return false;
        }

        protected bool ShouldPrioritizeSafetyForClearMPAbility(Situation situation)
        {
            bool hasClearMPAbility = CollectionHelper.Any(situation.AvailableAttacks,
                a => CombatAPI.AbilityClearsMPAfterUse(a, situation.Unit));

            if (!hasClearMPAbility) return false;

            float safetyWeight = UtilityScorer.GetRoleSafetyWeight(situation);
            if (safetyWeight < 0.4f) return false;

            return situation.IsInDanger || situation.NearestEnemyDistanceTiles < situation.MinSafeDistance;
        }

        protected List<PlannedAction> PlanPostAttackActions(Situation situation, ref float remainingAP, bool skipMove = false)
        {
            var actions = new List<PlannedAction>();

            if (!situation.HasAttackedThisTurn)
                return actions;

            if (remainingAP >= 1f && situation.NearestEnemy != null && situation.AvailableDebuffs.Count > 0
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                var debuff = PlanDebuff(situation, situation.NearestEnemy, ref remainingAP);
                if (debuff != null) actions.Add(debuff);
            }

            if (remainingAP >= 1f && !situation.HasHittableEnemies)
            {
                var defensiveBuff = PlanDefensiveBuff(situation, ref remainingAP);
                if (defensiveBuff != null) actions.Add(defensiveBuff);
            }

            if (!skipMove && !situation.HasHittableEnemies && situation.HasLivingEnemies &&
                situation.CanMove && situation.AllowPostAttackMove && !situation.PrefersRanged)
            {
                var moveAction = PlanMoveToEnemy(situation);
                if (moveAction != null) actions.Add(moveAction);
            }

            return actions;
        }

        /// <summary>
        ///
        /// </summary>
        protected void HandleHittableMismatch(Situation situation, bool didPlanAttack, AttackPhaseContext attackContext)
        {
            if (didPlanAttack || !situation.HasHittableEnemies) return;

            int mismatchCount = situation.HittableEnemies.Count;
            Log.Planning.Info($"[{RoleName}] ★ Hittable mismatch: {mismatchCount} marked hittable but no attack possible - correcting");

            situation.HittableEnemies.Clear();

            if (situation.PrefersRanged)
                situation.NeedsReposition = true;

            if (situation.HasMovedThisTurn && situation.HasAttackedThisTurn)
                situation.AllowPostAttackMove = true;

            if (attackContext != null)
                attackContext.HittableMismatch = true;
        }

        protected float CalculateReservedAPForPostMoveAttack(Situation situation)
        {
            if (situation.HasHittableEnemies) return 0f;
            if (!situation.CanMove) return 0f;
            if (!situation.HasLivingEnemies) return 0f;

            float distanceToNearest = situation.NearestEnemyDistance;
            float movementRangeMeters = CombatAPI.TilesToMeters(situation.CurrentMP);

            float reachMeters = Math.Max(10f, CombatAPI.TilesToMeters(situation.WeaponRange.EffectiveRange));
            if (distanceToNearest > movementRangeMeters + reachMeters) return 0f;

            float defaultAttackCost = situation.PrefersRanged ? DEFAULT_RANGED_ATTACK_COST : DEFAULT_MELEE_ATTACK_COST;
            float attackCost = defaultAttackCost;

            if (situation.PrimaryAttack != null)
            {
                float primaryCost = CombatAPI.GetAbilityAPCost(situation.PrimaryAttack);
                if (primaryCost >= 1f)
                {
                    attackCost = primaryCost;
                }
            }
            else if (situation.AvailableAttacks.Count > 0)
            {
                float maxCost = 0f;
                bool prefersRanged = situation.PrefersRanged;
                for (int i = 0; i < situation.AvailableAttacks.Count; i++)
                {
                    var a = situation.AvailableAttacks[i];
                    if (a == null) continue;
                    if (AbilityDatabase.IsReload(a) || AbilityDatabase.IsTurnEnding(a)) continue;
                    if (prefersRanged ? a.IsMelee : !a.IsMelee) continue;
                    float cost = CombatAPI.GetAbilityAPCost(a);
                    if (cost >= 1f && cost > maxCost) maxCost = cost;
                }
                if (maxCost > 0f) attackCost = maxCost;
            }

            return Math.Max(attackCost, defaultAttackCost);
        }

        protected float CalculateTurnEndingReservedAP(Situation situation)
        {
            if (situation.AvailableBuffs == null || situation.AvailableBuffs.Count == 0)
                return 0f;

            float minCost = float.MaxValue;
            for (int i = 0; i < situation.AvailableBuffs.Count; i++)
            {
                var buff = situation.AvailableBuffs[i];
                if (!AbilityDatabase.IsTurnEnding(buff)) continue;
                if (CombatAPI.IsAbilityOnCooldownWithGroups(buff)) continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost < minCost) minCost = cost;
            }

            return minCost == float.MaxValue ? 0f : minCost;
        }

        protected APBudget CreateAPBudget(Situation situation, float remainingAP, float masterMinAttackAP = 0f)
        {
            var budget = new APBudget
            {
                TotalAP = remainingAP,
                PostMoveReserved = CalculateReservedAPForPostMoveAttack(situation),
                TurnEndingReserved = CalculateTurnEndingReservedAP(situation),
                MasterMinAttackReserved = masterMinAttackAP
            };
            CombatReportCollector.Instance.LogPhase(budget.ToString());
            return budget;
        }

        protected float CalculateMasterMinAttackAP(Situation situation)
        {
            if (situation.AvailableAttacks == null || situation.AvailableAttacks.Count == 0)
                return 0f;

            float minCost = float.MaxValue;
            for (int i = 0; i < situation.AvailableAttacks.Count; i++)
            {
                float cost = CombatAPI.GetAbilityAPCost(situation.AvailableAttacks[i]);
                if (cost < minCost) minCost = cost;
            }
            return minCost == float.MaxValue ? 0f : minCost;
        }

        protected bool ValidateFocusTarget(Situation situation, TurnState turnState, string roleTag)
        {
            string focusTargetId = turnState.GetContext<string>(StrategicContextKeys.FocusTargetId, null);
            if (focusTargetId == null) return true;

            for (int i = 0; i < situation.HittableEnemies.Count; i++)
            {
                if (situation.HittableEnemies[i].UniqueId == focusTargetId)
                    return true;
            }
            Log.Planning.Info($"[{roleTag}] Strategy: Previous FocusTarget {focusTargetId} no longer hittable — re-evaluating");
            return false;
        }

        protected TurnStrategy EvaluateOrReuseStrategy(
            Situation situation, TurnState turnState,
            ref APBudget budget, string roleTag,
            Settings.AIRole role = Settings.AIRole.DPS)
        {
            TurnStrategy strategy = turnState.GetContext<TurnStrategy>(
                StrategicContextKeys.TurnStrategyKey, default(TurnStrategy));

            bool previousValid = strategy != null
                && situation.HasHittableEnemies
                && situation.BestTarget != null
                && strategy.ExpectedTotalDamage > 0;

            if (previousValid && !ValidateFocusTarget(situation, turnState, roleTag))
                previousValid = false;

            if (previousValid)
            {
                budget.StrategyPostActionReserved = strategy.ReservedAPForPostAction;
                Log.Planning.Info($"[{roleTag}] Strategy: Reusing previous ({strategy.Sequence}, dmg={strategy.ExpectedTotalDamage:F0})");
                return strategy;
            }

            if (situation.HasHittableEnemies &&
                TeamBlackboard.Instance.CurrentTactic != TacticalSignal.Retreat)
            {
                strategy = TurnStrategyPlanner.Evaluate(situation, role);
                if (strategy != null)
                {
                    turnState.SetContext(StrategicContextKeys.TurnStrategyKey, strategy);
                    if (situation.BestTarget != null)
                        turnState.SetContext(StrategicContextKeys.FocusTargetId, situation.BestTarget.UniqueId);

                    string objective = strategy.PrioritizesKillSequence ? "Kill"
                        : strategy.ShouldPrioritizeAoE ? "AoE" : "Attack";
                    turnState.SetContext(StrategicContextKeys.TacticalObjective, objective);

                    budget.StrategyPostActionReserved = strategy.ReservedAPForPostAction;
                    Log.Planning.Info($"[{roleTag}] Strategy: {strategy.Sequence} (dmg={strategy.ExpectedTotalDamage:F0}, objective={objective})");
                }
                return strategy;
            }

            return null;
        }

        protected int CountNearbyEnemies(Situation situation, float range)
        {
            return CollectionHelper.CountWhere(situation.Enemies, e =>
                !e.LifeState.IsDead &&
                CombatAPI.GetDistance(situation.Unit, e) <= range);
        }

        protected TurnPriority DeterminePriority(List<PlannedAction> actions, Situation situation)
        {
            if (actions.Count == 0) return TurnPriority.EndTurn;

            var firstAction = actions[0];

            switch (firstAction.Type)
            {
                case ActionType.Heal:
                    return TurnPriority.Emergency;
                case ActionType.Reload:
                    return TurnPriority.Reload;
                case ActionType.Move:
                    if (situation.IsInDanger) return TurnPriority.Retreat;
                    return TurnPriority.MoveAndAttack;
                case ActionType.Buff:
                    return TurnPriority.BuffedAttack;
                case ActionType.Attack:
                    return TurnPriority.DirectAttack;
                default:
                    return TurnPriority.EndTurn;
            }
        }

        protected string DetermineReasoning(List<PlannedAction> actions, Situation situation)
        {
            if (actions.Count == 0) return "No actions available";

            var sb = new System.Text.StringBuilder(64);
            ActionType lastType = (ActionType)(-1);
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].Type != lastType)
                {
                    if (sb.Length > 0) sb.Append(" -> ");
                    sb.Append(actions[i].Type.ToString());
                    lastType = actions[i].Type;
                }
            }
            return sb.ToString();
        }

        protected string GetEndTurnReason(Situation situation)
        {
            if (!situation.HasLivingEnemies) return "No enemies";
            if (situation.CurrentAP < 1f) return "No AP";
            if (situation.AvailableAttacks.Count == 0) return "No attacks available";
            if (!situation.HasHittableEnemies) return "No hittable targets";

            return "No valid actions";
        }

        #endregion
    }
}
