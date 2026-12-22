using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.Utility;
using Kingmaker.Pathfinding;
using Kingmaker.View.Covers;
using UnityEngine;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class TauntScorer
    {
        #region Taunt Option

        public class TauntOption
        {
            public AbilityData Ability { get; set; }
            public Vector3 Position { get; set; }
            public Vector3 TargetPoint { get; set; }
            public bool RequiresMove { get; set; }
            public float MoveCost { get; set; }
            public int EnemiesAffected { get; set; }
            public int EnemiesTargetingAllies { get; set; }
            public float Score { get; set; }
            public List<BaseUnitEntity> AffectedEnemies { get; set; } = new List<BaseUnitEntity>();

            public BaseUnitEntity TargetAlly { get; set; }
            public bool IsAllyTargetTaunt { get; set; }
        }

        #endregion

        #region Scoring Weights

        private const float WEIGHT_ENEMY_TARGETING_ALLY = 100f;
        private const float WEIGHT_ENEMY_HIT = 30f;
        private const float WEIGHT_MOVE_PENALTY = -10f;
        private const float WEIGHT_DISTANCE_PENALTY = -2f;
        private const float WEIGHT_TURN_URGENCY_MAX = 40f;
        private const float WEIGHT_TURN_ALREADY_ACTED = -20f;
        private const float WEIGHT_SQUISHY_THREAT_TAUNT = 50f;

        #endregion

        #region Main API

        public static List<TauntOption> EvaluateAllTauntOptions(
            Situation situation,
            List<AbilityData> tauntAbilities,
            float availableMP)
        {
            var options = new List<TauntOption>();
            if (situation?.Unit == null || tauntAbilities == null || tauntAbilities.Count == 0)
                return options;

            var tank = situation.Unit;

            var enemiesTargetingAllies = CombatAPI.GetEnemiesTargetingAllies(
                tank, situation.Allies, situation.Enemies);

            foreach (var taunt in tauntAbilities)
            {
                if (taunt == null) continue;

                // CanTargetFriends=true, CanTargetEnemies=false, CanTargetSelf=false
                bool isAllyTargetTaunt = taunt.Blueprint?.CanTargetFriends == true &&
                                         taunt.Blueprint?.CanTargetEnemies == false &&
                                         taunt.Blueprint?.CanTargetSelf == false;

                if (isAllyTargetTaunt)
                {
                    var allyTauntOption = EvaluateAllyTargetTaunt(situation, taunt);
                    if (allyTauntOption != null)
                    {
                        options.Add(allyTauntOption);
                        Log.Analysis.Debug($"[TauntScorer] AllyTarget taunt {taunt.Name}: " +
                            $"protectAlly={allyTauntOption.TargetAlly?.CharacterName}, " +
                            $"enemies={allyTauntOption.EnemiesAffected}, score={allyTauntOption.Score:F0}");
                    }
                    continue;
                }

                var patternInfo = CombatAPI.GetPatternInfo(taunt);
                bool isAoE = CombatAPI.IsPointTargetAbility(taunt);
                float tauntRange = CombatAPI.GetAbilityRangeInTiles(taunt);
                float aoERadius = patternInfo?.Radius ?? (isAoE ? CombatAPI.GetAoERadius(taunt) : 0f);

                bool isSelfTarget = taunt.Blueprint?.CanTargetSelf == true;

                bool isTouchRange = taunt.Blueprint?.Range == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityRange.Touch;

                Log.Analysis.Debug($"[TauntScorer] {taunt.Name}: isAoE={isAoE}, radius={aoERadius:F1}, " +
                    $"isSelfTarget={isSelfTarget}, isTouchRange={isTouchRange}, pattern={patternInfo?.Type}");

                var currentOption = EvaluateTauntFromPosition(
                    tank, tank.Position, taunt, isAoE, isSelfTarget, isTouchRange, aoERadius, tauntRange,
                    situation.Enemies, enemiesTargetingAllies, requiresMove: false, moveCost: 0f, situation: situation);
                if (currentOption != null)
                    options.Add(currentOption);

                if (availableMP > 0 && isAoE)
                {
                    var moveOptions = EvaluateTauntWithMovement(
                        tank, taunt, isAoE, isSelfTarget, isTouchRange, aoERadius, tauntRange,
                        situation.Enemies, enemiesTargetingAllies, availableMP, situation);
                    options.AddRange(moveOptions);
                }
            }

            return options.OrderByDescending(o => o.Score).ToList();
        }

        public static bool IsTauntWorthwhile(TauntOption option)
        {
            if (option == null) return false;

            if (option.EnemiesTargetingAllies > 0) return true;

            if (!option.RequiresMove && option.EnemiesAffected >= 2) return true;

            if (option.RequiresMove && option.EnemiesAffected >= 3) return true;

            if (!option.RequiresMove && option.EnemiesAffected >= 1 && option.Score > 0) return true;

            return false;
        }

        #endregion

        #region Position Evaluation

        private static TauntOption EvaluateTauntFromPosition(
            BaseUnitEntity tank,
            Vector3 position,
            AbilityData taunt,
            bool isAoE,
            bool isSelfTarget,
            bool isTouchRange,
            float aoERadius,
            float tauntRange,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> enemiesTargetingAllies,
            bool requiresMove,
            float moveCost,
            Situation situation = null)
        {
            var affectedEnemies = new List<BaseUnitEntity>();
            int targetingAlliesCount = 0;

            if (isAoE || isSelfTarget)
            {
                float effectiveRadiusTiles = aoERadius > 0 ? aoERadius : 4f;

                Vector3 aoeCenterForPrediction = position;
                if (!isSelfTarget && isTouchRange && enemies.Count > 0)
                {
                    Vector3 sum = Vector3.zero;
                    int validCount = 0;
                    foreach (var e in enemies)
                    {
                        if (e != null && e.IsConscious)
                        {
                            sum += e.Position;
                            validCount++;
                        }
                    }
                    if (validCount > 0)
                    {
                        Vector3 centroid = sum / validCount;
                        Vector3 toEnemies = centroid - position;
                        if (toEnemies.magnitude > 0.1f)
                        {
                            aoeCenterForPrediction = position + toEnemies.normalized * 1.5f;
                        }
                    }
                }

                Log.Analysis.Debug($"[TauntScorer] AOE center for prediction: ({aoeCenterForPrediction.x:F1}, {aoeCenterForPrediction.z:F1}), radius={effectiveRadiusTiles:F1} tiles");

                var casterNode = position.GetNearestNodeXZ() as CustomGridNodeBase;

                foreach (var enemy in enemies)
                {
                    if (enemy == null || !enemy.IsConscious) continue;
                    if (CombatAPI.IsTargetUnconditionallyImmune(enemy)) continue;
                    float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(aoeCenterForPrediction, enemy.Position));
                    if (distTiles <= effectiveRadiusTiles)
                    {
                        if (casterNode != null)
                        {
                            var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                            if (enemyNode != null)
                            {
                                var los = LosCalculations.GetWarhammerLos(casterNode, tank.SizeRect, enemyNode, enemy.SizeRect);
                                if (los.CoverType == LosCalculations.CoverType.Invisible)
                                {
                                    Log.Analysis.Debug($"[TauntScorer] Enemy {enemy.CharacterName} at {distTiles:F1} tiles — NO LOS (behind wall), skipped");
                                    continue;
                                }
                            }
                        }

                        affectedEnemies.Add(enemy);
                        if (enemiesTargetingAllies.Contains(enemy))
                            targetingAlliesCount++;
                        Log.Analysis.Debug($"[TauntScorer] Enemy in range: {enemy.CharacterName} at {distTiles:F1} tiles");
                    }
                }
            }
            else
            {
                BaseUnitEntity target = null;

                var singleCasterNode = position.GetNearestNodeXZ() as CustomGridNodeBase;
                Func<BaseUnitEntity, bool> hasLosToEnemy = (BaseUnitEntity e) =>
                {
                    if (singleCasterNode == null) return false;
                    var eNode = e.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                    if (eNode == null) return false;
                    var los = LosCalculations.GetWarhammerLos(singleCasterNode, tank.SizeRect, eNode, e.SizeRect);
                    return los.CoverType != LosCalculations.CoverType.Invisible;
                };

                var tauntPatternInfo = CombatAPI.GetPatternInfo(taunt);
                Func<BaseUnitEntity, bool> isInDirectionalRange = (BaseUnitEntity e) =>
                {
                    if (tauntPatternInfo == null || !tauntPatternInfo.IsValid || !tauntPatternInfo.CanBeDirectional)
                        return true;

                    float dirAoERadius = tauntPatternInfo.Radius;
                    if (dirAoERadius <= 0) dirAoERadius = CombatAPI.GetAoERadius(taunt);
                    if (dirAoERadius <= 0) return true;

                    if (SC.UseNativePattern && taunt != null)
                    {
                        try
                        {
                            var nativePattern = CombatAPI.GetAffectedNodes(taunt, e.Position, position);
                            if (!nativePattern.IsEmpty)
                            {
                                if (Main.IsDebugEnabled)
                                    Log.Analysis.Debug($"[AoESafety][Native] TauntDirRange {taunt.Name}: pattern precomputed (per-enemy)");
                                foreach (var occ in e.GetOccupiedNodes())
                                {
                                    if (occ != null && nativePattern.Contains(occ)) return true;
                                }
                                return false;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Analysis.Warn($"[AoESafety][Native] TauntDirRange precompute failed for {taunt.Name}: {ex.Message}");
                        }
                    }

                    Vector3 direction = (e.Position - position).normalized;
                    return CombatAPI.IsUnitInDirectionalAoERange(
                        position, direction, e, dirAoERadius,
                        tauntPatternInfo.Angle > 0 ? tauntPatternInfo.Angle : 90f,
                        tauntPatternInfo.Type ?? Kingmaker.Blueprints.PatternType.Cone);
                };

                target = enemiesTargetingAllies
                    .Where(e => e != null && e.IsConscious && !CombatAPI.IsTargetUnconditionallyImmune(e))
                    .Where(e => CombatAPI.MetersToTiles(Vector3.Distance(position, e.Position)) <= tauntRange)
                    .Where(isInDirectionalRange)
                    .Where(hasLosToEnemy)
                    .OrderBy(e => Vector3.Distance(position, e.Position))
                    .FirstOrDefault();

                if (target == null)
                {
                    target = enemies
                        .Where(e => e != null && e.IsConscious && !CombatAPI.IsTargetUnconditionallyImmune(e))
                        .Where(e => CombatAPI.MetersToTiles(Vector3.Distance(position, e.Position)) <= tauntRange)
                        .Where(isInDirectionalRange)
                        .Where(hasLosToEnemy)
                        .OrderBy(e => Vector3.Distance(position, e.Position))
                        .FirstOrDefault();
                }

                if (target != null)
                {
                    affectedEnemies.Add(target);
                    if (enemiesTargetingAllies.Contains(target))
                        targetingAlliesCount = 1;
                }
            }

            if (affectedEnemies.Count == 0)
                return null;

            float score = 0f;
            score += targetingAlliesCount * WEIGHT_ENEMY_TARGETING_ALLY;
            score += (affectedEnemies.Count - targetingAlliesCount) * WEIGHT_ENEMY_HIT;
            score += moveCost * WEIGHT_MOVE_PENALTY;

            if (requiresMove)
            {
                float moveDistance = Vector3.Distance(tank.Position, position);
                score += moveDistance * WEIGHT_DISTANCE_PENALTY;
            }

            TargetScorer.RefreshTurnOrderCache(tank);
            float turnOrderBonus = 0f;
            foreach (var enemy in affectedEnemies)
            {
                turnOrderBonus += GetEnemyTauntUrgency(enemy);
            }
            if (Math.Abs(turnOrderBonus) > 0.01f)
            {
                score += turnOrderBonus;
                Log.Analysis.Debug($"[TauntScorer] TurnOrder bonus: {turnOrderBonus:+0;-0} for {affectedEnemies.Count} enemies");
            }

            float squishyThreatBonus = 0f;
            if (situation.TargetingMap != null)
            {
                foreach (var enemy in affectedEnemies)
                {
                    squishyThreatBonus += situation.TargetingMap.GetSquishyThreatScore(enemy) * WEIGHT_SQUISHY_THREAT_TAUNT;
                }
                if (squishyThreatBonus > 0.01f)
                {
                    score += squishyThreatBonus;
                    if (Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[TauntScorer] SquishyThreat bonus: +{squishyThreatBonus:F0} for {affectedEnemies.Count} enemies");
                }
            }

            Vector3 targetPoint = position;
            if (!isSelfTarget && affectedEnemies.Count > 0)
            {
                Vector3 sum = Vector3.zero;
                foreach (var enemy in affectedEnemies)
                {
                    sum += enemy.Position;
                }
                Vector3 centroid = sum / affectedEnemies.Count;

                Vector3 toEnemies = centroid - position;
                float distToCentroid = toEnemies.magnitude;

                const float MIN_OFFSET = 1.5f;

                if (distToCentroid > 0.1f)
                {
                    Vector3 direction = toEnemies / distToCentroid;

                    if (isTouchRange || distToCentroid < MIN_OFFSET)
                    {
                        targetPoint = position + direction * MIN_OFFSET;
                        Log.Analysis.Debug($"[TauntScorer] TargetPoint: offset ({targetPoint.x:F1}, {targetPoint.z:F1}) - {MIN_OFFSET}m towards enemies");
                    }
                    else
                    {
                        targetPoint = centroid;
                        Log.Analysis.Debug($"[TauntScorer] TargetPoint: enemy centroid ({targetPoint.x:F1}, {targetPoint.z:F1})");
                    }
                }
                else
                {
                    var nearestEnemy = affectedEnemies.OrderBy(e => Vector3.Distance(position, e.Position)).First();
                    Vector3 toNearest = nearestEnemy.Position - position;
                    if (toNearest.sqrMagnitude > 0.01f)
                    {
                        targetPoint = position + toNearest.normalized * MIN_OFFSET;
                    }
                    else
                    {
                        targetPoint = position + Vector3.forward * MIN_OFFSET;
                    }
                    Log.Analysis.Debug($"[TauntScorer] TargetPoint: fallback offset ({targetPoint.x:F1}, {targetPoint.z:F1})");
                }
            }

            return new TauntOption
            {
                Ability = taunt,
                Position = position,
                TargetPoint = targetPoint,
                RequiresMove = requiresMove,
                MoveCost = moveCost,
                EnemiesAffected = affectedEnemies.Count,
                EnemiesTargetingAllies = targetingAlliesCount,
                Score = score,
                AffectedEnemies = affectedEnemies
            };
        }

        private static List<TauntOption> EvaluateTauntWithMovement(
            BaseUnitEntity tank,
            AbilityData taunt,
            bool isAoE,
            bool isSelfTarget,
            bool isTouchRange,
            float aoERadius,
            float tauntRange,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> enemiesTargetingAllies,
            float availableMP,
            Situation situation = null)
        {
            var options = new List<TauntOption>();

            try
            {
                var reachableTiles = MovementAPI.FindAllReachableTilesSync(tank, availableMP);
                if (reachableTiles == null || reachableTiles.Count == 0)
                    return options;

                var tileList = reachableTiles.ToList();
                int sampleInterval = tileList.Count > 50 ? Math.Max(1, tileList.Count / 30) : 1;

                for (int i = 0; i < tileList.Count; i += sampleInterval)
                {
                    var kvp = tileList[i];
                    var node = kvp.Key as CustomGridNodeBase;
                    var cell = kvp.Value;
                    if (node == null || !cell.IsCanStand) continue;

                    Vector3 tilePosition = node.Vector3Position;
                    float moveCost = cell.Length;

                    var option = EvaluateTauntFromPosition(
                        tank, tilePosition, taunt, isAoE, isSelfTarget, isTouchRange, aoERadius, tauntRange,
                        enemies, enemiesTargetingAllies, requiresMove: true, moveCost: moveCost, situation: situation);

                    if (option != null && option.Score > 0)
                        options.Add(option);
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TauntScorer] Error evaluating movement options");
            }

            return options;
        }

        #endregion

        #region AllyTarget Taunt Evaluation

        private static TauntOption EvaluateAllyTargetTaunt(Situation situation, AbilityData taunt)
        {
            if (situation.Allies == null || situation.Allies.Count == 0)
                return null;

            var tank = situation.Unit;
            float tauntRange = CombatAPI.GetAbilityRangeInTiles(taunt);

            TargetScorer.RefreshTurnOrderCache(tank);

            var patternInfo = CombatAPI.GetPatternInfo(taunt);
            float aoERadius = patternInfo?.Radius ?? 3f;

            BaseUnitEntity bestAlly = null;
            float bestScore = 0f;
            int bestEnemyCount = 0;
            int bestTargetingAlliesCount = 0;
            var bestAffectedEnemies = new List<BaseUnitEntity>();

            foreach (var ally in situation.Allies)
            {
                if (ally == tank) continue;
                if (ally == null || !ally.IsConscious) continue;

                float distToAllyTiles = CombatCache.GetDistanceInTiles(tank, ally);
                if (distToAllyTiles > tauntRange)
                {
                    Log.Analysis.Debug($"[TauntScorer] AllyTarget: {ally.CharacterName} out of range ({distToAllyTiles:F1} > {tauntRange:F1} tiles)");
                    continue;
                }

                var nearbyEnemies = new List<BaseUnitEntity>();
                int targetingAlliesCount = 0;

                foreach (var enemy in situation.Enemies)
                {
                    if (enemy == null || !enemy.IsConscious) continue;

                    float distToAlly = CombatCache.GetDistanceInTiles(ally, enemy);
                    if (distToAlly <= aoERadius)
                    {
                        nearbyEnemies.Add(enemy);

                        if (situation.Allies.Any(a => a != null && CombatAPI.IsTargeting(enemy, a)))
                            targetingAlliesCount++;
                    }
                }

                if (nearbyEnemies.Count == 0)
                {
                    Log.Analysis.Debug($"[TauntScorer] AllyTarget: {ally.CharacterName} has no nearby enemies");
                    continue;
                }

                float score = targetingAlliesCount * WEIGHT_ENEMY_TARGETING_ALLY;
                score += (nearbyEnemies.Count - targetingAlliesCount) * WEIGHT_ENEMY_HIT;
                score += (1f - CombatCache.GetHPPercent(ally) / 100f) * 50f;

                float threatUrgency = GetAllyThreatUrgency(ally, nearbyEnemies);
                if (Math.Abs(threatUrgency) > 0.01f)
                    score += threatUrgency;

                float squishyBonus = 0f;
                if (situation.TargetingMap != null)
                {
                    foreach (var enemy in nearbyEnemies)
                        squishyBonus += situation.TargetingMap.GetSquishyThreatScore(enemy) * WEIGHT_SQUISHY_THREAT_TAUNT;
                    if (squishyBonus > 0.01f) score += squishyBonus;
                }

                Log.Analysis.Debug($"[TauntScorer] AllyTarget: {ally.CharacterName} - " +
                    $"enemies={nearbyEnemies.Count}, targetingAllies={targetingAlliesCount}, " +
                    $"HP={CombatCache.GetHPPercent(ally):F0}%, turnThreat={threatUrgency:+0;-0}, squishy={squishyBonus:+0;-0}, score={score:F0}");

                if (score > bestScore)
                {
                    bestScore = score;
                    bestAlly = ally;
                    bestEnemyCount = nearbyEnemies.Count;
                    bestTargetingAlliesCount = targetingAlliesCount;
                    bestAffectedEnemies = nearbyEnemies;
                }
            }

            if (bestAlly == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(taunt);
            if (apCost > situation.CurrentAP)
                return null;

            var target = new TargetWrapper(bestAlly);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(taunt, target, out reason))
            {
                Log.Analysis.Debug($"[TauntScorer] AllyTarget: Cannot use {taunt.Name} on {bestAlly.CharacterName} - {reason}");
                return null;
            }

            return new TauntOption
            {
                Ability = taunt,
                Position = tank.Position,
                TargetPoint = bestAlly.Position,
                RequiresMove = false,
                MoveCost = 0f,
                EnemiesAffected = bestEnemyCount,
                EnemiesTargetingAllies = bestTargetingAlliesCount,
                Score = bestScore,
                AffectedEnemies = bestAffectedEnemies,
                TargetAlly = bestAlly,
                IsAllyTargetTaunt = true
            };
        }

        #endregion

        #region Turn Order Helpers ()

        private static float GetEnemyTauntUrgency(BaseUnitEntity enemy)
        {
            try
            {
                if (enemy.Initiative?.ActedThisRound == true)
                    return WEIGHT_TURN_ALREADY_ACTED;

                var turnOrder = TargetScorer._cachedTurnOrder;
                if (turnOrder == null || turnOrder.Count == 0)
                    return 0f;

                int position = turnOrder.IndexOf(enemy);
                if (position < 0) return 0f;

                float bonus = Math.Max(0f, WEIGHT_TURN_URGENCY_MAX - position * 10f);
                return bonus;
            }
            catch
            {
                return 0f;
            }
        }

        private static float GetAllyThreatUrgency(BaseUnitEntity ally, List<BaseUnitEntity> nearbyEnemies)
        {
            if (nearbyEnemies == null || nearbyEnemies.Count == 0)
                return 0f;

            float totalUrgency = 0f;
            foreach (var enemy in nearbyEnemies)
            {
                totalUrgency += GetEnemyTauntUrgency(enemy);
            }
            return totalUrgency;
        }

        #endregion
    }
}
