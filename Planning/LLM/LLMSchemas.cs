// Planning/LLM/LLMSchemas.cs
using System;
using Newtonsoft.Json.Linq;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    ///
    ///
    /// </summary>
    internal static class LLMSchemas
    {
        private static readonly string[] AoeWeightValues = { "skip", "normal", "priority" };
        private static readonly string[] FocusFireValues = { "off", "normal", "heavy" };
        private static readonly string[] HealPriorityValues = { "suppress", "normal", "urgent" };
        private static readonly string[] BuffPriorityValues = { "skip", "normal", "heavy" };

        private static JObject _cachedChoiceSchema;
        private static int _cachedChoiceCount;

        private static JObject _cachedConfidenceSchema;
        private static int _cachedConfidenceCount;

        private static JObject StringEnum(string[] values)
        {
            var arr = new JArray();
            for (int i = 0; i < values.Length; i++) arr.Add(values[i]);
            return new JObject { ["type"] = "string", ["enum"] = arr };
        }

        private static JArray Required(params string[] names)
        {
            var arr = new JArray();
            for (int i = 0; i < names.Length; i++) arr.Add(names[i]);
            return arr;
        }

        public static JObject ScorerWeights(int enemyCount)
        {
            int maxTarget = Math.Max(0, enemyCount - 1);

            return new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["aoe_weight"] = StringEnum(AoeWeightValues),
                    ["focus_fire"] = StringEnum(FocusFireValues),
                    ["priority_target"] = new JObject
                    {
                        ["type"] = "integer",
                        ["minimum"] = -1,
                        ["maximum"] = maxTarget
                    },
                    ["heal_priority"] = StringEnum(HealPriorityValues),
                    ["buff_priority"] = StringEnum(BuffPriorityValues),
                    ["defensive_stance"] = new JObject { ["type"] = "boolean" },
                    ["reasoning"] = new JObject { ["type"] = "string" }
                },
                ["required"] = Required("aoe_weight", "focus_fire", "priority_target",
                    "heal_priority", "buff_priority", "defensive_stance")
            };
        }

        public static JObject JudgeChoice(int candidateCount, char[] choiceLabels)
        {
            if (_cachedChoiceSchema != null && _cachedChoiceCount == candidateCount)
                return _cachedChoiceSchema;

            int count = Math.Min(candidateCount, choiceLabels.Length);
            var labels = new JArray();
            for (int i = 0; i < count; i++) labels.Add(choiceLabels[i].ToString());

            _cachedChoiceSchema = new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["choice"] = new JObject { ["type"] = "string", ["enum"] = labels }
                },
                ["required"] = Required("choice")
            };
            _cachedChoiceCount = candidateCount;
            return _cachedChoiceSchema;
        }

        public static JObject JudgeConfidence(int candidateCount)
        {
            if (_cachedConfidenceSchema != null && _cachedConfidenceCount == candidateCount)
                return _cachedConfidenceSchema;

            _cachedConfidenceSchema = new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["ratios"] = new JObject
                    {
                        ["type"] = "array",
                        ["items"] = new JObject { ["type"] = "number" },
                        ["minItems"] = candidateCount,
                        ["maxItems"] = candidateCount
                    },
                    ["narration"] = new JObject { ["type"] = "string" }
                },
                ["required"] = Required("ratios", "narration")
            };
            _cachedConfidenceCount = candidateCount;
            return _cachedConfidenceSchema;
        }
    }
}
