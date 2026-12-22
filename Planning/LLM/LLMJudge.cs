// Planning/LLM/LLMJudge.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json.Linq;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.MachineSpirit;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public static class LLMJudge
    {
        public struct JudgeConfidence
        {
            public float[] Ratios;
            public int PreferredIndex;
            public bool IsValid;
            public string Narration;
        }

        private static bool _isJudging;

        public static bool IsJudging => _isJudging;

        public static long LastJudgeTimeMs { get; private set; }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static readonly StringBuilder _sbSystem = new StringBuilder(256);
        private static readonly StringBuilder _sbUser = new StringBuilder(1024);

        private static readonly char[] ChoiceLabels = { 'A', 'B', 'C', 'D', 'E' };

        private static readonly int[] _shuffleMap = new int[5];
        private static readonly System.Random _shuffleRng = new System.Random();

        private static List<CandidatePlan> ShuffleCandidates(List<CandidatePlan> original)
        {
            int count = original.Count;
            if (count > _shuffleMap.Length) count = _shuffleMap.Length;

            for (int i = 0; i < count; i++) _shuffleMap[i] = i;

            if (count <= 1) return original;

            // Fisher-Yates
            for (int i = count - 1; i > 0; i--)
            {
                int j = _shuffleRng.Next(i + 1);
                int tmp = _shuffleMap[i];
                _shuffleMap[i] = _shuffleMap[j];
                _shuffleMap[j] = tmp;
            }

            var shuffled = new List<CandidatePlan>(count);
            for (int i = 0; i < count; i++)
                shuffled.Add(original[_shuffleMap[i]]);

            if (Main.IsDebugEnabled)
            {
                var sb = new StringBuilder(32);
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(ChoiceLabels[i]).Append("=orig").Append(_shuffleMap[i]);
                }
                Log.Planning.Debug($"[LLMJudge] Shuffle map: {sb}");
            }

            return shuffled;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static string _cachedSystemRole;
        private static string _cachedSystemMsg;

        private const int JUDGE_TIMEOUT_SECONDS = 30;

        public static void Reset()
        {
            _isJudging = false;
        }

        // ═══════════════════════════════════════════════════════════
        // Public API
        // ═══════════════════════════════════════════════════════════

        public static IEnumerator Judge(
            List<CandidatePlan> candidates,
            Situation situation,
            string roleName,
            Action<int> onResult)
        {
            if (_isJudging)
            {
                Log.Planning.Info("[LLMJudge] Already judging — fallback to index 0");
                onResult?.Invoke(0);
                yield break;
            }

            if (candidates == null || candidates.Count == 0)
            {
                onResult?.Invoke(0);
                yield break;
            }

            if (candidates.Count == 1)
            {
                onResult?.Invoke(0);
                yield break;
            }

            _isJudging = true;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                var shuffledCandidates = ShuffleCandidates(candidates);

                string systemMsg, userMsg;
                try
                {
                    systemMsg = BuildSystemMessage(roleName, candidates.Count);
                    userMsg = BuildUserMessage(shuffledCandidates, situation);
                }
                catch (Exception msgEx)
                {
                    Log.Planning.Warn($"[LLMJudge] Message build failed: {msgEx.Message} — fallback to index 0");
                    _isJudging = false;
                    onResult?.Invoke(0);
                    yield break;
                }

                string model = LLMHttpClient.ResolveModel();
                int candidateCount = System.Math.Min(candidates.Count, ChoiceLabels.Length);
                var requestBody = LLMHttpClient.BuildChatRequest(
                    model: model,
                    systemMsg: systemMsg,
                    userMsg: userMsg,
                    numPredict: 50,
                    temperature: 0f,
                    think: false,
                    keepAlive: -1,
                    format: LLMSchemas.JudgeChoice(candidateCount, ChoiceLabels));

                string baseUrl = Main.Settings?.MachineSpirit?.ApiUrl;
                if (string.IsNullOrEmpty(baseUrl)) baseUrl = "http://localhost:11434";
                Log.Planning.Debug($"[LLMJudge] → {LLMHttpClient.NormalizeBaseUrl(baseUrl)}/api/chat, model={model}, candidates={candidateCount}");

                LLMHttpClient.Response response = default(LLMHttpClient.Response);
                yield return LLMHttpClient.PostChatAsync(
                    baseUrl, requestBody, JUDGE_TIMEOUT_SECONDS,
                    r => response = r);

                int selectedIndex = 0;
                if (response.Success)
                {
                    LLMDiagnostics.RecordCombatSuccess();
                    string raw = response.RawJson ?? "";
                    Log.Planning.Debug($"[LLMJudge] Raw response ({raw.Length} chars): {Truncate(raw, 300)}");
                    int shuffledIndex = ParseResponse(raw, candidateCount);
                    selectedIndex = (shuffledIndex >= 0 && shuffledIndex < candidateCount) ? _shuffleMap[shuffledIndex] : 0;
                    stopwatch.Stop();
                    LastJudgeTimeMs = stopwatch.ElapsedMilliseconds;
                    string strategyLabel = candidates[selectedIndex].Strategy != null
                        ? candidates[selectedIndex].Strategy.Sequence.ToString()
                        : candidates[selectedIndex].Plan?.Priority.ToString() ?? "Unknown";
                    Log.Planning.Info($"[LLMJudge] Selected: {ChoiceLabels[selectedIndex]} " +
                        $"({strategyLabel}) [promptPos={ChoiceLabels[shuffledIndex]}] in {LastJudgeTimeMs}ms");
                }
                else
                {
                    stopwatch.Stop();
                    LastJudgeTimeMs = stopwatch.ElapsedMilliseconds;
                    string errorText = response.WasTimeout
                        ? "Judge timeout exceeded"
                        : $"HTTP {response.HttpStatusCode}: {response.ErrorMessage}";
                    Log.Planning.Info($"[LLMJudge] Failed: {errorText} — fallback to index 0 ({LastJudgeTimeMs}ms)");
                    LLMDiagnostics.RecordCombatFailure("LLMJudge", response.ErrorMessage,
                        response.HttpStatusCode, response.WasTimeout, baseUrl, model);
                }

                onResult?.Invoke(selectedIndex);
            }
            finally
            {
                _isJudging = false;
                if (stopwatch.IsRunning) stopwatch.Stop();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // Confidence-based Judge (Fuzzy Blending)
        // ═══════════════════════════════════════════════════════════

        public static IEnumerator JudgeWithConfidence(
            List<CandidatePlan> candidates,
            Situation situation,
            string roleName,
            Action<JudgeConfidence> onResult)
        {
            if (_isJudging)
            {
                Log.Planning.Info("[LLMJudge] Already judging — fallback confidence");
                onResult?.Invoke(new JudgeConfidence { PreferredIndex = 0, IsValid = false });
                yield break;
            }

            if (candidates == null || candidates.Count == 0)
            {
                onResult?.Invoke(new JudgeConfidence { PreferredIndex = 0, IsValid = false });
                yield break;
            }

            if (candidates.Count == 1)
            {
                onResult?.Invoke(new JudgeConfidence
                {
                    Ratios = new[] { 1f },
                    PreferredIndex = 0,
                    IsValid = true
                });
                yield break;
            }

            _isJudging = true;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                var shuffledCandidates = ShuffleCandidates(candidates);

                string systemMsg, userMsg;
                try
                {
                    systemMsg = BuildSystemMessageConfidence(roleName, candidates.Count);
                    userMsg = BuildUserMessage(shuffledCandidates, situation);
                }
                catch (Exception msgEx)
                {
                    Log.Planning.Warn($"[LLMJudge] Confidence message build failed: {msgEx.Message}");
                    _isJudging = false;
                    onResult?.Invoke(new JudgeConfidence { PreferredIndex = 0, IsValid = false });
                    yield break;
                }

                string model = LLMHttpClient.ResolveModel();
                int candidateCount = System.Math.Min(candidates.Count, ChoiceLabels.Length);
                var requestBody = LLMHttpClient.BuildChatRequest(
                    model: model,
                    systemMsg: systemMsg,
                    userMsg: userMsg,
                    numPredict: 100,
                    temperature: 0f,
                    think: false,
                    keepAlive: -1,
                    format: LLMSchemas.JudgeConfidence(candidateCount));

                string baseUrl = Main.Settings?.MachineSpirit?.ApiUrl;
                if (string.IsNullOrEmpty(baseUrl)) baseUrl = "http://localhost:11434";
                Log.Planning.Debug($"[LLMJudge] Confidence → {LLMHttpClient.NormalizeBaseUrl(baseUrl)}/api/chat, model={model}, candidates={candidateCount}");

                LLMHttpClient.Response response = default(LLMHttpClient.Response);
                yield return LLMHttpClient.PostChatAsync(
                    baseUrl, requestBody, JUDGE_TIMEOUT_SECONDS,
                    r => response = r);

                JudgeConfidence confidence;
                if (response.Success)
                {
                    string raw = response.RawJson ?? "";
                    Log.Planning.Debug($"[LLMJudge] Confidence raw ({raw.Length} chars): {Truncate(raw, 300)}");
                    confidence = ParseConfidenceResponse(raw, candidateCount);
                    stopwatch.Stop();
                    LastJudgeTimeMs = stopwatch.ElapsedMilliseconds;

                    int preferredPromptPos = confidence.PreferredIndex;
                    if (confidence.IsValid && confidence.Ratios != null)
                    {
                        int len = confidence.Ratios.Length;
                        if (len > candidateCount) len = candidateCount;
                        var remappedRatios = new float[len];
                        for (int i = 0; i < len; i++)
                        {
                            int origIdx = _shuffleMap[i];
                            if (origIdx >= 0 && origIdx < len) remappedRatios[origIdx] = confidence.Ratios[i];
                        }
                        confidence.Ratios = remappedRatios;
                        if (preferredPromptPos >= 0 && preferredPromptPos < candidateCount)
                            confidence.PreferredIndex = _shuffleMap[preferredPromptPos];
                    }

                    if (confidence.IsValid)
                    {
                        var ratioStr = new StringBuilder(32);
                        for (int i = 0; i < confidence.Ratios.Length; i++)
                        {
                            if (i > 0) ratioStr.Append(',');
                            ratioStr.Append(ChoiceLabels[i]).Append(':').Append(confidence.Ratios[i].ToString("F2"));
                        }
                        Log.Planning.Info($"[LLMJudge] Confidence: [{ratioStr}] preferred={ChoiceLabels[confidence.PreferredIndex]} [promptPos={ChoiceLabels[preferredPromptPos]}] ({LastJudgeTimeMs}ms)");
                        if (!string.IsNullOrEmpty(confidence.Narration))
                            Log.Planning.Info($"[LLMJudge] Narration: {confidence.Narration}");
                    }
                    else
                    {
                        Log.Planning.Info($"[LLMJudge] Confidence parse failed, preferred={ChoiceLabels[confidence.PreferredIndex]} ({LastJudgeTimeMs}ms)");
                    }
                }
                else
                {
                    stopwatch.Stop();
                    LastJudgeTimeMs = stopwatch.ElapsedMilliseconds;
                    confidence = new JudgeConfidence { PreferredIndex = 0, IsValid = false };
                    string errorText = response.WasTimeout
                        ? "Judge confidence timeout exceeded"
                        : $"HTTP {response.HttpStatusCode}: {response.ErrorMessage}";
                    Log.Planning.Info($"[LLMJudge] Confidence failed: {errorText} ({LastJudgeTimeMs}ms)");
                }

                onResult?.Invoke(confidence);
            }
            finally
            {
                _isJudging = false;
                if (stopwatch.IsRunning) stopwatch.Stop();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static int _cachedCandidateCount;

        private static string BuildSystemMessage(string roleName, int candidateCount)
        {
            if (_cachedSystemMsg != null && _cachedSystemRole == roleName && _cachedCandidateCount == candidateCount)
                return _cachedSystemMsg;

            int count = System.Math.Min(candidateCount, ChoiceLabels.Length);
            string choiceStr;
            if (count <= 1)
                choiceStr = "A";
            else if (count == 2)
                choiceStr = "A or B";
            else
            {
                var sb = new StringBuilder(count * 3);
                for (int i = 0; i < count - 1; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ChoiceLabels[i]);
                }
                sb.Append(", or ").Append(ChoiceLabels[count - 1]);
                choiceStr = sb.ToString();
            }

            _sbSystem.Clear();
            _sbSystem.Append("You are a tactical combat advisor for a ").Append(roleName).Append(" unit.\n");
            _sbSystem.Append("Given the battlefield and candidate action plans, choose the single best plan.\n");
            _sbSystem.Append("Each plan represents a distinct tactical approach (archetype). ");
            _sbSystem.Append("Evaluate: threat elimination, ally survival, damage efficiency, positioning.\n");
            _sbSystem.Append("Rules: Standard attacks and most abilities are once-per-turn. Actions cost AP/MP shown in [brackets]. ");
            _sbSystem.Append("Prefer plans with valid, unique action sequences — reject plans that list the same attack twice unless marked bonus.\n");
            _sbSystem.Append("Return as JSON: {\"choice\":\"<").Append(choiceStr).Append(">\"}. Nothing else.");

            _cachedSystemRole = roleName;
            _cachedCandidateCount = candidateCount;
            _cachedSystemMsg = _sbSystem.ToString();
            return _cachedSystemMsg;
        }

        private static string BuildUserMessage(List<CandidatePlan> candidates, Situation situation)
        {
            _sbUser.Clear();

            _sbUser.Append(BattlefieldSummarizer.Summarize(situation));
            _sbUser.Append("\nCandidate Plans:\n");

            int count = System.Math.Min(candidates.Count, ChoiceLabels.Length);
            for (int i = 0; i < count; i++)
            {
                _sbUser.Append(ChoiceLabels[i]).Append(". ");
                _sbUser.Append(candidates[i].Summary ?? "(no summary)");
                _sbUser.Append(" [score:").Append(candidates[i].UtilityScore.ToString("F0")).Append(']');
                _sbUser.Append('\n');
            }

            return _sbUser.ToString();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static int ParseResponse(string rawResponse, int candidateCount)
        {
            try
            {
                var outerJson = JObject.Parse(rawResponse);
                string content = outerJson["message"]?["content"]?.ToString();

                if (string.IsNullOrEmpty(content))
                {
                    Log.Planning.Debug("[LLMJudge] Empty content in response");
                    return 0;
                }

                string choice = null;
                content = content.Trim();

                if (content.StartsWith("{"))
                {
                    try
                    {
                        var innerJson = JObject.Parse(content);
                        choice = innerJson["choice"]?.ToString();
                    }
                    catch
                    {
                    }
                }

                if (string.IsNullOrEmpty(choice))
                {
                    for (int i = 0; i < content.Length; i++)
                    {
                        char c = char.ToUpperInvariant(content[i]);
                        if (c >= 'A' && c < 'A' + candidateCount)
                        {
                            bool prevIsLetter = i > 0 && char.IsLetter(content[i - 1]);
                            bool nextIsLetter = i + 1 < content.Length && char.IsLetter(content[i + 1]);
                            if (prevIsLetter || nextIsLetter) continue;

                            choice = c.ToString();
                            break;
                        }
                    }
                }

                if (string.IsNullOrEmpty(choice))
                {
                    Log.Planning.Debug($"[LLMJudge] No valid choice in content: {Truncate(content, 50)}");
                    return 0;
                }

                // "A" → 0, "B" → 1, "C" → 2
                int index = char.ToUpperInvariant(choice[0]) - 'A';

                if (index < 0 || index >= candidateCount)
                {
                    Log.Planning.Debug($"[LLMJudge] Choice '{choice}' out of range (0-{candidateCount - 1})");
                    return 0;
                }

                return index;
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[LLMJudge] Parse error, raw={Truncate(rawResponse, 200)}");
                return 0;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static string _cachedConfidenceRole;
        private static int _cachedConfidenceCount;
        private static string _cachedConfidenceMsg;

        private static string BuildSystemMessageConfidence(string roleName, int candidateCount)
        {
            if (_cachedConfidenceMsg != null && _cachedConfidenceRole == roleName && _cachedConfidenceCount == candidateCount)
                return _cachedConfidenceMsg;

            int count = System.Math.Min(candidateCount, ChoiceLabels.Length);

            var labelSb = new StringBuilder(count * 3);
            var exSb = new StringBuilder(count * 4);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) { labelSb.Append(", "); exSb.Append(','); }
                labelSb.Append(ChoiceLabels[i]);
                if (i == 0) exSb.Append("0.7");
                else if (i == 1) exSb.Append("0.3");
                else exSb.Append("0.0");
            }
            string labelList = labelSb.ToString();
            string exampleRatios = exSb.ToString();

            _sbSystem.Clear();
            _sbSystem.Append("You are a tactical combat advisor for a ").Append(roleName).Append(" unit.\n");
            _sbSystem.Append("Given the battlefield and candidate action plans, rate each plan's confidence.\n");
            _sbSystem.Append("Evaluate: threat elimination, ally survival, damage efficiency, positioning.\n");
            _sbSystem.Append("Return as JSON: {\"ratios\":[<one number per plan, in order ")
                     .Append(labelList).Append(", summing to 1.0>],")
                     .Append("\"narration\":\"<1 sentence: what this unit will do and why>\"}\n");
            _sbSystem.Append("Example: {\"ratios\":[").Append(exampleRatios)
                     .Append("],\"narration\":\"Buff and strike the weakened Psyker to eliminate the biggest threat.\"}");

            _cachedConfidenceRole = roleName;
            _cachedConfidenceCount = candidateCount;
            _cachedConfidenceMsg = _sbSystem.ToString();
            return _cachedConfidenceMsg;
        }

        /// <summary>
        /// 1. "A:0.7,B:0.3"
        /// </summary>
        private static JudgeConfidence TryParseConfidenceJson(string content, int candidateCount)
        {
            var invalid = new JudgeConfidence { PreferredIndex = 0, IsValid = false };

            try
            {
                var json = JObject.Parse(content);
                var arr = json["ratios"] as JArray;
                if (arr == null || arr.Count == 0) return invalid;

                var ratios = new float[candidateCount];
                float sum = 0f;
                int n = System.Math.Min(candidateCount, arr.Count);
                for (int i = 0; i < n; i++)
                {
                    float v = arr[i].Type == JTokenType.Float || arr[i].Type == JTokenType.Integer
                        ? (float)arr[i]
                        : 0f;
                    if (v < 0f) v = 0f;
                    ratios[i] = v;
                    sum += v;
                }

                if (sum <= 0f) return invalid;

                int best = 0;
                for (int i = 0; i < candidateCount; i++)
                {
                    ratios[i] /= sum;
                    if (ratios[i] > ratios[best]) best = i;
                }

                string narration = json["narration"]?.ToString()?.Trim();
                if (string.IsNullOrEmpty(narration)) narration = null;
                else if (narration.Length > 200) narration = narration.Substring(0, 200);

                return new JudgeConfidence
                {
                    Ratios = ratios,
                    PreferredIndex = best,
                    IsValid = true,
                    Narration = narration
                };
            }
            catch (Exception ex)
            {
                Log.Planning.Debug($"[LLMJudge] Structured confidence parse failed, falling back to text: {ex.Message}");
                return invalid;
            }
        }

        private static JudgeConfidence ParseConfidenceResponse(string rawResponse, int candidateCount)
        {
            var fallback = new JudgeConfidence { PreferredIndex = 0, IsValid = false };

            try
            {
                var outerJson = JObject.Parse(rawResponse);
                string content = outerJson["message"]?["content"]?.ToString();

                if (string.IsNullOrEmpty(content))
                    return fallback;

                content = content.Trim();

                if (content.StartsWith("{"))
                {
                    var structured = TryParseConfidenceJson(content, candidateCount);
                    if (structured.IsValid) return structured;
                }

                string confidenceLine = content;
                string narrationText = null;
                int newlineIdx = content.IndexOf('\n');
                if (newlineIdx >= 0)
                {
                    confidenceLine = content.Substring(0, newlineIdx).Trim();
                    narrationText = content.Substring(newlineIdx + 1).Trim();
                    if (string.IsNullOrEmpty(narrationText)) narrationText = null;
                    if (narrationText != null && narrationText.Length > 200)
                        narrationText = narrationText.Substring(0, 200);
                }

                float[] ratios = new float[candidateCount];
                bool anyFound = false;

                for (int i = 0; i < candidateCount && i < ChoiceLabels.Length; i++)
                {
                    char label = ChoiceLabels[i];
                    int pos = -1;
                    for (int j = 0; j < confidenceLine.Length; j++)
                    {
                        if (char.ToUpperInvariant(confidenceLine[j]) == label)
                        {
                            int k = j + 1;
                            while (k < confidenceLine.Length && confidenceLine[k] == ' ') k++;
                            if (k < confidenceLine.Length && (confidenceLine[k] == ':' || confidenceLine[k] == '='))
                            {
                                pos = k + 1;
                                break;
                            }
                        }
                    }

                    if (pos >= 0)
                    {
                        while (pos < confidenceLine.Length && confidenceLine[pos] == ' ') pos++;
                        int numStart = pos;
                        while (pos < confidenceLine.Length && (char.IsDigit(confidenceLine[pos]) || confidenceLine[pos] == '.'))
                            pos++;

                        if (pos > numStart)
                        {
                            string numStr = confidenceLine.Substring(numStart, pos - numStart);
                            if (float.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                            {
                                ratios[i] = val < 0f ? 0f : (val > 1f ? 1f : val);
                                anyFound = true;
                            }
                        }
                    }
                }

                if (anyFound)
                {
                    float sum = 0f;
                    for (int i = 0; i < ratios.Length; i++) sum += ratios[i];

                    if (sum > 0.01f)
                    {
                        for (int i = 0; i < ratios.Length; i++) ratios[i] /= sum;
                    }
                    else
                    {
                        float equal = 1f / candidateCount;
                        for (int i = 0; i < ratios.Length; i++) ratios[i] = equal;
                    }

                    // argmax
                    int best = 0;
                    for (int i = 1; i < ratios.Length; i++)
                    {
                        if (ratios[i] > ratios[best]) best = i;
                    }

                    return new JudgeConfidence { Ratios = ratios, PreferredIndex = best, IsValid = true, Narration = narrationText };
                }

                for (int i = 0; i < content.Length; i++)
                {
                    char c = char.ToUpperInvariant(content[i]);
                    if (c >= 'A' && c < 'A' + candidateCount)
                    {
                        bool prevIsLetter = i > 0 && char.IsLetter(content[i - 1]);
                        bool nextIsLetter = i + 1 < content.Length && char.IsLetter(content[i + 1]);
                        if (prevIsLetter || nextIsLetter) continue;

                        int idx = c - 'A';
                        ratios = new float[candidateCount];
                        ratios[idx] = 1f;
                        return new JudgeConfidence
                        {
                            Ratios = ratios,
                            PreferredIndex = idx,
                            IsValid = true,
                            Narration = narrationText
                        };
                    }
                }

                return fallback;
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[LLMJudge] Confidence parse error");
                return fallback;
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "(null)";
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }
    }
}
