using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    /// <summary>
    ///
    /// </summary>
    public class BattlefieldGrid
    {
        #region Singleton

        private static BattlefieldGrid _instance;
        public static BattlefieldGrid Instance => _instance ??= new BattlefieldGrid();

        #endregion

        #region Constants

        private const int COMBAT_PADDING = 40;

        private const int MAX_CACHE_SIZE = 250;

        private const int EXPAND_THRESHOLD = 10;

        #endregion

        #region Zero-alloc

        private static readonly bool[] _sharedWalkableBuffer = new bool[MAX_CACHE_SIZE * MAX_CACHE_SIZE];

        private bool[] _walkableCache;

        #endregion

        #region Grid State

        private CustomGridGraph _gridGraph;

        private int _graphWidth;
        private int _graphDepth;

        private int _minX, _maxX, _minZ, _maxZ;

        private int _cacheWidth, _cacheDepth;

        private bool _isValid;

        #endregion

        #region Initialization

        public void InitializeFromCombat(List<BaseUnitEntity> allUnits)
        {
            try
            {
                var startTime = DateTime.Now;

                if (!TryGetGridGraph(out _gridGraph))
                {
                    Log.Analysis.Error("[BattlefieldGrid] Failed to get grid graph");
                    _isValid = false;
                    return;
                }

                _graphWidth = _gridGraph.width;
                _graphDepth = _gridGraph.depth;

                CalculateCombatBounds(allUnits);

                _cacheWidth = Math.Min(_maxX - _minX + 1, MAX_CACHE_SIZE);
                _cacheDepth = Math.Min(_maxZ - _minZ + 1, MAX_CACHE_SIZE);

                _walkableCache = _sharedWalkableBuffer;

                RefreshWalkableData();

                _isValid = true;

                var elapsed = (DateTime.Now - startTime).TotalMilliseconds;
                Log.Analysis.Info($"[BattlefieldGrid] Initialized: {_cacheWidth}x{_cacheDepth} " +
                    $"(bounds: {_minX},{_minZ} to {_maxX},{_maxZ}) in {elapsed:F1}ms");
            }
            catch (Exception ex)
            {
                Log.Analysis.Error($"[BattlefieldGrid] Initialize failed: {ex.Message}");
                _isValid = false;
            }
        }

        private bool TryGetGridGraph(out CustomGridGraph graph)
        {
            graph = null;

            try
            {
                var astar = AstarPath.active;
                if (astar == null || astar.data == null || astar.data.graphs == null)
                    return false;

                if (astar.data.graphs.Length == 0)
                    return false;

                graph = astar.data.graphs[0] as CustomGridGraph;
                if (graph == null)
                {
                    foreach (var g in astar.data.graphs)
                    {
                        graph = g as CustomGridGraph;
                        if (graph != null)
                            break;
                    }
                }

                return graph != null;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[BattlefieldGrid] TryGetGridGraph error");
                return false;
            }
        }

        private void CalculateCombatBounds(List<BaseUnitEntity> allUnits)
        {
            _minX = int.MaxValue;
            _maxX = int.MinValue;
            _minZ = int.MaxValue;
            _maxZ = int.MinValue;

            if (allUnits != null && allUnits.Count > 0)
            {
                foreach (var unit in allUnits)
                {
                    if (unit == null) continue;

                    var node = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                    if (node == null) continue;

                    int x = node.XCoordinateInGrid;
                    int z = node.ZCoordinateInGrid;

                    _minX = Math.Min(_minX, x);
                    _maxX = Math.Max(_maxX, x);
                    _minZ = Math.Min(_minZ, z);
                    _maxZ = Math.Max(_maxZ, z);
                }
            }

            if (_minX == int.MaxValue)
            {
                _minX = 0;
                _maxX = _graphWidth - 1;
                _minZ = 0;
                _maxZ = _graphDepth - 1;
            }

            _minX = Math.Max(0, _minX - COMBAT_PADDING);
            _maxX = Math.Min(_graphWidth - 1, _maxX + COMBAT_PADDING);
            _minZ = Math.Max(0, _minZ - COMBAT_PADDING);
            _maxZ = Math.Min(_graphDepth - 1, _maxZ + COMBAT_PADDING);
        }

        private void RefreshWalkableData()
        {
            int cachedNodes = 0;
            int walkableNodes = 0;

            for (int z = 0; z < _cacheDepth; z++)
            {
                int rowOffset = z * MAX_CACHE_SIZE;
                for (int x = 0; x < _cacheWidth; x++)
                {
                    var node = _gridGraph.GetNode(_minX + x, _minZ + z);
                    bool walkable = node != null && node.Walkable;
                    _walkableCache[rowOffset + x] = walkable;

                    if (node != null) cachedNodes++;
                    if (walkable) walkableNodes++;
                }
            }

            Log.Analysis.Debug($"[BattlefieldGrid] Cached {cachedNodes} nodes, {walkableNodes} walkable");
        }

        public void Clear()
        {
            _walkableCache = null;
            _gridGraph = null;
            _isValid = false;
            Log.Analysis.Debug("[BattlefieldGrid] Cleared");
        }

        private bool NeedsExpansion(List<BaseUnitEntity> allUnits)
        {
            if (!_isValid || allUnits == null) return false;

            foreach (var unit in allUnits)
            {
                if (unit == null || !unit.IsConscious) continue;

                var node = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                if (node == null) continue;

                int x = node.XCoordinateInGrid;
                int z = node.ZCoordinateInGrid;

                if (x < _minX + EXPAND_THRESHOLD || x > _maxX - EXPAND_THRESHOLD ||
                    z < _minZ + EXPAND_THRESHOLD || z > _maxZ - EXPAND_THRESHOLD)
                {
                    return true;
                }
            }
            return false;
        }

        public void ExpandIfNeeded(List<BaseUnitEntity> allUnits)
        {
            if (!_isValid || allUnits == null) return;
            if (!NeedsExpansion(allUnits)) return;

            var startTime = DateTime.Now;

            CalculateCombatBounds(allUnits);
            _cacheWidth = Math.Min(_maxX - _minX + 1, MAX_CACHE_SIZE);
            _cacheDepth = Math.Min(_maxZ - _minZ + 1, MAX_CACHE_SIZE);
            RefreshWalkableData();

            var elapsed = (DateTime.Now - startTime).TotalMilliseconds;
            Log.Analysis.Info($"[BattlefieldGrid] Refreshed: {_cacheWidth}x{_cacheDepth} " +
                $"(bounds: {_minX},{_minZ} to {_maxX},{_maxZ}) in {elapsed:F1}ms");
        }

        #endregion

        #region Coordinate Helpers

        private int GetCacheIndex(int graphX, int graphZ)
        {
            int localX = graphX - _minX;
            int localZ = graphZ - _minZ;
            if ((uint)localX >= (uint)_cacheWidth || (uint)localZ >= (uint)_cacheDepth)
                return -1;
            return localZ * MAX_CACHE_SIZE + localX;
        }

        public CustomGridNodeBase GetNode(Vector3 worldPos)
        {
            return worldPos.GetNearestNodeXZ() as CustomGridNodeBase;
        }

        #endregion

        #region Walkability Queries (Cached — O(1))

        public bool IsWalkable(Vector3 worldPos)
        {
            if (!_isValid)
                return true;

            var node = GetNode(worldPos);
            return node != null && IsWalkable(node);
        }

        public bool IsWalkable(CustomGridNodeBase node)
        {
            if (!_isValid || node == null)
                return node?.Walkable ?? false;

            int index = GetCacheIndex(node.XCoordinateInGrid, node.ZCoordinateInGrid);
            if (index >= 0)
                return _walkableCache[index];

            return node.Walkable;
        }

        #endregion

        #region Occupancy Queries (Real-time)

        private bool IsOccupiedByOther(CustomGridNodeBase node, BaseUnitEntity unit)
        {
            if (node == null) return true;

            try
            {
                if (node.TryGetUnit(out var occupant))
                {
                    return occupant != null && occupant != unit && occupant.IsConscious;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public bool CanUnitStandOn(BaseUnitEntity unit, CustomGridNodeBase node)
        {
            if (unit == null || node == null)
                return false;

            if (!IsWalkable(node))
                return false;

            if (IsOccupiedByOther(node, unit))
                return false;

            return true;
        }

        #endregion

        #region Node Validation

        public bool ValidateNode(BaseUnitEntity unit, CustomGridNodeBase node)
        {
            if (!_isValid)
                return true;

            if (node == null)
                return false;

            return IsWalkable(node) && !IsOccupiedByOther(node, unit);
        }

        #endregion

        #region Properties

        public bool IsValid => _isValid;

        #endregion

        #region Debug

        public string GetDebugInfo()
        {
            if (!_isValid)
                return "[BattlefieldGrid] Not initialized";

            return $"[BattlefieldGrid] {_cacheWidth}x{_cacheDepth} " +
                   $"(graph: {_graphWidth}x{_graphDepth}), " +
                   $"bounds: ({_minX},{_minZ})-({_maxX},{_maxZ})";
        }

        #endregion
    }
}
