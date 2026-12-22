using System;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Levelup.Obsolete.Blueprints.Spells;

namespace CompanionAI_v3.Data
{
    // ═══════════════════════════════════════════════════════════════════════════
    // ═══════════════════════════════════════════════════════════════════════════

    public static class EffectMasks
    {
        public const SpellDescriptor DOT = SpellDescriptor.Fire | SpellDescriptor.Acid |
            SpellDescriptor.Poison | SpellDescriptor.Bleed;

        public const SpellDescriptor HardCC = SpellDescriptor.Stun | SpellDescriptor.Paralysis |
            SpellDescriptor.Sleep | SpellDescriptor.Petrified;

        public const SpellDescriptor SoftCC = SpellDescriptor.Fear | SpellDescriptor.Confusion |
            SpellDescriptor.Blindness | SpellDescriptor.Daze | SpellDescriptor.Charm |
            SpellDescriptor.MovementImpairing;

        public const SpellDescriptor AllCC = HardCC | SoftCC;

        public const SpellDescriptor Debuffs = SpellDescriptor.Sickened | SpellDescriptor.Shaken |
            SpellDescriptor.Fatigue | SpellDescriptor.Exhausted | SpellDescriptor.Nauseated |
            SpellDescriptor.Frightened | SpellDescriptor.Staggered | SpellDescriptor.Curse |
            SpellDescriptor.StatDebuff;

        public const SpellDescriptor Dangerous = SpellDescriptor.PsychicPhenomena | SpellDescriptor.Death;

        public const SpellDescriptor Elemental = SpellDescriptor.Fire | SpellDescriptor.Cold |
            SpellDescriptor.Electricity | SpellDescriptor.Acid | SpellDescriptor.Sonic;
    }

    public enum AbilityTiming
    {
        Normal,

        PreCombatBuff,

        PreAttackBuff,

        PostFirstAction,

        TurnEnding,

        Finisher,

        SelfDamage,

        DangerousAoE,

        Debuff,

        HeroicAct,

        DesperateMeasure,

        Taunt,

        Reload,

        Healing,

        GapCloser,

        Emergency,

        RighteousFury,

        [System.Obsolete("Dead code - never returned by AutoDetectTiming or used in DB entries")]
        StackingBuff,

        DOTIntensify,

        ChainEffect,

        PositionalBuff,

        Stratagem,

        Marker,

        FamiliarOnly,

        /// <summary>Never used by the AI on its own: drawbacks it cannot weigh (self-harm, lasting debuffs), out-of-combat effects (respec), or abilities the game casts by itself as part of another one</summary>
        ManualOnly,

        /// <summary>Has a drawback: planned only by DrawbackAbilityPlanner / NavigatorComboPlanner, which weigh it</summary>
        DrawbackGated,

        CrowdControl,

        Grenade,
    }

    [Flags]
    public enum AbilityFlags : long
    {
        None = 0,
        SingleUse = 1L << 0,
        RequiresLowHP = 1L << 1,
        Dangerous = 1L << 2,
        SelfTargetOnly = 1L << 3,
        EnemyTarget = 1L << 4,
        AllyTarget = 1L << 5,
        PointTarget = 1L << 6,
        IsAoE = 1L << 7,
        IsPsychic = 1L << 8,
        IsWeaponAttack = 1L << 9,
        IsConsumable = 1L << 10,
        OncePerTurn = 1L << 11,
        RequiresBurstAttack = 1L << 12,
        IsDefensiveStance = 1L << 13,
        IsReloadAbility = 1L << 14,
        IsTauntAbility = 1L << 15,
        IsFinisherAbility = 1L << 16,

        IsNavigator = 1L << 17,
        IsGrenade = 1L << 18,
        IsTrap = 1L << 19,
        IsDrug = 1L << 20,
        HasDOT = 1L << 21,
        HasCC = 1L << 22,
        HasDebuff = 1L << 23,
        IsMelee = 1L << 24,
        IsRanged = 1L << 25,
        IsBurst = 1L << 26,
        IsScatter = 1L << 27,
        IsSingleShot = 1L << 28,
        HasMinRange = 1L << 29,
        IsFreeAction = 1L << 30,
        HasPsychicPhenomena = 1L << 31,
        IsRetreatCapable = 1L << 32,
        IsDefensiveBuff = 1L << 33,
        IsOffensiveBuff = 1L << 34,
        IsCautiousApproach = 1L << 35,
        IsConfidentApproach = 1L << 36,
        DamagesAdjacentOnLanding = 1L << 37, // Leap whose landing damages adjacent enemies (Death From Above): a landing with no adjacent enemy wastes the charge
        AttacksOnStepNextToEnemy = 1L << 39, // Area attack on cast and on each step into a cell next to an enemy (Unchained Punishment): Characters/Classes/Zealot/StepAttackGate decides when
        DrawsFireOnDamage = 1L << 38, // Self buff that taunts every enemy the caster then damages (Ardour): Characters/Classes/Zealot/ArdourRule decides per turn
        PaysPerAttack = 1L << 40, // Self buff whose whole value is the attacks made under it this turn (Firearm Mastery): BuffPlanner casts it only with more than one finishing shot's work
    }

    public enum AttackCategory
    {
        Normal,

        SingleTarget,

        Burst,

        Scatter,

        AoE,

        GapCloser,

        Melee,
    }

    public class AbilityClassificationData
    {
        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public AbilityTag Tag { get; set; }

        public WarhammerAbilityParamsSource ParamsSource { get; set; }

        public SpellDescriptor SpellDescriptor { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public AttackAbilityType? AttackType { get; set; }

        public bool IsMelee { get; set; }
        public bool IsRanged { get; set; }
        public bool IsScatter { get; set; }
        public bool IsBurst { get; set; }
        public bool IsSingleShot { get; set; }
        public bool IsAoE { get; set; }
        public bool IsCharge { get; set; }
        public bool IsMoveUnit { get; set; }
        public int BurstCount { get; set; }
        public int AoERadius { get; set; }
        public string PatternType { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public AbilityRange Range { get; set; }
        public int RangeCells { get; set; }
        public int MinRangeCells { get; set; }
        public int CustomRange { get; set; }
        public bool CanTargetEnemies { get; set; }
        public bool CanTargetFriends { get; set; }
        public bool CanTargetSelf { get; set; }
        public bool CanTargetPoint { get; set; }
        public bool CanTargetDead { get; set; }
        public TargetType AoETargets { get; set; }
        public bool NeedLoS { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public AbilityEffectOnUnit EffectOnAlly { get; set; }
        public AbilityEffectOnUnit EffectOnEnemy { get; set; }
        public bool NotOffensive { get; set; }
        public bool IsWeaponAbility { get; set; }
        public bool IsPsykerAbility { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public bool IsHeroicAct { get; set; }
        public bool IsDesperateMeasure { get; set; }
        public bool IsStratagem { get; set; }
        public bool IsMomentum { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public int APCost { get; set; }
        public bool IsFreeAction { get; set; }
        public int CooldownRounds { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public int UsingInThreateningArea { get; set; }

        // ═══════════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════════

        public bool HasDOT => (SpellDescriptor & EffectMasks.DOT) != 0;

        public bool HasCC => (SpellDescriptor & EffectMasks.AllCC) != 0;

        public bool HasHardCC => (SpellDescriptor & EffectMasks.HardCC) != 0;

        public bool HasDebuff => (SpellDescriptor & EffectMasks.Debuffs) != 0;

        public bool HasDangerousEffect => (SpellDescriptor & EffectMasks.Dangerous) != 0;

        public bool IsPsychic => IsPsykerAbility ||
            (ParamsSource & WarhammerAbilityParamsSource.PsychicPower) != 0;

        public bool IsNavigator => (ParamsSource & WarhammerAbilityParamsSource.NavigatorPower) != 0;

        public bool IsGrenade => Tag == AbilityTag.ThrowingGrenade;

        public bool IsDrug => Tag == AbilityTag.UsingCombatDrug;

        public bool IsTrap => Tag == AbilityTag.Trap;


        public bool WillCauseAOO => UsingInThreateningArea == 0;  // BlueprintAbility.UsingInThreateningAreaType.WillCauseAOO

        public bool CanUseWithoutAOO => UsingInThreateningArea == 1;  // BlueprintAbility.UsingInThreateningAreaType.CanUseWithoutAOO

        public bool CannotUseInThreatArea => UsingInThreateningArea == 2;  // BlueprintAbility.UsingInThreateningAreaType.CannotUse

        public bool IsSafeInThreatArea => UsingInThreateningArea == 1;

        public AttackCategory Category
        {
            get
            {
                if (IsCharge || IsMoveUnit) return AttackCategory.GapCloser;
                if (IsMelee && !IsAoE) return AttackCategory.Melee;
                if (IsAoE || AoERadius > 0 || !string.IsNullOrEmpty(PatternType)) return AttackCategory.AoE;
                if (IsScatter) return AttackCategory.Scatter;
                if (IsBurst) return AttackCategory.Burst;
                if (IsSingleShot) return AttackCategory.SingleTarget;
                return AttackCategory.Normal;
            }
        }

        public AbilityFlags ComputedFlags
        {
            get
            {
                var flags = AbilityFlags.None;

                if (CanTargetSelf && !CanTargetEnemies && !CanTargetFriends) flags |= AbilityFlags.SelfTargetOnly;
                if (CanTargetEnemies) flags |= AbilityFlags.EnemyTarget;
                if (CanTargetFriends) flags |= AbilityFlags.AllyTarget;
                if (CanTargetPoint) flags |= AbilityFlags.PointTarget;

                if (IsAoE || AoERadius > 0) flags |= AbilityFlags.IsAoE;
                if (IsPsychic) flags |= AbilityFlags.IsPsychic;
                if (IsWeaponAbility) flags |= AbilityFlags.IsWeaponAttack;
                if (IsNavigator) flags |= AbilityFlags.IsNavigator;
                if (IsGrenade) flags |= AbilityFlags.IsGrenade;
                if (IsTrap) flags |= AbilityFlags.IsTrap;
                if (IsDrug) flags |= AbilityFlags.IsDrug;

                if (HasDOT) flags |= AbilityFlags.HasDOT;
                if (HasCC) flags |= AbilityFlags.HasCC;
                if (HasDebuff) flags |= AbilityFlags.HasDebuff;
                if (HasDangerousEffect) flags |= AbilityFlags.HasPsychicPhenomena;
                if (EffectOnAlly == AbilityEffectOnUnit.Harmful) flags |= AbilityFlags.Dangerous;

                if (IsMelee) flags |= AbilityFlags.IsMelee;
                if (IsRanged) flags |= AbilityFlags.IsRanged;
                if (IsBurst) flags |= AbilityFlags.IsBurst;
                if (IsScatter) flags |= AbilityFlags.IsScatter;
                if (IsSingleShot) flags |= AbilityFlags.IsSingleShot;

                if (MinRangeCells > 0) flags |= AbilityFlags.HasMinRange;
                if (IsFreeAction) flags |= AbilityFlags.IsFreeAction;

                return flags;
            }
        }
    }
}
