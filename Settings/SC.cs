namespace CompanionAI_v3.Settings
{
    /// <summary>
    ///
    /// </summary>
    internal static class SC
    {
        public const bool  EnableFrameSpreadEval = true;
        public const float FrameSpreadBudgetMs   = 12f;
        public const int   FrameSpreadMaxFrames  = 600;

        public const float EmergencyHealHP        = 30f;
        public const float FinisherTargetHP       = 40f;
        public const float HealPriorityHP         = 50f;
        public const float SkipBuffBelowHP        = 40f;
        public const float SafeDistance           = 7f;
        public const float DangerDistance         = 5f;
        public const float OneHitKillRatio        = 0.95f;
        public const float TwoHitKillRatio        = 0.5f;
        public const float DesperatePhaseHP       = 35f;
        public const float DesperateSelfHP        = 25f;
        public const int   CleanupEnemyCount      = 3;
        public const float SelfDamageMinHP        = 80f;
        public const float SelfDamageDefaultHPThreshold = 40f;
        public const float KillPriorityDisabledMultiplier = 0.33f;
        public const float ThreatProximity        = 5f;
        public const float HealPriorityLow        = 25f;
        public const float HealPriorityMid        = 50f;
        public const float HealPriorityHigh       = 75f;
        public const float LowThreatHP            = 30f;
        public const float OpeningPhaseMinAP      = 3f;
        public const float PreAttackBuffMinHP     = 50f;

        public const float LethalityWeight    = 0.3f;
        public const float ProximityWeight    = 0.4f;
        public const float HealerRoleBonus    = 0.15f;
        public const float CasterRoleBonus    = 0.1f;
        public const float RangedWeaponBonus  = 0.05f;
        public const float ThreatMaxDistance  = 30f;

        public const float OpeningPhaseBuffMult          = 1.1f;
        public const float CleanupPhaseBuffMult          = 0.5f;
        // Support keeps the original buff weighting and never heals later than 50% HP (see Analysis/RoleTuning.cs)
        public const float SupportOpeningPhaseBuffMult   = 1.3f;
        public const float SupportCleanupPhaseBuffMult   = 0.7f;
        public const float SupportMinHealAtHPPercent     = 50f;
        public const float DesperateNonDefMult           = 0.5f;
        public const float PreCombatOpeningBonus         = 30f;
        public const float PreCombatCleanupPenalty       = 20f;
        public const float PreAttackHittableBonus        = 25f;
        public const float PreAttackNoEnemyPenalty       = 25f;
        public const float EmergencyDesperateBonus       = 40f;
        public const float EmergencyNonDesperatePenalty  = 20f;
        public const float TauntNearEnemiesBonus         = 25f;
        public const float TauntFewEnemiesPenalty        = 15f;

        public const float BuffAttackSynergy      = 25f;
        public const float MoveAttackSynergy      = 10f;
        public const float MultiAttackPerAttack   = 10f;
        public const float DefenseRetreatSynergy  = 15f;
        public const float KillConfirmSynergy     = 45f;
        public const float AlmostKillSynergy      = 20f;

        public const float ClearMPDangerBase   = 60f;
        public const float AoEBonusPerEnemy    = 15f;
        public const float InertiaBonus        = 25f;
        public const float HardCCExploitBonus  = 15f;
        public const float DOTFollowUpBonus    = 8f;

        public const float AoEEnemyHitScore         = 10000f;
        public const float AoEPlayerAllyPenaltyMult = 2.0f;
        public const float AoENpcAllyPenaltyMult    = 1.0f;
        public const float AoECasterSelfPenaltyMult = 2.0f;
        public const float AoEClusterNpcAllyPenalty = 20f;

        public const int AoEMinEnemiesForAlternateAoE = 2;

        public const float HPCostThreshold        = 40f;
        public const float DefaultMeleeAttackCost = 2f;
        public const float DefaultRangedAttackCost = 2f;
        public const int   MaxAttacksPerPlan      = 10;
        public const int   MaxPositionalBuffs     = 3;

        public const float MastiffApprehendMaxReachTiles = 15f;
        public const float MastiffProtectMaxHP           = 50f;

        public const float LowDamageThreshold        = 5f;
        public const float LowDamagePenalty           = 30f;
        public const float LowDamageAttackPenalty     = 40f;

        public const float OverwatchMovePenalty       = 15f;
        public const float OverwatchEstimatedRange    = 15f;

        public const float PositionRangeOptimalBonus  = 55f;  // rangeFit 1.0 → +25 (55-30), 0.0 → -30 (0-30)
        public const float PositionRangeBasePenalty   = 30f;

        public const float CCResistanceHighThreshold = 70f;

        public const float FlankingPositionBonus     = 8f;
        public const float FlankingMeleeBonus        = 15f;
        public const float TargetFlankingBonus       = 12f;
        public const float ExposeWeaknessMinArmor    = 15f;
        public const float VersatilityDiversityBonus = 20f;

        public const float GrenadeOutOfRangePenalty  = 60f;

        public const int   PlasmaOverheatDangerRank     = 2;
        public const float PlasmaOverheatPenaltyPerRank = 40f;

        public const float FallbackWeaponRange   = 15f;
        public const float FallbackEstimateDamage = 15f;

        public const bool UseNativePattern = true;


        public const float NonHittableBypassRatio = 1.2f;
    }
}
