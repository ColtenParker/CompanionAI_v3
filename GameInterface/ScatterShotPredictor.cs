using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components.ProjectileAttack;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Logging;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Enums;
using Kingmaker.UnitLogic.Abilities.Components;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    /// Predicts who a ranged burst or scatter shot hits, using the same geometry as the game's own scatter preview
    /// (AbilityProjectileAttackLineHelper.GetOrientedPattern): the shot leaves from the caster's best shooting cell,
    /// every bullet picks one of five one-cell lines (LeftFar, LeftClose, Main, RightClose, RightFar) that run
    /// through the aim cell to max range, and cells the shot cannot reach (line of sight, height) are skipped.
    /// Line chances come from RuleCalculateScatterShotHitDirectionProbability (main = half the effective BS, near
    /// lines share the rest of BS, far lines share what BS leaves; shots after the first carry recoil).
    ///
    /// Along each line the bullets are followed through every unit they meet (see WalkLine): misses and dodges
    /// carry on, hits carry on while the weapon's overpenetration lasts, at reduced damage. So a unit in front
    /// shields what is behind it only as far as the game's rules say it does, for allies and enemies alike.
    /// </summary>
    public static class ScatterShotPredictor
    {
        /// <summary>Most expected bullets reaching allies, over the whole burst, that we accept.</summary>
        public const float MaxExpectedAllyHits = 0.3f;

        /// <summary>Dodge modifier the game applies against scatter shots (RulePerformAttackRoll.TryDodge).</summary>
        private const int ScatterDodgePenalty = 10;

        /// <summary>How far around the target, in cells, to look for an aim point that spares allies.</summary>
        private const int AimSearchRadius = 2;

        /// <summary>An aim point must still put at least this share of the straight shot's bullets on the target,
        /// so the shot fired is close to the shot that was planned and valued.</summary>
        private const float MinShareOfStraightShot = 0.5f;

        public struct Forecast
        {
            public bool Valid;
            public Vector3 AimPoint;
            /// <summary>Expected bullets that land on the intended target, in full-damage bullets (one that has
            /// passed through another unit counts for its reduced share).</summary>
            public float TargetHits;
            /// <summary>Expected bullets that reach the intended target before its own dodge or the hit roll:
            /// the burst's worth in single shots, for damage estimates that apply hit chance separately.</summary>
            public float TargetReach;
            /// <summary>Expected bullets that land on any enemy, the target included.</summary>
            public float EnemyHits;
            /// <summary>Expected bullets that reach an ally, summed over allies, before the ally's own hit roll.</summary>
            public float AllyExposure;
            public int Bullets;

            public bool IsSafe => Valid && AllyExposure <= MaxExpectedAllyHits;

            public override string ToString() =>
                Valid ? $"bullets={Bullets}, target={TargetHits:F2}, enemies={EnemyHits:F2}, allyExposure={AllyExposure:F2}" : "invalid";
        }

        /// <summary>True for ranged burst and scatter shots, whose spread lines can hit allies. Melee bursts are a
        /// different mechanic, and controlled scatter makes allies on the lines automatic misses.</summary>
        public static bool AppliesTo(AbilityData ability)
        {
            if (ability == null || ability.IsMelee) return false;
            if (!ability.IsBurstAttack && !ability.IsScatter) return false;
            return !(Data.BlueprintCache.GetOrCache(ability)?.ControlledScatter ?? false);
        }

        /// <summary>Forecast for the game's own aim when a unit is targeted: the first of its cells the shooter
        /// can see directly.</summary>
        public static Forecast ForUnitTarget(AbilityData ability, BaseUnitEntity caster, Vector3 fromPosition,
            BaseUnitEntity target)
        {
            try
            {
                var casterNode = fromPosition.GetNearestNodeXZ() as CustomGridNodeBase;
                if (casterNode == null || target == null) return default;
                return Evaluate(ability, caster, casterNode, AimNodeFor(casterNode, target), target, null);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[ScatterAim] unit forecast failed for {ability?.Name}");
                return default;
            }
        }

        /// <summary>Forecast for a shot aimed at a point on the ground.</summary>
        public static Forecast ForPoint(AbilityData ability, BaseUnitEntity caster, Vector3 fromPosition,
            Vector3 aimPoint, BaseUnitEntity intendedTarget = null)
        {
            try
            {
                var casterNode = fromPosition.GetNearestNodeXZ() as CustomGridNodeBase;
                var aimNode = aimPoint.GetNearestNodeXZUnwalkable();
                return Evaluate(ability, caster, casterNode, aimNode, intendedTarget, null);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[ScatterAim] point forecast failed for {ability?.Name}");
                return default;
            }
        }

        /// <summary>
        /// Adds to <paramref name="into"/>, for every cell on the five lines of a burst aimed at <paramref name="target"/>
        /// from <paramref name="fromPosition"/>, the expected bullets of the whole burst whose line runs through that cell
        /// (same geometry and line chances as Evaluate, before any unit on the line stops or dodges them). It answers
        /// "how many of this shot's bullets would a unit standing there be in the way of", for cells nobody stands on yet.
        /// Returns false when the shot cannot be read.
        /// </summary>
        public static bool AddLaneExposure(AbilityData ability, BaseUnitEntity caster, Vector3 fromPosition,
            BaseUnitEntity target, Dictionary<CustomGridNodeBase, float> into)
        {
            try
            {
                var casterNode = fromPosition.GetNearestNodeXZ() as CustomGridNodeBase;
                if (casterNode == null || target == null || into == null) return false;
                var aimNode = AimNodeFor(casterNode, target);
                if (!TryReadShot(ability, casterNode, aimNode, out var shootNode, out var lines, out float stepHeight)) return false;

                // Only cells short of the target: past it, the target stops most bullets (WalkLine), and the far side
                // is where a melee unit should go.
                float targetDist = float.MaxValue;
                foreach (var node in target.GetOccupiedNodes())
                    if (node != null) targetDist = Math.Min(targetDist, Vector3.Distance(shootNode.Vector3Position, node.Vector3Position));

                var weights = Weights.For(caster, ability);
                for (int line = 0; line < 5; line++)
                {
                    float lineChance = weights.First[line] + weights.Later[line] * (weights.Bullets - 1);
                    if (lineChance <= 0f || lines[line] == null) continue;
                    foreach (var node in lines[line])
                    {
                        if (node == null || node == shootNode) continue;
                        if (Vector3.Distance(shootNode.Vector3Position, node.Vector3Position) >= targetDist) break;
                        // The cells the shot cannot reach (line of sight, height), skipped as UnitsOnLine skips them.
                        if (!AbilityProjectileAttackLineHelper.IsNodeAffected((Kingmaker.UnitLogic.Abilities.Components.Base.IAbilityDataProviderForPattern)(object)ability, shootNode, node, stepHeight)) continue;
                        into.TryGetValue(node, out float sum);
                        into[node] = sum + lineChance;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[ScatterAim] lane exposure failed for {ability?.Name}");
                return false;
            }
        }

        /// <summary>The game's own aim when a unit is targeted: the first of its cells the shooter can see directly.</summary>
        private static CustomGridNodeBase AimNodeFor(CustomGridNodeBase casterNode, BaseUnitEntity target)
        {
            foreach (var node in target.GetOccupiedNodes())
            {
                if (node != null && Kingmaker.View.Covers.LosCalculations.GetDirectLos(casterNode.Vector3Position, node.Vector3Position))
                    return node;
            }
            return target.Position.GetNearestNodeXZUnwalkable();
        }

        /// <summary>Same start cell, lines and height step as the game's scatter preview. False when the shot has no lines.</summary>
        private static bool TryReadShot(AbilityData ability, CustomGridNodeBase casterNode, CustomGridNodeBase aimNode,
            out CustomGridNodeBase shootNode, out List<CustomGridNodeBase>[] lines, out float stepHeight)
        {
            shootNode = null;
            lines = null;
            stepHeight = 0f;
            if (ability == null || casterNode == null || aimNode == null || aimNode == casterNode) return false;
            shootNode = ability.GetBestShootingPosition(casterNode, new TargetWrapper(aimNode.Vector3Position)) ?? casterNode;
            if (shootNode == aimNode) return false;
            lines = GridPatterns.CalcScatterShot(shootNode, aimNode, ability.RangeCells);
            if (lines == null || lines.Length != 5) return false;
            stepHeight = AbilityProjectileAttackLineHelper.GetStepHeightBetweenCells(shootNode, aimNode);
            return true;
        }

        private static readonly Dictionary<(AbilityData, BaseUnitEntity, Vector3), (bool found, Forecast best)> _aimCache =
            new Dictionary<(AbilityData, BaseUnitEntity, Vector3), (bool, Forecast)>();
        private static int _aimCacheFrame = -1;

        /// <summary>
        /// Looks at the cells in and around the target for an aim point whose lines spare allies and still put
        /// most of the straight shot's bullets into the target, for example the far edge of a large enemy.
        /// From the caster's own position, points the ability cannot be cast at (range, line of sight) are skipped.
        /// Returns false when no such point exists. Cached per frame.
        /// </summary>
        public static bool TryFindSafeAimPoint(AbilityData ability, BaseUnitEntity caster, Vector3 fromPosition,
            BaseUnitEntity target, out Forecast best)
        {
            best = default;
            if (ability == null || caster == null || target == null) return false;

            if (_aimCacheFrame != Time.frameCount)
            {
                _aimCache.Clear();
                _aimCacheFrame = Time.frameCount;
            }
            var key = (ability, target, fromPosition);
            if (_aimCache.TryGetValue(key, out var cached))
            {
                best = cached.best;
                return cached.found;
            }

            bool found = false;
            try
            {
                found = Search(ability, caster, fromPosition, target, out best);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[ScatterAim] aim search failed for {ability.Name}");
                best = default;
            }
            _aimCache[key] = (found, best);
            return found;
        }

        private static bool Search(AbilityData ability, BaseUnitEntity caster, Vector3 fromPosition,
            BaseUnitEntity target, out Forecast best)
        {
            best = default;
            var casterNode = fromPosition.GetNearestNodeXZ() as CustomGridNodeBase;
            if (casterNode == null) return false;

            var straight = ForUnitTarget(ability, caster, fromPosition, target);
            float minTargetHits = Math.Max(0.5f, straight.Valid ? straight.TargetHits * MinShareOfStraightShot : 0f);

            var candidates = new HashSet<CustomGridNodeBase>();
            foreach (var occupied in target.GetOccupiedNodes())
            {
                if (occupied == null) continue;
                for (int dx = -AimSearchRadius; dx <= AimSearchRadius; dx++)
                {
                    for (int dz = -AimSearchRadius; dz <= AimSearchRadius; dz++)
                    {
                        var node = GetNodeAt(occupied, dx, dz);
                        if (node != null && node != casterNode) candidates.Add(node);
                    }
                }
            }

            bool atCaster = (fromPosition - caster.Position).sqrMagnitude < 0.01f;
            var weights = Weights.For(caster, ability);
            float bestScore = float.MinValue;
            foreach (var node in candidates)
            {
                var forecast = Evaluate(ability, caster, casterNode, node, target, weights);
                if (!forecast.IsSafe || forecast.TargetHits < minTargetHits) continue;

                float score = forecast.TargetHits + (forecast.EnemyHits - forecast.TargetHits) * 0.8f
                    - forecast.AllyExposure * 4f;
                if (score <= bestScore) continue;

                // The cast check reads the live caster position, so it only applies when aiming from there;
                // the executor checks again at cast time from wherever the caster then stands.
                if (atCaster && !CombatAPI.CanUseAbilityOn(ability, new TargetWrapper(node.Vector3Position), out _))
                    continue;

                bestScore = score;
                best = forecast;
            }

            if (best.Valid && Main.IsDebugEnabled)
                Log.Engine.Debug($"[ScatterAim] {ability.Name} {caster.CharacterName}->{target.CharacterName}: aim ({best.AimPoint.x:F1},{best.AimPoint.z:F1}) {best} (straight: {straight})");
            return best.Valid;
        }

        private static readonly Dictionary<(AbilityData, BaseUnitEntity), float> _reachCache =
            new Dictionary<(AbilityData, BaseUnitEntity), float>();
        private static int _reachCacheFrame = -1;
        private static Vector3 _reachCachePos;

        /// <summary>
        /// How many single shots a ranged burst or scatter attack is worth against this target from where the
        /// caster stands now: the expected bullets reaching it, at least 1. 1 for any other attack (the game's
        /// damage prediction is per bullet for these, and already whole for melee bursts). Cached per frame.
        /// </summary>
        public static float ShotsWorth(AbilityData ability, BaseUnitEntity target)
        {
            if (ability == null || target == null || ability.IsMelee) return 1f;
            if (!ability.IsBurstAttack && !ability.IsScatter) return 1f;
            if (!(ability.Caster is BaseUnitEntity caster)) return 1f;

            if (_reachCacheFrame != Time.frameCount || (_reachCachePos - caster.Position).sqrMagnitude > 0.01f)
            {
                _reachCache.Clear();
                _reachCacheFrame = Time.frameCount;
                _reachCachePos = caster.Position;
            }
            if (_reachCache.TryGetValue((ability, target), out float cached)) return cached;

            var forecast = ForUnitTarget(ability, caster, caster.Position, target);
            float worth = forecast.Valid ? Math.Max(1f, forecast.TargetReach) : 1f;
            _reachCache[(ability, target)] = worth;
            return worth;
        }

        private static CustomGridNodeBase GetNodeAt(CustomGridNodeBase origin, int dx, int dz)
        {
            if (dx == 0 && dz == 0) return origin;
            if (!(origin.Graph is CustomGridGraph graph)) return null;
            int x = origin.XCoordinateInGrid + dx;
            int z = origin.ZCoordinateInGrid + dz;
            if (x < 0 || z < 0 || x >= graph.width || z >= graph.depth) return null;
            return graph.GetNode(x, z);
        }

        private static Forecast Evaluate(AbilityData ability, BaseUnitEntity caster, CustomGridNodeBase casterNode,
            CustomGridNodeBase aimNode, BaseUnitEntity intendedTarget, Weights weights)
        {
            var result = new Forecast { Valid = false };
            if (caster == null) return result;
            if (!TryReadShot(ability, casterNode, aimNode, out var shootNode, out var lines, out float stepHeight)) return result;

            if (weights == null) weights = Weights.For(caster, ability);
            var lineUnits = new List<BaseUnitEntity>[5];
            for (int i = 0; i < 5; i++) lineUnits[i] = UnitsOnLine(lines[i], ability, caster, shootNode, stepHeight);

            // Every bullet of the burst draws its line independently, so one walk per line with the line's
            // summed chance over all bullets gives the same expected values.
            for (int line = 0; line < 5; line++)
            {
                float lineChance = weights.First[line] + weights.Later[line] * (weights.Bullets - 1);
                if (lineChance <= 0f || lineUnits[line].Count == 0) continue;
                WalkLine(lineUnits[line], lineChance, ability, caster, intendedTarget, ref result);
            }

            result.Bullets = weights.Bullets;
            result.AimPoint = aimNode.Vector3Position;
            result.Valid = true;
            return result;
        }

        /// <summary>
        /// Follows the bullets down one line, the way AbilityProjectileAttackLine.CalculateHits does. Against each
        /// unit a bullet lands with the scatter hit chance (the hit-chance cap, RuleCalculateHitChanceBorder) times
        /// the chance the unit fails to dodge (its dodge, -10 against scatter). A bullet that misses or is dodged
        /// carries on unchanged; one that lands carries on only while its pass-through value
        /// (RuleCalculateOverpenetration) stays above zero, doing that percentage of its damage to later units.
        /// States are (chance the bullet is still flying, pass-through value; NotPierced before the first hit).
        /// Enemy hits are counted in full-damage bullets; ally exposure counts any bullet that reaches the ally.
        /// </summary>
        private static void WalkLine(List<BaseUnitEntity> units, float lineChance, AbilityData ability,
            BaseUnitEntity caster, BaseUnitEntity intendedTarget, ref Forecast result)
        {
            var states = _statesA;
            var next = _statesB;
            states.Clear();
            states.Add((lineChance, NotPierced));
            foreach (var unit in units)
            {
                float arrive = 0f, arriveWeighted = 0f;
                foreach (var st in states)
                {
                    arrive += st.chance;
                    arriveWeighted += st.chance * DamageShare(st.factor);
                }
                if (arrive < 0.001f) break;

                var info = UnitInfo(ability, caster, unit);
                bool ally = !unit.IsEnemy(caster);
                bool autoDodge = ally && (bool)unit.Features.AutoDodgeFriendlyFire;
                float land = autoDodge ? 0f : info.land;
                if (ally)
                {
                    if (!autoDodge) result.AllyExposure += arrive;
                }
                else
                {
                    float hit = arriveWeighted * land;
                    result.EnemyHits += hit;
                    if (unit == intendedTarget)
                    {
                        result.TargetHits += hit;
                        result.TargetReach += arriveWeighted;
                    }
                }

                next.Clear();
                foreach (var st in states)
                {
                    AddState(next, st.chance * (1f - land), st.factor);
                    int after = PassThroughAfter(st.factor, info);
                    if (after > 0) AddState(next, st.chance * land, after);
                }
                var swap = states;
                states = next;
                next = swap;
            }
        }

        // Reused by WalkLine (planning runs on the main thread only).
        private static readonly List<(float chance, int factor)> _statesA = new List<(float, int)>();
        private static readonly List<(float chance, int factor)> _statesB = new List<(float, int)>();

        private const int NotPierced = -1;

        private static float DamageShare(int factor) => factor == NotPierced ? 1f : Mathf.Clamp01(factor / 100f);

        private static void AddState(List<(float chance, int factor)> states, float chance, int factor)
        {
            if (chance <= 0f) return;
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i].factor != factor) continue;
                states[i] = (states[i].chance + chance, factor);
                return;
            }
            states.Add((chance, factor));
        }

        /// <summary>Pass-through value after a bullet lands on this unit, as RuleCalculateOverpenetration gives it.
        /// The first hit uses the rule itself (base value or the weapon's override, plus weapon penetration, minus
        /// the unit's armour; 0 for a unit that blocks overpenetration). A bullet already passing through loses the
        /// per-hit reduction and the unit's armour, except that a blocking unit leaves it unchanged (the rule
        /// returns before reducing it).</summary>
        private static int PassThroughAfter(int factor, UnitFacts info)
        {
            if (factor == NotPierced) return info.first;
            if (info.blocksOverpenetration) return factor;
            return Math.Max(0, factor - info.reductionPerHit - info.armor);
        }

        private struct UnitFacts
        {
            public float land;
            public int first, armor, reductionPerHit;
            public bool blocksOverpenetration;
        }

        private static readonly Dictionary<(AbilityData, BaseUnitEntity), UnitFacts> _unitCache =
            new Dictionary<(AbilityData, BaseUnitEntity), UnitFacts>();
        private static int _unitCacheFrame = -1;

        /// <summary>Per frame, per unit on a line: the chance a scatter bullet lands on it and how it affects a
        /// bullet's pass-through value.</summary>
        private static UnitFacts UnitInfo(AbilityData ability, BaseUnitEntity caster, BaseUnitEntity unit)
        {
            if (_unitCacheFrame != Time.frameCount)
            {
                _unitCache.Clear();
                _unitCacheFrame = Time.frameCount;
            }
            if (_unitCache.TryGetValue((ability, unit), out var cached)) return cached;

            var info = new UnitFacts();
            float hit = Rulebook.Trigger(new RuleCalculateHitChanceBorder(caster, unit, ability)).Result / 100f;
            float dodge = Math.Max(0, CombatAPI.EstimateDodgeChance(unit, caster, ability) - ScatterDodgePenalty) / 100f;
            info.land = Mathf.Clamp01(hit * (1f - Mathf.Clamp01(dodge)));
            if (!PiercingDisabled(ability))
            {
                var rule = Rulebook.Trigger(new RuleCalculateOverpenetration(caster, unit, ability));
                info.first = Math.Max(0, rule.OverpenetrationDamage?.OverpenetrationFactorPercents ?? 0);
                info.armor = CombatAPI.GetArmorAbsorption(unit);
                info.reductionPerHit = Kingmaker.Blueprints.Root.BlueprintWarhammerRoot.Instance.CombatRoot.OverpenetrationReductionPerHit;
                info.blocksOverpenetration = unit.HasMechanicFeature(MechanicsFeatureType.BlockOverpenetration);
            }
            _unitCache[(ability, unit)] = info;
            return info;
        }

        private static readonly AccessTools.FieldRef<WarhammerAbilityAttackDelivery, bool> _disableOverpenetration =
            AccessTools.FieldRefAccess<WarhammerAbilityAttackDelivery, bool>("m_DisableOverpenetration");
        private static readonly Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, bool> _piercingDisabled =
            new Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, bool>();

        /// <summary>The delivery switches overpenetration off for non-weapon attacks and when the blueprint says so
        /// (WarhammerAbilityAttackDelivery.DeliverScatter).</summary>
        private static bool PiercingDisabled(AbilityData ability)
        {
            var bp = ability.Blueprint;
            if (bp == null) return true;
            if (_piercingDisabled.TryGetValue(bp, out bool disabled)) return disabled;
            var delivery = bp.GetComponent<WarhammerAbilityAttackDelivery>();
            disabled = delivery == null || !delivery.IsWeaponAttack || _disableOverpenetration(delivery);
            _piercingDisabled[bp] = disabled;
            return disabled;
        }

        /// <summary>Bullet count and per-line chances for one caster and ability. The count comes from the game's
        /// burst rule (the equipped weapon's rate of fire plus modifiers). Shot 0 has no recoil; every later shot
        /// does, so two probability sets cover the whole burst.</summary>
        private sealed class Weights
        {
            public readonly int Bullets;
            public readonly float[] First;
            public readonly float[] Later;

            private static readonly Dictionary<(BaseUnitEntity, AbilityData), Weights> _cache =
                new Dictionary<(BaseUnitEntity, AbilityData), Weights>();
            private static int _cacheFrame = -1;

            /// <summary>Per-frame cache: position scoring evaluates many cells for the same caster.</summary>
            public static Weights For(BaseUnitEntity caster, AbilityData ability)
            {
                if (_cacheFrame != Time.frameCount)
                {
                    _cache.Clear();
                    _cacheFrame = Time.frameCount;
                }
                if (!_cache.TryGetValue((caster, ability), out var w))
                {
                    w = new Weights(caster, ability);
                    _cache[(caster, ability)] = w;
                }
                return w;
            }

            private Weights(BaseUnitEntity caster, AbilityData ability)
            {
                Bullets = Math.Max(1, ability.BurstAttacksCount);
                First = LineWeights(caster, ability, 0);
                Later = Bullets > 1 ? LineWeights(caster, ability, 1) : First;
            }
        }

        /// <summary>Chance per line, in the game's line order: LeftFar, LeftClose, Main, RightClose, RightFar.</summary>
        private static float[] LineWeights(BaseUnitEntity caster, AbilityData ability, int shotIndex)
        {
            var rule = Rulebook.Trigger(new RuleCalculateScatterShotHitDirectionProbability(caster, ability, shotIndex));
            float main = rule.ResultMainLine / 100f;
            float near = rule.ResultScatterNear / 100f / 2f;
            float far = rule.ResultScatterFar / 100f / 2f;
            return new[] { far, near, main, near, far };
        }

        /// <summary>Units a bullet on this line can meet, nearest first, each once, never the shooter; cells the
        /// shot cannot reach are skipped the way the game skips them.</summary>
        private static List<BaseUnitEntity> UnitsOnLine(List<CustomGridNodeBase> line, AbilityData ability,
            BaseUnitEntity caster, CustomGridNodeBase shootNode, float stepHeight)
        {
            var units = new List<BaseUnitEntity>();
            if (line == null) return units;
            foreach (var node in line)
            {
                if (node == null) continue;
                var nodeUnits = node.GetAllUnits(); // null for an empty cell
                if (nodeUnits == null || nodeUnits.Length == 0) continue;
                // Line of sight and height last: it is the expensive check, and only cells with units matter.
                if (!AbilityProjectileAttackLineHelper.IsNodeAffected((Kingmaker.UnitLogic.Abilities.Components.Base.IAbilityDataProviderForPattern)(object)ability, shootNode, node, stepHeight)) continue;
                foreach (var unit in nodeUnits)
                {
                    if (unit == null || unit == caster || !unit.IsConscious || units.Contains(unit)) continue;
                    if (!ability.IsValidTargetForAttack(unit)) continue;
                    units.Add(unit);
                    break;
                }
            }
            return units;
        }
    }
}
