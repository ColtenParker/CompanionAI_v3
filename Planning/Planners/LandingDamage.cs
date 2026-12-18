using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    /// <summary>
    /// Leaps that deal damage to enemies adjacent to the landing cell (Death From Above family).
    /// Each use spends a charge. A landing is worth it when it hits an adjacent enemy, or when it is
    /// a step in a chain of leaps that ends next to an enemy and enough uses remain to finish the
    /// chain. Leaping for its own sake wastes the charge. Distances use the game's own cell distance
    /// (WarhammerGeometryUtils, footprint-aware for large enemies).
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
                if (CellsBetween(caster, landing, enemy) > 1) continue;
                // Immunity check evaluates game properties (and can log game-side errors): only for adjacent enemies
                if (CombatAPI.IsTargetImmuneToDamage(enemy, caster)) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Leaps left this turn: the game's remaining uses (-1 = unlimited), capped by AP when the leap costs AP.
        /// </summary>
        public static int RemainingLeaps(AbilityData ability, Situation situation)
        {
            int uses = ability.GetAvailableForCastCount();
            if (uses < 0) uses = int.MaxValue;

            float apCost = CombatAPI.GetAbilityAPCost(ability);
            if (apCost > 0f && situation != null)
                uses = Math.Min(uses, (int)Math.Floor(situation.CurrentAP / apCost));
            return uses;
        }

        /// <summary>
        /// When no cell next to <paramref name="target"/> is within one leap, pick an intermediate landing
        /// that brings the target into reach, provided enough leaps remain to finish the chain.
        /// Returns null when a chain cannot reach the target this turn.
        /// </summary>
        public static Vector3? FindChainStep(BaseUnitEntity unit, BaseUnitEntity target, AbilityData ability,
            Situation situation, Vector3 casterPos, float leapRangeCells, bool avoidHazards)
        {
            int leapRange = (int)Math.Floor(leapRangeCells);
            if (unit == null || target == null || leapRange < 1) return null;

            int leaps = RemainingLeaps(ability, situation);
            if (leaps < 2) return null;  // a single leap cannot both step and land next to the target

            var casterNode = casterPos.GetNearestNodeXZ() as CustomGridNodeBase;
            if (casterNode == null) return null;

            int currentCells = CellsBetween(unit, casterPos, target);

            Vector3? best = null;
            int bestLeapsNeeded = int.MaxValue;
            float bestTravel = float.MaxValue;

            foreach (var node in GridAreaHelper.GetNodesSpiralAround(casterNode, unit.SizeRect, leapRange))
            {
                if (node == null || !node.Walkable) continue;
                if (node.TryGetUnit(out var occupant) && occupant != null && occupant.IsConscious && occupant != unit) continue;
                if (unit.GetOccupiedNodes().Contains(node)) continue;
                if (!BattlefieldGrid.Instance.ValidateNode(unit, node)) continue;

                Vector3 pos = node.Vector3Position;
                if (avoidHazards && CombatAPI.IsPositionInHazardZone(pos, unit)) continue;

                float travel = CombatAPI.MetersToTiles(Vector3.Distance(casterPos, pos));
                if (travel > leapRangeCells) continue;

                int cellsAfter = CellsBetween(unit, pos, target);
                if (cellsAfter >= currentCells) continue;  // must make progress toward the target

                // Leaps still needed after this one to end adjacent (distance <= 1)
                int leapsAfter = (int)Math.Ceiling(Math.Max(0, cellsAfter - 1) / (float)leapRange);
                if (1 + leapsAfter > leaps) continue;

                if (leapsAfter < bestLeapsNeeded || (leapsAfter == bestLeapsNeeded && travel < bestTravel))
                {
                    best = pos;
                    bestLeapsNeeded = leapsAfter;
                    bestTravel = travel;
                }
            }

            if (best.HasValue)
                Log.Planning.Info($"[LandingDamage] {unit.CharacterName}: chain leap toward {target.CharacterName} " +
                    $"({currentCells} cells away, {bestLeapsNeeded} more leap(s) needed, {leaps} available)");
            return best;
        }

        /// <summary>
        /// Acrobatic Artistry replays this turn's Death From Above leaps in reverse, landing back on each leap's
        /// starting cell. Returns how many of those landings would have a damageable enemy adjacent.
        /// </summary>
        public static int CountSpringAttackLandingHits(BaseUnitEntity unit, Situation situation)
        {
            var entries = unit?.GetOptional<UnitPartSpringAttack>()?.Entries;
            if (entries == null) return 0;

            int hits = 0;
            foreach (var entry in entries)
            {
                if (entry != null && CountAdjacentEnemies(unit, entry.OldPosition, situation) > 0) hits++;
            }
            return hits;
        }

        private static int CellsBetween(BaseUnitEntity caster, Vector3 casterPos, BaseUnitEntity enemy) =>
            WarhammerGeometryUtils.DistanceToInCells(
                casterPos, caster.SizeRect, caster.Forward,
                enemy.Position, enemy.SizeRect, enemy.Forward);
    }
}
