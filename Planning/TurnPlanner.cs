using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Diagnostics;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Planning.Plans;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning
{
    /// <summary>
    ///
    ///
    /// </summary>
    public class TurnPlanner
    {
        #region Singleton Plans

        private static readonly TankPlan _tankPlan = new TankPlan();
        private static readonly DPSPlan _dpsPlan = new DPSPlan();
        private static readonly SupportPlan _supportPlan = new SupportPlan();
        private static readonly OverseerPlan _overseerPlan = new OverseerPlan();

        private static readonly Dictionary<string, AIRole> _detectedRoles = new Dictionary<string, AIRole>();

        #endregion

        public TurnPlan CreatePlan(Situation situation, TurnState turnState)
        {
            var configuredRole = situation.CharacterSettings?.Role ?? AIRole.Auto;
            var effectiveRole = configuredRole;

            if (configuredRole == AIRole.Auto)
            {
                effectiveRole = GetOrDetectRole(situation.Unit);
            }

            float effectiveAP = situation.CurrentAP;

            string roleDisplay = configuredRole == AIRole.Auto
                ? $"Auto→{effectiveRole}"
                : effectiveRole.ToString();

            int momentum = CombatAPI.GetMomentum(situation.Unit);
            TeamBlackboard.Instance.RecordPlanMomentum(situation.Unit, momentum);
            Log.Planning.Info($"[TurnPlanner] Planning for {situation.Unit.CharacterName} (Role={roleDisplay}): " +
                    $"HP={situation.HPPercent:F0}%, AP={effectiveAP:F1}, MP={situation.CurrentMP:F1}, " +
                    $"Enemies={situation.Enemies.Count}, Hittable={situation.HittableEnemies.Count}, " +
                    $"Momentum={momentum}");
            CombatReportCollector.Instance.LogPhase(
                $"Plan({roleDisplay}) HP={situation.HPPercent:F0}% AP={effectiveAP:F1} MP={situation.CurrentMP:F1} E={situation.Enemies.Count} H={situation.HittableEnemies.Count}");

            // No enemy left in the fight: buffs, heals and moves are wasted (the fight is over), so end the turn
            if (!situation.HasLivingEnemies)
                return CreateEndTurnPlan(situation, "No enemies left");

            // The turn's actions are done; the orchestrator asked for one last check: move into cover if threatened
            if (turnState != null && turnState.EndTurnCoverPending)
            {
                turnState.EndTurnCoverPending = false;
                var coverMove = Planners.EndTurnCoverPlanner.PlanCoverMove(situation);
                if (coverMove == null)
                    return CreateEndTurnPlan(situation, "End of turn: staying");
                return new TurnPlan(new List<PlannedAction> { coverMove }, TurnPriority.Retreat, "End-of-turn cover",
                    situation.HPPercent, situation.NearestEnemyDistance, situation.NormalHittableCount,
                    situation.CurrentAP, situation.CurrentMP, CombatAPI.GetZeroAPAttacks(situation.Unit).Count);
            }

            try
            {
                switch (effectiveRole)
                {
                    case AIRole.Tank:
                        return _tankPlan.CreatePlan(situation, turnState);
                    case AIRole.DPS:
                        return _dpsPlan.CreatePlan(situation, turnState);
                    case AIRole.Support:
                        return _supportPlan.CreatePlan(situation, turnState);
                    case AIRole.Overseer:
                        return _overseerPlan.CreatePlan(situation, turnState);
                    default:
                        return _dpsPlan.CreatePlan(situation, turnState);
                }
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, "[TurnPlanner] CreatePlan failed — EndTurn fallback");
                return CreateEndTurnPlan(situation, $"Error: {ex.Message}");
            }
        }

        private static TurnPlan CreateEndTurnPlan(Situation situation, string reason)
        {
            var actions = new List<PlannedAction> { PlannedAction.EndTurn(reason) };
            return new TurnPlan(actions, TurnPriority.EndTurn, reason,
                situation.HPPercent, situation.NearestEnemyDistance, situation.NormalHittableCount,
                situation.CurrentAP, situation.CurrentMP, CombatAPI.GetZeroAPAttacks(situation.Unit).Count);
        }

        private AIRole GetOrDetectRole(Kingmaker.EntitySystem.Entities.BaseUnitEntity unit)
        {
            if (unit == null) return AIRole.DPS;

            string unitId = unit.UniqueId;

            if (_detectedRoles.TryGetValue(unitId, out var cachedRole))
            {
                return cachedRole;
            }

            var detectedRole = RoleDetector.DetectOptimalRole(unit);
            _detectedRoles[unitId] = detectedRole;

            return detectedRole;
        }

        public static void ClearDetectedRolesCache()
        {
            _detectedRoles.Clear();
            Log.Planning.Info("[TurnPlanner] Cleared detected roles cache");
        }

        public static AIRole GetCachedRole(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return AIRole.Auto;
            return _detectedRoles.TryGetValue(unitId, out var role) ? role : AIRole.Auto;
        }
    }
}
