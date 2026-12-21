// Planning/LLM/LLMWarmup.cs
using System;
using System.Collections;
using System.Collections.Generic;
using CompanionAI_v3.Logging;
using UnityEngine;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    ///
    /// </summary>
    public static class LLMWarmup
    {
        private static readonly HashSet<string> _warmedModels = new HashSet<string>();
        private static bool _isWarming;
        private const int WARMUP_TIMEOUT_SECONDS = 120;

        private static float _nextAttemptTime;
        private static int _consecutiveFailures;
        private static readonly float[] BackoffSeconds = { 5f, 15f, 30f, 60f };

        public static bool IsWarming => _isWarming;

        public static bool IsWarmed(string modelId)
        {
            return !string.IsNullOrEmpty(modelId) && _warmedModels.Contains(modelId);
        }

        public static void InvalidateModel(string modelId)
        {
            if (!string.IsNullOrEmpty(modelId))
                _warmedModels.Remove(modelId);
        }

        private static string _lastCheckedModel;

        public static void TryTickWarmup()
        {
            var settings = Main.Settings;
            if (settings == null || !settings.EnableLLMCombatAI) return;
            if (_isWarming) return;

            string model = LLMHttpClient.ResolveModel();
            if (string.IsNullOrEmpty(model)) return;

            if (_lastCheckedModel != model && !string.IsNullOrEmpty(_lastCheckedModel))
                _warmedModels.Remove(_lastCheckedModel);
            _lastCheckedModel = model;

            if (_warmedModels.Contains(model)) return;

            if (Time.time < _nextAttemptTime) return;

            string apiUrl = settings.MachineSpirit?.ApiUrl;
            if (string.IsNullOrEmpty(apiUrl)) apiUrl = "http://localhost:11434";

            CompanionAI_v3.MachineSpirit.CoroutineRunner.Start(WarmupModel(apiUrl, model));
        }

        public static IEnumerator WarmupModel(string baseUrl, string modelId)
        {
            if (_isWarming) yield break;
            if (string.IsNullOrEmpty(modelId)) yield break;
            if (_warmedModels.Contains(modelId)) yield break;

            _isWarming = true;
            try
            {
                if (_consecutiveFailures == 0)
                    Log.Planning.Info($"[LLMWarmup] Preloading model '{modelId}'...");
                else
                    Log.Planning.Debug($"[LLMWarmup] Retrying preload of '{modelId}' (attempt {_consecutiveFailures + 1})");

                var body = LLMHttpClient.BuildChatRequest(
                    model: modelId,
                    systemMsg: null,
                    userMsg: "ready",
                    numPredict: 1,
                    temperature: 0f,
                    think: false,
                    keepAlive: -1);

                LLMHttpClient.Response response = default(LLMHttpClient.Response);
                yield return LLMHttpClient.PostChatAsync(
                    baseUrl, body, WARMUP_TIMEOUT_SECONDS,
                    r => response = r);

                if (response.Success)
                {
                    _warmedModels.Add(modelId);
                    _consecutiveFailures = 0;
                    _nextAttemptTime = 0f;
                    LLMDiagnostics.RecordCombatSuccess();
                    Log.Planning.Info($"[LLMWarmup] Model '{modelId}' warmed in {response.ElapsedSeconds:F1}s");
                }
                else
                {
                    float backoff = BackoffSeconds[Math.Min(_consecutiveFailures, BackoffSeconds.Length - 1)];
                    _consecutiveFailures++;
                    _nextAttemptTime = Time.time + backoff;

                    if (_consecutiveFailures == 1)
                    {
                        LLMDiagnostics.RecordCombatFailure("LLMWarmup", response.ErrorMessage,
                            response.HttpStatusCode, response.WasTimeout, baseUrl, modelId);
                    }
                    else
                    {
                        Log.Planning.Debug($"[LLMWarmup] Warmup failed for '{modelId}': {response.ErrorMessage} " +
                            $"(HTTP {response.HttpStatusCode}) — retry in {backoff:F0}s");
                    }
                }
            }
            finally
            {
                _isWarming = false;
            }
        }

        public static void UnloadAllModels(string baseUrl)
        {
            if (_warmedModels.Count == 0) return;

            var models = new List<string>(_warmedModels);
            _warmedModels.Clear();

            const int PerRequestTimeoutMs = 500;
            const int TotalBudgetMs = 1500;
            var totalSw = System.Diagnostics.Stopwatch.StartNew();

            foreach (var model in models)
            {
                if (totalSw.ElapsedMilliseconds > TotalBudgetMs)
                {
                    Log.Planning.Debug($"[LLMWarmup] Unload budget ({TotalBudgetMs}ms) exceeded — skipping remaining models");
                    break;
                }

                var response = LLMHttpClient.PostGenerateSync(
                    baseUrl: baseUrl,
                    model: model,
                    keepAlive: 0,
                    timeoutMs: PerRequestTimeoutMs);

                if (response.Success)
                {
                    Log.Planning.Info($"[LLMWarmup] Unloaded model '{model}' (HTTP {response.HttpStatusCode}, {totalSw.ElapsedMilliseconds}ms)");
                }
                else
                {
                    Log.Planning.Debug($"[LLMWarmup] Unload failed for '{model}' ({totalSw.ElapsedMilliseconds}ms): {response.ErrorMessage}");
                }
            }
        }
    }
}
