using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.AI;
using Kingmaker.AI.AreaScanning;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.View.Covers;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Path Threat Weights

        private const float WEIGHT_AOO = 100f;
        private const float WEIGHT_AOE_ENTRY = 80f;
        private const float WEIGHT_DAMAGING_AOE_STEP = 60f;
        private const float DAMAGING_STEP_DETOUR_METERS = 3f;

        #endregion

        #region AI Pathfinding Cache

        private static string _cachedUnitId1, _cachedUnitId2;
        private static float _cachedAP1, _cachedAP2;
        private static Dictionary<GraphNode, WarhammerPathAiCell> _cachedAiTiles1, _cachedAiTiles2;
        private static int _cachedTurnNumber1 = -1, _cachedTurnNumber2 = -1;
        private static int _lastUsedSlot;

        public static void InvalidateAiPathCache()
        {
            _cachedUnitId1 = null; _cachedAP1 = 0; _cachedAiTiles1 = null; _cachedTurnNumber1 = -1;
            _cachedUnitId2 = null; _cachedAP2 = 0; _cachedAiTiles2 = null; _cachedTurnNumber2 = -1;
            _lastUsedSlot = 0;
            if (Main.IsDebugEnabled) Log.Engine.Debug("[MovementAPI] AI pathfinding cache invalidated (2-slot)");
        }

        private static CompanionAI_v3.Analysis.PredictedEnemyMoves _currentPredictedMoves;

        public static void SetPredictedMoves(CompanionAI_v3.Analysis.PredictedEnemyMoves pm)
        {
            _currentPredictedMoves = pm;
        }

        private static void CacheAiTiles(string unitId, float ap, int turnNumber, Dictionary<GraphNode, WarhammerPathAiCell> tiles)
        {
            if (_lastUsedSlot != 1)
            {
                _cachedUnitId1 = unitId; _cachedAP1 = ap;
                _cachedAiTiles1 = tiles; _cachedTurnNumber1 = turnNumber;
                _lastUsedSlot = 1;
            }
            else
            {
                _cachedUnitId2 = unitId; _cachedAP2 = ap;
                _cachedAiTiles2 = tiles; _cachedTurnNumber2 = turnNumber;
                _lastUsedSlot = 2;
            }
        }

        #endregion

        #region Approach Path Cache

        private struct CachedApproachPath
        {
            public string TargetId;
            public Vector3 TargetPosition;
            public List<GraphNode> Path;
        }

        private static readonly Dictionary<string, CachedApproachPath> _approachPathCache = new();

        public static void ClearApproachPathCache()
        {
            _approachPathCache.Clear();
            if (Main.IsDebugEnabled) Log.Engine.Debug("[MovementAPI] Approach path cache cleared");
        }

        public static void ClearApproachPathCache(string unitId)
        {
            _approachPathCache.Remove(unitId);
        }

        private const float APPROACH_CACHE_INVALIDATION_DIST = 3f * 1.35f; // 3 tiles in meters

        #endregion

        #region Current Position Evaluation

        /// <summary>
        ///
        /// </summary>
        public static PositionScore EvaluateCurrentPosition(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            float weaponRange = Settings.SC.FallbackWeaponRange,
            float minSafeDistance = 5f,
            AIRole role = AIRole.Auto)
        {
            if (unit == null || enemies == null) return null;

            var node = unit.Position.GetNearestNodeXZ() as Kingmaker.Pathfinding.CustomGridNodeBase;
            if (node == null) return null;

            var stubCell = new WarhammerPathAiCell(
                node.Vector3Position,
                diagonalsCount: 0,
                length: 0f,
                node: node,
                parentNode: null,
                isCanStand: true,
                enteredAoE: 0,
                stepsInsideDamagingAoE: 0,
                provokedAttacks: 0);

            float targetDistance = weaponRange;
            var score = EvaluatePosition(unit, node, stubCell, enemies, MovementGoal.RangedAttackPosition, targetDistance, minSafeDistance);
            if (score == null) return null;

            score.ThreatScore += CalculateThreatScore(unit, score.Node);
            score.AllyClusterPenalty = CalculateAllyClusterPenalty(score.Position, unit);
            ApplyBlackboardScores(score, score.Position, role, unit);

            var primaryAttack = CombatAPI.FindAnyAttackAbility(unit, CombatAPI.GetRangePreference(unit));
            if (primaryAttack == null)
                primaryAttack = CombatAPI.FindAnyAttackAbility(unit, CombatAPI.GetRangePreference(unit), includeDangerousAoE: true);
            bool isScatter = CombatAPI.IsScatterAttack(primaryAttack);
            bool isMelee = primaryAttack?.IsMelee ?? false;
            score.HitChanceBonus = CalculateHitChanceBonus(score.Position, enemies, weaponRange, isScatter, isMelee, unit, primaryAttack);

            float flankSum = 0f;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;
                flankSum += CombatAPI.GetFlankingBonus(enemy, score.Position);
            }
            score.FlankingScore = flankSum * SC.FlankingPositionBonus;

            return score;
        }

        #endregion
    }
}
