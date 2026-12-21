using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static class CombatHelpers
    {
        #region AOE Detection

        public static bool IsAoEAbility(AbilityData ability)
        {
            if (ability == null) return false;

            if (CombatAPI.GetAttackCategory(ability) == AttackCategory.AoE)
                return true;

            if (ability.IsAOE) return true;
            if (ability.GetPatternSettings() != null) return true;

            var bp = ability.Blueprint;
            if (bp != null && bp.CanTargetPoint && bp.AoERadius > 0) return true;

            return false;
        }

        public static bool HasMeleeAoEAbility(IList<AbilityData> availableAttacks)
        {
            if (availableAttacks == null) return false;
            for (int i = 0; i < availableAttacks.Count; i++)
            {
                if (CombatAPI.IsMeleeAoEAbility(availableAttacks[i]))
                    return true;
            }
            return false;
        }

        public static AbilityData GetBestMeleeAoEAbility(IList<AbilityData> availableAttacks)
        {
            if (availableAttacks == null) return null;
            AbilityData best = null;
            float bestRadius = 0f;
            for (int i = 0; i < availableAttacks.Count; i++)
            {
                var a = availableAttacks[i];
                if (!CombatAPI.IsMeleeAoEAbility(a)) continue;
                float r = CombatAPI.GetAoERadius(a);
                if (r <= 0) r = 2f;
                if (best == null || r > bestRadius)
                {
                    best = a;
                    bestRadius = r;
                }
            }
            return best;
        }

        #endregion

        #region Grenade Detection

        public static bool IsGrenadeOrExplosive(AbilityData ability)
        {
            if (ability == null) return false;

            var bp = ability.Blueprint;
            if (bp != null && bp.IsGrenade)
                return true;

            return false;
        }

        #endregion

        #region Unit Counting

        public static int CountAlliesNearEnemy(
            BaseUnitEntity caster,
            BaseUnitEntity enemy,
            List<BaseUnitEntity> allies,
            float radius = 5f)
        {
            if (enemy == null) return 0;
            return CountAlliesNearPosition(caster, enemy.Position, allies, radius);
        }

        public static int CountAlliesNearPosition(
            BaseUnitEntity caster,
            Vector3 position,
            List<BaseUnitEntity> allies,
            float radius = 5f)
        {
            int count = 0;

            if (allies != null)
            {
                foreach (var ally in allies)
                {
                    if (ally == null || ally.LifeState.IsDead) continue;

                    float distance = CombatAPI.MetersToTiles(Vector3.Distance(ally.Position, position));
                    if (distance <= radius)
                    {
                        count++;
                    }
                }
            }

            if (caster != null)
            {
                float selfDistance = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, position));
                if (selfDistance <= radius && selfDistance > 0.4f)
                {
                    count++;
                }
            }

            return count;
        }

        public static int CountEnemiesNearPosition(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            float radius = 4f)
        {
            int count = 0;

            if (enemies != null)
            {
                foreach (var enemy in enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;

                    float distance = CombatAPI.MetersToTiles(Vector3.Distance(enemy.Position, position));
                    if (distance <= radius)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        #endregion

        #region AOE Safety

        public static bool IsAoESafe(
            AbilityData ability,
            BaseUnitEntity caster,
            BaseUnitEntity enemy,
            List<BaseUnitEntity> allies)
        {
            if (!IsAoEAbility(ability)) return true;

            int alliesNear = CountAlliesNearEnemy(caster, enemy, allies, 2f);
            return alliesNear <= 2;
        }

        public static bool IsGrenadeEfficient(
            AbilityData ability,
            BaseUnitEntity target,
            List<BaseUnitEntity> allEnemies)
        {
            if (!IsGrenadeOrExplosive(ability)) return true;
            if (target == null) return false;

            int enemiesNear = CountEnemiesNearPosition(target.Position, allEnemies, 4f);
            return enemiesNear >= 2;
        }

        public static bool ShouldUseAoE(
            AbilityData ability,
            BaseUnitEntity caster,
            BaseUnitEntity target,
            List<BaseUnitEntity> allEnemies,
            List<BaseUnitEntity> allies)
        {
            if (!IsAoEAbility(ability)) return false;
            if (target == null) return false;

            int alliesNear = CountAlliesNearEnemy(caster, target, allies, 2f);
            if (alliesNear > 2) return false;

            int enemiesNear = CountEnemiesNearPosition(target.Position, allEnemies, 4f);
            return enemiesNear >= 2;
        }

        #endregion

        #region Weapon Attack Type

        public enum WeaponAttackType
        {
            Unknown,
            Single,
            Burst,
            Scatter,
            Grenade,
            Melee
        }

        public static WeaponAttackType GetWeaponAttackType(AbilityData ability)
        {
            if (ability == null) return WeaponAttackType.Unknown;

            var category = CombatAPI.GetAttackCategory(ability);

            if (IsGrenadeOrExplosive(ability))
                return WeaponAttackType.Grenade;

            switch (category)
            {
                case AttackCategory.Scatter:
                    return WeaponAttackType.Scatter;

                case AttackCategory.Burst:
                    return WeaponAttackType.Burst;

                case AttackCategory.SingleTarget:
                    return WeaponAttackType.Single;

                case AttackCategory.AoE:
                    return WeaponAttackType.Scatter;

                case AttackCategory.GapCloser:
                    return WeaponAttackType.Melee;
            }

            if (ability.IsMelee)
                return WeaponAttackType.Melee;

            return WeaponAttackType.Single;
        }

        #endregion

        #region Attack Priority Scoring

        public static int GetAttackPriority(
            AbilityData ability,
            BaseUnitEntity caster,
            BaseUnitEntity target,
            List<BaseUnitEntity> allEnemies,
            List<BaseUnitEntity> allies)
        {
            var attackType = GetWeaponAttackType(ability);
            int enemiesNear = target != null ? CountEnemiesNearPosition(target.Position, allEnemies, 4f) : 1;
            int alliesNear = target != null ? CountAlliesNearEnemy(caster, target, allies, 2f) : 0;

            bool isWeaponAttack = ability.Weapon != null;

            int priority = isWeaponAttack ? 50 : 150;

            switch (attackType)
            {
                case WeaponAttackType.Single:
                    priority = isWeaponAttack
                        ? (enemiesNear == 1 ? 5 : 15)
                        : (enemiesNear == 1 ? 50 : 80);
                    break;

                case WeaponAttackType.Burst:
                    priority = isWeaponAttack
                        ? (enemiesNear <= 2 ? 8 : 20)
                        : (enemiesNear <= 2 ? 60 : 90);
                    break;

                case WeaponAttackType.Scatter:
                    if (enemiesNear >= 2 && alliesNear <= 2)
                        priority = isWeaponAttack ? 3 : 40;
                    else if (alliesNear > 2)
                        priority = 200;
                    else
                        priority = isWeaponAttack ? 25 : 70;
                    break;

                case WeaponAttackType.Grenade:
                    if (enemiesNear >= 2 && alliesNear <= 1)
                        priority = 2;
                    else if (alliesNear > 1)
                        priority = 300;
                    else
                        priority = 150;
                    break;

                case WeaponAttackType.Melee:
                    priority = isWeaponAttack ? 10 : 55;
                    break;

                default:
                    priority = isWeaponAttack ? 50 : 150;
                    break;
            }

            return priority;
        }

        #endregion

        #region RangePreference Helpers

        public static bool ShouldPreferRanged(CharacterSettings settings)
        {
            if (settings == null) return false;
            return settings.RangePreference == RangePreference.PreferRanged;
        }

        public static bool ShouldPreferMelee(CharacterSettings settings)
        {
            if (settings == null) return false;
            return settings.RangePreference == RangePreference.PreferMelee;
        }

        public static bool IsPreferredWeaponType(AbilityData ability, RangePreference preference)
        {
            if (ability == null) return false;

            var weaponType = GetWeaponAttackType(ability);
            bool isRanged = weaponType == WeaponAttackType.Single ||
                           weaponType == WeaponAttackType.Burst ||
                           weaponType == WeaponAttackType.Scatter ||
                           weaponType == WeaponAttackType.Grenade;
            bool isMelee = weaponType == WeaponAttackType.Melee;

            switch (preference)
            {
                case RangePreference.PreferRanged:
                    return isRanged;
                case RangePreference.PreferMelee:
                    return isMelee;
                default: // Adaptive
                    return true;
            }
        }

        public static List<AbilityData> FilterAbilitiesByRangePreference(
            List<AbilityData> abilities,
            RangePreference preference)
        {
            if (abilities == null || abilities.Count == 0)
                return abilities;

            if (preference == RangePreference.PreferRanged)
            {
                var rangedOnly = abilities.Where(a => {
                    var weaponType = GetWeaponAttackType(a);
                    return weaponType == WeaponAttackType.Single ||
                           weaponType == WeaponAttackType.Burst ||
                           weaponType == WeaponAttackType.Scatter ||
                           weaponType == WeaponAttackType.Grenade;
                }).ToList();

                if (rangedOnly.Count > 0)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatHelpers] RangeFilter: {preference} - {rangedOnly.Count} ranged (filtered {abilities.Count - rangedOnly.Count} melee)");
                    return rangedOnly;
                }
                Log.Engine.Info($"[CombatHelpers] RangeFilter: PreferRanged - no ranged available this turn, melee stays excluded");
                return rangedOnly;
            }
            else if (preference == RangePreference.PreferMelee)
            {
                var meleeOnly = abilities.Where(a => {
                    var weaponType = GetWeaponAttackType(a);
                    return weaponType == WeaponAttackType.Melee;
                }).ToList();

                if (meleeOnly.Count > 0)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatHelpers] RangeFilter: PreferMelee - {meleeOnly.Count} melee (filtered {abilities.Count - meleeOnly.Count} ranged)");
                    return meleeOnly;
                }
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatHelpers] No melee abilities - fallback to all");
            }

            return abilities;
        }

        #endregion

        #region Attack Filters (v3.8.70)

        /// <summary>
        ///
        /// </summary>
        public static bool ShouldExcludeFromAttack(AbilityData ability, bool isInThreatArea)
        {
            if (ability == null) return true;
            if (AbilityDatabase.IsReload(ability)) return true;
            if (AbilityDatabase.IsTurnEnding(ability)) return true;
            if (AbilityDatabase.IsPostFirstAction(ability)) return true;
            if (AbilityDatabase.IsFinisher(ability)) return true;
            if (BlueprintCache.IsMultiTarget(ability)) return true;
            if (FamiliarAbilities.IsMultiTargetFamiliarAbility(ability)) return true;
            // Mastiff orders are planned by the familiar phases; as "attacks" they spend the master's AP on re-orders
            if (FamiliarAbilities.IsMastiffCommand(ability)) return true;
            if (isInThreatArea && CombatAPI.CannotUseInThreateningArea(ability)) return true;
            return false;
        }

        #endregion

        #region Attack Safety (v3.8.70)

        public static bool IsAttackSafeForTarget(
            AbilityData ability, BaseUnitEntity unit, BaseUnitEntity target, List<BaseUnitEntity> allies)
        {
            return AoESafetyChecker.IsAoESafeForUnitTarget(ability, unit, target, allies);
        }

        public static bool IsAttackSafeForTargetFromPosition(
            AbilityData ability, Vector3 fromPosition, BaseUnitEntity unit,
            BaseUnitEntity target, List<BaseUnitEntity> allies)
        {
            return AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(ability, fromPosition, unit, target, allies);
        }

        #endregion

        #region Unit Helpers

        public static bool IsHealer(BaseUnitEntity unit)
        {
            try
            {
                var abilities = unit?.Abilities?.Enumerable;
                if (abilities == null) return false;
                return abilities.Any(a => a?.Data != null && AbilityDatabase.IsHealing(a.Data));
            }
            catch { return false; }
        }

        #endregion
    }
}
