namespace CompanionAI_v3.Core
{
    public enum ExecutionErrorType
    {
        Unknown = 0,

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        StrategistZonesCantOverlap = 100,

        AlreadyHasBuff = 101,

        BuffAlreadyActive = 102,

        TargetHasHigherBuff = 103,

        NotEnoughResources = 104,

        CasterMoved = 105,

        HasNoLosToTarget = 106,

        TargetUnreachable = 107,

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        TargetDead = 200,

        AbilityUnavailable = 201,

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        NoAPLeft = 300,

        AllActionsExhausted = 301
    }

    public static class ExecutionErrorTypeExtensions
    {
        public static ExecutionErrorType ParseFromReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return ExecutionErrorType.Unknown;

            if (reason.Contains("StrategistZonesCantOverlap"))
                return ExecutionErrorType.StrategistZonesCantOverlap;
            if (reason.Contains("AlreadyHasBuff"))
                return ExecutionErrorType.AlreadyHasBuff;
            if (reason.Contains("BuffAlreadyActive"))
                return ExecutionErrorType.BuffAlreadyActive;
            if (reason.Contains("TargetHasHigherBuff"))
                return ExecutionErrorType.TargetHasHigherBuff;
            if (reason.Contains("NotEnoughResources"))
                return ExecutionErrorType.NotEnoughResources;
            if (reason.Contains("CasterMoved"))
                return ExecutionErrorType.CasterMoved;
            if (reason.Contains("HasNoLosToTarget") || reason.Contains("No LOS"))
                return ExecutionErrorType.HasNoLosToTarget;
            if (reason.Contains("unreachable") || reason.Contains("Unreachable"))
                return ExecutionErrorType.TargetUnreachable;
            if (reason.Contains("cooldown") || reason.Contains("Cooldown"))
                return ExecutionErrorType.AlreadyHasBuff;
            if (reason.Contains("is null"))
                return ExecutionErrorType.TargetUnreachable;

            if (reason.Contains("TargetDead") || reason.Contains("target is dead"))
                return ExecutionErrorType.TargetDead;
            if (reason.Contains("AbilityUnavailable") || reason.Contains("not available"))
                return ExecutionErrorType.AbilityUnavailable;
            if (reason.Contains("unavailable") || reason.Contains("Unavailable"))
                return ExecutionErrorType.AbilityUnavailable;
            if (reason.Contains("unconscious") || reason.Contains("Unconscious"))
                return ExecutionErrorType.TargetDead;

            if (reason.Contains("NoAP") || reason.Contains("no AP"))
                return ExecutionErrorType.NoAPLeft;
            if (reason.Contains("AllActionsExhausted"))
                return ExecutionErrorType.AllActionsExhausted;

            return ExecutionErrorType.Unknown;
        }

        public static bool IsRecoverable(this ExecutionErrorType errorType)
        {
            return (int)errorType >= 100 && (int)errorType < 200;
        }

        public static bool RequiresReplan(this ExecutionErrorType errorType)
        {
            return (int)errorType >= 200 && (int)errorType < 300;
        }

        public static bool RequiresEndTurn(this ExecutionErrorType errorType)
        {
            return (int)errorType >= 300;
        }
    }
}
