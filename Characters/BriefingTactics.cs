using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Damage;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// Reads the shipped enemy briefings (Data/EnemyBriefings) into answers the planners can use. Every answer falls
    /// back to "no opinion" when an enemy has no briefing, so behaviour against unbriefed enemies is unchanged.
    /// </summary>
    public static class BriefingTactics
    {
        // Damage types per ability blueprint; blueprints are static, so this never needs invalidation.
        private static readonly Dictionary<string, HashSet<DamageType>> _damageTypes =
            new Dictionary<string, HashSet<DamageType>>();

        private static readonly HashSet<DamageType> NoTypes = new HashSet<DamageType>();

        /// <summary>
        /// Damage types an attack deals: the weapon's damage type for weapon attacks, plus the type of every
        /// ContextActionDealDamage among the blueprint's elements (psychic powers, grenades, special attacks). This
        /// is where the game itself looks (RuleCalculateStatsWeapon.GetAbilityDamageType scans ElementsArray); the
        /// damage prediction does not report the type. Runtime type changes (WarhammerChangeDamageType) are not seen.
        /// </summary>
        public static HashSet<DamageType> AttackDamageTypes(AbilityData ability)
        {
            var bp = ability?.Blueprint;
            if (bp == null) return NoTypes;
            string key = (bp.AssetGuid?.ToString() ?? bp.name) + "|" + (ability.Weapon?.Blueprint?.AssetGuid?.ToString() ?? "");
            if (_damageTypes.TryGetValue(key, out var cached)) return cached;

            var types = new HashSet<DamageType>();
            try
            {
                var weaponType = ability.Weapon?.Blueprint?.DamageType?.Type;
                if (weaponType.HasValue && weaponType.Value != DamageType.None) types.Add(weaponType.Value);

                var elements = bp.ElementsArray;
                if (elements != null)
                {
                    foreach (var element in elements)
                    {
                        var type = (element as ContextActionDealDamage)?.DamageType?.Type;
                        if (type.HasValue && type.Value != DamageType.None) types.Add(type.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[Briefing] reading damage types of {ability.Name} failed");
            }
            _damageTypes[key] = types;
            return types;
        }

        /// <summary>
        /// True when the enemy's briefing lists one of this attack's damage types under "prefer" (for the prologue
        /// Chaos Spawn: the armour-ignoring Warp, Neural, Surge and Direct). False without a briefing.
        /// </summary>
        public static bool IsPreferredAgainst(BaseUnitEntity enemy, AbilityData attack, out EnemyBriefing briefing)
        {
            briefing = EnemyBriefings.For(enemy);
            if (briefing == null || attack == null || briefing.Damage.Prefer.Count == 0) return false;
            foreach (var type in AttackDamageTypes(attack))
            {
                if (briefing.Damage.Prefer.Contains(type)) return true;
            }
            return false;
        }
    }
}
