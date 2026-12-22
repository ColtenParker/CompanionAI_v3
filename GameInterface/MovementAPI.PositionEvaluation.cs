using System;
using System.Collections.Generic;
using System.Diagnostics;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Logging;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.View.Covers;
using Pathfinding;
using UnityEngine;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Position Evaluation

        private static long _perfLosTicks;
        private static int _perfLosCount;

        // Plan-scope dedup cache.
        //
        private sealed class EvalSnapshot
        {
            public BaseUnitEntity Unit;
            public int EnemiesCount;
            public MovementGoal Goal;
            public float TargetDistance;
            public float MinSafeDistance;
            public int ReachableTileCount;
            public List<PositionScore> Snapshot;
            public int Frame;
        }
        private static readonly Dictionary<long, EvalSnapshot> _evalCache = new Dictionary<long, EvalSnapshot>();

        public static int EvalCacheHits;
        public static int EvalCacheMisses;

        public static int FindRangedCalls;

        public struct BestPositionKey : System.IEquatable<BestPositionKey>
        {
            public int UnitId;
            public long EnemiesHash;
            public int WeaponRangeQ;
            public int MinSafeDistQ;
            public int PredictedMPQ;
            public int Role;
            public int LastMoveOriginQ;
            public int SituationId;

            public bool Equals(BestPositionKey other) =>
                UnitId == other.UnitId
                && EnemiesHash == other.EnemiesHash
                && WeaponRangeQ == other.WeaponRangeQ
                && MinSafeDistQ == other.MinSafeDistQ
                && PredictedMPQ == other.PredictedMPQ
                && Role == other.Role
                && LastMoveOriginQ == other.LastMoveOriginQ
                && SituationId == other.SituationId;

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = UnitId;
                    h = h * 31 + (int)EnemiesHash;
                    h = h * 31 + (int)(EnemiesHash >> 32);
                    h = h * 31 + WeaponRangeQ;
                    h = h * 31 + MinSafeDistQ;
                    h = h * 31 + PredictedMPQ;
                    h = h * 31 + Role;
                    h = h * 31 + LastMoveOriginQ;
                    h = h * 31 + SituationId;
                    return h;
                }
            }

            public override bool Equals(object obj) => obj is BestPositionKey k && Equals(k);
        }

        public sealed class BestPositionCacheEntry { public PositionScore Result; }
        public static readonly Dictionary<BestPositionKey, BestPositionCacheEntry> FindRangedCache = new Dictionary<BestPositionKey, BestPositionCacheEntry>();
        public static int FindRangedCacheHits;
        public static int FindRangedCacheMisses;

        public struct MeleePositionKey : System.IEquatable<MeleePositionKey>
        {
            public int UnitId;
            public int TargetId;
            public int MeleeRangeQ;
            public int PredictedMPQ;
            public int Role;
            public int MeleeAoEAbilityId;
            public long EnemiesHash;
            public int LastMoveOriginQ;

            public bool Equals(MeleePositionKey other) =>
                UnitId == other.UnitId
                && TargetId == other.TargetId
                && MeleeRangeQ == other.MeleeRangeQ
                && PredictedMPQ == other.PredictedMPQ
                && Role == other.Role
                && MeleeAoEAbilityId == other.MeleeAoEAbilityId
                && EnemiesHash == other.EnemiesHash
                && LastMoveOriginQ == other.LastMoveOriginQ;

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = UnitId;
                    h = h * 31 + TargetId;
                    h = h * 31 + MeleeRangeQ;
                    h = h * 31 + PredictedMPQ;
                    h = h * 31 + Role;
                    h = h * 31 + MeleeAoEAbilityId;
                    h = h * 31 + (int)EnemiesHash;
                    h = h * 31 + (int)(EnemiesHash >> 32);
                    h = h * 31 + LastMoveOriginQ;
                    return h;
                }
            }

            public override bool Equals(object obj) => obj is MeleePositionKey k && Equals(k);
        }

        public static readonly Dictionary<MeleePositionKey, BestPositionCacheEntry> FindMeleeCache = new Dictionary<MeleePositionKey, BestPositionCacheEntry>();
        public static int FindMeleeCalls;
        public static int FindMeleeCacheHits;
        public static int FindMeleeCacheMisses;

        public struct RetreatPositionKey : System.IEquatable<RetreatPositionKey>
        {
            public int UnitId;
            public long EnemiesHash;
            public int MinSafeDistQ;
            public int MaxSafeDistQ;
            public int PredictedMPQ;
            public int Role;
            public int FamiliarPositionQ;
            public int MaxFamiliarDistQ;

            public bool Equals(RetreatPositionKey other) =>
                UnitId == other.UnitId
                && EnemiesHash == other.EnemiesHash
                && MinSafeDistQ == other.MinSafeDistQ
                && MaxSafeDistQ == other.MaxSafeDistQ
                && PredictedMPQ == other.PredictedMPQ
                && Role == other.Role
                && FamiliarPositionQ == other.FamiliarPositionQ
                && MaxFamiliarDistQ == other.MaxFamiliarDistQ;

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = UnitId;
                    h = h * 31 + (int)EnemiesHash;
                    h = h * 31 + (int)(EnemiesHash >> 32);
                    h = h * 31 + MinSafeDistQ;
                    h = h * 31 + MaxSafeDistQ;
                    h = h * 31 + PredictedMPQ;
                    h = h * 31 + Role;
                    h = h * 31 + FamiliarPositionQ;
                    h = h * 31 + MaxFamiliarDistQ;
                    return h;
                }
            }

            public override bool Equals(object obj) => obj is RetreatPositionKey k && Equals(k);
        }

        public static readonly Dictionary<RetreatPositionKey, BestPositionCacheEntry> FindRetreatCache = new Dictionary<RetreatPositionKey, BestPositionCacheEntry>();
        public static int FindRetreatCalls;
        public static int FindRetreatCacheHits;
        public static int FindRetreatCacheMisses;

        public static long ComputeEnemiesContentHash(System.Collections.Generic.List<BaseUnitEntity> enemies)
        {
            unchecked
            {
                long h = 17;
                if (enemies != null)
                {
                    h = h * 31 + enemies.Count;
                    for (int i = 0; i < enemies.Count; i++)
                        h = h * 31 + (enemies[i]?.GetHashCode() ?? 0);
                }
                return h;
            }
        }

        public static void ClearEvaluationCache()
        {
            int beforeSize = _evalCache.Count;
            if (beforeSize == 0)  // nothing worth logging, but the whole-result caches can still hold entries
            {
                FindRangedCache.Clear();
                FindMeleeCache.Clear();
                FindRetreatCache.Clear();
                return;
            }
            int frame = UnityEngine.Time.frameCount;
            string callers;
            try
            {
                var st = new StackTrace(1, false);
                var sb = new System.Text.StringBuilder(64);
                int n = Math.Min(3, st.FrameCount);
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) sb.Append(" ← ");
                    var m = st.GetFrame(i).GetMethod();
                    sb.Append(m?.DeclaringType?.Name ?? "?").Append('.').Append(m?.Name ?? "?");
                }
                callers = sb.ToString();
            }
            catch { callers = "?"; }
            Log.Engine.Debug($"[Perf] ClearEvaluationCache: cleared {beforeSize} eval + {FindRangedCache.Count} ranged + {FindMeleeCache.Count} melee + {FindRetreatCache.Count} retreat entries " +
                $"(rangedH={FindRangedCacheHits} rangedM={FindRangedCacheMisses} meleeH={FindMeleeCacheHits} meleeM={FindMeleeCacheMisses} retreatH={FindRetreatCacheHits} retreatM={FindRetreatCacheMisses}), frame={frame}, callers={callers}");
            _evalCache.Clear();
            FindRangedCache.Clear();
            FindRangedCacheHits = 0;
            FindRangedCacheMisses = 0;
            FindMeleeCache.Clear();
            FindMeleeCacheHits = 0;
            FindMeleeCacheMisses = 0;
            FindRetreatCache.Clear();
            FindRetreatCacheHits = 0;
            FindRetreatCacheMisses = 0;
        }

        // ─────────────────────────────────────────────────────────────────────
        // ─────────────────────────────────────────────────────────────────────

        private static long ComputeEvalArgKey(BaseUnitEntity unit, int reachableTileCount, List<BaseUnitEntity> enemies, int enemyCount, MovementGoal goal, float targetDistance, float minSafeDistance)
        {
            unchecked
            {
                long h = 17;
                h = h * 31 + (unit?.GetHashCode() ?? 0);
                h = h * 31 + reachableTileCount;
                h = h * 31 + enemyCount;
                h = h * 31 + (int)goal;
                h = h * 31 + (int)(targetDistance * 100);
                h = h * 31 + (int)(minSafeDistance * 100);
                if (enemies != null)
                    for (int i = 0; i < enemies.Count; i++)
                        h = h * 31 + (enemies[i]?.GetHashCode() ?? 0);
                return h;
            }
        }

        private static bool TryGetCachedEval(long argKey, BaseUnitEntity unit, int enemyCount, MovementGoal goal, float targetDistance, float minSafeDistance, int reachableTileCount, string callers, int frame, out List<PositionScore> result)
        {
            result = null;
            if (_evalCache.TryGetValue(argKey, out var snap))
            {
                string rejectReason = null;
                if (!ReferenceEquals(snap.Unit, unit))
                    rejectReason = $"unit-ref ({snap.Unit?.CharacterName}→{unit?.CharacterName})";
                else if (snap.Goal != goal)
                    rejectReason = $"goal ({snap.Goal}→{goal})";
                else if (snap.TargetDistance != targetDistance)
                    rejectReason = $"targetDist ({snap.TargetDistance}→{targetDistance})";
                else if (snap.MinSafeDistance != minSafeDistance)
                    rejectReason = $"minSafe ({snap.MinSafeDistance}→{minSafeDistance})";
                else if (snap.ReachableTileCount != reachableTileCount)
                    rejectReason = $"tileCount ({snap.ReachableTileCount}→{reachableTileCount})";
                else if (snap.EnemiesCount != enemyCount)
                    rejectReason = $"enemyCount ({snap.EnemiesCount}→{enemyCount})";

                if (rejectReason == null)
                {
                    EvalCacheHits++;
                    var copy = new List<PositionScore>(snap.Snapshot.Count);
                    foreach (var s in snap.Snapshot) copy.Add(s.Clone());
                    Log.Engine.Info($"[Perf] EvaluateAllPositions: CACHE HIT key=0x{argKey:X}, {copy.Count} scores cloned, frame={frame}, callers={callers}");
                    result = copy;
                    return true;
                }
                EvalCacheMisses++;
                Log.Engine.Debug($"[Perf] EvaluateAllPositions: cache REJECT key=0x{argKey:X} reason={rejectReason}, frame={frame}, callers={callers}");
            }
            else
            {
                EvalCacheMisses++;
                Log.Engine.Debug($"[Perf] EvaluateAllPositions: cache MISS key=0x{argKey:X} (cache size={_evalCache.Count}), frame={frame}, callers={callers}");
            }
            return false;
        }

        private static void StoreEvalCache(long argKey, List<PositionScore> scores, BaseUnitEntity unit, int enemyCount, MovementGoal goal, float targetDistance, float minSafeDistance, int reachableTileCount, int frame)
        {
            var snapshot = new List<PositionScore>(scores.Count);
            foreach (var s in scores) snapshot.Add(s.Clone());
            _evalCache[argKey] = new EvalSnapshot
            {
                Unit = unit,
                EnemiesCount = enemyCount,
                Goal = goal,
                TargetDistance = targetDistance,
                MinSafeDistance = minSafeDistance,
                ReachableTileCount = reachableTileCount,
                Snapshot = snapshot,
                Frame = frame
            };
        }

        public class EvalState
        {
            public long ArgKey;
            public BaseUnitEntity Unit;
            public List<KeyValuePair<GraphNode, WarhammerPathAiCell>> Tiles;
            public List<BaseUnitEntity> Enemies;
            public MovementGoal Goal;
            public float TargetDistance;
            public float MinSafeDistance;
            public int EnemyCount;
            public int ReachableTileCount;
            public int NextTileIndex;
            public List<PositionScore> Scores;
            public bool Done;
            public List<PositionScore> Result;
            public FrontlineExposureContext Frontline;
            public string Callers;
            public long StartTicks;
        }

        public static EvalState BeginEvaluateAllPositions(
            BaseUnitEntity unit,
            Dictionary<GraphNode, WarhammerPathAiCell> reachableTiles,
            List<BaseUnitEntity> enemies,
            MovementGoal goal,
            float targetDistance = 10f,
            float minSafeDistance = 5f)
        {
            if (unit == null || reachableTiles == null || reachableTiles.Count == 0)
                return new EvalState { Done = true, Result = new List<PositionScore>() };

            _perfLosTicks = 0;
            _perfLosCount = 0;
            int enemyCount = enemies?.Count ?? 0;
            long argKey = ComputeEvalArgKey(unit, reachableTiles.Count, enemies, enemyCount, goal, targetDistance, minSafeDistance);

            string callers = GetEvalCallerStack();
            int frame = UnityEngine.Time.frameCount;

            if (TryGetCachedEval(argKey, unit, enemyCount, goal, targetDistance, minSafeDistance, reachableTiles.Count, callers, frame, out var cached))
                return new EvalState { Done = true, Result = cached };

            return new EvalState
            {
                ArgKey = argKey,
                Unit = unit,
                Tiles = new List<KeyValuePair<GraphNode, WarhammerPathAiCell>>(reachableTiles),
                Enemies = enemies,
                Goal = goal,
                TargetDistance = targetDistance,
                MinSafeDistance = minSafeDistance,
                EnemyCount = enemyCount,
                ReachableTileCount = reachableTiles.Count,
                NextTileIndex = 0,
                Scores = new List<PositionScore>(),
                Frontline = BuildFrontlineExposure(unit, enemies),
                Done = false,
                Callers = callers,
                StartTicks = Stopwatch.GetTimestamp()
            };
        }

        public static bool EvaluateAllPositionsIncrementalStep(EvalState state, float budgetMs)
        {
            if (state == null || state.Done) return true;

            long stepStart = Stopwatch.GetTimestamp();
            long budgetTicks = budgetMs >= float.MaxValue
                ? long.MaxValue
                : (long)(budgetMs * Stopwatch.Frequency / 1000.0);

            while (state.NextTileIndex < state.Tiles.Count)
            {
                var kvp = state.Tiles[state.NextTileIndex];
                state.NextTileIndex++;

                var node = kvp.Key as CustomGridNodeBase;
                var cell = kvp.Value;
                if (node == null || !cell.IsCanStand)
                    continue;

                var score = EvaluatePosition(state.Unit, node, cell, state.Enemies, state.Goal, state.TargetDistance, state.MinSafeDistance, state.Frontline);
                state.Scores.Add(score);

                if ((Stopwatch.GetTimestamp() - stepStart) >= budgetTicks)
                    return false;
            }

            long totalTicks = Stopwatch.GetTimestamp() - state.StartTicks;
            double totalMs = totalTicks * 1000.0 / Stopwatch.Frequency;
            Log.Engine.Debug($"[Perf] EvaluateAllPositions(incr): {state.Scores.Count}t × {state.EnemyCount}e, total {totalMs:F1}ms, goal={state.Goal}, unit={state.Unit?.CharacterName}, key=0x{state.ArgKey:X}, callers={state.Callers}");

            StoreEvalCache(state.ArgKey, state.Scores, state.Unit, state.EnemyCount, state.Goal, state.TargetDistance, state.MinSafeDistance, state.ReachableTileCount, UnityEngine.Time.frameCount);
            state.Result = state.Scores;
            state.Done = true;
            return true;
        }

        private static string GetEvalCallerStack()
        {
            try
            {
                var st = new StackTrace(2, false);
                var sb = new System.Text.StringBuilder(64);
                int n = Math.Min(3, st.FrameCount);
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) sb.Append(" ← ");
                    var m = st.GetFrame(i).GetMethod();
                    sb.Append(m?.DeclaringType?.Name ?? "?").Append('.').Append(m?.Name ?? "?");
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                Log.Engine.Debug($"[Perf] caller stack parse failed: {ex.Message}");
                return "?";
            }
        }

        public static EvalState BeginPrecompute(BaseUnitEntity unit, CompanionAI_v3.Analysis.Situation situation)
        {
            if (unit == null || situation == null || situation.Enemies == null || situation.Enemies.Count == 0)
                return null;

            if (situation.WeaponRotationAvailable && situation.HasWeaponSwitchBonus && !situation.HasAttackedThisTurn)
                return null;

            float predictedMP = situation.MPBuffExpectedRecovery > 0 ? situation.MPBuffExpectedRecovery : 0f;
            var tiles = predictedMP > 0
                ? FindAllReachableTilesWithThreatsSync(unit, predictedMP)
                : FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0) return null;

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);
            var aiCells = new Dictionary<GraphNode, WarhammerPathAiCell>();
            foreach (var kvp in tiles)
            {
                var aiCell = kvp.Value;
                var node = aiCell.Node as CustomGridNodeBase;
                if (node == null || !aiCell.IsCanStand) continue;
                if (!BattlefieldGrid.Instance.ValidateNode(unit, node)) continue;
                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(node.Vector3Position, unit)) continue;
                aiCells[kvp.Key] = aiCell;
            }
            if (aiCells.Count == 0) return null;

            float weaponRange = situation.BlendedAttackRange > 0
                ? situation.BlendedAttackRange
                : situation.WeaponRange.EffectiveRange;
            if (weaponRange <= 0f) weaponRange = Settings.SC.FallbackWeaponRange;
            return BeginEvaluateAllPositions(unit, aiCells, situation.Enemies, MovementGoal.RangedAttackPosition, weaponRange, situation.MinSafeDistance);
        }

        public static List<PositionScore> EvaluateAllPositions(
            BaseUnitEntity unit,
            Dictionary<GraphNode, WarhammerPathAiCell> reachableTiles,
            List<BaseUnitEntity> enemies,
            MovementGoal goal,
            float targetDistance = 10f,
            float minSafeDistance = 5f)
        {
            var scores = new List<PositionScore>();
            if (unit == null || reachableTiles == null || reachableTiles.Count == 0)
                return scores;

            var state = BeginEvaluateAllPositions(unit, reachableTiles, enemies, goal, targetDistance, minSafeDistance);
            while (!EvaluateAllPositionsIncrementalStep(state, float.MaxValue)) { }
            return state.Result ?? scores;
        }

        public static PositionScore EvaluatePosition(
            BaseUnitEntity unit,
            CustomGridNodeBase node,
            WarhammerPathAiCell cell,
            List<BaseUnitEntity> enemies,
            MovementGoal goal,
            float targetDistance = 10f,
            float minSafeDistance = 5f,
            FrontlineExposureContext frontline = null)
        {
            var score = new PositionScore
            {
                Node = node,
                CanStand = cell.IsCanStand,
                APCost = cell.Length,
                ProvokedAttacks = cell.ProvokedAttacks,
                BestCover = LosCalculations.CoverType.None
            };

            if (enemies == null || enemies.Count == 0)
                return score;

            float fireEfficiencySum = 0f;
            float nearestEnemyDist = float.MaxValue;
            bool hasAnyLos = false;
            int hittableFromLos = 0;
            int validEnemyCount = 0;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;

                var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                if (enemyNode == null) continue;

                validEnemyCount++;

                float dist = CombatAPI.MetersToTiles(Vector3.Distance(node.Vector3Position, enemy.Position));
                if (dist < nearestEnemyDist) nearestEnemyDist = dist;

                try
                {
                    long losStart = Stopwatch.GetTimestamp();
                    var los = LosCalculations.GetWarhammerLos(enemyNode, enemy.SizeRect, node, unit.SizeRect);
                    _perfLosTicks += Stopwatch.GetTimestamp() - losStart;
                    _perfLosCount++;
                    var coverType = los.CoverType;

                    if (coverType != LosCalculations.CoverType.Invisible)
                    {
                        hasAnyLos = true;
                        hittableFromLos++;
                    }

                    float fireEff = 0f;
                    switch (coverType)
                    {
                        case LosCalculations.CoverType.None:      fireEff = 1.0f;    break;
                        case LosCalculations.CoverType.Half:      fireEff = 0.02f;   break;
                        case LosCalculations.CoverType.Full:      fireEff = 0.0004f; break;
                        case LosCalculations.CoverType.Invisible: fireEff = 0f;      break;
                    }
                    fireEfficiencySum += fireEff;

                    if (coverType > score.BestCover)
                        score.BestCover = coverType;
                }
                catch { }
            }

            float avgFireEff = validEnemyCount > 0 ? fireEfficiencySum / validEnemyCount : 0f;
            score.CoverScore = avgFireEff * 30f;
            score.HasLosToEnemy = hasAnyLos;
            score.HittableEnemyCount = hittableFromLos;

            var pm = _currentPredictedMoves;
            var hideComponents = pm != null
                ? TileScorerPort.GetEnsuredCoverComponents(node, unit.SizeRect, enemies, pm)
                : TileScorerPort.GetHideScoreComponents(node, unit.SizeRect, enemies);
            score.ApplyHideComponents(hideComponents);

            float turnThreatSum = 0f;
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                turnThreatSum += CombatAPI.GetEnemyTurnThreatScore(enemy, node.Vector3Position);
            }
            score.EnemyTurnThreatSum = turnThreatSum;

            // Single-tile callers (EvaluateCurrentPosition) pass no precomputed context: build it here, once.
            if (frontline == null) frontline = BuildFrontlineExposure(unit, enemies);
            score.FrontlineExposurePenalty = GetFrontlineExposurePenalty(frontline, node.Vector3Position);

            //
            //
            score.ExposureScore = hittableFromLos > 0
                ? Mathf.Sqrt(hittableFromLos) * 10f
                : 0f;

            score.StayingAwayScore = TileScorerPort.GetStayingAwayScore(node, unit, enemies);
            float stayingWeight;
            switch (goal)
            {
                case MovementGoal.Retreat:              stayingWeight = 40f; break;
                case MovementGoal.FindCover:            stayingWeight = 30f; break;
                case MovementGoal.RangedAttackPosition: stayingWeight = 25f; break;
                case MovementGoal.MaintainDistance:     stayingWeight = 20f; break;
                default:                                 stayingWeight = 10f; break;
            }
            score.StayingAwayBonus = score.StayingAwayScore * stayingWeight;

            switch (goal)
            {
                case MovementGoal.FindCover:
                case MovementGoal.Retreat:
                    score.DistanceScore = Math.Min(30f, nearestEnemyDist * 2f);
                    break;

                case MovementGoal.MaintainDistance:
                    float distDiff = Math.Abs(nearestEnemyDist - targetDistance);
                    score.DistanceScore = Math.Max(0f, 20f - distDiff * 2f);
                    break;

                case MovementGoal.ApproachEnemy:
                    score.DistanceScore = Math.Max(0f, 30f - nearestEnemyDist * 2f);
                    break;

                case MovementGoal.AttackPosition:
                    if (nearestEnemyDist <= targetDistance && nearestEnemyDist >= 3f)
                        score.DistanceScore = 25f;
                    else if (nearestEnemyDist <= targetDistance)
                        score.DistanceScore = 15f;
                    else
                        score.DistanceScore = 0f;
                    break;

                case MovementGoal.RangedAttackPosition:
                    float weaponRange = targetDistance;

                    if (nearestEnemyDist < minSafeDistance)
                    {
                        score.DistanceScore = -50f + nearestEnemyDist * 5f;
                    }
                    else if (nearestEnemyDist <= weaponRange)
                    {
                        float distRatio = weaponRange > 0.1f ? (nearestEnemyDist / weaponRange) : 0.5f;
                        float optimalRatio = 0.5f;
                        float deviation = Math.Abs(distRatio - optimalRatio);
                        score.DistanceScore = 25f - (deviation * deviation) * 60f;
                    }
                    else
                    {
                        score.DistanceScore = Math.Max(0f, 10f - (nearestEnemyDist - weaponRange) * 2f);
                    }
                    break;
            }

            score.ThreatScore = cell.ProvokedAttacks * WEIGHT_AOO + cell.EnteredAoE * WEIGHT_AOE_ENTRY;

            if (hasAnyLos && nearestEnemyDist <= targetDistance)
                score.AttackScore = 20f;

            //
            if (hittableFromLos > 0)
            {
                int hc = hittableFromLos;
                float baseBonus = Math.Min(hc, 3) * 10f;
                float extraBonus = hc > 3 ? (float)Math.Sqrt(hc - 3) * 8f : 0f;
                score.AttackScore += baseBonus + extraBonus;
            }

            return score;
        }

        #endregion
    }
}
