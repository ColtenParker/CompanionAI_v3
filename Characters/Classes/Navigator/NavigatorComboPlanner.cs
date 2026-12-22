using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.View.Covers;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Planning.Planners;

namespace CompanionAI_v3.Characters.Navigator
{
    /// <summary>
    /// Navigator damage first. Cassia is an Officer/Grand Strategist on paper, but her Navigator powers out-damage
    /// her archetype, so they are planned before buffs. One damage power a turn: Lidless Stare (cone) or Immolate the
    /// Soul (line + soul burn), whichever shape does more damage to where the enemies stand. A second one only after
    /// Nothing But a Navigator this turn, whose point is reusing Navigator powers. Game rules that fix the order:
    ///  - Lidless Stare prevents any other attack this turn, so with two casts Immolate the Soul goes first.
    ///  - Both powers drop her movement to 0, so any move comes first.
    /// Turn order, one action per plan step (each marked ReplanAfter, so the next step is planned from where enemies
    /// actually ended up):
    ///  1. Pull (Point of Curiosity) or fear (Zone of Fear) when predicted to put more enemies in the cone.
    ///  2. Step in, if she has not moved, when a reachable tile clearly beats casting from here (expected damage from
    ///     the game's own damage preview). The caller plans buffs from here first, holding
    ///     back the casts' AP, while allies are still in range.
    ///  3. Waking Nightmare on enemies the casts can reach.
    ///  4. Nothing But a Navigator (her insanity: Navigator powers cost 1 AP less and can be reused this round; each use
    ///     hurts her and adds 3 bleeding) when the cast needs the discount, or hits 2+ enemies and her HP is high.
    ///  5. The damage power.
    /// No cast is aimed with an ally in its pattern.
    /// </summary>
    public static class NavigatorComboPlanner
    {
        internal const string LidlessStareGuid = "b932b545f5d8460ab562b0003294e775";
        internal const string ImmolateTheSoulGuid = "08767fbd714148ae88d5b1daf1dbc327";
        internal const string WakingNightmareGuid = "3db1b866b28e4256b359b89f45a6f38a";
        internal const string NothingButANavigatorGuid = "84927ce321304848a1e3ce85cd69d803";

        /// <summary>How much more expected damage counts as clearly better (5%).</summary>
        private const float DamageMargin = 1.05f;

        /// <summary>Insanity's self-damage is only worth it for casts hitting this many enemies (unless needed for AP).</summary>
        private const int MinInsanityHits = 2;

        /// <summary>Reachable tiles fully evaluated for the step-in (pre-ranked by enemies inside the powers' reach).</summary>
        private const int MaxStepCandidates = 24;

        /// <summary>HP Cassia needs to cast her insanity when the casts need the AP discount.</summary>
        private const float InsanityMinHP = 60f;
        /// <summary>HP Cassia needs to cast it only for the bigger turn (casts affordable anyway).</summary>
        private const float InsanityComfortHP = 80f;

        /// <summary>Knows Lidless Stare or Immolate the Soul.</summary>
        public static bool HasDamagePower(IEnumerable<Ability> abilities)
        {
            foreach (var ability in abilities)
            {
                string guid = ability?.Data?.Blueprint?.AssetGuid?.ToString();
                if (guid == LidlessStareGuid || guid == ImmolateTheSoulGuid) return true;
            }
            return false;
        }

        /// <param name="stepInReserveAP">Set when the result is a step-in move: the AP to keep for what follows it.
        /// The caller may plan buffs (cast from here, while allies are in range) before the move.</param>
        public static List<PlannedAction> PlanOpening(Situation situation, TurnState turnState, ref float remainingAP, out float stepInReserveAP)
        {
            stepInReserveAP = 0f;
            var unit = situation?.Unit;
            if (unit == null || !situation.HasLivingEnemies) return null;

            var insanity = DrawbackAbilityPlanner.FindAvailable(unit, NothingButANavigatorGuid);
            // Once active its discount is already in the game's AP costs, and casting it again only hurts her
            bool insanityUsed = turnState != null && turnState.HasUsedAbility(NothingButANavigatorGuid);
            bool insanityOk = insanity != null && !insanityUsed && situation.HPPercent >= InsanityMinHP;
            float discount = insanityOk ? 1f : 0f;

            // One damage power a turn unless her insanity is up (it exists to reuse Navigator powers)
            bool castDamage = turnState != null
                && (turnState.HasUsedAbility(LidlessStareGuid) || turnState.HasUsedAbility(ImmolateTheSoulGuid));
            if (castDamage && !insanityUsed) return null;

            var stare = Affordable(Find(situation.AvailableAttacks, LidlessStareGuid), remainingAP, discount);
            var immolate = Affordable(Find(situation.AvailableAttacks, ImmolateTheSoulGuid), remainingAP, discount);
            if (stare == null && immolate == null) return null;

            var enemies = Living(situation.Enemies);
            var here = BestCast(stare, immolate, unit, unit.Position, enemies, situation.Allies, discount);

            // 1. Pull/fear enemies into the cone, when that beats the best cast from here (cone or line)
            if (stare != null)
            {
                var displacement = NavigatorSetupPlanner.PlanDisplacement(situation, turnState, stare, here.Aim.Hits,
                    remainingAP - Cost(stare, discount), enemies);
                if (displacement != null)
                {
                    remainingAP -= displacement.APCost;
                    return new List<PlannedAction> { displacement };
                }
            }

            // 2. Step in: the casts drop her movement to 0, so this is the last chance to move
            var stepIn = PlanStepIn(situation, stare, immolate, enemies, remainingAP, discount, here, out float reserve);
            if (stepIn != null)
            {
                stepInReserveAP = reserve;
                return stepIn;
            }
            if (here.IsEmpty) return null;

            // 3. Waking Nightmare on what the cast can reach
            var nightmare = NavigatorSetupPlanner.PlanNightmare(situation, turnState, unit.Position,
                CombatAPI.GetAoERadius(here.Aim.Ability), remainingAP - here.Cost, enemies);
            if (nightmare != null)
            {
                remainingAP -= nightmare.APCost;
                return new List<PlannedAction> { nightmare };
            }

            // 4. Insanity before the damage cast
            if (insanityOk && (here.RawCost > remainingAP || (here.Aim.Hits >= MinInsanityHits && situation.HPPercent >= InsanityComfortHP)))
            {
                var insanityCast = Insanity(situation, insanity, here.Describe());
                if (insanityCast != null) return insanityCast;
            }

            // 5. The damage power. With two casts (insanity turns) Immolate the Soul goes first: Lidless Stare ends her attacks.
            var next = here.Aim;
            bool twoCasts = castDamage
                || (insanityUsed && stare != null && immolate != null && Cost(stare, 0f) + Cost(immolate, 0f) <= remainingAP);
            if (twoCasts && next.Ability == stare && immolate != null)
            {
                var line = BestAim(immolate, unit, unit.Position, enemies, situation.Allies);
                if (line.Ability != null) next = line;
            }
            float cost = CombatAPI.GetAbilityAPCost(next.Ability);
            if (cost > remainingAP) return null;

            remainingAP -= cost;
            Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: {next.Ability.Name} {next.Describe()} - casting before buffs");
            var cast = PlannedAction.Attack(next.Ability, next.Target, $"{next.Ability.Name} {next.Describe()}", cost);
            cast.ReplanAfter = true;
            return new List<PlannedAction> { cast };
        }

        /// <summary>A power aimed at a target, with its expected result from one caster position.</summary>
        private struct Aim
        {
            public AbilityData Ability;
            public BaseUnitEntity Target;
            public int Hits;
            /// <summary>Expected enemy damage from the game's preview; negative when the preview gave nothing.</summary>
            public float Damage;

            public string Describe() => Damage >= 0f ? $"on {Hits} enemies (~{Damage:F0} dmg)" : $"on {Hits} enemies";
        }

        /// <summary>The better of the two damage powers from one position, with its AP cost.</summary>
        private struct Cast
        {
            public Aim Aim;
            /// <summary>AP with the insanity discount (if she can take it).</summary>
            public float Cost;
            /// <summary>AP without the discount.</summary>
            public float RawCost;

            public bool IsEmpty => Aim.Ability == null;
            public string Describe() => IsEmpty ? "nothing" : $"{Aim.Ability.Name} {Aim.Describe()}";

            /// <summary>Expected damage decides when both have a preview, enemies hit otherwise.</summary>
            public bool BeatsClearly(Cast other) => Beats(Aim, other.Aim);
            public bool Ties(Cast other) => !BeatsClearly(other) && !other.BeatsClearly(this);
        }

        private static bool Beats(Aim a, Aim b)
        {
            if (b.Ability == null) return a.Ability != null;
            if (a.Ability == null) return false;
            if (a.Damage >= 0f && b.Damage >= 0f) return a.Damage > b.Damage * DamageMargin;
            return a.Hits > b.Hits;
        }

        /// <summary>Cone or line, whichever shape does more to where the enemies stand from here.</summary>
        private static Cast BestCast(AbilityData stare, AbilityData immolate, BaseUnitEntity unit, Vector3 from,
            List<BaseUnitEntity> enemies, List<BaseUnitEntity> allies, float discount)
        {
            var cone = stare != null ? BestAim(stare, unit, from, enemies, allies) : default;
            var line = immolate != null ? BestAim(immolate, unit, from, enemies, allies) : default;
            var best = Beats(line, cone) ? line : cone;
            if (best.Ability == null) return default;
            return new Cast { Aim = best, Cost = Cost(best.Ability, discount), RawCost = Cost(best.Ability, 0f) };
        }

        /// <summary>Best safe aim of a power from a position: no ally in the pattern (geometry and the game's preview).</summary>
        private static Aim BestAim(AbilityData power, BaseUnitEntity unit, Vector3 from, List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies)
        {
            var pattern = AoESafetyChecker.FindBestDirectionalAoETargetFromPosition(power, unit, from, enemies, allies, 1);
            if (pattern == null || !pattern.IsSafe || pattern.PrimaryTarget == null || pattern.EnemiesHit < 1) return default;

            var estimate = AoEDamageEstimator.Estimate(power, pattern.PrimaryTarget, from);
            if (estimate.Valid && estimate.AlliesHit > 0) return default;
            var aim = new Aim
            {
                Ability = power,
                Target = pattern.PrimaryTarget,
                Hits = estimate.Valid ? estimate.EnemiesHit : pattern.EnemiesHit,
                Damage = estimate.Valid ? estimate.EnemyDamage : -1f,
            };
            return aim.Hits >= 1 ? aim : default;
        }

        /// <summary>
        /// Move to the reachable tile whose casts clearly beat casting from here. Moves that provoke attacks or cross
        /// hazards are skipped, and the tile must see its targets. Ties go to the tile farther from the nearest enemy,
        /// then the shorter move. <paramref name="reserve"/>: AP for the cast and Waking Nightmare after the move.
        /// </summary>
        private static List<PlannedAction> PlanStepIn(Situation situation, AbilityData stare, AbilityData immolate,
            List<BaseUnitEntity> enemies, float remainingAP, float discount, Cast here, out float reserve)
        {
            reserve = 0f;
            var unit = situation.Unit;
            if (situation.IsExtraTurn || situation.CurrentMP <= 0f) return null;
            // Judged by an actual move: buffs planned before the step-in replan after each cast.
            if (situation.HasMovedThisTurn) return null;

            float reachTiles = Mathf.Max(stare != null ? CombatAPI.GetAoERadius(stare) : 0f,
                                         immolate != null ? CombatAPI.GetAoERadius(immolate) : 0f);
            if (reachTiles <= 0f) return null;

            var tiles = MovementAPI.FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0) return null;

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);
            var candidates = new List<KeyValuePair<CustomGridNodeBase, float>>();
            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                var node = cell.Node as CustomGridNodeBase;
                if (node == null || !cell.IsCanStand) continue;
                if (cell.ProvokedAttacks > 0 || cell.EnteredAoE > 0 || cell.StepsInsideDamagingAoE > 0) continue;
                if (!BattlefieldGrid.Instance.ValidateNode(unit, node)) continue;
                var pos = node.Vector3Position;
                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit)) continue;

                int inReach = 0;
                float nearest = float.MaxValue;
                foreach (var enemy in enemies)
                {
                    float d = CombatAPI.MetersToTiles(Vector3.Distance(pos, enemy.Position));
                    if (d <= reachTiles) inReach++;
                    if (d < nearest) nearest = d;
                }
                if (inReach == 0) continue;
                // Pre-rank: enemies within reach first, distance from the nearest enemy second
                candidates.Add(new KeyValuePair<CustomGridNodeBase, float>(node, inReach * 100f + nearest));
            }
            if (candidates.Count == 0)
            {
                if (here.IsEmpty)
                    Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: no reachable tile puts an enemy in reach of a Navigator power");
                return null;
            }
            candidates.Sort((a, b) => b.Value.CompareTo(a.Value));

            CustomGridNodeBase bestNode = null;
            var best = default(Cast);
            float bestNearest = 0f, bestMove = 0f;
            int evaluated = 0;
            foreach (var candidate in candidates)
            {
                if (evaluated >= MaxStepCandidates) break;
                evaluated++;
                var node = candidate.Key;
                var pos = node.Vector3Position;
                var combo = BestCast(stare, immolate, unit, pos, enemies, situation.Allies, discount);
                if (combo.IsEmpty || !CanSee(unit, node, combo.Aim.Target)) continue;

                float nearest = NearestTiles(enemies, pos);
                float move = Vector3.Distance(unit.Position, pos);
                bool better = combo.BeatsClearly(best)
                    || (combo.Ties(best) && (nearest > bestNearest + 0.5f
                        || (Mathf.Abs(nearest - bestNearest) <= 0.5f && move < bestMove)));
                if (!better) continue;
                bestNode = node;
                best = combo;
                bestNearest = nearest;
                bestMove = move;
            }

            if (bestNode == null || !best.BeatsClearly(here))
            {
                if (here.IsEmpty)
                    Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: no reachable tile gives a safe Navigator cast (checked {evaluated} tiles)");
                return null;
            }

            var nightmare = Find(situation.AvailableDebuffs, WakingNightmareGuid);
            reserve = Mathf.Min(remainingAP, best.RawCost + (nightmare != null ? CombatAPI.GetAbilityAPCost(nightmare) : 0f));
            var dest = bestNode.Vector3Position;
            TeamBlackboard.Instance?.ReserveMovePosition(dest);
            string versus = here.IsEmpty ? "nothing in reach here" : $"here: {here.Describe()}";
            Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: stepping to ({dest.x:F1},{dest.z:F1}) for {best.Describe()} " +
                $"({versus}; nearest enemy {bestNearest:F1}t, move {bestMove:F1}m)");
            var moveAction = PlannedAction.Move(dest, $"Step in for {best.Describe()}");
            moveAction.ReplanAfter = true;
            return new List<PlannedAction> { moveAction };
        }

        private static List<PlannedAction> Insanity(Situation situation, AbilityData insanity, string payoff)
        {
            if (!CombatAPI.CanUseAbilityOn(insanity, new Kingmaker.Utility.TargetWrapper(situation.Unit), out string why))
            {
                Log.Planning.Info($"[NavigatorCombo] Nothing But a Navigator blocked: {why}");
                return null;
            }
            Log.Planning.Info($"[NavigatorCombo] {situation.Unit.CharacterName}: Nothing But a Navigator first ({payoff}, HP {situation.HPPercent:F0}%, self-damage accepted)");
            var cast = PlannedAction.Buff(insanity, situation.Unit, $"Nothing But a Navigator for {payoff}", CombatAPI.GetAbilityAPCost(insanity));
            cast.ReplanAfter = true;
            return new List<PlannedAction> { cast };
        }

        private static float Cost(AbilityData power, float discount)
            => Mathf.Max(0f, CombatAPI.GetAbilityAPCost(power) - discount);

        private static AbilityData Affordable(AbilityData power, float remainingAP, float discount)
            => power != null && Cost(power, discount) <= remainingAP ? power : null;

        private static bool CanSee(BaseUnitEntity unit, CustomGridNodeBase from, BaseUnitEntity target)
        {
            if (!(target.Position.GetNearestNodeXZ() is CustomGridNodeBase targetNode)) return false;
            var los = LosCalculations.GetWarhammerLos(from, unit.SizeRect, targetNode, target.SizeRect);
            return los.CoverType != LosCalculations.CoverType.Invisible;
        }

        private static float NearestTiles(List<BaseUnitEntity> enemies, Vector3 pos)
        {
            float nearest = float.MaxValue;
            foreach (var enemy in enemies)
            {
                float d = CombatAPI.MetersToTiles(Vector3.Distance(pos, enemy.Position));
                if (d < nearest) nearest = d;
            }
            return nearest;
        }

        internal static AbilityData Find(List<AbilityData> abilities, string guid)
        {
            if (abilities == null) return null;
            foreach (var a in abilities)
            {
                if (a != null && AbilityDatabase.GetGuid(a) == guid) return a;
            }
            return null;
        }

        private static List<BaseUnitEntity> Living(List<BaseUnitEntity> enemies)
        {
            var result = new List<BaseUnitEntity>();
            if (enemies == null) return result;
            foreach (var e in enemies)
            {
                if (e != null && e.IsConscious) result.Add(e);
            }
            return result;
        }
    }
}
