using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    public enum ComputePhase
    {
        Ready,

        WaitingForPlan,

        PrecomputePositions
    }

    public class TurnState
    {
        #region Constants

        public const int MaxActionsPerTurn = 9999;

        #endregion

        #region Identity

        public BaseUnitEntity Unit { get; }

        public string UnitId { get; }

        public int TurnStartFrame { get; }

        public int CombatRound { get; }

        #endregion

        #region Plan

        public TurnPlan Plan { get; set; }

        #endregion

        #region Executed Actions

        public List<PlannedAction> ExecutedActions { get; } = new List<PlannedAction>();

        public int ActionCount => ExecutedActions.Count;

        #endregion

        #region State Flags

        public bool HasMovedThisTurn { get; set; }

        public bool HasEvacuatedThisTurn { get; set; }

        public bool HasAttackedThisTurn { get; set; }

        public bool HasBuffedThisTurn { get; set; }

        public bool HasReloadedThisTurn { get; set; }

        public bool HasHealedThisTurn { get; set; }

        public bool HasPerformedFirstAction { get; set; }

        public int MoveCount { get; set; }

        public bool AllowPostAttackMove => HasMovedThisTurn && HasAttackedThisTurn;

        public bool AllowChaseMove => HasMovedThisTurn && !HasAttackedThisTurn;

        public int WeaponSwitchCount { get; set; }

        public Data.AttackCategory LastAttackCategory { get; set; } = Data.AttackCategory.Normal;

        public Vector3? LastMoveOrigin { get; set; }

        public int PendingWeaponSwitchTarget { get; set; } = -1;

        #endregion

        #region Resources

        public float StartingAP { get; }

        public float StartingMP { get; }

        public float MaxAPSeenThisTurn { get; set; }

        public float LastKnownMP { get; set; }

        #endregion

        #region Safety

        public int ConsecutiveFailures { get; set; }

        public int WaitCount { get; set; }

        public int FallbackReplanCount { get; set; }

        public int EmptyPlanEndCount { get; set; }

        /// <summary>The end-of-turn cover check has been requested this turn (it runs at most once).</summary>
        public bool EndTurnCoverChecked { get; set; }

        /// <summary>The next plan is the end-of-turn cover check (EndTurnCoverPlanner), not a regular plan.</summary>
        public bool EndTurnCoverPending { get; set; }

        /// <summary>ActionCount when the situation was last analyzed; when it lags, cached combat data is stale.</summary>
        public int AnalyzedActionCount { get; set; }

        /// <summary>Casts the game rejected or interrupted this turn after we issued them.</summary>
        public int CastFailCount { get; set; }

        /// <summary>MP when the last plan was made (stuck detection: spending MP is progress).</summary>
        public float MPAtLastPlanStart { get; set; } = -1f;

        public float APAtLastPlanStart { get; set; } = -1f;

        public int StagnantPlanCount { get; set; }

        public int MoveSetupFailCount { get; set; }

        public bool MovementBlockedThisTurn { get; set; }

        public bool HasReachedMaxActions => ActionCount >= MaxActionsPerTurn;

        #endregion

        #region Frame Spreading ()

        public ComputePhase CurrentComputePhase { get; set; } = ComputePhase.Ready;

        public CompanionAI_v3.GameInterface.MovementAPI.EvalState PrecomputeState { get; set; }

        public int PrecomputeFrames { get; set; }

        public Situation PendingSituation { get; set; }

        #endregion

        #region Strategic Context

        private Dictionary<string, object> _strategicContext;

        public void SetContext(string key, object value)
        {
            if (_strategicContext == null)
                _strategicContext = new Dictionary<string, object>(4);
            _strategicContext[key] = value;
        }

        public T GetContext<T>(string key, T defaultValue = default(T))
        {
            if (_strategicContext != null && _strategicContext.TryGetValue(key, out var value) && value is T typed)
                return typed;
            return defaultValue;
        }

        public bool HasContext(string key)
            => _strategicContext != null && _strategicContext.ContainsKey(key);

        #endregion

        #region Constructor

        public TurnState(BaseUnitEntity unit, float currentAP, float currentMP)
        {
            Unit = unit;
            UnitId = unit?.UniqueId ?? "unknown";
            TurnStartFrame = UnityEngine.Time.frameCount;

            CombatRound = Kingmaker.Game.Instance?.TurnController?.CombatRound ?? 0;

            StartingAP = currentAP;
            StartingMP = currentMP;
            MaxAPSeenThisTurn = currentAP;
            LastKnownMP = currentMP;
        }

        #endregion

        #region Methods

        public void RecordAction(PlannedAction action, bool success)
        {
            action.IsExecuted = true;
            action.WasSuccessful = success;
            ExecutedActions.Add(action);

            if (success)
            {
                ConsecutiveFailures = 0;

                switch (action.Type)
                {
                    case ActionType.Move:
                        HasMovedThisTurn = true;
                        MoveCount++;
                        if (action.IsEvacuationMove)
                            HasEvacuatedThisTurn = true;
                        if (Unit != null)
                            LastMoveOrigin = Unit.Position;
                        break;
                    case ActionType.Attack:
                        HasAttackedThisTurn = true;
                        HasPerformedFirstAction = true;
                        if (action.Ability != null)
                        {
                            var typeInfo = GameInterface.CombatAPI.GetAbilityTypeInfo(action.Ability);
                            LastAttackCategory = typeInfo.Category;
                        }
                        break;
                    case ActionType.Buff:
                        HasBuffedThisTurn = true;
                        break;
                    case ActionType.Reload:
                        HasReloadedThisTurn = true;
                        HasPerformedFirstAction = true;
                        break;
                    case ActionType.Heal:
                        HasHealedThisTurn = true;
                        break;
                    case ActionType.Debuff:
                    case ActionType.Support:
                    case ActionType.Special:
                        HasPerformedFirstAction = true;
                        break;
                    case ActionType.WeaponSwitch:
                        WeaponSwitchCount++;
                        break;
                }
            }
            else
            {
                ConsecutiveFailures++;
            }

            Log.Engine.Debug($"[TurnState] Action #{ActionCount}: {action} -> {(success ? "SUCCESS" : "FAILED")}");
        }

        public bool HasUsedAbility(string abilityGuid)
        {
            foreach (var action in ExecutedActions)
            {
                if (action.WasSuccessful == true &&
                    action.Ability?.Blueprint?.AssetGuid?.ToString() == abilityGuid)
                {
                    return true;
                }
            }
            return false;
        }

        public bool HasExecutedAbilityMatching(Func<AbilityData, bool> predicate)
        {
            if (predicate == null) return false;
            foreach (var action in ExecutedActions)
            {
                if (action.WasSuccessful == true && action.Ability != null && predicate(action.Ability))
                    return true;
            }
            return false;
        }

        public override string ToString()
        {
            float currentAP = Unit != null ? GameInterface.CombatAPI.GetCurrentAP(Unit) : 0f;
            return $"[TurnState] {Unit?.CharacterName}: AP={currentAP:F1}/{StartingAP:F1}, " +
                   $"Actions={ActionCount}, Moved={HasMovedThisTurn}, Attacked={HasAttackedThisTurn}";
        }

        #endregion
    }
}
