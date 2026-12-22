using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Characters.Zealot
{
    /// <summary>
    /// When to cast an ability that makes an area attack on cast and again on each step into a cell next to an enemy
    /// (AbilityFlags.AttacksOnStepNextToEnemy, e.g. the Zealot's Unchained Punishment). Its value is the walk after the
    /// cast, so it is worth it on turns with a group to hit (several enemies next to the caster now, or next to one cell
    /// it can reach) or an enemy to walk around (several reachable cells next to it, one attack per step). Otherwise it
    /// is removed from situation.AvailableBuffs, once, so every planner path (Heroic Act, buff, final-AP and fallback
    /// passes) sees the same answer. Only enemies the caster may attack count (CombatAPI.IsTargetOffLimits: a held-back
    /// boss does not). A free cast (Transcend Potential) is never held: the planner ends the turn if it fails.
    /// </summary>
    public static class StepAttackGate
    {
        /// <summary>Enemies one area attack must reach to count as a group.</summary>
        private const int MinGroup = 2;

        /// <summary>Reachable cells next to one enemy needed to count as walking around it (one attack per step).</summary>
        private const int MinCircleCells = 3;

        public static bool Applies(AbilityData ability)
        {
            var info = AbilityDatabase.GetInfo(ability);
            return info != null && (info.Flags & AbilityFlags.AttacksOnStepNextToEnemy) != 0;
        }

        public static void Apply(Situation situation, CharacterProfile profile)
        {
            var buffs = situation?.AvailableBuffs;
            if (buffs == null || buffs.Count == 0 || !buffs.Exists(Applies)) return;
            if (CombatAPI.HasFreeUltimateBuff(situation.Unit)) return;
            if (!WorthCasting(situation)) buffs.RemoveAll(Applies);
        }

        private static bool WorthCasting(Situation situation)
        {
            var unit = situation.Unit;
            var enemies = new List<BaseUnitEntity>();
            if (situation.Enemies != null)
            {
                foreach (var e in situation.Enemies)
                    if (e != null && e.IsConscious && !CombatAPI.IsTargetOffLimits(e, unit)) enemies.Add(e);
            }
            if (enemies.Count == 0)
            {
                Log.Analysis.Info($"[StepAttack] {unit.CharacterName}: saved (no enemy it may attack)");
                return false;
            }

            int adjacentNow = CountAdjacent(unit, unit.Position, enemies);
            int bestGroup = adjacentNow;
            var cellsNextTo = new Dictionary<BaseUnitEntity, int>();
            var startNode = unit.CurrentUnwalkableNode;

            try
            {
                var tiles = MovementAPI.FindAllReachableTilesWithThreatsSync(unit, situation.CurrentMP);
                if (tiles != null)
                {
                    foreach (var kvp in tiles)
                    {
                        if (!kvp.Value.IsCanStand || !(kvp.Key is CustomGridNodeBase node) || node == startNode) continue;
                        int group = 0;
                        foreach (var e in enemies)
                        {
                            if (!IsAdjacent(unit, node.Vector3Position, e)) continue;
                            group++;
                            cellsNextTo.TryGetValue(e, out int n);
                            cellsNextTo[e] = n + 1;
                        }
                        if (group > bestGroup) bestGroup = group;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[StepAttack] {unit.CharacterName}: reachable-cell scan failed");
            }

            int bestCircle = 0;
            BaseUnitEntity circleTarget = null;
            foreach (var kv in cellsNextTo)
                if (kv.Value > bestCircle) { bestCircle = kv.Value; circleTarget = kv.Key; }

            bool worth = bestGroup >= MinGroup || bestCircle >= MinCircleCells;
            Log.Analysis.Info($"[StepAttack] {unit.CharacterName}: adjacent now={adjacentNow}, best group={bestGroup}, " +
                $"walk-around cells={bestCircle}{(circleTarget != null ? $" ({circleTarget.CharacterName})" : "")} -> {(worth ? "cast allowed" : "saved")}");
            return worth;
        }

        private static int CountAdjacent(BaseUnitEntity unit, Vector3 pos, List<BaseUnitEntity> enemies)
        {
            int n = 0;
            foreach (var e in enemies)
                if (IsAdjacent(unit, pos, e)) n++;
            return n;
        }

        /// <summary>Within one cell of the enemy's footprint, diagonals included (WarhammerGeometryUtils counts size).</summary>
        private static bool IsAdjacent(BaseUnitEntity unit, Vector3 pos, BaseUnitEntity enemy)
        {
            return WarhammerGeometryUtils.DistanceToInCells(pos, unit.SizeRect, enemy.Position, enemy.SizeRect) <= 1;
        }
    }
}
