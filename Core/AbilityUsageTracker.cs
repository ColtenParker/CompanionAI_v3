using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    /// <summary>
    ///
    ///
    /// </summary>
    public static class AbilityUsageTracker
    {
        private static readonly Dictionary<string, Dictionary<string, int>> _usageByUnit
            = new Dictionary<string, Dictionary<string, int>>();

        private static readonly Dictionary<string, Dictionary<string, int>> _failedByUnit
            = new Dictionary<string, Dictionary<string, int>>();

        private const int DEFAULT_FRAME_WINDOW = 60;

        private const int FAILED_FRAME_WINDOW = 300;

        private const int CLEANUP_THRESHOLD = 900;

        public static void MarkUsed(string unitId, string abilityId)
        {
            if (string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(abilityId))
                return;

            if (!_usageByUnit.TryGetValue(unitId, out var abilities))
            {
                abilities = new Dictionary<string, int>();
                _usageByUnit[unitId] = abilities;
            }

            abilities[abilityId] = Time.frameCount;
            Log.Engine.Debug($"[UsageTracker] Marked: {abilityId} for unit {unitId} at frame {Time.frameCount}");
        }

        public static void MarkUsed(string unitId, AbilityData ability)
        {
            if (ability == null) return;
            string abilityId = GetAbilityId(ability);
            MarkUsed(unitId, abilityId);
        }

        public static bool WasUsedRecently(string unitId, string abilityId, int frameWindow = DEFAULT_FRAME_WINDOW)
        {
            if (string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(abilityId))
                return false;

            if (!_usageByUnit.TryGetValue(unitId, out var abilities))
                return false;

            if (!abilities.TryGetValue(abilityId, out int usedFrame))
                return false;

            int framesSince = Time.frameCount - usedFrame;
            bool wasRecent = framesSince <= frameWindow;

            if (wasRecent)
            {
                Log.Engine.Debug($"[UsageTracker] {abilityId} was used {framesSince} frames ago (within {frameWindow})");
            }

            return wasRecent;
        }

        public static bool WasUsedRecently(string unitId, AbilityData ability, int frameWindow = DEFAULT_FRAME_WINDOW)
        {
            if (ability == null) return false;
            string abilityId = GetAbilityId(ability);
            return WasUsedRecently(unitId, abilityId, frameWindow);
        }

        public static bool WasUsedOnTargetRecently(string unitId, string abilityId, string targetId, int frameWindow = DEFAULT_FRAME_WINDOW)
        {
            string pairKey = $"{abilityId}:{targetId}";
            return WasUsedRecently(unitId, pairKey, frameWindow);
        }

        public static void MarkUsedOnTarget(string unitId, string abilityId, string targetId)
        {
            string pairKey = $"{abilityId}:{targetId}";
            MarkUsed(unitId, pairKey);
        }

        public static void MarkUsedOnTarget(string unitId, AbilityData ability, string targetId)
        {
            if (ability == null) return;
            string abilityId = GetAbilityId(ability);
            MarkUsedOnTarget(unitId, abilityId, targetId);
        }

        public static void MarkFailed(string unitId, string abilityId)
        {
            if (string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(abilityId))
                return;

            if (!_failedByUnit.TryGetValue(unitId, out var abilities))
            {
                abilities = new Dictionary<string, int>();
                _failedByUnit[unitId] = abilities;
            }

            abilities[abilityId] = Time.frameCount;
            Log.Engine.Info($"[UsageTracker] ★ FAILED: {abilityId} for unit {unitId} at frame {Time.frameCount}");
        }

        public static void MarkFailed(string unitId, AbilityData ability)
        {
            if (ability == null) return;
            string abilityId = GetAbilityId(ability);
            MarkFailed(unitId, abilityId);
        }

        public static bool HasFailedRecently(string unitId, string abilityId, int frameWindow = FAILED_FRAME_WINDOW)
        {
            if (string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(abilityId))
                return false;

            if (!_failedByUnit.TryGetValue(unitId, out var abilities))
                return false;

            if (!abilities.TryGetValue(abilityId, out int failedFrame))
                return false;

            int framesSince = Time.frameCount - failedFrame;
            bool failedRecently = framesSince <= frameWindow;

            if (failedRecently)
            {
                Log.Engine.Debug($"[UsageTracker] {abilityId} FAILED {framesSince} frames ago (cooldown {frameWindow})");
            }

            return failedRecently;
        }

        public static bool HasFailedRecently(string unitId, AbilityData ability)
        {
            if (ability == null) return false;
            string abilityId = GetAbilityId(ability);
            return HasFailedRecently(unitId, abilityId);
        }

        public static string GetAbilityId(AbilityData ability)
        {
            if (ability == null) return "";
            return ability.Blueprint?.AssetGuid?.ToString() ?? ability.Name ?? "unknown";
        }

        public static void CleanupOldEntries()
        {
            int currentFrame = Time.frameCount;
            int cleanedCount = 0;

            foreach (var unitAbilities in _usageByUnit.Values)
            {
                var keysToRemove = unitAbilities
                    .Where(kvp => currentFrame - kvp.Value > CLEANUP_THRESHOLD)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in keysToRemove)
                {
                    unitAbilities.Remove(key);
                    cleanedCount++;
                }
            }

            var emptyUnits = _usageByUnit
                .Where(kvp => kvp.Value.Count == 0)
                .Select(kvp => kvp.Key)
                .ToList();

            foreach (var unitId in emptyUnits)
            {
                _usageByUnit.Remove(unitId);
            }

            foreach (var unitAbilities in _failedByUnit.Values)
            {
                var keysToRemove = unitAbilities
                    .Where(kvp => currentFrame - kvp.Value > CLEANUP_THRESHOLD)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in keysToRemove)
                {
                    unitAbilities.Remove(key);
                    cleanedCount++;
                }
            }

            var emptyFailedUnits = _failedByUnit
                .Where(kvp => kvp.Value.Count == 0)
                .Select(kvp => kvp.Key)
                .ToList();

            foreach (var unitId in emptyFailedUnits)
            {
                _failedByUnit.Remove(unitId);
            }

            if (cleanedCount > 0)
            {
                Log.Engine.Debug($"[UsageTracker] Cleaned up {cleanedCount} old entries");
            }
        }

        public static void ClearAll()
        {
            _usageByUnit.Clear();
            _failedByUnit.Clear();
            Log.Engine.Debug("[UsageTracker] All tracking cleared");
        }

        public static void ClearForUnit(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return;

            _usageByUnit.Remove(unitId);
            _failedByUnit.Remove(unitId);
            Log.Engine.Debug($"[UsageTracker] Cleared tracking for unit {unitId}");
        }

        public static string GetDebugStatus()
        {
            int totalUnits = _usageByUnit.Count;
            int totalAbilities = _usageByUnit.Values.Sum(d => d.Count);
            int failedUnits = _failedByUnit.Count;
            int failedAbilities = _failedByUnit.Values.Sum(d => d.Count);
            return $"[UsageTracker] Units: {totalUnits}, Abilities: {totalAbilities}, Failed: {failedAbilities}, Frame: {Time.frameCount}";
        }
    }
}
