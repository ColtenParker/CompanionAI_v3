using System;
using System.Collections.Generic;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>Expected outcome of one cast, summed over every creature it would hit.</summary>
    public struct DamageEstimate
    {
        /// <summary>The game produced per-target data; false = caller should fall back to its own estimate.</summary>
        public bool Valid;
        /// <summary>Expected damage to enemies, each capped at the enemy's remaining HP (overkill is wasted).</summary>
        public float EnemyDamage;
        /// <summary>Expected damage to enemies without the HP cap (what the hits would roll, for comparing with logs).</summary>
        public float RawEnemyDamage;
        /// <summary>Expected damage to allies (not capped).</summary>
        public float AllyDamage;
        public int EnemiesHit;
        public int AlliesHit;
        /// <summary>Sum over enemies of the chance the cast kills them (expected kills).</summary>
        public float ExpectedKills;
        /// <summary>Per-target breakdown for logs: "Name avg×hits".</summary>
        public string Breakdown;
    }

    /// <summary>
    /// Expected damage of a cast from the game's own per-target preview (AbilityDataHelper.GatherAffectedTargetsData,
    /// the data the targeting UI shows). Accounts for what a per-primary-target estimate misses:
    ///  - each creature's own armour/resistance (damage is predicted per creature, not copied from the primary target);
    ///  - side-of-pattern damage falloff (already in each creature's min/max);
    ///  - burst and scatter: expected projectile hits per creature from the pattern's cell probabilities
    ///    (already reduced for dodge and cover); the single-target prediction is per projectile;
    ///  - hit chance (dodge/parry/cover) for single shots and area attacks;
    ///  - overkill: damage beyond an enemy's remaining HP is not counted.
    /// </summary>
    public static class AoEDamageEstimator
    {
        private static readonly List<AbilityTargetUIData> _targets = new List<AbilityTargetUIData>();

        // Same-frame cache: planners ask the same (ability, aim, caster position) several times per plan.
        private static int _cacheFrame = -1;
        private static readonly Dictionary<(AbilityData, Vector3, Vector3), DamageEstimate> _cache =
            new Dictionary<(AbilityData, Vector3, Vector3), DamageEstimate>();

        public static DamageEstimate Estimate(AbilityData ability, BaseUnitEntity target, Vector3 casterPosition, bool withBreakdown = false)
        {
            if (ability == null || target == null) return default;
            return Estimate(ability, new TargetWrapper(target), target.Position, casterPosition, withBreakdown);
        }

        public static DamageEstimate Estimate(AbilityData ability, Vector3 point, Vector3 casterPosition, bool withBreakdown = false)
        {
            if (ability == null) return default;
            return Estimate(ability, new TargetWrapper(point), point, casterPosition, withBreakdown);
        }

        /// <summary>Estimate for a planned action's target (unit or point).</summary>
        public static DamageEstimate Estimate(AbilityData ability, TargetWrapper aim, Vector3 casterPosition, bool withBreakdown = false)
        {
            if (ability == null || aim == null) return default;
            return Estimate(ability, aim, aim.Point, casterPosition, withBreakdown);
        }

        private static DamageEstimate Estimate(AbilityData ability, TargetWrapper aim, Vector3 aimPos, Vector3 casterPosition, bool withBreakdown)
        {
            if (Time.frameCount != _cacheFrame)
            {
                _cache.Clear();
                _cacheFrame = Time.frameCount;
            }
            var key = (ability, aimPos, casterPosition);
            if (!withBreakdown && _cache.TryGetValue(key, out var cached)) return cached;

            var result = Compute(ability, aim, casterPosition, withBreakdown);
            if (!withBreakdown) _cache[key] = result;
            return result;
        }

        private static DamageEstimate Compute(AbilityData ability, TargetWrapper aim, Vector3 casterPosition, bool withBreakdown)
        {
            var result = default(DamageEstimate);
            var caster = ability.Caster as BaseUnitEntity;
            if (caster == null) return result;

            try
            {
                var pattern = ability.GetPattern(aim, casterPosition);
                _targets.Clear();
                ability.GatherAffectedTargetsData(in pattern, casterPosition, aim, in _targets,
                    pattern.IsEmpty ? aim.Entity : null);
                if (_targets.Count == 0) return result;

                bool scatter = !pattern.IsEmpty && ability.IsScatter && !ability.IsAOE;
                bool burst = !scatter && !ability.IsAOE && ability.BurstAttacksCount > 1;
                var sb = withBreakdown ? new StringBuilder() : null;

                foreach (var data in _targets)
                {
                    if (!(data.Target is BaseUnitEntity unit) || unit == caster) continue;
                    if (!unit.IsConscious) continue;

                    float avg = (data.MinDamage + data.MaxDamage) * 0.5f;
                    if (avg <= 0f) continue;

                    float hits = scatter ? ExpectedPelletHits(pattern, unit)
                        : burst ? ExpectedBurstHits(data)
                        : HitFraction(data);
                    if (hits <= 0f) continue;

                    float expected = avg * hits;
                    bool isEnemy = unit.IsEnemy(caster);
                    if (isEnemy)
                    {
                        int hp = CombatAPI.GetActualHP(unit);
                        result.EnemyDamage += hp > 0 ? Mathf.Min(expected, hp) : expected;
                        result.RawEnemyDamage += expected;
                        result.EnemiesHit++;
                        result.ExpectedKills += KillChance(data, hits, hp);
                    }
                    else if (unit.IsAlly(caster))
                    {
                        result.AllyDamage += expected;
                        result.AlliesHit++;
                    }

                    sb?.Append(unit.CharacterName).Append(' ').Append(avg.ToString("F0"))
                      .Append('x').Append(hits.ToString("F2")).Append(isEnemy ? "" : "(ally)").Append("; ");
                }

                result.Valid = result.EnemiesHit + result.AlliesHit > 0;
                result.Breakdown = sb?.ToString();
                return result;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[AoEDamage] Estimate failed for {ability.Name}");
                return default;
            }
        }

        /// <summary>
        /// Scatter shots (AbilityProjectileAttackLineHelper.GetOrientedPattern): five shot lines, one probability per
        /// pellet that it flies down each line. A cell's ProbabilitiesSum is the per-pellet average (after dodge and
        /// cover) summed over the lines through it, so × pellets gives expected pellet hits. The game's own
        /// scatter-shot AI sums the same cell values. Pellets stopped by a nearer creature are not subtracted.
        /// </summary>
        private static float ExpectedPelletHits(OrientedPatternData pattern, BaseUnitEntity unit)
        {
            float hits = 0f;
            foreach (var node in unit.GetOccupiedNodes())
            {
                if (node == null || !pattern.TryGet(node, out var cell)) continue;
                int perLine = cell.InitialProbabilities?.Length ?? 1;
                hits += cell.ProbabilitiesSum * Mathf.Max(1, perLine);
            }
            return hits;
        }

        /// <summary>
        /// Burst fire: per-bullet chances for this creature (percent). From the weapon path they already include
        /// dodge/parry/cover (HitWithAvoidanceChance set); from the pattern path they are raw, so apply dodge and cover.
        /// </summary>
        private static float ExpectedBurstHits(AbilityTargetUIData data)
        {
            var chances = data.BurstHitChances;
            if (chances == null || chances.Count == 0) return HitFraction(data) * Mathf.Max(1, data.BurstIndex);

            float sum = 0f;
            foreach (var c in chances) sum += Mathf.Max(0f, c);
            float hits = sum / 100f;
            if (data.HitWithAvoidanceChance <= 0f)
                hits *= (1f - Mathf.Clamp01(data.DodgeChance / 100f)) * (1f - Mathf.Clamp01(data.CoverChance / 100f));
            return hits;
        }

        /// <summary>Chance a single-shot or area attack lands (0-1). Area attacks the UI marks as always hitting
        /// report 100; a negative chance means no line of sight.</summary>
        private static float HitFraction(AbilityTargetUIData data)
        {
            float chance = data.HitWithAvoidanceChance;
            if (chance < 0f) return 0f;
            if (chance <= 0f && data.HitAlways) return 1f;
            return Mathf.Clamp01(chance / 100f);
        }

        /// <summary>Chance the cast kills: damage spread assumed uniform between min and max per hit.</summary>
        private static float KillChance(AbilityTargetUIData data, float hits, int hp)
        {
            if (hp <= 0) return 0f;
            float min = data.MinDamage * hits, max = data.MaxDamage * hits;
            float roll = max <= min ? (min >= hp ? 1f : 0f) : Mathf.Clamp01((max - hp) / (max - min));
            return roll * Mathf.Clamp01(hits);
        }
    }
}
