// Planning/LLM/LLMPreCompute.cs
using System;
using System.Collections;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    ///
    /// </summary>
    public static class LLMPreCompute
    {
        private static readonly Dictionary<string, ScorerWeights> _preComputed
            = new Dictionary<string, ScorerWeights>();

        private static bool _isPreComputing;

        public static bool IsPreComputing => _isPreComputing;

        public static int PreComputedCount => _preComputed.Count;

        public static void TryStartPreCompute()
        {
            if (_isPreComputing) return;

            if (LLMScorer.IsScoring) return;

            if (!(Main.Settings?.EnableLLMCombatAI ?? false)) return;

            var party = Game.Instance?.Player?.PartyAndPets;
            if (party == null) return;

            foreach (var unit in party)
            {
                if (unit == null) continue;
                if (!unit.IsInCombat) continue;
                if (unit.LifeState?.IsConscious != true) continue;

                var charSettings = Main.Settings?.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);
                if (charSettings == null || !charSettings.EnableLLMJudge) continue;

                if (_preComputed.ContainsKey(unit.UniqueId)) continue;

                _isPreComputing = true;

                var configuredRole = charSettings.Role;
                if (configuredRole == AIRole.Auto)
                    configuredRole = Analysis.RoleDetector.DetectOptimalRole(unit);

                Situation situation = null;
                try
                {
                    var analyzer = new SituationAnalyzer();
                    situation = analyzer.Analyze(unit, null);
                }
                catch (Exception ex)
                {
                    Log.Planning.Error(ex, $"[LLMPreCompute] Situation analysis failed for {unit.CharacterName}");
                    _isPreComputing = false;
                    return;
                }

                if (situation == null)
                {
                    _isPreComputing = false;
                    return;
                }

                string unitId = unit.UniqueId;
                string unitName = unit.CharacterName;
                int enemyCount = situation.Enemies?.Count ?? 0;

                var hash = LLMScorerCache.ComputeHash(situation, configuredRole);
                if (LLMScorerCache.TryGet(hash, out var cachedWeights))
                {
                    _preComputed[unitId] = cachedWeights;
                    _isPreComputing = false;
                    Log.Planning.Debug($"[LLMPreCompute] {unitName}: Cache hit during pre-compute (hash={hash})");
                    continue;
                }

                Log.Planning.Debug($"[LLMPreCompute] Starting pre-compute for {unitName} ({configuredRole}, enemies={enemyCount})");

                MachineSpirit.CoroutineRunner.Start(PreComputeCoroutine(
                    situation, configuredRole.ToString(), enemyCount, unitId, unitName, hash));
                return;
            }
        }

        private static IEnumerator PreComputeCoroutine(
            Situation situation, string roleName, int enemyCount,
            string unitId, string unitName, long cacheHash)
        {
            ScorerWeights result = null;

            yield return LLMScorer.Score(
                situation, roleName, enemyCount,
                w => result = w);

            if (result != null)
            {
                _preComputed[unitId] = result;
                LLMScorerCache.Store(cacheHash, result);
                Log.Planning.Debug($"[LLMPreCompute] {unitName}: Pre-compute done ({result})");
            }
            else
            {
                Log.Planning.Debug($"[LLMPreCompute] {unitName}: Pre-compute returned null");
            }

            _isPreComputing = false;

            TryStartPreCompute();
        }

        public static bool TryGetPreComputed(string unitId, out ScorerWeights weights)
        {
            if (_preComputed.TryGetValue(unitId, out weights))
            {
                _preComputed.Remove(unitId);
                return true;
            }
            weights = null;
            return false;
        }

        public static void Clear()
        {
            _preComputed.Clear();
            _isPreComputing = false;
        }
    }
}
