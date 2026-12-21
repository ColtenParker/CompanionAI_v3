namespace CompanionAI_v3.Core
{
    public static class GameConstants
    {
        #region Timeouts & Limits

        public const int COMMAND_WAIT_TIMEOUT_FRAMES = 1800;

        public const int MAX_CONSECUTIVE_FAILURES = 3;

        public const int MAX_FALLBACK_REPLANS = 2;

        public const int MOVE_SETUP_FAILURES_BLOCK_MOVEMENT = 2;

        public const int MAX_MOVE_SETUP_FAILURES = 3;

        /// <summary>Casts the game may reject or interrupt in one turn before the turn ends.</summary>
        public const int MAX_CAST_FAILURES = 3;

        #endregion

        #region Thresholds

        public const float HP_CRITICAL_DROP_THRESHOLD = 20f;

        public const float AP_RECOVERY_EPSILON = 0.5f;

        public const int MIN_ADDITIONAL_HITTABLE_TARGETS = 2;

        #endregion
    }
}
