// Planning/LLM/LLMDiagnostics.cs
//

using System;
using CompanionAI_v3.Logging;
using UnityEngine;

namespace CompanionAI_v3.Planning.LLM
{
    public static class LLMDiagnostics
    {
        // ════════════════════════════════════════════════════════════
        // ════════════════════════════════════════════════════════════

        public static string DescribeFailure(
            string rawError, int httpStatusCode, bool wasTimeout,
            bool isLocalOllama, string apiUrl, string model)
        {
            string e = rawError ?? "";

            if (wasTimeout || Contains(e, "timeout") || Contains(e, "timed out"))
            {
                return isLocalOllama
                    ? $"The model '{model}' did not respond in time. A smaller model may be needed for this machine."
                    : "The request timed out. Check your connection or try again.";
            }

            if (httpStatusCode == 0
                || Contains(e, "Cannot connect") || Contains(e, "Connection refused")
                || Contains(e, "Failed to connect") || Contains(e, "Unable to connect")
                || StartsWith(e, "HTTP 0"))
            {
                return isLocalOllama
                    ? $"Cannot reach Ollama at {apiUrl}. Is the Ollama server running?"
                    : $"Cannot reach the API server at {apiUrl}. Check the URL and your internet connection.";
            }

            if (httpStatusCode == 404 || StartsWith(e, "HTTP 404"))
            {
                return isLocalOllama
                    ? $"Model '{model}' not found on the Ollama server. Pull it first (ollama pull {model}) or pick an installed model."
                    : "Endpoint or model not found (HTTP 404). Check the API URL and model name.";
            }

            if (httpStatusCode == 401 || httpStatusCode == 403
                || StartsWith(e, "HTTP 401") || StartsWith(e, "HTTP 403"))
                return "API key rejected (HTTP 401/403). Check the API key for this provider.";

            if (httpStatusCode == 429 || StartsWith(e, "HTTP 429"))
                return "Rate limited by the provider (HTTP 429). Wait a moment and try again.";

            if (httpStatusCode >= 500 || StartsWith(e, "HTTP 5"))
                return $"The server returned an error (HTTP {httpStatusCode}). Try again shortly.";

            if (Contains(e, "Empty response"))
                return $"The model '{model}' returned an empty response. Try another model.";

            return string.IsNullOrEmpty(e)
                ? "Request failed (no detail available)."
                : $"Request failed: {e}";
        }

        private static bool Contains(string s, string sub)
            => !string.IsNullOrEmpty(s) && s.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool StartsWith(string s, string prefix)
            => !string.IsNullOrEmpty(s) && s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        // ════════════════════════════════════════════════════════════
        // ════════════════════════════════════════════════════════════

        public static string CombatLastError { get; private set; }

        public static float CombatLastErrorTime { get; private set; }

        public static float CombatLastSuccessTime { get; private set; }

        public static int CombatFailureCount { get; private set; }

        public static void RecordCombatFailure(
            string source, string rawError, int httpStatusCode, bool wasTimeout, string apiUrl, string model)
        {
            CombatLastError = DescribeFailure(rawError, httpStatusCode, wasTimeout,
                isLocalOllama: true, apiUrl: apiUrl, model: model);
            CombatLastErrorTime = Time.time;
            CombatFailureCount++;

            Log.Planning.Warn($"[{source}] LLM unavailable — {CombatLastError} " +
                $"(raw='{rawError}', http={httpStatusCode}, timeout={wasTimeout}, model={model}) — falling back to heuristics");
        }

        public static void RecordCombatSuccess()
        {
            CombatLastError = null;
            CombatLastSuccessTime = Time.time;
        }

        public static void ResetCombatState()
        {
            CombatLastError = null;
            CombatLastErrorTime = 0f;
            CombatLastSuccessTime = 0f;
            CombatFailureCount = 0;
        }
    }
}
