using CompanionAI_v3.Planning;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Analysis
{
    /// <summary>
    /// Role-aware tuning for the aggressive profile (branch tune/aggressive).
    /// Attackers use the aggressive SC values; Support keeps allies alive first.
    /// </summary>
    public static class RoleTuning
    {
        /// <summary>Role in effect for this unit: the manual setting, or the auto-detected role.</summary>
        public static AIRole GetEffectiveRole(Situation situation)
        {
            var role = situation?.CharacterSettings?.Role ?? AIRole.Auto;
            if (role == AIRole.Auto && situation?.Unit != null)
                role = TurnPlanner.GetCachedRole(situation.Unit.UniqueId);
            return role;
        }

        public static bool IsSupport(Situation situation) => GetEffectiveRole(situation) == AIRole.Support;

        /// <summary>
        /// Heal threshold (ally HP %). Support never heals later than SC.SupportMinHealAtHPPercent,
        /// even though the default for everyone else is lower.
        /// </summary>
        public static float HealThreshold(Situation situation, float fallback)
        {
            float threshold = situation?.CharacterSettings?.HealAtHPPercent ?? fallback;
            if (IsSupport(situation) && threshold < SC.SupportMinHealAtHPPercent)
                threshold = SC.SupportMinHealAtHPPercent;
            return threshold;
        }

        public static float OpeningBuffMult(Situation situation) =>
            IsSupport(situation) ? SC.SupportOpeningPhaseBuffMult : SC.OpeningPhaseBuffMult;

        public static float CleanupBuffMult(Situation situation) =>
            IsSupport(situation) ? SC.SupportCleanupPhaseBuffMult : SC.CleanupPhaseBuffMult;
    }
}
