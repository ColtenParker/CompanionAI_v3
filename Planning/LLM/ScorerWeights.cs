// Planning/LLM/ScorerWeights.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace CompanionAI_v3.Planning.LLM
{
    public class ScorerWeights
    {
        public float AoEWeight = 1.0f;

        public float FocusFire = 1.0f;

        public int PriorityTarget = -1;

        public float HealPriority = 0f;

        public float BuffPriority = 1.0f;

        public bool DefensiveStance = false;

        public string Reasoning = "";

        public bool IsDefault => AoEWeight == 1f && FocusFire == 1f
            && PriorityTarget == -1 && HealPriority == 0f
            && BuffPriority == 1f && !DefensiveStance;

        /// <summary>
        ///
        ///
        /// </summary>
        public static ScorerWeights Parse(string response, int enemyCount, int[] displayToOriginalMap = null)
        {
            if (string.IsNullOrEmpty(response))
                return new ScorerWeights();

            response = response.Trim();

            if (response.IndexOf('{') >= 0)
            {
                var result = TryParseJson(response, enemyCount, displayToOriginalMap);
                if (result != null) return result;

                result = TryExtractAndParseJson(response, enemyCount, displayToOriginalMap);
                if (result != null) return result;
            }

            return new ScorerWeights();
        }

        /// <summary>
        /// {"aoe_weight":2.0, "focus_fire":1.5, "priority_target":0}
        /// </summary>
        private static ScorerWeights TryParseJson(string text, int enemyCount, int[] displayToOriginalMap)
        {
            try
            {
                var json = JObject.Parse(text);
                return FromJObject(json, enemyCount, displayToOriginalMap);
            }
            catch
            {
                return null;
            }
        }

        private static ScorerWeights TryExtractAndParseJson(string text, int enemyCount, int[] displayToOriginalMap)
        {
            int start = text.IndexOf('{');
            int end = text.LastIndexOf('}');
            if (start < 0 || end <= start) return null;

            string jsonPart = text.Substring(start, end - start + 1);
            try
            {
                var json = JObject.Parse(jsonPart);
                return FromJObject(json, enemyCount, displayToOriginalMap);
            }
            catch
            {
                return null;
            }
        }

        private static ScorerWeights FromJObject(JObject json, int enemyCount, int[] displayToOriginalMap)
        {
            var w = new ScorerWeights();


            // aoe_weight: "skip"|"normal"|"priority" or float 0.1~5.0
            w.AoEWeight = ClampF(
                ReadFloatOrCategory(json, "aoe_weight", 1.0f, _aoeWeightMap),
                0.1f, 5.0f);

            // focus_fire: "off"|"normal"|"heavy" or float 0.1~5.0
            w.FocusFire = ClampF(
                ReadFloatOrCategory(json, "focus_fire", 1.0f, _focusFireMap),
                0.1f, 5.0f);

            // priority_target (int, -1 ~ enemyCount-1)
            int rawTarget = ReadInt(json, "priority_target", -1);
            if (displayToOriginalMap != null)
            {
                if (rawTarget >= 0 && rawTarget < displayToOriginalMap.Length)
                    rawTarget = displayToOriginalMap[rawTarget];
                else if (rawTarget >= 0)
                    rawTarget = -1;  // out of displayed range = invalid
            }
            w.PriorityTarget = (rawTarget < 0 || rawTarget >= enemyCount) ? -1 : rawTarget;

            // heal_priority: "suppress"|"normal"|"urgent" or float -1.0~2.0
            w.HealPriority = ClampF(
                ReadFloatOrCategory(json, "heal_priority", 0f, _healPriorityMap),
                -1.0f, 2.0f);

            // buff_priority: "skip"|"normal"|"heavy" or float 0.1~3.0
            w.BuffPriority = ClampF(
                ReadFloatOrCategory(json, "buff_priority", 1.0f, _buffPriorityMap),
                0.1f, 3.0f);

            // defensive_stance (bool)
            w.DefensiveStance = ReadBool(json, "defensive_stance", false);

            // reasoning (string, optional, max 200 chars)
            var reasoningToken = json["reasoning"];
            if (reasoningToken != null)
            {
                string reasoning = reasoningToken.ToString().Trim();
                if (reasoning.Length > 200) reasoning = reasoning.Substring(0, 200);
                w.Reasoning = reasoning;
            }

            return w;
        }

        #region JSON Read Helpers

        private static readonly Dictionary<string, float> _aoeWeightMap = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "skip", 0.3f }, { "off", 0.3f }, { "low", 0.3f },
            { "normal", 1.0f }, { "default", 1.0f }, { "baseline", 1.0f },
            { "priority", 2.5f }, { "heavy", 2.5f }, { "high", 2.5f }
        };

        private static readonly Dictionary<string, float> _focusFireMap = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "off", 0.5f }, { "skip", 0.5f }, { "low", 0.5f },
            { "normal", 1.0f }, { "default", 1.0f },
            { "heavy", 2.5f }, { "high", 2.5f }, { "strong", 2.5f }
        };

        private static readonly Dictionary<string, float> _healPriorityMap = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "suppress", -0.5f }, { "skip", -0.5f }, { "off", -0.5f }, { "low", -0.5f },
            { "normal", 0.0f }, { "default", 0.0f },
            { "urgent", 1.5f }, { "high", 1.5f }, { "critical", 1.5f }
        };

        private static readonly Dictionary<string, float> _buffPriorityMap = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "skip", 0.3f }, { "off", 0.3f }, { "low", 0.3f },
            { "normal", 1.0f }, { "default", 1.0f },
            { "heavy", 2.0f }, { "high", 2.0f }, { "strong", 2.0f }
        };

        private static float ReadFloatOrCategory(JObject json, string key, float fallback, Dictionary<string, float> categoryMap)
        {
            var token = json[key];
            if (token == null) return fallback;

            if (token.Type == JTokenType.String)
            {
                string s = token.ToString().Trim();
                if (categoryMap != null && categoryMap.TryGetValue(s, out float cat))
                    return cat;
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    return v;
                return fallback;
            }

            try { return token.Value<float>(); }
            catch { return fallback; }
        }

        private static float ReadFloat(JObject json, string key, float fallback)
        {
            var token = json[key];
            if (token == null) return fallback;
            try
            {
                return token.Value<float>();
            }
            catch
            {
                string s = token.ToString();
                return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
            }
        }

        private static int ReadInt(JObject json, string key, int fallback)
        {
            var token = json[key];
            if (token == null) return fallback;
            try
            {
                return token.Value<int>();
            }
            catch
            {
                string s = token.ToString();
                return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
            }
        }

        private static bool ReadBool(JObject json, string key, bool fallback)
        {
            var token = json[key];
            if (token == null) return fallback;
            try
            {
                return token.Value<bool>();
            }
            catch
            {
                string s = token.ToString().Trim().ToLowerInvariant();
                if (s == "true" || s == "1") return true;
                if (s == "false" || s == "0") return false;
                return fallback;
            }
        }

        private static float ClampF(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        #endregion

        public static ScorerWeights Blend(ScorerWeights a, ScorerWeights b, float ratioA, float ratioB)
        {
            if (a == null) a = new ScorerWeights();
            if (b == null) b = new ScorerWeights();

            float sum = ratioA + ratioB;
            if (sum < 0.01f) { ratioA = 0.5f; ratioB = 0.5f; sum = 1f; }
            ratioA /= sum;
            ratioB /= sum;

            return new ScorerWeights
            {
                AoEWeight = ClampF(a.AoEWeight * ratioA + b.AoEWeight * ratioB, 0.1f, 5.0f),
                FocusFire = ClampF(a.FocusFire * ratioA + b.FocusFire * ratioB, 0.1f, 5.0f),
                PriorityTarget = ratioA >= 0.5f ? a.PriorityTarget : b.PriorityTarget,
                HealPriority = ClampF(a.HealPriority * ratioA + b.HealPriority * ratioB, -1.0f, 2.0f),
                BuffPriority = ClampF(a.BuffPriority * ratioA + b.BuffPriority * ratioB, 0.1f, 3.0f),
                DefensiveStance = ratioA >= 0.5f ? a.DefensiveStance : b.DefensiveStance,
                Reasoning = ratioA >= 0.5f ? a.Reasoning : b.Reasoning
            };
        }

        public override string ToString()
        {
            if (IsDefault) return "ScorerWeights(default)";
            return $"ScorerWeights(aoe={AoEWeight:F1}, focus={FocusFire:F1}, target={PriorityTarget}, " +
                   $"heal={HealPriority:F1}, buff={BuffPriority:F1}, defensive={DefensiveStance})";
        }
    }
}
