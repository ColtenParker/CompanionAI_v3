// Planning/LLM/LLMScorerCache.cs
using System.Collections.Generic;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Settings;
using CompanionAI_v3.GameInterface;

namespace CompanionAI_v3.Planning.LLM
{
    public static class LLMScorerCache
    {
        private static readonly Dictionary<long, ScorerWeights> _cache = new Dictionary<long, ScorerWeights>();

        public static int HitCount { get; private set; }

        public static int MissCount { get; private set; }

        public static int CacheSize => _cache.Count;

        private const int MAX_CACHE_SIZE = 100;

        /// <summary>
        ///
        /// </summary>
        public static long ComputeHash(Situation situation, AIRole role)
        {
            if (situation == null) return 0;

            long hash = 0;
            int shift = 0;

            // 1. Role (3 bits: 0-7)
            hash |= ((long)role & 0x7) << shift;
            shift += 3;

            // 2. HP bracket: 10% increments (4 bits: 0-10)
            int hpBracket = (int)(situation.HPPercent * 10f); // 0.0~1.0 → 0~10
            if (hpBracket < 0) hpBracket = 0;
            if (hpBracket > 10) hpBracket = 10;
            hash |= ((long)hpBracket & 0xF) << shift;
            shift += 4;

            // 3. Enemy count (4 bits: 0-15)
            int enemyCount = situation.Enemies?.Count ?? 0;
            if (enemyCount > 15) enemyCount = 15;
            hash |= ((long)enemyCount & 0xF) << shift;
            shift += 4;

            // 4. Hittable count (4 bits: 0-15)
            int hittable = situation.HittableEnemies?.Count ?? 0;
            if (hittable > 15) hittable = 15;
            hash |= ((long)hittable & 0xF) << shift;
            shift += 4;

            // 5. Enemy HP sum bracket (4 bits: 0-15)
            float enemyHpSum = 0f;
            if (situation.Enemies != null)
            {
                for (int i = 0; i < situation.Enemies.Count; i++)
                {
                    var enemy = situation.Enemies[i];
                    if (enemy?.LifeState?.IsConscious == true)
                    {
                        float maxHp = enemy.Health?.MaxHitPoints ?? 1;
                        float curHp = enemy.Health?.HitPointsLeft ?? 0;
                        enemyHpSum += (maxHp > 0) ? (curHp / maxHp) : 0f;
                    }
                }
            }
            int enemyHpBracket = (int)enemyHpSum;
            if (enemyHpBracket > 15) enemyHpBracket = 15;
            hash |= ((long)enemyHpBracket & 0xF) << shift;
            shift += 4;

            // 6. Ally critical: any ally HP < 30% (1 bit)
            bool allyCritical = false;
            if (situation.Allies != null)
            {
                for (int i = 0; i < situation.Allies.Count; i++)
                {
                    var ally = situation.Allies[i];
                    if (ally?.LifeState?.IsConscious == true)
                    {
                        float maxHp = ally.Health?.MaxHitPoints ?? 1;
                        float curHp = ally.Health?.HitPointsLeft ?? 0;
                        if (maxHp > 0 && (curHp / maxHp) < 0.3f)
                        {
                            allyCritical = true;
                            break;
                        }
                    }
                }
            }
            hash |= (allyCritical ? 1L : 0L) << shift;
            shift += 1;

            // 7. Needs reload (1 bit)
            hash |= (situation.NeedsReload ? 1L : 0L) << shift;
            shift += 1;

            // 8. Nearest enemy distance bucket (3 bits: 0-7, 5-tile increments)
            int distBucket = (int)(situation.NearestEnemyDistance / 5f);
            if (distBucket > 7) distBucket = 7;
            if (distBucket < 0) distBucket = 0;
            hash |= ((long)distBucket & 0x7) << shift;

            return hash;
        }

        public static bool TryGet(long hash, out ScorerWeights weights)
        {
            if (_cache.TryGetValue(hash, out weights))
            {
                HitCount++;
                return true;
            }
            MissCount++;
            weights = null;
            return false;
        }

        public static void Store(long hash, ScorerWeights weights)
        {
            if (weights == null) return;
            if (_cache.Count >= MAX_CACHE_SIZE) _cache.Clear();
            _cache[hash] = weights;
        }

        public static void Clear()
        {
            _cache.Clear();
            HitCount = 0;
            MissCount = 0;
        }
    }
}
