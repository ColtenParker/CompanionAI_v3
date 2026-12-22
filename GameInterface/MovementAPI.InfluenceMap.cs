using System;
using UnityEngine;
using CompanionAI_v3.Analysis;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Influence Map Integration (v3.2.00)

        //

        private static void ApplyBlackboardScores(PositionScore score, Vector3 pos, AIRole role, BaseUnitEntity unit)
        {
            var blackboard = TeamBlackboard.Instance;
            if (blackboard == null) return;

            var sharedTarget = blackboard.SharedTarget;
            if (sharedTarget != null && !sharedTarget.LifeState.IsDead && !CombatAPI.IsTargetOffLimits(sharedTarget, unit))
            {
                float distToSharedTarget = CombatAPI.MetersToTiles(Vector3.Distance(pos, sharedTarget.Position));

                switch (role)
                {
                    case AIRole.Tank:
                    case AIRole.DPS:
                        if (distToSharedTarget <= 2f)
                            score.SharedTargetBonus = 20f;
                        else if (distToSharedTarget <= 7f)
                            score.SharedTargetBonus = 20f - (distToSharedTarget - 2f) * 3f;
                        break;

                    case AIRole.Support:
                        if (distToSharedTarget >= 4f && distToSharedTarget <= 8f)
                            score.SharedTargetBonus = 10f;
                        else if (distToSharedTarget < 4f)
                            score.SharedTargetBonus = distToSharedTarget * 2.5f;
                        break;
                }
            }

            float confidence = blackboard.TeamConfidence;
            float aggressionMod = CurvePresets.ConfidenceToAggression?.Evaluate(confidence) ?? 1f;
            float defenseMod = CurvePresets.ConfidenceToDefenseNeed?.Evaluate(confidence) ?? 1f;

            if (score.HittableEnemyCount > 0)
            {
                float attackOpportunityBonus = score.HittableEnemyCount * 8f;
                attackOpportunityBonus *= Math.Max(0.6f, aggressionMod);
                score.TacticalAdjustment += attackOpportunityBonus;
            }

            if (aggressionMod > 1f)
            {
                score.TacticalAdjustment += (aggressionMod - 1f) * 12f;
            }
            if (defenseMod > 1f)
            {
                score.TacticalAdjustment += score.HideScore * (defenseMod - 1f) * 0.082f;
            }

            var tactic = blackboard.CurrentTactic;
            switch (tactic)
            {
                case TacticalSignal.Retreat:
                    score.TacticalAdjustment -= score.AttackScore * 0.5f;
                    break;

                case TacticalSignal.Attack:
                    score.SharedTargetBonus *= 1.5f;
                    break;

                case TacticalSignal.Defend:
                    score.TacticalAdjustment += score.HideScore * 0.049f;
                    break;
            }

            if (score.SharedTargetBonus != 0 && score.TacticalAdjustment != 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Blackboard: ST={score.SharedTargetBonus:F1}, Tac={score.TacticalAdjustment:F1}, Tactic={tactic}");
            }
        }


        #endregion
    }
}
