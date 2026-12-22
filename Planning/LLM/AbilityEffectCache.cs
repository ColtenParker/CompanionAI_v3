// Planning/LLM/AbilityEffectCache.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public static class AbilityEffectCache
    {
        private const string FILENAME = "tactical_skill_cache.json";
        private const int SCHEMA_VERSION = 1;

        private static readonly Dictionary<string, string> _labels = new Dictionary<string, string>();
        private static bool _initialized;
        private static string _filePath;

        public static int LabelCount => _labels.Count;

        public static bool IsReady => _initialized;

        public static IEnumerator Initialize(string modPath)
        {
            if (_initialized) yield break;

            _filePath = Path.Combine(modPath, FILENAME);

            if (TryLoadFromDisk())
            {
                _initialized = true;
                Log.Planning.Info($"[AbilityEffectCache] Loaded {_labels.Count} labels from disk");
                yield break;
            }

            Log.Planning.Debug("[AbilityEffectCache] No cache file — building from AbilityDatabase");
            BuildFromDatabase();

            SaveToDisk();

            _initialized = true;
            Log.Planning.Info($"[AbilityEffectCache] Built {_labels.Count} labels");
        }

        public static string GetLabel(string abilityGuid)
        {
            if (string.IsNullOrEmpty(abilityGuid)) return "";
            return _labels.TryGetValue(abilityGuid, out string label) ? label : "";
        }

        public static void Clear()
        {
            _labels.Clear();
            _initialized = false;
        }

        // ═══════════════════════════════════════════════════════════
        // Internal: build / load / save
        // ═══════════════════════════════════════════════════════════

        private static void BuildFromDatabase()
        {
            int extracted = 0;
            int skipped = 0;

            foreach (var info in AbilityDatabase.GetAllInfos())
            {
                if (info == null || string.IsNullOrEmpty(info.Guid)) { skipped++; continue; }

                string label = AbilityEffectExtractor.ExtractFromInfo(info);
                if (!string.IsNullOrEmpty(label))
                {
                    _labels[info.Guid] = label;
                    extracted++;
                }
                else
                {
                    skipped++;
                }
            }

            Log.Planning.Debug($"[AbilityEffectCache] BuildFromDatabase: extracted={extracted}, skipped={skipped}");
        }

        private static bool TryLoadFromDisk()
        {
            if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath))
                return false;

            try
            {
                string json = File.ReadAllText(_filePath);
                var wrapper = JsonConvert.DeserializeObject<CacheFile>(json);

                if (wrapper == null || wrapper.SchemaVersion != SCHEMA_VERSION)
                {
                    Log.Planning.Debug("[AbilityEffectCache] Cache schema mismatch — rebuilding");
                    return false;
                }

                if (wrapper.Labels != null)
                {
                    _labels.Clear();
                    foreach (var kvp in wrapper.Labels)
                        _labels[kvp.Key] = kvp.Value;
                    return true;
                }

                Log.Planning.Debug("[AbilityEffectCache] Cache has null labels — rebuilding");
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[AbilityEffectCache] Load failed");
            }

            return false;
        }

        private static void SaveToDisk()
        {
            if (string.IsNullOrEmpty(_filePath)) return;

            try
            {
                var wrapper = new CacheFile
                {
                    SchemaVersion = SCHEMA_VERSION,
                    Labels = new Dictionary<string, string>(_labels)
                };
                string json = JsonConvert.SerializeObject(wrapper, Formatting.Indented);
                File.WriteAllText(_filePath, json);
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[AbilityEffectCache] Save failed");
            }
        }

        private class CacheFile
        {
            [JsonProperty("schemaVersion")]
            public int SchemaVersion { get; set; }

            [JsonProperty("labels")]
            public Dictionary<string, string> Labels { get; set; }
        }
    }
}
