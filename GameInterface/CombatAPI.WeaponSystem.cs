using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.GameCommands;
using Kingmaker.Items;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Weapon & Ammo

        public static bool HasRangedWeapon(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                var primary = unit.Body?.PrimaryHand?.MaybeWeapon;
                if (primary != null && !primary.Blueprint.IsMelee) return true;

                var secondary = unit.Body?.SecondaryHand?.MaybeWeapon;
                if (secondary != null && !secondary.Blueprint.IsMelee) return true;

                return false;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasRangedWeapon failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static bool HasMeleeWeapon(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                var primary = unit.Body?.PrimaryHand?.MaybeWeapon;
                if (primary != null && primary.Blueprint.IsMelee) return true;

                var secondary = unit.Body?.SecondaryHand?.MaybeWeapon;
                if (secondary != null && secondary.Blueprint.IsMelee) return true;

                return false;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasMeleeWeapon failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static bool NeedsReloadAnyRanged(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                var body = unit.Body;
                if (body == null) return false;

                if (CheckWeaponNeedsReload(body.PrimaryHand?.MaybeWeapon)) return true;
                if (CheckWeaponNeedsReload(body.SecondaryHand?.MaybeWeapon)) return true;

                var handsSets = body.HandsEquipmentSets;
                if (handsSets != null)
                {
                    foreach (var set in handsSets)
                    {
                        if (CheckWeaponNeedsReload(set?.PrimaryHand?.MaybeWeapon)) return true;
                        if (CheckWeaponNeedsReload(set?.SecondaryHand?.MaybeWeapon)) return true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] NeedsReloadAnyRanged error");
            }

            return false;
        }

        private static bool CheckWeaponNeedsReload(ItemEntityWeapon weapon)
        {
            if (weapon == null) return false;
            if (weapon.Blueprint.IsMelee) return false;

            int maxAmmo = weapon.Blueprint?.WarhammerMaxAmmo ?? -1;
            if (maxAmmo <= 0) return false;

            return weapon.CurrentAmmo <= 0;
        }

        public static int GetCurrentAmmo(BaseUnitEntity unit)
        {
            if (unit == null) return -1;
            try
            {
                var weapon = unit.Body?.PrimaryHand?.MaybeWeapon;
                if (weapon == null) return -1;
                if (weapon.Blueprint.IsMelee) return -1;

                return weapon.CurrentAmmo;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetCurrentAmmo failed for {unit?.CharacterName}");
                return -1;
            }
        }

        public static int GetMaxAmmo(BaseUnitEntity unit)
        {
            if (unit == null) return -1;
            try
            {
                var weapon = unit.Body?.PrimaryHand?.MaybeWeapon;
                if (weapon == null) return -1;
                if (weapon.Blueprint.IsMelee) return -1;

                return weapon.Blueprint?.WarhammerMaxAmmo ?? -1;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetMaxAmmo failed for {unit?.CharacterName}");
                return -1;
            }
        }

        #endregion

        #region Weapon Set Management (v3.9.72)

        public static int GetCurrentWeaponSetIndex(BaseUnitEntity unit)
        {
            return unit?.Body?.CurrentHandEquipmentSetIndex ?? 0;
        }

        public static bool HasMultipleWeaponSets(BaseUnitEntity unit)
        {
            if (unit?.Body?.HandsEquipmentSets == null) return false;
            var sets = unit.Body.HandsEquipmentSets;
            if (sets.Count < 2) return false;

            try
            {
                bool set0HasWeapon = sets[0]?.PrimaryHand?.HasItem == true;
                bool set1HasWeapon = sets[1]?.PrimaryHand?.HasItem == true;
                return set0HasWeapon && set1HasWeapon;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasMultipleWeaponSets failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static void SwitchWeaponSet(BaseUnitEntity unit, int targetSetIndex)
        {
            if (unit == null || targetSetIndex < 0 || targetSetIndex > 1) return;
            if (unit.Body.CurrentHandEquipmentSetIndex == targetSetIndex) return;

            Game.Instance.GameCommandQueue.SwitchHandEquipment(unit, targetSetIndex);
            Log.Engine.Info($"[CombatAPI] ★ Weapon switch: {unit.CharacterName} -> Set {targetSetIndex}");
        }

        public static string GetWeaponSetPrimaryName(BaseUnitEntity unit, int setIndex)
        {
            if (unit?.Body?.HandsEquipmentSets == null) return null;
            var sets = unit.Body.HandsEquipmentSets;
            if (setIndex < 0 || setIndex >= sets.Count) return null;

            try
            {
                var weapon = sets[setIndex]?.PrimaryHand?.MaybeItem as ItemEntityWeapon;
                return weapon?.Name;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetWeaponNameForSet failed for {unit?.CharacterName}");
                return null;
            }
        }

        public static bool AreBothWeaponSetsSame(BaseUnitEntity unit)
        {
            if (unit?.Body?.HandsEquipmentSets == null) return true;
            var sets = unit.Body.HandsEquipmentSets;
            if (sets.Count < 2) return true;

            try
            {
                var weapon0 = (sets[0]?.PrimaryHand?.MaybeItem as ItemEntityWeapon)?.Blueprint;
                var weapon1 = (sets[1]?.PrimaryHand?.MaybeItem as ItemEntityWeapon)?.Blueprint;
                if (weapon0 == null || weapon1 == null) return false;
                return weapon0 == weapon1;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] AreBothWeaponSetsSame failed for {unit?.CharacterName}");
                return true;
            }
        }

        #endregion

        #region Weapon Range Profile (v3.9.24)

        public struct WeaponRangeProfile
        {
            public float MaxRange;
            public float OptimalRange;
            public float EffectiveRange;
            public bool IsScatter;
            public bool IsMelee;
            public bool HasDirectionalPattern;
            public float PatternRadius;
            public float ClampedMinSafeDistance;
            public float MaxRetreatDistance;
            public bool IsShortRange => EffectiveRange <= 8f;
        }

        private static readonly Dictionary<string, WeaponRangeProfile> _weaponRangeCache = new Dictionary<string, WeaponRangeProfile>();

        public static WeaponRangeProfile GetWeaponRangeProfile(BaseUnitEntity unit)
        {
            if (unit == null)
                return CreateDefaultProfile();

            string cacheKey = unit.UniqueId;
            if (_weaponRangeCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var profile = CalculateWeaponRangeProfile(unit);
            _weaponRangeCache[cacheKey] = profile;

            Log.Engine.Info($"[CombatAPI] WeaponRangeProfile for {unit.CharacterName}: " +
                $"MaxRange={profile.MaxRange:F1}, OptimalRange={profile.OptimalRange:F1}, " +
                $"EffectiveRange={profile.EffectiveRange:F1}, " +
                $"IsMelee={profile.IsMelee}, IsScatter={profile.IsScatter}, " +
                $"HasDirectional={profile.HasDirectionalPattern}, PatternRadius={profile.PatternRadius:F1}, " +
                $"AutoMinSafe={profile.ClampedMinSafeDistance:F1}, " +
                $"IsShortRange={profile.IsShortRange}");

            return profile;
        }

        private const float AUTO_MINSAFE_RATIO = 0.3f;

        private static WeaponRangeProfile CalculateWeaponRangeProfile(BaseUnitEntity unit)
        {
            var profile = new WeaponRangeProfile();

            try
            {
                var primaryHand = unit.Body?.PrimaryHand;
                if (primaryHand?.HasWeapon != true)
                    return CreateDefaultProfile();

                var weapon = primaryHand.Weapon;
                bool isMelee = weapon.Blueprint.IsMelee;
                profile.IsMelee = isMelee;

                var directionalAoE = TryFindDirectionalAoEPrimaryAttack(unit);
                if (directionalAoE.ability != null && directionalAoE.radius > 3f)
                {
                    profile.IsMelee = false;
                    profile.HasDirectionalPattern = true;
                    profile.PatternRadius = directionalAoE.radius;
                    profile.MaxRange = directionalAoE.radius;
                    profile.OptimalRange = 0f;
                    profile.EffectiveRange = directionalAoE.radius;
                    profile.IsScatter = directionalAoE.ability.IsScatter;
                    if (profile.IsScatter)
                    {
                        profile.ClampedMinSafeDistance = 0f;
                    }
                    else
                    {
                        profile.ClampedMinSafeDistance = Math.Max(1f, profile.EffectiveRange * AUTO_MINSAFE_RATIO);
                    }
                    float maxAllowedRetreatDir = profile.EffectiveRange - 1f;
                    if (maxAllowedRetreatDir < 0f) maxAllowedRetreatDir = 0f;
                    profile.MaxRetreatDistance = maxAllowedRetreatDir;

                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {unit.CharacterName}: Directional AoE primary attack " +
                        $"detected ({directionalAoE.ability.Name}, radius={directionalAoE.radius:F1}t) — " +
                        $"overriding melee=>ranged profile.");
                    return profile;
                }

                // A psyker holding a melee weapon whose harmful powers reach far (Idira: Psychic Shriek 12 tiles)
                // fights from range; profiling her as melee made the AI walk her into the enemy after casting.
                float psychicRange = isMelee ? FindRangedPsychicAttackRange(unit) : 0f;
                if (psychicRange > 0f)
                {
                    profile.IsMelee = false;
                    profile.MaxRange = psychicRange;
                    profile.OptimalRange = 0f;
                    profile.EffectiveRange = psychicRange;
                    profile.ClampedMinSafeDistance = Math.Max(1f, psychicRange * AUTO_MINSAFE_RATIO);
                    profile.MaxRetreatDistance = Math.Max(0f, psychicRange - 1f);
                    return profile;
                }

                if (isMelee)
                {
                    profile.MaxRange = weapon.AttackRange > 0 ? weapon.AttackRange : 2f;
                    profile.OptimalRange = 0f;
                    profile.EffectiveRange = profile.MaxRange;
                    profile.ClampedMinSafeDistance = 0f;
                    profile.MaxRetreatDistance = 0f;
                    return profile;
                }

                int attackRange = weapon.AttackRange;
                int optimalRange = weapon.AttackOptimalRange;

                profile.MaxRange = (attackRange > 0 && attackRange < 10000) ? attackRange : 15f;
                profile.OptimalRange = (optimalRange > 0 && optimalRange < 10000) ? optimalRange : 0f;

                profile.EffectiveRange = profile.OptimalRange > 0 ? profile.OptimalRange : profile.MaxRange;

                var primaryAttack = FindAnyAttackAbility(unit, GetRangePreference(unit));
                if (primaryAttack != null)
                {
                    profile.IsScatter = primaryAttack.IsScatter;

                    var patternInfo = GetPatternInfo(primaryAttack);
                    if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                    {
                        profile.HasDirectionalPattern = true;
                        profile.PatternRadius = patternInfo.Radius;
                        profile.EffectiveRange = patternInfo.Radius;
                    }
                }

                if (profile.IsScatter)
                {
                    profile.ClampedMinSafeDistance = 0f;
                    profile.MaxRetreatDistance = profile.EffectiveRange - 1f;
                    if (profile.MaxRetreatDistance < 0f) profile.MaxRetreatDistance = 0f;
                    return profile;
                }

                profile.ClampedMinSafeDistance = Math.Max(1f, profile.EffectiveRange * AUTO_MINSAFE_RATIO);

                float maxAllowedRetreat = profile.EffectiveRange - 1f;
                if (maxAllowedRetreat < 0f) maxAllowedRetreat = 0f;
                profile.MaxRetreatDistance = maxAllowedRetreat;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] CalculateWeaponRangeProfile error for {unit.CharacterName}");
                return CreateDefaultProfile();
            }

            return profile;
        }

        private static WeaponRangeProfile CreateDefaultProfile()
        {
            const float DEFAULT_EFFECTIVE_RANGE = 15f;
            return new WeaponRangeProfile
            {
                MaxRange = DEFAULT_EFFECTIVE_RANGE,
                OptimalRange = 0f,
                EffectiveRange = DEFAULT_EFFECTIVE_RANGE,
                ClampedMinSafeDistance = Math.Max(1f, DEFAULT_EFFECTIVE_RANGE * AUTO_MINSAFE_RATIO),
                MaxRetreatDistance = DEFAULT_EFFECTIVE_RANGE - 1f,
            };
        }

        /// <summary>
        ///
        /// AutoDetectTiming → IsMultiTarget → CacheAbility → AbilityData.Name getter →
        ///
        ///
        /// </summary>
        private static (AbilityData ability, float radius) TryFindDirectionalAoEPrimaryAttack(BaseUnitEntity unit)
        {
            if (unit == null) return (null, 0f);

            AbilityData best = null;
            float bestRadius = 0f;

            try
            {
                var rawAbilities = unit.Abilities?.RawFacts;
                if (rawAbilities == null) return (null, 0f);

                foreach (var ability in rawAbilities)
                {
                    try
                    {
                        var abilityData = ability?.Data;
                        if (abilityData == null) continue;

                        var bp = abilityData.Blueprint;
                        if (bp == null) continue;

                        if (!bp.CanTargetEnemies) continue;

                        if (abilityData.IsMelee) continue;

                        var patternInfo = GetPatternInfo(abilityData);
                        if (patternInfo == null || !patternInfo.IsValid) continue;
                        if (!patternInfo.CanBeDirectional) continue;
                        if (patternInfo.Radius <= 3f) continue;

                        if (patternInfo.Radius > bestRadius)
                        {
                            best = abilityData;
                            bestRadius = patternInfo.Radius;
                        }
                    }
                    catch
                    {
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] TryFindDirectionalAoEPrimaryAttack iteration failed for {unit?.CharacterName}");
                return (null, 0f);
            }

            return (best, bestRadius);
        }

        /// <summary>Shortest range (tiles) a psychic power must reach to make its caster a ranged fighter.</summary>
        private const int MIN_RANGED_PSYCHIC_TILES = 6;

        /// <summary>Above this RangeCells means "unlimited", which says nothing about where the caster should stand.</summary>
        private const int MAX_FINITE_RANGE_TILES = 100;

        /// <summary>
        /// Longest finite range (tiles) among the unit's harmful enemy-targeting psychic powers that reach at least
        /// MIN_RANGED_PSYCHIC_TILES, or 0 if it has none.
        /// </summary>
        private static float FindRangedPsychicAttackRange(BaseUnitEntity unit)
        {
            var facts = unit?.Abilities?.RawFacts;
            if (facts == null) return 0f;

            int best = 0;
            foreach (var fact in facts)
            {
                var ability = fact?.Data;
                var bp = ability?.Blueprint;
                if (bp == null || !bp.CanTargetEnemies || bp.EffectOnEnemy != Kingmaker.UnitLogic.Abilities.Blueprints.AbilityEffectOnUnit.Harmful) continue;
                if (ability.IsMelee || !IsPsychicAbility(ability)) continue;

                int range = GetAbilityRangeInTiles(ability);
                if (range < MIN_RANGED_PSYCHIC_TILES || range > MAX_FINITE_RANGE_TILES) continue;
                if (range > best) best = range;
            }
            return best;
        }

        public static void ClearWeaponRangeCache()
        {
            _weaponRangeCache.Clear();
        }

        #endregion
    }
}
