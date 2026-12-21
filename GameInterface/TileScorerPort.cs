using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.View.Covers;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static class TileScorerPort
    {
        public struct HideScoreComponents
        {
            public float FullCoverComplete;
            public float AnyCoverComplete;
            public float AnyCoverRatio;
            public float FullCoverRatio;
            public float HideValue;
        }

        private static readonly float[] hideCoverValues = { 0f, 0.0004f, 0.02f, 1f };

        public static HideScoreComponents GetHideScoreComponents(
            CustomGridNodeBase node,
            IntRect unitSizeRect,
            List<BaseUnitEntity> enemies)
        {
            var result = new HideScoreComponents();
            if (enemies == null || enemies.Count == 0 || node == null) return result;

            int validCount = 0;
            int fullOrInvisible = 0;
            int halfOrBetter = 0;
            float hideValue = 0f;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                if (enemyNode == null) continue;

                try
                {
                    var los = LosCalculations.GetWarhammerLos(
                        enemyNode, enemy.SizeRect, node, unitSizeRect);
                    var coverType = los.CoverType;
                    int idx = (int)coverType;
                    if (idx >= 0 && idx < hideCoverValues.Length)
                        hideValue += hideCoverValues[idx];

                    if (coverType == LosCalculations.CoverType.Full ||
                        coverType == LosCalculations.CoverType.Invisible)
                        fullOrInvisible++;
                    if (coverType != LosCalculations.CoverType.None)
                        halfOrBetter++;

                    validCount++;
                }
                catch (System.Exception ex)
                {
                    if (Main.IsDebugEnabled)
                        Log.Engine.Warn($"[TileScorerPort] GetWarhammerLos failed for {enemy?.CharacterName}: {ex.Message}");
                }
            }

            if (validCount == 0) return result;

            result.FullCoverComplete = (fullOrInvisible == validCount) ? 1f : 0f;
            result.AnyCoverComplete  = (halfOrBetter == validCount) ? 1f : 0f;
            result.AnyCoverRatio     = (float)halfOrBetter / validCount;
            result.FullCoverRatio    = (float)fullOrInvisible / validCount;
            result.HideValue         = hideValue / validCount;
            return result;
        }

        public static float GetStayingAwayScore(
            CustomGridNodeBase node,
            BaseUnitEntity self,
            List<BaseUnitEntity> enemies)
        {
            if (node == null || self == null || enemies == null || enemies.Count == 0)
                return 0f;

            float sum = 0f;
            int count = 0;
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                var blueprint = enemy.Blueprint;
                if (blueprint == null) continue;

                try
                {
                    float initialAP = blueprint.WarhammerInitialAPBlue;
                    float apPerCell = Mathf.Max(1f, blueprint.WarhammerMovementApPerCell);
                    float threatMoveCells = (2f * initialAP) / apPerCell;

                    int distCells = Kingmaker.Utility.WarhammerGeometryUtils.DistanceToInCells(
                        node.Vector3Position, self.SizeRect, self.Forward,
                        enemy.Position, enemy.SizeRect, enemy.Forward);

                    sum += Mathf.Min(distCells, threatMoveCells) / Mathf.Max(1f, threatMoveCells);
                    count++;
                }
                catch (System.Exception ex)
                {
                    if (Main.IsDebugEnabled)
                        Log.Engine.Warn($"[TileScorerPort] GetStayingAwayScore failed for {enemy?.CharacterName}: {ex.Message}");
                }
            }

            return count > 0 ? sum / count : 0f;
        }

        public static HideScoreComponents GetEnsuredCoverComponents(
            CustomGridNodeBase node,
            IntRect unitSizeRect,
            List<BaseUnitEntity> enemies,
            CompanionAI_v3.Analysis.PredictedEnemyMoves predictedMoves)
        {
            var result = new HideScoreComponents();
            if (enemies == null || enemies.Count == 0 || node == null) return result;

            int validCount = 0;
            int fullOrInvisible = 0;
            int halfOrBetter = 0;
            float hideValue = 0f;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;

                try
                {
                    var moveVariants = predictedMoves?.GetMovesFor(enemy);

                    LosCalculations.CoverType worstCover = LosCalculations.CoverType.Invisible;
                    bool anyEvaluated = false;

                    if (moveVariants != null && moveVariants.Count > 0)
                    {
                        foreach (var variantNode in moveVariants)
                        {
                            var customNode = variantNode as CustomGridNodeBase;
                            if (customNode == null) continue;
                            var los = LosCalculations.GetWarhammerLos(
                                customNode, enemy.SizeRect, node, unitSizeRect);
                            var coverType = los.CoverType;
                            // "worst" = smallest enum value (None < Half < Full < Invisible)
                            if (!anyEvaluated || coverType < worstCover)
                            {
                                worstCover = coverType;
                                anyEvaluated = true;
                            }
                        }
                    }

                    if (!anyEvaluated)
                    {
                        var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                        if (enemyNode == null) continue;
                        var los = LosCalculations.GetWarhammerLos(
                            enemyNode, enemy.SizeRect, node, unitSizeRect);
                        worstCover = los.CoverType;
                    }

                    int idx = (int)worstCover;
                    if (idx >= 0 && idx < 4)
                    {
                        // hideCoverValues = [None=0, Half=0.0004, Full=0.02, Invisible=1]
                        hideValue += idx == 0 ? 0f : (idx == 1 ? 0.0004f : (idx == 2 ? 0.02f : 1f));
                    }

                    if (worstCover == LosCalculations.CoverType.Full ||
                        worstCover == LosCalculations.CoverType.Invisible)
                        fullOrInvisible++;
                    if (worstCover != LosCalculations.CoverType.None)
                        halfOrBetter++;

                    validCount++;
                }
                catch (System.Exception ex)
                {
                    if (Main.IsDebugEnabled)
                        Log.Engine.Warn($"[TileScorerPort] GetEnsuredCoverComponents failed for {enemy?.CharacterName}: {ex.Message}");
                }
            }

            if (validCount == 0) return result;

            result.FullCoverComplete = (fullOrInvisible == validCount) ? 1f : 0f;
            result.AnyCoverComplete  = (halfOrBetter == validCount) ? 1f : 0f;
            result.AnyCoverRatio     = (float)halfOrBetter / validCount;
            result.FullCoverRatio    = (float)fullOrInvisible / validCount;
            result.HideValue         = hideValue / validCount;
            return result;
        }
    }
}
