using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    public class PlannedAction
    {
        public const string GROUP_KILL_SEQUENCE = "KillSeq_";
        public const string GROUP_COMBO = "Combo_";

        public ActionType Type { get; set; }

        public AbilityData Ability { get; set; }

        public TargetWrapper Target { get; set; }

        public Vector3? MoveDestination { get; set; }

        public bool IsEvacuationMove { get; set; }

        public float APCost { get; set; }

        public string Reason { get; set; }

        public int Priority { get; set; }

        public bool IsFamiliarTarget { get; set; }

        public List<TargetWrapper> AllTargets { get; set; }

        public bool RequiresEnemyOccupancy { get; set; } = true;

        /// <summary>
        /// The rest of the turn depends on this action's outcome (enemies pulled, AP costs changed): once it succeeds
        /// the orchestrator cancels the plan so the next tick plans afresh from the new situation.
        /// </summary>
        public bool ReplanAfter { get; set; }

        /// <summary>
        /// A landing-damage leap that lands next to no enemy as a step of a chain toward one.
        /// The chain needs a fresh plan after landing, so nothing that ends the turn may follow it in the same plan.
        /// </summary>
        public bool IsChainLeap { get; set; }

        public string GroupTag { get; set; }

        public GroupFailurePolicy FailurePolicy { get; set; }

        public int WeaponSetIndex { get; set; } = -1;

        public BaseUnitEntity ReservedTarget { get; set; }

        public bool IsExecuted { get; set; }

        public bool? WasSuccessful { get; set; }

        #region Factory Methods

        public static PlannedAction Buff(AbilityData ability, BaseUnitEntity self, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Buff,
                Ability = ability,
                Target = new TargetWrapper(self),
                APCost = apCost,
                Reason = reason,
                Priority = 10
            };
        }

        public static PlannedAction Attack(AbilityData ability, BaseUnitEntity target, string reason, float apCost)
        {
            var patternType = CombatAPI.GetPatternType(ability);
            bool isActuallyDirectional = CombatAPI.GetActualIsDirectional(ability);

            if (CombatAPI.IsPointTargetAbility(ability) && !isActuallyDirectional && !ability.IsMelee)
            {
                Log.Engine.Debug($"[PlannedAction] Attack auto-converted to PositionalAttack: {ability.Name} (Point-target ability, non-directional)");
                return PositionalAttack(ability, target.Position, reason, apCost);
            }

            if (isActuallyDirectional)
            {
                Log.Engine.Debug($"[PlannedAction] Directional pattern kept as unit target: {ability.Name} (PatternType={patternType}, IsDirectional=true)");
            }

            return new PlannedAction
            {
                Type = ActionType.Attack,
                Ability = ability,
                Target = new TargetWrapper(target),
                APCost = apCost,
                Reason = reason,
                Priority = 50
            };
        }

        public static PlannedAction Reload(AbilityData ability, BaseUnitEntity self, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Reload,
                Ability = ability,
                Target = new TargetWrapper(self),
                APCost = apCost,
                Reason = "Reload weapon",
                Priority = 5
            };
        }

        public static PlannedAction Heal(AbilityData ability, BaseUnitEntity target, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Heal,
                Ability = ability,
                Target = new TargetWrapper(target),
                APCost = apCost,
                Reason = reason,
                Priority = 1
            };
        }

        public static PlannedAction Move(Vector3 destination, string reason)
        {
            return new PlannedAction
            {
                Type = ActionType.Move,
                MoveDestination = destination,
                APCost = 0,
                Reason = reason,
                Priority = 20
            };
        }

        public static PlannedAction Debuff(AbilityData ability, BaseUnitEntity target, string reason, float apCost)
        {
            if (CombatAPI.IsPointTargetAbility(ability))
            {
                Log.Engine.Debug($"[PlannedAction] Debuff auto-converted to PositionalDebuff: {ability.Name} (Point-target ability)");
                return PositionalDebuff(ability, target.Position, reason, apCost);
            }

            return new PlannedAction
            {
                Type = ActionType.Debuff,
                Ability = ability,
                Target = new TargetWrapper(target),
                APCost = apCost,
                Reason = reason,
                Priority = 30
            };
        }

        public static PlannedAction PositionalDebuff(AbilityData ability, Vector3 position, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Debuff,
                Ability = ability,
                Target = new TargetWrapper(position),
                APCost = apCost,
                Reason = reason,
                Priority = 28
            };
        }

        public static PlannedAction Support(AbilityData ability, BaseUnitEntity target, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Support,
                Ability = ability,
                Target = new TargetWrapper(target),
                APCost = apCost,
                Reason = reason,
                Priority = 15
            };
        }

        public static PlannedAction PositionalBuff(AbilityData ability, Vector3 position, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Support,
                Ability = ability,
                Target = new TargetWrapper(position),
                APCost = apCost,
                Reason = reason,
                Priority = 12
            };
        }

        public static PlannedAction PositionalAttack(AbilityData ability, Vector3 position, string reason, float apCost, bool requiresEnemyOccupancy = true)
        {
            return new PlannedAction
            {
                Type = ActionType.Attack,
                Ability = ability,
                Target = new TargetWrapper(position),
                APCost = apCost,
                Reason = reason,
                Priority = 25,
                RequiresEnemyOccupancy = requiresEnemyOccupancy
            };
        }

        public static PlannedAction MultiTargetAttack(AbilityData ability, List<TargetWrapper> allTargets, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Attack,
                Ability = ability,
                Target = allTargets?.Count > 0 ? allTargets[0] : null,
                AllTargets = allTargets,
                APCost = apCost,
                Reason = reason,
                Priority = 25
            };
        }

        public static PlannedAction PositionalHeal(AbilityData ability, Vector3 position, string reason, float apCost)
        {
            return new PlannedAction
            {
                Type = ActionType.Heal,
                Ability = ability,
                Target = new TargetWrapper(position),
                APCost = apCost,
                Reason = reason,
                Priority = 2
            };
        }

        public static PlannedAction WeaponSwitch(int targetSetIndex, string reason)
        {
            return new PlannedAction
            {
                Type = ActionType.WeaponSwitch,
                WeaponSetIndex = targetSetIndex,
                APCost = 0,
                Reason = reason,
                Priority = 35
            };
        }

        public static PlannedAction EndTurn(string reason = "No more actions available")
        {
            return new PlannedAction
            {
                Type = ActionType.EndTurn,
                Reason = reason,
                Priority = 100
            };
        }

        #endregion

        public override string ToString()
        {
            if (Type == ActionType.EndTurn)
            {
                return $"[EndTurn] ({Reason})";
            }

            if (Type == ActionType.Move)
            {
                return $"[Move] -> {MoveDestination?.ToString() ?? "unknown"} ({Reason})";
            }

            if (Type == ActionType.WeaponSwitch)
            {
                return $"[WeaponSwitch] -> Set {WeaponSetIndex} ({Reason})";
            }

            string targetName = Target?.Entity is BaseUnitEntity unit ? unit.CharacterName : "point";
            string groupInfo = GroupTag != null ? $" [G:{GroupTag}]" : "";
            return $"[{Type}] {Ability?.Name ?? "?"} -> {targetName}{groupInfo} ({Reason})";
        }
    }

    public enum ActionType
    {
        Buff,

        Move,

        Attack,

        Reload,

        Heal,

        Support,

        Debuff,

        Special,

        WeaponSwitch,

        EndTurn
    }

    public enum GroupFailurePolicy
    {
        SkipRemainingInGroup = 0,

        ContinueGroup = 1
    }
}
