using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using Kingmaker.View.Covers;
using Kingmaker.Designers.Mechanics.Facts;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.Diagnostics;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Planning.Planners;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Zero-alloc temp lists

        private static readonly List<AbilityData> _tempAbilities = new List<AbilityData>(16);
        private static readonly List<BaseUnitEntity> _tempUnits = new List<BaseUnitEntity>(8);
        private static readonly List<PlannedAction> _tempActions = new List<PlannedAction>(8);

        private static readonly List<BaseUnitEntity> _sharedOldHittable = new List<BaseUnitEntity>(16);
        private static readonly List<BaseUnitEntity> _sharedNewHittable = new List<BaseUnitEntity>(16);

        protected static readonly HashSet<string> _plannedBuffGuids = new HashSet<string>(8);

        protected static void ResetPlannedBuffTracking() => _plannedBuffGuids.Clear();

        #endregion

        #region Constants — SC.cs

        protected const float HP_COST_THRESHOLD = SC.HPCostThreshold;
        protected const float DEFAULT_MELEE_ATTACK_COST = SC.DefaultMeleeAttackCost;
        protected const float DEFAULT_RANGED_ATTACK_COST = SC.DefaultRangedAttackCost;
        protected const int MAX_ATTACKS_PER_PLAN = SC.MaxAttacksPerPlan;
        protected const int MAX_POSITIONAL_BUFFS = SC.MaxPositionalBuffs;

        #endregion

        #region Confidence Helpers (v3.2.20)

        protected float GetTeamConfidence()
            => TeamBlackboard.Instance.TeamConfidence;

        protected ConfidenceState GetConfidenceState()
            => TeamBlackboard.Instance.GetConfidenceState();

        protected float GetConfidenceAggression()
        {
            float confidence = TeamBlackboard.Instance.TeamConfidence;
            return CurvePresets.ConfidenceToAggression?.Evaluate(confidence) ?? 1f;
        }

        protected float GetConfidenceDefenseNeed()
        {
            float confidence = TeamBlackboard.Instance.TeamConfidence;
            return CurvePresets.ConfidenceToDefenseNeed?.Evaluate(confidence) ?? 1f;
        }

        #endregion

        #region Abstract Methods

        public abstract TurnPlan CreatePlan(Situation situation, TurnState turnState);

        protected abstract string RoleName { get; }

        #endregion

        #region Heal/Reload - Delegates to HealPlanner

        protected PlannedAction PlanEmergencyHeal(Situation situation, ref float remainingAP,
            float healThresholdOverride = -1f)
            => HealPlanner.PlanEmergencyHeal(situation, ref remainingAP, RoleName, healThresholdOverride);

        protected PlannedAction PlanReload(Situation situation, ref float remainingAP)
            => HealPlanner.PlanReload(situation, ref remainingAP, RoleName);

        protected BaseUnitEntity FindWoundedAlly(Situation situation, float threshold)
            => HealPlanner.FindWoundedAlly(situation, threshold);

        protected List<PlannedAction> PlanOpportunisticAllyHeal(Situation situation, ref float remainingAP, float remainingMP,
            float thresholdOverride = -1f)
            => HealPlanner.PlanOpportunisticAllyHeal(situation, ref remainingAP, remainingMP, RoleName, thresholdOverride);

        #endregion
    }
}
