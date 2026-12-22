using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using Kingmaker.Enums;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class FamiliarPositioner
    {
        #region Constants

        public const float EFFECT_RADIUS_TILES = 4f;

        public const float MIN_RELOCATE_DISTANCE_TILES = 2f;

        private const int MAX_SEARCH_RADIUS_TILES = 10;

        #endregion

        #region Zero-alloc (LINQ Where().ToList() )

        private static readonly List<BaseUnitEntity> _sharedValidAllies = new List<BaseUnitEntity>(16);
        private static readonly List<BaseUnitEntity> _sharedValidEnemies = new List<BaseUnitEntity>(16);
        private static readonly List<BaseUnitEntity> _sharedThreateningEnemies = new List<BaseUnitEntity>(4);

        #endregion

        #region Position Score

        public class PositionScore
        {
            public Vector3 Position { get; set; }
            public int AlliesInRange { get; set; }
            public int EnemiesInRange { get; set; }
            public float Score { get; set; }
            public string Reason { get; set; }

            public bool IsBuffPhase { get; set; } = true;

            public override string ToString()
            {
                return $"Pos=({Position.x:F1}, {Position.z:F1}), Allies={AlliesInRange}, Enemies={EnemiesInRange}, Score={Score:F1}";
            }
        }

        #endregion

        #region Main API

        public static PositionScore FindOptimalPosition(
            BaseUnitEntity master,
            PetType familiarType,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            float maxRangeMeters = 0f,
            float effectRadiusTiles = 0f)
        {
            if (master == null)
                return CreateDefaultPosition(master?.Position ?? Vector3.zero);

            if (effectRadiusTiles <= 0f) effectRadiusTiles = EFFECT_RADIUS_TILES;

            var familiar = FamiliarAPI.GetFamiliar(master);
            Vector3? familiarPos = familiar?.Position;
            float familiarRangeMeters = 0f;
            if (familiar != null && familiarType == PetType.Raven)
                familiarRangeMeters = FamiliarAPI.GetRavenSupportRangeMeters(familiar);

            try
            {
                return familiarType switch
                {
                    PetType.ServoskullSwarm => FindBuffCenterPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters),
                    PetType.Raven => FindRavenOptimalPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters),

                    PetType.Mastiff => FindApprehendPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters),
                    PetType.Eagle => FindDisruptPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters),

                    _ => FindBuffCenterPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters)
                };
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[FamiliarPositioner] FindOptimalPosition error");
                return CreateDefaultPosition(master.Position);
            }
        }

        public static bool ShouldRelocate(
            BaseUnitEntity familiar,
            PositionScore optimalPosition,
            float currentDistanceToOptimal,
            int currentAlliesInRange = 0,
            int currentEnemiesInRange = 0)
        {
            if (familiar == null || optimalPosition == null)
                return false;

            float distanceTiles = CombatAPI.MetersToTiles(currentDistanceToOptimal);
            if (distanceTiles < MIN_RELOCATE_DISTANCE_TILES)
                return false;

            bool isDebuffMode = !optimalPosition.IsBuffPhase;

            int totalAffected = optimalPosition.AlliesInRange + optimalPosition.EnemiesInRange;
            if (totalAffected < 1)
                return false;

            int alliesGained = optimalPosition.AlliesInRange - currentAlliesInRange;
            int enemiesGained = optimalPosition.EnemiesInRange - currentEnemiesInRange;
            int netGain = alliesGained + enemiesGained;

            if (isDebuffMode && enemiesGained >= 1)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] ShouldRelocate: Yes (DEBUFF MODE - enemy gain={enemiesGained}, " +
                    $"allies {currentAlliesInRange}→{optimalPosition.AlliesInRange}, " +
                    $"enemies {currentEnemiesInRange}→{optimalPosition.EnemiesInRange})");
                return true;
            }

            if (netGain < 1)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] ShouldRelocate: No (no coverage gain: " +
                    $"allies {currentAlliesInRange}→{optimalPosition.AlliesInRange}, " +
                    $"enemies {currentEnemiesInRange}→{optimalPosition.EnemiesInRange}, " +
                    $"phase={( isDebuffMode ? "DEBUFF" : "BUFF")})");
                return false;
            }

            Log.Analysis.Debug($"[FamiliarPositioner] ShouldRelocate: Yes (distance={distanceTiles:F1} tiles, gain=+{netGain}, allies {currentAlliesInRange}→{optimalPosition.AlliesInRange}, enemies {currentEnemiesInRange}→{optimalPosition.EnemiesInRange})");
            return true;
        }

        #endregion

        #region Position Strategies

        private static PositionScore FindBuffCenterPosition(
            BaseUnitEntity master,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            float maxRangeMeters = 0f,
            float effectRadiusTiles = 0f,
            Vector3? familiarPos = null,
            float familiarRangeMeters = 0f)
        {
            CollectionHelper.FillWhere(allies, _sharedValidAllies, a => a != null && a.IsConscious && !FamiliarAPI.IsFamiliar(a));
            var validAllies = _sharedValidAllies;

            if (validAllies.Count == 0)
                return CreateDefaultPosition(master.Position);

            Vector3 centroid = CalculateCentroid(validAllies);

            var bestPosition = FindBestPositionAroundPoint(
                centroid,
                master,
                validAllies,
                enemies ?? new List<BaseUnitEntity>(),
                prioritizeAllies: true,
                maxRangeMeters: maxRangeMeters,
                familiarPos: familiarPos,
                familiarRangeMeters: familiarRangeMeters,
                effectRadiusTiles: effectRadiusTiles);

            Log.Analysis.Debug($"[FamiliarPositioner] BuffCenter: {bestPosition}");
            return bestPosition;
        }

        private static PositionScore FindRavenOptimalPosition(
            BaseUnitEntity master,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            float maxRangeMeters = 0f,
            float effectRadiusTiles = 0f,
            Vector3? familiarPos = null,
            float familiarRangeMeters = 0f)
        {
            CollectionHelper.FillWhere(allies, _sharedValidAllies, a => a != null && a.IsConscious && !FamiliarAPI.IsFamiliar(a));
            var validAllies = _sharedValidAllies;
            CollectionHelper.FillWhere(enemies, _sharedValidEnemies, e => e != null && e.IsConscious);
            var validEnemies = _sharedValidEnemies;

            float buffCoverage = Core.AllyStateCache.GetPsychicBuffCoverage();
            int totalBuffTypes = Core.AllyStateCache.MasterWarpRelayBuffCount;

            bool isBuffPhase = totalBuffTypes > 0 && buffCoverage < 0.6f;

            if (isBuffPhase)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] Raven BUFF PHASE: coverage={buffCoverage:P0} ({totalBuffTypes} WR buff types, {Core.AllyStateCache.AllyCount} allies)");
                var buffPos = FindBuffCenterPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters);
                buffPos.Reason = $"Buff phase (psychic coverage={buffCoverage:P0})";
                buffPos.IsBuffPhase = true;
                return buffPos;
            }
            else
            {
                Log.Analysis.Debug($"[FamiliarPositioner] Raven ATTACK/DEBUFF PHASE: coverage={buffCoverage:P0} - moving to enemy cluster");

                if (validEnemies.Count > 0)
                {
                    var enemyClusterCenter = FindEnemyClusterCenter(validEnemies, effectRadiusTiles, (Vector3?)master.Position);
                    var attackPos = FindBestPositionAroundPoint(
                        enemyClusterCenter,
                        master,
                        validAllies,
                        validEnemies,
                        prioritizeAllies: false,
                        maxRangeMeters: maxRangeMeters,
                        familiarPos: familiarPos,
                        familiarRangeMeters: familiarRangeMeters,
                        effectRadiusTiles: effectRadiusTiles);

                    attackPos.Reason = $"Attack phase - enemy cluster ({attackPos.EnemiesInRange} enemies)";
                    attackPos.IsBuffPhase = false;

                    if (familiarPos.HasValue)
                    {
                        float distFromRaven = Vector3.Distance(familiarPos.Value, attackPos.Position);
                        Log.Analysis.Debug($"[FamiliarPositioner] Raven Attack: {attackPos} (dist from Raven={distFromRaven:F1}m, supportRange={familiarRangeMeters:F1}m)");
                    }
                    else
                    {
                        Log.Analysis.Debug($"[FamiliarPositioner] Raven Attack: {attackPos}");
                    }
                    return attackPos;
                }

                var fallbackPos = FindBuffCenterPosition(master, allies, enemies, maxRangeMeters, effectRadiusTiles, familiarPos, familiarRangeMeters);
                fallbackPos.IsBuffPhase = false;
                return fallbackPos;
            }
        }

        private static PositionScore FindApprehendPosition(
            BaseUnitEntity master,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            float maxRangeMeters = 0f,
            float effectRadiusTiles = 0f,
            Vector3? familiarPos = null,
            float familiarRangeMeters = 0f)
        {
            CollectionHelper.FillWhere(enemies, _sharedValidEnemies, e => e != null && e.IsConscious);
            var validEnemies = _sharedValidEnemies;

            if (validEnemies.Count == 0)
                return CreateDefaultPosition(master.Position);

            _sharedThreateningEnemies.Clear();
            float t1 = float.MinValue, t2 = float.MinValue, t3 = float.MinValue;
            BaseUnitEntity e1 = null, e2 = null, e3 = null;
            for (int i = 0; i < validEnemies.Count; i++)
            {
                var e = validEnemies[i];
                if (!IsRangedOrCasterEnemy(e)) continue;
                float t = EstimateThreat(e);
                if (t > t1) { t3 = t2; e3 = e2; t2 = t1; e2 = e1; t1 = t; e1 = e; }
                else if (t > t2) { t3 = t2; e3 = e2; t2 = t; e2 = e; }
                else if (t > t3) { t3 = t; e3 = e; }
            }
            if (e1 != null) _sharedThreateningEnemies.Add(e1);
            if (e2 != null) _sharedThreateningEnemies.Add(e2);
            if (e3 != null) _sharedThreateningEnemies.Add(e3);

            if (_sharedThreateningEnemies.Count == 0)
            {
                int takeCount = Math.Min(3, validEnemies.Count);
                for (int i = 0; i < takeCount; i++)
                    _sharedThreateningEnemies.Add(validEnemies[i]);
            }
            var threateningEnemies = _sharedThreateningEnemies;

            Vector3 targetCenter = CalculateCentroid(threateningEnemies);

            var bestPosition = FindBestPositionAroundPoint(
                targetCenter,
                master,
                allies ?? new List<BaseUnitEntity>(),
                validEnemies,
                prioritizeAllies: false,
                maxRangeMeters: maxRangeMeters,
                familiarPos: familiarPos,
                familiarRangeMeters: familiarRangeMeters,
                effectRadiusTiles: effectRadiusTiles);

            bestPosition.Reason = $"Near threatening enemies ({threateningEnemies.Count})";
            Log.Analysis.Debug($"[FamiliarPositioner] Apprehend: {bestPosition}");
            return bestPosition;
        }

        private static PositionScore FindDisruptPosition(
            BaseUnitEntity master,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            float maxRangeMeters = 0f,
            float effectRadiusTiles = 0f,
            Vector3? familiarPos = null,
            float familiarRangeMeters = 0f)
        {
            CollectionHelper.FillWhere(enemies, _sharedValidEnemies, e => e != null && e.IsConscious);
            var validEnemies = _sharedValidEnemies;

            if (validEnemies.Count == 0)
                return CreateDefaultPosition(master.Position);

            var bestClusterCenter = FindEnemyClusterCenter(validEnemies, effectRadiusTiles, (Vector3?)master.Position);

            var bestPosition = FindBestPositionAroundPoint(
                bestClusterCenter,
                master,
                allies ?? new List<BaseUnitEntity>(),
                validEnemies,
                prioritizeAllies: false,
                maxRangeMeters: maxRangeMeters,
                familiarPos: familiarPos,
                familiarRangeMeters: familiarRangeMeters,
                effectRadiusTiles: effectRadiusTiles);

            bestPosition.Reason = "Enemy cluster center";
            Log.Analysis.Debug($"[FamiliarPositioner] Disrupt: {bestPosition}");
            return bestPosition;
        }

        #endregion

        #region Position Calculation Helpers

        internal static IEnumerable<CustomGridNodeBase> GetValidNodesAround(
            BaseUnitEntity familiar,
            Vector3 center,
            int radius)
        {
            var centerNode = center.GetNearestNodeXZ() as CustomGridNodeBase;
            if (centerNode == null)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] GetValidNodesAround: centerNode is null for center={center}");
                yield break;
            }

            Log.Analysis.Debug($"[FamiliarPositioner] GetValidNodesAround: center=({center.x:F1},{center.y:F1},{center.z:F1}) -> " +
                $"centerNode.Vector3Position=({centerNode.Vector3Position.x:F1},{centerNode.Vector3Position.y:F1},{centerNode.Vector3Position.z:F1})");

            int validCount = 0;
            foreach (var node in GridAreaHelper.GetNodesSpiralAround(
                centerNode,
                familiar?.SizeRect ?? new IntRect(0, 0, 0, 0),
                radius,
                ignoreHeightDiff: true))
            {
                if (familiar != null && familiar.CanStandHere(node, null))
                {
                    validCount++;
                    if (validCount <= 5)
                    {
                        Log.Analysis.Debug($"[FamiliarPositioner] ValidNode #{validCount}: ({node.Vector3Position.x:F1},{node.Vector3Position.y:F1},{node.Vector3Position.z:F1})");
                    }
                    yield return node;
                }
                else if (familiar == null && node.Walkable)
                {
                    yield return node;
                }
            }

            Log.Analysis.Debug($"[FamiliarPositioner] GetValidNodesAround: Found {validCount} valid nodes");
        }

        private static PositionScore FindBestPositionAroundPoint(
            Vector3 center,
            BaseUnitEntity master,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            bool prioritizeAllies,
            float maxRangeMeters = 0f,
            Vector3? familiarPos = null,
            float familiarRangeMeters = 0f,
            float effectRadiusTiles = 0f)
        {
            PositionScore best = null;
            float bestScore = float.MinValue;
            Vector3 masterPos = master?.Position ?? center;

            bool hasRangeLimit = maxRangeMeters > 0f;
            int rawTiles = hasRangeLimit
                ? Math.Max(1, (int)CombatAPI.MetersToTiles(maxRangeMeters))
                : MAX_SEARCH_RADIUS_TILES;
            int maxRangeTiles = Math.Min(rawTiles, MAX_SEARCH_RADIUS_TILES);

            BaseUnitEntity familiar = FamiliarAPI.GetFamiliar(master);

            foreach (var node in GetValidNodesAround(familiar, center, maxRangeTiles))
            {
                Vector3 pos = node.Vector3Position;

                if (hasRangeLimit && Vector3.Distance(masterPos, pos) > maxRangeMeters)
                    continue;

                if (familiarPos.HasValue && familiarRangeMeters > 0f)
                {
                    if (Vector3.Distance(familiarPos.Value, pos) > familiarRangeMeters)
                        continue;
                }

                var score = EvaluatePosition(pos, allies, enemies, prioritizeAllies, effectRadiusTiles,
                    prioritizeAllies ? null : (Vector3?)masterPos);
                if (score.Score > bestScore)
                {
                    bestScore = score.Score;
                    best = score;
                }
            }

            if (best == null && familiarPos.HasValue && familiarRangeMeters > 0f)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] No position within familiar range from center ({center.x:F1}, {center.z:F1}) — searching from familiar position");
                int famRangeTiles = Math.Min(
                    Math.Max(1, (int)CombatAPI.MetersToTiles(familiarRangeMeters)),
                    MAX_SEARCH_RADIUS_TILES);

                foreach (var node in GetValidNodesAround(familiar, familiarPos.Value, famRangeTiles))
                {
                    Vector3 pos = node.Vector3Position;
                    if (Vector3.Distance(familiarPos.Value, pos) > familiarRangeMeters)
                        continue;
                    if (hasRangeLimit && Vector3.Distance(masterPos, pos) > maxRangeMeters)
                        continue;

                    var score = EvaluatePosition(pos, allies, enemies, prioritizeAllies, effectRadiusTiles,
                        prioritizeAllies ? null : (Vector3?)masterPos);
                    if (score.Score > bestScore)
                    {
                        bestScore = score.Score;
                        best = score;
                    }
                }

                if (best != null)
                    Log.Analysis.Debug($"[FamiliarPositioner] Fallback found: ({best.Position.x:F1}, {best.Position.z:F1}) Score={best.Score:F1}");
            }

            if (best == null)
            {
                Log.Analysis.Debug($"[FamiliarPositioner] No valid position found around ({center.x:F1}, {center.z:F1})");
                return CreateDefaultPosition(center);
            }

            Log.Analysis.Debug($"[FamiliarPositioner] Found best position: ({best.Position.x:F1}, {best.Position.y:F1}, {best.Position.z:F1}) Score={best.Score:F1}");
            return best;
        }

        private static PositionScore EvaluatePosition(
            Vector3 position,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies,
            bool prioritizeAllies,
            float effectRadiusTiles = 0f,
            Vector3? masterPos = null)
        {
            float radius = effectRadiusTiles > 0f ? effectRadiusTiles : EFFECT_RADIUS_TILES;
            int alliesInRange = FamiliarAPI.CountAlliesInRadius(position, radius, allies);
            int enemiesInRange = FamiliarAPI.CountEnemiesInRadius(position, radius, enemies);

            float score;
            if (prioritizeAllies)
            {
                score = alliesInRange * 30f + enemiesInRange * 5f;

                if (alliesInRange >= 3) score += 50f;
            }
            else
            {
                score = enemiesInRange * 30f + alliesInRange * 5f;

                if (enemiesInRange >= 2) score += 40f;

                if (masterPos.HasValue)
                {
                    float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(position, masterPos.Value));
                    score -= distTiles * 1.5f;
                }
            }

            return new PositionScore
            {
                Position = position,
                AlliesInRange = alliesInRange,
                EnemiesInRange = enemiesInRange,
                Score = score,
                Reason = prioritizeAllies ? "Ally coverage" : "Enemy coverage"
            };
        }

        private static Vector3 CalculateCentroid(List<BaseUnitEntity> units)
        {
            if (units == null || units.Count == 0)
                return Vector3.zero;

            Vector3 sum = Vector3.zero;
            int count = 0;

            foreach (var unit in units)
            {
                if (unit != null)
                {
                    sum += unit.Position;
                    count++;
                }
            }

            return count > 0 ? sum / count : Vector3.zero;
        }

        private static Vector3 FindEnemyClusterCenter(
            List<BaseUnitEntity> enemies,
            float effectRadiusTiles = 0f,
            Vector3? masterPos = null)
        {
            if (enemies == null || enemies.Count == 0)
                return Vector3.zero;

            float radius = effectRadiusTiles > 0f ? effectRadiusTiles : EFFECT_RADIUS_TILES;

            Vector3 bestCenter = enemies[0].Position;
            float bestScore = float.MinValue;

            foreach (var enemy in enemies)
            {
                int count = FamiliarAPI.CountEnemiesInRadius(enemy.Position, radius, enemies);
                float score = count * 10f;

                if (masterPos.HasValue)
                {
                    float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(enemy.Position, masterPos.Value));
                    score -= distTiles * 0.5f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestCenter = enemy.Position;
                }
            }

            var nearbyEnemies = FamiliarAPI.GetEnemiesInRadius(bestCenter, radius, enemies);
            return CalculateCentroid(nearbyEnemies);
        }

        private static bool IsRangedOrCasterEnemy(BaseUnitEntity enemy)
        {
            if (enemy == null) return false;

            try
            {
                var weapon = enemy.Body?.PrimaryHand?.MaybeWeapon;
                if (weapon != null && weapon.Blueprint?.IsMelee == false)
                    return true;

                var secondaryWeapon = enemy.Body?.SecondaryHand?.MaybeWeapon;
                if (secondaryWeapon != null && secondaryWeapon.Blueprint?.IsMelee == false)
                    return true;
            }
            catch
            {
            }

            return false;
        }

        private static float EstimateThreat(BaseUnitEntity enemy)
        {
            if (enemy == null) return 0f;

            float threat = 0f;

            try
            {
                float hpRatio = enemy.Health.HitPointsLeft / (float)enemy.Health.MaxHitPoints;
                threat += (1f - hpRatio) * 10f;

                if (IsRangedOrCasterEnemy(enemy))
                    threat += 30f;
            }
            catch
            {
                threat = 10f;
            }

            return threat;
        }

        private static PositionScore CreateDefaultPosition(Vector3 position)
        {
            return new PositionScore
            {
                Position = position,
                AlliesInRange = 0,
                EnemiesInRange = 0,
                Score = 0f,
                Reason = "Default (no valid targets)"
            };
        }

        #endregion
    }
}
