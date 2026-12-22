using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    public static class HealPlanner
    {
        private static readonly List<PlannedAction> _tempHealActions = new List<PlannedAction>();
        private static readonly List<BaseUnitEntity> _tempHealTargets = new List<BaseUnitEntity>();

        public static PlannedAction PlanEmergencyHeal(Situation situation, ref float remainingAP, string roleName,
            float healThresholdOverride = -1f)
        {
            if (situation.AvailableHeals.Count == 0) return null;
            float threshold = healThresholdOverride > 0 ? healThresholdOverride : Settings.SC.EmergencyHealHP;
            if (situation.HPPercent >= threshold) return null;
            if (situation.HasHealedThisTurn) return null;

            var selfTarget = new TargetWrapper(situation.Unit);
            AbilityData bestHeal = null;
            float bestScore = float.MinValue;
            float bestCost = 0f;

            for (int i = 0; i < situation.AvailableHeals.Count; i++)
            {
                var heal = situation.AvailableHeals[i];
                float cost = CombatAPI.GetAbilityAPCost(heal);
                if (cost > remainingAP) continue;

                string reason;
                if (!CombatAPI.CanUseAbilityOn(heal, selfTarget, out reason)) continue;

                float score = UtilityScorer.ScoreHeal(heal, situation.Unit, situation);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestHeal = heal;
                    bestCost = cost;
                }
            }

            if (bestHeal == null) return null;

            remainingAP -= bestCost;
            Log.Planning.Info($"[{roleName}] Emergency heal: {bestHeal.Name} (score={bestScore:F1}, HP={situation.HPPercent:F0}%)");
            return PlannedAction.Heal(bestHeal, situation.Unit,
                $"Emergency heal (HP={situation.HPPercent:F0}%)", bestCost);
        }

        public static PlannedAction PlanAllyHeal(Situation situation, BaseUnitEntity ally, ref float remainingAP, string roleName)
        {
            if (situation.AvailableHeals.Count == 0) return null;
            if (ally == null) return null;

            if (TeamBlackboard.Instance.IsHealReserved(ally))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Heal skip - {ally.CharacterName} already reserved for heal");
                return null;
            }

            var targetWrapper = new TargetWrapper(ally);
            AbilityData bestHeal = null;
            float bestScore = float.MinValue;
            float bestCost = 0f;

            for (int i = 0; i < situation.AvailableHeals.Count; i++)
            {
                var heal = situation.AvailableHeals[i];
                float cost = CombatAPI.GetAbilityAPCost(heal);
                if (cost > remainingAP) continue;

                string reason;
                if (!CombatAPI.CanUseAbilityOn(heal, targetWrapper, out reason)) continue;

                float score = UtilityScorer.ScoreHeal(heal, ally, situation);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestHeal = heal;
                    bestCost = cost;
                }
            }

            if (bestHeal == null) return null;

            TeamBlackboard.Instance.ReserveHeal(ally);

            remainingAP -= bestCost;
            Log.Planning.Info($"[{roleName}] Heal ally: {bestHeal.Name} -> {ally.CharacterName} (score={bestScore:F1})");
            return PlannedAction.Heal(bestHeal, ally, $"Heal {ally.CharacterName}", bestCost);
        }

        public static PlannedAction PlanReload(Situation situation, ref float remainingAP, string roleName)
        {
            var reload = situation.ReloadAbility;
            if (reload == null) return null;
            if (!situation.NeedsReload) return null;
            if (situation.HasReloadedThisTurn) return null;

            float cost = CombatAPI.GetAbilityAPCost(reload);
            if (cost > remainingAP) return null;

            var target = new TargetWrapper(situation.Unit);
            string reason;
            if (CombatAPI.CanUseAbilityOn(reload, target, out reason))
            {
                remainingAP -= cost;
                return PlannedAction.Reload(reload, situation.Unit, cost);
            }

            return null;
        }

        public static BaseUnitEntity FindWoundedAlly(Situation situation, float threshold)
        {
            _tempHealTargets.Clear();
            for (int i = 0; i < situation.CombatantAllies.Count; i++)
            {
                var a = situation.CombatantAllies[i];
                if (a != null && !a.LifeState.IsDead && !TeamBlackboard.Instance.IsHealReserved(a))
                    _tempHealTargets.Add(a);
            }

            if (!_tempHealTargets.Contains(situation.Unit) && !TeamBlackboard.Instance.IsHealReserved(situation.Unit))
                _tempHealTargets.Add(situation.Unit);

            if (_tempHealTargets.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[HealPlanner] No heal targets available (all reserved or healthy)");
                return null;
            }

            return TargetScorer.SelectBestAllyForHealing(_tempHealTargets, situation, threshold);
        }

        public static List<PlannedAction> PlanMoveToHeal(Situation situation, BaseUnitEntity woundedAlly, ref float remainingAP, float remainingMP, string roleName)
        {
            if (remainingMP <= 0) return null;
            if (situation.AvailableHeals.Count == 0) return null;

            var unit = situation.Unit;
            if (unit == null || woundedAlly == null) return null;

            int maxHealRange = 0;
            bool hasAffordableHeal = false;

            foreach (var heal in situation.AvailableHeals)
            {
                float cost = CombatAPI.GetAbilityAPCost(heal);
                if (cost > remainingAP) continue;

                hasAffordableHeal = true;
                int range = CombatAPI.GetAbilityRangeInTiles(heal);
                if (range > maxHealRange) maxHealRange = range;
            }

            if (!hasAffordableHeal) return null;

            var tiles = MovementAPI.FindAllReachableTilesSync(unit, remainingMP);
            if (tiles == null || tiles.Count == 0) return null;

            Vector3? bestPos = null;
            float bestDist = float.MaxValue;
            AbilityData bestHeal = null;
            float bestHealCost = 0f;
            float bestTileScore = float.MinValue;

            bool avoidHazardZonesHeal = !situation.NeedsAoEEvacuation;

            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                if (!cell.IsCanStand) continue;

                var node = kvp.Key as CustomGridNodeBase;
                if (node == null) continue;

                var pos = node.Vector3Position;

                if (avoidHazardZonesHeal && CombatAPI.IsPositionInHazardZone(pos, unit))
                    continue;

                float distToAlly = CombatAPI.GetDistanceInTiles(pos, woundedAlly);
                if (distToAlly > maxHealRange) continue;

                AbilityData tileHeal = null;
                float tileScore = float.MinValue;
                float tileCost = 0f;

                foreach (var heal in situation.AvailableHeals)
                {
                    float cost = CombatAPI.GetAbilityAPCost(heal);
                    if (cost > remainingAP) continue;

                    int range = CombatAPI.GetAbilityRangeInTiles(heal);
                    if (distToAlly > range) continue;

                    if (!CombatAPI.CanReachTargetFromPosition(heal, pos, woundedAlly)) continue;

                    float score = UtilityScorer.ScoreHeal(heal, woundedAlly, situation);
                    if (score > tileScore)
                    {
                        tileScore = score;
                        tileHeal = heal;
                        tileCost = cost;
                    }
                }

                if (tileHeal == null) continue;

                if (distToAlly < bestDist || (distToAlly == bestDist && tileScore > bestTileScore))
                {
                    bestDist = distToAlly;
                    bestPos = pos;
                    bestHeal = tileHeal;
                    bestHealCost = tileCost;
                    bestTileScore = tileScore;
                }
            }

            if (!bestPos.HasValue)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] MoveToHeal: No reachable tile with LOS within heal range ({maxHealRange}) of {woundedAlly.CharacterName}");
                return null;
            }

            TeamBlackboard.Instance.ReserveHeal(woundedAlly);

            remainingAP -= bestHealCost;

            int plannedRange = CombatAPI.GetAbilityRangeInTiles(bestHeal);
            _tempHealActions.Clear();
            _tempHealActions.Add(PlannedAction.Move(bestPos.Value,
                $"Move to heal {woundedAlly.CharacterName} (range={plannedRange} tiles)"));
            _tempHealActions.Add(PlannedAction.Heal(bestHeal, woundedAlly,
                $"Heal after move: {woundedAlly.CharacterName}", bestHealCost));

            Log.Planning.Info($"[{roleName}] MoveToHeal: Moving {CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, bestPos.Value)):F1} tiles to heal {woundedAlly.CharacterName} ({bestHeal.Name}, range={plannedRange})");

            return _tempHealActions;
        }

        public static List<PlannedAction> PlanOpportunisticAllyHeal(Situation situation, ref float remainingAP, float remainingMP, string roleName,
            float thresholdOverride = -1f)
        {
            if (situation.AvailableHeals.Count == 0) return null;

            float minHealCost = float.MaxValue;
            for (int i = 0; i < situation.AvailableHeals.Count; i++)
            {
                float cost = CombatAPI.GetAbilityAPCost(situation.AvailableHeals[i]);
                if (cost < minHealCost) minHealCost = cost;
            }
            float healThreshold = thresholdOverride > 0f
                ? thresholdOverride
                : RoleTuning.HealThreshold(situation, SC.HealPriorityMid);

            var woundedAlly = FindWoundedAlly(situation, healThreshold);
            if (woundedAlly == null) return null;

            if (remainingAP < minHealCost)
            {
                Log.Planning.Info($"[{roleName}] Not healing {woundedAlly.CharacterName} ({CombatCache.GetHPPercent(woundedAlly):F0}%): " +
                    $"{remainingAP:F1} AP left, cheapest heal costs {minHealCost:F1}");
                return null;
            }

            var directHeal = PlanAllyHeal(situation, woundedAlly, ref remainingAP, roleName);
            if (directHeal != null)
            {
                _tempHealActions.Clear();
                _tempHealActions.Add(directHeal);
                return _tempHealActions;
            }

            // A tank does not walk off its post for a heal unless the ally is in real danger: stepping away frees the
            // enemy it was holding, and it then spends the rest of the turn walking back.
            bool tankHoldsPost = RoleTuning.GetEffectiveRole(situation) == Settings.AIRole.Tank
                && CombatCache.GetHPPercent(woundedAlly) >= SC.EmergencyHealHP;
            if (remainingMP > 0 && !tankHoldsPost)
            {
                var moveHeal = PlanMoveToHeal(situation, woundedAlly, ref remainingAP, remainingMP, roleName);
                if (moveHeal != null) return moveHeal;
            }

            Log.Planning.Info($"[{roleName}] Not healing {woundedAlly.CharacterName} ({CombatCache.GetHPPercent(woundedAlly):F0}%): " +
                $"no heal can reach them (MP={remainingMP:F1}, heals: {DescribeHealsForLog(situation, woundedAlly)})");
            return null;
        }

        private static string DescribeHealsForLog(Situation situation, BaseUnitEntity ally)
        {
            var parts = new List<string>();
            var target = new TargetWrapper(ally);
            for (int i = 0; i < situation.AvailableHeals.Count; i++)
            {
                var heal = situation.AvailableHeals[i];
                CombatAPI.CanUseAbilityOn(heal, target, out string reason);
                parts.Add($"{heal.Name}={(string.IsNullOrEmpty(reason) ? "usable" : reason)}");
            }
            return string.Join(", ", parts);
        }

        public static PlannedAction PlanAllyBuff(Situation situation, ref float remainingAP, string roleName)
        {
            foreach (var buff in situation.AvailableBuffs)
            {
                if (buff.Blueprint?.CanTargetFriends != true) continue;
                if (buff.Weapon != null) continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > remainingAP) continue;

                var candidates = situation.CombatantAllies
                    .Where(a => a != null && !a.LifeState.IsDead)
                    .Where(a => !AllyStateCache.HasBuff(a, buff))
                    .ToList();

                if (!AllyStateCache.HasBuff(situation.Unit, buff) && !candidates.Contains(situation.Unit))
                    candidates.Add(situation.Unit);

                var bestTarget = TargetScorer.SelectBestAllyForBuff(candidates, situation);
                if (bestTarget == null) continue;

                var targetWrapper = new TargetWrapper(bestTarget);
                string reason;
                if (CombatAPI.CanUseAbilityOn(buff, targetWrapper, out reason))
                {
                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Buff ally: {buff.Name} -> {bestTarget.CharacterName}");
                    return PlannedAction.Buff(buff, bestTarget, $"Buff {bestTarget.CharacterName}", cost);
                }
            }

            return null;
        }
    }
}
