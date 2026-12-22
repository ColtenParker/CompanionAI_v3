using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Characters.Navigator
{
    /// <summary>
    /// Navigator debuffs cast before her damage powers (see NavigatorComboPlanner), one per action, each at most once a
    /// turn (judged by casts that actually happened, TurnState.HasUsedAbility, so a discarded plan does not count):
    ///  - Displacement for Lidless Stare: Point of Curiosity (enemies within its radius move 3 cells toward the point)
    ///    or Zone of Fear (creatures inside must move out of the zone), whichever is predicted to put more enemies
    ///    into the cone. Both are Willpower tests, so the prediction is optimistic and needs a gain over casting now.
    ///    Zone of Fear also moves allies (and her), so no ally and not she may stand in the zone.
    ///  - Waking Nightmare (−Willpower/−Toughness on enemies in the area until the end of combat) on the enemies
    ///    her next cast can reach that do not have it yet.
    /// </summary>
    internal static class NavigatorSetupPlanner
    {
        internal const string PointOfCuriosityGuid = "b0d4e6b6b3534497bb21590826c34d13";
        internal const string ZoneOfFearGuid = "d2a3ffe8100b4e7983ca87b2b76a6cc0";
        internal const string WakingNightmareGuid = "3db1b866b28e4256b359b89f45a6f38a";

        /// <summary>Cells Point of Curiosity moves each affected enemy toward the point (ability text).</summary>
        private const float PullTiles = 3f;

        /// <summary>Pull radius around the point when the pattern cannot be read (ability text: 6 cells).</summary>
        private const float DefaultPullRadiusTiles = 6f;

        /// <summary>Enemies the cone must be predicted to hit after a displacement, and how many more than now.</summary>
        private const int MinDisplacedHits = 2;
        private const int MinDisplacedGain = 1;

        public static bool IsDisplacement(AbilityData ability)
        {
            string guid = ability?.Blueprint?.AssetGuid?.ToString();
            return guid == PointOfCuriosityGuid || guid == ZoneOfFearGuid;
        }

        /// <summary>
        /// Pull or fear that brings more enemies into Lidless Stare's cone from where she stands than
        /// <paramref name="hitsNow"/> (her best cast from here). <paramref name="spareAP"/> is what is left after the Stare.
        /// </summary>
        public static PlannedAction PlanDisplacement(Situation situation, TurnState turnState, AbilityData stare,
            int hitsNow, float spareAP, List<BaseUnitEntity> enemies)
        {
            var unit = situation.Unit;
            var cone = CombatAPI.GetPatternInfo(stare);
            if (cone == null || cone.Radius <= 0f) return null;

            PlannedAction best = null;
            int bestHits = 0;
            string bestText = null;

            var pull = turnState != null && turnState.HasUsedAbility(PointOfCuriosityGuid)
                ? null : NavigatorComboPlanner.Find(situation.AvailableDebuffs, PointOfCuriosityGuid);
            if (pull != null && CombatAPI.GetAbilityAPCost(pull) <= spareAP)
            {
                float radius = CombatAPI.GetAoERadius(pull);
                if (radius <= 0f) radius = DefaultPullRadiusTiles;
                float range = CombatAPI.GetAbilityRangeInTiles(pull);
                foreach (var point in PullPoints(unit.Position, enemies, cone.Radius))
                {
                    if (CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, point)) > range) continue;
                    if (!CombatAPI.CanUseAbilityOnPoint(pull, point, out _)) continue;
                    int hits = BestConeHits(unit.Position, Pulled(enemies, point, radius), situation.Allies, cone);
                    if (hits <= bestHits) continue;
                    bestHits = hits;
                    bestText = $"Point of Curiosity at ({point.x:F1},{point.z:F1})";
                    best = PlannedAction.PositionalDebuff(pull, point, $"Pull enemies into Lidless Stare ({hits} predicted)", CombatAPI.GetAbilityAPCost(pull));
                }
            }

            var fear = turnState != null && turnState.HasUsedAbility(ZoneOfFearGuid)
                ? null : NavigatorComboPlanner.Find(situation.AvailableDebuffs, ZoneOfFearGuid);
            float fearRadius = fear != null ? CombatAPI.GetAoERadius(fear) : 0f;
            if (fear != null && fearRadius > 0f && CombatAPI.GetAbilityAPCost(fear) <= spareAP)
            {
                float range = CombatAPI.GetAbilityRangeInTiles(fear);
                foreach (var point in FearPoints(enemies, fearRadius))
                {
                    if (CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, point)) > range) continue;
                    if (InRadius(unit.Position, point, fearRadius) || AnyAllyInRadius(situation.Allies, unit, point, fearRadius)) continue;
                    if (!CombatAPI.CanUseAbilityOnPoint(fear, point, out _)) continue;
                    int hits = BestConeHits(unit.Position, Feared(enemies, point, fearRadius), situation.Allies, cone);
                    if (hits <= bestHits) continue;
                    bestHits = hits;
                    bestText = $"Zone of Fear at ({point.x:F1},{point.z:F1})";
                    best = PlannedAction.PositionalDebuff(fear, point, $"Push enemies into Lidless Stare ({hits} predicted)", CombatAPI.GetAbilityAPCost(fear));
                }
            }

            if (best == null || bestHits < MinDisplacedHits || bestHits < hitsNow + MinDisplacedGain)
            {
                if (pull != null || fear != null)
                    Log.Planning.Info($"[NavigatorSetup] {unit.CharacterName}: no worthwhile pull/fear (cone now={hitsNow}, best predicted={bestHits})");
                return null;
            }

            Log.Planning.Info($"[NavigatorSetup] {unit.CharacterName}: {bestText} to put enemies in Lidless Stare's cone (now={hitsNow}, predicted={bestHits})");
            best.ReplanAfter = true;
            return best;
        }

        /// <summary>
        /// Waking Nightmare on the enemies within <paramref name="reachTiles"/> of <paramref name="caster"/> (what her
        /// next cast can hit) that do not carry it yet, centred to cover the most of them.
        /// </summary>
        public static PlannedAction PlanNightmare(Situation situation, TurnState turnState, Vector3 caster, float reachTiles,
            float spareAP, List<BaseUnitEntity> enemies)
        {
            if (turnState != null && turnState.HasUsedAbility(WakingNightmareGuid)) return null;
            var nightmare = NavigatorComboPlanner.Find(situation.AvailableDebuffs, WakingNightmareGuid);
            if (nightmare == null) return null;
            float cost = CombatAPI.GetAbilityAPCost(nightmare);
            if (cost > spareAP) return null;

            var targets = new List<BaseUnitEntity>();
            foreach (var enemy in enemies)
            {
                if (!InRadius(caster, enemy.Position, reachTiles)) continue;
                if (CombatAPI.HasBuffFromAbility(enemy, WakingNightmareGuid)) continue;
                targets.Add(enemy);
            }
            if (targets.Count == 0) return null;

            float radius = Mathf.Max(0f, CombatAPI.GetAoERadius(nightmare));
            float range = CombatAPI.GetAbilityRangeInTiles(nightmare);
            Vector3? bestPoint = null;
            int bestCount = 0;
            foreach (var center in targets)
            {
                var point = center.Position;
                if (CombatAPI.MetersToTiles(Vector3.Distance(situation.Unit.Position, point)) > range) continue;
                if (!CombatAPI.CanUseAbilityOnPoint(nightmare, point, out _)) continue;
                int count = 0;
                foreach (var t in targets)
                    if (InRadius(point, t.Position, radius)) count++;
                if (count > bestCount)
                {
                    bestCount = count;
                    bestPoint = point;
                }
            }
            if (!bestPoint.HasValue) return null;

            Log.Planning.Info($"[NavigatorSetup] {situation.Unit.CharacterName}: Waking Nightmare on {bestCount} enemies before her damage casts");
            var action = PlannedAction.PositionalDebuff(nightmare, bestPoint.Value, $"Waking Nightmare on {bestCount} enemies", cost);
            action.ReplanAfter = true;
            return action;
        }

        /// <summary>Pull points along the direction to each enemy, inside the cone, so the group lands in front of her.</summary>
        private static IEnumerable<Vector3> PullPoints(Vector3 caster, List<BaseUnitEntity> enemies, float coneTiles)
        {
            float coneMeters = CombatAPI.TilesToMeters(coneTiles);
            foreach (var enemy in enemies)
            {
                var dir = Flat(enemy.Position - caster);
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                for (float f = 0.4f; f <= 0.81f; f += 0.2f)
                    yield return caster + dir * (coneMeters * f);
            }
        }

        /// <summary>Zone centres offset half a radius from each enemy in 8 directions, so the enemy is pushed the other way.</summary>
        private static IEnumerable<Vector3> FearPoints(List<BaseUnitEntity> enemies, float radiusTiles)
        {
            float offset = CombatAPI.TilesToMeters(radiusTiles * 0.5f);
            foreach (var enemy in enemies)
            {
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * Mathf.PI / 4f;
                    yield return enemy.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * offset;
                }
            }
        }

        /// <summary>Positions after the pull: enemies within the radius move up to PullTiles toward the point.</summary>
        private static List<Vector3> Pulled(List<BaseUnitEntity> enemies, Vector3 point, float radiusTiles)
        {
            float pullMeters = CombatAPI.TilesToMeters(PullTiles);
            var result = new List<Vector3>(enemies.Count);
            foreach (var enemy in enemies)
            {
                var pos = enemy.Position;
                float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(pos, point));
                if (distTiles <= radiusTiles && distTiles > 1f)
                {
                    var toPoint = point - pos;
                    float step = Mathf.Min(pullMeters, toPoint.magnitude - CombatAPI.TilesToMeters(1f));
                    if (step > 0f) pos += toPoint.normalized * step;
                }
                result.Add(pos);
            }
            return result;
        }

        /// <summary>Positions after the fear: enemies inside the zone step straight out to one cell past its edge.</summary>
        private static List<Vector3> Feared(List<BaseUnitEntity> enemies, Vector3 point, float radiusTiles)
        {
            float exitMeters = CombatAPI.TilesToMeters(radiusTiles + 1f);
            var result = new List<Vector3>(enemies.Count);
            foreach (var enemy in enemies)
            {
                var pos = enemy.Position;
                var away = Flat(pos - point);
                if (InRadius(point, pos, radiusTiles) && away.sqrMagnitude > 0.01f)
                    pos = point + away.normalized * exitMeters;
                result.Add(pos);
            }
            return result;
        }

        /// <summary>Most positions one cone can cover, aimed at any of them; 0 for aims that would catch an ally.</summary>
        private static int BestConeHits(Vector3 caster, List<Vector3> positions, List<BaseUnitEntity> allies, CombatAPI.PatternInfo cone)
        {
            int best = 0;
            foreach (var target in positions)
            {
                var aim = Flat(target - caster);
                if (aim.sqrMagnitude < 0.01f) continue;
                aim.Normalize();
                if (!InCone(caster, aim, target, cone)) continue;

                bool allyHit = false;
                if (allies != null)
                {
                    foreach (var ally in allies)
                    {
                        if (ally == null || !ally.IsConscious || ally.Position == caster) continue;
                        if (InCone(caster, aim, ally.Position, cone)) { allyHit = true; break; }
                    }
                }
                if (allyHit) continue;

                int hits = 0;
                foreach (var pos in positions)
                    if (InCone(caster, aim, pos, cone)) hits++;
                if (hits > best) best = hits;
            }
            return best;
        }

        private static bool InCone(Vector3 caster, Vector3 aim, Vector3 pos, CombatAPI.PatternInfo cone)
        {
            var to = Flat(pos - caster);
            if (CombatAPI.MetersToTiles(to.magnitude) > cone.Radius) return false;
            if (to.sqrMagnitude < 0.01f) return true;
            float halfAngle = cone.Angle > 0f ? cone.Angle * 0.5f : 45f;
            return Vector3.Angle(aim, to) <= halfAngle;
        }

        private static bool AnyAllyInRadius(List<BaseUnitEntity> allies, BaseUnitEntity self, Vector3 point, float radiusTiles)
        {
            if (allies == null) return false;
            foreach (var ally in allies)
            {
                if (ally == null || ally == self || !ally.IsConscious) continue;
                if (InRadius(point, ally.Position, radiusTiles)) return true;
            }
            return false;
        }

        private static bool InRadius(Vector3 a, Vector3 b, float radiusTiles)
            => CombatAPI.MetersToTiles(Vector3.Distance(a, b)) <= radiusTiles;

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
