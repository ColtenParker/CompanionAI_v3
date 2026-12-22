using System;
using System.Collections.Generic;
using System.Reflection;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    /// <summary>
    /// Detects enemies that heal themselves by killing their own wounded allies (e.g. the prologue boss's Devour).
    /// Detection is blueprint-structural, never by name: an ability that targets friends only and whose run-action
    /// tree contains both ContextActionKill and HealUnit is a "feed" ability.
    /// </summary>
    public static class EnemyFeedDetector
    {
        // Guards against self-referencing or absurdly deep action trees.
        private const int MAX_ACTION_DEPTH = 8;

        // Verdict per ability blueprint AssetGuid (blueprints are static, so this never needs invalidation).
        private static readonly Dictionary<string, bool> _abilityVerdicts = new Dictionary<string, bool>();

        // ActionList-typed fields per GameAction type, so nested branches (Conditional, ContextActionOnContextCaster, ...)
        // are found without hardcoding each wrapper type.
        private static readonly Dictionary<Type, FieldInfo[]> _actionListFields = new Dictionary<Type, FieldInfo[]>();

        // Per-unit verdict, invalidated when the unit's ability count changes.
        private static readonly Dictionary<string, (int abilityCount, bool isFeeder)> _unitVerdicts
            = new Dictionary<string, (int, bool)>();

        public static bool IsFeeder(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                var facts = unit.Abilities?.RawFacts;
                if (facts == null) return false;

                string unitKey = unit.UniqueId;
                int count = facts.Count;
                if (unitKey != null && _unitVerdicts.TryGetValue(unitKey, out var cached) && cached.abilityCount == count)
                    return cached.isFeeder;

                bool isFeeder = false;
                foreach (var fact in facts)
                {
                    if (IsFeedAbility(fact?.Blueprint))
                    {
                        isFeeder = true;
                        break;
                    }
                }

                if (unitKey != null) _unitVerdicts[unitKey] = (count, isFeeder);
                return isFeeder;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[FeedDetector] IsFeeder failed for {unit.CharacterName}");
                return false;
            }
        }

        /// <summary>True if any living enemy other than <paramref name="excluding"/> is a feeder.</summary>
        public static bool HasLivingFeeder(IEnumerable<BaseUnitEntity> enemies, BaseUnitEntity excluding)
        {
            if (enemies == null) return false;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy == excluding) continue;
                if (enemy.LifeState?.IsDead == true) continue;
                if (IsFeeder(enemy)) return true;
            }
            return false;
        }

        /// <summary>True when a feeder still has something to devour: another living enemy that is not itself a feeder.</summary>
        public static bool HasFood(BaseUnitEntity feeder, IEnumerable<BaseUnitEntity> enemies)
        {
            if (feeder == null || enemies == null) return false;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy == feeder) continue;
                if (enemy.LifeState?.IsDead == true) continue;
                if (!IsFeeder(enemy)) return true;
            }
            return false;
        }

        private static bool IsFeedAbility(BlueprintAbility bp)
        {
            if (bp == null) return false;
            if (!bp.CanTargetFriends || bp.CanTargetEnemies) return false;

            string guid = bp.AssetGuid?.ToString();
            if (guid != null && _abilityVerdicts.TryGetValue(guid, out bool cached))
                return cached;

            bool hasKill = false;
            bool hasHeal = false;
            ScanActions(BlueprintCache.GetCachedRunAction(bp)?.Actions, ref hasKill, ref hasHeal, 0);
            bool result = hasKill && hasHeal;

            if (guid != null) _abilityVerdicts[guid] = result;
            if (result) Log.Analysis.Debug($"[FeedDetector] Feed ability detected: {bp.name} ({guid})");
            return result;
        }

        private static void ScanActions(ActionList list, ref bool hasKill, ref bool hasHeal, int depth)
        {
            if (list?.Actions == null || depth > MAX_ACTION_DEPTH) return;

            foreach (var action in list.Actions)
            {
                if (action == null) continue;

                if (action is ContextActionKill) hasKill = true;
                else if (action is HealUnit) hasHeal = true;

                if (hasKill && hasHeal) return;

                foreach (var field in GetActionListFields(action.GetType()))
                {
                    ScanActions(field.GetValue(action) as ActionList, ref hasKill, ref hasHeal, depth + 1);
                    if (hasKill && hasHeal) return;
                }
            }
        }

        private static FieldInfo[] GetActionListFields(Type actionType)
        {
            if (_actionListFields.TryGetValue(actionType, out var cached)) return cached;

            var found = new List<FieldInfo>();
            foreach (var field in actionType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (typeof(ActionList).IsAssignableFrom(field.FieldType)) found.Add(field);
            }

            var result = found.ToArray();
            _actionListFields[actionType] = result;
            return result;
        }
    }
}
