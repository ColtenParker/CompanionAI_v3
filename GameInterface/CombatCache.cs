using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    ///
    ///
    ///
    /// </summary>
    public static class CombatCache
    {
        #region Cache Overflow Protection

        private const int MAX_DISTANCE_ENTRIES = 500;
        private const int MAX_TARGETING_ENTRIES = 1000;
        private const int MAX_HP_ENTRIES = 200;
        private const int MAX_HITCHANCE_ENTRIES = 500;

        private const string POINT_TARGET_PREFIX = "point_";

        private static int _peakDistance, _peakTargeting, _peakHP, _peakHitChance;

        #endregion

        #region Distance Cache

        private static readonly Dictionary<(string, string), float> _distanceCache = new Dictionary<(string, string), float>();

        public static int DistanceHits { get; private set; }

        public static int DistanceMisses { get; private set; }

        public static float GetDistanceInTiles(BaseUnitEntity a, BaseUnitEntity b)
        {
            if (a == null || b == null)
                return float.MaxValue;

            var key = GetDistanceKey(a.UniqueId, b.UniqueId);

            if (_distanceCache.TryGetValue(key, out float dist))
            {
                DistanceHits++;
                return dist;
            }

            DistanceMisses++;
            dist = CombatAPI.GetDistanceInTiles(a, b);
            _distanceCache[key] = dist;

            if (_distanceCache.Count > MAX_DISTANCE_ENTRIES)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatCache] Distance cache overflow ({_distanceCache.Count}), cleared");
                _distanceCache.Clear();
            }
            if (_distanceCache.Count > _peakDistance) _peakDistance = _distanceCache.Count;

            return dist;
        }

        public static float GetDistance(BaseUnitEntity a, BaseUnitEntity b)
        {
            return GetDistanceInTiles(a, b) * CombatAPI.GridCellSize;
        }

        private static (string, string) GetDistanceKey(string id1, string id2)
        {
            return string.CompareOrdinal(id1, id2) <= 0
                ? (id1, id2)
                : (id2, id1);
        }

        #endregion

        #region HP Percent Cache

        private static readonly Dictionary<string, float> _hpPercentCache = new Dictionary<string, float>();

        public static int HPHits { get; private set; }
        public static int HPMisses { get; private set; }

        public static float GetHPPercent(BaseUnitEntity unit)
        {
            if (unit == null) return 0f;

            string key = unit.UniqueId;
            if (_hpPercentCache.TryGetValue(key, out float cached))
            {
                HPHits++;
                return cached;
            }

            HPMisses++;
            float hp = CombatAPI.GetHPPercent(unit);
            _hpPercentCache[key] = hp;

            if (_hpPercentCache.Count > MAX_HP_ENTRIES)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatCache] HP cache overflow ({_hpPercentCache.Count}), cleared");
                _hpPercentCache.Clear();
            }
            if (_hpPercentCache.Count > _peakHP) _peakHP = _hpPercentCache.Count;

            return hp;
        }

        #endregion

        #region Hit Chance Cache

        private static readonly Dictionary<(string, string), CombatAPI.HitChanceInfo> _hitChanceCache
            = new Dictionary<(string, string), CombatAPI.HitChanceInfo>();

        public static int HitChanceHits { get; private set; }
        public static int HitChanceMisses { get; private set; }

        public static CombatAPI.HitChanceInfo GetHitChance(
            AbilityData ability, BaseUnitEntity attacker, BaseUnitEntity target)
        {
            if (ability == null || attacker == null || target == null)
                return null;

            string abilityKey = ability.Blueprint?.name ?? "unknown";
            string targetKey = target.UniqueId;
            var key = (abilityKey, targetKey);

            if (_hitChanceCache.TryGetValue(key, out var cached))
            {
                HitChanceHits++;
                return cached;
            }

            HitChanceMisses++;
            var result = CombatAPI.GetHitChance(ability, attacker, target);
            if (result != null)
            {
                _hitChanceCache[key] = result;

                if (_hitChanceCache.Count > MAX_HITCHANCE_ENTRIES)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatCache] HitChance cache overflow ({_hitChanceCache.Count}), cleared");
                    _hitChanceCache.Clear();
                }
                if (_hitChanceCache.Count > _peakHitChance) _peakHitChance = _hitChanceCache.Count;
            }
            return result;
        }

        #endregion

        #region Targeting Cache

        private static readonly Dictionary<(string, string), (bool canUse, string reason)> _targetingCache = new Dictionary<(string, string), (bool, string)>();

        public static int TargetingHits { get; private set; }

        public static int TargetingMisses { get; private set; }

        public static bool CanUseAbilityOn(AbilityData ability, TargetWrapper target, out string reason)
        {
            if (ability == null || target == null)
            {
                reason = "Null parameter";
                return false;
            }

            string abilityId = ability.UniqueId ?? ability.Blueprint?.name ?? "unknown";
            string targetId = target.Entity?.UniqueId ?? $"{POINT_TARGET_PREFIX}{target.Point.x:F1}_{target.Point.z:F1}";
            var key = (abilityId, targetId);

            if (_targetingCache.TryGetValue(key, out var cached))
            {
                TargetingHits++;
                reason = cached.reason;
                return cached.canUse;
            }

            TargetingMisses++;
            bool canUse = CombatAPI.CanUseAbilityOn(ability, target, out reason);
            _targetingCache[key] = (canUse, reason);

            if (_targetingCache.Count > MAX_TARGETING_ENTRIES)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatCache] Targeting cache overflow ({_targetingCache.Count}), cleared");
                _targetingCache.Clear();
            }
            if (_targetingCache.Count > _peakTargeting) _peakTargeting = _targetingCache.Count;

            return canUse;
        }

        #endregion

        #region Cache Management

        public static void ClearAll()
        {
            int distCount = _distanceCache.Count;
            int targetCount = _targetingCache.Count;
            int hpCount = _hpPercentCache.Count;
            int hitChanceCount = _hitChanceCache.Count;

            _distanceCache.Clear();
            _targetingCache.Clear();
            _hpPercentCache.Clear();
            _hitChanceCache.Clear();
            CombatAPI.ClearWeaponRangeCache();
            CombatAPI.ClearDamagingAoECache();
            CombatAPI.ClearEnemyThreatRangeCache();

            if (DistanceHits + DistanceMisses > 0 || TargetingHits + TargetingMisses > 0
                || HPHits + HPMisses > 0 || HitChanceHits + HitChanceMisses > 0)
            {
                float distHitRate = DistanceHits + DistanceMisses > 0
                    ? (float)DistanceHits / (DistanceHits + DistanceMisses) * 100f
                    : 0f;
                float targetHitRate = TargetingHits + TargetingMisses > 0
                    ? (float)TargetingHits / (TargetingHits + TargetingMisses) * 100f
                    : 0f;
                float hpHitRate = HPHits + HPMisses > 0
                    ? (float)HPHits / (HPHits + HPMisses) * 100f
                    : 0f;
                float hitChanceHitRate = HitChanceHits + HitChanceMisses > 0
                    ? (float)HitChanceHits / (HitChanceHits + HitChanceMisses) * 100f
                    : 0f;

                Log.Engine.Debug($"[CombatCache] Cleared: Distance({distCount}, peak={_peakDistance}, {distHitRate:F0}%), " +
                             $"Targeting({targetCount}, peak={_peakTargeting}, {targetHitRate:F0}%), " +
                             $"HP({hpCount}, peak={_peakHP}, {hpHitRate:F0}%), " +
                             $"HitChance({hitChanceCount}, peak={_peakHitChance}, {hitChanceHitRate:F0}%)");
            }

            ResetStats();
        }

        private static readonly List<(string, string)> _keysToRemove = new List<(string, string)>(32);

        public static void InvalidateTarget(BaseUnitEntity target)
        {
            if (target == null) return;

            var targetId = target.UniqueId;
            int invalidatedDist = 0;
            int invalidatedTarget = 0;

            _keysToRemove.Clear();
            foreach (var key in _distanceCache.Keys)
            {
                if (key.Item1 == targetId || key.Item2 == targetId)
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _distanceCache.Remove(_keysToRemove[i]);
                invalidatedDist++;
            }

            _keysToRemove.Clear();
            foreach (var key in _targetingCache.Keys)
            {
                if (key.Item2 == targetId || key.Item2.StartsWith(POINT_TARGET_PREFIX))
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _targetingCache.Remove(_keysToRemove[i]);
                invalidatedTarget++;
            }

            _hpPercentCache.Remove(targetId);

            int invalidatedHitChance = 0;
            _keysToRemove.Clear();
            foreach (var key in _hitChanceCache.Keys)
            {
                if (key.Item2 == targetId)
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _hitChanceCache.Remove(_keysToRemove[i]);
                invalidatedHitChance++;
            }

            if (invalidatedDist > 0 || invalidatedTarget > 0 || invalidatedHitChance > 0)
            {
                Log.Engine.Debug($"[CombatCache] Invalidated for {target.CharacterName}: " +
                             $"Distance={invalidatedDist}, Targeting={invalidatedTarget}, HP=1, HitChance={invalidatedHitChance}");
            }
        }

        public static void InvalidateCaster(BaseUnitEntity caster)
        {
            if (caster == null) return;

            var casterId = caster.UniqueId;
            int invalidated = 0;

            _keysToRemove.Clear();
            foreach (var key in _distanceCache.Keys)
            {
                if (key.Item1 == casterId || key.Item2 == casterId)
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _distanceCache.Remove(_keysToRemove[i]);
                invalidated++;
            }

            _hpPercentCache.Remove(casterId);

            int targetingCleared = _targetingCache.Count;
            _targetingCache.Clear();

            int hitChanceCleared = _hitChanceCache.Count;
            _hitChanceCache.Clear();

            if (invalidated > 0 || targetingCleared > 0 || hitChanceCleared > 0)
            {
                Log.Engine.Debug($"[CombatCache] Caster moved {caster.CharacterName}: cleared {invalidated} distance, {targetingCleared} targeting, {hitChanceCleared} hitChance");
            }
        }

        private static void ResetStats()
        {
            DistanceHits = 0;
            DistanceMisses = 0;
            TargetingHits = 0;
            TargetingMisses = 0;
            HPHits = 0;
            HPMisses = 0;
            HitChanceHits = 0;
            HitChanceMisses = 0;
            _peakDistance = 0;
            _peakTargeting = 0;
            _peakHP = 0;
            _peakHitChance = 0;
        }

        #endregion

        #region Debug

        public static string GetCacheStatus()
        {
            float distHitRate = DistanceHits + DistanceMisses > 0
                ? (float)DistanceHits / (DistanceHits + DistanceMisses) * 100f
                : 0f;
            float targetHitRate = TargetingHits + TargetingMisses > 0
                ? (float)TargetingHits / (TargetingHits + TargetingMisses) * 100f
                : 0f;

            float hpHitRate = HPHits + HPMisses > 0
                ? (float)HPHits / (HPHits + HPMisses) * 100f
                : 0f;
            float hitChanceHitRate = HitChanceHits + HitChanceMisses > 0
                ? (float)HitChanceHits / (HitChanceHits + HitChanceMisses) * 100f
                : 0f;

            return $"Distance: {_distanceCache.Count} ({distHitRate:F0}%), " +
                   $"Targeting: {_targetingCache.Count} ({targetHitRate:F0}%), " +
                   $"HP: {_hpPercentCache.Count} ({hpHitRate:F0}%), " +
                   $"HitChance: {_hitChanceCache.Count} ({hitChanceHitRate:F0}%)";
        }

        #endregion
    }
}
