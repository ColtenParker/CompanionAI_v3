// Zero-allocation collection utilities replacing LINQ hot paths
using System;
using System.Collections.Generic;

namespace CompanionAI_v3.Core
{
    public static class CollectionHelper
    {
        public static T MaxBy<T>(IList<T> items, Func<T, float> scorer) where T : class
        {
            if (items == null || items.Count == 0) return null;

            T best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                float score = scorer(item);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MaxBy<T>(IList<T> items, Func<T, float> scorer, out float bestScore) where T : class
        {
            bestScore = float.MinValue;
            if (items == null || items.Count == 0) return null;

            T best = null;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                float score = scorer(item);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MinBy<T>(IList<T> items, Func<T, float> scorer) where T : class
        {
            if (items == null || items.Count == 0) return null;

            T best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                float score = scorer(item);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MaxByWithThreshold<T>(IList<T> items, Func<T, float> scorer, float minScore) where T : class
        {
            if (items == null || items.Count == 0) return null;

            T best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                float score = scorer(item);
                if (score >= minScore && score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MaxByWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer) where T : class
        {
            if (items == null || items.Count == 0) return null;

            T best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                if (!predicate(item)) continue;
                float score = scorer(item);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MaxByWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer, out float bestScore) where T : class
        {
            bestScore = float.MinValue;
            if (items == null || items.Count == 0) return null;

            T best = null;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                if (!predicate(item)) continue;
                float score = scorer(item);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MinByWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer) where T : class
        {
            if (items == null || items.Count == 0) return null;

            T best = null;
            float bestScore = float.MaxValue;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                if (!predicate(item)) continue;
                float score = scorer(item);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T MinByWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer, out float bestScore) where T : class
        {
            bestScore = float.MaxValue;
            if (items == null || items.Count == 0) return null;

            T best = null;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null) continue;
                if (!predicate(item)) continue;
                float score = scorer(item);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = item;
                }
            }
            return best;
        }

        public static T FirstOrDefault<T>(IList<T> items, Func<T, bool> predicate) where T : class
        {
            if (items == null) return null;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item != null && predicate(item))
                    return item;
            }
            return null;
        }

        public static int CountWhere<T>(IList<T> items, Func<T, bool> predicate)
        {
            if (items == null) return 0;

            int count = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null && predicate(items[i]))
                    count++;
            }
            return count;
        }

        public static bool Any<T>(IList<T> items, Func<T, bool> predicate)
        {
            if (items == null) return false;

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null && predicate(items[i]))
                    return true;
            }
            return false;
        }

        #region

        public static void FillWhere<T>(IList<T> items, List<T> output, Func<T, bool> predicate)
        {
            output.Clear();
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item != null && predicate(item))
                    output.Add(item);
            }
        }

        public static float SumWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer)
        {
            if (items == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item != null && predicate(item))
                    sum += scorer(item);
            }
            return sum;
        }

        public static float MinValueWhere<T>(IList<T> items, Func<T, bool> predicate, Func<T, float> scorer)
        {
            if (items == null) return float.MaxValue;
            float min = float.MaxValue;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item != null && predicate(item))
                {
                    float val = scorer(item);
                    if (val < min) min = val;
                }
            }
            return min;
        }

        #endregion
    }
}
