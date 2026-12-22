using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Analysis
{
    public class Situation
    {
        #region Unit State

        public BaseUnitEntity Unit { get; set; }

        public float HPPercent { get; set; }

        public float CurrentAP { get; set; }

        public float CurrentMP { get; set; }

        public bool CanMove { get; set; }

        public bool CanAct { get; set; }

        public bool IsExtraTurn { get; set; }

        #endregion

        #region Settings

        public CharacterSettings CharacterSettings { get; set; }

        public RangePreference RangePreference { get; set; }

        public float MinSafeDistance { get; set; }

        #endregion

        #region Weapon & Ammo

        public bool NeedsReload { get; set; }

        public bool HasRangedWeapon { get; set; }

        public bool HasMeleeWeapon { get; set; }

        public int CurrentAmmo { get; set; }

        public int MaxAmmo { get; set; }

        public CombatAPI.WeaponRangeProfile WeaponRange { get; set; }

        public float BlendedAttackRange { get; set; }

        public int CurrentWeaponSetIndex { get; set; }

        public Data.WeaponSetAnalyzer.WeaponSetAbilities[] WeaponSetData { get; set; }

        public List<AbilityData> AlternateSetAttacks { get; set; } = new List<AbilityData>();

        public List<AbilityData> AlternateSetAoEAttacks { get; set; } = new List<AbilityData>();

        public bool WeaponRotationAvailable { get; set; }

        public bool HasWeaponSwitchBonus { get; set; }

        #endregion

        #region Battlefield

        public List<BaseUnitEntity> Enemies { get; set; } = new List<BaseUnitEntity>();

        public List<BaseUnitEntity> Allies { get; set; } = new List<BaseUnitEntity>();

        public List<BaseUnitEntity> CombatantAllies { get; set; } = new List<BaseUnitEntity>();

        public float NearestEnemyDistance { get; set; }

        public float NearestEnemyDistanceTiles => CombatAPI.MetersToTiles(NearestEnemyDistance);

        public BaseUnitEntity NearestEnemy { get; set; }

        public BaseUnitEntity MostWoundedAlly { get; set; }

        #endregion

        #region Target Analysis

        public List<BaseUnitEntity> HittableEnemies { get; set; } = new List<BaseUnitEntity>();

        public List<BaseUnitEntity> MeleeHittableEnemies { get; set; } = new List<BaseUnitEntity>();

        public int NormalHittableCount { get; set; }

        public BaseUnitEntity BestTarget { get; set; }

        public bool CanKillBestTarget { get; set; }

        public float BestHittableScore { get; set; }
        public float BestNonHittableScore { get; set; }
        public BaseUnitEntity BestNonHittableEnemy { get; set; }

        public EnemyTargetingMap TargetingMap { get; set; }

        #endregion

        #region Threat Analysis (v3.1.25)

        public int AlliesUnderThreat { get; set; }

        public int EnemiesTargetingAllies { get; set; }

        public bool IsInEnemyOverwatchZone { get; set; }

        public int EnemyOverwatchCount { get; set; }

        #endregion

        #region Position Analysis

        public bool IsInDanger { get; set; }

        public bool IsInDamagingAoE { get; set; }

        public bool IsInPsychicNullZone { get; set; }

        public bool NeedsAoEEvacuation => IsInDamagingAoE || IsInPsychicNullZone;

        public bool HasCover { get; set; }

        public bool NeedsReposition { get; set; }

        public float AvgAllyDistanceToNearestEnemy { get; set; }

        public PredictedEnemyMoves PredictedMoves { get; set; }

        #endregion

        #region Formation Helpers

        public float GetForwardOffsetFromAllies(UnityEngine.Vector3 pos)
        {
            if (AvgAllyDistanceToNearestEnemy <= 0f || Enemies == null || Enemies.Count == 0)
                return 0f;

            float myDistToNearestEnemy = float.MaxValue;
            foreach (var enemy in Enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                float d = UnityEngine.Vector3.Distance(pos, enemy.Position);
                if (d < myDistToNearestEnemy) myDistToNearestEnemy = d;
            }

            if (myDistToNearestEnemy == float.MaxValue) return 0f;
            return AvgAllyDistanceToNearestEnemy - myDistToNearestEnemy;
        }

        #endregion

        #region Available Abilities

        public List<AbilityData> AvailableBuffs { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableAttacks { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableHeals { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableDebuffs { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableSpecialAbilities { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailablePositionalBuffs { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableStratagems { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableMarkers { get; set; } = new List<AbilityData>();

        public List<AbilityData> AvailableAoEAttacks { get; set; } = new List<AbilityData>();

        public bool HasAoEAttacks => AvailableAoEAttacks?.Count > 0;

        #endregion

        #region Ability Profile (v3.19.2)

        public bool HasGapCloser { get; set; }

        public bool HasSelfAoE { get; set; }

        public bool HasTurnEndingAbility { get; set; }

        public bool HasRunAndGun => RunAndGunAbility != null;

        public bool HasGapCloserCombo => HasGapCloser && HasSelfAoE;

        public AbilityData ReloadAbility { get; set; }

        public AbilityData PrimaryAttack { get; set; }

        public Dictionary<BaseUnitEntity, TargetScorer.BestAttackEstimate> BestAttackByTarget { get; } = new Dictionary<BaseUnitEntity, TargetScorer.BestAttackEstimate>();

        public AbilityData BestBuff { get; set; }

        public AbilityData RunAndGunAbility { get; set; }

        public List<AbilityData> PostFirstActionAbilities { get; } = new List<AbilityData>();

        public AbilityData MPBuffAbility { get; set; }

        public float MPBuffExpectedRecovery { get; set; }

        #endregion

        #region Turn State

        public bool HasPerformedFirstAction { get; set; }

        public bool HasBuffedThisTurn { get; set; }

        public bool HasAttackedThisTurn { get; set; }

        public bool HasHealedThisTurn { get; set; }

        public bool HasReloadedThisTurn { get; set; }

        public bool HasMovedThisTurn { get; set; }

        public bool HasEvacuatedThisTurn { get; set; }

        public int MoveCount { get; set; }

        public bool AllowPostAttackMove { get; set; }

        public bool AllowChaseMove { get; set; }

        public Vector3? LastMoveOrigin { get; set; }

        #endregion

        #region Computed Properties

        public bool HasHittableEnemies => HittableEnemies?.Count > 0;

        public bool HasMeleeHittableEnemies => MeleeHittableEnemies?.Count > 0;

        public bool HasLivingEnemies => Enemies?.Count > 0;

        public bool IsHPCritical => HPPercent < 30f;

        public bool IsHPLow => HPPercent < 50f;

        public bool PrefersRanged =>
            RangePreference == RangePreference.PreferRanged ||
            (RangePreference == RangePreference.Adaptive && HasRangedWeapon && !HasMeleeWeapon) ||
            // Support buffs and heals from range: a melee weapon alone should not send it into melee
            (RangePreference == RangePreference.Adaptive && RoleTuning.IsSupport(this));

        #endregion

        #region Familiar Support (v3.7.00)

        public bool HasFamiliar { get; set; }

        public BaseUnitEntity Familiar { get; set; }

        public PetType? FamiliarType { get; set; }

        public Vector3 FamiliarPosition { get; set; }

        public FamiliarPositioner.PositionScore OptimalFamiliarPosition { get; set; }

        public List<AbilityData> FamiliarAbilities { get; set; } = new List<AbilityData>();

        public float FamiliarEffectRadius { get; set; } = FamiliarPositioner.EFFECT_RADIUS_TILES;

        public bool NeedsFamiliarRelocate { get; set; }

        public bool IsFamiliarUnit { get; set; }

        #endregion

        public void Reset()
        {
            // Unit State
            Unit = null;
            HPPercent = 0f;
            CurrentAP = 0f;
            CurrentMP = 0f;
            CanMove = false;
            CanAct = false;
            IsExtraTurn = false;

            // Settings
            CharacterSettings = null;
            RangePreference = RangePreference.Adaptive;
            MinSafeDistance = 0f;

            // Weapon & Ammo
            NeedsReload = false;
            HasRangedWeapon = false;
            HasMeleeWeapon = false;
            CurrentAmmo = 0;
            MaxAmmo = 0;
            WeaponRange = default;
            BlendedAttackRange = 0f;
            CurrentWeaponSetIndex = 0;
            WeaponSetData = null;
            AlternateSetAttacks.Clear();
            AlternateSetAoEAttacks.Clear();
            WeaponRotationAvailable = false;
            HasWeaponSwitchBonus = false;

            // Battlefield
            Enemies.Clear();
            Allies.Clear();
            CombatantAllies.Clear();
            NearestEnemyDistance = 0f;
            NearestEnemy = null;
            MostWoundedAlly = null;

            // Target Analysis
            HittableEnemies.Clear();
            MeleeHittableEnemies.Clear();
            NormalHittableCount = 0;
            BestTarget = null;
            CanKillBestTarget = false;
            // (I1): bypass gate cache reset
            BestHittableScore = float.MinValue;
            BestNonHittableScore = float.MinValue;
            BestNonHittableEnemy = null;
            TargetingMap = null;  // Phase 4

            // Threat Analysis
            AlliesUnderThreat = 0;
            EnemiesTargetingAllies = 0;
            IsInEnemyOverwatchZone = false;
            EnemyOverwatchCount = 0;

            // Position Analysis
            IsInDanger = false;
            IsInDamagingAoE = false;
            IsInPsychicNullZone = false;
            HasCover = false;
            NeedsReposition = false;
            AvgAllyDistanceToNearestEnemy = 0f;
            PredictedMoves = null;

            // Abilities
            AvailableBuffs.Clear();
            AvailableAttacks.Clear();
            AvailableHeals.Clear();
            AvailableDebuffs.Clear();
            AvailableSpecialAbilities.Clear();
            AvailablePositionalBuffs.Clear();
            AvailableStratagems.Clear();
            AvailableMarkers.Clear();
            AvailableAoEAttacks.Clear();
            ReloadAbility = null;
            PrimaryAttack = null;
            BestAttackByTarget.Clear();
            BestBuff = null;
            RunAndGunAbility = null;
            PostFirstActionAbilities.Clear();
            MPBuffAbility = null;
            MPBuffExpectedRecovery = 0f;

            // Turn State
            HasPerformedFirstAction = false;
            HasBuffedThisTurn = false;
            HasAttackedThisTurn = false;
            HasHealedThisTurn = false;
            HasReloadedThisTurn = false;
            HasMovedThisTurn = false;
            HasEvacuatedThisTurn = false;
            MoveCount = 0;
            AllowPostAttackMove = false;
            AllowChaseMove = false;
            LastMoveOrigin = null;

            // Ability Profile
            HasGapCloser = false;
            HasSelfAoE = false;
            HasTurnEndingAbility = false;

            // Familiar
            HasFamiliar = false;
            Familiar = null;
            FamiliarType = null;
            FamiliarPosition = default;
            OptimalFamiliarPosition = null;
            FamiliarAbilities.Clear();
            FamiliarEffectRadius = FamiliarPositioner.EFFECT_RADIUS_TILES;
            NeedsFamiliarRelocate = false;
            IsFamiliarUnit = false;
        }

        public override string ToString()
        {
            return $"[Situation] {Unit?.CharacterName}: HP={HPPercent:F0}%, AP={CurrentAP:F1}, MP={CurrentMP:F1}, " +
                   $"Enemies={Enemies?.Count ?? 0}, Hittable={HittableEnemies?.Count ?? 0}, " +
                   $"AoE={AvailableAoEAttacks?.Count ?? 0}, " +
                   $"InDanger={IsInDanger}, InDamagingAoE={IsInDamagingAoE}, PsychicNull={IsInPsychicNullZone}, NeedsReload={NeedsReload}" +
                   (WeaponRotationAvailable ? $", WeaponRotation=Set{CurrentWeaponSetIndex}→Alt" + (HasWeaponSwitchBonus ? "(+Bonus)" : "") : "");
        }
    }
}
