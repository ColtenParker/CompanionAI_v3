using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_v3.Core
{
    public class ExecutionResult
    {
        public ResultType Type { get; private set; }
        public AbilityData Ability { get; private set; }
        public TargetWrapper Target { get; private set; }
        public Vector3? Destination { get; private set; }
        public string Reason { get; private set; }

        public List<TargetWrapper> AllTargets { get; private set; }

        private ExecutionResult() { }

        #region Factory Methods

        public static ExecutionResult CastAbility(AbilityData ability, TargetWrapper target)
        {
            return new ExecutionResult
            {
                Type = ResultType.CastAbility,
                Ability = ability,
                Target = target,
                Reason = $"Cast {ability?.Name} on {target?.Entity?.ToString() ?? "point"}"
            };
        }

        public static ExecutionResult CastAbilityMultiTarget(AbilityData ability, List<TargetWrapper> allTargets)
        {
            return new ExecutionResult
            {
                Type = ResultType.CastAbility,
                Ability = ability,
                Target = allTargets?.Count > 0 ? allTargets[0] : null,
                AllTargets = allTargets,
                Reason = $"Cast {ability?.Name} (MultiTarget: {allTargets?.Count ?? 0} targets)"
            };
        }

        public static ExecutionResult MoveTo(Vector3 destination)
        {
            return new ExecutionResult
            {
                Type = ResultType.MoveTo,
                Destination = destination,
                Reason = $"Move to {destination}"
            };
        }

        public static ExecutionResult EndTurn(string reason = "No more actions")
        {
            return new ExecutionResult
            {
                Type = ResultType.EndTurn,
                Reason = reason
            };
        }

        public static ExecutionResult Failure(string reason)
        {
            return new ExecutionResult
            {
                Type = ResultType.Failure,
                Reason = reason
            };
        }

        public static ExecutionResult Continue()
        {
            return new ExecutionResult
            {
                Type = ResultType.Continue,
                Reason = "Continue to next action"
            };
        }

        public static ExecutionResult Waiting(string reason = "Waiting for command completion")
        {
            return new ExecutionResult
            {
                Type = ResultType.Waiting,
                Reason = reason
            };
        }

        #endregion

        public override string ToString()
        {
            return $"[{Type}] {Reason}";
        }
    }

    public enum ResultType
    {
        CastAbility,

        MoveTo,

        EndTurn,

        Failure,

        Continue,

        Waiting
    }
}
