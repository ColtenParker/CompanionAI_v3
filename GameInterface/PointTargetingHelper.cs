using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.Controllers;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.Utility;
using Kingmaker.View;
using Kingmaker.View.Covers;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    /// </summary>
    public static class PointTargetingHelper
    {
        public static List<CustomGridNodeBase> FindValidLandingCells(
            CustomGridNodeBase originNode,
            int maxRangeTiles,
            int minRangeTiles = 2,
            float maxHeightDiff = 1.5f)
        {
            var result = new List<CustomGridNodeBase>();

            if (originNode == null)
            {
                Log.Engine.Debug("[PointTargetingHelper] originNode is null");
                return result;
            }

            var controller = Game.Instance?.CustomGridNodeController;
            if (controller == null)
            {
                Log.Engine.Debug("[PointTargetingHelper] CustomGridNodeController is null");
                return result;
            }

            var graph = CustomGridNode.GetGridGraph(originNode.GraphIndex);
            if (graph == null)
            {
                Log.Engine.Debug("[PointTargetingHelper] Graph is null");
                return result;
            }

            int cx = originNode.XCoordinateInGrid;
            int cz = originNode.ZCoordinateInGrid;
            float originY = ((Vector3)originNode.Vector3Position).y;

            int scannedCells = 0;
            int validCells = 0;
            int heightFiltered = 0;

            for (int dx = -maxRangeTiles; dx <= maxRangeTiles; dx++)
            {
                for (int dz = -maxRangeTiles; dz <= maxRangeTiles; dz++)
                {
                    int absDx = Math.Abs(dx);
                    int absDz = Math.Abs(dz);
                    int dist = Math.Max(absDx, absDz) + Math.Min(absDx, absDz) / 2;

                    if (dist > maxRangeTiles || dist < minRangeTiles)
                        continue;

                    var node = graph.GetNode(cx + dx, cz + dz);
                    if (node == null)
                        continue;

                    scannedCells++;

                    if (Analysis.BattlefieldGrid.Instance.IsValid)
                    {
                        if (!Analysis.BattlefieldGrid.Instance.IsWalkable(node))
                            continue;
                    }
                    else if (!node.Walkable)
                    {
                        continue;
                    }

                    if (controller.ContainsUnit(node))
                        continue;

                    float nodeY = ((Vector3)node.Vector3Position).y;
                    float heightDiff = Math.Abs(nodeY - originY);
                    if (heightDiff > maxHeightDiff)
                    {
                        heightFiltered++;
                        continue;
                    }

                    if (!LosCalculations.HasLos(
                            originNode, new IntRect(0, 0, 0, 0),
                            node, new IntRect(0, 0, 0, 0)))
                        continue;

                    result.Add(node);
                    validCells++;
                }
            }

            Log.Engine.Debug($"[PointTargetingHelper] Scanned {scannedCells} cells, found {validCells} valid (heightFiltered={heightFiltered})");
            return result;
        }

        public static CustomGridNodeBase GetBestLandingCell(
            CustomGridNodeBase originNode,
            List<CustomGridNodeBase> validCells,
            List<BaseUnitEntity> enemies,
            bool requireEnemy = true)
        {
            if (validCells == null || validCells.Count == 0)
                return null;

            if (enemies == null || enemies.Count == 0)
            {
                Log.Engine.Debug("[PointTargetingHelper] No enemies provided - skipping Aerial Rush");
                return null;
            }

            CustomGridNodeBase best = null;
            int maxEnemies = -1;
            float maxDistance = 0f;

            Vector3 originPos = (Vector3)originNode.Vector3Position;

            Log.Engine.Debug($"[PointTargetingHelper] Eagle at ({originPos.x:F1}, {originPos.z:F1}), checking {enemies.Count} enemies:");
            foreach (var e in enemies)
            {
                if (e != null && e.IsConscious)
                {
                    float dist = UnityEngine.Vector2.Distance(
                        new UnityEngine.Vector2(originPos.x, originPos.z),
                        new UnityEngine.Vector2(e.Position.x, e.Position.z));
                    Log.Engine.Debug($"  - {e.CharacterName} at ({e.Position.x:F1}, {e.Position.z:F1}), dist={dist:F1}m");
                }
            }

            foreach (var cell in validCells)
            {
                Vector3 cellPos = (Vector3)cell.Vector3Position;
                int enemiesInPath = CountEnemiesInPath(originPos, cellPos, enemies);
                float distance = Vector3.Distance(originPos, cellPos);

                if (enemiesInPath > maxEnemies ||
                    (enemiesInPath == maxEnemies && distance > maxDistance))
                {
                    maxEnemies = enemiesInPath;
                    maxDistance = distance;
                    best = cell;
                }
            }

            if (requireEnemy && maxEnemies <= 0)
            {
                Log.Engine.Debug($"[PointTargetingHelper] No enemies in any path - skipping Aerial Rush");
                return null;
            }

            if (best != null)
            {
                Vector3 bestPos = (Vector3)best.Vector3Position;
                Log.Engine.Debug($"[PointTargetingHelper] Best cell at ({bestPos.x:F1}, {bestPos.z:F1}) " +
                    $"with {maxEnemies} enemies in path, distance {maxDistance:F1}m");
            }

            return best;
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static int CountEnemiesInPath(Vector3 start, Vector3 end, List<BaseUnitEntity> enemies)
        {
            if (enemies == null || enemies.Count == 0)
                return 0;

            int count = 0;

            Vector2 start2D = new Vector2(start.x, start.z);
            Vector2 end2D = new Vector2(end.x, end.z);
            Vector2 direction2D = (end2D - start2D).normalized;
            float pathLength = Vector2.Distance(start2D, end2D);

            float TILE_SIZE = CombatAPI.GridCellSize;
            float PATH_WIDTH = TILE_SIZE * 2f;

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious)
                    continue;

                IntRect sizeRect = enemy.SizeRect;
                int maxSize = Math.Max(sizeRect.Width, sizeRect.Height);
                float enemyRadius = maxSize * TILE_SIZE * 0.5f;

                Vector2 enemyPos2D = new Vector2(enemy.Position.x, enemy.Position.z);
                Vector2 toEnemy = enemyPos2D - start2D;
                float projectionLength = Vector2.Dot(toEnemy, direction2D);

                if (projectionLength < -enemyRadius || projectionLength > pathLength + enemyRadius)
                    continue;

                Vector2 closestPointOnPath = start2D + direction2D * Mathf.Clamp(projectionLength, 0, pathLength);
                float perpendicularDistance = Vector2.Distance(enemyPos2D, closestPointOnPath);

                float hitThreshold = PATH_WIDTH + enemyRadius;

                if (perpendicularDistance <= hitThreshold)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static List<BaseUnitEntity> GetEnemiesInChargePath(
            Vector3 p1Pos, Vector3 p2Pos,
            List<BaseUnitEntity> allEnemies,
            int casterSize = 1)  // Eagle = 1x1
        {
            var hitEnemies = new List<BaseUnitEntity>();

            if (allEnemies == null || allEnemies.Count == 0)
                return hitEnemies;

            var p1Node = p1Pos.GetNearestNodeXZ() as CustomGridNodeBase;
            var p2Node = p2Pos.GetNearestNodeXZ() as CustomGridNodeBase;

            if (p1Node == null || p2Node == null)
            {
                Log.Engine.Debug("[PointTargetingHelper] GetEnemiesInChargePath: P1 or P2 node is null");
                return hitEnemies;
            }

            var pathNodes = GetNodesAlongPath(p1Node, p2Node, casterSize);

            if (pathNodes.Count == 0)
            {
                Log.Engine.Debug("[PointTargetingHelper] GetEnemiesInChargePath: No path nodes found");
                return hitEnemies;
            }

            Log.Engine.Debug($"[PointTargetingHelper] Path from ({p1Node.XCoordinateInGrid},{p1Node.ZCoordinateInGrid}) " +
                $"to ({p2Node.XCoordinateInGrid},{p2Node.ZCoordinateInGrid}): {pathNodes.Count} nodes");

            var pathNodeCoords = new HashSet<(int x, int z)>();
            foreach (var node in pathNodes)
            {
                pathNodeCoords.Add((node.XCoordinateInGrid, node.ZCoordinateInGrid));
            }

            foreach (var enemy in allEnemies)
            {
                if (enemy == null || !enemy.IsConscious)
                    continue;

                var enemyNodes = GetEnemyOccupiedNodeCoords(enemy);

                bool isHit = false;
                foreach (var enemyCoord in enemyNodes)
                {
                    if (pathNodeCoords.Contains(enemyCoord))
                    {
                        isHit = true;
                        break;
                    }
                }

                if (isHit)
                {
                    hitEnemies.Add(enemy);
                    Log.Engine.Debug($"[PointTargetingHelper]   ✓ HIT: {enemy.CharacterName} at ({enemy.Position.x:F1},{enemy.Position.z:F1})");
                }
            }

            return hitEnemies;
        }

        public static List<BaseUnitEntity> GetEnemiesInChargePath(
            Vector3 p1Pos, Vector3 p2Pos,
            List<BaseUnitEntity> allEnemies,
            UnitMovementAgentBase agent,
            int casterSize = 1)
        {
            var hitEnemies = new List<BaseUnitEntity>();

            if (allEnemies == null || allEnemies.Count == 0)
                return hitEnemies;

            if (agent == null)
            {
                Log.Engine.Debug("[PointTargetingHelper] GetEnemiesInChargePath: No agent, fallback to Bresenham");
                return GetEnemiesInChargePath(p1Pos, p2Pos, allEnemies, casterSize);
            }

            try
            {
                var chargePath = TurnBasedPathfindingService.Instance
                    .FindPathChargeTB_Blocking(agent, p1Pos, p2Pos, true, null);

                if (chargePath?.path == null || chargePath.path.Count == 0)
                {
                    Log.Engine.Debug("[PointTargetingHelper] GetEnemiesInChargePath: Charge path failed, fallback to Bresenham");
                    return GetEnemiesInChargePath(p1Pos, p2Pos, allEnemies, casterSize);
                }

                var pathNodeCoords = new HashSet<(int x, int z)>();
                foreach (var graphNode in chargePath.path)
                {
                    var gridNode = graphNode as CustomGridNodeBase;
                    if (gridNode != null)
                    {
                        pathNodeCoords.Add((gridNode.XCoordinateInGrid, gridNode.ZCoordinateInGrid));

                        if (casterSize > 1)
                        {
                            for (int ox = 0; ox < casterSize; ox++)
                            {
                                for (int oz = 0; oz < casterSize; oz++)
                                {
                                    if (ox == 0 && oz == 0) continue;
                                    pathNodeCoords.Add((gridNode.XCoordinateInGrid + ox, gridNode.ZCoordinateInGrid + oz));
                                }
                            }
                        }
                    }
                }

                var p1Node = p1Pos.GetNearestNodeXZ() as CustomGridNodeBase;
                var p2Node = p2Pos.GetNearestNodeXZ() as CustomGridNodeBase;
                Log.Engine.Debug($"[PointTargetingHelper] ActualChargePath from " +
                    $"({p1Node?.XCoordinateInGrid},{p1Node?.ZCoordinateInGrid}) to " +
                    $"({p2Node?.XCoordinateInGrid},{p2Node?.ZCoordinateInGrid}): " +
                    $"{chargePath.path.Count} nodes (actual pathfinding)");

                foreach (var enemy in allEnemies)
                {
                    if (enemy == null || !enemy.IsConscious)
                        continue;

                    var enemyNodes = GetEnemyOccupiedNodeCoords(enemy);

                    bool isHit = false;
                    foreach (var enemyCoord in enemyNodes)
                    {
                        if (pathNodeCoords.Contains(enemyCoord))
                        {
                            isHit = true;
                            break;
                        }
                    }

                    if (isHit)
                    {
                        hitEnemies.Add(enemy);
                        Log.Engine.Debug($"[PointTargetingHelper]   ✓ HIT (actual path): {enemy.CharacterName}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[PointTargetingHelper] GetEnemiesInChargePath ERROR, fallback to Bresenham");
                return GetEnemiesInChargePath(p1Pos, p2Pos, allEnemies, casterSize);
            }

            return hitEnemies;
        }

        public static int CountEnemiesInChargePath(
            Vector3 p1Pos, Vector3 p2Pos,
            List<BaseUnitEntity> allEnemies,
            UnitMovementAgentBase agent,
            int casterSize = 1)
        {
            return GetEnemiesInChargePath(p1Pos, p2Pos, allEnemies, agent, casterSize).Count;
        }

        /// <summary>
        ///
        /// </summary>
        private static List<CustomGridNodeBase> GetNodesAlongPath(
            CustomGridNodeBase startNode,
            CustomGridNodeBase endNode,
            int casterSize = 1)
        {
            var nodes = new List<CustomGridNodeBase>();

            if (startNode == null || endNode == null)
                return nodes;

            var graph = CustomGridNode.GetGridGraph(startNode.GraphIndex);
            if (graph == null)
                return nodes;

            int x0 = startNode.XCoordinateInGrid;
            int z0 = startNode.ZCoordinateInGrid;
            int x1 = endNode.XCoordinateInGrid;
            int z1 = endNode.ZCoordinateInGrid;

            // Bresenham's line algorithm
            int dx = Math.Abs(x1 - x0);
            int dz = Math.Abs(z1 - z0);
            int sx = x0 < x1 ? 1 : -1;
            int sz = z0 < z1 ? 1 : -1;
            int err = dx - dz;

            int x = x0;
            int z = z0;
            CustomGridNodeBase prevNode = null;

            while (true)
            {
                var node = graph.GetNode(x, z);
                if (node != null)
                {
                    if (prevNode != null)
                    {
                        if (!prevNode.ContainsConnection(node))
                        {
                            Log.Engine.Debug($"[PointTargetingHelper] GetNodesAlongPath: Connection BLOCKED at ({prevNode.XCoordinateInGrid},{prevNode.ZCoordinateInGrid}) -> ({node.XCoordinateInGrid},{node.ZCoordinateInGrid})");
                            break;
                        }
                    }

                    nodes.Add(node);
                    prevNode = node;

                    if (casterSize > 1)
                    {
                        for (int ox = 0; ox < casterSize; ox++)
                        {
                            for (int oz = 0; oz < casterSize; oz++)
                            {
                                if (ox == 0 && oz == 0) continue;
                                var additionalNode = graph.GetNode(x + ox, z + oz);
                                if (additionalNode != null && !nodes.Contains(additionalNode))
                                {
                                    nodes.Add(additionalNode);
                                }
                            }
                        }
                    }
                }
                else
                {
                    break;
                }

                if (x == x1 && z == z1)
                    break;

                int e2 = 2 * err;
                if (e2 > -dz)
                {
                    err -= dz;
                    x += sx;
                }
                if (e2 < dx)
                {
                    err += dx;
                    z += sz;
                }
            }

            return nodes;
        }

        private static List<(int x, int z)> GetEnemyOccupiedNodeCoords(BaseUnitEntity enemy)
        {
            var coords = new List<(int x, int z)>();

            if (enemy == null)
                return coords;

            var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
            if (enemyNode == null)
                return coords;

            IntRect sizeRect = enemy.SizeRect;
            int baseX = enemyNode.XCoordinateInGrid;
            int baseZ = enemyNode.ZCoordinateInGrid;

            for (int dx = sizeRect.xmin; dx <= sizeRect.xmax; dx++)
            {
                for (int dz = sizeRect.ymin; dz <= sizeRect.ymax; dz++)
                {
                    coords.Add((baseX + dx, baseZ + dz));
                }
            }

            return coords;
        }

        public static int CountEnemiesInChargePath(
            Vector3 p1Pos, Vector3 p2Pos,
            List<BaseUnitEntity> allEnemies,
            int casterSize = 1)
        {
            return GetEnemiesInChargePath(p1Pos, p2Pos, allEnemies, casterSize).Count;
        }

        public static bool? ChargeLineHitsAnyEnemy(List<TargetWrapper> allTargets, List<BaseUnitEntity> enemies)
        {
            if (allTargets == null || allTargets.Count < 2 || enemies == null) return null;
            var live = enemies.FindAll(e => e != null && e.IsConscious);
            if (live.Count == 0) return null;
            return CountEnemiesInChargePath(allTargets[0].Point, allTargets[1].Point, live) > 0;
        }

        public static bool IsPathClear(Vector3 from, Vector3 to)
        {
            var fromNode = from.GetNearestNodeXZ() as CustomGridNodeBase;
            var toNode = to.GetNearestNodeXZ() as CustomGridNodeBase;

            if (fromNode == null || toNode == null)
                return false;

            return IsPathClear(fromNode, toNode);
        }

        public static bool IsPathClear(CustomGridNodeBase fromNode, CustomGridNodeBase toNode)
        {
            if (fromNode == null || toNode == null)
                return false;

            var graph = CustomGridNode.GetGridGraph(fromNode.GraphIndex);
            if (graph == null)
                return false;

            int x0 = fromNode.XCoordinateInGrid;
            int z0 = fromNode.ZCoordinateInGrid;
            int x1 = toNode.XCoordinateInGrid;
            int z1 = toNode.ZCoordinateInGrid;

            // Bresenham's line algorithm with connection check
            int dx = Math.Abs(x1 - x0);
            int dz = Math.Abs(z1 - z0);
            int sx = x0 < x1 ? 1 : -1;
            int sz = z0 < z1 ? 1 : -1;
            int err = dx - dz;

            int x = x0;
            int z = z0;
            CustomGridNodeBase prevNode = null;

            while (true)
            {
                var node = graph.GetNode(x, z);
                if (node == null)
                    return false;

                if (prevNode != null)
                {
                    if (!prevNode.ContainsConnection(node))
                    {
                        Log.Engine.Debug($"[PointTargetingHelper] IsPathClear: BLOCKED at ({prevNode.XCoordinateInGrid},{prevNode.ZCoordinateInGrid}) -> ({node.XCoordinateInGrid},{node.ZCoordinateInGrid})");
                        return false;
                    }
                }

                prevNode = node;

                if (x == x1 && z == z1)
                    break;

                int e2 = 2 * err;
                if (e2 > -dz)
                {
                    err -= dz;
                    x += sx;
                }
                if (e2 < dx)
                {
                    err += dx;
                    z += sz;
                }
            }

            return true;
        }

        public static bool IsValidLandingCell(
            CustomGridNodeBase originNode,
            CustomGridNodeBase targetNode)
        {
            if (originNode == null || targetNode == null)
                return false;

            var controller = Game.Instance?.CustomGridNodeController;
            if (controller == null)
                return false;

            var grid = Analysis.BattlefieldGrid.Instance;
            if (grid != null && grid.IsValid)
            {
                if (!grid.IsWalkable(targetNode))
                    return false;
            }
            else if (!targetNode.Walkable)
            {
                return false;
            }

            // 2. Unoccupied
            if (controller.ContainsUnit(targetNode))
                return false;

            // 3. LOS
            if (!LosCalculations.HasLos(
                    originNode, new IntRect(0, 0, 0, 0),
                    targetNode, new IntRect(0, 0, 0, 0)))
                return false;

            return true;
        }

        private static CustomGridNodeBase GetFarthestCell(
            CustomGridNodeBase originNode,
            List<CustomGridNodeBase> validCells)
        {
            if (validCells == null || validCells.Count == 0)
                return null;

            CustomGridNodeBase farthest = null;
            float maxDist = 0f;

            Vector3 originPos = (Vector3)originNode.Vector3Position;

            foreach (var cell in validCells)
            {
                float dist = Vector3.Distance(originPos, (Vector3)cell.Vector3Position);
                if (dist > maxDist)
                {
                    maxDist = dist;
                    farthest = cell;
                }
            }

            return farthest;
        }

        /// <summary>
        /// max(|dx|, |dz|) + min(|dx|, |dz|) / 2
        /// </summary>
        public static int GetWarhammerDistance(int dx, int dz)
        {
            int absDx = Math.Abs(dx);
            int absDz = Math.Abs(dz);
            return Math.Max(absDx, absDz) + Math.Min(absDx, absDz) / 2;
        }

        public static int GetWarhammerDistance(CustomGridNodeBase from, CustomGridNodeBase to)
        {
            if (from == null || to == null)
                return int.MaxValue;

            int dx = to.XCoordinateInGrid - from.XCoordinateInGrid;
            int dz = to.ZCoordinateInGrid - from.ZCoordinateInGrid;
            return GetWarhammerDistance(dx, dz);
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static bool FindBestAerialRushPath(
            CustomGridNodeBase masterNode,
            IntRect masterSizeRect,
            int point1RangeTiles,
            int point2RangeTiles,
            List<BaseUnitEntity> enemies,
            out CustomGridNodeBase bestPoint1,
            out CustomGridNodeBase bestPoint2,
            CustomGridNodeBase eagleNode = null,
            BaseUnitEntity eagle = null)
        {
            bestPoint1 = null;
            bestPoint2 = null;

            if (masterNode == null || enemies == null || enemies.Count == 0)
            {
                Log.Engine.Debug("[PointTargetingHelper] FindBestPath: Invalid input");
                return false;
            }

            var controller = Game.Instance?.CustomGridNodeController;
            if (controller == null)
                return false;

            var graph = CustomGridNode.GetGridGraph(masterNode.GraphIndex);
            if (graph == null)
                return false;

            CustomGridNodeBase eagleBaseNode = eagleNode ?? masterNode;
            Vector3 eaglePos = (Vector3)eagleBaseNode.Vector3Position;
            Vector3 masterPos = (Vector3)masterNode.Vector3Position;
            float baseY = eaglePos.y;

            float TILE_SIZE = CombatAPI.GridCellSize;
            const float MAX_HEIGHT_DIFF = 2.5f;

            Log.Engine.Debug($"[PointTargetingHelper] FindBestPath: Master at ({masterPos.x:F1},{masterPos.z:F1}), " +
                $"Eagle at ({eaglePos.x:F1},{eaglePos.z:F1}), " +
                $"P1Range={point1RangeTiles}, P2Range={point2RangeTiles} tiles, Enemies={enemies.Count}");

            var candidates = new List<(CustomGridNodeBase p1, CustomGridNodeBase p2, int enemies, float totalLen, string enemyName)>();
            int candidatesChecked = 0;

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious)
                    continue;

                Vector3 enemyPos = enemy.Position;

                if (Math.Abs(enemyPos.y - baseY) > MAX_HEIGHT_DIFF * 2)
                    continue;

                Vector2 eagleToEnemy2D = new Vector2(enemyPos.x - eaglePos.x, enemyPos.z - eaglePos.z);
                float distEagleToEnemy = eagleToEnemy2D.magnitude;
                if (distEagleToEnemy < TILE_SIZE * 2)
                    continue;

                Vector2 direction2D = eagleToEnemy2D.normalized;

                float[] p1Offsets = { -1f, -2f, 0f };

                foreach (float p1Offset in p1Offsets)
                {
                    float p1DistFromEnemy = p1Offset * TILE_SIZE;
                    Vector3 idealP1 = new Vector3(
                        enemyPos.x - direction2D.x * (-p1DistFromEnemy),
                        baseY,
                        enemyPos.z - direction2D.y * (-p1DistFromEnemy));

                    var point1Node = idealP1.GetNearestNodeXZ() as CustomGridNodeBase;
                    if (point1Node == null)
                        continue;

                    Vector3 p1Pos = (Vector3)point1Node.Vector3Position;

                    if (controller.ContainsUnit(point1Node))
                        continue;

                    if (!point1Node.Walkable)
                        continue;

                    if (Analysis.BattlefieldGrid.Instance.IsValid &&
                        !Analysis.BattlefieldGrid.Instance.IsWalkable(point1Node))
                        continue;

                    float masterToP1Dist = Vector3.Distance(masterPos, p1Pos) / TILE_SIZE;
                    if (masterToP1Dist > point1RangeTiles)
                        continue;

                    if (!LosCalculations.HasLos(masterNode, masterSizeRect, point1Node, new IntRect(0, 0, 0, 0)))
                        continue;

                    float[] landingDistances = { 2f, 4f, 6f, 8f, 10f, 11f };

                    foreach (float landingDist in landingDistances)
                    {
                        float landingMeters = landingDist * TILE_SIZE;

                        Vector3 idealP2 = new Vector3(
                            enemyPos.x + direction2D.x * landingMeters,
                            baseY,
                            enemyPos.z + direction2D.y * landingMeters);

                        var point2Node = idealP2.GetNearestNodeXZ() as CustomGridNodeBase;
                        if (point2Node == null)
                            continue;

                        candidatesChecked++;

                        if (!point2Node.Walkable)
                            continue;

                        if (controller.ContainsUnit(point2Node))
                            continue;

                        if (Analysis.BattlefieldGrid.Instance.IsValid &&
                            !Analysis.BattlefieldGrid.Instance.IsWalkable(point2Node))
                            continue;

                        float p2Y = ((Vector3)point2Node.Vector3Position).y;
                        if (Math.Abs(p2Y - baseY) > MAX_HEIGHT_DIFF)
                            continue;

                        if (!LosCalculations.HasLos(point1Node, new IntRect(0, 0, 0, 0),
                                                    point2Node, new IntRect(0, 0, 0, 0)))
                            continue;

                        if (!IsPathClear(point1Node, point2Node))
                        {
                            Log.Engine.Debug($"[PointTargetingHelper] P1→P2 path BLOCKED by obstacle: ({point1Node.XCoordinateInGrid},{point1Node.ZCoordinateInGrid}) -> ({point2Node.XCoordinateInGrid},{point2Node.ZCoordinateInGrid})");
                            continue;
                        }

                        Vector3 p2Pos = (Vector3)point2Node.Vector3Position;
                        float p1ToP2Dist = Vector3.Distance(p1Pos, p2Pos) / TILE_SIZE;
                        if (p1ToP2Dist > point2RangeTiles)
                            continue;

                        int enemyCount = CountEnemiesInChargePath(p1Pos, p2Pos, enemies);
                        if (enemyCount <= 0)
                            continue;

                        float totalLen = Vector3.Distance(p1Pos, p2Pos);

                        candidates.Add((point1Node, point2Node, enemyCount, totalLen, enemy.CharacterName));
                    }
                }
            }

            Log.Engine.Debug($"[PointTargetingHelper] FindBestPath: Checked {candidatesChecked} candidates, Valid={candidates.Count}");

            candidates.Sort((a, b) =>
            {
                if (a.enemies != b.enemies) return b.enemies.CompareTo(a.enemies);
                return b.totalLen.CompareTo(a.totalLen);
            });

            var eagleAgent = eagle?.MaybeMovementAgent;
            Log.Engine.Debug($"[PointTargetingHelper] Charge validation: eagleAgent={(eagleAgent != null ? "Valid" : "NULL")}, candidates={candidates.Count}");

            foreach (var candidate in candidates)
            {
                Vector3 p1 = (Vector3)candidate.p1.Vector3Position;
                Vector3 p2 = (Vector3)candidate.p2.Vector3Position;

                if (eagleAgent != null)
                {
                    try
                    {
                        var chargePath = TurnBasedPathfindingService.Instance
                            .FindPathChargeTB_Blocking(eagleAgent, eaglePos, p1, true, null);
                        bool hasValidPath = chargePath?.path != null && chargePath.path.Count > 0;

                        if (!hasValidPath)
                        {
                            Log.Engine.Debug($"[PointTargetingHelper] Eagle→P1 Charge FAILED: " +
                                $"Eagle({eaglePos.x:F1},{eaglePos.z:F1}) -> P1({p1.x:F1},{p1.z:F1}) toward {candidate.enemyName}");
                            continue;
                        }

                        var landingPath = TurnBasedPathfindingService.Instance
                            .FindPathChargeTB_Blocking(eagleAgent, p1, p2, true, null);
                        bool hasLandingPath = landingPath?.path != null && landingPath.path.Count > 0;

                        if (!hasLandingPath)
                        {
                            Log.Engine.Debug($"[PointTargetingHelper] P1→P2 Landing FAILED: " +
                                $"P1({p1.x:F1},{p1.z:F1}) -> P2({p2.x:F1},{p2.z:F1})");
                            continue;
                        }

                        var actualHitEnemies = GetEnemiesInChargePath(p1, p2, enemies, eagleAgent);
                        int actualEnemyCount = actualHitEnemies.Count;

                        if (actualEnemyCount <= 0)
                        {
                            Log.Engine.Debug($"[PointTargetingHelper] P1→P2 ActualPath has NO ENEMIES: " +
                                $"P1({p1.x:F1},{p1.z:F1}) -> P2({p2.x:F1},{p2.z:F1}) (Bresenham={candidate.enemies})");
                            continue;
                        }

                        Log.Engine.Debug($"[PointTargetingHelper] Path VALID: " +
                            $"Eagle({eaglePos.x:F1},{eaglePos.z:F1}) -> P1({p1.x:F1},{p1.z:F1}) -> P2({p2.x:F1},{p2.z:F1}), " +
                            $"ActualEnemies={actualEnemyCount} (Bresenham={candidate.enemies})");
                    }
                    catch (Exception ex)
                    {
                        Log.Engine.Error(ex, $"[PointTargetingHelper] Charge path ERROR");
                        continue;
                    }
                }

                bestPoint1 = candidate.p1;
                bestPoint2 = candidate.p2;

                var hitEnemies = eagleAgent != null
                    ? GetEnemiesInChargePath(p1, p2, enemies, eagleAgent)
                    : GetEnemiesInChargePath(p1, p2, enemies);
                var hitNames = string.Join(", ", hitEnemies.ConvertAll(e => e.CharacterName));

                Log.Engine.Debug($"[PointTargetingHelper] FindBestPath: SUCCESS - " +
                    $"P1({p1.x:F1},{p1.y:F2},{p1.z:F1}) -> P2({p2.x:F1},{p2.y:F2},{p2.z:F1}), " +
                    $"Enemies={candidate.enemies}, Target={candidate.enemyName}");
                Log.Engine.Debug($"[PointTargetingHelper] Hit targets: [{hitNames}]");
                return true;
            }

            Log.Engine.Debug("[PointTargetingHelper] FindBestPath: No valid path found");
            return false;
        }

        /// <summary>
        ///
        /// </summary>
        public static bool FindBestMasterPositionForAerialRush(
            CustomGridNodeBase masterNode,
            IntRect masterSizeRect,
            int masterMPTiles,
            int point1RangeTiles,
            int point2RangeTiles,
            List<BaseUnitEntity> enemies,
            out CustomGridNodeBase bestMasterPos,
            out CustomGridNodeBase bestPoint1,
            out CustomGridNodeBase bestPoint2,
            CustomGridNodeBase eagleNode = null,
            BaseUnitEntity eagle = null)
        {
            bestMasterPos = null;
            bestPoint1 = null;
            bestPoint2 = null;

            if (masterNode == null || enemies == null || enemies.Count == 0)
                return false;

            var controller = Game.Instance?.CustomGridNodeController;
            if (controller == null)
                return false;

            var graph = CustomGridNode.GetGridGraph(masterNode.GraphIndex);
            if (graph == null)
                return false;

            int masterCX = masterNode.XCoordinateInGrid;
            int masterCZ = masterNode.ZCoordinateInGrid;
            float masterY = ((Vector3)masterNode.Vector3Position).y;

            int bestEnemyCount = 0;
            float bestPathLength = 0f;
            int bestMasterDistance = int.MaxValue;

            int masterPosCandidates = 0;

            Log.Engine.Debug($"[PointTargetingHelper] FindBestMasterPos: Master MP={masterMPTiles} tiles, " +
                $"P1 range={point1RangeTiles}, P2 range={point2RangeTiles}");

            for (int mdx = -masterMPTiles; mdx <= masterMPTiles; mdx++)
            {
                for (int mdz = -masterMPTiles; mdz <= masterMPTiles; mdz++)
                {
                    int masterDist = GetWarhammerDistance(mdx, mdz);
                    if (masterDist > masterMPTiles)
                        continue;

                    var newMasterNode = graph.GetNode(masterCX + mdx, masterCZ + mdz);
                    if (newMasterNode == null || !newMasterNode.Walkable)
                        continue;

                    float newMasterY = ((Vector3)newMasterNode.Vector3Position).y;
                    if (Math.Abs(newMasterY - masterY) > 3.0f)
                        continue;

                    if (masterDist > 0 && controller.ContainsUnit(newMasterNode))
                        continue;

                    masterPosCandidates++;

                    CustomGridNodeBase tempP1, tempP2;
                    if (FindBestAerialRushPath(newMasterNode, masterSizeRect, point1RangeTiles, point2RangeTiles,
                        enemies, out tempP1, out tempP2, eagleNode, eagle))
                    {
                        Vector3 p1Pos = (Vector3)tempP1.Vector3Position;
                        Vector3 p2Pos = (Vector3)tempP2.Vector3Position;
                        var eagleAgent = eagle?.MaybeMovementAgent;
                        int enemyCount = eagleAgent != null
                            ? CountEnemiesInChargePath(p1Pos, p2Pos, enemies, eagleAgent)
                            : CountEnemiesInChargePath(p1Pos, p2Pos, enemies);
                        float pathLength = Vector3.Distance(p1Pos, p2Pos);

                        bool isBetter = false;
                        if (enemyCount > bestEnemyCount)
                            isBetter = true;
                        else if (enemyCount == bestEnemyCount && pathLength > bestPathLength)
                            isBetter = true;
                        else if (enemyCount == bestEnemyCount && Math.Abs(pathLength - bestPathLength) < 0.5f && masterDist < bestMasterDistance)
                            isBetter = true;

                        if (isBetter)
                        {
                            bestEnemyCount = enemyCount;
                            bestPathLength = pathLength;
                            bestMasterDistance = masterDist;
                            bestMasterPos = newMasterNode;
                            bestPoint1 = tempP1;
                            bestPoint2 = tempP2;
                        }
                    }
                }
            }

            Log.Engine.Debug($"[PointTargetingHelper] FindBestMasterPos: Checked {masterPosCandidates} positions, " +
                $"BestEnemies={bestEnemyCount}, BestMasterDist={bestMasterDistance}");

            if (bestMasterPos != null && bestPoint1 != null && bestPoint2 != null && bestEnemyCount > 0)
            {
                Vector3 mPos = (Vector3)bestMasterPos.Vector3Position;
                Vector3 p1 = (Vector3)bestPoint1.Vector3Position;
                Vector3 p2 = (Vector3)bestPoint2.Vector3Position;
                Log.Engine.Debug($"[PointTargetingHelper] FindBestMasterPos: SUCCESS - " +
                    $"Master moves to ({mPos.x:F1},{mPos.z:F1}) dist={bestMasterDistance} tiles, " +
                    $"then Point1({p1.x:F1},{p1.z:F1}) -> Point2({p2.x:F1},{p2.z:F1}), Enemies={bestEnemyCount}");
                return true;
            }

            return false;
        }
    }
}
