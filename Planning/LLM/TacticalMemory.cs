// Planning/LLM/TacticalMemory.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using Newtonsoft.Json;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public class TacticalMemoryEntry
    {
        [JsonProperty("hash")]
        public long EnemyCompositionHash;

        [JsonProperty("desc")]
        public string EnemyDescription;

        [JsonProperty("aoe")]
        public float AoEWeight;

        [JsonProperty("focus")]
        public float FocusFire;

        [JsonProperty("target")]
        public int PriorityTarget;

        [JsonProperty("heal")]
        public float HealPriority;

        [JsonProperty("buff")]
        public float BuffPriority;

        [JsonProperty("defensive")]
        public bool DefensiveStance;

        [JsonProperty("outcome")]
        public string Outcome;

        [JsonProperty("rounds")]
        public int Rounds;

        [JsonProperty("teamHP")]
        public float FinalTeamHP;

        [JsonProperty("time")]
        public string Timestamp;

        public void SetFromWeights(ScorerWeights w)
        {
            if (w == null) return;
            AoEWeight = w.AoEWeight;
            FocusFire = w.FocusFire;
            PriorityTarget = w.PriorityTarget;
            HealPriority = w.HealPriority;
            BuffPriority = w.BuffPriority;
            DefensiveStance = w.DefensiveStance;
        }
    }

    /// <summary>
    /// Cross-Combat Tactical Memory.
    /// </summary>
    public static class TacticalMemory
    {
        private static readonly List<TacticalMemoryEntry> _entries = new List<TacticalMemoryEntry>(50);
        private const int MAX_ENTRIES = 50;
        private const string FILENAME = "tactical_memory.json";
        private static string _filePath;
        private static bool _initialized;

        public static int EntryCount => _entries.Count;

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static void Initialize(string modPath)
        {
            if (_initialized) return;

            _filePath = Path.Combine(modPath, FILENAME);
            _initialized = true;

            try
            {
                if (File.Exists(_filePath))
                {
                    string json = File.ReadAllText(_filePath);
                    var loaded = JsonConvert.DeserializeObject<List<TacticalMemoryEntry>>(json);
                    if (loaded != null)
                    {
                        _entries.Clear();
                        _entries.AddRange(loaded);
                        Log.Planning.Info($"[TacticalMemory] Loaded {_entries.Count} entries from disk");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[TacticalMemory] Load failed");
            }
        }

        private static void SaveToFile()
        {
            if (string.IsNullOrEmpty(_filePath)) return;
            try
            {
                string json = JsonConvert.SerializeObject(_entries, Formatting.Indented);
                File.WriteAllText(_filePath, json);
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[TacticalMemory] Save failed");
            }
        }

        public static void Clear()
        {
            _entries.Clear();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static SortedDictionary<string, int> CountEnemies(List<BaseUnitEntity> enemies, bool includeDead = false)
        {
            var counts = new SortedDictionary<string, int>();
            if (enemies == null) return counts;
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] == null) continue;
                if (!includeDead && enemies[i].LifeState.IsDead) continue;
                string name = enemies[i].CharacterName ?? "Unknown";
                if (counts.ContainsKey(name))
                    counts[name]++;
                else
                    counts[name] = 1;
            }
            return counts;
        }

        private static long StableStringHash(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            long hash = 5381;
            for (int i = 0; i < s.Length; i++)
                hash = ((hash << 5) + hash) ^ s[i];
            return hash;
        }

        public static long ComputeEnemyHash(List<BaseUnitEntity> enemies, bool includeDead = false)
        {
            if (enemies == null || enemies.Count == 0) return 0;
            var counts = CountEnemies(enemies, includeDead);

            long hash = 17;
            foreach (var kvp in counts)
            {
                hash = hash * 31 + StableStringHash(kvp.Key);
                hash = hash * 31 + kvp.Value;
            }
            return hash;
        }

        public static string BuildEnemyDescription(List<BaseUnitEntity> enemies, bool includeDead = false)
        {
            if (enemies == null || enemies.Count == 0) return "none";
            var counts = CountEnemies(enemies, includeDead);

            var sb = new StringBuilder(64);
            bool first = true;
            foreach (var kvp in counts)
            {
                if (!first) sb.Append(',');
                sb.Append(kvp.Value).Append('x').Append(kvp.Key);
                first = false;
            }
            return sb.ToString();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static void RecordCombatEnd(
            List<BaseUnitEntity> enemies,
            ScorerWeights dominantWeights,
            bool isVictory,
            int rounds,
            float finalTeamHP)
        {
            if (!_initialized) return;
            if (enemies == null || enemies.Count == 0) return;
            if (dominantWeights == null || dominantWeights.IsDefault) return;

            var entry = new TacticalMemoryEntry
            {
                EnemyCompositionHash = ComputeEnemyHash(enemies, includeDead: true),
                EnemyDescription = BuildEnemyDescription(enemies, includeDead: true),
                Outcome = isVictory ? "win" : "loss",
                Rounds = rounds,
                FinalTeamHP = finalTeamHP,
                Timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
            };
            entry.SetFromWeights(dominantWeights);

            while (_entries.Count >= MAX_ENTRIES)
                _entries.RemoveAt(0);

            _entries.Add(entry);

            Log.Planning.Info($"[TacticalMemory] Recorded: {entry.EnemyDescription}, {entry.Outcome}, " +
                $"rounds={rounds}, teamHP={finalTeamHP:F0}%, entries={_entries.Count}");

            SaveToFile();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static List<TacticalMemoryEntry> Recall(List<BaseUnitEntity> enemies, int maxResults = 2)
        {
            var results = new List<TacticalMemoryEntry>(maxResults);
            if (!_initialized || _entries.Count == 0 || enemies == null) return results;

            long targetHash = ComputeEnemyHash(enemies, includeDead: true);

            for (int i = _entries.Count - 1; i >= 0 && results.Count < maxResults; i--)
            {
                if (_entries[i].EnemyCompositionHash == targetHash)
                    results.Add(_entries[i]);
            }

            if (results.Count >= maxResults) return results;

            string currentDesc = BuildEnemyDescription(enemies);
            var currentNames = new HashSet<string>();
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] != null && !enemies[i].LifeState.IsDead)
                    currentNames.Add(enemies[i].CharacterName ?? "Unknown");
            }

            for (int i = _entries.Count - 1; i >= 0 && results.Count < maxResults; i--)
            {
                if (_entries[i].EnemyCompositionHash == targetHash) continue;

                string desc = _entries[i].EnemyDescription;
                foreach (var name in currentNames)
                {
                    if (desc.Contains(name))
                    {
                        results.Add(_entries[i]);
                        break;
                    }
                }
            }

            return results;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static string FormatForPrompt(List<TacticalMemoryEntry> memories)
        {
            if (memories == null || memories.Count == 0) return null;

            var sb = new StringBuilder(128);
            for (int i = 0; i < memories.Count; i++)
            {
                var m = memories[i];
                sb.Append("PAST: vs ").Append(m.EnemyDescription);

                bool hasWeight = false;
                if (m.FocusFire != 1f) { sb.Append(", focus=").Append(m.FocusFire.ToString("F1")); hasWeight = true; }
                if (m.AoEWeight != 1f) { sb.Append(", aoe=").Append(m.AoEWeight.ToString("F1")); hasWeight = true; }
                if (m.PriorityTarget >= 0) { sb.Append(", target=").Append(m.PriorityTarget); hasWeight = true; }
                if (m.DefensiveStance) { sb.Append(", defensive"); hasWeight = true; }

                if (!hasWeight) sb.Append(", default weights");

                sb.Append(" (").Append(m.Rounds).Append(" rounds, ");
                sb.Append(m.Outcome).Append(' ').Append((int)m.FinalTeamHP).Append("%HP)");

                if (i < memories.Count - 1) sb.Append('\n');
            }

            return sb.ToString();
        }
    }
}
