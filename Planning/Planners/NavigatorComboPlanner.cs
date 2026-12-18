using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    /// <summary>
    /// Navigator opening: Point of Curiosity pulls enemies together, then Lidless Stare (a cone) hits the group.
    /// Runs before buffs so the setup cannot eat the AP the combo needs. Each step is one action marked ReplanAfter,
    /// so the next step (and the rest of the turn) is planned from where the enemies actually ended up.
    ///  - Lidless Stare already hits enough enemies safely: cast it now.
    ///  - Otherwise, if a pull point would bring enough enemies into the cone and AP covers both: cast Point of
    ///    Curiosity. The pull is predicted (enemies may pass the Willpower test and stay), so it needs a clear gain.
    ///  - Nothing But a Navigator (Cassia's insanity: Navigator abilities cost 1 AP less and can be reused this
    ///    round, each use hurts her and adds 3 bleeding) goes first when the combo is on and her HP can take it:
    ///    always if the combo is unaffordable without the discount, otherwise only with HP to spare.
    /// </summary>
    public static class NavigatorComboPlanner
    {
        private const string LidlessStareGuid = "b932b545f5d8460ab562b0003294e775";
        private const string PointOfCuriosityGuid = "b0d4e6b6b3534497bb21590826c34d13";

        /// <summary>Enemies Lidless Stare must hit to be worth opening with.</summary>
        private const int MinConeHits = 3;

        /// <summary>Cells Point of Curiosity moves each affected enemy toward the point (ability text).</summary>
        private const float PullTiles = 3f;

        /// <summary>Pull radius around the point when the pattern cannot be read (ability text: 6 cells).</summary>
        private const float DefaultPullRadiusTiles = 6f;

        /// <summary>Predicted cone hits the pull must add over casting the cone now.</summary>
        private const int MinPullGain = 2;

        private const string NothingButANavigatorGuid = "84927ce321304848a1e3ce85cd69d803";
        /// <summary>HP Cassia needs to cast her insanity when the combo needs the AP discount.</summary>
        private const float InsanityMinHP = 60f;
        /// <summary>HP Cassia needs to cast it only for the extra casts (combo affordable anyway).</summary>
        private const float InsanityComfortHP = 80f;

        public static List<PlannedAction> PlanOpening(Situation situation, TurnState turnState, ref float remainingAP)
        {
            var unit = situation?.Unit;
            if (unit == null || !situation.HasLivingEnemies) return null;

            var stare = Find(situation.AvailableAttacks, LidlessStareGuid);
            if (stare == null) return null;
            float stareCost = CombatAPI.GetAbilityAPCost(stare);

            var insanity = DrawbackAbilityPlanner.FindAvailable(unit, NothingButANavigatorGuid);
            bool insanityOk = insanity != null && situation.HPPercent >= InsanityMinHP;
            float discount = insanityOk ? 1f : 0f;
            if (Mathf.Max(0f, stareCost - discount) > remainingAP) return null;

            var enemies = Living(situation.Enemies);
            var now = AoESafetyChecker.FindBestDirectionalAoETarget(stare, unit, enemies, situation.Allies, 1);
            int hitsNow = now != null && now.IsSafe && now.PrimaryTarget != null ? now.EnemiesHit : 0;

            if (hitsNow >= MinConeHits)
            {
                if (insanityOk && (stareCost > remainingAP || situation.HPPercent >= InsanityComfortHP))
                    return Insanity(situation, insanity, $"Lidless Stare hits {hitsNow}");
                if (stareCost > remainingAP) return null;

                remainingAP -= stareCost;
                Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: Lidless Stare hits {hitsNow} enemies - casting first");
                var cast = PlannedAction.Attack(stare, now.PrimaryTarget, $"Lidless Stare on {hitsNow} enemies", stareCost);
                cast.ReplanAfter = true;
                return new List<PlannedAction> { cast };
            }

            if (turnState != null && turnState.GetContext(StrategicContextKeys.NavigatorPullUsed, false)) return null;

            var pull = Find(situation.AvailableDebuffs, PointOfCuriosityGuid);
            if (pull == null) return null;
            float pullCost = CombatAPI.GetAbilityAPCost(pull);
            float discountedCombo = Mathf.Max(0f, pullCost - discount) + Mathf.Max(0f, stareCost - discount);
            if (discountedCombo > remainingAP) return null;

            var stareInfo = CombatAPI.GetPatternInfo(stare);
            if (stareInfo == null || stareInfo.Radius <= 0f) return null;
            float pullRadius = CombatAPI.GetAoERadius(pull);
            if (pullRadius <= 0f) pullRadius = DefaultPullRadiusTiles;
            float pullRange = CombatAPI.GetAbilityRangeInTiles(pull);

            Vector3? bestPoint = null;
            int bestHits = 0;
            foreach (var point in CandidatePoints(unit.Position, enemies, stareInfo.Radius))
            {
                if (CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, point)) > pullRange) continue;
                if (!CombatAPI.CanUseAbilityOnPoint(pull, point, out _)) continue;

                int hits = PredictConeHits(unit.Position, point, enemies, situation.Allies, stareInfo, pullRadius);
                if (hits > bestHits)
                {
                    bestHits = hits;
                    bestPoint = point;
                }
            }

            if (!bestPoint.HasValue || bestHits < MinConeHits || bestHits < hitsNow + MinPullGain)
            {
                Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: no worthwhile pull (cone now={hitsNow}, after pull={bestHits})");
                return null;
            }

            if (insanityOk && (pullCost + stareCost > remainingAP || situation.HPPercent >= InsanityComfortHP))
                return Insanity(situation, insanity, $"pull then Lidless Stare on {bestHits} predicted");
            if (pullCost + stareCost > remainingAP) return null;

            remainingAP -= pullCost;
            turnState?.SetContext(StrategicContextKeys.NavigatorPullUsed, true);
            Log.Planning.Info($"[NavigatorCombo] {unit.CharacterName}: Point of Curiosity at ({bestPoint.Value.x:F1},{bestPoint.Value.z:F1}) " +
                $"to group enemies for Lidless Stare (cone now={hitsNow}, predicted={bestHits})");
            var pullAction = PlannedAction.PositionalDebuff(pull, bestPoint.Value, $"Group enemies for Lidless Stare ({bestHits} predicted)", pullCost);
            pullAction.ReplanAfter = true;
            return new List<PlannedAction> { pullAction };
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

        /// <summary>
        /// Pull points to try: along the direction to each enemy, at distances inside the cone, so the pulled
        /// group lands in front of the caster.
        /// </summary>
        private static IEnumerable<Vector3> CandidatePoints(Vector3 caster, List<BaseUnitEntity> enemies, float coneTiles)
        {
            float coneMeters = CombatAPI.TilesToMeters(coneTiles);
            foreach (var enemy in enemies)
            {
                var dir = enemy.Position - caster;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                for (float f = 0.4f; f <= 0.81f; f += 0.2f)
                    yield return caster + dir * (coneMeters * f);
            }
        }

        /// <summary>
        /// Enemies inside the cone (aimed at the pull point) after every enemy within the pull radius moves up to
        /// PullTiles toward the point. Returns 0 if an ally stands in the cone: Lidless Stare hits everyone.
        /// </summary>
        private static int PredictConeHits(Vector3 caster, Vector3 point, List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies, CombatAPI.PatternInfo cone, float pullRadiusTiles)
        {
            var aim = point - caster;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.01f) return 0;
            aim.Normalize();

            if (allies != null)
            {
                foreach (var ally in allies)
                {
                    if (ally == null || !ally.IsConscious) continue;
                    if (InCone(caster, aim, ally.Position, cone)) return 0;
                }
            }

            float pullMeters = CombatAPI.TilesToMeters(PullTiles);
            int hits = 0;
            foreach (var enemy in enemies)
            {
                var pos = enemy.Position;
                float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(pos, point));
                if (distTiles <= pullRadiusTiles && distTiles > 1f)
                {
                    var toPoint = point - pos;
                    float step = Mathf.Min(pullMeters, toPoint.magnitude - CombatAPI.TilesToMeters(1f));
                    if (step > 0f) pos += toPoint.normalized * step;
                }
                if (InCone(caster, aim, pos, cone)) hits++;
            }
            return hits;
        }

        private static bool InCone(Vector3 caster, Vector3 aim, Vector3 pos, CombatAPI.PatternInfo cone)
        {
            var to = pos - caster;
            to.y = 0f;
            if (CombatAPI.MetersToTiles(to.magnitude) > cone.Radius) return false;
            if (to.sqrMagnitude < 0.01f) return true;
            float halfAngle = cone.Angle > 0f ? cone.Angle * 0.5f : 45f;
            return Vector3.Angle(aim, to) <= halfAngle;
        }

        private static AbilityData Find(List<AbilityData> abilities, string guid)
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
