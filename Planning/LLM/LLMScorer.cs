// Planning/LLM/LLMScorer.cs
using System;
using System.Collections;
using System.Text;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public static class LLMScorer
    {
        private static bool _isScoring;
        private static ScorerWeights _pendingWeights;

        private static float _scoringStartTime;
        private const float WATCHDOG_GRACE_SECONDS = 5f;

        public static bool IsScoring => _isScoring;

        public static bool HasResult => !_isScoring && _pendingWeights != null;

        public static long LastScorerTimeMs { get; private set; }

        private const int SCORER_TIMEOUT_SECONDS = 30;

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static readonly StringBuilder _sbSystem = new StringBuilder(256);

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static string _cachedSystemRole;
        private static string _cachedSystemMsg;

        public static void Reset()
        {
            _isScoring = false;
            _pendingWeights = null;
            _scoringStartTime = 0f;
        }

        private static void TickWatchdog()
        {
            if (!_isScoring) return;
            float elapsed = UnityEngine.Time.realtimeSinceStartup - _scoringStartTime;
            float threshold = SCORER_TIMEOUT_SECONDS + WATCHDOG_GRACE_SECONDS;
            if (elapsed > threshold)
            {
                Log.Planning.Info($"[LLMScorer] Watchdog: stale _isScoring latch ({elapsed:F1}s > {threshold:F1}s) — force reset");
                _isScoring = false;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // Public API
        // ═══════════════════════════════════════════════════════════

        public static IEnumerator Score(
            Situation situation,
            string roleName,
            int enemyCount,
            Action<ScorerWeights> onResult)
        {
            TickWatchdog();
            if (_isScoring)
            {
                Log.Planning.Info("[LLMScorer] Already scoring -- fallback to defaults");
                onResult?.Invoke(new ScorerWeights());
                yield break;
            }

            if (situation == null || situation.Unit == null)
            {
                onResult?.Invoke(new ScorerWeights());
                yield break;
            }

            if (enemyCount == 0)
            {
                onResult?.Invoke(new ScorerWeights());
                yield break;
            }

            _scoringStartTime = UnityEngine.Time.realtimeSinceStartup;
            _isScoring = true;
            _pendingWeights = null;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                string systemMsg, userMsg;
                int[] displayMap = null;
                try
                {
                    systemMsg = BuildSystemMessage(roleName);
                    string encoded = CompactBattlefieldEncoder.Encode(situation.Unit, situation, roleName);
                    displayMap = CompactBattlefieldEncoder.GetDisplayToOriginalMap();

                    var directive = Core.TeamBlackboard.Instance?.CommanderDirective;
                    if (directive != null && !string.IsNullOrEmpty(directive.Narration))
                    {
                        userMsg = "TEAM BRIEF: " + directive.Narration.Trim() + "\n\n" + encoded;
                    }
                    else
                    {
                        userMsg = encoded;
                    }
                }
                catch (Exception msgEx)
                {
                    Log.Planning.Warn($"[LLMScorer] Message build failed: {msgEx.Message} -- fallback to defaults");
                    _isScoring = false;
                    onResult?.Invoke(new ScorerWeights());
                    yield break;
                }

                string model = LLMHttpClient.ResolveModel();

                var requestBody = LLMHttpClient.BuildChatRequest(
                    model: model,
                    systemMsg: systemMsg,
                    userMsg: userMsg,
                    numPredict: 120,
                    temperature: 0f,
                    think: false,
                    keepAlive: -1,
                    format: LLMSchemas.ScorerWeights(enemyCount));

                string baseUrl = Main.Settings?.MachineSpirit?.ApiUrl;
                string normalizedUrl = LLMHttpClient.NormalizeBaseUrl(baseUrl);

                int userChars = userMsg?.Length ?? 0;
                Log.Planning.Debug($"[LLMScorer] -> {normalizedUrl}/api/chat, model={model}, enemies={enemyCount}, userMsg={userChars}ch (~{userChars / 4}tok)");

                LLMHttpClient.Response response = default(LLMHttpClient.Response);
                yield return LLMHttpClient.PostChatAsync(
                    baseUrl,
                    requestBody,
                    SCORER_TIMEOUT_SECONDS,
                    r => response = r);

                ScorerWeights weights = new ScorerWeights();

                if (response.Success && !string.IsNullOrEmpty(response.RawJson))
                {
                    LLMDiagnostics.RecordCombatSuccess();
                    string responseText = response.RawJson;
                    Log.Planning.Debug($"[LLMScorer] Raw response ({responseText.Length} chars): {Truncate(responseText, 300)}");
                    string content = LLMHttpClient.ExtractContent(responseText);
                    weights = ScorerWeights.Parse(content, enemyCount, displayMap);

                    stopwatch.Stop();
                    LastScorerTimeMs = stopwatch.ElapsedMilliseconds;

                    string targetInfo = "";
                    if (weights.PriorityTarget >= 0 && situation.Enemies != null
                        && weights.PriorityTarget < situation.Enemies.Count)
                    {
                        var targetEnemy = situation.Enemies[weights.PriorityTarget];
                        if (targetEnemy != null)
                        {
                            float tHp = GameInterface.CombatAPI.GetHPPercent(targetEnemy);
                            float tDist = situation.Unit != null
                                ? GameInterface.CombatAPI.GetDistanceInTiles(situation.Unit, targetEnemy)
                                : 0f;
                            targetInfo = $" [target={targetEnemy.CharacterName ?? "?"} HP={tHp:F0}% d={tDist:F1}]";
                        }
                    }
                    Log.Planning.Info($"[LLMScorer] Result: {weights}{targetInfo} in {LastScorerTimeMs}ms");
                    if (!string.IsNullOrEmpty(weights.Reasoning))
                        Log.Planning.Info($"[LLMScorer] Reasoning: {weights.Reasoning}");
                }
                else
                {
                    stopwatch.Stop();
                    LastScorerTimeMs = stopwatch.ElapsedMilliseconds;
                    string errorText = response.WasTimeout
                        ? "Scorer timeout exceeded"
                        : $"HTTP {response.HttpStatusCode}: {response.ErrorMessage}";
                    Log.Planning.Info($"[LLMScorer] Failed: {errorText} -- fallback to defaults ({LastScorerTimeMs}ms)");
                    LLMDiagnostics.RecordCombatFailure("LLMScorer", response.ErrorMessage,
                        response.HttpStatusCode, response.WasTimeout, baseUrl, model);
                }

                _pendingWeights = weights;
                _isScoring = false;
                onResult?.Invoke(weights);
            }
            finally
            {
                _isScoring = false;
                if (stopwatch.IsRunning) stopwatch.Stop();
            }
        }

        public static ScorerWeights ConsumeResult()
        {
            var result = _pendingWeights;
            _pendingWeights = null;
            return result ?? new ScorerWeights();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static string BuildSystemMessage(string roleName)
        {
            if (_cachedSystemMsg != null && _cachedSystemRole == roleName)
                return _cachedSystemMsg;

            _sbSystem.Clear();
            _sbSystem.Append("Tactical scoring advisor for ").Append(roleName).Append(" unit in turn-based combat.\n");
            _sbSystem.Append("Output JSON weights. Only include changed values.\n");
            _sbSystem.Append("Categorical keys (use short labels):\n");
            _sbSystem.Append("  aoe_weight: \"skip\"|\"normal\"|\"priority\"\n");
            _sbSystem.Append("  focus_fire: \"off\"|\"normal\"|\"heavy\"\n");
            _sbSystem.Append("  heal_priority: \"suppress\"|\"normal\"|\"urgent\"\n");
            _sbSystem.Append("  buff_priority: \"skip\"|\"normal\"|\"heavy\"\n");
            _sbSystem.Append("Discrete keys: priority_target(int, 0..N-1 from E line), defensive_stance(bool).\n");
            _sbSystem.Append("Defaults: all \"normal\", target -1, defensive false.\n");
            _sbSystem.Append("Note: E: entries are pre-sorted by threat (index 0 = top threat). priority_target refers to these indices. Override only when another index has a clearly stronger tactical reason.\n");
            _sbSystem.Append("ALWAYS include 'reasoning': 1 short sentence explaining why these weights (or why baseline is fine).\n");
            _sbSystem.Append("Example: {\"aoe_weight\":\"priority\",\"focus_fire\":\"heavy\",\"priority_target\":0,\"reasoning\":\"Cluster of weak enemies — AoE will maximize damage\"}");

            _cachedSystemRole = roleName;
            _cachedSystemMsg = _sbSystem.ToString();
            return _cachedSystemMsg;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        // (Phase F.2): ExtractContent / ResolveModel / GetOllamaBaseUrl

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "(null)";
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }
    }
}
