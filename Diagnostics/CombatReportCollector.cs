using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Diagnostics.Models;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Diagnostics
{
    public class CombatReportCollector
    {
        #region Singleton

        private static CombatReportCollector _instance;
        public static CombatReportCollector Instance => _instance ??= new CombatReportCollector();

        #endregion

        #region State

        private CombatReport _currentReport;
        private TurnDecisionLog _currentTurn;

        // Units seen in this combat, kept to judge the result when it ends: by then the
        // game may have left turn-based mode, so the IsInCombat filter no longer works.
        private readonly HashSet<BaseUnitEntity> _seenAllies = new HashSet<BaseUnitEntity>();
        private readonly HashSet<BaseUnitEntity> _seenEnemies = new HashSet<BaseUnitEntity>();

        public bool IsEnabled => ModSettings.Instance?.EnableCombatReport ?? false;

        #endregion


        public void OnCombatStart()
        {
            if (!IsEnabled) return;

            string id = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _currentReport = new CombatReport
            {
                CombatId = id,
                Timestamp = DateTime.Now
            };
            _currentTurn = null;
            _seenAllies.Clear();
            _seenEnemies.Clear();

            try
            {
                var allUnits = Game.Instance?.TurnController?.AllUnits?
                    .OfType<BaseUnitEntity>()
                    .Where(u => u != null && u.IsPlayerFaction && !u.IsDead)
                    .ToList();

                if (allUnits != null)
                {
                    foreach (var u in allUnits)
                        _currentReport.Party.Add(u.CharacterName);
                }
            }
            catch (Exception ex) { Log.Diagnostics.Error(ex, "[CombatReport] Party collection failed"); }

            TrackCombatants();
            foreach (var e in _seenEnemies)
                _currentReport.InitialEnemies.Add($"{e.CharacterName} ({CombatAPI.GetActualHP(e)}/{CombatAPI.GetActualMaxHP(e)} HP)");

            Log.Diagnostics.Info($"[CombatReport] Combat started → ID={id}");
        }

        public void OnCombatEnd()
        {
            if (!IsEnabled || _currentReport == null)
            {
                // Reports may have been switched off mid-combat: still drop the unit references.
                _seenAllies.Clear();
                _seenEnemies.Clear();
                return;
            }

            FinalizeCurrentTurn(0f, 0f);

            _currentReport.Result = DetermineResult();
            _seenAllies.Clear();
            _seenEnemies.Clear();
            _currentReport.TotalRounds = GetCurrentRound();

            CombatReportExporter.Export(_currentReport);

            _currentReport = null;
            _currentTurn = null;
        }


        public void OnTurnStart(BaseUnitEntity unit, Situation situation)
        {
            if (!IsEnabled) return;
            if (_currentReport == null) return;
            if (unit == null || situation == null) return;

            if (_currentTurn != null && _currentTurn.UnitId == unit.UniqueId)
            {
                _currentTurn.HittableEnemyCount = situation.HittableEnemies?.Count ?? 0;
                return;
            }

            FinalizeCurrentTurn(0f, 0f);
            TrackCombatants();

            _currentTurn = new TurnDecisionLog
            {
                UnitName = unit.CharacterName,
                UnitId = unit.UniqueId,
                Role = "?",
                Round = GetCurrentRound(),
                HP = situation.HPPercent,
                StartAP = situation.CurrentAP,
                StartMP = situation.CurrentMP,
                TeamConfidence = TeamBlackboard.Instance.TeamConfidence,
                Tactic = TeamBlackboard.Instance.CurrentTactic.ToString(),
                HittableEnemyCount = situation.HittableEnemies?.Count ?? 0
            };

            try
            {
                string nearest = situation.NearestEnemy?.CharacterName ?? "none";
                string bestTarget = situation.BestTarget?.CharacterName ?? "none";
                _currentTurn.Phases.Add(
                    $"Situation: Nearest={nearest}@{situation.NearestEnemyDistance:F1}t" +
                    $" Best={bestTarget} CanKill={situation.CanKillBestTarget}" +
                    $" H={situation.HittableEnemies?.Count ?? 0} NH={situation.NormalHittableCount}" +
                    $" Tactic={TeamBlackboard.Instance.CurrentTactic}");
            }
            catch { }
        }

        public void OnTurnEnd(float endAP, float endMP)
        {
            if (!IsEnabled) return;
            FinalizeCurrentTurn(endAP, endMP);
        }


        public void LogPhase(string message)
        {
            if (!IsEnabled || _currentTurn == null) return;
            _currentTurn.Phases.Add(message);
        }


        public void RecordPlan(TurnPlan plan)
        {
            if (!IsEnabled) return;
            if (_currentTurn == null || plan == null) return;

            if (!string.IsNullOrEmpty(plan.Reasoning))
            {
                int colonIdx = plan.Reasoning.IndexOf(':');
                if (colonIdx > 0)
                    _currentTurn.Role = plan.Reasoning.Substring(0, colonIdx).Trim();
            }

            _currentTurn.PlanReason = plan.Reasoning;
            _currentTurn.PlanPriority = plan.Priority.ToString();

            _currentTurn.PlannedActions.Clear();

            if (plan.AllActions == null) return;

            foreach (var action in plan.AllActions)
            {
                if (action == null) continue;

                string targetName = null;
                if (action.Target?.Entity is BaseUnitEntity targetUnit)
                    targetName = targetUnit.CharacterName;
                else if (action.MoveDestination.HasValue)
                    targetName = "position";

                _currentTurn.PlannedActions.Add(new PlannedActionLog
                {
                    Type = action.Type.ToString(),
                    Ability = action.Ability?.Name,
                    Target = targetName,
                    APCost = action.APCost
                });
            }
        }


        public void RecordExecution(PlannedAction action, ExecutionResult result, bool success)
        {
            if (!IsEnabled) return;
            if (_currentTurn == null || action == null || result == null) return;

            if (action.Type == ActionType.EndTurn) return;

            string abilityPart = action.Ability?.Name ?? action.Type.ToString();
            string targetPart = null;
            if (action.Target?.Entity is BaseUnitEntity targetUnit)
                targetPart = targetUnit.CharacterName;
            else if (action.MoveDestination.HasValue)
                targetPart = !string.IsNullOrEmpty(action.Reason) ? action.Reason : "position";

            string actionStr = targetPart != null
                ? $"{abilityPart} → {targetPart}"
                : abilityPart;

            string detail = success ? "OK" : (result.Reason ?? "FAIL");

            _currentTurn.Results.Add(new ExecutionResultLog
            {
                Action = actionStr,
                Success = success,
                Detail = detail
            });
        }


        private void FinalizeCurrentTurn(float endAP, float endMP)
        {
            if (_currentTurn == null) return;

            _currentTurn.EndAP = endAP;
            _currentTurn.EndMP = endMP;

            var issues = IssueDetector.Detect(_currentTurn);
            foreach (var issue in issues)
            {
                _currentTurn.Issues.Add($"{issue.Type}: {issue.Detail}");
                _currentReport?.FlaggedIssues.Add(issue);
            }

            _currentReport?.Turns.Add(_currentTurn);
            _currentTurn = null;

            CombatReportExporter.ExportLive(_currentReport);
        }

        /// <summary>Adds every unit currently taking part in the turn-based combat to the seen sets.</summary>
        private void TrackCombatants()
        {
            try
            {
                if (Game.Instance?.TurnController?.TurnBasedModeActive != true) return;
                var all = Game.Instance.State?.AllBaseAwakeUnits;
                if (all == null) return;
                foreach (var u in all)
                {
                    if (u == null || !u.IsInCombat || u.LifeState.IsDead) continue;
                    if (u.IsPlayerFaction) _seenAllies.Add(u);
                    else if (u.IsPlayerEnemy) _seenEnemies.Add(u);
                }
            }
            catch (Exception ex) { Log.Diagnostics.Error(ex, "[CombatReport] Combatant tracking failed"); }
        }

        /// <summary>
        /// Victory when every enemy seen is dead or down, Defeat when every ally seen is down,
        /// otherwise the combat ended some other way (reload, cutscene, retreat).
        /// </summary>
        private string DetermineResult()
        {
            try
            {
                bool enemyStanding = _seenEnemies.Any(IsStanding);
                bool allyStanding = _seenAllies.Any(IsStanding);
                if (_seenEnemies.Count > 0 && !enemyStanding) return "Victory";
                if (_seenAllies.Count > 0 && !allyStanding) return "Defeat";
                return "Ended with enemies standing";
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Error(ex, "[CombatReport] Result check failed");
                return "Unknown";
            }
        }

        private static bool IsStanding(BaseUnitEntity u) =>
            u != null && !u.LifeState.IsDead && u.LifeState.IsConscious;

        private int GetCurrentRound()
        {
            try
            {
                return Game.Instance?.TurnController?.CombatRound ?? 0;
            }
            catch { return 0; }
        }
    }
}
