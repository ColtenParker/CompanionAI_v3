// Planning/LLM/LLMHttpClient.cs
//
//

using System;
using System.Collections;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    ///
    /// <code>
    /// var body = LLMHttpClient.BuildChatRequest(model, systemMsg, userMsg, numPredict: 50);
    /// LLMHttpClient.Response result = default;
    /// yield return LLMHttpClient.PostChatAsync(baseUrl, body, 30, r =&gt; result = r);
    /// if (result.Success) {
    ///     string content = LLMHttpClient.ExtractContent(result.RawJson);
    /// }
    /// </code>
    /// </summary>
    public static class LLMHttpClient
    {
        // ═══════════════════════════════════════════════════════════
        // Response struct
        // ═══════════════════════════════════════════════════════════

        public struct Response
        {
            public bool Success;
            public string RawJson;
            public string ErrorMessage;
            public int HttpStatusCode;
            public float ElapsedSeconds;
            public bool WasTimeout;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static string ResolveModel()
        {
            var judgeModel = Main.Settings?.LLMJudgeModel;
            if (!string.IsNullOrEmpty(judgeModel))
                return judgeModel;

            return "gemma4:e4b";
        }

        public static string NormalizeBaseUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl))
                return "http://localhost:11434";

            string url = baseUrl.TrimEnd('/');
            if (url.EndsWith("/v1"))
                url = url.Substring(0, url.Length - 3);
            return url;
        }

        /// <param name="numPredict">max output tokens (Warmup=1, Judge=50, Scorer=120).</param>
        /// <param name="format">
        /// <see cref="LLMSchemas"/>
        /// </param>
        public static JObject BuildChatRequest(
            string model,
            string systemMsg,
            string userMsg,
            int numPredict,
            float temperature = 0f,
            bool think = false,
            int keepAlive = -1,
            JObject format = null)
        {
            var messages = new JArray();
            if (!string.IsNullOrEmpty(systemMsg))
                messages.Add(new JObject { ["role"] = "system", ["content"] = systemMsg });
            messages.Add(new JObject { ["role"] = "user", ["content"] = userMsg ?? "" });

            var body = new JObject
            {
                ["model"] = model,
                ["messages"] = messages,
                ["stream"] = false,
                ["keep_alive"] = keepAlive,
                ["options"] = new JObject
                {
                    ["num_predict"] = numPredict,
                    ["temperature"] = temperature
                },
                ["think"] = think
            };

            if (format != null) body["format"] = format;

            return body;
        }

        public static string ExtractContent(string rawResponse)
        {
            if (string.IsNullOrEmpty(rawResponse)) return "";

            try
            {
                var outerJson = JObject.Parse(rawResponse);
                return outerJson["message"]?["content"]?.ToString()?.Trim() ?? "";
            }
            catch
            {
                return rawResponse.Trim();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        /// <summary>
        ///
        /// </summary>
        public static IEnumerator PostChatAsync(
            string baseUrl,
            JObject requestBody,
            int timeoutSeconds,
            Action<Response> onComplete)
        {
            string url = NormalizeBaseUrl(baseUrl) + "/api/chat";

            UnityWebRequest req = null;
            bool buildFailed = false;
            string buildError = null;
            try
            {
                req = new UnityWebRequest(url, "POST");
                string bodyJson = requestBody?.ToString(Newtonsoft.Json.Formatting.None) ?? "{}";
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(bodyJson));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = timeoutSeconds;
            }
            catch (Exception ex)
            {
                buildFailed = true;
                buildError = ex.Message;
                if (req != null)
                {
                    req.Dispose();
                    req = null;
                }
            }

            if (buildFailed)
            {
                onComplete?.Invoke(new Response
                {
                    Success = false,
                    ErrorMessage = $"request build failed: {buildError}",
                    HttpStatusCode = 0,
                    ElapsedSeconds = 0f,
                    WasTimeout = false,
                    RawJson = null
                });
                yield break;
            }

            // (Phase F.2 review): try/finally guarantees Dispose + callback exactly once
            // even if SendWebRequest throws. Caller latch invariant (_isXing) depends on this.
            float startTime = Time.realtimeSinceStartup;
            Response response = default(Response);
            bool callbackFired = false;
            try
            {
                yield return req.SendWebRequest();
                float elapsed = Time.realtimeSinceStartup - startTime;

                if (req.result == UnityWebRequest.Result.Success)
                {
                    response = new Response
                    {
                        Success = true,
                        RawJson = req.downloadHandler?.text,
                        ErrorMessage = null,
                        HttpStatusCode = (int)req.responseCode,
                        ElapsedSeconds = elapsed,
                        WasTimeout = false
                    };
                }
                else
                {
                    bool wasTimeout =
                        req.result == UnityWebRequest.Result.ConnectionError &&
                        !string.IsNullOrEmpty(req.error) &&
                        req.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;

                    response = new Response
                    {
                        Success = false,
                        RawJson = req.downloadHandler?.text,
                        ErrorMessage = req.error,
                        HttpStatusCode = (int)req.responseCode,
                        ElapsedSeconds = elapsed,
                        WasTimeout = wasTimeout
                    };
                }
            }
            finally
            {
                // Always dispose, always invoke callback exactly once (caller latch invariant)
                if (req != null) req.Dispose();
                if (!callbackFired)
                {
                    callbackFired = true;
                    try { onComplete?.Invoke(response); }
                    catch (Exception cbEx) { Log.Planning.Debug($"[LLMHttpClient] onComplete threw: {cbEx.Message}"); }
                }
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        /// <summary>
        ///
        /// Body: {"model":"&lt;model&gt;","keep_alive":&lt;keepAlive&gt;}
        /// </summary>
        public static Response PostGenerateSync(
            string baseUrl,
            string model,
            int keepAlive,
            int timeoutMs)
        {
            string url = NormalizeBaseUrl(baseUrl) + "/api/generate";
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                string body = "{\"model\":\"" + model + "\",\"keep_alive\":" + keepAlive + "}";
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Timeout = timeoutMs;
                request.ReadWriteTimeout = timeoutMs;

                var data = Encoding.UTF8.GetBytes(body);
                request.ContentLength = data.Length;
                using (var stream = request.GetRequestStream())
                {
                    stream.Write(data, 0, data.Length);
                }

                using (var resp = (HttpWebResponse)request.GetResponse())
                {
                    sw.Stop();
                    return new Response
                    {
                        Success = true,
                        RawJson = null,
                        ErrorMessage = null,
                        HttpStatusCode = (int)resp.StatusCode,
                        ElapsedSeconds = sw.ElapsedMilliseconds / 1000f,
                        WasTimeout = false
                    };
                }
            }
            catch (WebException wex)
            {
                sw.Stop();
                bool wasTimeout = wex.Status == WebExceptionStatus.Timeout;
                int statusCode = 0;
                if (wex.Response is HttpWebResponse httpResp)
                    statusCode = (int)httpResp.StatusCode;

                return new Response
                {
                    Success = false,
                    RawJson = null,
                    ErrorMessage = wex.Message,
                    HttpStatusCode = statusCode,
                    ElapsedSeconds = sw.ElapsedMilliseconds / 1000f,
                    WasTimeout = wasTimeout
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new Response
                {
                    Success = false,
                    RawJson = null,
                    ErrorMessage = ex.Message,
                    HttpStatusCode = 0,
                    ElapsedSeconds = sw.ElapsedMilliseconds / 1000f,
                    WasTimeout = false
                };
            }
        }
    }
}
