using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.View.Covers;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Best Position Finding

        public static PositionScore FindRangedAttackPositionSync(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            float weaponRange = Settings.SC.FallbackWeaponRange,
            float minSafeDistance = 5f,
            float predictedMP = 0f,
            AIRole role = AIRole.Auto,
            Vector3? lastMoveOrigin = null,
            CompanionAI_v3.Analysis.Situation situation = null)
        {
            FindRangedCalls++;

            int lastMoveOriginQ = lastMoveOrigin.HasValue
                ? ((int)(lastMoveOrigin.Value.x * 100)) ^ (((int)(lastMoveOrigin.Value.z * 100)) << 16)
                : 0;
            var _cacheKey = new BestPositionKey
            {
                UnitId = unit?.GetHashCode() ?? 0,
                EnemiesHash = ComputeEnemiesContentHash(enemies),
                WeaponRangeQ = (int)(weaponRange * 100),
                MinSafeDistQ = (int)(minSafeDistance * 100),
                PredictedMPQ = (int)(predictedMP * 100),
                Role = (int)role,
                LastMoveOriginQ = lastMoveOriginQ,
                SituationId = situation?.GetHashCode() ?? 0
            };
            if (FindRangedCache.TryGetValue(_cacheKey, out var _cachedEntry))
            {
                FindRangedCacheHits++;
                Log.Engine.Info($"[Perf] FindRangedAttackPositionSync: CACHE HIT unit={unit?.CharacterName}");
                return _cachedEntry.Result?.Clone();
            }
            FindRangedCacheMisses++;

            PositionScore _resultBest = null;
            var _searchTimer = System.Diagnostics.Stopwatch.StartNew();
            var _tHitBonus = new System.Diagnostics.Stopwatch();
            var _tHittable = new System.Diagnostics.Stopwatch();
            var _tKill = new System.Diagnostics.Stopwatch();
            var _tAoe = new System.Diagnostics.Stopwatch();
            int _scoredCells = 0;
            int _aoeScoredCells = 0;
            try {
            var tiles = predictedMP > 0
                ? FindAllReachableTilesWithThreatsSync(unit, predictedMP)
                : FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No reachable tiles (predictedMP={predictedMP:F1})");
                return null;
            }

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);
            var aiCells = new Dictionary<GraphNode, WarhammerPathAiCell>();
            foreach (var kvp in tiles)
            {
                var aiCell = kvp.Value;
                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;

                if (!BattlefieldGrid.Instance.ValidateNode(unit, node))
                    continue;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(node.Vector3Position, unit))
                    continue;

                aiCells[kvp.Key] = aiCell;
            }

            var scores = EvaluateAllPositions(unit, aiCells, enemies, MovementGoal.RangedAttackPosition, weaponRange, minSafeDistance);

            var primaryAttack = CombatAPI.FindAnyAttackAbility(unit, CombatAPI.GetRangePreference(unit));
            if (primaryAttack == null)
            {
                primaryAttack = CombatAPI.FindAnyAttackAbility(unit, CombatAPI.GetRangePreference(unit), includeDangerousAoE: true);
                if (primaryAttack != null && Main.IsDebugEnabled)
                    Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Using DangerousAoE for position eval: {primaryAttack.Name}");
            }
            bool isScatter = CombatAPI.IsScatterAttack(primaryAttack);
            bool isMelee = primaryAttack?.IsMelee ?? false;

            List<AbilityData> rangedAoEAbilities = null;
            List<CombatAPI.PatternInfo> rangedAoEPatternInfos = null;
            {
                var availableAbilities = CombatAPI.GetAvailableAbilities(unit);
                if (availableAbilities != null)
                {
                    foreach (var ab in availableAbilities)
                    {
                        if (ab == null || ab.IsMelee) continue;
                        bool isAoEFamily = ab.IsAOE
                            || CombatAPI.IsBurstAttack(ab)
                            || CombatAPI.IsScatterAttack(ab);
                        if (!isAoEFamily) continue;
                        var aoeTargetType = CombatAPI.GetAoETargetType(ab);
                        if (aoeTargetType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally) continue;
                        var patternInfo = CombatAPI.GetPatternInfo(ab);
                        if (rangedAoEAbilities == null)
                        {
                            rangedAoEAbilities = new List<AbilityData>();
                            rangedAoEPatternInfos = new List<CombatAPI.PatternInfo>();
                        }
                        rangedAoEAbilities.Add(ab);
                        rangedAoEPatternInfos.Add(patternInfo);
                    }
                }
            }
            if (Main.IsDebugEnabled)
            {
                if (rangedAoEAbilities != null)
                {
                    var details = new System.Text.StringBuilder();
                    for (int i = 0; i < rangedAoEAbilities.Count; i++)
                    {
                        var pi = rangedAoEPatternInfos[i];
                        if (i > 0) details.Append(", ");
                        if (pi != null)
                            details.Append($"{rangedAoEAbilities[i].Name}(Type={pi.Type},R={pi.Radius:F1},A={pi.Angle:F0})");
                        else
                        {
                            string family = CombatAPI.IsBurstAttack(rangedAoEAbilities[i]) ? "burst"
                                : CombatAPI.IsScatterAttack(rangedAoEAbilities[i]) ? "scatter" : "AoE";
                            details.Append($"{rangedAoEAbilities[i].Name}({family}, no patternInfo)");
                        }
                    }
                    Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Ranged AoE abilities for coverage scoring ({rangedAoEAbilities.Count}): {details}");
                }
                else
                {
                    var weaponProfile = CombatAPI.GetWeaponRangeProfile(unit);
                    if (weaponProfile.HasDirectionalPattern)
                    {
                        Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: WeaponRangeProfile.HasDirectional=True (radius={weaponProfile.PatternRadius:F1}) " +
                            "but no AoE in GetAvailableAbilities — likely cooldown/restricted at eval time");
                    }
                }
            }

            List<BaseUnitEntity> allies = null;
            if (primaryAttack?.Blueprint?.CanTargetFriends == true
                || AbilityDatabase.IsDangerousAoE(primaryAttack)
                || rangedAoEAbilities != null)
                allies = CombatAPI.GetAllies(unit);

            // Damage prediction does not depend on the caster's cell: computed once per enemy, not per cell.
            var damageByEnemy = new Dictionary<BaseUnitEntity, (int Min, int Max)>();

            foreach (var score in scores)
            {
                _scoredCells++;
                score.ThreatScore += CalculateThreatScore(unit, score.Node);

                score.AllyClusterPenalty = CalculateAllyClusterPenalty(score.Position, unit);

                ApplyBlackboardScores(score, score.Position, role, unit);

                tiles.TryGetValue(score.Node, out var originalTile);

                if (originalTile.Node != null)
                {
                    score.PathRiskScore = EvaluatePathRiskAi(
                        unit, unit.Position, score.Node, originalTile, tiles);
                }
                else
                {
                    score.PathRiskScore = EvaluatePathRiskSimple(
                        unit, unit.Position, score.Position);
                }

                _tHitBonus.Start();
                score.HitChanceBonus = CalculateHitChanceBonus(score.Position, enemies, weaponRange, isScatter, isMelee, unit, primaryAttack);
                _tHitBonus.Stop();

                {
                    float flankSum = 0f;
                    foreach (var enemy in enemies)
                    {
                        if (enemy == null || enemy.LifeState.IsDead) continue;
                        flankSum += CombatAPI.GetFlankingBonus(enemy, score.Position);
                    }
                    score.FlankingScore = flankSum * SC.FlankingPositionBonus;
                }

                if (score.HittableEnemyCount > 0)
                {
                    int initialLosCount = score.HittableEnemyCount;
                    _tHittable.Start();
                    int realCount = CombatAPI.CountHittableEnemiesFromPosition(
                        unit, score.Node, enemies, primaryAttack, allies);
                    _tHittable.Stop();
                    score.HittableEnemyCount = realCount;

                    if (realCount != initialLosCount)
                    {
                        float attackBase = score.HasLosToEnemy ? 20f : 0f;
                        if (realCount > 0)
                        {
                            attackBase += Math.Min(realCount, 3) * 10f;
                            if (realCount > 3) attackBase += (float)Math.Sqrt(realCount - 3) * 8f;
                        }
                        score.AttackScore = attackBase;
                    }
                }

                _tKill.Start();
                if (score.HittableEnemyCount > 0 && enemies != null && primaryAttack != null)
                {
                    int priorityCount = 0;
                    const float KILL_OPP_VALUE = 15f;

                    float currentAP = CombatAPI.GetCurrentAP(unit);
                    float attackAPCost = Math.Max(0.5f, CombatAPI.GetAbilityAPCost(primaryAttack));
                    int maxKillsThisTurn = Math.Max(1, (int)Math.Floor(currentAP / attackAPCost));

                    var killProbs = new List<float>(8);

                    foreach (var enemy in enemies)
                    {
                        if (enemy == null || enemy.LifeState.IsDead) continue;
                        string r;
                        if (!CombatAPI.CanTargetFromPosition(primaryAttack, score.Node, enemy, out r)) continue;

                        if (CombatAPI.IsPriorityTargetFor(enemy, unit))
                            priorityCount++;

                        //   The kill chance below is checked first: the safety check builds the attack's pattern
                        //   and only matters for an enemy this attack could actually finish.

                        if (!damageByEnemy.TryGetValue(enemy, out var dmg))
                        {
                            var (predMin, predMax, _) = CombatAPI.GetDamagePrediction(primaryAttack, enemy);
                            dmg = (predMin, predMax);
                            damageByEnemy[enemy] = dmg;
                        }
                        int minDmg = dmg.Min, maxDmg = dmg.Max;
                        if (maxDmg <= 0) continue;

                        int hp = enemy.Health?.HitPointsLeft ?? 100;
                        if (hp <= 0) continue;

                        float pKillIfHit;
                        if (minDmg >= hp) pKillIfHit = 1f;
                        else if (maxDmg >= hp)
                        {
                            float range = Math.Max(1f, maxDmg - minDmg);
                            pKillIfHit = (maxDmg - hp) / range;
                        }
                        else continue;

                        if (allies != null && !CombatHelpers.IsAttackSafeForTargetFromPosition(
                                primaryAttack, score.Position, unit, enemy, allies))
                            continue;

                        var hitInfo = CombatAPI.GetHitChanceFromPosition(primaryAttack, unit, score.Position, enemy);
                        if (hitInfo == null) continue;
                        float hitChance = Math.Max(0f, Math.Min(1f, hitInfo.HitChance / 100f));
                        if (hitChance <= 0f) continue;

                        killProbs.Add(hitChance * pKillIfHit);
                    }

                    if (killProbs.Count > 0)
                    {
                        killProbs.Sort();
                        killProbs.Reverse();
                        int n = Math.Min(killProbs.Count, maxKillsThisTurn);
                        float sum = 0f;
                        for (int i = 0; i < n; i++) sum += killProbs[i];
                        score.LowHPTargetBonus = KILL_OPP_VALUE * sum;
                    }
                    score.PriorityTargetBonus = priorityCount * 25f;
                }
                _tKill.Stop();

                {
                    var bodyGuardPart = unit.GetOptional<Kingmaker.UnitLogic.Parts.UnitPartBodyGuard>();
                    if (bodyGuardPart != null && bodyGuardPart.Defendant != null
                        && !bodyGuardPart.Defendant.LifeState.IsDead)
                    {
                        float distTiles = CombatAPI.MetersToTiles(
                            Vector3.Distance(score.Position, bodyGuardPart.Defendant.Position));
                        score.BodyGuardBonus = (distTiles < 1f) ? 30f : Math.Min(30f, 30f / distTiles);
                    }
                }

                if (role == AIRole.Tank && situation?.TargetingMap != null && situation.CombatantAllies != null)
                {
                    float bonus = 0f;
                    foreach (var ally in situation.CombatantAllies)
                    {
                        if (ally == null || ally == unit || !ally.IsConscious) continue;
                        float vuln = situation.TargetingMap.GetAllyVulnerability(ally);
                        if (vuln < 0.7f) continue;

                        float maxThreat = 0f;
                        if (situation.Enemies != null)
                        {
                            foreach (var enemy in situation.Enemies)
                            {
                                if (enemy == null || !enemy.IsConscious) continue;
                                float t = situation.TargetingMap.GetThreatScore(enemy, ally);
                                if (t > maxThreat) maxThreat = t;
                            }
                        }
                        if (maxThreat < 0.3f) continue;

                        float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(score.Position, ally.Position));
                        if (distTiles > 4f) continue;
                        float proximity = 1f - distTiles / 4f;
                        bonus += proximity * vuln * maxThreat * 30f;
                    }
                    score.AllyProtectionBonus = bonus;
                }


                if (lastMoveOrigin.HasValue)
                {
                    float distToLastOrigin = CombatAPI.MetersToTiles(
                        Vector3.Distance(score.Position, lastMoveOrigin.Value));
                    if (distToLastOrigin < 2f)
                    {
                        score.OscillationPenalty = 15f;
                    }
                }
            }

            //
            string selectedBy = "none";
            // Tier 1: hittable-optimal (DistanceScore >= 20) OR hittable-safe (HideFullRatio >= 0.8 + DistanceScore > 0).
            const float HIDE_SAFE_RATIO = 0.8f;
            Func<PositionScore, bool> tierHittableOptimal = s => s.CanStand && s.HittableEnemyCount > 0
                     && (s.DistanceScore >= 20f
                         || (s.HideFullRatio >= HIDE_SAFE_RATIO && s.DistanceScore > 0f));
            Func<PositionScore, bool> tierHittableClose = s => s.CanStand && s.HittableEnemyCount > 0 && s.DistanceScore > 0f;
            Func<PositionScore, bool> tierHittableRisky = s => s.CanStand && s.HittableEnemyCount > 0 && s.DistanceScore >= 0f;
            Func<PositionScore, bool> tierLosOptimal = s => s.CanStand && s.HasLosToEnemy && s.DistanceScore >= 20f;
            Func<PositionScore, bool> tierLosRisky = s => s.CanStand && s.HasLosToEnemy && s.DistanceScore >= 0f;

            // AoE coverage is the expensive part of the score (a pattern per cell x ability x aim), so it is scored
            // only where it can change the result. Tier membership does not depend on it, so only the first
            // non-empty tier competes. Within it, cells are scored best first; the bonus is at most
            // MaxCoverageBonus, so once a cell's score plus that maximum is below the best scored total, no remaining cell
            // can win. The selection below therefore picks the same cell as scoring every cell would.
            if (rangedAoEAbilities != null && enemies != null)
            {
                _tAoe.Start();
                Func<PositionScore, bool> competing = null;
                foreach (var tier in new[] { tierHittableOptimal, tierHittableClose, tierHittableRisky, tierLosOptimal, tierLosRisky })
                {
                    if (scores.Any(sc => sc != null && tier(sc))) { competing = tier; break; }
                }
                if (competing != null)
                {
                    int enemyCount = enemies.Count(e => e != null);  // the pattern count is over this whole list
                    float maxCoverageBonus = MaxCoverageBonus(enemyCount, rangedAoEAbilities.Any(IsSpreadShot));
                    float bestTotal = float.MinValue;
                    foreach (var cell in scores.Where(sc => sc != null && competing(sc)).OrderByDescending(sc => sc.TotalScore).ToList())
                    {
                        if (cell.TotalScore + maxCoverageBonus < bestTotal) break;
                        ScoreRangedAoECoverage(cell, unit, enemies, allies, rangedAoEAbilities, rangedAoEPatternInfos);
                        _aoeScoredCells++;
                        if (cell.TotalScore > bestTotal) bestTotal = cell.TotalScore;
                    }
                }
                _tAoe.Stop();
            }

            var best = CollectionHelper.MaxByWhere(scores, tierHittableOptimal, s => s.TotalScore);
            if (best != null)
                selectedBy = best.DistanceScore >= 20f ? "hittable-optimal" : "hittable-safe";

            if (best == null)
            {
                best = CollectionHelper.MaxByWhere(scores, tierHittableClose, s => s.TotalScore);
                if (best != null) selectedBy = "hittable-close";
            }

            if (best == null)
            {
                best = CollectionHelper.MaxByWhere(scores, tierHittableRisky, s => s.TotalScore);
                if (best != null) selectedBy = "hittable-risky";
            }

            if (best == null)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No hittable position found, fallback to LOS-based");
                best = CollectionHelper.MaxByWhere(scores, tierLosOptimal, s => s.TotalScore);
                if (best != null) selectedBy = "los-optimal";
            }

            if (best == null)
            {
                best = CollectionHelper.MaxByWhere(scores, tierLosRisky, s => s.TotalScore);
                if (best != null) selectedBy = "los-risky";
            }

            if (best != null)
            {
                BaseUnitEntity nearestEnemy = null;
                float nearestDist = float.MaxValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    if (e == null || e.LifeState.IsDead) continue;
                    float d = Vector3.Distance(best.Position, e.Position);
                    if (d < nearestDist) { nearestDist = d; nearestEnemy = e; }
                }
                float nearestTiles = nearestEnemy != null ? CombatAPI.MetersToTiles(nearestDist) : 0f;
                Log.Engine.Info($"[MovementAPI] FindRangedAttackPosition: Best=({best.Position.x:F1},{best.Position.z:F1}), score={best.TotalScore:F1}, nearestDist={nearestTiles:F1}t ({nearestEnemy?.CharacterName ?? "?"}), hittable={best.HittableEnemyCount}, cover={best.BestCover}, enemyLoS={(best.HasLosToEnemy ? 1 : 0)}, selectedBy={selectedBy}");

                if (Main.IsDebugEnabled)
                {
                    Log.Engine.Debug($"[MovementAPI] Best breakdown: Cover={best.CoverScore:F1}, " +
                        $"Hide={best.HideScore:F1}(F{best.HideFullRatio:F2}/A{best.HideAnyRatio:F2}), " +
                        $"Distance={best.DistanceScore:F1}, " +
                        $"Threat=-{best.ThreatScore:F1}, TurnThreat=-{best.EnemyTurnThreatSum:F1}, " +
                        $"StayAway={best.StayingAwayScore:F2}({best.StayingAwayBonus:F1}), " +
                        $"Attack={best.AttackScore:F1}, AoeCov={best.AoeHitCountBonus:F1}, " +
                        $"Hit={best.HitChanceBonus:F1}, Path=-{best.PathRiskScore:F1}, " +
                        $"AllyC=-{best.AllyClusterPenalty:F1}, Flank={best.FlankingScore:F1}, " +
                        $"Osc=-{best.OscillationPenalty:F1}, " +
                        $"Exposure=-{best.ExposureScore:F1}, " +
                        $"Prio=+{best.PriorityTargetBonus:F1}, LowHP=+{best.LowHPTargetBonus:F1}, BG=+{best.BodyGuardBonus:F1}, " +
                        $"ST=+{best.SharedTargetBonus:F1}, Tac={best.TacticalAdjustment:F1}, Splash=+{best.MeleeAoESplashBonus:F1}");

                    if (rangedAoEAbilities != null)
                    {
                        var aoeDiag = best.BestAoeAbility != null
                            ? $"ability={best.BestAoeAbility.Name}, splash={best.BestAoeSplash}"
                            : $"all {rangedAoEAbilities.Count} AoE abilities returned splash=0 or blocked";
                        var unsafeNote = best.AoeUnsafeBlockedCount > 0
                            ? $", unsafeBlocked={best.AoeUnsafeBlockedCount}/{rangedAoEAbilities.Count}"
                            : "";
                        Log.Engine.Debug($"[MovementAPI] Best AoE diagnostic: {aoeDiag}, " +
                            $"bonus={best.AoeHitCountBonus:F1} (Best at ({best.Position.x:F1},{best.Position.z:F1}), hittable={best.HittableEnemyCount}){unsafeNote}");
                    }

                }
            }
            else
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No better position found for ranged character with MP={predictedMP:F1}");
            }

            _resultBest = best;
            return best;
            }
            finally
            {
                FindRangedCache[_cacheKey] = new BestPositionCacheEntry { Result = _resultBest?.Clone() };
                if (_searchTimer.ElapsedMilliseconds >= 250)
                    Log.Engine.Warn($"[Perf] FindRangedAttackPositionSync: {unit?.CharacterName} took {_searchTimer.ElapsedMilliseconds}ms " +
                        $"(cells={_scoredCells}, hitChance={_tHitBonus.ElapsedMilliseconds}ms, hittable={_tHittable.ElapsedMilliseconds}ms, " +
                        $"killChance={_tKill.ElapsedMilliseconds}ms, aoeCoverage={_tAoe.ElapsedMilliseconds}ms/{_aoeScoredCells} cells, predictedMP={predictedMP:F1})");
            }
        }

        /// <summary>
        /// Upper bound for the ranged AoE coverage bonus: a directional pattern (cone, ray, sector) starts at the
        /// caster, so it can only reach enemies within its radius of the cell. Returns true when two or more enemies
        /// could be inside, or when the pattern's reach is not known from its radius (burst, scatter, ram, circle).
        /// </summary>
        private static bool CanCoverTwoEnemies(CombatAPI.PatternInfo pattern, Vector3 casterPosition, List<BaseUnitEntity> aliveEnemies)
        {
            if (pattern == null || !pattern.CanBeDirectional || pattern.IsRamAbility || pattern.Radius <= 0f)
                return true;

            // Margin covers the caster's and a large enemy's footprint (up to 4x4 cells) around their centers.
            float reach = pattern.Radius + 3f;
            int inReach = 0;
            for (int i = 0; i < aliveEnemies.Count; i++)
            {
                if (CombatAPI.MetersToTiles(Vector3.Distance(casterPosition, aliveEnemies[i].Position)) > reach) continue;
                if (++inReach >= 2) return true;
            }
            return false;
        }

        /// <summary>
        /// Ranged AoE coverage bonus for one cell (and the LowHPTargetBonus discount when every AoE aim from it
        /// would hit an ally). Scored only for cells that can still win the selection, see FindRangedAttackPositionSync.
        /// </summary>
        private const float AoeBonusPerExtraEnemy = 12f;

        /// <summary>Worth of a burst that is safe from a cell even when it hits no second enemy, in extra enemies:
        /// lets the caster prefer a cell where an ally is out of the spread over an otherwise equal one.</summary>
        private const float SafeSpreadShotValue = 0.35f;

        /// <summary>Upper bound of the coverage bonus for one cell, used to stop scoring cells that cannot win.</summary>
        private static float MaxCoverageBonus(int enemyCount, bool anySpreadShot) =>
            (Math.Max(0, enemyCount - 1) + (anySpreadShot ? SafeSpreadShotValue : 0f)) * AoeBonusPerExtraEnemy;

        /// <summary>Ranged burst and scatter shots without an area pattern: scored with ScatterShotPredictor.</summary>
        private static bool IsSpreadShot(AbilityData ability) =>
            ScatterShotPredictor.AppliesTo(ability) && CombatAPI.GetAoERadius(ability) <= 0;

        /// <summary>
        /// Best burst from this cell at one of the nearest enemies, valued by the game's spread lines and
        /// overpenetration: the expected damage it puts on enemies other than the target, in units of the damage
        /// it puts on the target, plus a little for being safe at all. An aim whose bullets would reach allies
        /// counts for nothing (when friendly-fire avoidance is on). Only the straight aim is judged here; the
        /// executor may still find an edge aim from the cell the caster ends up in.
        /// </summary>
        private static (float bonus, int splash, bool blocked) ScoreSpreadShot(AbilityData ability, BaseUnitEntity unit,
            Vector3 position, List<BaseUnitEntity> nearestEnemies, int candidateCount, int enemyTotal, bool checkAllies)
        {
            float bestValue = 0f;
            int bestSplash = 0;
            bool anySafe = false, anyUnsafe = false;
            for (int ci = 0; ci < candidateCount; ci++)
            {
                var forecast = ScatterShotPredictor.ForUnitTarget(ability, unit, position, nearestEnemies[ci]);
                if (!forecast.Valid || forecast.TargetHits < 0.5f) continue;
                if (checkAllies && !forecast.IsSafe)
                {
                    anyUnsafe = true;
                    continue;
                }
                anySafe = true;
                float extra = Math.Min(Math.Max(0, enemyTotal - 1),
                    (forecast.EnemyHits - forecast.TargetHits) / Math.Max(forecast.TargetHits, 0.5f));
                float value = extra + SafeSpreadShotValue;
                if (value <= bestValue) continue;
                bestValue = value;
                bestSplash = 1 + (int)Math.Round(extra);
            }
            return (bestValue * AoeBonusPerExtraEnemy, bestSplash, anyUnsafe && !anySafe);
        }

        private static void ScoreRangedAoECoverage(PositionScore score, BaseUnitEntity unit, List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies, List<AbilityData> rangedAoEAbilities, List<CombatAPI.PatternInfo> rangedAoEPatternInfos)
        {
            if (rangedAoEAbilities != null && enemies != null)
            {
                var aliveEnemies = new List<BaseUnitEntity>();
                foreach (var e in enemies)
                {
                    if (e != null && !e.LifeState.IsDead) aliveEnemies.Add(e);
                }
                if (aliveEnemies.Count > 0)
                {
                    // top-3 by distance to score.Position
                    aliveEnemies.Sort((a, b) =>
                        Vector3.Distance(score.Position, a.Position).CompareTo(
                            Vector3.Distance(score.Position, b.Position)));
                    int candidateCount = Math.Min(3, aliveEnemies.Count);

                    int maxAoeCount = 0;
                    float bestBonus = 0f;
                    AbilityData bestAoeAbility = null;
                    int unsafeBlockedAbilities = 0;
                    int enemyTotal = aliveEnemies.Count;

                    // The ally-safety check and the pattern count both build the ability's pattern, which is
                    // the expensive part of this search (hundreds of cells x abilities x candidates). Each is
                    // skipped only where it cannot change the score:
                    //  - a directional pattern starts at the caster, so when fewer than 2 enemies are within
                    //    its radius of this cell it cannot earn the coverage bonus;
                    //  - safety is checked only for a count that would raise the ability's best, or while the
                    //    LowHPTargetBonus discount below still needs to know whether any aim is safe.
                    bool needSafeAim = score.LowHPTargetBonus > 0;
                    for (int ai = 0; ai < rangedAoEAbilities.Count; ai++)
                    {
                        if (IsSpreadShot(rangedAoEAbilities[ai]))
                        {
                            var spread = ScoreSpreadShot(rangedAoEAbilities[ai], unit, score.Position, aliveEnemies,
                                candidateCount, enemyTotal, allies != null && AoESafetyChecker.AvoidsFriendlyFire(unit));
                            if (spread.blocked) unsafeBlockedAbilities++;
                            if (spread.bonus > bestBonus)
                            {
                                bestBonus = spread.bonus;
                                maxAoeCount = spread.splash;
                                bestAoeAbility = rangedAoEAbilities[ai];
                            }
                            continue;
                        }

                        int abilityMaxCount = 0;
                        bool foundSafeForAbility = false;
                        bool foundUnsafeForAbility = false;
                        bool canCover = CanCoverTwoEnemies(rangedAoEPatternInfos[ai], score.Position, aliveEnemies);

                        for (int ci = 0; ci < candidateCount; ci++)
                        {
                            var candidate = aliveEnemies[ci];
                            int aoeCount = canCover
                                ? CombatAPI.CountEnemiesInPattern(rangedAoEAbilities[ai], candidate.Position, score.Position, enemies)
                                : 0;
                            bool raisesBest = aoeCount >= 2 && aoeCount > abilityMaxCount;
                            bool needSafety = raisesBest || (needSafeAim && !foundSafeForAbility);
                            if (!needSafety) continue;

                            if (allies != null && !CombatHelpers.IsAttackSafeForTargetFromPosition(
                                    rangedAoEAbilities[ai], score.Position, unit, candidate, allies))
                            {
                                foundUnsafeForAbility = true;
                                continue;
                            }

                            foundSafeForAbility = true;
                            if (aoeCount > abilityMaxCount) abilityMaxCount = aoeCount;
                        }

                        if (foundUnsafeForAbility && !foundSafeForAbility) unsafeBlockedAbilities++;
                        float abilityBonus = abilityMaxCount >= 2 ? (abilityMaxCount - 1) * AoeBonusPerExtraEnemy : 0f;
                        if (abilityBonus > bestBonus)
                        {
                            bestBonus = abilityBonus;
                            maxAoeCount = abilityMaxCount;
                            bestAoeAbility = rangedAoEAbilities[ai];
                        }
                    }

                    score.AoeHitCountBonus = bestBonus;
                    score.BestAoeAbility = bestAoeAbility;
                    score.BestAoeSplash = maxAoeCount;
                    score.AoeUnsafeBlockedCount = unsafeBlockedAbilities;
                }
            }

            if (rangedAoEAbilities != null && rangedAoEAbilities.Count > 0
                && score.AoeUnsafeBlockedCount == rangedAoEAbilities.Count
                && score.LowHPTargetBonus > 0)
            {
                score.LowHPTargetBonus *= 0.5f;
            }
        }

        public static PositionScore FindMeleeAttackPositionSync(
            BaseUnitEntity unit,
            BaseUnitEntity target,
            float meleeRange = 2f,
            float predictedMP = 0f,
            AIRole role = AIRole.Auto,
            AbilityData meleeAoEAbility = null,
            List<BaseUnitEntity> enemies = null,
            Vector3? lastMoveOrigin = null)
        {
            if (unit == null || target == null) return null;

            FindMeleeCalls++;

            int meleeLastMoveOriginQ = lastMoveOrigin.HasValue
                ? ((int)(lastMoveOrigin.Value.x * 100)) ^ (((int)(lastMoveOrigin.Value.z * 100)) << 16)
                : 0;
            var _meleeCacheKey = new MeleePositionKey
            {
                UnitId = unit.GetHashCode(),
                TargetId = target.GetHashCode(),
                MeleeRangeQ = (int)(meleeRange * 100),
                PredictedMPQ = (int)(predictedMP * 100),
                Role = (int)role,
                MeleeAoEAbilityId = meleeAoEAbility?.GetHashCode() ?? 0,
                EnemiesHash = ComputeEnemiesContentHash(enemies),
                LastMoveOriginQ = meleeLastMoveOriginQ
            };
            if (FindMeleeCache.TryGetValue(_meleeCacheKey, out var _meleeCachedEntry))
            {
                FindMeleeCacheHits++;
                Log.Engine.Info($"[Perf] FindMeleeAttackPositionSync: CACHE HIT unit={unit.CharacterName}");
                return _meleeCachedEntry.Result?.Clone();
            }
            FindMeleeCacheMisses++;

            PositionScore _meleeResultBest = null;
            try {
            var tiles = predictedMP > 0
                ? FindAllReachableTilesWithThreatsSync(unit, predictedMP)
                : FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No reachable tiles for melee approach (predictedMP={predictedMP:F1})");
                return null;
            }

            var targetPos = target.Position;
            var unitPos = unit.Position;

            // A non-Tank meleeing an add should not pick the side that puts it first in the boss's reach.
            // Attacking the boss itself is a deliberate choice, so no penalty then.
            var frontline = enemies != null ? BuildFrontlineExposure(unit, enemies) : FrontlineExposureContext.None;
            if (frontline.Bosses.Contains(target)) frontline = FrontlineExposureContext.None;

            // Stay out of teammates' bursts at this target: a melee unit in the lanes gets the shot called off.
            var lanes = FiringLanes.Toward(unit, target);

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);

            var candidates = new List<PositionScore>();

            foreach (var kvp in tiles)
            {
                var aiCell = kvp.Value;
                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;

                if (!BattlefieldGrid.Instance.ValidateNode(unit, node))
                    continue;

                var pos = node.Vector3Position;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit))
                    continue;

                float distToTargetTiles = CombatAPI.GetDistanceInTiles(pos, target);

                if (distToTargetTiles > meleeRange) continue;

                if (distToTargetTiles < 0.5f) continue;

                float score = 100f;

                float distFromUnit = Vector3.Distance(pos, unitPos);
                score -= distFromUnit * 2f;

                float flankBonus = CombatAPI.GetFlankingBonus(target, pos);
                score += flankBonus * SC.FlankingMeleeBonus;

                float destThreatScore = CalculateThreatScore(unit, node);
                float pathThreatScore = PathRiskOf(unit, aiCell, tiles, out _);
                float threatScore = destThreatScore + pathThreatScore;
                score -= threatScore;

                var posScore = new PositionScore
                {
                    Node = node,
                    CanStand = true,
                    APCost = aiCell.Length,
                    DistanceScore = score,
                    ThreatScore = threatScore,
                    FrontlineExposurePenalty = GetFrontlineExposurePenalty(frontline, pos),
                    FiringLanePenalty = lanes.PenaltyAt(pos)
                };

                if (enemies != null && enemies.Count > 0)
                {
                    var pm = _currentPredictedMoves;
                    var hideComponents = pm != null
                        ? TileScorerPort.GetEnsuredCoverComponents(node, unit.SizeRect, enemies, pm)
                        : TileScorerPort.GetHideScoreComponents(node, unit.SizeRect, enemies);
                    posScore.ApplyHideComponents(hideComponents);

                    float turnThreatSum = 0f;
                    foreach (var e in enemies)
                    {
                        if (e == null || e.LifeState.IsDead) continue;
                        turnThreatSum += CombatAPI.GetEnemyTurnThreatScore(e, node.Vector3Position);
                    }
                    posScore.EnemyTurnThreatSum = turnThreatSum;
                }

                ApplyBlackboardScores(posScore, pos, role, unit);

                if (aiCell.Node != null)
                {
                    posScore.PathRiskScore = EvaluatePathRiskAi(
                        unit, unitPos, node, aiCell, tiles);
                }
                else
                {
                    posScore.PathRiskScore = EvaluatePathRiskSimple(
                        unit, unitPos, pos);
                }

                if (meleeAoEAbility != null && enemies != null)
                {
                    int splashCount = CombatAPI.CountEnemiesInPattern(
                        meleeAoEAbility, targetPos, pos, enemies);
                    if (splashCount >= 2)
                    {
                        posScore.MeleeAoESplashBonus = (splashCount - 1) * 12f;
                    }
                }

                if (lastMoveOrigin.HasValue)
                {
                    float distToLastOrigin = CombatAPI.MetersToTiles(
                        Vector3.Distance(pos, lastMoveOrigin.Value));
                    if (distToLastOrigin < 2f)
                    {
                        posScore.OscillationPenalty = 15f;
                    }
                }

                candidates.Add(posScore);
            }

            if (candidates.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No melee attack positions within range");
                return null;
            }

            var best = CollectionHelper.MaxBy(candidates, c => c.TotalScore);
            float finalDistTiles = CombatAPI.GetDistanceInTiles(best.Position, target);
            Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: Melee position at ({best.Position.x:F1},{best.Position.z:F1}) " +
                $"dist={finalDistTiles:F1} tiles (range={meleeRange:F0}), score={best.TotalScore:F1}" +
                (lanes.IsEmpty ? "" : $", firingLane=-{best.FiringLanePenalty:F1} (worst candidate -{MaxLanePenalty(candidates):F1})"));

            _meleeResultBest = best;
            return best;
            }
            finally
            {
                FindMeleeCache[_meleeCacheKey] = new BestPositionCacheEntry { Result = _meleeResultBest?.Clone() };
            }
        }

        private static float MaxLanePenalty(List<PositionScore> candidates)
        {
            float max = 0f;
            foreach (var c in candidates) if (c.FiringLanePenalty > max) max = c.FiringLanePenalty;
            return max;
        }

        /// <summary>
        ///
        /// </summary>
        public static PositionScore FindRetreatPositionSync(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            float minSafeDistance = 8f,
            float predictedMP = 0f,
            AIRole role = AIRole.Auto)
        {
            return FindRetreatPositionSync(unit, enemies, minSafeDistance, 0f, predictedMP,
                role, null, 0f);
        }

        public static PositionScore FindRetreatPositionSync(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            float minSafeDistance,
            float maxSafeDistance,
            float predictedMP,
            AIRole role,
            Vector3? familiarPosition,
            float maxFamiliarDistanceMeters)
        {
            if (unit == null || enemies == null || enemies.Count == 0)
                return null;

            FindRetreatCalls++;

            int familiarPosQ = familiarPosition.HasValue
                ? ((int)(familiarPosition.Value.x * 100)) ^ (((int)(familiarPosition.Value.z * 100)) << 16)
                : 0;
            var _retreatCacheKey = new RetreatPositionKey
            {
                UnitId = unit.GetHashCode(),
                EnemiesHash = ComputeEnemiesContentHash(enemies),
                MinSafeDistQ = (int)(minSafeDistance * 100),
                MaxSafeDistQ = (int)(maxSafeDistance * 100),
                PredictedMPQ = (int)(predictedMP * 100),
                Role = (int)role,
                FamiliarPositionQ = familiarPosQ,
                MaxFamiliarDistQ = (int)(maxFamiliarDistanceMeters * 100)
            };
            if (FindRetreatCache.TryGetValue(_retreatCacheKey, out var _retreatCachedEntry))
            {
                FindRetreatCacheHits++;
                Log.Engine.Info($"[Perf] FindRetreatPositionSync: CACHE HIT unit={unit.CharacterName}");
                return _retreatCachedEntry.Result?.Clone();
            }
            FindRetreatCacheMisses++;

            PositionScore _retreatResultBest = null;
            try {
            var tiles = predictedMP > 0
                ? FindAllReachableTilesWithThreatsSync(unit, predictedMP)
                : FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No reachable tiles for retreat (predictedMP={predictedMP:F1})");
                return null;
            }

            var frontline = BuildFrontlineExposure(unit, enemies);

            Vector3 enemyCenter = Vector3.zero;
            int count = 0;
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                enemyCenter += enemy.Position;
                count++;
            }
            if (count == 0) return null;
            enemyCenter /= count;

            var retreatDir = (unit.Position - enemyCenter).normalized;

            var currentNode = unit.Position.GetNearestNodeXZ();

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);

            var candidates = new List<PositionScore>();

            foreach (var kvp in tiles)
            {
                var aiCell = kvp.Value;
                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;
                if (node == currentNode) continue;

                if (!BattlefieldGrid.Instance.ValidateNode(unit, node))
                    continue;

                var pos = node.Vector3Position;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit))
                    continue;

                float nearestEnemyDist = float.MaxValue;
                int hittableFromLos = 0;
                foreach (var enemy in enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    float d = CombatAPI.MetersToTiles(Vector3.Distance(pos, enemy.Position));
                    if (d < nearestEnemyDist) nearestEnemyDist = d;

                    try
                    {
                        var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                        if (enemyNode != null)
                        {
                            var los = LosCalculations.GetWarhammerLos(enemyNode, enemy.SizeRect, node, unit.SizeRect);
                            if (los.CoverType != LosCalculations.CoverType.Invisible)
                                hittableFromLos++;
                        }
                    }
                    catch { }
                }

                if (nearestEnemyDist < minSafeDistance) continue;

                float familiarDistPenalty = 0f;
                if (familiarPosition.HasValue && maxFamiliarDistanceMeters > 0)
                {
                    float distToFamiliar = Vector3.Distance(pos, familiarPosition.Value);
                    if (distToFamiliar > maxFamiliarDistanceMeters)
                    {
                        familiarDistPenalty = (distToFamiliar - maxFamiliarDistanceMeters) * 5f;
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Retreat pos ({pos.x:F1},{pos.z:F1}) too far from familiar: {distToFamiliar:F1}m > {maxFamiliarDistanceMeters:F1}m, penalty={familiarDistPenalty:F1}");
                    }
                }

                float weaponRangePenalty = 0f;
                if (maxSafeDistance > 0 && nearestEnemyDist > maxSafeDistance)
                {
                    float excess = nearestEnemyDist - maxSafeDistance;
                    weaponRangePenalty = excess * excess * 10f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Retreat pos ({pos.x:F1},{pos.z:F1}) exceeds weapon range: {nearestEnemyDist:F1} > {maxSafeDistance:F1}, penalty={weaponRangePenalty:F1}");
                }

                float effectiveDistForScore = maxSafeDistance > 0
                    ? Math.Min(nearestEnemyDist, maxSafeDistance)
                    : nearestEnemyDist;
                float distScore = effectiveDistForScore * 2f;

                var moveDir = (pos - unit.Position).normalized;
                float directionBonus = Vector3.Dot(moveDir, retreatDir) * 10f;

                float moveDist = Vector3.Distance(unit.Position, pos);
                float moveDistPenalty = moveDist * 0.5f;

                float destThreatScore = CalculateThreatScore(unit, node);
                float pathThreatScore = PathRiskOf(unit, aiCell, tiles, out _);

                float allyClusterPenalty = CalculateAllyClusterPenalty(pos, unit);

                float retreatTurnThreat = 0f;
                for (int ei = 0; ei < enemies.Count; ei++)
                {
                    var te = enemies[ei];
                    if (te == null || te.LifeState.IsDead) continue;
                    retreatTurnThreat += CombatAPI.GetEnemyTurnThreatScore(te, pos);
                }

                var score = new PositionScore
                {
                    Node = node,
                    CanStand = true,
                    APCost = aiCell.Length,
                    DistanceScore = distScore + directionBonus - moveDistPenalty - familiarDistPenalty - weaponRangePenalty,
                    ThreatScore = destThreatScore + pathThreatScore,
                    AllyClusterPenalty = allyClusterPenalty,
                    EnemyTurnThreatSum = retreatTurnThreat,
                    FrontlineExposurePenalty = GetFrontlineExposurePenalty(frontline, pos)
                };

                ApplyBlackboardScores(score, pos, role, unit);

                if (aiCell.Node != null)
                {
                    score.PathRiskScore = EvaluatePathRiskAi(
                        unit, unit.Position, node, aiCell, tiles);
                }
                else
                {
                    score.PathRiskScore = EvaluatePathRiskSimple(
                        unit, unit.Position, pos);
                }

                try
                {
                    var hideComp = TileScorerPort.GetHideScoreComponents(node, unit.SizeRect, enemies);
                    score.ApplyHideComponents(hideComp);
                }
                catch (System.Exception ex)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] hide score silent");
                }

                try
                {
                    float stayingAway = TileScorerPort.GetStayingAwayScore(node, unit, enemies);
                    score.StayingAwayScore = stayingAway;
                    score.StayingAwayBonus = stayingAway * 40f;
                }
                catch (System.Exception ex)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] retreat staying-away silent");
                }

                score.HittableEnemyCount = hittableFromLos;
                if (score.HittableEnemyCount > 0)
                {
                    score.AttackScore = score.HittableEnemyCount * 15f;
                }
                else if (nearestEnemyDist <= (maxSafeDistance > 0 ? maxSafeDistance : float.MaxValue))
                {
                    score.AttackScore = -25f;
                }

                candidates.Add(score);
            }

            if (candidates.Count == 0)
            {
                Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: No safe retreat positions at {minSafeDistance:F1} tiles, fallback to farthest reachable");

                PositionScore farthestCandidate = null;
                float farthestDist = 0f;

                foreach (var kvp in tiles)
                {
                    var aiCell = kvp.Value;
                    var node = aiCell.Node as CustomGridNodeBase;
                    if (node == null || !aiCell.IsCanStand) continue;
                    if (node == currentNode) continue;

                    var pos = node.Vector3Position;

                    if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit))
                        continue;

                    float nearestEnemyDist = float.MaxValue;
                    foreach (var enemy in enemies)
                    {
                        if (enemy == null || enemy.LifeState.IsDead) continue;
                        float d = CombatAPI.MetersToTiles(Vector3.Distance(pos, enemy.Position));
                        if (d < nearestEnemyDist) nearestEnemyDist = d;
                    }

                    float currentDist = CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, enemies[0].Position));
                    if (nearestEnemyDist > currentDist && nearestEnemyDist > farthestDist)
                    {
                        farthestDist = nearestEnemyDist;
                        farthestCandidate = new PositionScore
                        {
                            Node = node,
                            CanStand = true,
                            DistanceScore = nearestEnemyDist
                        };
                    }
                }

                if (farthestCandidate != null)
                {
                    Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: Fallback retreat to ({farthestCandidate.Position.x:F1},{farthestCandidate.Position.z:F1}) dist={farthestDist:F1} tiles");
                    _retreatResultBest = farthestCandidate;
                    return farthestCandidate;
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No retreat positions at all");
                return null;
            }

            var best = CollectionHelper.MaxByWhere(candidates,
                c => c.HittableEnemyCount > 0,
                c => c.TotalScore);

            if (best == null)
            {
                best = CollectionHelper.MaxBy(candidates, c => c.TotalScore);
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No hittable retreat positions, using best overall");
            }

            if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Retreat to ({best.Position.x:F1},{best.Position.z:F1}) score={best.TotalScore:F1}, hittable={best.HittableEnemyCount}");

            _retreatResultBest = best;
            return best;
            }
            finally
            {
                FindRetreatCache[_retreatCacheKey] = new BestPositionCacheEntry { Result = _retreatResultBest?.Clone() };
            }
        }

        public static PositionScore FindBestApproachPosition(
            BaseUnitEntity unit,
            BaseUnitEntity target,
            float predictedMP = 0f)
        {
            if (unit == null || target == null) return null;

            var tiles = predictedMP > 0
                ? FindAllReachableTilesWithThreatsSync(unit, predictedMP)
                : FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No reachable tiles for approach");
                return null;
            }

            var targetPos = target.Position;

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);

            var singleTargetList = new List<BaseUnitEntity>(1) { target };
            // Free hits rank before distance: the straight-line closest cell is often the one that walks past an enemy, ends in
            // the reach of one the unit may not attack, or makes it a boss's closest target.
            var hazards = ApproachHazards.For(unit, target);
            Func<WarhammerPathAiCell, int> freeHitsOf = c => CostlyFreeHits(unit, c, tiles, hazards);

            // Closeness by walking, not straight line: across a wall or a drop the straight-line closest cell may be no
            // nearer at all (the cell above an enemy on a lower floor). Cells beyond the search count as farther than all.
            // Built on first use: the clean A* early return below needs none.
            Dictionary<GraphNode, float> walking = null;
            float WalkingMeters(GraphNode n, Vector3 p)
            {
                walking ??= WalkingCostsTo(unit, target);
                if (walking.Count == 0) return Vector3.Distance(p, targetPos);
                return walking.TryGetValue(n, out float c)
                    ? c * CombatAPI.GridCellSize
                    : MaxWalkingCostSearch * CombatAPI.GridCellSize + Vector3.Distance(p, targetPos);
            }


            PositionScore poisonedApproach = null;
            float poisonedApproachDist = float.MaxValue;
            int poisonedApproachHits = 0;
            // A non-hittable step along the route around enemy reach: progress where straight-line closeness is blocked.
            PositionScore routeApproach = null;
            int routeApproachHits = int.MaxValue;
            var pathResult = FindApproachAlongPath(unit, targetPos, tiles, freeHitsOf);
            if (pathResult != null)
            {
                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pathResult.Position, unit))
                {
                    Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: A* approach REJECTED — destination in damaging AoE ({pathResult.Position.x:F1},{pathResult.Position.z:F1})");
                }
                else
                {
                    int pathHittable = pathResult.Node != null
                        ? CombatAPI.CountHittableEnemiesFromPosition(unit, pathResult.Node, singleTargetList, null, null)
                        : 0;
                    int pathPoisonSteps = 0;
                    int pathFreeHits = 0;
                    if (pathResult.Node != null && tiles.TryGetValue(pathResult.Node, out var pathCell))
                    {
                        PathRiskOf(unit, pathCell, tiles, out pathPoisonSteps);
                        pathFreeHits = freeHitsOf(pathCell);
                    }
                    if (pathHittable > 0)
                    {
                        pathResult.HittableEnemyCount = pathHittable;
                        pathResult.HasLosToEnemy = true;
                        Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: A* approach to ({pathResult.Position.x:F1},{pathResult.Position.z:F1}) dist={Vector3.Distance(pathResult.Position, targetPos):F1}m, pathRisk={pathResult.PathRiskScore:F1}, poisonSteps={pathPoisonSteps}, freeHits={pathFreeHits}, hittable={pathHittable} to {target.CharacterName}");
                        if (pathPoisonSteps == 0 && pathFreeHits == 0)
                            return pathResult;
                        // The route crosses damaging ground or hands out free hits: let the search below weigh a clean approach first.
                        poisonedApproach = pathResult;
                        poisonedApproachDist = WalkingMeters(pathResult.Node, pathResult.Position) + pathPoisonSteps * DAMAGING_STEP_DETOUR_METERS;
                        poisonedApproachHits = pathFreeHits;
                    }
                    else if (pathPoisonSteps == 0)
                    {
                        routeApproach = pathResult;
                        routeApproachHits = pathFreeHits;
                    }
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* approach hittable=0 ({pathResult.Position.x:F1},{pathResult.Position.z:F1}), freeHits={pathFreeHits}, trying Euclidean hittable-first");
                }
            }
            else
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* path failed, falling back to Euclidean approach");
            }

            PositionScore hittableCandidate = null;
            float hittableClosestDist = float.MaxValue;
            float hittableLowestRisk = float.MaxValue;
            int hittableBestCount = 0;
            int hittableFewestHits = int.MaxValue;

            PositionScore closestCandidate = null;
            float closestDist = float.MaxValue;
            float lowestPathRisk = float.MaxValue;
            int closestFewestHits = int.MaxValue;

            foreach (var kvp in tiles)
            {
                var aiCell = kvp.Value;
                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;

                var pos = node.Vector3Position;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit)) continue;

                float distToTarget = WalkingMeters(node, pos);

                float pathRisk = PathRiskOf(unit, aiCell, tiles, out int damagingSteps);
                // A path through poison or fire must cost more than a slightly longer approach around it.
                distToTarget += damagingSteps * DAMAGING_STEP_DETOUR_METERS;

                int hittable = CombatAPI.CountHittableEnemiesFromPosition(unit, node, singleTargetList, null, null);
                int freeHits = freeHitsOf(aiCell);

                if (hittable > 0)
                {
                    if (IsBetterApproach(freeHits, distToTarget, pathRisk, hittableFewestHits, hittableClosestDist, hittableLowestRisk))
                    {
                        hittableFewestHits = freeHits;
                        hittableClosestDist = distToTarget;
                        hittableLowestRisk = pathRisk;
                        hittableBestCount = hittable;
                        hittableCandidate = new PositionScore
                        {
                            Node = node,
                            CanStand = true,
                            DistanceScore = 100f - distToTarget,
                            PathRiskScore = pathRisk,
                            HittableEnemyCount = hittable,
                            HasLosToEnemy = true
                        };
                    }
                }
                else
                {
                    if (IsBetterApproach(freeHits, distToTarget, pathRisk, closestFewestHits, closestDist, lowestPathRisk))
                    {
                        closestFewestHits = freeHits;
                        closestDist = distToTarget;
                        lowestPathRisk = pathRisk;
                        closestCandidate = new PositionScore
                        {
                            Node = node,
                            CanStand = true,
                            DistanceScore = 100f - distToTarget,
                            PathRiskScore = pathRisk,
                        };
                    }
                }
            }

            // A hittable cell beats a non-hittable one unless it costs more free hits.
            if (hittableCandidate != null && closestCandidate != null && closestFewestHits < hittableFewestHits)
                hittableCandidate = null;
            if (hittableCandidate != null && routeApproach != null && routeApproachHits < hittableFewestHits)
                hittableCandidate = null;

            // Keep the A* approach that crosses poison or hands out free hits only if no hittable cell is better: fewer free
            // hits first, then closer once both are charged per poisoned step.
            if (poisonedApproach != null
                && (hittableCandidate == null
                    || hittableFewestHits > poisonedApproachHits
                    || (hittableFewestHits == poisonedApproachHits && hittableClosestDist >= poisonedApproachDist))
                && (closestCandidate == null || closestFewestHits >= poisonedApproachHits))
                return poisonedApproach;

            // Without a shot this turn, a step along the real route around enemy reach beats the straight-line closest cell
            // (which may be behind the boss or inside its reach) unless that cell costs fewer free hits.
            if (hittableCandidate == null && routeApproach != null
                && (closestCandidate == null || routeApproachHits <= closestFewestHits))
            {
                Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: A* route approach to ({routeApproach.Position.x:F1},{routeApproach.Position.z:F1}) dist={Vector3.Distance(routeApproach.Position, targetPos):F1}m, freeHits={routeApproachHits} to {target.CharacterName}");
                return routeApproach;
            }

            if (hittableCandidate != null)
            {
                Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: Euclidean approach (hittable) to ({hittableCandidate.Position.x:F1},{hittableCandidate.Position.z:F1}) dist={hittableClosestDist:F1}m, pathRisk={hittableLowestRisk:F1}, freeHits={hittableFewestHits}, hittable={hittableBestCount} to {target.CharacterName}");
                return hittableCandidate;
            }

            if (closestCandidate != null)
            {
                Log.Engine.Info($"[MovementAPI] {unit.CharacterName}: Euclidean approach (closest, hittable=0) to ({closestCandidate.Position.x:F1},{closestCandidate.Position.z:F1}) dist={closestDist:F1}m, pathRisk={lowestPathRisk:F1}, freeHits={closestFewestHits} to {target.CharacterName}");
            }

            return closestCandidate;
        }

        /// <summary>Approach ranking: fewer costly free hits (CostlyFreeHits), then closer, then lower path risk.</summary>
        private static bool IsBetterApproach(int freeHits, float dist, float pathRisk, int bestHits, float bestDist, float bestRisk)
        {
            if (freeHits != bestHits) return freeHits < bestHits;
            if (dist != bestDist) return dist < bestDist;
            return pathRisk < bestRisk;
        }

        /// <param name="freeHitsOf">Free hits of stopping at a cell (CostlyFreeHits); the farthest step along the route that
        /// costs none is taken, else the farthest step.</param>
        private static PositionScore FindApproachAlongPath(
            BaseUnitEntity unit,
            Vector3 targetPos,
            Dictionary<GraphNode, WarhammerPathAiCell> reachableTiles,
            Func<WarhammerPathAiCell, int> freeHitsOf = null)
        {
            try
            {
                var agent = unit.View?.MovementAgent;
                if (agent == null) return null;

                string unitId = unit.UniqueId;
                float currentDistToTarget = Vector3.Distance(unit.Position, targetPos);

                if (_approachPathCache.TryGetValue(unitId, out var cached))
                {
                    float targetMoved = Vector3.Distance(cached.TargetPosition, targetPos);
                    if (targetMoved < APPROACH_CACHE_INVALIDATION_DIST && cached.Path != null && cached.Path.Count >= 2)
                    {
                        int foundIdx = FindNearestNodeOnPath(unit.Position, cached.Path);
                        if (foundIdx >= 0 && foundIdx < cached.Path.Count - 1)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Using cached approach path ({cached.Path.Count} nodes, current at step {foundIdx})");

                            int cachedMinIdx = Math.Max(foundIdx + 1, 1);
                            var cachedResult = SearchApproachPhase1(unit, cached.Path, cachedMinIdx,
                                reachableTiles, targetPos, currentDistToTarget, freeHitsOf, true, out bool cachedClean);
                            // A step with free hits may only mean the cached route is stale (an enemy now stands on it):
                            // compute a fresh one instead.
                            if (cachedResult != null && cachedClean) return cachedResult;
                        }
                    }

                    _approachPathCache.Remove(unitId);
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Cached path stale — invalidating, computing fresh path");
                }

                // With the game's threatening-area cost, so the route bends around enemy reach instead of through it.
                var fullPath = TurnBasedPathfindingService.Instance.FindPathTB_Blocking(
                    agent, targetPos, limitRangeByActionPoints: false,
                    ignoreThreateningAreaCost: false);

                if (fullPath == null || fullPath.error || fullPath.path == null || fullPath.path.Count < 2)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* path to target failed or too short");
                    return null;
                }

                var pathNodes = fullPath.path;

                if (pathNodes.Count >= 5)
                {
                    _approachPathCache[unitId] = new CachedApproachPath
                    {
                        TargetId = null,
                        TargetPosition = targetPos,
                        Path = new List<GraphNode>(pathNodes)
                    };
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Fresh A* path has {pathNodes.Count} nodes, currentDist={currentDistToTarget:F1}");

                // The farthest step that costs no free hits, else the farthest closer step (the caller weighs its hits).
                var freshResult = SearchApproachPhase1(unit, pathNodes, 1, reachableTiles, targetPos, currentDistToTarget,
                    freeHitsOf, true, out _);
                if (freshResult != null) return freshResult;

                float bestEucDist = float.MaxValue;
                foreach (var kvp in reachableTiles)
                {
                    var tileNode = kvp.Value.Node as CustomGridNodeBase;
                    if (tileNode == null || !kvp.Value.IsCanStand) continue;
                    float d = Vector3.Distance(tileNode.Vector3Position, targetPos);
                    if (d < bestEucDist) bestEucDist = d;
                }

                float eucProgress = currentDistToTarget - bestEucDist;
                if (eucProgress >= 1.0f)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Euclidean progress={eucProgress:F1}m sufficient — deferring to Euclidean");
                    return null;
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: Euclidean stuck (progress={eucProgress:F1}m) — following A* path detour");
                var detour = SearchApproachPhase1(unit, pathNodes, 1, reachableTiles, targetPos, currentDistToTarget,
                    freeHitsOf, false, out _);
                if (detour == null && Main.IsDebugEnabled)
                    Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: No A* detour node found ({reachableTiles.Count} reachable tiles)");
                return detour;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] FindApproachAlongPath error");
                return null;
            }
        }

        private static PositionScore SearchApproachPhase1(
            BaseUnitEntity unit,
            List<GraphNode> pathNodes,
            int minIdx,
            Dictionary<GraphNode, WarhammerPathAiCell> reachableTiles,
            Vector3 targetPos,
            float currentDistToTarget,
            Func<WarhammerPathAiCell, int> freeHitsOf,
            bool requireCloser,
            out bool clean)
        {
            // Walks the path from its far end: the first reachable step that costs no free hits (freeHitsOf), else the
            // farthest acceptable step (clean = false). requireCloser: the step must also be closer in a straight line.
            clean = false;
            PositionScore fallback = null;
            for (int i = pathNodes.Count - 1; i >= minIdx; i--)
            {
                var pathNode = pathNodes[i];
                if (!reachableTiles.TryGetValue(pathNode, out var aiCell)) continue;

                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;

                float distToTarget = Vector3.Distance(node.Vector3Position, targetPos);

                if (requireCloser && distToTarget >= currentDistToTarget)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* step {i} skipped — not closer (dist={distToTarget:F1} >= current={currentDistToTarget:F1})");
                    continue;
                }

                if (Vector3.Distance(node.Vector3Position, unit.Position) < 1.5f)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* step {i} skipped — same as current position");
                    continue;
                }

                float pathRisk = PathRiskOf(unit, aiCell, reachableTiles, out _);
                var step = new PositionScore
                {
                    Node = node,
                    CanStand = true,
                    DistanceScore = 100f - distToTarget,
                    PathRiskScore = pathRisk
                };
                if (freeHitsOf != null && freeHitsOf(aiCell) > 0)
                {
                    if (fallback == null) fallback = step;
                    continue;
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] {unit.CharacterName}: A* approach node at step {i}/{pathNodes.Count - 1}, dist={distToTarget:F1}, pathRisk={pathRisk:F1}");
                clean = true;
                return step;
            }

            return fallback;
        }

        private static int FindNearestNodeOnPath(Vector3 position, List<GraphNode> path)
        {
            int bestIdx = -1;
            float bestDist = float.MaxValue;

            int searchLimit = Math.Min(path.Count, path.Count / 2 + 5);
            for (int i = 0; i < searchLimit; i++)
            {
                var node = path[i] as CustomGridNodeBase;
                if (node == null) continue;

                float dist = Vector3.Distance(position, node.Vector3Position);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                }
            }

            return bestDist < 2.7f ? bestIdx : -1;
        }

        #endregion
    }
}
