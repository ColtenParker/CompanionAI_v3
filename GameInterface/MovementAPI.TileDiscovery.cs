using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.AI;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Parts;
using Pathfinding;
using UnityEngine;
using Kingmaker.Utility;
using Kingmaker.View.Covers;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Tick Move Variants

        private static string _tickVariantsUnitId;
        private static Dictionary<GraphNode, WarhammerPathAiCell> _tickVariantsCells;

        public static void SetTickMoveVariants(BaseUnitEntity unit, Dictionary<GraphNode, WarhammerPathAiCell> cells)
        {
            if (unit == null || cells == null || cells.Count == 0)
            {
                _tickVariantsUnitId = null;
                _tickVariantsCells = null;
                return;
            }
            _tickVariantsUnitId = unit.UniqueId;
            _tickVariantsCells = cells;
        }

        public static void ClearTickMoveVariants()
        {
            _tickVariantsUnitId = null;
            _tickVariantsCells = null;
        }

        public static Dictionary<GraphNode, WarhammerPathAiCell> GetTickMoveVariants(BaseUnitEntity unit)
        {
            if (unit == null || _tickVariantsCells == null) return null;
            return _tickVariantsUnitId == unit.UniqueId ? _tickVariantsCells : null;
        }

        #endregion

        #region Tile Discovery

        /// <summary>Farthest walking cost, in movement points, that WalkingCostsTo explores from the target.</summary>
        public const float MaxWalkingCostSearch = 40f;

        /// <summary>
        /// Walking cost (movement points, the game's own path cost without the threatened-area extra) from the target to
        /// every cell within maxCost, for this unit's movement. Links are two-way with equal cost (WarhammerNodeLink), so it
        /// is also the cost from each cell to the target: the real distance where walls or floors make the straight line
        /// meaningless. Enemy bodies block (as for the unit's own walk), the target's own included, so a target bigger
        /// than one cell is searched from the free cell beside its body nearest the unit, plus one step. Empty when the
        /// search fails.
        /// </summary>
        public static Dictionary<GraphNode, float> WalkingCostsTo(BaseUnitEntity unit, BaseUnitEntity target,
            float maxCost = MaxWalkingCostSearch)
        {
            var costs = new Dictionary<GraphNode, float>();
            try
            {
                var agent = unit?.View?.MovementAgent;
                if (agent == null || target == null) return costs;
                var service = TurnBasedPathfindingService.Instance;
                int body = 0;
                foreach (var _ in target.GetOccupiedNodes()) body++;
                Vector3 start = target.Position;
                float offset = 0f;
                if (body > 1)
                {
                    var seed = FreeCellBeside(target, unit);
                    if (seed == null) return costs;
                    start = seed.Vector3Position;
                    offset = 1f;
                }
                var cells = service.FindAllReachableTiles_Blocking(agent, start, maxCost, ignoreThreateningAreaCost: true);
                if (cells == null) return costs;
                foreach (var kvp in cells) costs[kvp.Key] = kvp.Value.Length + offset;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[MovementAPI] WalkingCostsTo failed: {unit?.CharacterName} -> {target?.CharacterName}");
                costs.Clear();
            }
            return costs;
        }

        /// <summary>A walkable cell touching the target's body, free or held by the mover itself, the one nearest the mover.</summary>
        private static CustomGridNodeBase FreeCellBeside(BaseUnitEntity unit, BaseUnitEntity mover)
        {
            Vector3 toward = mover.Position;
            var bodyCells = new HashSet<CustomGridNodeBase>();
            foreach (var n in unit.GetOccupiedNodes()) if (n != null) bodyCells.Add(n);
            CustomGridNodeBase best = null;
            float bestDist = float.MaxValue;
            foreach (var cell in bodyCells)
            {
                for (int dir = 0; dir < 8; dir++)
                {
                    var next = cell.GetNeighbourAlongDirection(dir);
                    if (next == null || bodyCells.Contains(next) || !next.Walkable) continue;
                    var occupants = next.GetAllUnits();
                    if (occupants != null && occupants.Length > 0 && !(occupants.Length == 1 && occupants[0] == mover)) continue;
                    float d = Vector3.Distance(next.Vector3Position, toward);
                    if (d < bestDist) { bestDist = d; best = next; }
                }
            }
            return best;
        }

        public static Dictionary<GraphNode, WarhammerPathPlayerCell> FindAllReachableTilesSync(
            BaseUnitEntity unit,
            float? maxAP = null)
        {
            if (unit == null) return new Dictionary<GraphNode, WarhammerPathPlayerCell>();

            try
            {
                float ap = maxAP ?? unit.CombatState?.ActionPointsBlue ?? 0f;
                if (ap <= 0) return new Dictionary<GraphNode, WarhammerPathPlayerCell>();

                var agent = unit.View?.MovementAgent;
                if (agent == null) return new Dictionary<GraphNode, WarhammerPathPlayerCell>();

                var tiles = TurnBasedPathfindingService.Instance.FindAllReachableTiles_Blocking(
                    agent,
                    unit.Position,
                    ap,
                    ignoreThreateningAreaCost: false
                );

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Found {tiles?.Count ?? 0} reachable tiles");
                return tiles ?? new Dictionary<GraphNode, WarhammerPathPlayerCell>();
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] FindAllReachableTilesSync error");
                return new Dictionary<GraphNode, WarhammerPathPlayerCell>();
            }
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static Dictionary<GraphNode, WarhammerPathAiCell> FindAllReachableTilesWithThreatsSync(
            BaseUnitEntity unit,
            float? maxAP = null)
        {
            if (unit == null) return new Dictionary<GraphNode, WarhammerPathAiCell>();

            try
            {
                float ap = maxAP ?? unit.CombatState?.ActionPointsBlue ?? 0f;
                if (ap <= 0) return new Dictionary<GraphNode, WarhammerPathAiCell>();

                string unitId = unit.UniqueId;
                int currentTurn = Game.Instance?.TurnController?.CombatRound ?? -1;

                if (_cachedAiTiles1 != null && _cachedUnitId1 == unitId &&
                    _cachedTurnNumber1 == currentTurn && Math.Abs(_cachedAP1 - ap) < 0.1f)
                {
                    _lastUsedSlot = 1;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Cache HIT slot1 (AP={ap:F1}, {_cachedAiTiles1.Count} tiles)");
                    return _cachedAiTiles1;
                }
                if (_cachedAiTiles2 != null && _cachedUnitId2 == unitId &&
                    _cachedTurnNumber2 == currentTurn && Math.Abs(_cachedAP2 - ap) < 0.1f)
                {
                    _lastUsedSlot = 2;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Cache HIT slot2 (AP={ap:F1}, {_cachedAiTiles2.Count} tiles)");
                    return _cachedAiTiles2;
                }

                var agent = unit.View?.MovementAgent;
                if (agent == null) return new Dictionary<GraphNode, WarhammerPathAiCell>();

                var threatsDict = AiBrainHelper.GatherThreatsData(unit);

                var task = TurnBasedPathfindingService.Instance.FindAllReachableTiles_Delayed_Task(
                    agent,
                    unit.Position,
                    (int)ap,
                    threatsDict
                );

                if (!task.Wait(100))
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: AI pathfinding timeout, falling back to player version");
                    var fallback = ConvertToAiCells(FindAllReachableTilesSync(unit, maxAP), threatsDict);
                    CacheAiTiles(unitId, ap, currentTurn, fallback);
                    return fallback;
                }

                var tiles = task.Result;
                if (tiles == null || tiles.Count == 0)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: AI pathfinding returned null/empty, falling back");
                    var fallback = ConvertToAiCells(FindAllReachableTilesSync(unit, maxAP), threatsDict);
                    CacheAiTiles(unitId, ap, currentTurn, fallback);
                    return fallback;
                }

                CacheAiTiles(unitId, ap, currentTurn, tiles);

                int threatsFound = 0;
                foreach (var kvp in tiles)
                {
                    var cell = kvp.Value;
                    if (cell.ProvokedAttacks > 0 || cell.EnteredAoE > 0 || cell.StepsInsideDamagingAoE > 0)
                    {
                        threatsFound++;
                        if (threatsFound <= 3)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] ThreatData: Node({cell.Position.x:F1},{cell.Position.z:F1}) AoO={cell.ProvokedAttacks}, AoE={cell.EnteredAoE}, DmgAoE={cell.StepsInsideDamagingAoE}");
                        }
                    }
                }

                Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: AI pathfinding found {tiles.Count} tiles, {threatsFound} with threats");
                return tiles;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] FindAllReachableTilesWithThreatsSync error");
                return ConvertToAiCells(FindAllReachableTilesSync(unit, maxAP));
            }
        }

        private static Dictionary<GraphNode, WarhammerPathAiCell> ConvertToAiCells(
            Dictionary<GraphNode, WarhammerPathPlayerCell> playerCells,
            Dictionary<GraphNode, AiBrainHelper.ThreatsInfo> threatsDict = null)
        {
            var result = new Dictionary<GraphNode, WarhammerPathAiCell>();
            if (playerCells == null) return result;

            int threatsRestored = 0;
            foreach (var kvp in playerCells)
            {
                var pc = kvp.Value;
                var node = pc.Node as CustomGridNodeBase;
                if (node == null) continue;

                int enteredAoE = 0;
                int stepsInsideDamagingAoE = 0;
                int provokedAttacks = 0;

                if (threatsDict != null && threatsDict.TryGetValue(kvp.Key, out var threats))
                {
                    if (threats.aes != null) enteredAoE = threats.aes.Count;
                    if (threats.dmgOnMoveAes != null) stepsInsideDamagingAoE = threats.dmgOnMoveAes.Count;
                    if (threats.aooUnits != null) provokedAttacks = threats.aooUnits.Count;
                    if (enteredAoE > 0 || stepsInsideDamagingAoE > 0 || provokedAttacks > 0)
                        threatsRestored++;
                }

                result[kvp.Key] = new WarhammerPathAiCell(
                    pc.Position,
                    pc.DiagonalsCount,
                    pc.Length,
                    pc.Node,
                    pc.ParentNode,
                    pc.IsCanStand,
                    enteredAoE,
                    stepsInsideDamagingAoE,
                    provokedAttacks
                );
            }

            if (threatsRestored > 0 && Main.IsDebugEnabled)
                Log.Engine.Debug($"[MovementAPI] ConvertToAiCells: Restored threat data for {threatsRestored}/{result.Count} tiles");

            return result;
        }

        #endregion
    }
}
