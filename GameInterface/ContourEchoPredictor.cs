using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    /// Who an attack on a unit really hits, as the game itself would resolve it, for two mechanics the AI could not see:
    /// <list type="bullet">
    /// <item>Line abilities that stop at the first creature in their path (AbilityTargetsBetweenCastPositionAndPrimaryTarget
    /// with StopOnEncounteredTarget, e.g. the Zealot's Zealous Throw): the game's path pattern ends at that creature, so
    /// the units on the pattern are the ones hit, allies included.</item>
    /// <item>Contour effects around the hit (e.g. the Zealot's Thunderous Echo on every melee attack, throw, Shockwave):
    /// read from the game's own targeting preview (AbilityData.CollectContourPreview), which lists every creature in
    /// the contour cells, allies included, and is empty when the caster has no such effect.</item>
    /// </list>
    /// Generic: nothing here names a class or an ability.
    /// </summary>
    public static class ContourEchoPredictor
    {
        public struct Prediction
        {
            /// <summary>False when the game gave no answer (error, no position); callers then keep their old checks.</summary>
            public bool Valid;
            /// <summary>The intended target is not among the creatures the ability reaches (something is in the way).</summary>
            public bool TargetBlocked;
            /// <summary>Allies hit, directly or by the contour.</summary>
            public List<BaseUnitEntity> Allies;
            /// <summary>Most damage each ally in Allies would take (the game's prediction; contour damage is
            /// derived by the game from the cast's own predicted damage).</summary>
            public Dictionary<BaseUnitEntity, int> AllyDamage;
            /// <summary>Highest predicted damage of the cast on a creature it hits directly, set only when a contour is read
            /// (0 otherwise, or when the prediction failed: CombatAPI.GetDamagePrediction returns 0 then). A contour figure
            /// of 0 with this above 0 is taken as real. Not proof: the game also writes 0 when its own contour prediction
            /// throws (AbilityDataHelper.AddContourDamagePredict, which logs the exception to the game log).</summary>
            public int CastDamage;
            /// <summary>Enemies hit other than the intended target, directly or by the contour.</summary>
            public List<BaseUnitEntity> ExtraEnemies;

            public override string ToString() =>
                $"blocked={TargetBlocked}, allies=[{AllyNames()}], extraEnemies=[{Names(ExtraEnemies)}]";

            private string AllyNames()
            {
                if (Allies == null) return "";
                var parts = new List<string>();
                foreach (var a in Allies)
                    parts.Add(AllyDamage != null && AllyDamage.TryGetValue(a, out int d) ? $"{a.CharacterName} {d}dmg" : a.CharacterName);
                return string.Join(", ", parts);
            }

            private static string Names(List<BaseUnitEntity> units) =>
                units == null ? "" : string.Join(", ", units.ConvertAll(u => u.CharacterName));
        }

        // Answers depend only on the ability, the caster's cell and the target; positions do not change inside one
        // frame of planning, so a per-frame cache is safe and keeps position scoring cheap.
        private static int _cacheFrame = -1;
        private static readonly Dictionary<(AbilityData, BaseUnitEntity, CustomGridNodeBase), Prediction> _cache =
            new Dictionary<(AbilityData, BaseUnitEntity, CustomGridNodeBase), Prediction>();

        public static Prediction Predict(AbilityData ability, Vector3 casterPosition, BaseUnitEntity caster, BaseUnitEntity target)
        {
            if (ability == null || caster == null || target == null) return default;
            var casterNode = casterPosition.GetNearestNodeXZUnwalkable();
            if (casterNode == null) return default;

            if (_cacheFrame != Time.frameCount)
            {
                _cacheFrame = Time.frameCount;
                _cache.Clear();
            }
            var key = (ability, target, casterNode);
            if (_cache.TryGetValue(key, out var cached)) return cached;

            var result = Compute(ability, casterNode.Vector3Position, caster, target);
            _cache[key] = result;
            return result;
        }

        private static Prediction Compute(AbilityData ability, Vector3 casterPosition, BaseUnitEntity caster, BaseUnitEntity target)
        {
            var result = new Prediction
            {
                Allies = new List<BaseUnitEntity>(),
                ExtraEnemies = new List<BaseUnitEntity>(),
                AllyDamage = new Dictionary<BaseUnitEntity, int>()
            };
            try
            {
                var directHits = DirectHits(ability, casterPosition, caster, target, out bool blocked);
                result.TargetBlocked = blocked;
                foreach (var unit in directHits)
                    Sort(unit, caster, target, CombatAPI.GetDamagePrediction(ability, unit).MaxDamage, ref result);

                if (HasContourEffect(ability, caster))
                {
                    // Same inputs the game uses when it resolves the cast: the core is the ability's pattern
                    // (falling back to the target's cells when it has none), and every creature the ability hits is
                    // listed, so an action-level contour around each hit (Zealous Throw's own echo, Center=Target)
                    // is drawn around each of them, not only around the clicked target.
                    var targetWrapper = new TargetWrapper(target);
                    var pattern = ability.GetPattern(targetWrapper, casterPosition);
                    var core = new HashSet<CustomGridNodeBase>();
                    ContourDeliveryHelper.CollectCoreNodes(in pattern, target, target.CurrentUnwalkableNode, core);
                    var affected = new List<AbilityTargetUIData>();
                    // With the cast's predicted damage: contour damage such as Thunderous Echo is derived from it.
                    foreach (var hit in directHits)
                    {
                        var dmg = CombatAPI.GetDamagePrediction(ability, hit);
                        if (dmg.MaxDamage > result.CastDamage) result.CastDamage = dmg.MaxDamage;
                        affected.Add(new AbilityTargetUIData(ability, hit, casterPosition, hitAlways: true, 100f, 100f,
                            dmg.MinDamage, dmg.MaxDamage, 1, Math.Max(1, ability.BurstAttacksCount), null, 0f, 0f, 0f));
                    }
                    var cells = new List<CustomGridNodeBase>();
                    if (core.Count > 0)
                        ability.CollectContourPreview(new OrientedPatternData(core, target.CurrentUnwalkableNode),
                            casterPosition, targetWrapper, in cells, in affected);
                    foreach (var ui in affected)
                    {
                        if (!(ui.Target is BaseUnitEntity unit)) continue;
                        if (ui.IsContourTarget)
                        {
                            Sort(unit, caster, target, ui.MaxDamage, ref result);
                        }
                        else if (result.AllyDamage.ContainsKey(unit))
                        {
                            // A direct hit the contour also reaches: the game adds the contour damage to this entry.
                            result.AllyDamage[unit] = ui.MaxDamage;
                        }
                    }
                }
                result.Valid = true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[ContourEcho] prediction failed: {ability.Name} -> {target.CharacterName}");
                return default;
            }
            return result;
        }

        // Per frame: the caster's facts can change between turns (talents, buffs such as Focused Throw).
        private static int _providerFrame = -1;
        private static readonly Dictionary<AbilityData, bool> _hasContour = new Dictionary<AbilityData, bool>();

        /// <summary>
        /// Whether a contour effect can apply to this ability: a fact of the caster (AbilityDataHelper.CollectCasterContourProviders)
        /// or an action of the ability (CollectAbilityActionsContourProviders, mirrored: both branches of a Conditional,
        /// saving throws, one level of cast spell). Lets abilities without one skip the pattern and the preview.
        /// </summary>
        private static bool HasContourEffect(AbilityData ability, BaseUnitEntity caster)
        {
            if (_providerFrame != Time.frameCount)
            {
                _providerFrame = Time.frameCount;
                _hasContour.Clear();
            }
            if (_hasContour.TryGetValue(ability, out bool known)) return known;

            bool found = false;
            foreach (var component in caster.Facts.GetComponents<BlueprintComponent>())
            {
                if (component is IContourCoreProvider provider && provider.MatchesForPreview(ability)) { found = true; break; }
            }
            if (!found && ability.Blueprint != null)
            {
                foreach (var run in ability.Blueprint.GetComponents<AbilityEffectRunAction>())
                {
                    if (ActionsHaveContour(ability, run.Actions, 0)) { found = true; break; }
                }
            }
            _hasContour[ability] = found;
            return found;
        }

        private static bool ActionsHaveContour(AbilityData ability, ActionList actions, int castDepth)
        {
            if (actions?.Actions == null) return false;
            foreach (var action in actions.Actions)
            {
                switch (action)
                {
                    case Conditional c:
                        if (ActionsHaveContour(ability, c.IfTrue, castDepth) || ActionsHaveContour(ability, c.IfFalse, castDepth)) return true;
                        break;
                    case ContextActionSavingThrow st:
                        if (ActionsHaveContour(ability, st.Actions, castDepth)) return true;
                        break;
                    case ContextActionConditionalSaved cs:
                        if (ActionsHaveContour(ability, cs.Failed, castDepth) || ActionsHaveContour(ability, cs.Succeed, castDepth)) return true;
                        break;
                    case ContextActionCastSpell cast:
                        if (castDepth >= 1 || cast.Spell == null) break;
                        foreach (var run in cast.Spell.GetComponents<AbilityEffectRunAction>())
                            if (ActionsHaveContour(ability, run.Actions, castDepth + 1)) return true;
                        break;
                    default:
                        if (action is IContourProvider provider && provider.MatchesForPreview(ability)) return true;
                        break;
                }
            }
            return false;
        }

        /// <summary>
        /// Creatures the ability itself hits. For a line that stops at the first creature(s) in its path, the game's
        /// pattern ends there, so the creatures standing on it are the ones hit; otherwise just the target.
        /// </summary>
        private static List<BaseUnitEntity> DirectHits(AbilityData ability, Vector3 casterPosition, BaseUnitEntity caster,
            BaseUnitEntity target, out bool targetBlocked)
        {
            targetBlocked = false;
            var hits = new List<BaseUnitEntity>();
            if (!(ability.GetPatternSettings() is AbilityTargetsBetweenCastPositionAndPrimaryTarget))
            {
                hits.Add(target);
                return hits;
            }

            var pattern = ability.GetPattern(new TargetWrapper(target), casterPosition);
            if (pattern.IsEmpty)
            {
                hits.Add(target);
                return hits;
            }
            foreach (var node in pattern.Nodes)
            {
                var units = node.GetAllUnits();
                if (units == null) continue;
                foreach (var unit in units)
                {
                    if (unit == null || unit == caster || !unit.IsConscious || hits.Contains(unit)) continue;
                    hits.Add(unit);
                }
            }
            targetBlocked = !hits.Contains(target);
            return hits;
        }

        private static void Sort(BaseUnitEntity unit, BaseUnitEntity caster, BaseUnitEntity target, int damage, ref Prediction result)
        {
            if (unit == null || unit == caster || unit == target || !unit.IsConscious) return;
            if (caster.IsEnemy(unit))
            {
                if (!result.ExtraEnemies.Contains(unit)) result.ExtraEnemies.Add(unit);
            }
            else
            {
                if (!result.Allies.Contains(unit)) result.Allies.Add(unit);
                result.AllyDamage.TryGetValue(unit, out int sum);
                result.AllyDamage[unit] = sum + damage;
            }
        }
    }
}
