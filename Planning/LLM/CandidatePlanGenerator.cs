using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Settings;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public class CandidatePlan
    {
        public TurnPlan Plan;

        public TurnStrategy Strategy;

        public float UtilityScore;

        public string Summary;

        public BaseUnitEntity FocusTarget;

        public string ArchetypeTag;
    }

    public enum TacticalArchetype
    {
        Aggressive,

        AoEClear,

        DebuffSetup,

        Support,

        Defensive,


        AltTarget,

        Finisher,

        BuffStack,

        TeamEnabler,

        ZoneControl,

        OverwatchSetup,

        ProtectAlly,

        Flanking,

        RetreatHeal
    }

    public static class CandidatePlanGenerator
    {
        public static List<CandidatePlan> Generate(
            Situation situation, TurnState turnState,
            TurnPlanner planner, AIRole role,
            ScorerWeights llmWeights = null,
            int maxCandidates = 2)
        {
            var candidates = new List<CandidatePlan>(maxCandidates);

            if (situation?.Unit == null || situation.Enemies == null || situation.Enemies.Count == 0)
            {
                Log.Planning.Info("[CandidatePlanGenerator] No unit or enemies — returning empty");
                return candidates;
            }

            var originalBestTarget = situation.BestTarget;

            Log.Planning.Info($"[CandidatePlanGenerator] Generating candidates for {situation.Unit.CharacterName}" +
                $" (BestTarget={originalBestTarget?.CharacterName ?? "none"}, " +
                $"HP={situation.HPPercent:F0}%, weights={llmWeights?.ToString() ?? "none"})");

            try
            {
                // ══════════════════════════════════════════════════
                // ══════════════════════════════════════════════════
                if (llmWeights != null && !llmWeights.IsDefault)
                {
                    var llmState = CreateFreshTurnState(turnState, situation);
                    llmState.SetContext(StrategicContextKeys.LLM_ScorerWeights, llmWeights);

                    if (llmWeights.PriorityTarget >= 0 && llmWeights.PriorityTarget < situation.Enemies.Count)
                    {
                        var priorityEnemy = situation.Enemies[llmWeights.PriorityTarget];
                        if (priorityEnemy != null)
                        {
                            situation.BestTarget = priorityEnemy;
                        }
                    }

                    if (llmWeights.DefensiveStance)
                    {
                        llmState.SetContext(StrategicContextKeys.LLM_DefensiveMode, true);
                        llmState.SetContext(StrategicContextKeys.TacticalObjective, "Retreat");
                    }

                    TargetScorer.SetActiveTurnState(llmState);
                    TurnPlan llmPlan;
                    try
                    {
                        llmPlan = planner.CreatePlan(situation, llmState);
                    }
                    catch (System.Exception ex)
                    {
                        Log.Planning.Info($"[CandidatePlanGenerator] LLM weights plan failed: {ex.Message}");
                        llmPlan = null;
                    }
                    TargetScorer.ClearActiveTurnState();

                    situation.BestTarget = originalBestTarget;

                    if (llmPlan != null)
                    {
                        var llmStrategy = llmState.GetContext<TurnStrategy>(StrategicContextKeys.TurnStrategyKey, null);
                        float utilityScore = 100f;
                        if (llmStrategy != null)
                        {
                            if (llmStrategy.ExpectedKills > 0) utilityScore += llmStrategy.ExpectedKills * 40f;
                            utilityScore += llmStrategy.ExpectedTotalDamage * 0.1f;
                        }

                        var llmFocusTarget = (llmWeights.PriorityTarget >= 0 && llmWeights.PriorityTarget < situation.Enemies.Count)
                            ? situation.Enemies[llmWeights.PriorityTarget]
                            : originalBestTarget;
                        situation.BestTarget = llmFocusTarget;

                        candidates.Add(new CandidatePlan
                        {
                            Plan = llmPlan,
                            Strategy = llmStrategy,
                            UtilityScore = utilityScore,
                            Summary = PlanSummarizer.Summarize(llmPlan, llmStrategy, situation),
                            FocusTarget = llmFocusTarget,
                            ArchetypeTag = "LLM Weights"
                        });

                        situation.BestTarget = originalBestTarget;
                    }
                }

                // ══════════════════════════════════════════════════
                // ══════════════════════════════════════════════════
                var baseState = CreateFreshTurnState(turnState, situation);
                TurnPlan basePlan;
                try
                {
                    basePlan = planner.CreatePlan(situation, baseState);
                }
                catch (System.Exception ex)
                {
                    Log.Planning.Info($"[CandidatePlanGenerator] Baseline plan failed: {ex.Message}");
                    basePlan = null;
                }

                if (basePlan != null)
                {
                    var baseStrategy = baseState.GetContext<TurnStrategy>(StrategicContextKeys.TurnStrategyKey, null);
                    float baseUtility = 100f;
                    if (baseStrategy != null)
                    {
                        if (baseStrategy.ExpectedKills > 0) baseUtility += baseStrategy.ExpectedKills * 40f;
                        baseUtility += baseStrategy.ExpectedTotalDamage * 0.1f;
                    }

                    candidates.Add(new CandidatePlan
                    {
                        Plan = basePlan,
                        Strategy = baseStrategy,
                        UtilityScore = baseUtility,
                        Summary = PlanSummarizer.Summarize(basePlan, baseStrategy, situation),
                        FocusTarget = originalBestTarget,
                        ArchetypeTag = "Baseline"
                    });
                }
            }
            finally
            {
                situation.BestTarget = originalBestTarget;
                TargetScorer.ClearActiveTurnState();
            }

            Log.Planning.Info($"[CandidatePlanGenerator] Generated {candidates.Count} candidates: " +
                string.Join(", ", GetCandidateTags(candidates)));
            return candidates;
        }

        // ═══════════════════════════════════════════════════════════
        // Helper Methods
        // ═══════════════════════════════════════════════════════════

        private static TurnState CreateFreshTurnState(TurnState original, Situation situation)
        {
            float currentAP = CombatAPI.GetCurrentAP(situation.Unit);
            float currentMP = CombatAPI.GetCurrentMP(situation.Unit);
            var freshState = new TurnState(situation.Unit, currentAP, currentMP);
            CopyTurnStateFlags(original, freshState);
            return freshState;
        }

        private static void CopyTurnStateFlags(TurnState source, TurnState dest)
        {
            dest.HasMovedThisTurn = source.HasMovedThisTurn;
            dest.HasAttackedThisTurn = source.HasAttackedThisTurn;
            dest.HasBuffedThisTurn = source.HasBuffedThisTurn;
            dest.HasReloadedThisTurn = source.HasReloadedThisTurn;
            dest.HasHealedThisTurn = source.HasHealedThisTurn;
            dest.HasPerformedFirstAction = source.HasPerformedFirstAction;
            dest.MoveCount = source.MoveCount;
            dest.WeaponSwitchCount = source.WeaponSwitchCount;
            dest.LastAttackCategory = source.LastAttackCategory;
        }

        private static string[] GetCandidateTags(List<CandidatePlan> candidates)
        {
            var tags = new string[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
                tags[i] = candidates[i].ArchetypeTag ?? "?";
            return tags;
        }
    }
}
