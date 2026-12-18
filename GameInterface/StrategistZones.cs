using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    /// Strategist zone placement using the game's own overlap rule
    /// (AbilityRestrictionStrategist.IsPatternRestrictionPassed): a new zone's pattern may overlap at most one
    /// Strategist zone, and only one of the same type. Zones planned earlier in the same plan are not on the map
    /// yet, so they are counted here as well; otherwise every zone after the first fails with
    /// StrategistZonesCantOverlap at execution.
    /// </summary>
    public static class StrategistZones
    {
        public static StrategistTacticsAreaEffectType? GetZoneType(AbilityData ability) =>
            ability?.Blueprint?.ElementsArray?.OfType<ContextActionSpawnAreaEffect>().FirstOrDefault()?.AreaEffect?.TacticsAreaEffectType;

        /// <summary>Strategist zone actions already in <paramref name="plannedActions"/> (cast from the caster's current position).</summary>
        public static List<(AbilityData ability, Vector3 point)> GetPlannedZones(IEnumerable<PlannedAction> plannedActions)
        {
            var zones = new List<(AbilityData, Vector3)>();
            if (plannedActions == null) return zones;
            foreach (var action in plannedActions)
            {
                if (action?.Ability == null || action.Target == null || action.Target.Entity != null) continue;
                if (!CombatAPI.IsStrategistZoneAbility(action.Ability)) continue;
                zones.Add((action.Ability, action.Target.Point));
            }
            return zones;
        }

        /// <summary>
        /// True when a zone of <paramref name="ability"/> centered at <paramref name="point"/> passes the game's overlap
        /// rule against zones on the map and <paramref name="plannedZones"/>. Fails open (true) if a pattern
        /// cannot be computed; the game's own check at cast time remains the final guard.
        /// </summary>
        public static bool PassesOverlapRule(AbilityData ability, BaseUnitEntity caster, Vector3 point,
            List<(AbilityData ability, Vector3 point)> plannedZones)
        {
            try
            {
                Vector3 casterPos = caster.Position;
                if (!TryGetPattern(ability, casterPos, point, out var newPattern)) return true;

                var newType = GetZoneType(ability);
                int overlaps = 0;
                bool allSameType = true;

                foreach (var areaEffect in Game.Instance.State.AreaEffects)
                {
                    if (!areaEffect.Blueprint.IsStrategistAbility || !areaEffect.Overlaps(newPattern.Nodes)) continue;
                    overlaps++;
                    if (areaEffect.Blueprint.TacticsAreaEffectType != newType) allSameType = false;
                }

                if (plannedZones != null)
                {
                    foreach (var planned in plannedZones)
                    {
                        if (!TryGetPattern(planned.ability, casterPos, planned.point, out var plannedPattern)) continue;
                        if (!SharesNode(newPattern, plannedPattern)) continue;
                        overlaps++;
                        if (GetZoneType(planned.ability) != newType) allSameType = false;
                    }
                }

                return overlaps == 0 || (overlaps == 1 && allSameType);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[StrategistZones] Overlap check failed for {ability?.Name}");
                return true;
            }
        }

        /// <summary>
        /// <paramref name="preferred"/> if it passes the overlap rule, else the nearest point on rings around it
        /// (1-cell steps up to <paramref name="searchRadiusTiles"/>) that passes and the game accepts as a target.
        /// </summary>
        public static Vector3? FindPlacement(AbilityData ability, BaseUnitEntity caster, Vector3 preferred,
            float searchRadiusTiles, List<(AbilityData ability, Vector3 point)> plannedZones)
        {
            if (PassesOverlapRule(ability, caster, preferred, plannedZones)) return preferred;

            float cell = CombatAPI.TilesToMeters(1f);
            int rings = Math.Max(1, (int)Math.Ceiling(searchRadiusTiles));
            for (int ring = 1; ring <= rings; ring++)
            {
                int steps = 8 * ring;
                for (int i = 0; i < steps; i++)
                {
                    float angle = i * (2f * Mathf.PI / steps);
                    var candidate = preferred + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (ring * cell);
                    if (!(candidate.GetNearestNodeXZ() is CustomGridNodeBase node) || !node.Walkable) continue;
                    candidate = node.Vector3Position;
                    if (!PassesOverlapRule(ability, caster, candidate, plannedZones)) continue;
                    if (!CombatAPI.CanUseAbilityOn(ability, new TargetWrapper(candidate), out _)) continue;
                    return candidate;
                }
            }
            return null;
        }

        private static bool TryGetPattern(AbilityData ability, Vector3 casterPos, Vector3 point, out OrientedPatternData pattern)
        {
            pattern = CombatAPI.GetAffectedNodes(ability, point, casterPos);
            return !pattern.IsEmpty;
        }

        private static bool SharesNode(OrientedPatternData a, OrientedPatternData b)
        {
            foreach (var node in a.Nodes)
                if (b.Contains(node)) return true;
            return false;
        }
    }
}
