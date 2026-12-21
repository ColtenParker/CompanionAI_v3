using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.Diagnostics;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Post-Plan Validation (v3.8.68)

        protected int ValidateAndRemoveUnreachableAttacks(
            List<PlannedAction> actions,
            Situation situation,
            ref bool didPlanAttack,
            ref float remainingAP)
        {
            // Walk the plan in order: each attack is checked from where the unit stands when it is cast
            // (attack-then-retreat from here, move-then-attack from the destination).
            var node = situation.Unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
            bool moved = false;
            var invalidAttacks = new List<PlannedAction>();

            foreach (var action in actions)
            {
                if (action.Type == ActionType.Move && action.MoveDestination.HasValue)
                {
                    node = action.MoveDestination.Value.GetNearestNodeXZ() as CustomGridNodeBase;
                    moved = true;
                    continue;
                }
                if (action.Type != ActionType.Attack && action.Type != ActionType.Debuff) continue;
                if (action.Ability == null) continue;

                // node == null: position unknown (off the grid, or after a gap closer) - checked for real when it executes
                if (node != null && action.Target?.Entity is BaseUnitEntity targetEntity
                    && !CombatAPI.CanTargetFromPosition(action.Ability, node, targetEntity, out string reason))
                {
                    invalidAttacks.Add(action);
                    Log.Planning.Warn($"[{RoleName}] Attack validation FAILED: {action.Ability.Name} -> {targetEntity.CharacterName} " +
                        $"({reason}, from {(moved ? "move destination" : "current position")})");
                    continue;
                }

                if (AbilityDatabase.IsGapCloser(action.Ability))
                {
                    node = action.MoveDestination.HasValue
                        ? action.MoveDestination.Value.GetNearestNodeXZ() as CustomGridNodeBase : null;
                    moved = true;
                }
            }

            if (invalidAttacks.Count == 0) return 0;

            foreach (var invalid in invalidAttacks)
            {
                actions.Remove(invalid);
                remainingAP += invalid.APCost;
                Log.Planning.Info($"[{RoleName}] ★ Removed unreachable attack: {invalid.Ability?.Name} -> {invalid.Target?.Entity?.ToString() ?? "?"}");
            }

            didPlanAttack = CollectionHelper.Any(actions, a => a.Type == ActionType.Attack);

            if (!didPlanAttack)
            {
                CollectionHelper.FillWhere(actions, _tempActions,
                    a => a.Type == ActionType.Buff && a.Ability != null && IsPreAttackBuff(a.Ability));

                for (int bi = 0; bi < _tempActions.Count; bi++)
                {
                    var buff = _tempActions[bi];
                    actions.Remove(buff);
                    remainingAP += buff.APCost;
                    Log.Planning.Info($"[{RoleName}] ★ Removed orphaned pre-attack buff: {buff.Ability?.Name} (no attacks remaining)");
                }
            }

            return invalidAttacks.Count;
        }

        private static bool IsPreAttackBuff(AbilityData ability)
        {
            var timing = AbilityDatabase.GetTiming(ability);
            return timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.RighteousFury;
        }

        protected TacticalEvaluation EvaluateTacticalOptions(Situation situation)
        {
            if (!TacticalOptionEvaluator.ShouldEvaluate(situation))
                return null;

            bool needsRetreat = ShouldRetreat(situation);
            var result = TacticalOptionEvaluator.Evaluate(situation, needsRetreat, RoleName);
            if (result != null)
                CombatReportCollector.Instance.LogPhase($"TacticalEval: {result}");
            return result;
        }

        /// <summary>
        /// AttackThenRetreat → deferRetreat=true
        /// </summary>
        protected PlannedAction ApplyTacticalStrategy(
            TacticalEvaluation eval,
            Situation situation,
            out bool shouldMoveBeforeAttack,
            out bool shouldDeferRetreat)
        {
            shouldMoveBeforeAttack = false;
            shouldDeferRetreat = false;

            if (eval == null || !eval.WasEvaluated)
                return null;

            switch (eval.ChosenStrategy)
            {
                case TacticalStrategy.AttackFromCurrent:
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] TacticalStrategy: AttackFromCurrent (hittable={eval.ExpectedHittableCount})");
                    break;

                case TacticalStrategy.MoveToAttack:
                    shouldMoveBeforeAttack = true;
                    if (eval.MoveDestination.HasValue)
                    {
                        RecalculateHittableFromDestination(situation, eval.MoveDestination.Value);
                        Log.Planning.Info($"[{RoleName}] TacticalStrategy: MoveToAttack → ({eval.MoveDestination.Value.x:F1},{eval.MoveDestination.Value.z:F1}), hittable={eval.ExpectedHittableCount}");
                        return PlannedAction.Move(eval.MoveDestination.Value,
                            $"Tactical pre-attack move (hittable: {eval.ExpectedHittableCount})");
                    }
                    break;

                case TacticalStrategy.AttackThenRetreat:
                    shouldDeferRetreat = true;
                    Log.Planning.Info($"[{RoleName}] TacticalStrategy: AttackThenRetreat (attack first, retreat after)");
                    break;

                case TacticalStrategy.MoveOnly:
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] TacticalStrategy: MoveOnly (no attack possible)");
                    break;
            }

            return null;
        }

        /// <summary>
        ///
        ///
        /// </summary>
        protected void RecalculateHittableFromDestination(Situation situation, Vector3 destination)
        {
            var destNode = destination.GetNearestNodeXZ() as CustomGridNodeBase;
            if (destNode == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] RecalculateHittable: destination node not found");
                return;
            }

            var unit = situation.Unit;
            int oldCount = situation.HittableEnemies.Count;
            _sharedOldHittable.Clear();
            _sharedOldHittable.AddRange(situation.HittableEnemies);

            _sharedNewHittable.Clear();

            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                if (CombatAPI.IsTargetImmuneToDamage(enemy, situation.Unit)) continue;

                bool canHit = false;
                foreach (var attack in situation.AvailableAttacks)
                {
                    if (CombatHelpers.ShouldExcludeFromAttack(attack, false)) continue;

                    string reason;
                    if (CombatAPI.CanTargetFromPosition(attack, destNode, enemy, out reason))
                    {
                        if (!CombatAPI.IsPointTargetAbility(attack))
                        {
                            float rangeTiles = CombatAPI.GetAbilityRangeInTiles(attack);
                            float distTiles = CombatAPI.GetDistanceInTiles(destination, enemy);
                            if (distTiles > rangeTiles)
                                continue;
                        }

                        if (AbilityDatabase.IsDangerousAoE(attack))
                        {
                            var patternInfo = CombatAPI.GetPatternInfo(attack);
                            if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                            {
                                float distTiles = CombatAPI.GetDistanceInTiles(destination, enemy);
                                if (distTiles > patternInfo.Radius)
                                    continue;
                            }
                        }

                        if (!CombatHelpers.IsAttackSafeForTargetFromPosition(
                            attack, destNode.Vector3Position, situation.Unit, enemy, situation.Allies))
                            continue;

                        canHit = true;
                        break;
                    }
                }

                if (canHit)
                    _sharedNewHittable.Add(enemy);
            }

            situation.HittableEnemies.Clear();
            for (int i = 0; i < _sharedNewHittable.Count; i++)
                situation.HittableEnemies.Add(_sharedNewHittable[i]);

            if (situation.BestTarget != null && !_sharedNewHittable.Contains(situation.BestTarget))
            {
                var oldBest = situation.BestTarget;
                situation.BestTarget = _sharedNewHittable.Count > 0 ? _sharedNewHittable[0] : null;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] BestTarget changed after move: {oldBest.CharacterName} → {situation.BestTarget?.CharacterName ?? "null"}");
            }

            Log.Planning.Info($"[{RoleName}] ★ RecalculateHittable from ({destination.x:F1},{destination.z:F1}): {oldCount} → {_sharedNewHittable.Count} hittable");

            if (_sharedNewHittable.Count < oldCount)
            {
                int logged = 0;
                foreach (var enemy in _sharedOldHittable)
                {
                    if (!_sharedNewHittable.Contains(enemy))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Lost target after move: {enemy.CharacterName}");
                        if (++logged >= 3) break;
                    }
                }
            }
        }

        #endregion
    }
}
