using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.AI;  // AiBrainController.SecondsAiTimeout
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Enums;  // MechanicsFeatureType.ForceAIControl
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Planning;
using CompanionAI_v3.Execution;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Data;  // AbilityDatabase.IsTaunt
using CompanionAI_v3.Diagnostics;  // CombatReportCollector
using CompanionAI_v3.Settings;     // AIRole, RangePreference
using CompanionAI_v3.Planning.LLM;  // Phase 3: LLM-as-Judge
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    /// <summary>
    ///
    /// </summary>
    public class TurnOrchestrator
    {
        #region Singleton

        private static TurnOrchestrator _instance;
        public static TurnOrchestrator Instance => _instance ??= new TurnOrchestrator();

        #endregion

        #region Dependencies

        private readonly SituationAnalyzer _analyzer;
        private readonly TurnPlanner _planner;
        private readonly ActionExecutor _executor;

        #endregion

        #region State

        private readonly Dictionary<string, TurnState> _turnStates = new Dictionary<string, TurnState>();

        private string _currentUnitId;

        private int _lastProcessedRound = -1;

        private readonly Stopwatch _profilerStopwatch = new Stopwatch();
        private long _totalAnalyzeMs;
        private long _totalPlanMs;
        private long _totalExecuteMs;
        private int _profilerTurnCount;


        private static float _originalAiTimeout = -1f;

        private static List<CandidatePlan> _pendingCandidates;
        private static int _judgeResult = -1;
        private static bool _judgeStarted;

        private static LLMJudge.JudgeConfidence _judgeConfidence;

        private static bool _scorerStarted;
        private static ScorerWeights _pendingWeights;

        private static long _lastScorerCacheHash;

        private static bool _commanderStarted;
        private static CommanderDirective _commanderResult;

        private static ScorerWeights _combatDominantWeights;
        private static float _combatBestTurnScore;

        #endregion

        #region Constructor

        public TurnOrchestrator()
        {
            _analyzer = new SituationAnalyzer();
            _planner = new TurnPlanner();
            _executor = new ActionExecutor();
        }

        #endregion

        #region Main Entry Point

        public ExecutionResult ProcessTurn(BaseUnitEntity unit)
        {
            if (unit == null)
            {
                return ExecutionResult.Failure("Unit is null");
            }

            string unitId = unit.UniqueId;
            string unitName = unit.CharacterName;

            try
            {
                var validateResult = ValidateAndPrepare(unit, unitId, unitName, out var turnState);
                if (validateResult != null)
                    return validateResult;

                var waitResult = WaitForPendingCommands(unit, unitName, turnState);
                if (waitResult != null)
                    return waitResult;

                if (turnState.PendingWeaponSwitchTarget >= 0)
                {
                    if (unit.Body.CurrentHandEquipmentSetIndex != turnState.PendingWeaponSwitchTarget)
                    {
                        turnState.WaitCount++;
                        if (turnState.WaitCount > GameConstants.COMMAND_WAIT_TIMEOUT_FRAMES)
                        {
                            Log.Engine.Warn($"[Orchestrator] {unitName}: Weapon switch timeout — forcing continue");
                            turnState.PendingWeaponSwitchTarget = -1;
                            turnState.WaitCount = 0;
                        }
                        else
                        {
                            Log.Engine.Debug($"[Orchestrator] {unitName}: Waiting for weapon switch to Set {turnState.PendingWeaponSwitchTarget} (current={unit.Body.CurrentHandEquipmentSetIndex}, wait={turnState.WaitCount})");
                            return ExecutionResult.Waiting("Weapon switch pending");
                        }
                    }
                    else
                    {
                        Log.Engine.Info($"[Orchestrator] {unitName}: ★ Weapon switch confirmed — Set {turnState.PendingWeaponSwitchTarget} active, forcing fresh analysis");
                        turnState.PendingWeaponSwitchTarget = -1;
                        turnState.WaitCount = 0;
                        turnState.CurrentComputePhase = ComputePhase.Ready;
                    }
                }

                _executor.CheckForKills();
                NotifyRoundChangeIfNeeded();

                if (turnState.CurrentComputePhase == ComputePhase.WaitingForPlan)
                {
                    return PlanAndExecutePhase(unit, unitId, unitName, turnState);
                }
                else if (turnState.CurrentComputePhase == ComputePhase.PrecomputePositions)
                {
                    return PrecomputePhase(unit, unitId, unitName, turnState);
                }
                else
                {
                    return AnalyzePhase(unit, unitId, unitName, turnState);
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[Orchestrator] {unitName}: Critical error - {ex.Message}");
                Log.Engine.Error($"[Orchestrator] Stack: {ex.StackTrace}");
                return ExecutionResult.EndTurn($"Exception: {ex.Message}");
            }
        }

        private ExecutionResult AnalyzePhase(BaseUnitEntity unit, string unitId, string unitName, TurnState turnState)
        {
            _profilerStopwatch.Restart();

            RefreshCachesAfterActions(turnState);
            var situation = _analyzer.Analyze(unit, turnState);
            if (situation == null)
            {
                Log.Engine.Warn($"[Orchestrator] {unitName}: Situation analysis returned null");
                return ExecutionResult.EndTurn("Situation analysis failed");
            }

            _profilerStopwatch.Stop();
            _totalAnalyzeMs += _profilerStopwatch.ElapsedMilliseconds;

            TeamBlackboard.Instance.RegisterUnitSituation(unitId, situation);

            CombatReportCollector.Instance.OnTurnStart(unit, situation);

            turnState.PendingSituation = situation;
            turnState.PrecomputeState = null;
            turnState.PrecomputeFrames = 0;
            turnState.CurrentComputePhase = Settings.SC.EnableFrameSpreadEval
                ? ComputePhase.PrecomputePositions
                : ComputePhase.WaitingForPlan;

            Log.Engine.Debug($"[Orchestrator] {unitName}: Analysis complete ({_profilerStopwatch.ElapsedMilliseconds}ms) — deferring plan to next frame");
            return ExecutionResult.Waiting("Analysis complete");
        }

        /// <summary>
        /// Commands are done when analysis starts, so drop what earlier actions this turn made stale: HP of everyone a
        /// heal or AoE touched, distances of enemies pulled or pushed. Tile data only changes with positions and deaths,
        /// and is expensive to rebuild, so buffs and heals keep it.
        /// </summary>
        private static void RefreshCachesAfterActions(TurnState turnState)
        {
            int count = turnState.ActionCount;
            if (turnState.AnalyzedActionCount == count) return;

            bool boardChanged = false;
            for (int i = turnState.AnalyzedActionCount; i < count && !boardChanged; i++)
            {
                var type = turnState.ExecutedActions[i].Type;
                boardChanged = type != ActionType.Buff && type != ActionType.Heal && type != ActionType.Reload;
            }
            turnState.AnalyzedActionCount = count;

            CombatCache.ClearAll();
            if (!boardChanged) return;
            MovementAPI.ClearEvaluationCache();
            MovementAPI.InvalidateAiPathCache();
        }

        private ExecutionResult PrecomputePhase(BaseUnitEntity unit, string unitId, string unitName, TurnState turnState)
        {
            if (turnState.PrecomputeState == null && turnState.PrecomputeFrames == 0)
                turnState.PrecomputeState = GameInterface.MovementAPI.BeginPrecompute(unit, turnState.PendingSituation);

            bool done = turnState.PrecomputeState == null
                || GameInterface.MovementAPI.EvaluateAllPositionsIncrementalStep(turnState.PrecomputeState, Settings.SC.FrameSpreadBudgetMs);

            turnState.PrecomputeFrames++;

            if (done || turnState.PrecomputeFrames > Settings.SC.FrameSpreadMaxFrames)
            {
                if (!done)
                    Log.Engine.Warn($"[Orchestrator] {unitName}: Precompute timeout ({turnState.PrecomputeFrames}f) — proceeding to plan");
                turnState.PrecomputeState = null;
                turnState.PrecomputeFrames = 0;
                turnState.CurrentComputePhase = ComputePhase.WaitingForPlan;
                return ExecutionResult.Waiting("Precompute complete");
            }

            return ExecutionResult.Waiting("Precomputing positions");
        }

        private ExecutionResult PlanAndExecutePhase(BaseUnitEntity unit, string unitId, string unitName, TurnState turnState)
        {
            var situation = turnState.PendingSituation;
            if (situation == null)
            {
                turnState.ConsecutiveFailures++;
                if (turnState.ConsecutiveFailures >= GameConstants.MAX_CONSECUTIVE_FAILURES)
                {
                    Log.Engine.Warn($"[Orchestrator] {unitName}: PendingSituation lost {turnState.ConsecutiveFailures}x — ending turn");
                    turnState.ConsecutiveFailures = 0;
                    turnState.CurrentComputePhase = ComputePhase.Ready;
                    return ExecutionResult.EndTurn("PendingSituation lost (failure cap)");
                }
                Log.Engine.Warn($"[Orchestrator] {unitName}: PendingSituation null — re-analyzing (attempt {turnState.ConsecutiveFailures}/{GameConstants.MAX_CONSECUTIVE_FAILURES})");
                turnState.CurrentComputePhase = ComputePhase.Ready;
                return ExecutionResult.Waiting("Re-analyzing after lost situation");
            }

            turnState.CurrentComputePhase = ComputePhase.Ready;
            turnState.PendingSituation = null;

            if (IsLLMJudgeEnabled(unit))
            {
                return HandleLLMJudge(unit, unitId, unitName, turnState, situation);
            }

            _profilerStopwatch.Restart();

            if (turnState.Plan == null || turnState.Plan.IsComplete)
            {
                float currentGameAP = CombatAPI.GetCurrentAP(unit);
                if (turnState.APAtLastPlanStart >= 0)
                {
                    bool apUnchanged = Math.Abs(currentGameAP - turnState.APAtLastPlanStart) < 0.01f;
                    bool noAttack = !turnState.HasAttackedThisTurn;
                    bool mpSpent = situation.CurrentMP < turnState.MPAtLastPlanStart - 0.01f;

                    if (apUnchanged && noAttack && !mpSpent)
                    {
                        turnState.StagnantPlanCount++;
                        Log.Engine.Warn($"[Orchestrator] {unitName}: Stagnant plan #{turnState.StagnantPlanCount} " +
                            $"(AP={currentGameAP:F1} unchanged, no attack)");

                        if (turnState.StagnantPlanCount >= 3)
                        {
                            Log.Engine.Warn($"[Orchestrator] {unitName}: ★ Ending turn — {turnState.StagnantPlanCount} " +
                                $"stagnant plans (AP={currentGameAP:F1}, actions={turnState.ActionCount})");
                            return ExecutionResult.EndTurn("Stagnant AP - no progress");
                        }
                    }
                    else
                    {
                        turnState.StagnantPlanCount = 0;
                    }
                }
                turnState.APAtLastPlanStart = currentGameAP;
                turnState.MPAtLastPlanStart = situation.CurrentMP;

                Log.Engine.Info($"[Orchestrator] {unitName}: Creating new turn plan (continuation={turnState.Plan?.IsComplete ?? false})");
                turnState.Plan = _planner.CreatePlan(situation, turnState);
                Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);  // AI Speech
                TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
                CombatReportCollector.Instance.RecordPlan(turnState.Plan);

                UI.LLMVisualOverlay.SetContext(unit, turnState.Plan, situation, -1);
                var narratorStrategy = turnState.GetContext<TurnStrategy>(
                    StrategicContextKeys.TurnStrategyKey, default(TurnStrategy));
                Diagnostics.TacticalNarrator.Narrate(unit, turnState.Plan, situation, narratorStrategy);

                // Machine Spirit — feed plan summary
                if (CompanionAI_v3.MachineSpirit.MachineSpirit.IsActive)
                {
                    string summary = $"Plan: {turnState.Plan.Priority}, Actions: {turnState.Plan.RemainingActionCount}";
                    CompanionAI_v3.MachineSpirit.GameEventCollector.AddTurnPlanSummary(unitName, summary);
                }
            }

            if (turnState.Plan.NeedsReplan(situation))
            {
                CaptureStrategicContextOnReplan(turnState);
                turnState.Plan.Cancel("Replan - situation change");
                Log.Engine.Info($"[Orchestrator] {unitName}: Replanning due to situation change");
                turnState.Plan = _planner.CreatePlan(situation, turnState);
                Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);  // AI Speech (replan)
                TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
                CombatReportCollector.Instance.RecordPlan(turnState.Plan);

                UI.LLMVisualOverlay.SetContext(unit, turnState.Plan, situation, -1);
            }

            _profilerStopwatch.Stop();
            _totalPlanMs += _profilerStopwatch.ElapsedMilliseconds;

            return ExecuteNextAction(unit, unitName, turnState, situation);
        }

        #endregion

        #region Helper Methods

        private bool IsRecoverableFailure(string reason)
        {
            var errorType = ExecutionErrorTypeExtensions.ParseFromReason(reason);
            return errorType.IsRecoverable();
        }

        #endregion

        #region LLM-as-Judge (Phase 3)

        private bool IsLLMJudgeEnabled(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            if (!(Main.Settings?.EnableLLMCombatAI ?? false)) return false;
            var settings = Main.Settings?.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);
            return settings?.EnableLLMJudge ?? false;
        }

        private AIRole GetEffectiveRole(BaseUnitEntity unit, Situation situation)
        {
            var configuredRole = situation.CharacterSettings?.Role ?? AIRole.Auto;
            if (configuredRole == AIRole.Auto)
                return Analysis.RoleDetector.DetectOptimalRole(unit);
            return configuredRole;
        }

        private ExecutionResult HandleLLMJudge(
            BaseUnitEntity unit, string unitId, string unitName,
            TurnState turnState, Situation situation)
        {
            if (turnState.Plan != null && !turnState.Plan.IsComplete)
            {
                if (turnState.Plan.NeedsReplan(situation))
                {
                    CaptureStrategicContextOnReplan(turnState);
                    turnState.Plan.Cancel("Replan - situation change (LLM Judge)");
                    Log.Engine.Info($"[LLM Judge] {unitName}: Replanning due to situation change");
                    turnState.Plan = _planner.CreatePlan(situation, turnState);
                    Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);
                    TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
                    CombatReportCollector.Instance.RecordPlan(turnState.Plan);

                    UI.LLMVisualOverlay.SetContext(unit, turnState.Plan, situation, _pendingWeights?.PriorityTarget ?? -1);
                }
                return ExecuteNextAction(unit, unitName, turnState, situation);
            }

            // ══════════════════════════════════════════════════
            // ══════════════════════════════════════════════════
            if (!_commanderStarted && !_scorerStarted && !_judgeStarted
                && !LLMCommander.IsCommanding
                && (Main.Settings?.EnableLLMCombatAI ?? false)
                && (Main.Settings?.EnableLLMCommander ?? true))
            {
                int currentRound = Kingmaker.Game.Instance?.TurnController?.CombatRound ?? 1;
                if (TeamBlackboard.Instance.NeedsCommanderUpdate(currentRound, situation))
                {
                    var allySituations = new System.Collections.Generic.List<Situation>(6);
                    allySituations.Add(situation);
                    var party = Kingmaker.Game.Instance?.Player?.PartyAndPets;
                    if (party != null)
                    {
                        foreach (var ally in party)
                        {
                            if (ally == null || ally == unit) continue;
                            if (!ally.IsInCombat || ally.LifeState?.IsConscious != true) continue;
                            var registeredSit = TeamBlackboard.Instance.GetUnitSituation(ally.UniqueId);
                            if (registeredSit != null)
                                allySituations.Add(registeredSit);
                        }
                    }

                    int enemyCount = situation.Enemies?.Count ?? 0;
                    if (enemyCount > 0 && allySituations.Count > 0)
                    {
                        _commanderStarted = true;
                        _commanderResult = null;
                        MachineSpirit.CoroutineRunner.Start(LLMCommander.Command(
                            allySituations, TeamBlackboard.Instance, enemyCount,
                            result => _commanderResult = result));

                        Log.Engine.Info($"[LLM Commander] {unitName}: Started team commander (round={currentRound}, allies={allySituations.Count})");
                        return ExecutionResult.Waiting("LLM Commander analyzing");
                    }
                    else
                    {
                        TeamBlackboard.Instance.SetCommanderDirective(new CommanderDirective(), currentRound, situation);
                    }
                }
            }

            if (_commanderStarted && LLMCommander.IsCommanding)
            {
                return ExecutionResult.Waiting("LLM Commander processing");
            }

            if (_commanderStarted && !LLMCommander.IsCommanding)
            {
                _commanderStarted = false;
                int currentRound = Kingmaker.Game.Instance?.TurnController?.CombatRound ?? 1;
                var directive = _commanderResult ?? new CommanderDirective();
                TeamBlackboard.Instance.SetCommanderDirective(directive, currentRound, situation);
                Log.Engine.Info($"[LLM Commander] {unitName}: {directive} ({LLMCommander.LastCommanderTimeMs}ms)");
            }

            // ══════════════════════════════════════════════════
            // ══════════════════════════════════════════════════
            if (!_scorerStarted && !_judgeStarted && !LLMJudge.IsJudging && !LLMScorer.IsScoring)
            {
                var scorerRole = GetEffectiveRole(unit, situation);
                int enemyCount = situation.Enemies?.Count ?? 0;

                if (LLMPreCompute.TryGetPreComputed(unit.UniqueId, out var preWeights))
                {
                    _scorerStarted = true;
                    _pendingWeights = preWeights;
                    Log.Engine.Info($"[LLM Scorer] {unitName}: Pre-computed hit ({preWeights})");
                }
                else
                {
                    var cacheHash = LLMScorerCache.ComputeHash(situation, scorerRole);
                    if (LLMScorerCache.TryGet(cacheHash, out var cachedWeights))
                    {
                        _scorerStarted = true;
                        _pendingWeights = cachedWeights;
                        Log.Engine.Info($"[LLM Scorer] {unitName}: Cache hit (hash={cacheHash}, {cachedWeights})");
                    }
                    else
                    {
                        _scorerStarted = true;
                        _pendingWeights = null;
                        _lastScorerCacheHash = cacheHash;

                        MachineSpirit.CoroutineRunner.Start(LLMScorer.Score(
                            situation, scorerRole.ToString(), enemyCount,
                            weights =>
                            {
                                _pendingWeights = weights;
                                if (weights != null)
                                    LLMScorerCache.Store(_lastScorerCacheHash, weights);
                            }));

                        Log.Engine.Info($"[LLM Scorer] {unitName}: Started scoring (enemies={enemyCount})");
                        UI.LLMCombatPanel.ShowAnalyzing(unitName, scorerRole.ToString());

                        return ExecutionResult.Waiting("LLM Scorer analyzing");
                    }
                }
            }

            // ══════════════════════════════════════════════════
            // ══════════════════════════════════════════════════
            if (LLMScorer.IsScoring)
            {
                return ExecutionResult.Waiting("LLM Scorer processing");
            }

            if (_pendingWeights == null && _scorerStarted && !LLMScorer.IsScoring)
            {
                _pendingWeights = LLMScorer.ConsumeResult();
            }

            // ══════════════════════════════════════════════════
            // ══════════════════════════════════════════════════
            if (!_judgeStarted && !LLMJudge.IsJudging)
            {
                float currentGameAP = CombatAPI.GetCurrentAP(unit);
                if (turnState.APAtLastPlanStart >= 0)
                {
                    bool apUnchanged = Math.Abs(currentGameAP - turnState.APAtLastPlanStart) < 0.01f;
                    bool noAttack = !turnState.HasAttackedThisTurn;
                    if (apUnchanged && noAttack)
                    {
                        turnState.StagnantPlanCount++;
                        if (turnState.StagnantPlanCount >= 3)
                        {
                            Log.Engine.Warn($"[LLM Judge] {unitName}: Ending turn — {turnState.StagnantPlanCount} stagnant plans");
                            return ExecutionResult.EndTurn("Stagnant AP - no progress");
                        }
                    }
                    else
                    {
                        turnState.StagnantPlanCount = 0;
                    }
                }
                turnState.APAtLastPlanStart = currentGameAP;

                var role = GetEffectiveRole(unit, situation);
                var weights = _pendingWeights ?? new ScorerWeights();
                Log.Engine.Info($"[LLM Scorer] {unitName}: Weights={weights} ({LLMScorer.LastScorerTimeMs}ms)");

                _pendingCandidates = CandidatePlanGenerator.Generate(
                    situation, turnState, _planner, role, weights);

                if (_pendingCandidates == null || _pendingCandidates.Count <= 1)
                {
                    if (_pendingCandidates != null && _pendingCandidates.Count == 1)
                    {
                        var single = _pendingCandidates[0];
                        turnState.Plan = single.Plan;
                        string singleStratLabel = single.Strategy != null
                            ? single.Strategy.Sequence.ToString()
                            : single.Plan?.Priority.ToString() ?? "Unknown";
                        Log.Engine.Info($"[LLM Judge] {unitName}: Single candidate — using directly ({singleStratLabel})");

                        string weightsTag = weights.IsDefault ? "Script" : "AI";
                        string singleNarration = !string.IsNullOrEmpty(weights?.Reasoning)
                            ? weights.Reasoning
                            : $"Only one viable strategy — direct execution of {singleStratLabel}.";
                        Log.Engine.Info($"[LLM Scorer] {unitName}: Narration: {singleNarration}");
                        UI.LLMCombatPanel.ShowResult(unitName, role.ToString(),
                            weightsTag, "Plan A",
                            single.Summary ?? singleStratLabel,
                            (float)LLMScorer.LastScorerTimeMs / 1000f,
                            singleNarration);

                        TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
                        CombatReportCollector.Instance.RecordPlan(turnState.Plan);
                        Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);

                        UI.LLMVisualOverlay.SetContext(unit, turnState.Plan, situation, weights?.PriorityTarget ?? -1);

                        if (Main.Settings.EnableTrainingDataCollection)
                            StoreTrainingContext(turnState, unit, situation, role.ToString(), weights, single.Summary ?? singleStratLabel);

                        TryUpdateBestCombatWeights(weights, single.Strategy);

                        _pendingCandidates = null;
                        return ExecuteNextAction(unit, unitName, turnState, situation);
                    }

                    Log.Engine.Info($"[LLM Judge] {unitName}: No candidates — falling back to normal planner");
                    _pendingCandidates = null;
                    return FallbackToNormalPlan(unit, unitId, unitName, turnState, situation);
                }

                _judgeResult = -1;
                _judgeConfidence = default;
                _judgeStarted = true;
                MachineSpirit.CoroutineRunner.Start(LLMJudge.JudgeWithConfidence(
                    _pendingCandidates, situation,
                    role.ToString(),
                    conf =>
                    {
                        _judgeConfidence = conf;
                        _judgeResult = conf.PreferredIndex;
                    }));

                Log.Engine.Info($"[LLM Judge] {unitName}: Started judging {_pendingCandidates.Count} candidates (confidence mode)");
                UI.LLMCombatPanel.ShowEvaluating(unitName, _pendingCandidates.Count);

                return ExecutionResult.Waiting("LLM Judge deciding");
            }

            if (LLMJudge.IsJudging)
            {
                return ExecutionResult.Waiting("LLM Judge processing");
            }

            _judgeStarted = false;
            int selected = _judgeResult >= 0 ? _judgeResult : 0;

            if (_pendingCandidates != null && selected < _pendingCandidates.Count)
            {
                // Fuzzy Confidence Blending — sweet spot 0.70~0.95:
                float dominantRatio = (_judgeConfidence.IsValid && _judgeConfidence.Ratios != null
                    && _judgeConfidence.Ratios.Length > _judgeConfidence.PreferredIndex)
                    ? _judgeConfidence.Ratios[_judgeConfidence.PreferredIndex]
                    : 1f;

                bool shouldBlend = _judgeConfidence.IsValid
                    && _judgeConfidence.Ratios != null
                    && _judgeConfidence.Ratios.Length >= 2
                    && _pendingCandidates.Count >= 2
                    && dominantRatio >= 0.70f
                    && dominantRatio < 0.95f
                    && _pendingWeights != null && !_pendingWeights.IsDefault;

                TurnPlan finalPlan;
                TurnStrategy finalStrategy;
                string finalSummary;
                string blendLabel;

                if (shouldBlend)
                {
                    float ratioA = _judgeConfidence.Ratios.Length > 0 ? _judgeConfidence.Ratios[0] : 0.5f;
                    float ratioB = _judgeConfidence.Ratios.Length > 1 ? _judgeConfidence.Ratios[1] : 0.5f;

                    // Plan A = LLM weights, Plan B = baseline (default weights)
                    var blendedWeights = ScorerWeights.Blend(_pendingWeights, new ScorerWeights(), ratioA, ratioB);

                    Log.Engine.Info($"[LLM Judge] {unitName}: Blending weights A:{ratioA:F2} B:{ratioB:F2} → {blendedWeights}");

                    var blendedCandidates = CandidatePlanGenerator.Generate(
                        situation, turnState, _planner,
                        GetEffectiveRole(unit, situation), blendedWeights, 1);

                    if (blendedCandidates != null && blendedCandidates.Count > 0)
                    {
                        var blended = blendedCandidates[0];
                        finalPlan = blended.Plan;
                        finalStrategy = blended.Strategy;
                        finalSummary = blended.Summary;
                        blendLabel = $"Blended A:{ratioA:F2},B:{ratioB:F2}";
                    }
                    else
                    {
                        var chosen = _pendingCandidates[selected];
                        finalPlan = chosen.Plan;
                        finalStrategy = chosen.Strategy;
                        finalSummary = chosen.Summary;
                        blendLabel = $"Plan {(char)('A' + selected)} (blend failed)";
                    }
                }
                else
                {
                    var chosen = _pendingCandidates[selected];
                    finalPlan = chosen.Plan;
                    finalStrategy = chosen.Strategy;
                    finalSummary = chosen.Summary;
                    blendLabel = $"Plan {(char)('A' + selected)}";
                }

                turnState.Plan = finalPlan;

                string strategyLabel = finalStrategy != null
                    ? finalStrategy.Sequence.ToString()
                    : finalPlan?.Priority.ToString() ?? "Unknown";
                Log.Engine.Info($"[LLM Judge] {unitName}: {blendLabel} " +
                    $"({strategyLabel}, scorer={LLMScorer.LastScorerTimeMs}ms, judge={LLMJudge.LastJudgeTimeMs}ms)");
                Log.Engine.Info($"[LLM Judge] {unitName}: {finalSummary}");

                {
                    var panelRole = GetEffectiveRole(unit, situation);
                    string archetypeTag = shouldBlend ? "AI Blended" : "AI";
                    float totalTimeSec = (LLMScorer.LastScorerTimeMs + LLMJudge.LastJudgeTimeMs) / 1000f;
                    UI.LLMCombatPanel.ShowResult(unitName, panelRole.ToString(),
                        archetypeTag, blendLabel, finalSummary, totalTimeSec,
                        _judgeConfidence.Narration);
                }

                _pendingCandidates = null;

                TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
                CombatReportCollector.Instance.RecordPlan(turnState.Plan);
                Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);

                UI.LLMVisualOverlay.SetContext(unit, turnState.Plan, situation, _pendingWeights?.PriorityTarget ?? -1);

                // Tactical Narrator
                Diagnostics.TacticalNarrator.Narrate(unit, turnState.Plan, situation, finalStrategy);

                // Machine Spirit feed
                if (CompanionAI_v3.MachineSpirit.MachineSpirit.IsActive)
                {
                    string summary = $"Plan (LLM Scorer+Judge): {turnState.Plan.Priority}, Actions: {turnState.Plan.RemainingActionCount}";
                    CompanionAI_v3.MachineSpirit.GameEventCollector.AddTurnPlanSummary(unitName, summary);
                }

                if (Main.Settings.EnableTrainingDataCollection)
                {
                    var trainRole = GetEffectiveRole(unit, situation);
                    StoreTrainingContext(turnState, unit, situation, trainRole.ToString(), _pendingWeights, finalSummary);
                }

                TryUpdateBestCombatWeights(_pendingWeights, finalStrategy);

                return ExecuteNextAction(unit, unitName, turnState, situation);
            }

            Log.Engine.Warn($"[LLM Judge] {unitName}: Invalid judge result ({_judgeResult}) — falling back to normal planner");
            _pendingCandidates = null;
            return FallbackToNormalPlan(unit, unitId, unitName, turnState, situation);
        }

        private ExecutionResult FallbackToNormalPlan(
            BaseUnitEntity unit, string unitId, string unitName,
            TurnState turnState, Situation situation)
        {
            _profilerStopwatch.Restart();

            turnState.Plan = _planner.CreatePlan(situation, turnState);
            Data.CompanionDialogue.AnnouncePlan(unit, turnState.Plan);
            TeamBlackboard.Instance.RegisterUnitPlan(unitId, turnState.Plan);
            CombatReportCollector.Instance.RecordPlan(turnState.Plan);

            var narratorStrategy = turnState.GetContext<TurnStrategy>(
                StrategicContextKeys.TurnStrategyKey, default(TurnStrategy));
            Diagnostics.TacticalNarrator.Narrate(unit, turnState.Plan, situation, narratorStrategy);

            if (CompanionAI_v3.MachineSpirit.MachineSpirit.IsActive)
            {
                string summary = $"Plan: {turnState.Plan.Priority}, Actions: {turnState.Plan.RemainingActionCount}";
                CompanionAI_v3.MachineSpirit.GameEventCollector.AddTurnPlanSummary(unitName, summary);
            }

            _profilerStopwatch.Stop();
            _totalPlanMs += _profilerStopwatch.ElapsedMilliseconds;

            return ExecuteNextAction(unit, unitName, turnState, situation);
        }

        private static void ResetLLMJudgeState()
        {
            _judgeStarted = false;
            _judgeResult = -1;
            _judgeConfidence = default;
            _pendingCandidates = null;
            LLMJudge.Reset();

            _scorerStarted = false;
            _pendingWeights = null;
            _lastScorerCacheHash = 0;
            LLMScorer.Reset();
            TargetScorer.ClearActiveTurnState();

            _commanderStarted = false;
            _commanderResult = null;
            LLMCommander.Reset();
        }

        private static void TryUpdateBestCombatWeights(ScorerWeights weights, TurnStrategy strategy)
        {
            if (weights == null || weights.IsDefault) return;

            float turnScore = 100f;
            if (strategy != null)
            {
                if (strategy.ExpectedKills > 0) turnScore += strategy.ExpectedKills * 40f;
                turnScore += strategy.ExpectedTotalDamage * 0.1f;
            }

            if (turnScore > _combatBestTurnScore)
            {
                _combatBestTurnScore = turnScore;
                _combatDominantWeights = weights;
                Log.Engine.Debug($"[TacticalMemory] Best-turn weights updated: score={turnScore:F0} {weights}");
            }
        }

        private static void StoreTrainingContext(
            TurnState turnState, Kingmaker.EntitySystem.Entities.BaseUnitEntity unit,
            Situation situation, string roleName, ScorerWeights weights, string planSummary)
        {
            if (turnState == null) return;

            try
            {
                string compactState = CompactBattlefieldEncoder.Encode(unit, situation, roleName);
                turnState.SetContext(StrategicContextKeys.TrainingCompactState, compactState);
                turnState.SetContext(StrategicContextKeys.TrainingRole, roleName);
                turnState.SetContext(StrategicContextKeys.TrainingPlanSummary, planSummary ?? "");
                if (weights != null)
                    turnState.SetContext("TrainingWeights", weights);
            }
            catch (System.Exception ex)
            {
                Log.Engine.Error(ex, $"[TrainingData] StoreTrainingContext failed");
            }
        }

        #endregion

        #region ProcessTurn Sub-Methods (v3.5.36)

        private ExecutionResult ValidateAndPrepare(BaseUnitEntity unit, string unitId, string unitName, out TurnState turnState)
        {
            turnState = null;

            if (IsGameTurnStart(unit))
            {
                _turnStates.Remove(unitId);
            }

            turnState = GetOrCreateTurnState(unit);

            float currentMP = CombatAPI.GetCurrentMP(unit);
            float gameAP = CombatAPI.GetCurrentAP(unit);

            // The end-of-turn cover move is the last thing a turn does: a new plan would walk back out of it
            if (turnState.EndTurnCoverChecked && !turnState.EndTurnCoverPending
                && (turnState.Plan == null || turnState.Plan.IsComplete))
            {
                Log.Engine.Info($"[Orchestrator] {unitName}: end-of-turn cover done - ending turn");
                return ExecutionResult.EndTurn("End-of-turn cover done");
            }

            if (gameAP <= 0 && turnState.ActionCount > 0)
            {
                var pendingAction = turnState.Plan?.PeekNextAction();
                if (pendingAction?.Type == ActionType.Move && currentMP > 0)
                {
                    Log.Engine.Info($"[Orchestrator] {unitName}: AP=0 but Move pending with MP={currentMP:F1} - continuing");
                }
                // A planned attack that is free right now (e.g. a free grenade) runs; the executor validates it
                else if (pendingAction?.Type == ActionType.Attack && pendingAction.Ability != null
                    && CombatAPI.GetAbilityAPCost(pendingAction.Ability) <= 0f)
                {
                    Log.Engine.Info($"[Orchestrator] {unitName}: AP=0 but free attack pending ({pendingAction.Ability.Name}) - continuing");
                }
                else if (CombatAPI.HasZeroAPAttack(unit) && CombatAPI.CanAnyZeroAPAttackReachEnemy(unit, currentMP))
                {
                    Log.Engine.Info($"[Orchestrator] {unitName}: AP=0 but 0 AP attacks reachable (MP={currentMP:F1}) - continuing");
                }
                else if (turnState.EndTurnCoverPending || TryRequestEndTurnCover(unit, unitName, turnState, currentMP))
                {
                    // The end-of-turn cover check is waiting for its analysis: keep the turn open until it plans
                }
                else
                {
                    Log.Engine.Info($"[Orchestrator] {unitName}: Game AP=0 with {turnState.ActionCount} actions done - ending turn");
                    return ExecutionResult.EndTurn("No AP remaining");
                }
            }

            if (turnState.HasReachedMaxActions)
            {
                Log.Engine.Warn($"[Orchestrator] {unitName}: Max actions reached ({TurnState.MaxActionsPerTurn})");
                return ExecutionResult.EndTurn("Max actions reached");
            }

            if (turnState.ConsecutiveFailures >= GameConstants.MAX_CONSECUTIVE_FAILURES)
            {
                float currentAPForReset = CombatAPI.GetCurrentAP(unit);
                if (currentAPForReset > 0 && turnState.FallbackReplanCount < GameConstants.MAX_FALLBACK_REPLANS)
                {
                    turnState.FallbackReplanCount++;
                    turnState.ConsecutiveFailures = 0;
                    turnState.Plan?.Cancel($"Consecutive failure reset #{turnState.FallbackReplanCount}");
                    Log.Engine.Info($"[Orchestrator] {unitName}: Consecutive failures reset - fallback replan #{turnState.FallbackReplanCount} (AP={currentAPForReset:F1})");
                }
                else
                {
                    Log.Engine.Warn($"[Orchestrator] {unitName}: Too many consecutive failures, no recovery left (FallbackReplans={turnState.FallbackReplanCount})");
                    return ExecutionResult.EndTurn("Too many failures");
                }
            }

            return null;
        }

        private ExecutionResult WaitForPendingCommands(BaseUnitEntity unit, string unitName, TurnState turnState)
        {
            if (!CombatAPI.IsReadyForNextAction(unit))
            {
                turnState.WaitCount++;
                if (turnState.WaitCount > GameConstants.COMMAND_WAIT_TIMEOUT_FRAMES)
                {
                    Log.Engine.Warn($"[Orchestrator] {unitName}: Wait timeout ({turnState.WaitCount} frames) - forcing end turn");
                    turnState.WaitCount = 0;
                    return ExecutionResult.EndTurn("Wait timeout");
                }
                Log.Engine.Debug($"[Orchestrator] {unitName}: Waiting for previous command to complete (wait={turnState.WaitCount})");
                return ExecutionResult.Waiting("Command in progress");
            }
            turnState.WaitCount = 0;
            return null;
        }

        private void NotifyRoundChangeIfNeeded()
        {
            var turnController = Kingmaker.Game.Instance?.TurnController;
            if (turnController != null)
            {
                int currentRound = turnController.CombatRound;
                if (_lastProcessedRound != currentRound)
                {
                    Log.Engine.Info($"[Orchestrator] Round changed: {_lastProcessedRound} → {currentRound}");

                    if (_lastProcessedRound == -1)
                    {
                        CombatReportCollector.Instance.OnCombatStart();

                        if (Main.Settings?.EnableTacticalMemory ?? true)
                        {
                            try
                            {
                                var enemies = GetCombatEnemiesForMemory();
                                if (enemies != null && enemies.Count > 0)
                                {
                                    var memories = TacticalMemory.Recall(enemies, 2);
                                    if (memories.Count > 0)
                                    {
                                        string memoryContext = TacticalMemory.FormatForPrompt(memories);
                                        TeamBlackboard.Instance.TacticalMemoryContext = memoryContext;
                                        Log.Engine.Info($"[TacticalMemory] Recalled {memories.Count} memories for this combat");
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                Log.Engine.Error(ex, $"[TacticalMemory] Recall failed");
                            }
                        }
                    }

                    TeamBlackboard.Instance.OnRoundStart(currentRound);
                    _lastProcessedRound = currentRound;
                }
            }
        }


        /// <summary>
        /// When a ranged character's turn is about to end with movement left, cancel the plan once so the next
        /// analysis plans the end-of-turn cover check (TurnPlanner → EndTurnCoverPlanner) from where it stands now.
        /// Melee characters are skipped here so they do not pay for an extra analysis.
        /// </summary>
        private bool TryRequestEndTurnCover(BaseUnitEntity unit, string unitName, TurnState turnState, float currentMP)
        {
            if (turnState.EndTurnCoverChecked || currentMP <= 0f) return false;
            if (!Planning.Planners.EndTurnCoverPlanner.IsRangedUnit(unit)) return false;

            turnState.EndTurnCoverChecked = true;
            turnState.EndTurnCoverPending = true;
            turnState.Plan?.Cancel("End-of-turn cover check");
            Log.Engine.Info($"[Orchestrator] {unitName}: turn ending with MP={currentMP:F1} - checking for cover");
            return true;
        }

        private ExecutionResult ExecuteNextAction(BaseUnitEntity unit, string unitName, TurnState turnState, Situation situation)
        {
            const int maxSkips = 3;
            int skipCount = 0;

        executeNextAction:
            var nextAction = turnState.Plan.GetNextAction();

            if (nextAction == null)
            {
                float remainingAP = CombatAPI.GetCurrentAP(unit);
                if (remainingAP > 0 && turnState.EmptyPlanEndCount == 0)
                {
                    turnState.EmptyPlanEndCount++;
                    turnState.Plan?.Cancel("Safety replan: AP remaining after plan complete");
                    Log.Engine.Warn($"[Orchestrator] {unitName}: Plan empty but AP={remainingAP:F1} remaining — safety replan #{turnState.EmptyPlanEndCount}");
                    return ExecutionResult.Continue();
                }

                if (TryRequestEndTurnCover(unit, unitName, turnState, CombatAPI.GetCurrentMP(unit)))
                    return ExecutionResult.Continue();

                if (remainingAP > 0)
                    Log.Engine.Warn($"[Orchestrator] {unitName}: EndTurn with AP={remainingAP:F1} remaining (safety replan exhausted)");
                else
                    Log.Engine.Info($"[Orchestrator] {unitName}: No more actions in plan");

                return ExecutionResult.EndTurn("Plan complete");
            }

            // A plan that ends the turn explicitly ("maintaining position" etc.) still gets the cover check first
            if (nextAction.Type == ActionType.EndTurn
                && TryRequestEndTurnCover(unit, unitName, turnState, CombatAPI.GetCurrentMP(unit)))
                return ExecutionResult.Continue();

            if (nextAction.Type == ActionType.Move && turnState.MovementBlockedThisTurn)
            {
                Log.Engine.Info($"[Orchestrator] {unitName}: Skipping Move — movement blocked this turn after repeated setup failures");
                if (++skipCount <= maxSkips) goto executeNextAction;
                return ExecutionResult.Continue();
            }

            _profilerStopwatch.Restart();

            Log.Engine.Info($"[Orchestrator] {unitName}: Executing {nextAction}");
            var result = _executor.Execute(nextAction, situation);

            _profilerStopwatch.Stop();
            _totalExecuteMs += _profilerStopwatch.ElapsedMilliseconds;
            _profilerTurnCount++;
            if (_profilerTurnCount % 10 == 0)
            {
                Log.Engine.Info($"[Profiler] Last {_profilerTurnCount} turns avg: " +
                    $"Analyze={_totalAnalyzeMs / _profilerTurnCount}ms, " +
                    $"Plan={_totalPlanMs / _profilerTurnCount}ms, " +
                    $"Execute={_totalExecuteMs / _profilerTurnCount}ms");
            }

            bool success = result.Type == ResultType.CastAbility || result.Type == ResultType.MoveTo
                || (nextAction.Type == ActionType.WeaponSwitch &&
                    (result.Type == ResultType.Waiting || result.Type == ResultType.Continue));
            turnState.RecordAction(nextAction, success);

            CombatReportCollector.Instance.RecordExecution(nextAction, result, success);

            TrackAbilityUsage(unit, nextAction, success);
            if (success && nextAction.Type == ActionType.Attack && nextAction.Ability != null)
                Diagnostics.DamageAccuracyTracker.Instance.BeginCast(unit, nextAction.Ability, nextAction.Target);

            if (result.Type == ResultType.Failure && nextAction.GroupTag != null)
            {
                if (nextAction.FailurePolicy == GroupFailurePolicy.SkipRemainingInGroup)
                {
                    turnState.Plan.FailGroup(nextAction.GroupTag);
                    Log.Engine.Info($"[Orchestrator] {unitName}: Group '{nextAction.GroupTag}' failed — remaining actions purged");
                }
            }

            if (success && nextAction.GroupTag != null)
            {
                CaptureStrategicContext(turnState, nextAction);
            }

            if (result.Type == ResultType.Failure)
            {
                ReleaseReservationsOnFailure(nextAction);

                return HandleExecutionFailure(unitName, turnState, result);
            }

            if (success && nextAction.ReplanAfter)
            {
                turnState.Plan?.Cancel($"Replan after {nextAction.Ability?.Name ?? nextAction.Type.ToString()}");
                Log.Engine.Info($"[Orchestrator] {unitName}: {nextAction.Ability?.Name} done - planning the rest of the turn from the new situation");
            }

            if (result.Type == ResultType.Continue && ++skipCount <= maxSkips)
            {
                goto executeNextAction;
            }

            return result;
        }

        private void TrackAbilityUsage(BaseUnitEntity unit, PlannedAction action, bool success)
        {
            if (action.Ability == null) return;

            if (success)
            {
                AbilityUsageTracker.MarkUsed(unit.UniqueId, action.Ability);

                // The mastiff stays on its Apprehend! target until that target goes down,
                // so the lock starts only once the command has actually been issued.
                if (FamiliarAbilities.IsApprehendAbility(action.Ability)
                    && action.Target?.Entity is BaseUnitEntity apprehendTarget)
                {
                    TeamBlackboard.Instance.SetMastiffApprehendTarget(unit.UniqueId, apprehendTarget.UniqueId);
                    Log.Engine.Info($"[Orchestrator] {unit.CharacterName}: mastiff locked on {apprehendTarget.CharacterName} until it goes down");
                }

                var targetEntity = action.Target?.Entity as BaseUnitEntity;
                if (targetEntity != null && action.Type != ActionType.Attack)
                {
                    AbilityUsageTracker.MarkUsedOnTarget(unit.UniqueId, action.Ability, targetEntity.UniqueId);
                }
            }
            else
            {
                AbilityUsageTracker.MarkFailed(unit.UniqueId, action.Ability);
            }
        }

        private void CaptureStrategicContext(TurnState turnState, PlannedAction action)
        {
            if (action.GroupTag.StartsWith(PlannedAction.GROUP_KILL_SEQUENCE))
            {
                string targetId = action.GroupTag.Substring(PlannedAction.GROUP_KILL_SEQUENCE.Length);
                turnState.SetContext(StrategicContextKeys.KillSequenceTargetId, targetId);
            }

            if (action.GroupTag.StartsWith(PlannedAction.GROUP_COMBO))
            {
                turnState.SetContext(StrategicContextKeys.ComboPrereqApplied, true);
                string abilityGuid = action.GroupTag.Substring(PlannedAction.GROUP_COMBO.Length);
                turnState.SetContext(StrategicContextKeys.ComboFollowUpGuid, abilityGuid);
                var targetEntity = action.Target?.Entity as BaseUnitEntity;
                if (targetEntity != null)
                    turnState.SetContext(StrategicContextKeys.ComboTargetId, targetEntity.UniqueId);
            }
        }

        private void CaptureStrategicContextOnReplan(TurnState turnState)
        {
            if (turnState?.ExecutedActions == null) return;

            foreach (var action in turnState.ExecutedActions)
            {
                if (action.WasSuccessful == true && action.Type == ActionType.Attack)
                {
                    turnState.SetContext(StrategicContextKeys.DeferredRetreat, true);
                    break;
                }
            }
        }

        private ExecutionResult HandleExecutionFailure(string unitName, TurnState turnState, ExecutionResult result)
        {
            var errorType = ExecutionErrorTypeExtensions.ParseFromReason(result.Reason);

            if (errorType.RequiresEndTurn())
            {
                Log.Engine.Info($"[Orchestrator] {unitName}: EndTurn-class failure ({errorType}: {result.Reason})");
                turnState.Plan?.Cancel("EndTurn failure");
                return ExecutionResult.EndTurn($"Execution failed: {result.Reason}");
            }

            if (errorType.IsRecoverable() && turnState.Plan?.RemainingActionCount > 0)
            {
                Log.Engine.Warn($"[Orchestrator] {unitName}: Recoverable failure ({errorType}: {result.Reason}) - skipping to next action");
                return ExecutionResult.Continue();
            }

            float currentAP = CombatAPI.GetCurrentAP(turnState.Unit);
            if (currentAP > 0 && turnState.FallbackReplanCount < GameConstants.MAX_FALLBACK_REPLANS)
            {
                turnState.FallbackReplanCount++;
                turnState.ConsecutiveFailures = 0;
                CaptureStrategicContextOnReplan(turnState);
                turnState.Plan?.Cancel($"Fallback replan #{turnState.FallbackReplanCount} ({errorType}: {result.Reason})");

                Log.Engine.Info($"[Orchestrator] {unitName}: Fallback replan #{turnState.FallbackReplanCount} triggered ({errorType}: {result.Reason}) - AP={currentAP:F1}");
                return ExecutionResult.Continue();
            }

            Log.Engine.Warn($"[Orchestrator] {unitName}: All recovery paths exhausted ({errorType}: {result.Reason}, FallbackReplans={turnState.FallbackReplanCount}) - ending turn");
            turnState.Plan?.Cancel("All recovery exhausted");
            return ExecutionResult.EndTurn($"Execution failed: {result.Reason}");
        }

        /// <summary>
        ///
        /// </summary>
        public bool NotifyMoveSetupFailed(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            if (!_turnStates.TryGetValue(unit.UniqueId, out var turnState) || turnState == null) return false;

            RollbackLastMoveRecord(turnState);

            turnState.MoveSetupFailCount++;
            turnState.Plan?.Cancel("Move setup failed (destination not reachable/standable)");

            if (turnState.MoveSetupFailCount >= GameConstants.MAX_MOVE_SETUP_FAILURES)
            {
                Log.Engine.Warn($"[Orchestrator] {unit.CharacterName}: Move setup failed {turnState.MoveSetupFailCount}x this turn " +
                    $"(hard cap {GameConstants.MAX_MOVE_SETUP_FAILURES}) — ending turn");
                return false;
            }

            if (turnState.MoveSetupFailCount >= GameConstants.MOVE_SETUP_FAILURES_BLOCK_MOVEMENT)
            {
                turnState.MovementBlockedThisTurn = true;
                Log.Engine.Warn($"[Orchestrator] {unit.CharacterName}: Move setup failed {turnState.MoveSetupFailCount}x — " +
                    "movement blocked for the rest of this turn, replanning without movement");
                return true;
            }

            Log.Engine.Warn($"[Orchestrator] {unit.CharacterName}: Move setup failed — cancelling plan for replan " +
                $"(setup failures={turnState.MoveSetupFailCount}/{GameConstants.MOVE_SETUP_FAILURES_BLOCK_MOVEMENT} before movement block)");
            return true;
        }

        /// <summary>
        /// The game rejected or interrupted a cast after it was issued (and recorded as done). Takes the record back and
        /// cancels the plan. True = keep the turn and replan; false = too many failures, let the turn end.
        /// </summary>
        public bool NotifyCastFailed(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            if (!_turnStates.TryGetValue(unit.UniqueId, out var turnState) || turnState == null) return false;

            var failed = turnState.ExecutedActions.LastOrDefault(a => a.Ability != null);
            if (failed != null)
            {
                failed.WasSuccessful = false;
                if (failed.Type == ActionType.Attack)
                    turnState.HasAttackedThisTurn = turnState.ExecutedActions.Any(a =>
                        a.Type == ActionType.Attack && a.WasSuccessful == true);
                if (FamiliarAbilities.IsApprehendAbility(failed.Ability))
                    TeamBlackboard.Instance.ClearMastiffApprehendTarget(unit.UniqueId);
            }

            turnState.CastFailCount++;
            turnState.Plan?.Cancel("Cast failed");
            bool retry = turnState.CastFailCount < GameConstants.MAX_CAST_FAILURES;
            Log.Engine.Warn($"[Orchestrator] {unit.CharacterName}: {failed?.Ability?.Name ?? "cast"} did not complete " +
                $"({turnState.CastFailCount}/{GameConstants.MAX_CAST_FAILURES}) - {(retry ? "replanning" : "ending turn")}");
            return retry;
        }

        /// <summary>
        /// An extra turn (Bring It Down!, Finest Hour! ...) ended. The game sends no regular turn-end event for it, and
        /// another extra turn in the same round must not inherit this one's used abilities or failure counters.
        /// The interrupted unit's turn goes on, so the extended AI timeout stays.
        /// </summary>
        public void OnInterruptTurnEnd(BaseUnitEntity unit)
        {
            if (unit != null && _turnStates.Remove(unit.UniqueId))
                Log.Engine.Info($"[Orchestrator] Extra turn ended for {unit.CharacterName}");
        }

        private static void RollbackLastMoveRecord(TurnState turnState)
        {
            PlannedAction failedMove = null;
            for (int i = turnState.ExecutedActions.Count - 1; i >= 0; i--)
            {
                if (turnState.ExecutedActions[i].Type != ActionType.Move) continue;
                failedMove = turnState.ExecutedActions[i];
                break;
            }
            if (failedMove == null) return;

            failedMove.WasSuccessful = false;

            if (failedMove.IsEvacuationMove)
                turnState.HasEvacuatedThisTurn = false;

            bool anyOtherSuccessfulMove = turnState.ExecutedActions.Any(a =>
                !ReferenceEquals(a, failedMove) && a.Type == ActionType.Move && a.WasSuccessful == true);
            if (!anyOtherSuccessfulMove)
                turnState.HasMovedThisTurn = false;
            if (turnState.MoveCount > 0)
                turnState.MoveCount--;
        }

        private void ReleaseReservationsOnFailure(PlannedAction action)
        {
            if (action == null) return;

            if (action.Type == ActionType.Heal)
            {
                var healTarget = action.Target?.Entity as BaseUnitEntity;
                if (healTarget != null)
                    TeamBlackboard.Instance.ReleaseHeal(healTarget);
            }
            else if (action.ReservedTarget != null)
            {
                TeamBlackboard.Instance.ReleaseTaunt(action.ReservedTarget);
            }
        }

        #endregion

        #region Turn State Management

        private TurnState GetOrCreateTurnState(BaseUnitEntity unit)
        {
            string unitId = unit.UniqueId;

            if (_turnStates.TryGetValue(unitId, out var state))
            {
                if (IsNewTurn(state, unit))
                {
                    float currentAP = CombatAPI.GetCurrentAP(unit);
                    float currentMP = CombatAPI.GetCurrentMP(unit);

                    state = new TurnState(unit, currentAP, currentMP);
                    _turnStates[unitId] = state;

                    Log.Engine.Info($"[Orchestrator] New turn state for {unit.CharacterName}: AP={currentAP:F1}, MP={currentMP:F1}");
                }
                else
                {
                    float gameAP = CombatAPI.GetCurrentAP(unit);
                    Log.Engine.Debug($"[Orchestrator] Continuing turn for {unit.CharacterName}: AP={gameAP:F1} (game)");
                }
            }
            else
            {
                float currentAP = CombatAPI.GetCurrentAP(unit);
                float currentMP = CombatAPI.GetCurrentMP(unit);

                state = new TurnState(unit, currentAP, currentMP);
                _turnStates[unitId] = state;

                Log.Engine.Info($"[Orchestrator] New turn state for {unit.CharacterName}: AP={currentAP:F1}, MP={currentMP:F1}");
            }

            _currentUnitId = unitId;
            return state;
        }

        private bool IsNewTurn(TurnState state, BaseUnitEntity unit)
        {
            var turnController = Kingmaker.Game.Instance?.TurnController;
            if (turnController == null)
            {
                int framesSince = UnityEngine.Time.frameCount - state.TurnStartFrame;
                return framesSince > 600;
            }

            var currentTurnUnit = turnController.CurrentUnit as BaseUnitEntity;
            if (currentTurnUnit == null || currentTurnUnit.UniqueId != unit.UniqueId)
            {
                Log.Engine.Debug($"[Orchestrator] CurrentTurnUnit mismatch: {currentTurnUnit?.CharacterName ?? "null"} vs {unit.CharacterName}");
                return true;
            }

            int currentRound = turnController.CombatRound;
            if (state.CombatRound > 0 && state.CombatRound != currentRound)
            {
                Log.Engine.Debug($"[Orchestrator] Combat round changed: {state.CombatRound} → {currentRound}");
                return true;
            }

            return false;
        }

        private bool IsGameTurnStart(BaseUnitEntity unit)
        {
            var turnController = Kingmaker.Game.Instance?.TurnController;
            if (turnController == null) return false;

            var currentTurnUnit = turnController.CurrentUnit as BaseUnitEntity;
            if (currentTurnUnit == null || currentTurnUnit.UniqueId != unit.UniqueId)
            {
                return false;
            }

            if (!_turnStates.TryGetValue(unit.UniqueId, out var state))
            {
                return true;
            }

            int currentRound = turnController.CombatRound;
            if (state.CombatRound > 0 && state.CombatRound != currentRound)
            {
                return true;
            }

            return false;
        }

        public void OnTurnStart(BaseUnitEntity unit)
        {
            if (unit == null) return;

            string unitId = unit.UniqueId;

            _turnStates.Remove(unitId);

            AbilityUsageTracker.ClearForUnit(unitId);
            Data.CompanionDialogue.ClearForUnit(unitId);

            ResetLLMJudgeState();

            _executor.ClearSnapshots();

            CombatCache.ClearAll();
            CompanionAI_v3.GameInterface.MovementAPI.ClearEvaluationCache();

            MovementAPI.ClearApproachPathCache();

            MovementAPI.InvalidateAiPathCache();

            try
            {
                var allUnits = Game.Instance?.TurnController?.AllUnits?
                    .OfType<BaseUnitEntity>()
                    .Where(u => u != null && u.IsInCombat)
                    .ToList();
                if (allUnits != null && allUnits.Count > 0)
                {
                    Analysis.BattlefieldGrid.Instance.ExpandIfNeeded(allUnits);
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[Orchestrator] BattlefieldGrid expand check failed");
            }

            try
            {
                float currentTimeout = AiBrainController.SecondsAiTimeout;
                if (currentTimeout < 300f)
                {
                    _originalAiTimeout = currentTimeout;
                    AiBrainController.SecondsAiTimeout = 300f;
                    Log.Engine.Debug($"[Orchestrator] AI timeout extended: {currentTimeout}s → 300s");
                }
            }
            catch (Exception ex) { Log.Engine.Error(ex, $"[Orchestrator] AI timeout extend failed"); }

            Log.Engine.Info($"[Orchestrator] Turn started for {unit.CharacterName} (via event)");
        }

        public void OnTurnEnd(BaseUnitEntity unit)
        {
            if (unit == null) return;

            string unitId = unit.UniqueId;
            if (_turnStates.TryGetValue(unitId, out var state))
            {
                if (state.ActionCount > 0)
                {
                    TeamBlackboard.Instance.RecordUnitActed(unit);
                }

                Log.Engine.Info($"[Orchestrator] Turn ended for {unit.CharacterName}: {state}");

                CombatReportCollector.Instance.OnTurnEnd(
                    CombatAPI.GetCurrentAP(unit), CombatAPI.GetCurrentMP(unit));

                if (Main.Settings.EnableTrainingDataCollection)
                {
                    var trainingCompact = state.GetContext<string>(StrategicContextKeys.TrainingCompactState);
                    if (trainingCompact != null)
                    {
                        var trainingRole = state.GetContext<string>(StrategicContextKeys.TrainingRole, "Unknown");
                        var trainingWeights = state.GetContext<ScorerWeights>("TrainingWeights");
                        var trainingSummary = state.GetContext<string>(StrategicContextKeys.TrainingPlanSummary, "");
                        TrainingDataCollector.RecordTurn(
                            unit.CharacterName, trainingRole, trainingCompact,
                            trainingWeights, trainingSummary, state);
                    }
                }

                _turnStates.Remove(unitId);
            }

            RestoreAiTimeout();
        }

        public void OnCombatEnd()
        {
            Log.Engine.Info("[Orchestrator] Combat ended - clearing all turn states");

            try
            {
                if ((Main.Settings?.EnableTacticalMemory ?? true)
                    && _combatDominantWeights != null && !_combatDominantWeights.IsDefault)
                {
                    var enemies = GetCombatEnemiesForMemory();
                    if (enemies != null && enemies.Count > 0)
                    {
                        float finalTeamHP = TeamBlackboard.Instance.AverageAllyHP;
                        int rounds = _lastProcessedRound > 0 ? _lastProcessedRound : 1;

                        bool isVictory = true;
                        int livingEnemies = 0;
                        for (int i = 0; i < enemies.Count; i++)
                        {
                            if (enemies[i] != null && !enemies[i].LifeState.IsDead)
                                livingEnemies++;
                        }
                        if (livingEnemies > 0 && finalTeamHP < 10f)
                            isVictory = false;

                        TacticalMemory.RecordCombatEnd(enemies, _combatDominantWeights, isVictory, rounds, finalTeamHP);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[TacticalMemory] Record failed");
            }
            _combatDominantWeights = null;
            _combatBestTurnScore = 0f;

            CombatReportCollector.Instance.OnCombatEnd();
            _turnStates.Clear();
            _currentUnitId = null;
            _lastProcessedRound = -1;
            Planning.TurnPlanner.ClearDetectedRolesCache();

            TeamBlackboard.Instance.Clear();

            AllyStateCache.Clear();

            Data.CompanionDialogue.ClearAll();

            ResetLLMJudgeState();

            LLMScorerCache.Clear();
            LLMPreCompute.Clear();

            TrainingDataCollector.FlushToFile();

            GameInterface.FamiliarAPI.ClearRangeCache();

            GameInterface.CustomBehaviourTreePatch.ClearTreeCache();

            Planning.LLM.LLMDiagnostics.ResetCombatState();

            _analyzer.ClearPool();

            RestoreAiTimeout();

            ClearAllShipForceAI();
        }

        #endregion

        private static System.Collections.Generic.List<BaseUnitEntity> GetCombatEnemiesForMemory()
        {
            var party = Game.Instance?.Player?.PartyAndPets;
            if (party == null) return null;

            foreach (var unit in party)
            {
                if (unit == null) continue;
                var sit = TeamBlackboard.Instance.GetUnitSituation(unit.UniqueId);
                if (sit?.Enemies != null && sit.Enemies.Count > 0)
                    return sit.Enemies;
            }
            return null;
        }

        #region Utility

        public bool ShouldControl(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            if (!Main.Enabled) return false;

            if (!unit.IsPlayerFaction) return false;

            if (unit.IsMainCharacter)
            {
                var globalSettings = Settings.ModSettings.Instance;
                if (globalSettings == null || !globalSettings.ControlMainCharacter)
                {
                    return false;
                }
            }

            if (unit is StarshipEntity)
            {
                return false;
            }

            var settings = Settings.ModSettings.Instance;
            if (settings != null)
            {
                var charSettings = settings.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);
                if (charSettings != null && !charSettings.EnableCustomAI)
                {
                    if (settings.EnableAlliedNPCAI && IsGuestAlly(unit))
                    {
                        charSettings.EnableCustomAI = true;
                        charSettings.Role = AIRole.DPS;
                        charSettings.RangePreference = RangePreference.Adaptive;
                        Log.Engine.Info($"[Orchestrator] {unit.CharacterName}: Guest ally auto-enabled (DPS/Adaptive)");
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsGuestAlly(BaseUnitEntity unit)
        {
            if (unit.IsMainCharacter) return false;
            if (FamiliarAPI.IsFamiliar(unit)) return false;

            try
            {
                if (unit.CombatState?.IsInCombat != true) return false;

                if (unit.IsExtra) return false;

                if (unit.IsPet) return false;

                var party = Game.Instance?.Player?.PartyAndPets;
                return party != null && !party.Contains(unit);
            }
            catch { return false; }
        }

        public static bool IsShipAIDelegated(BaseUnitEntity unit)
        {
            if (unit == null || !(unit is StarshipEntity)) return false;
            if (!Main.Enabled) return false;
            if (!unit.IsPlayerFaction) return false;
            var settings = Settings.ModSettings.Instance;
            return settings != null && settings.EnableShipCombatAI;
        }

        #region Ship AI ForceAIControl

        private static readonly HashSet<string> _forceAIShips = new HashSet<string>();

        public static void ApplyShipForceAI(BaseUnitEntity unit)
        {
            if (!(unit is StarshipEntity)) return;
            if (_forceAIShips.Contains(unit.UniqueId)) return;

            try
            {
                var feature = unit.GetMechanicFeature(MechanicsFeatureType.ForceAIControl);
                feature.Retain();
                _forceAIShips.Add(unit.UniqueId);
                Log.Engine.Info($"[Orchestrator] {unit.CharacterName}: ForceAIControl applied — game native AI will control ship");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[Orchestrator] Failed to apply ForceAIControl: {ex.Message}");
            }
        }

        public static void RemoveShipForceAI(BaseUnitEntity unit)
        {
            if (!(unit is StarshipEntity)) return;
            if (!_forceAIShips.Remove(unit.UniqueId)) return;

            try
            {
                var feature = unit.GetMechanicFeature(MechanicsFeatureType.ForceAIControl);
                feature.Release();
                Log.Engine.Debug($"[Orchestrator] {unit.CharacterName}: ForceAIControl released");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[Orchestrator] Failed to release ForceAIControl: {ex.Message}");
            }
        }

        public static void ClearAllShipForceAI()
        {
            if (_forceAIShips.Count == 0) return;

            try
            {
                var allUnits = Game.Instance?.TurnController?.AllUnits;
                if (allUnits != null)
                {
                    foreach (var entity in allUnits)
                    {
                        var unit = entity as BaseUnitEntity;
                        if (unit is StarshipEntity && _forceAIShips.Contains(unit.UniqueId))
                        {
                            var feature = unit.GetMechanicFeature(MechanicsFeatureType.ForceAIControl);
                            if (feature.Value)
                                feature.Release();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[Orchestrator] ClearAllShipForceAI error: {ex.Message}");
            }

            _forceAIShips.Clear();
            Log.Engine.Debug("[Orchestrator] All ship ForceAIControl cleared");
        }

        #endregion

        private void RestoreAiTimeout()
        {
            if (_originalAiTimeout > 0)
            {
                try
                {
                    AiBrainController.SecondsAiTimeout = _originalAiTimeout;
                    Log.Engine.Debug($"[Orchestrator] AI timeout restored to {_originalAiTimeout}s");
                    _originalAiTimeout = -1f;
                }
                catch (Exception ex) { Log.Engine.Error(ex, $"[Orchestrator] AI timeout restore failed"); }
            }
        }

        public TurnState GetCurrentTurnState()
        {
            if (_currentUnitId != null && _turnStates.TryGetValue(_currentUnitId, out var state))
            {
                return state;
            }
            return null;
        }

        #endregion


    }
}
