namespace CompanionAI_v3.Planning.Planners
{
    public enum MoveDecisionReason
    {
        None,

        Planned,

        NoMoveNeeded_Hittable,

        NoLivingEnemies,

        NoNearestEnemy,

        AlreadyAtOptimal,

        StayingPut_Hittable,

        NoSafePositionFound,

        ApproachCancelledBySafety,

        AllAbilitiesFiltered,

        CannotMove,

        GapCloserFailed,
    }

    public static class MoveDecisionTracker
    {
        public static MoveDecisionReason LastReason { get; private set; } = MoveDecisionReason.None;
        public static string LastReasonDetail { get; private set; } = "";

        public static void Set(MoveDecisionReason reason, string detail = null)
        {
            LastReason = reason;
            LastReasonDetail = detail ?? "";
        }

        public static void Reset()
        {
            LastReason = MoveDecisionReason.None;
            LastReasonDetail = "";
        }
    }
}
