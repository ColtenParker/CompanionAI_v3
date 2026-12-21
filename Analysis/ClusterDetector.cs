using System;
using System.Collections.Generic;
using CompanionAI_v3.Logging;
// using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using UnityEngine;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Analysis
{
    public class EnemyCluster
    {
        public Vector3 Center { get; set; }

        public List<BaseUnitEntity> Enemies { get; set; } = new List<BaseUnitEntity>();

        public float Radius { get; set; }

        public float AverageSpread { get; set; }

        public float Density { get; set; }

        public float QualityScore { get; set; }

        public int Count => Enemies.Count;

        public bool IsValid => Count >= ClusterDetector.MIN_CLUSTER_SIZE;

        public void Reset()
        {
            Center = Vector3.zero;
            Enemies.Clear();
            Radius = 0f;
            AverageSpread = 0f;
            Density = 0f;
            QualityScore = 0f;
        }
    }

    public static class ClusterDetector
    {
        #region Configuration

        public const float DEFAULT_CLUSTER_RADIUS = 6f;

        public const int DEFAULT_MIN_CLUSTER_SIZE = 2;

        public static int MIN_CLUSTER_SIZE =>
            Math.Max(2, AIConfig.GetAoEConfig()?.MinClusterSize ?? DEFAULT_MIN_CLUSTER_SIZE);

        private static int MaxClusters =>
            ModSettings.Instance?.MaxClusters ?? 5;

        private static int MaxPositionsToEvaluate =>
            ModSettings.Instance?.MaxPositionsToEvaluate ?? 25;

        #endregion

        #region Zero-alloc

        private static readonly Stack<EnemyCluster> _clusterPool = new Stack<EnemyCluster>(8);

        private static readonly List<EnemyCluster> _activeClusters = new List<EnemyCluster>(8);

        private static readonly HashSet<BaseUnitEntity> _sharedAssignedSet = new HashSet<BaseUnitEntity>();

        private static readonly Queue<BaseUnitEntity> _sharedQueue = new Queue<BaseUnitEntity>(16);
        private static readonly HashSet<BaseUnitEntity> _sharedInClusterSet = new HashSet<BaseUnitEntity>();

        private static readonly List<BaseUnitEntity> _sharedValidEnemies = new List<BaseUnitEntity>(16);

        private static EnemyCluster RentCluster()
        {
            return _clusterPool.Count > 0 ? _clusterPool.Pop() : new EnemyCluster();
        }

        private static void ReturnCluster(EnemyCluster cluster)
        {
            cluster.Reset();
            _clusterPool.Push(cluster);
        }

        #endregion

        #region Main API

        public static List<EnemyCluster> FindClusters(
            List<BaseUnitEntity> enemies,
            float maxClusterRadius = DEFAULT_CLUSTER_RADIUS,
            int minClusterSize = -1)
        {
            for (int i = 0; i < _activeClusters.Count; i++)
                ReturnCluster(_activeClusters[i]);
            _activeClusters.Clear();

            int effectiveMinSize = minClusterSize < 0 ? MIN_CLUSTER_SIZE : minClusterSize;

            if (enemies == null || enemies.Count < effectiveMinSize)
                return _activeClusters;

            try
            {
                _sharedValidEnemies.Clear();
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    if (e != null && e.IsConscious)
                        _sharedValidEnemies.Add(e);
                }

                if (_sharedValidEnemies.Count < effectiveMinSize)
                    return _activeClusters;

                PerformGreedyCluster(_sharedValidEnemies, maxClusterRadius, effectiveMinSize);

                for (int i = 0; i < _activeClusters.Count; i++)
                {
                    CalculateClusterMetrics(_activeClusters[i]);
                }

                _activeClusters.Sort((a, b) => b.QualityScore.CompareTo(a.QualityScore));

                int maxClusters = MaxClusters;
                for (int i = _activeClusters.Count - 1; i >= 0; i--)
                {
                    var c = _activeClusters[i];
                    if (!c.IsValid || i >= maxClusters)
                    {
                        ReturnCluster(c);
                        _activeClusters.RemoveAt(i);
                    }
                }

                return _activeClusters;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[ClusterDetector] Error in FindClusters");
                for (int i = 0; i < _activeClusters.Count; i++)
                    ReturnCluster(_activeClusters[i]);
                _activeClusters.Clear();
                return _activeClusters;
            }
        }

        public static EnemyCluster FindBestClusterForAbility(
            AbilityData ability,
            BaseUnitEntity caster,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies,
            int minEnemiesForAoE = 2)
        {
            if (ability == null || caster == null || enemies == null)
                return null;

            try
            {
                float aoERadius = CombatAPI.GetAoERadius(ability);
                if (aoERadius <= 0) aoERadius = 3f;

                float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);

                var clusters = FindClusters(enemies, aoERadius);

                EnemyCluster bestCluster = null;
                float bestScore = 0f;

                for (int i = 0; i < clusters.Count; i++)
                {
                    var c = clusters[i];

                    if (c.Count < minEnemiesForAoE)
                        continue;

                    if (CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, c.Center)) > abilityRange)
                        continue;

                    ApplyAllyPenalty(c, allies, caster, aoERadius, ability);

                    if (c.QualityScore > 0 && c.QualityScore > bestScore)
                    {
                        bestScore = c.QualityScore;
                        bestCluster = c;
                    }
                }

                return bestCluster;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[ClusterDetector] Error in FindBestClusterForAbility");
                return null;
            }
        }

        public static Vector3? FindOptimalAoEPosition(
            EnemyCluster cluster,
            AbilityData ability,
            BaseUnitEntity caster,
            List<BaseUnitEntity> allies,
            float aoERadius)
        {
            if (cluster == null || !cluster.IsValid || ability == null || caster == null)
                return null;

            try
            {
                float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);

                var aoeConfig = AIConfig.GetAoEConfig();
                int maxPlayerAlliesHit = aoeConfig?.MaxPlayerAlliesHit ?? 1;

                Vector3 bestPosition = cluster.Center;
                int bestHits = CountEnemiesInRadius(cluster.Center, cluster.Enemies, aoERadius, ability, caster);

                float searchStep = aoERadius / 3f;
                float searchRadius = cluster.Radius + searchStep;

                int positionsChecked = 0;
                int maxPositions = MaxPositionsToEvaluate;

                for (float dx = -searchRadius; dx <= searchRadius && positionsChecked < maxPositions; dx += searchStep)
                {
                    for (float dz = -searchRadius; dz <= searchRadius && positionsChecked < maxPositions; dz += searchStep)
                    {
                        positionsChecked++;

                        Vector3 testPos = cluster.Center + new Vector3(dx, 0, dz);

                        if (CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, testPos)) > abilityRange)
                            continue;

                        if (BattlefieldGrid.Instance.IsValid && !BattlefieldGrid.Instance.IsWalkable(testPos))
                            continue;

                        int hits = CountEnemiesInRadius(testPos, cluster.Enemies, aoERadius, ability, caster);

                        if (hits < bestHits)
                            continue;

                        int allyHits = CountAlliesInRadius(testPos, allies, caster, aoERadius, ability);
                        if (allyHits > maxPlayerAlliesHit)
                            continue;

                        if (hits > bestHits || (hits == bestHits && allyHits == 0))
                        {
                            bestHits = hits;
                            bestPosition = testPos;
                        }
                    }
                }

                if (bestHits <= 0)
                {
                    Log.Analysis.Debug($"[ClusterDetector] No valid AoE position found (0 hits). Skipping.");
                    return null;
                }

                Log.Analysis.Debug($"[ClusterDetector] Optimal position: {bestHits} hits at ({bestPosition.x:F1}, {bestPosition.z:F1})");
                return bestPosition;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[ClusterDetector] Error in FindOptimalAoEPosition");
                return cluster?.Center;
            }
        }

        #endregion

        #region Clustering Algorithm

        private static void PerformGreedyCluster(
            List<BaseUnitEntity> enemies,
            float maxRadius,
            int minSize)
        {
            _sharedAssignedSet.Clear();

            while (_sharedAssignedSet.Count < enemies.Count)
            {
                BaseUnitEntity bestSeed = null;
                int bestNeighborCount = 0;

                for (int i = 0; i < enemies.Count; i++)
                {
                    var enemy = enemies[i];
                    if (_sharedAssignedSet.Contains(enemy)) continue;

                    int neighborCount = CountNeighbors(enemy, enemies, maxRadius);
                    if (neighborCount > bestNeighborCount)
                    {
                        bestNeighborCount = neighborCount;
                        bestSeed = enemy;
                    }
                }

                if (bestSeed == null || bestNeighborCount < minSize - 1)
                    break;

                var cluster = RentCluster();
                PerformExpandCluster(bestSeed, enemies, maxRadius, cluster);

                if (cluster.Count >= minSize)
                {
                    _activeClusters.Add(cluster);
                    for (int i = 0; i < cluster.Enemies.Count; i++)
                        _sharedAssignedSet.Add(cluster.Enemies[i]);
                }
                else
                {
                    ReturnCluster(cluster);
                    _sharedAssignedSet.Add(bestSeed);
                }
            }
        }

        private static int CountNeighbors(
            BaseUnitEntity seed,
            List<BaseUnitEntity> enemies,
            float radius)
        {
            int count = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                var e = enemies[i];
                if (e == seed) continue;
                if (_sharedAssignedSet.Contains(e)) continue;
                if (CombatCache.GetDistanceInTiles(seed, e) > radius) continue;
                if (Mathf.Abs(seed.Position.y - e.Position.y) > CombatAPI.AoELevelDiffCircle) continue;
                count++;
            }
            return count;
        }

        private static void PerformExpandCluster(
            BaseUnitEntity seed,
            List<BaseUnitEntity> enemies,
            float maxRadius,
            EnemyCluster cluster)
        {
            _sharedQueue.Clear();
            _sharedInClusterSet.Clear();

            _sharedQueue.Enqueue(seed);
            _sharedInClusterSet.Add(seed);

            while (_sharedQueue.Count > 0)
            {
                var current = _sharedQueue.Dequeue();
                cluster.Enemies.Add(current);

                Vector3 clusterCenter = CalculateCenter(cluster.Enemies);

                for (int i = 0; i < enemies.Count; i++)
                {
                    var enemy = enemies[i];
                    if (_sharedAssignedSet.Contains(enemy)) continue;
                    if (_sharedInClusterSet.Contains(enemy)) continue;

                    float dist = CombatAPI.MetersToTiles(Vector3.Distance(clusterCenter, enemy.Position));
                    float heightDiff = Mathf.Abs(clusterCenter.y - enemy.Position.y);
                    if (dist <= maxRadius && heightDiff <= CombatAPI.AoELevelDiffCircle)
                    {
                        _sharedQueue.Enqueue(enemy);
                        _sharedInClusterSet.Add(enemy);
                    }
                }
            }

            cluster.Center = CalculateCenter(cluster.Enemies);
        }

        private static Vector3 CalculateCenter(List<BaseUnitEntity> enemies)
        {
            if (enemies.Count == 0)
                return Vector3.zero;

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < enemies.Count; i++)
                sum += enemies[i].Position;

            return sum / enemies.Count;
        }

        #endregion

        #region Scoring

        private static void CalculateClusterMetrics(EnemyCluster cluster)
        {
            if (cluster.Enemies.Count == 0)
            {
                cluster.QualityScore = 0;
                return;
            }

            float maxDist = 0f;
            float totalDist = 0f;

            for (int i = 0; i < cluster.Enemies.Count; i++)
            {
                float dist = Vector3.Distance(cluster.Center, cluster.Enemies[i].Position);
                if (dist > maxDist) maxDist = dist;
                totalDist += dist;
            }

            cluster.Radius = maxDist;
            cluster.AverageSpread = totalDist / cluster.Enemies.Count;

            float area = Mathf.PI * maxDist * maxDist;
            cluster.Density = area > 0.1f ? cluster.Enemies.Count / area : 0f;


            float countScore = cluster.Count * 20f;
            float tightnessBonus = Mathf.Clamp01(1f - cluster.AverageSpread / 5f) * 30f;
            float densityBonus = Mathf.Clamp01(cluster.Density * 10f) * 20f;

            cluster.QualityScore = countScore + tightnessBonus + densityBonus;

            Log.Analysis.Debug($"[ClusterDetector] Cluster: {cluster.Count} enemies, " +
                $"spread={cluster.AverageSpread:F1}m, density={cluster.Density:F2}, " +
                $"score={cluster.QualityScore:F0}");
        }

        private static void ApplyAllyPenalty(
            EnemyCluster cluster,
            List<BaseUnitEntity> allies,
            BaseUnitEntity caster,
            float aoERadius,
            AbilityData ability = null)
        {
            if (allies == null) return;

            var aoeConfig = AIConfig.GetAoEConfig();
            int maxPlayerAlliesHit = aoeConfig?.MaxPlayerAlliesHit ?? 1;
            float npcAllyPenalty = SC.AoEClusterNpcAllyPenalty;

            int playerPartyAlliesInRange = 0;

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && caster != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, cluster.Center, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                    if (nativePatternReady && Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[AoESafety][Native] ClusterAllyPenalty {ability.Name}: pattern precomputed");
                }
                catch (Exception ex)
                {
                    Log.Analysis.Warn($"[AoESafety][Native] ClusterAllyPenalty precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            for (int i = 0; i < allies.Count; i++)
            {
                var ally = allies[i];
                if (ally == null || !ally.IsConscious) continue;
                if (ally == caster) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in ally.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, cluster.Center, ally, aoERadius);
                }
                if (!inRange) continue;

                try
                {
                    if (!caster.IsPlayerEnemy && ally.IsInPlayerParty)
                    {
                        playerPartyAlliesInRange++;

                        if (playerPartyAlliesInRange > maxPlayerAlliesHit)
                        {
                            cluster.QualityScore = -1000f;
                            Log.Analysis.Debug($"[ClusterDetector] Cluster invalidated: {playerPartyAlliesInRange} player allies > max {maxPlayerAlliesHit}");
                            return;
                        }
                    }
                    else
                    {
                        cluster.QualityScore -= npcAllyPenalty;
                    }
                }
                catch (Exception ex)
                {
                    Log.Analysis.Error(ex, $"[ClusterDetector] ApplyAllyPenalty error for {ally?.CharacterName}");
                }
            }
        }

        #endregion

        #region Helpers

        private static int CountEnemiesInRadius(Vector3 center, List<BaseUnitEntity> enemies, float radius, AbilityData ability = null, BaseUnitEntity caster = null)
        {
            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && caster != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, center, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                    if (nativePatternReady && Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[AoESafety][Native] ClusterCountEnemies {ability.Name}: pattern precomputed");
                }
                catch (Exception ex)
                {
                    Log.Analysis.Warn($"[AoESafety][Native] ClusterCountEnemies precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            int count = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                var e = enemies[i];
                if (e == null || !e.IsConscious) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in e.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, center, e, radius);
                }
                if (inRange) count++;
            }
            return count;
        }

        private static int CountAlliesInRadius(
            Vector3 center,
            List<BaseUnitEntity> allies,
            BaseUnitEntity caster,
            float radius,
            AbilityData ability = null)
        {
            if (allies == null) return 0;

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && caster != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, center, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                    if (nativePatternReady && Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[AoESafety][Native] ClusterCountAllies {ability.Name}: pattern precomputed");
                }
                catch (Exception ex)
                {
                    Log.Analysis.Warn($"[AoESafety][Native] ClusterCountAllies precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            int count = 0;
            for (int i = 0; i < allies.Count; i++)
            {
                var a = allies[i];
                if (a == null || !a.IsConscious || a == caster) continue;
                if (caster.IsPlayerEnemy || !a.IsInPlayerParty) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in a.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, center, a, radius);
                }
                if (inRange) count++;
            }
            return count;
        }

        #endregion
    }
}
