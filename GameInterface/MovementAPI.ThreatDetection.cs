using System;
using System.Collections.Generic;
using Kingmaker.AI;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Parts;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Threat Detection

        public static float CalculateThreatScore(BaseUnitEntity unit, CustomGridNodeBase node)
        {
            if (unit == null || node == null) return 0f;

            float threatScore = 0f;

            try
            {
                var threats = AiBrainHelper.TryFindThreats(unit, node);
                if (threats == null) return 0f;

                if (threats.aooUnits != null && threats.aooUnits.Count > 0)
                {
                    threatScore += threats.aooUnits.Count * 20f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.aooUnits.Count} AoO threats");
                }

                try
                {
                    int overwatchCount = 0;
                    foreach (var enemyInfo in unit.CombatGroup.Memory.Enemies)
                    {
                        var ow = enemyInfo.Unit?.GetOptional<PartOverwatch>();
                        if (ow != null && ow.Zone != null && !ow.Zone.IsEnded)
                        {
                            foreach (var owNode in ow.OverwatchArea)
                            {
                                if (owNode == node) { overwatchCount++; break; }
                            }
                        }
                    }
                    if (overwatchCount > 0)
                    {
                        threatScore += overwatchCount * 25f;
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {overwatchCount} Overwatch threats (direct check)");
                    }
                }
                catch { }

                if (threats.aes != null && threats.aes.Count > 0)
                {
                    threatScore += threats.aes.Count * 30f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.aes.Count} AoE threats");
                }

                if (threats.dmgOnMoveAes != null && threats.dmgOnMoveAes.Count > 0)
                {
                    threatScore += threats.dmgOnMoveAes.Count * 50f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.dmgOnMoveAes.Count} damage-on-move AoE");
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] CalculateThreatScore error");
            }

            return threatScore;
        }

        /// <summary>
        ///
        /// </summary>
        public static float EvaluatePathRisk(
            BaseUnitEntity unit,
            Vector3 startPos,
            CustomGridNodeBase endNode,
            WarhammerPathPlayerCell pathCell)
        {
            var aiCell = new WarhammerPathAiCell(
                pathCell.Position,
                pathCell.DiagonalsCount,
                pathCell.Length,
                pathCell.Node,
                pathCell.ParentNode,
                pathCell.IsCanStand,
                0, 0, 0
            );
            return EvaluatePathRiskAi(unit, startPos, endNode, aiCell);
        }

        /// <summary>
        /// Scoring weight of the path to pathCell (attacks of opportunity, areas entered, steps in damaging areas),
        /// read from the route the unit will really walk (see ExecutedPathCounts).
        /// </summary>
        public static float EvaluatePathRiskAi(
            BaseUnitEntity unit,
            Vector3 startPos,
            CustomGridNodeBase endNode,
            WarhammerPathAiCell pathCell,
            Dictionary<GraphNode, WarhammerPathAiCell> tiles = null)
        {
            if (unit == null || endNode == null || pathCell.Node == null)
                return 0f;

            try
            {
                var counts = ExecutedPathCounts(unit, pathCell, tiles);
                float totalRisk = counts.Aoo * 20f + counts.Entered * 15f + counts.DamagingSteps * 10f;
                if (totalRisk > 0 && Main.IsDebugEnabled)
                    Log.Engine.Debug($"[MovementAPI] PathRiskAi: AoO={counts.Aoo}, AoE={counts.Entered}, DmgAoE={counts.DamagingSteps} -> Risk={totalRisk:F1}");
                return totalRisk;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[MovementAPI] EvaluatePathRiskAi error");
                return 0f;
            }
        }

        /// <summary>
        /// Risk of walking the path to aiCell in the approach searches (same counts as EvaluatePathRiskAi, heavier weights).
        /// </summary>
        internal static float PathRiskOf(BaseUnitEntity unit, WarhammerPathAiCell aiCell,
            Dictionary<GraphNode, WarhammerPathAiCell> tiles, out int damagingSteps)
        {
            var counts = ExecutedPathCounts(unit, aiCell, tiles);
            damagingSteps = counts.DamagingSteps;
            return counts.Aoo * WEIGHT_AOO
                + counts.Entered * WEIGHT_AOE_ENTRY
                + counts.DamagingSteps * WEIGHT_DAMAGING_AOE_STEP;
        }

        /// <summary>
        /// Path counts for the route the unit will really walk. A move is executed along the ParentNode chain of the game's own
        /// move cells for this tick (GetTickMoveVariants, see CustomBehaviourTree.SetupMovement); our tile search usually falls
        /// back to the player pathfinder, whose chain can differ and whose cells hold per-cell counts, not path totals. So the
        /// game's cell is used when it has this node, else ours. Damaging steps are also counted cell by cell along that chain,
        /// since the game only counts areas that damage on every step.
        /// </summary>
        private static (int Aoo, int Entered, int DamagingSteps) ExecutedPathCounts(BaseUnitEntity unit,
            WarhammerPathAiCell cell, Dictionary<GraphNode, WarhammerPathAiCell> tiles)
        {
            ResolveExecutedCell(unit, ref cell, ref tiles);
            int steps = tiles != null ? CountDamagingSteps(unit, cell, tiles) : 0;
            int aoo = tiles != null ? PathAttackersOf(unit, cell, tiles).Count : 0;
            return (Math.Max(cell.ProvokedAttacks, aoo), cell.EnteredAoE, Math.Max(cell.StepsInsideDamagingAoE, steps));
        }

        /// <summary>Swaps in the game's own move cell for this tick when it has the node: that chain is the one walked.</summary>
        private static void ResolveExecutedCell(BaseUnitEntity unit, ref WarhammerPathAiCell cell,
            ref Dictionary<GraphNode, WarhammerPathAiCell> tiles)
        {
            var executed = GetTickMoveVariants(unit);
            if (executed != null && cell.Node != null && executed.TryGetValue(cell.Node, out var real))
            {
                cell = real;
                tiles = executed;
            }
        }

        // Per frame, unit and tile map (a node's route depends on the map): memo of the enemies that get an attack of
        // opportunity on the walk to each end node.
        private static int _aooFrame = -1;
        private static BaseUnitEntity _aooUnit;
        private static Dictionary<GraphNode, WarhammerPathAiCell> _aooTiles;
        private static readonly Dictionary<GraphNode, List<BaseUnitEntity>> _aooByNode = new Dictionary<GraphNode, List<BaseUnitEntity>>();
        private static readonly List<BaseUnitEntity> _noAttackers = new List<BaseUnitEntity>(0);

        /// <summary>
        /// Enemies that get an attack of opportunity on the walk to cell, by the game's own rule: the ParentNode chain back to
        /// the start goes through AttackOfOpportunityHelper.CalculateAttackOfOpportunity, as AttackOfOpportunityController does
        /// when the move starts. The cell counts from the player pathfinder fallback are per cell, so they miss these.
        /// </summary>
        internal static List<BaseUnitEntity> PathAttackersOf(BaseUnitEntity unit, WarhammerPathAiCell cell,
            Dictionary<GraphNode, WarhammerPathAiCell> tiles)
        {
            if (unit == null || cell.Node == null || tiles == null) return _noAttackers;
            ResolveExecutedCell(unit, ref cell, ref tiles);

            if (_aooFrame != Time.frameCount || _aooUnit != unit || _aooTiles != tiles)
            {
                _aooFrame = Time.frameCount;
                _aooUnit = unit;
                _aooTiles = tiles;
                _aooByNode.Clear();
            }
            if (_aooByNode.TryGetValue(cell.Node, out var known)) return known;

            var chain = new List<GraphNode>();
            var step = cell;
            for (int guard = 0; guard < 256 && step.Node != null; guard++)
            {
                chain.Add(step.Node);
                if (step.ParentNode == null || !tiles.TryGetValue(step.ParentNode, out step)) break;
            }
            chain.Reverse();

            var attackers = _noAttackers;
            try
            {
                foreach (var aoo in unit.CalculateAttackOfOpportunity(chain))
                {
                    if (aoo.Attacker == null) continue;
                    if (attackers == _noAttackers) attackers = new List<BaseUnitEntity>(2);
                    if (!attackers.Contains(aoo.Attacker)) attackers.Add(aoo.Attacker);
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[MovementAPI] {unit.CharacterName}: attack of opportunity check failed");
                return attackers;
            }
            _aooByNode[cell.Node] = attackers;
            return attackers;
        }

        /// <summary>What an approach must not walk into, worked out once per search (see CostlyFreeHits).</summary>
        internal sealed class ApproachHazards
        {
            /// <summary>Enemies the unit may not attack (CombatAPI.IsTargetOffLimits).</summary>
            public List<BaseUnitEntity> OffLimits;
            /// <summary>Dangerous melee enemies and the party's nearest distance to each (BuildFrontlineExposure).</summary>
            public FrontlineExposureContext Frontline;

            public static ApproachHazards For(BaseUnitEntity unit, BaseUnitEntity target)
            {
                var enemies = CombatAPI.GetEnemies(unit);
                var frontline = BuildFrontlineExposure(unit, enemies);
                // Walking at the boss itself is the point of the approach, as in the melee position search.
                if (frontline.Bosses.Contains(target)) frontline = FrontlineExposureContext.None;
                return new ApproachHazards
                {
                    OffLimits = enemies.FindAll(e => CombatAPI.IsTargetOffLimits(e, unit)),
                    Frontline = frontline,
                };
            }
        }

        private static int _hitFrame = -1;
        private static BaseUnitEntity _hitUnit;
        private static readonly Dictionary<BaseUnitEntity, float> _hitByEnemy = new Dictionary<BaseUnitEntity, float>();

        /// <summary>
        /// Free hits an approach to cell hands out that the unit cannot shrug off: attacks of opportunity on the walk, plus
        /// enemies the unit may not attack (CombatAPI.IsTargetOffLimits, e.g. a held-back boss) that threaten the end cell,
        /// since standing there means its hit next turn and another attack of opportunity on the way out. 0 when all of them
        /// together are predicted (game damage prediction, strongest weapon attack each) under the unit's FreeHitHpShare
        /// (character profile) of current HP; otherwise a weight: 2 per attack of opportunity (a sure hit now), 3 per off-limits enemy whose reach
        /// the end cell is in (its likely hit next turn plus the attack of opportunity to get out later). So a unit already
        /// in such reach steps out once rather than stay and take a hit every turn. Plus 1 per dangerous melee enemy that
        /// would find the end cell its closest target next turn (frontline exposure, see CollectFrontlineExposure).
        /// </summary>
        internal static int CostlyFreeHits(BaseUnitEntity unit, WarhammerPathAiCell cell,
            Dictionary<GraphNode, WarhammerPathAiCell> tiles, ApproachHazards hazards)
        {
            if (unit == null || !(cell.Node is CustomGridNodeBase endNode)) return 0;

            var hitters = new List<BaseUnitEntity>(PathAttackersOf(unit, cell, tiles));
            int weight = hitters.Count * 2;
            var offLimitsEnemies = hazards?.OffLimits;
            if (offLimitsEnemies != null)
            {
                foreach (var enemy in offLimitsEnemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    try
                    {
                        if (!enemy.IsThreat(unit, endNode)) continue;
                    }
                    catch (Exception ex)
                    {
                        Log.Engine.Error(ex, $"[MovementAPI] {unit.CharacterName}: reach check failed for {enemy.CharacterName}");
                        continue;
                    }
                    if (!hitters.Contains(enemy)) hitters.Add(enemy);
                    weight += 3;
                }
            }
            if (hazards?.Frontline != null)
            {
                var exposed = new List<BaseUnitEntity>(1);
                CollectFrontlineExposure(hazards.Frontline, endNode.Vector3Position, exposed);
                foreach (var boss in exposed)
                {
                    if (hitters.Contains(boss)) continue;
                    hitters.Add(boss);
                    weight++;
                }
            }
            if (hitters.Count == 0) return 0;
            return FreeHitsTolerable(unit, hitters, out _) ? 0 : weight;
        }

        /// <summary>
        /// The hits these enemies would land on the unit (game damage prediction, strongest weapon attack each, summed)
        /// stay under the unit's FreeHitHpShare (character profile) of current HP.
        /// </summary>
        internal static bool FreeHitsTolerable(BaseUnitEntity unit, IEnumerable<BaseUnitEntity> hitters, out float total)
        {
            if (_hitFrame != Time.frameCount || _hitUnit != unit)
            {
                _hitFrame = Time.frameCount;
                _hitUnit = unit;
                _hitByEnemy.Clear();
            }
            total = 0f;
            foreach (var enemy in hitters)
            {
                if (!_hitByEnemy.TryGetValue(enemy, out float hit))
                {
                    hit = CombatAPI.StrongestAttackOn(enemy, unit);
                    _hitByEnemy[enemy] = hit;
                }
                total += hit;
            }
            return total < CombatAPI.GetActualHP(unit) * Characters.CharacterLayer.ProfileOf(unit).FreeHitHpShare;
        }

        // Per frame: area effects do not change while one plan is scored, and hazard depends only on the cell and the unit.
        private static int _hazardFrame = -1;
        private static BaseUnitEntity _hazardUnit;
        private static readonly Dictionary<GraphNode, bool> _hazardByNode = new Dictionary<GraphNode, bool>();

        /// <summary>
        /// Cells of the path to pathCell (walking ParentNode back to the start, start excluded) that lie inside a damaging
        /// area (CombatAPI.IsPositionInDamagingAoE, the same test that triggers AoE evacuation).
        /// </summary>
        private static int CountDamagingSteps(BaseUnitEntity unit, WarhammerPathAiCell pathCell,
            Dictionary<GraphNode, WarhammerPathAiCell> tiles)
        {
            if (_hazardFrame != Time.frameCount || _hazardUnit != unit)
            {
                _hazardFrame = Time.frameCount;
                _hazardUnit = unit;
                _hazardByNode.Clear();
            }

            int steps = 0;
            var cell = pathCell;
            for (int guard = 0; guard < 64 && cell.Node != null && cell.ParentNode != null; guard++)
            {
                if (!_hazardByNode.TryGetValue(cell.Node, out bool hazard))
                {
                    hazard = cell.Node is CustomGridNodeBase node && CombatAPI.IsPositionInDamagingAoE(node.Vector3Position, unit);
                    _hazardByNode[cell.Node] = hazard;
                }
                if (hazard) steps++;
                if (!tiles.TryGetValue(cell.ParentNode, out cell)) break;
            }
            return steps;
        }

        public static float EvaluatePathRiskSimple(
            BaseUnitEntity unit,
            Vector3 startPos,
            Vector3 endPos)
        {
            return 0f;
        }

        /// <summary>
        ///
        /// </summary>
        public static float CalculateHitChanceBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            float weaponRange,
            bool isScatter = false,
            bool isMelee = false,
            BaseUnitEntity attacker = null,
            AbilityData primaryAttack = null)
        {
            if (isScatter || isMelee)
                return 0f;

            if (enemies == null || enemies.Count == 0 || weaponRange <= 0)
                return 0f;

            try
            {
                if (attacker != null && primaryAttack != null)
                {
                    return CalculateActualHitChanceBonus(position, enemies, attacker, primaryAttack);
                }

                return CalculateDistanceBandBonus(position, enemies, weaponRange);
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] CalculateHitChanceBonus error");
                return 0f;
            }
        }

        private static float CalculateActualHitChanceBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            BaseUnitEntity attacker,
            AbilityData primaryAttack)
        {
            float closestDist = float.MaxValue;
            float secondDist = float.MaxValue;
            BaseUnitEntity closest = null;
            BaseUnitEntity secondClosest = null;

            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                float dist = Vector3.Distance(position, enemy.Position);
                if (dist < closestDist)
                {
                    secondDist = closestDist;
                    secondClosest = closest;
                    closestDist = dist;
                    closest = enemy;
                }
                else if (dist < secondDist)
                {
                    secondDist = dist;
                    secondClosest = enemy;
                }
            }

            if (closest == null) return 0f;

            float bestBonus = HitChanceToBonus(CombatAPI.GetHitChanceFromPosition(primaryAttack, attacker, position, closest));

            if (secondClosest != null)
            {
                float secondBonus = HitChanceToBonus(CombatAPI.GetHitChanceFromPosition(primaryAttack, attacker, position, secondClosest));
                if (secondBonus > bestBonus) bestBonus = secondBonus;
            }

            return bestBonus;
        }

        /// <summary>
        ///
        ///   RuleCalculateHitChances — hitChance ≈ (BS + 30) × DistanceFactor - Recoil + modifiers
        ///
        ///
        /// </summary>
        private static float HitChanceToBonus(CombatAPI.HitChanceInfo hitInfo)
        {
            if (hitInfo == null) return 0f;
            return (hitInfo.DistanceFactor - 0.5f) * 40f;
        }

        private static float CalculateDistanceBandBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            float weaponRange)
        {
            float bestBonus = -10f;
            float optimalRange = weaponRange * 0.5f;

            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(position, enemy.Position));

                float bonus;
                if (distTiles <= optimalRange)
                {
                    bonus = 15f;
                }
                else if (distTiles <= weaponRange)
                {
                    float excess = (distTiles - optimalRange) / Math.Max(weaponRange - optimalRange, 1f);
                    bonus = 15f - (excess * excess) * 20f;  // 50%→15, 75%→10, 100%→-5
                }
                else
                {
                    bonus = -10f;
                }

                if (bonus > bestBonus)
                    bestBonus = bonus;
            }

            return bestBonus;
        }

        #endregion
    }
}
