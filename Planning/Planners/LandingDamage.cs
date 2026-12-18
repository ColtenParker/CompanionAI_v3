using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;

namespace CompanionAI_v3.Planning.Planners
{
    /// <summary>
    /// Leaps that deal damage to enemies adjacent to the landing cell (Death From Above family).
    /// Each use spends a charge, so a landing with no adjacent enemy wastes it. Adjacency uses the
    /// game's own cell distance (WarhammerGeometryUtils, footprint-aware for large enemies).
    /// </summary>
    public static class LandingDamage
    {
        public static bool IsLandingDamageAbility(AbilityData ability)
        {
            var info = AbilityDatabase.GetInfo(ability);
            return info != null && (info.Flags & AbilityFlags.DamagesAdjacentOnLanding) != 0;
        }

        /// <summary>Living, damageable enemies within 1 cell of the caster's footprint at <paramref name="landing"/>.</summary>
        public static int CountAdjacentEnemies(BaseUnitEntity caster, Vector3 landing, Situation situation)
        {
            if (caster == null || situation?.Enemies == null) return 0;

            int count = 0;
            for (int i = 0; i < situation.Enemies.Count; i++)
            {
                var enemy = situation.Enemies[i];
                if (enemy == null || !enemy.IsConscious || enemy.LifeState.IsDead) continue;
                if (CombatAPI.IsTargetImmuneToDamage(enemy, caster)) continue;

                int cells = WarhammerGeometryUtils.DistanceToInCells(
                    landing, caster.SizeRect, caster.Forward,
                    enemy.Position, enemy.SizeRect, enemy.Forward);
                if (cells <= 1) count++;
            }
            return count;
        }
    }
}
