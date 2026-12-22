using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Execution
{
    public class ActionExecutor
    {
        private readonly Dictionary<string, TargetSnapshot> _targetSnapshots = new Dictionary<string, TargetSnapshot>();

        private class TargetSnapshot
        {
            public BaseUnitEntity Target { get; set; }
            public float HPBefore { get; set; }
            public bool WasAlive { get; set; }
        }

        public ExecutionResult Execute(PlannedAction action, Situation situation)
        {
            if (action == null)
            {
                return ExecutionResult.EndTurn("No action");
            }

            Log.Engine.Debug($"[Executor] Executing: {action}");

            try
            {
                switch (action.Type)
                {
                    case ActionType.Buff:
                    case ActionType.Attack:
                    case ActionType.Heal:
                    case ActionType.Debuff:
                    case ActionType.Support:
                    case ActionType.Special:
                    case ActionType.Reload:
                        return ExecuteAbility(action, situation);

                    case ActionType.Move:
                        var moveResult = ExecuteMove(action, situation);
                        if (situation?.Unit != null)
                        {
                            CombatCache.InvalidateCaster(situation.Unit);
                            MovementAPI.ClearEvaluationCache();
                        }
                        return moveResult;

                    case ActionType.WeaponSwitch:
                        return ExecuteWeaponSwitch(action, situation);

                    case ActionType.EndTurn:
                        return ExecutionResult.EndTurn(action.Reason);

                    default:
                        return ExecutionResult.Failure($"Unknown action type: {action.Type}");
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[Executor] Error executing {action.Type}: {ex.Message}");
                return ExecutionResult.Failure($"Execution error: {ex.Message}");
            }
        }

        private ExecutionResult ExecuteWeaponSwitch(PlannedAction action, Situation situation)
        {
            var unit = situation?.Unit;
            int targetSet = action.WeaponSetIndex;

            if (unit == null || targetSet < 0 || targetSet > 1)
                return ExecutionResult.Failure("Invalid weapon switch parameters");

            if (unit.Body.CurrentHandEquipmentSetIndex == targetSet)
            {
                Log.Engine.Info($"[Executor] Weapon switch skipped — already on Set {targetSet}");
                return ExecutionResult.Continue();
            }

            CombatAPI.SwitchWeaponSet(unit, targetSet);

            var turnState = Core.TurnOrchestrator.Instance?.GetCurrentTurnState();
            if (turnState != null)
                turnState.PendingWeaponSwitchTarget = targetSet;

            CombatCache.ClearAll();
            MovementAPI.ClearEvaluationCache();

            Log.Engine.Info($"[Executor] ★ Weapon switch executed: {unit.CharacterName} -> Set {targetSet}");
            return ExecutionResult.Waiting("Weapon switch queued");
        }

        private ExecutionResult ExecuteAbility(PlannedAction action, Situation situation)
        {
            var ability = action.Ability;
            var target = action.Target;

            if (ability == null)
            {
                return ExecutionResult.Failure("Ability is null");
            }

            if (action.IsFamiliarTarget)
            {
                var caster = ability.Caster as BaseUnitEntity;
                var freshFamiliar = FamiliarAPI.GetFamiliar(caster);
                if (freshFamiliar != null)
                {
                    if (action.Type == ActionType.Attack || action.Type == ActionType.Debuff)
                    {
                        var validEnemies = situation?.Enemies?.FindAll(e => e != null && e.IsConscious);
                        float abilityAoE = CombatAPI.GetAoERadius(ability);
                        float checkRadius = (abilityAoE > 0) ? abilityAoE : FamiliarPositioner.EFFECT_RADIUS_TILES;
                        int enemiesNearRaven = validEnemies != null
                            ? FamiliarAPI.CountEnemiesInRadius(freshFamiliar.Position, checkRadius, validEnemies)
                            : 0;

                        if (enemiesNearRaven < 1)
                        {
                            Log.Engine.Info($"[Executor] ★ Warp Relay SKIPPED - Raven at ({freshFamiliar.Position.x:F1}, {freshFamiliar.Position.z:F1}) " +
                                $"has 0 enemies in range ({checkRadius:F1} tiles" + (abilityAoE > 0 ? $", AoE={abilityAoE:F1}" : ", generic") + ")");
                            return ExecutionResult.Failure("No enemies near familiar for Warp Relay");
                        }
                        Log.Engine.Debug($"[Executor] Warp Relay check OK: {enemiesNearRaven} enemies near Raven (radius={checkRadius:F1} tiles)");
                    }

                    if (CombatAPI.IsPointTargetAbility(ability))
                    {
                        target = new TargetWrapper(freshFamiliar.Position);
                        Log.Engine.Debug($"[Executor] Familiar target re-resolved to POSITION: ({freshFamiliar.Position.x:F1}, {freshFamiliar.Position.y:F1}, {freshFamiliar.Position.z:F1})");
                    }
                    else
                    {
                        target = new TargetWrapper(freshFamiliar);
                        Log.Engine.Debug($"[Executor] Familiar target re-resolved to UNIT: {freshFamiliar.CharacterName}");
                    }
                }
                else
                {
                    Log.Engine.Warn($"[Executor] Familiar target stale and cannot be re-resolved");
                    return ExecutionResult.Failure("Familiar not available");
                }
            }

            if (target == null)
            {
                return ExecutionResult.Failure("Target is null");
            }

            if (CombatAPI.IsAbilityOnCooldownWithGroups(ability))
            {
                Log.Engine.Warn($"[Executor] Ability skipped (group cooldown): {ability.Name}");
                return ExecutionResult.Failure($"Group cooldown: {ability.Name}");
            }

            List<string> unavailableReasons;
            if (!CombatAPI.IsAbilityAvailable(ability, out unavailableReasons))
            {
                string reasons = string.Join(", ", unavailableReasons);
                Log.Engine.Warn($"[Executor] Ability unavailable: {ability.Name} - {reasons}");
                return ExecutionResult.Failure($"Ability unavailable: {reasons}");
            }

            var casterUnit = ability.Caster as BaseUnitEntity;
            var targetUnit = target.Entity as BaseUnitEntity;

            if ((action.Type == ActionType.Attack || action.Type == ActionType.Debuff) && targetUnit != null)
            {
                if (targetUnit.LifeState.IsDead)
                {
                    Log.Engine.Warn($"[Executor] ★ Target already dead: {ability.Name} -> {targetUnit.CharacterName}");
                    return ExecutionResult.Failure($"Target is dead");
                }
                if (!targetUnit.IsConscious)
                {
                    Log.Engine.Warn($"[Executor] ★ Target unconscious: {ability.Name} -> {targetUnit.CharacterName}");
                    return ExecutionResult.Failure($"Target is unconscious");
                }
            }

            bool needsReachabilityCheck =
                targetUnit != null && casterUnit != null && targetUnit != casterUnit;

            if (needsReachabilityCheck
                && casterUnit != null && targetUnit != null
                && (action.AllTargets == null || action.AllTargets.Count == 0))
            {
                if (!CombatAPI.CanReachTargetFromPosition(ability, casterUnit.Position, targetUnit))
                {
                    Log.Engine.Warn($"[Executor] ★ Execution-time reachability FAILED: {ability.Name} -> {targetUnit.CharacterName} from ({casterUnit.Position.x:F1}, {casterUnit.Position.z:F1})");
                    return ExecutionResult.Failure($"Target unreachable from current position");
                }
                Log.Engine.Debug($"[Executor] Execution-time reachability OK: {ability.Name} -> {targetUnit.CharacterName}");
            }

            if (action.Type == ActionType.Attack
                && casterUnit != null && targetUnit != null
                && (action.AllTargets == null || action.AllTargets.Count == 0))
            {
                var allies = CombatAPI.GetAllies(casterUnit);
                if (allies != null && !AoESafetyChecker.IsAoESafeForUnitTarget(ability, casterUnit, targetUnit, allies))
                {
                    Log.Engine.Warn($"[Executor] Execution-time ally safety FAILED: {ability.Name} -> {targetUnit.CharacterName} from ({casterUnit.Position.x:F1}, {casterUnit.Position.z:F1}) — plan↔execute drift");
                    return ExecutionResult.Failure($"AoE unsafe at execution position");
                }
            }

            if (action.Type == ActionType.Attack
                && casterUnit != null && targetUnit == null
                && !action.IsFamiliarTarget
                && action.RequiresEnemyOccupancy
                && (action.AllTargets == null || action.AllTargets.Count == 0)
                && target.Point.sqrMagnitude > 0.001f)
            {
                var liveEnemies = situation?.Enemies?.FindAll(e => e != null && e.IsConscious);
                if (liveEnemies != null
                    && CombatAPI.TryCountUnitsInPattern(ability, target.Point, casterUnit.Position, casterUnit,
                        liveEnemies, null, out int enemiesInPattern, out _)
                    && enemiesInPattern == 0)
                {
                    Log.Engine.Warn($"[Executor] Point AoE aborted: {ability.Name} at ({target.Point.x:F1}, {target.Point.z:F1}) no longer hits any enemy — plan↔execute drift");
                    return ExecutionResult.Failure("No enemies in AoE pattern at target point");
                }

                var allies = CombatAPI.GetAllies(casterUnit);
                if (allies != null && !AoESafetyChecker.IsAoESafe(ability, casterUnit, target.Point, allies))
                {
                    Log.Engine.Warn($"[Executor] Execution-time ally safety FAILED: {ability.Name} at point ({target.Point.x:F1}, {target.Point.z:F1}) from ({casterUnit.Position.x:F1}, {casterUnit.Position.z:F1}) — plan↔execute drift");
                    return ExecutionResult.Failure($"AoE unsafe at execution position");
                }
            }

            BaseUnitEntity scatterIntendedTarget = null;
            if (action.Type == ActionType.Attack
                && casterUnit != null && targetUnit != null
                && (action.AllTargets == null || action.AllTargets.Count == 0)
                && AoESafetyChecker.TryGetScatterAimPoint(ability, casterUnit, targetUnit, out var scatterAim))
            {
                // Straight at the unit the burst would hit allies: aim at the nearby point that spares them.
                Log.Engine.Info($"[Executor] Scatter aim: {ability.Name} -> {targetUnit.CharacterName} cast at ({scatterAim.x:F1}, {scatterAim.z:F1}) to spare allies");
                target = new TargetWrapper(scatterAim);
                scatterIntendedTarget = targetUnit;
            }

            if (action.AllTargets == null || action.AllTargets.Count == 0)
            {
                string reason;
                if (!CombatAPI.CanUseAbilityOn(ability, target, out reason))
                {
                    Log.Engine.Warn($"[Executor] Ability blocked: {ability.Name} - {reason}");
                    return ExecutionResult.Failure(reason);
                }
            }

            // A burst re-aimed at a point still counts as an attack on the unit it was planned against.
            var targetEntity = target.Entity as BaseUnitEntity ?? scatterIntendedTarget;
            if (action.Type == ActionType.Attack && targetEntity != null)
            {
                string targetId = targetEntity.UniqueId;
                _targetSnapshots[targetId] = new TargetSnapshot
                {
                    Target = targetEntity,
                    HPBefore = CombatCache.GetHPPercent(targetEntity),
                    WasAlive = !targetEntity.LifeState.IsDead
                };

                float estimatedDamage = CombatAPI.EstimateDamage(ability, targetEntity);
                if (estimatedDamage > 0)
                {
                    TeamBlackboard.Instance.RecordDamageDealt(estimatedDamage);
                    Log.Engine.Debug($"[Executor] Attack: {ability.Name} -> {targetEntity.CharacterName}, EstDmg={estimatedDamage:F0}");
                }

                if (casterUnit != null)
                {
                    TeamBlackboard.Instance.SetPreviousTarget(casterUnit.UniqueId, targetEntity);
                }
            }

            if (action.Type == ActionType.Attack || action.Type == ActionType.Debuff)
            {
                var cacheTarget = target.Entity as BaseUnitEntity ?? scatterIntendedTarget;
                if (cacheTarget != null)
                {
                    CombatCache.InvalidateTarget(cacheTarget);
                    MovementAPI.ClearEvaluationCache();
                }
            }

            if (action.Ability != null && AbilityDatabase.IsGapCloser(action.Ability))
            {
                var caster = action.Ability.Caster as BaseUnitEntity;
                if (caster != null)
                {
                    CombatCache.InvalidateCaster(caster);
                    MovementAPI.ClearEvaluationCache();
                }
            }

            if (action.Type == ActionType.Attack
                && action.RequiresEnemyOccupancy
                && PointTargetingHelper.ChargeLineHitsAnyEnemy(action.AllTargets, situation?.Enemies) == false)
            {
                Log.Engine.Warn($"[Executor] MultiTarget charge aborted: {ability.Name} P1→P2 line no longer hits any enemy — plan↔execute drift");
                return ExecutionResult.Failure("No enemies in charge path at execution");
            }

            if (action.AllTargets != null && action.AllTargets.Count > 0)
            {
                Log.Engine.Info($"[Executor] Cast MultiTarget: {ability.Name} ({action.AllTargets.Count} targets)");
                return ExecutionResult.CastAbilityMultiTarget(ability, action.AllTargets);
            }

            if (target.Point.sqrMagnitude > 0.001f && target.Entity == null)
            {
                var caster = ability.Caster as BaseUnitEntity;
                var targetNode = target.Point.GetNearestNodeXZ() as CustomGridNodeBase;
                Log.Engine.Debug($"[Executor] Point-target ability: {ability.Name}");
                Log.Engine.Debug($"[Executor]   Caster: {caster?.CharacterName} at ({caster?.Position.x:F1}, {caster?.Position.y:F1}, {caster?.Position.z:F1})");
                Log.Engine.Debug($"[Executor]   Target point: ({target.Point.x:F2}, {target.Point.y:F2}, {target.Point.z:F2})");
                if (targetNode != null)
                {
                    Log.Engine.Debug($"[Executor]   Target node: ({targetNode.XCoordinateInGrid}, {targetNode.ZCoordinateInGrid}), Walkable={targetNode.Walkable}");
                    Log.Engine.Debug($"[Executor]   Node position: ({targetNode.Vector3Position.x:F2}, {targetNode.Vector3Position.y:F2}, {targetNode.Vector3Position.z:F2})");

                    if (targetNode.TryGetUnit(out var occupant))
                    {
                        Log.Engine.Debug($"[Executor]   Node occupied by: {occupant?.CharacterName}");
                    }
                }
                else
                {
                    Log.Engine.Debug($"[Executor]   Target node: NULL (invalid position?)");
                }

                if (FamiliarAPI.HasFamiliar(caster))
                {
                    var familiar = FamiliarAPI.GetFamiliar(caster);
                    Log.Engine.Debug($"[Executor]   Familiar: {familiar?.CharacterName}, Conscious={familiar?.IsConscious}, Pos=({familiar?.Position.x:F1}, {familiar?.Position.y:F1}, {familiar?.Position.z:F1})");

                    if (familiar != null)
                    {
                        float distToTarget = UnityEngine.Vector3.Distance(familiar.Position, target.Point);
                        float supportRange = FamiliarAPI.GetRavenSupportRangeMeters(familiar);
                        bool withinRange = distToTarget <= supportRange;
                        Log.Engine.Debug($"[Executor]   Familiar distance to target: {distToTarget:F1}m ({CombatAPI.MetersToTiles(distToTarget):F1} tiles) " +
                            $"[support range={supportRange:F1}m, {(withinRange ? "OK" : "★ OUT OF RANGE")}]");
                    }
                }
            }

            Log.Engine.Info($"[Executor] Cast: {ability.Name} -> {GetTargetName(target)}");
            return ExecutionResult.CastAbility(ability, target);
        }

        public void CheckForKills()
        {
            foreach (var kvp in _targetSnapshots)
            {
                var snapshot = kvp.Value;
                if (snapshot.Target == null) continue;

                if (snapshot.WasAlive && snapshot.Target.LifeState.IsDead)
                {
                    TeamBlackboard.Instance.RecordKill(snapshot.Target);
                    Log.Engine.Info($"[Executor] ★ Kill confirmed: {snapshot.Target.CharacterName}");
                }
            }

            _targetSnapshots.Clear();
        }

        public void ClearSnapshots()
        {
            _targetSnapshots.Clear();
        }

        private ExecutionResult ExecuteMove(PlannedAction action, Situation situation)
        {
            if (!action.MoveDestination.HasValue)
            {
                return ExecutionResult.Failure("Move destination is null");
            }

            var destination = action.MoveDestination.Value;

            if (situation?.Unit != null)
            {
                try
                {
                    var currentNode = situation.Unit.Position.GetNearestNodeXZ();
                    var destNode = destination.GetNearestNodeXZ();
                    if (currentNode != null && destNode != null && currentNode == destNode)
                    {
                        Log.Engine.Info($"[Executor] Already at destination — skipping move");
                        return ExecutionResult.Continue();
                    }
                }
                catch { }
            }

            Log.Engine.Info($"[Executor] Move to: {destination}");
            return ExecutionResult.MoveTo(destination);
        }

        private string GetTargetName(TargetWrapper target)
        {
            if (target == null) return "null";

            if (target.Entity is Kingmaker.EntitySystem.Entities.BaseUnitEntity unit)
            {
                return unit.CharacterName;
            }

            if (target.Point.sqrMagnitude > 0.001f)
            {
                return $"Point({target.Point})";
            }

            return "unknown";
        }
    }
}
