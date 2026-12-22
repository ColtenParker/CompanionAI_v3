// Diagnostics/TrainingDataCollector.cs
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.LLM;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Diagnostics
{
    /// <summary>
    ///
    /// </summary>
    public static class TrainingDataCollector
    {
        private static readonly List<string> _buffer = new List<string>();

        public static int BufferCount => _buffer.Count;

        public static int TotalRecorded { get; private set; }

        public static void RecordTurn(
            string unitName, string role,
            string compactState,
            ScorerWeights weights,
            string planSummary,
            TurnState turnState)
        {
            if (turnState?.Unit == null) return;

            try
            {
                float apUsed = turnState.StartingAP - CombatAPI.GetCurrentAP(turnState.Unit);
                if (apUsed < 0) apUsed = 0;

                var entry = new JObject
                {
                    ["timestamp"] = DateTime.UtcNow.ToString("o"),
                    ["unit"] = unitName ?? "Unknown",
                    ["role"] = role ?? "Unknown",
                    ["state"] = compactState ?? "",
                    ["weights"] = weights != null ? JObject.FromObject(new
                    {
                        aoe_weight = weights.AoEWeight,
                        focus_fire = weights.FocusFire,
                        priority_target = weights.PriorityTarget,
                        heal_priority = weights.HealPriority,
                        buff_priority = weights.BuffPriority,
                        defensive_stance = weights.DefensiveStance
                    }) : new JObject(),
                    ["plan"] = planSummary ?? "",
                    ["actions"] = turnState.ActionCount,
                    ["ap_used"] = Math.Round(apUsed, 1),
                    ["attacked"] = turnState.HasAttackedThisTurn,
                    ["moved"] = turnState.HasMovedThisTurn
                };

                _buffer.Add(entry.ToString(Newtonsoft.Json.Formatting.None));
                TotalRecorded++;

                try
                {
                    string dir = Path.Combine(Main.ModPath, "training_data");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, $"combat_{DateTime.Now:yyyyMMdd}.jsonl");
                    File.AppendAllText(path, entry.ToString(Newtonsoft.Json.Formatting.None) + "\n");
                }
                catch { }
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Error(ex, $"[TrainingData] RecordTurn failed");
            }
        }

        public static void FlushToFile()
        {
            if (_buffer.Count == 0) return;

            try
            {
                string dir = Path.Combine(
                    Main.ModPath, "training_data");
                Directory.CreateDirectory(dir);

                string path = Path.Combine(dir, $"combat_{DateTime.Now:yyyyMMdd}.jsonl");
                File.AppendAllLines(path, _buffer);

                Log.Diagnostics.Info($"[TrainingData] Saved {_buffer.Count} entries to {path}");
                _buffer.Clear();
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Warn($"[TrainingData] FlushToFile failed: {ex.Message}");
            }
        }

        public static void Clear()
        {
            _buffer.Clear();
        }
    }
}
