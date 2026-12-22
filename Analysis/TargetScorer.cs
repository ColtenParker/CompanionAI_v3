using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.View.Covers;  // LosCalculations.CoverType
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.LLM;
using CompanionAI_v3.Settings;
using Kingmaker.Blueprints.Classes.Experience;  // UnitDifficultyType
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class TargetScorer
    {
        #region Weight Classes

        public class EnemyWeights
        {
            public float HPPercent { get; set; }
            public float Distance { get; set; }
            public float Threat { get; set; }
            public float CanKill { get; set; }
            public float Hittable { get; set; }
            public float DebuffState { get; set; }
            public float SpecialRole { get; set; }
            public float Difficulty { get; set; }
            public float TurnUrgency { get; set; }
            public float SquishyThreat { get; set; }
        }

        public class AllyWeights
        {
            public float HPPercent { get; set; }
            public float Distance { get; set; }
            public float AllyRole { get; set; }       // Tank > DPS > Support
            public float InDanger { get; set; }
            public float MissingHP { get; set; }
        }

        #endregion

        #region Scoring Constants

        // ── ScoreEnemy ──
        private const float ENEMY_BASE_SCORE = 50f;
        private const float ENEMY_ONE_HIT_KILL_BONUS = 60f;
        private const float ENEMY_THREAT_MULTIPLIER = 30f;
        private const float ENEMY_HITTABLE_BONUS = 25f;
        private const float ENEMY_NOT_HITTABLE_PENALTY = 15f;
        private const float ENEMY_DEBUFF_BONUS = 20f;
        private const float ENEMY_HEALER_BONUS = 20f;
        private const float ENEMY_CASTER_BONUS = 15f;
        private const float ENEMY_SHARED_TARGET_BONUS = 50f;
        private const float ENEMY_ALLIES_TARGETING_BONUS = 15f;
        private const float ENEMY_TANK_PROXIMITY_BONUS = 30f;
        private const float ENEMY_CONFIRMED_KILL_BASE = 40f;
        private const float ENEMY_KILL_EFFICIENCY_RATE = 5f;
        private const float ENEMY_KILL_EFFICIENCY_CAP = 50f;
        private const float ENEMY_MULTI_KILL_BONUS = 20f;
        private const float ENEMY_AOE_CLUSTER_BONUS = 10f;
        private const float ENEMY_KILL_OVERKILL_RATE = 4f;
        private const float ENEMY_KILL_OVERKILL_CAP = 20f;

        // ── Hit Chance (ScoreEnemy) ──
        private const float HIT_VERY_LOW_PENALTY = 25f;
        private const float HIT_LOW_PENALTY = 15f;
        private const float HIT_HIGH_BONUS = 10f;
        private const float OPTIMAL_RANGE_BONUS = 8f;
        private const float FULL_COVER_PENALTY = 20f;
        private const float HALF_COVER_PENALTY = 6f;

        // ── ScoreAllyForHealing ──
        private const float HEAL_CRITICAL_HP_BONUS = 80f;
        private const float HEAL_HIGH_HP_BONUS = 50f;
        private const float HEAL_MODERATE_HP_BONUS = 20f;
        private const float HEAL_UNNEEDED_PENALTY = 30f;
        private const float HEAL_ALLY_DANGER_BONUS = 25f;
        private const float HEAL_MISSING_HP_COEFFICIENT = 0.3f;

        // ── Turn Order ──
        private const float TURN_ALREADY_ACTED_PENALTY = 10f;
        private const float TURN_URGENCY_BASE = 25f;
        private const float TURN_URGENCY_POSITION_RATE = 5f;
        private const float ALLY_IMMINENT_TURN_BONUS = 15f;

        // ── GetBuffPriority ──
        private const float BUFF_TANK_PRIORITY = 30f;
        private const float BUFF_DPS_PRIORITY = 20f;
        private const float BUFF_SUPPORT_PRIORITY = 10f;
        private const float BUFF_SELF_PENALTY = 5f;
        private const float BUFF_LOW_HP_BONUS = 15f;

        // ── Isolation / Proximity (ScoreEnemy) ──
        private const float TARGET_ISOLATION_THRESHOLD = 20f;
        private const float TARGET_ISOLATION_RATE = 2f;
        private const float TARGET_PROXIMITY_THRESHOLD = 8f;
        private const float TARGET_PROXIMITY_BONUS = 10f;

        // ── Reachability (Phase 2b) ──
        private const float REACHABILITY_UNREACHABLE_PENALTY = 30f;
        private const float REACHABILITY_CHASE_PENALTY_RATE = 20f;

        // ── SquishyThreat (Phase 4) ──
        private const float SQUISHY_THREAT_MULTIPLIER = 25f;

        private const float PRIORITY_TARGET_BONUS = 40f;

        // ── Boss duty: comparative advantage (ScoreEnemy) ──
        // Score swing per unit of (relEff - pivot); relEff = damage vs boss / best damage vs lower-tier enemies.
        private const float BOSS_DUTY_WEIGHT = 60f;
        // relEff at which the boss and the adds are equally good targets; above it the boss is favoured.
        private const float BOSS_DUTY_PIVOT = 0.7f;
        // relEff is clamped so one extreme ratio cannot dominate the rest of the score.
        private const float BOSS_DUTY_MAX_REL_EFF = 1.5f;

        // ── Feed denial (ScoreEnemy) ──
        // Bonus (x P(kill)) for killing a unit that an enemy feeder could otherwise devour.
        private const float FEED_DENY_KILL_BONUS = 30f;
        // Devour's target condition in the prologue boss brain: allies at or below 70% HP become food.
        private const float FEED_HP_THRESHOLD = 70f;
        // Penalty for wounding a healthy unit into feeder range without killing it.
        private const float FEED_RISK_PENALTY = 25f;
        // Flat pull toward any unit a living feeder could devour: each meal heals the feeder far more than one
        // attack on it deals, so emptying its larder comes first for everyone but the tank holding it.
        private const float FEED_LARDER_BONUS = 25f;
        // Push away from a feeder that still has food, for the same reason.
        private const float FEEDER_HAS_FOOD_PENALTY = 40f;

        // ── Difficulty (ScoreEnemy) ──
        private const float DIFFICULTY_ELITE = 8f;
        private const float DIFFICULTY_MINIBOSS = 15f;
        private const float DIFFICULTY_BOSS = 25f;
        private const float DIFFICULTY_CHAPTER_BOSS = 30f;

        // ── EvaluateThreat Fallback ──
        private const float THREAT_FALLBACK = 0.5f;

        #endregion

        #region LLM Advisor Context (Phase 4)

        private static TurnState _activeTurnState;

        public static void SetActiveTurnState(TurnState turnState)
        {
            _activeTurnState = turnState;
        }

        public static void ClearActiveTurnState()
        {
            _activeTurnState = null;
        }

        public static ScorerWeights GetActiveScorerWeights()
        {
            return _activeTurnState?.GetContext<ScorerWeights>(StrategicContextKeys.LLM_ScorerWeights, null);
        }

        #endregion

        #region Role-based Weight Presets

        public static readonly EnemyWeights DPSWeights = new EnemyWeights
        {
            HPPercent = 0.8f,
            Distance = 0.3f,
            Threat = 0.5f,
            CanKill = 1.5f,
            Hittable = 0.6f,
            DebuffState = 0.7f,
            SpecialRole = 0.5f,
            Difficulty = 0.6f,
            TurnUrgency = 1.5f,
            SquishyThreat = 1.2f
        };

        public static readonly EnemyWeights TankWeights = new EnemyWeights
        {
            HPPercent = 0.3f,
            Distance = 1.0f,
            Threat = 0.8f,
            CanKill = 0.4f,
            Hittable = 0.8f,
            DebuffState = 0.2f,
            SpecialRole = 0.3f,
            Difficulty = 1.0f,
            TurnUrgency = 0.3f,
            SquishyThreat = 0.5f
        };

        public static readonly EnemyWeights SupportWeights = new EnemyWeights
        {
            HPPercent = 0.5f,
            Distance = 0.2f,
            Threat = 1.0f,
            CanKill = 0.6f,
            Hittable = 1.0f,
            DebuffState = 0.8f,
            SpecialRole = 0.9f,
            Difficulty = 0.8f,
            TurnUrgency = 0.8f,
            SquishyThreat = 1.5f
        };

        public static readonly AllyWeights SupportAllyWeights = new AllyWeights
        {
            HPPercent = 1.0f,
            Distance = 0.3f,
            AllyRole = 0.8f,
            InDanger = 0.9f,
            MissingHP = 0.7f
        };

        #endregion

        #region Enemy Scoring

        /// <summary>
        ///
        /// </summary>
        private static float GetKillPriorityFactor(Situation situation)
        {
            bool finishLowHP = situation?.CharacterSettings?.FinishLowHPEnemies ?? true;
            return finishLowHP ? 1f : SC.KillPriorityDisabledMultiplier;
        }

        public static float ScoreEnemy(
            BaseUnitEntity target,
            Situation situation,
            AIRole role)
        {
            if (target == null) return UtilityScorer.SCORE_IMPOSSIBLE;

            try
            {
                if (target.LifeState?.IsDead == true) return UtilityScorer.SCORE_IMPOSSIBLE;
            }
            catch { }

            if (CombatAPI.IsTargetOffLimits(target, situation.Unit))
            {
                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: off limits (damage-immune or held back) — deprioritized");
                return UtilityScorer.SCORE_IMPOSSIBLE + 10f;
            }

            var weights = GetEnemyWeights(role);
            float score = ENEMY_BASE_SCORE;

            try
            {
                float hpPercent = CombatCache.GetHPPercent(target);
                float hpScore = (100f - hpPercent) * 0.5f;  // 0~50
                score += hpScore * weights.HPPercent;

                float distance = CombatCache.GetDistance(situation.Unit, target);
                float distanceScore = -distance * 2f;

                if (role == AIRole.Tank && distance <= SC.ThreatProximity)
                    distanceScore += ENEMY_TANK_PROXIMITY_BONUS;

                score += distanceScore * weights.Distance;

                if (situation.PrimaryAttack != null)
                {
                    if (CombatAPI.CanKillInOneHit(situation.PrimaryAttack, target))
                    {
                        score += ENEMY_ONE_HIT_KILL_BONUS * weights.CanKill * GetKillPriorityFactor(situation);
                    }
                }

                float threat = EvaluateThreat(target, situation);
                score += threat * ENEMY_THREAT_MULTIPLIER * weights.Threat;

                //   GetSquishyThreatScore = max over allies (next-turn-threat × vulnerability) ∈ [0, 1]
                //   DPS=1.2 → +30, Tank=0.5 → +12.5, Support=1.5 → +37.5.
                if (situation.TargetingMap != null)
                {
                    float squishyThreat = situation.TargetingMap.GetSquishyThreatScore(target);
                    if (squishyThreat > 0f)
                    {
                        float bonus = squishyThreat * SQUISHY_THREAT_MULTIPLIER * weights.SquishyThreat;
                        score += bonus;
                        if (Main.IsDebugEnabled)
                        {
                            var threatenedAlly = situation.TargetingMap.GetMostThreatenedAlly(target);
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{bonus:F0} squishy threat (→ {threatenedAlly?.CharacterName}, score {squishyThreat:F2})");
                        }
                    }
                }

                bool isHittable = situation.HittableEnemies?.Contains(target) ?? false;
                if (isHittable)
                    score += ENEMY_HITTABLE_BONUS * weights.Hittable;
                else
                    score -= ENEMY_NOT_HITTABLE_PENALTY;

                if (!isHittable && situation.PrimaryAttack != null && situation.CurrentMP > 0)
                {
                    float distanceTiles = CombatCache.GetDistanceInTiles(situation.Unit, target);
                    float attackRangeTiles = CombatAPI.GetAbilityRangeInTiles(situation.PrimaryAttack);
                    float chaseTilesNeeded = Math.Max(0f, distanceTiles - attackRangeTiles);

                    if (chaseTilesNeeded > situation.CurrentMP)
                    {
                        score -= REACHABILITY_UNREACHABLE_PENALTY;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{REACHABILITY_UNREACHABLE_PENALTY:F0} unreachable (chase {chaseTilesNeeded:F1}t > MP {situation.CurrentMP:F1}t)");
                    }
                    else if (chaseTilesNeeded > 0f)
                    {
                        float chaseRatio = chaseTilesNeeded / situation.CurrentMP;
                        float chasePenalty = chaseRatio * REACHABILITY_CHASE_PENALTY_RATE;
                        score -= chasePenalty;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{chasePenalty:F0} chase cost ({chaseTilesNeeded:F1}t / MP {situation.CurrentMP:F1}t)");
                    }
                }

                if (HasHarmfulDebuff(target))
                {
                    score += ENEMY_DEBUFF_BONUS * weights.DebuffState;
                }

                float evEffectivenessMultiplier = 1.0f;
                var bestAttack = GetBestAttack(situation, target);
                if (bestAttack != null)
                {
                    float expectedDamage = bestAttack.ExpectedDamage;
                    float evTargetHP = CombatAPI.GetActualHP(target);
                    float evRatio = expectedDamage / Mathf.Max(evTargetHP, 1f);

                    // evRatio 0    → multiplier 0 (useless to attack)
                    // evRatio 0.25 → multiplier 0.5
                    // evRatio 0.5+ → multiplier 1.0 (full bonus)
                    evEffectivenessMultiplier = Math.Min(1.0f, evRatio * 2f);

                    float evScore = CurvePresets.ExpectedDamageRatio.Evaluate(evRatio);
                    score += evScore;
                    if (Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: EV={expectedDamage:F0} ({bestAttack.Ability.Name} hit{bestAttack.HitFraction * 100f:F0}%×dmg{bestAttack.Damage:F0}), ratio={evRatio:F2}, score={evScore:F1}");

                    var hitInfo = bestAttack.HitInfo;
                    if (hitInfo != null)
                    {
                        if (hitInfo.IsInOptimalRange)
                        {
                            score += OPTIMAL_RANGE_BONUS;
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{OPTIMAL_RANGE_BONUS} optimal range");
                        }

                        if (hitInfo.CoverType == LosCalculations.CoverType.Full)
                        {
                            score -= FULL_COVER_PENALTY;
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{FULL_COVER_PENALTY} full cover");
                        }
                        else if (hitInfo.CoverType == LosCalculations.CoverType.Half)
                        {
                            score -= HALF_COVER_PENALTY;
                        }
                    }

                    if (bestAttack.Damage < SC.LowDamageThreshold)
                    {
                        score -= SC.LowDamagePenalty;
                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{SC.LowDamagePenalty:F0} low damage ({bestAttack.Damage:F0} estimated)");
                    }
                }

                {
                    float flankBonus = CombatAPI.GetFlankingBonus(target, situation.Unit.Position);
                    if (flankBonus > 0f)
                    {
                        float flankScore = flankBonus * SC.TargetFlankingBonus;
                        score += flankScore;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: flank bonus +{flankScore:F0} (side={CombatAPI.GetAttackSide(target, situation.Unit.Position)})");
                    }
                }

                if (IsHealer(target))
                    score += ENEMY_HEALER_BONUS * weights.SpecialRole;
                if (IsCaster(target))
                    score += ENEMY_CASTER_BONUS * weights.SpecialRole;

                if (TeamBlackboard.Instance.SharedTarget == target && !ConflictsWithBossDuty(target, situation, role))
                {
                    score += ENEMY_SHARED_TARGET_BONUS;
                    Log.Analysis.Debug($"[TargetScorer] +{ENEMY_SHARED_TARGET_BONUS} SharedTarget: {target.CharacterName}");
                }

                var previousTarget = TeamBlackboard.Instance.GetPreviousTarget(situation.Unit?.UniqueId);
                if (previousTarget != null && previousTarget == target)
                {
                    float inertiaBonus = SC.InertiaBonus;
                    score += inertiaBonus;
                    Log.Analysis.Debug($"[TargetScorer] +{inertiaBonus:F0} Inertia: {target.CharacterName}");
                }

                int alliesTargeting = TeamBlackboard.Instance.CountAlliesTargeting(target);
                if (alliesTargeting > 0)
                {
                    score += alliesTargeting * ENEMY_ALLIES_TARGETING_BONUS;
                }

                if (CombatAPI.IsPriorityTargetFor(target, situation.Unit))
                {
                    score += PRIORITY_TARGET_BONUS;
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{PRIORITY_TARGET_BONUS:F0} priority target (taunted/marked)");
                }

                if (situation.Allies != null && situation.Allies.Count > 0)
                {
                    float minAllyDistToTarget = float.MaxValue;
                    foreach (var ally in situation.Allies)
                    {
                        if (ally == null || ally.LifeState.IsDead) continue;
                        float d = UnityEngine.Vector3.Distance(ally.Position, target.Position);
                        if (d < minAllyDistToTarget) minAllyDistToTarget = d;
                    }

                    if (minAllyDistToTarget > TARGET_ISOLATION_THRESHOLD)
                    {
                        float isolationPenalty = (minAllyDistToTarget - TARGET_ISOLATION_THRESHOLD) * TARGET_ISOLATION_RATE;
                        score -= isolationPenalty;
                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{isolationPenalty:F0} isolation (nearest ally {minAllyDistToTarget:F1}m)");
                    }
                    else if (minAllyDistToTarget < TARGET_PROXIMITY_THRESHOLD)
                    {
                        score += TARGET_PROXIMITY_BONUS;
                    }
                }

                var difficultyType = CombatAPI.GetDifficultyType(target);
                float difficultyScore = 0f;
                switch (difficultyType)
                {
                    case UnitDifficultyType.Elite:       difficultyScore = DIFFICULTY_ELITE;        break;
                    case UnitDifficultyType.MiniBoss:    difficultyScore = DIFFICULTY_MINIBOSS;     break;
                    case UnitDifficultyType.Boss:        difficultyScore = DIFFICULTY_BOSS;         break;
                    case UnitDifficultyType.ChapterBoss: difficultyScore = DIFFICULTY_CHAPTER_BOSS; break;
                }
                if (difficultyScore > 0f)
                {
                    float bonus = difficultyScore * weights.Difficulty * evEffectivenessMultiplier;
                    score += bonus;
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{bonus:F0} difficulty ({difficultyType}, eff={evEffectivenessMultiplier:F2})");
                }

                if (!IsTankFor(situation, role))
                    score += ScoreBossDuty(target, situation, difficultyType, bestAttack);

                bool useKillSimulator = situation.CharacterSettings?.UseKillSimulator ?? true;
                KillSimulator.KillSequence confirmedKill = null;
                if (useKillSimulator)
                {
                    var killSequence = KillSimulator.FindKillSequence(situation, target);
                    if (killSequence != null && killSequence.IsConfirmedKill)
                    {
                        float pKill = Math.Max(0.02f, killSequence.KillProbability);
                        float baseBonus = ENEMY_CONFIRMED_KILL_BASE + Math.Min(killSequence.Efficiency * ENEMY_KILL_EFFICIENCY_RATE, ENEMY_KILL_EFFICIENCY_CAP);
                        float killBonus = baseBonus * pKill * GetKillPriorityFactor(situation);

                        if (killSequence.APCost > 1f)
                        {
                            float currentHP = (float)Math.Max(target.HitPointsLeft, 1L);
                            float overkillRatio = killSequence.TotalDamage / currentHP;
                            if (overkillRatio > 2f)
                            {
                                float overkillPenalty = Math.Min((overkillRatio - 2f) * ENEMY_KILL_OVERKILL_RATE, ENEMY_KILL_OVERKILL_CAP);
                                killBonus -= overkillPenalty;
                                if (Main.IsDebugEnabled)
                                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{overkillPenalty:F0} overkill ({overkillRatio:F1}x ratio, AP={killSequence.APCost})");
                            }
                        }

                        if (killSequence.Abilities.Count == 1 && AbilityDatabase.IsAoE(killSequence.Abilities[0]))
                        {
                            var aoeAbility = killSequence.Abilities[0];
                            int totalInPattern = CombatAPI.CountEnemiesInPattern(
                                aoeAbility,
                                target.Position,
                                situation.Unit.Position,
                                situation.Enemies);

                            int additionalTargets = Math.Max(0, totalInPattern - 1);
                            if (additionalTargets > 0)
                            {
                                float multiKillBonus = additionalTargets * ENEMY_MULTI_KILL_BONUS;
                                killBonus += multiKillBonus;
                                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{multiKillBonus:F0} AOE multi-kill ({additionalTargets} additional targets)");
                            }
                        }

                        score += killBonus;
                        confirmedKill = killSequence;
                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{killBonus:F0} ConfirmedKill ({killSequence.Abilities.Count} abilities, {killSequence.TotalDamage:F0} dmg, P(kill)={killSequence.KillProbability:F2})");
                    }
                }

                score += ScoreFeedDenial(target, situation, role, hpPercent, confirmedKill, bestAttack);

                float aoeClusterBonus = 0f;
                int availableAttackCount = situation.AvailableAttacks?.Count ?? 0;

                if (availableAttackCount > 0)
                {
                    foreach (var attack in situation.AvailableAttacks)
                    {
                        int enemiesInPattern = CombatAPI.CountEnemiesInPattern(
                            attack,
                            target.Position,
                            situation.Unit.Position,
                            situation.Enemies);

                        if (enemiesInPattern < 2) continue;

                        Log.Analysis.Debug($"[TargetScorer] AOE: {attack.Name} -> {target.CharacterName}: {enemiesInPattern} enemies in pattern");

                        int additionalEnemies = enemiesInPattern - 1;
                        float attackAoEBonus = additionalEnemies * ENEMY_AOE_CLUSTER_BONUS;

                        if (attackAoEBonus > aoeClusterBonus)
                            aoeClusterBonus = attackAoEBonus;
                    }
                }
                // Extra enemies the game would hit too: the rest of a line's path, or a contour effect such as
                // Thunderous Echo around the target.
                if (bestAttack != null)
                {
                    var echo = ContourEchoPredictor.Predict(bestAttack.Ability, situation.Unit.Position, situation.Unit, target);
                    int extra = 0;
                    if (echo.Valid && !echo.TargetBlocked)
                    {
                        // Held-back enemies (a feeder with food) are not worth hitting, so they add nothing.
                        foreach (var e in echo.ExtraEnemies)
                            if (!CombatAPI.IsTargetOffLimits(e, situation.Unit)) extra++;
                    }
                    if (extra > 0)
                    {
                        float echoBonus = extra * ENEMY_AOE_CLUSTER_BONUS;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: {bestAttack.Ability.Name} also hits {extra} more enemies (+{echoBonus:F0} if best)");
                        if (echoBonus > aoeClusterBonus) aoeClusterBonus = echoBonus;
                    }
                }

                if (aoeClusterBonus > 0f)
                {
                    score += aoeClusterBonus;
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{aoeClusterBonus:F0} AOE cluster bonus");
                }

                float turnUrgency = GetTurnUrgencyScore(target, situation.Unit);
                if (Math.Abs(turnUrgency) > 0.01f)
                {
                    score += turnUrgency * weights.TurnUrgency;
                    if (Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: {turnUrgency * weights.TurnUrgency:+0;-0} turn urgency");
                }

                if (_activeTurnState != null)
                {
                    var scorerWeights = _activeTurnState.GetContext<ScorerWeights>(StrategicContextKeys.LLM_ScorerWeights, null);
                    if (scorerWeights != null)
                    {
                        if (scorerWeights.PriorityTarget >= 0)
                        {
                            var enemies = situation.Enemies;
                            if (enemies != null && scorerWeights.PriorityTarget < enemies.Count)
                            {
                                var priorityEnemy = enemies[scorerWeights.PriorityTarget];
                                if (priorityEnemy != null && priorityEnemy.UniqueId == target.UniqueId)
                                {
                                    score *= scorerWeights.FocusFire;
                                    if (Main.IsDebugEnabled)
                                        Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: x{scorerWeights.FocusFire:F1} LLM focus fire");
                                }
                            }
                        }

                        if (scorerWeights.AoEWeight > 1.01f && aoeClusterBonus > 0f)
                        {
                            float aoeAmplify = aoeClusterBonus * (scorerWeights.AoEWeight - 1f);
                            score += aoeAmplify;
                            if (Main.IsDebugEnabled)
                                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{aoeAmplify:F0} LLM AoE weight amplify");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] ScoreEnemy error");
            }

            return score;
        }

        #region Best Attack / Boss Duty / Feed Denial

        public sealed class BestAttackEstimate
        {
            public AbilityData Ability;
            public CombatAPI.HitChanceInfo HitInfo;
            public float HitFraction;
            public float Damage;
            public float ExpectedDamage => HitFraction * Damage;
        }

        public static BestAttackEstimate GetBestAttack(Situation situation, BaseUnitEntity target)
        {
            if (situation == null || target == null) return null;
            if (situation.BestAttackByTarget.TryGetValue(target, out var cached)) return cached;

            BestAttackEstimate best = null;
            var attacks = situation.AvailableAttacks;
            if (attacks != null)
            {
                foreach (var attack in attacks)
                {
                    var estimate = EstimateAttack(attack, situation.Unit, target);
                    if (estimate != null && (best == null || estimate.ExpectedDamage > best.ExpectedDamage))
                        best = estimate;
                }
            }

            situation.BestAttackByTarget[target] = best;
            return best;
        }

        private static BestAttackEstimate EstimateAttack(AbilityData attack, BaseUnitEntity caster, BaseUnitEntity target)
        {
            if (attack == null) return null;

            try
            {
                if (attack.Blueprint?.CanTargetEnemies != true) return null;
                if (CombatAPI.IsPointTargetAbility(attack) || AbilityDatabase.IsDangerousAoE(attack)) return null;

                CombatAPI.HitChanceInfo hitInfo = null;
                float hitFraction = 1f;
                if (attack.Weapon != null)
                {
                    hitInfo = CombatCache.GetHitChance(attack, caster, target);
                    if (hitInfo == null) return null;
                    hitFraction = hitInfo.HitChance / 100f;
                }

                return new BestAttackEstimate
                {
                    Ability = attack,
                    HitInfo = hitInfo,
                    HitFraction = hitFraction,
                    Damage = CombatAPI.EstimateDamage(attack, target)
                };
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] EstimateAttack failed for {attack.Name}");
                return null;
            }
        }

        private static float ScoreBossDuty(BaseUnitEntity target, Situation situation,
            UnitDifficultyType difficultyType, BestAttackEstimate bestAttack)
        {
            if (difficultyType < UnitDifficultyType.MiniBoss) return 0f;
            if (bestAttack == null || situation.Enemies == null) return 0f;

            float bestVsHittable = 0f;
            float bestVsAny = 0f;
            bool anyLower = false;
            bool anyLowerHittable = false;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || enemy == target || enemy.LifeState?.IsDead == true) continue;
                if (CombatAPI.GetDifficultyType(enemy) >= difficultyType) continue;

                anyLower = true;
                float expected = GetBestAttack(situation, enemy)?.ExpectedDamage ?? 0f;
                if (expected > bestVsAny) bestVsAny = expected;
                if (situation.HittableEnemies?.Contains(enemy) != true) continue;

                anyLowerHittable = true;
                if (expected > bestVsHittable) bestVsHittable = expected;
            }

            if (!anyLower) return 0f;
            float reference = anyLowerHittable ? bestVsHittable : bestVsAny;
            if (reference <= 0f) return 0f;

            float relEff = Mathf.Clamp(bestAttack.ExpectedDamage / reference, 0f, BOSS_DUTY_MAX_REL_EFF);
            float bonus = BOSS_DUTY_WEIGHT * (relEff - BOSS_DUTY_PIVOT);
            if (Main.IsDebugEnabled)
                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: {bonus:+0;-0} boss duty ({difficultyType}, relEff={relEff:F2} = {bestAttack.ExpectedDamage:F0}/{reference:F0})");
            return bonus;
        }

        /// <summary>
        /// True when the team's shared target is on the wrong side of this unit's boss duty: an add for a unit whose
        /// damage belongs on the boss, or the boss for a unit whose damage the boss's defences shred. Without this the
        /// flat shared-target bonus pulls the whole team onto whatever most of it picked, undoing the split.
        /// Only the top-tier boss and enemies below it are judged; a lesser boss next to a bigger one is left alone.
        /// </summary>
        public static bool ConflictsWithBossDuty(BaseUnitEntity target, Situation situation, AIRole role)
        {
            if (target == null || situation?.Enemies == null || IsTankFor(situation, role)) return false;
            if (IsFeederWithFood(target, situation)) return true;

            BaseUnitEntity boss = null;
            var bossTier = UnitDifficultyType.MiniBoss;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || enemy.LifeState?.IsDead == true) continue;
                var tier = CombatAPI.GetDifficultyType(enemy);
                if (tier < bossTier || (boss != null && tier == bossTier)) continue;
                boss = enemy;
                bossTier = tier;
            }
            if (boss == null) return false;

            var targetTier = CombatAPI.GetDifficultyType(target);
            if (target != boss && targetTier >= bossTier) return false;

            float duty = ScoreBossDuty(boss, situation, bossTier, GetBestAttack(situation, boss));
            return target == boss ? duty < 0f : duty > 0f;
        }


        /// <summary>
        /// True for the unit's real role as well as the role it is scored under: SituationAnalyzer scores an Auto unit
        /// as DPS, which would otherwise send an auto-detected tank off the boss it is holding.
        /// </summary>
        private static bool IsTankFor(Situation situation, AIRole role)
        {
            return role == AIRole.Tank || RoleTuning.GetEffectiveRole(situation?.Unit) == AIRole.Tank;
        }

        // Per attacker (UniqueId): feeders it is held back from, as of its latest analysis.
        private static readonly Dictionary<string, HashSet<BaseUnitEntity>> _heldBack = new Dictionary<string, HashSet<BaseUnitEntity>>();

        /// <summary>
        /// Works out which feeders this unit must leave alone: a feeder that can still devour an ally is off limits to
        /// everyone but the tank holding it, so the rest clear its larder first instead of trading blows with it (a
        /// fragile melee DPS dies there, and every meal heals it more than one attack deals). Called by
        /// SituationAnalyzer as soon as the enemy list is known, on every analysis, so it follows adds dying mid-turn.
        /// </summary>
        public static void RefreshFeedHoldBack(Situation situation)
        {
            string key = situation?.Unit?.UniqueId;
            if (key == null) return;
            _heldBack.Remove(key);
            if (situation.Enemies == null) return;

            var role = RoleTuning.GetEffectiveRole(situation.Unit);
            if (IsTankFor(situation, role)) return;

            HashSet<BaseUnitEntity> held = null;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || enemy.LifeState?.IsDead == true) continue;
                if (!IsFeederWithFood(enemy, situation)) continue;
                (held ?? (held = new HashSet<BaseUnitEntity>())).Add(enemy);
                Log.Analysis.Info($"[TargetScorer] {situation.Unit.CharacterName}: holding off {enemy.CharacterName} until its food is gone (not its tank)");
            }
            if (held != null) _heldBack[key] = held;
        }

        /// <summary>True when the attacker's latest analysis put this feeder off limits (see RefreshFeedHoldBack).</summary>
        public static bool IsHeldBack(BaseUnitEntity target, BaseUnitEntity attacker)
        {
            string key = attacker?.UniqueId;
            return target != null && key != null && _heldBack.TryGetValue(key, out var held) && held.Contains(target);
        }

        /// <summary>A feeder that still has allies to devour.</summary>
        private static bool IsFeederWithFood(BaseUnitEntity target, Situation situation)
        {
            return EnemyFeedDetector.IsFeeder(target) && EnemyFeedDetector.HasFood(target, situation.Enemies);
        }

        /// <summary>
        /// Feed denial, when a living enemy can devour its own wounded allies: a confirmed kill on one of those allies
        /// earns +FEED_DENY_KILL_BONUS × P(kill); a hit that would leave it alive and newly inside the devour
        /// threshold costs FEED_RISK_PENALTY.
        /// </summary>
        private static float ScoreFeedDenial(BaseUnitEntity target, Situation situation, AIRole role, float hpPercent,
            KillSimulator.KillSequence confirmedKill, BestAttackEstimate bestAttack)
        {
            if (EnemyFeedDetector.IsFeeder(target))
            {
                if (IsTankFor(situation, role) || !EnemyFeedDetector.HasFood(target, situation.Enemies)) return 0f;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{FEEDER_HAS_FOOD_PENALTY:F0} feeder still has food");
                return -FEEDER_HAS_FOOD_PENALTY;
            }
            if (!EnemyFeedDetector.HasLivingFeeder(situation.Enemies, target)) return 0f;

            // The tank holds the feeder; emptying the larder is everyone else's job.
            float larder = IsTankFor(situation, role) ? 0f : FEED_LARDER_BONUS;

            if (confirmedKill != null)
            {
                float pKill = Math.Max(0.02f, confirmedKill.KillProbability);
                float killBonus = FEED_DENY_KILL_BONUS * pKill;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{killBonus + larder:F0} feed denial (kill before it is devoured, P(kill)={pKill:F2})");
                return killBonus + larder;
            }

            if (Main.IsDebugEnabled && larder > 0f)
                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: +{larder:F0} feed larder (a feeder could devour it)");
            if (hpPercent <= FEED_HP_THRESHOLD || bestAttack == null) return larder;

            float hp = CombatAPI.GetActualHP(target);
            float maxHp = CombatAPI.GetActualMaxHP(target);
            // Per landed hit, not hit-weighted: the risk is one hit that lands and leaves it alive.
            float perHit = bestAttack.Damage;
            if (perHit <= 0f || maxHp <= 0f || perHit >= hp) return larder;

            float afterPercent = (hp - perHit) / maxHp * 100f;
            if (afterPercent > FEED_HP_THRESHOLD) return larder;

            if (Main.IsDebugEnabled)
                Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: -{FEED_RISK_PENALTY:F0} feed risk (HP {hpPercent:F0}% -> ~{afterPercent:F0}% without a kill)");
            return larder - FEED_RISK_PENALTY;
        }

        #endregion

        private static EnemyWeights GetEnemyWeights(AIRole role)
        {
            switch (role)
            {
                case AIRole.Tank: return TankWeights;
                case AIRole.Support: return SupportWeights;
                case AIRole.DPS:
                default: return DPSWeights;
            }
        }

        public static BaseUnitEntity SelectBestEnemy(
            List<BaseUnitEntity> candidates,
            Situation situation,
            AIRole role)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            try
            {
                float bestScore;
                var best = CollectionHelper.MaxByWhere(candidates,
                    t => {
                        try { return t.LifeState?.IsDead != true; }
                        catch { return true; }
                    },
                    t => ScoreEnemy(t, situation, role),
                    out bestScore);

                if (best != null)
                {
                    if (bestScore <= UtilityScorer.SCORE_IMPOSSIBLE + 1000f)
                    {
                        Log.Analysis.Debug($"[TargetScorer] Best enemy {best.CharacterName} rejected: score={bestScore:F1} (IMPOSSIBLE)");
                        return null;
                    }
                    Log.Analysis.Debug($"[TargetScorer] Best enemy for {role}: {best.CharacterName} (score={bestScore:F1})");
                    return best;
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] SelectBestEnemy error");
            }

            return candidates.FirstOrDefault();
        }

        #endregion

        #region Ally Scoring

        public static float ScoreAllyForHealing(
            BaseUnitEntity ally,
            Situation situation)
        {
            if (ally == null) return UtilityScorer.SCORE_IMPOSSIBLE;

            try
            {
                if (ally.LifeState?.IsDead == true) return UtilityScorer.SCORE_IMPOSSIBLE;
            }
            catch { }

            var weights = SupportAllyWeights;
            float score = 0f;

            try
            {
                float hpPercent = CombatCache.GetHPPercent(ally);
                if (hpPercent < SC.HealPriorityLow) score += HEAL_CRITICAL_HP_BONUS * weights.HPPercent;
                else if (hpPercent < SC.HealPriorityMid) score += HEAL_HIGH_HP_BONUS * weights.HPPercent;
                else if (hpPercent < SC.HealPriorityHigh) score += HEAL_MODERATE_HP_BONUS * weights.HPPercent;
                else score -= HEAL_UNNEEDED_PENALTY;

                float distance = CombatCache.GetDistance(situation.Unit, ally);
                score -= distance * 2f * weights.Distance;

                var allyRole = GetUnitRole(ally);
                switch (allyRole)
                {
                    case AIRole.Tank:
                        score += 30f * weights.AllyRole;
                        break;
                    case AIRole.DPS:
                        score += 20f * weights.AllyRole;
                        break;
                    case AIRole.Support:
                        score += 10f * weights.AllyRole;
                        break;
                }

                float allyNearestEnemyDist = GetNearestEnemyDistance(ally, situation);
                if (allyNearestEnemyDist < SC.ThreatProximity)
                {
                    score += HEAL_ALLY_DANGER_BONUS * weights.InDanger;
                }

                float missingHP = 100f - hpPercent;
                score += missingHP * HEAL_MISSING_HP_COEFFICIENT * weights.MissingHP;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] ScoreAllyForHealing error");
            }

            return score;
        }

        public static BaseUnitEntity SelectBestAllyForHealing(
            List<BaseUnitEntity> allies,
            Situation situation,
            float hpThreshold = 80f)
        {
            if (allies == null || allies.Count == 0)
                return null;

            try
            {
                float bestScore;
                var best = CollectionHelper.MaxByWhere(allies,
                    a => {
                        try { return a.LifeState?.IsDead != true && CombatCache.GetHPPercent(a) < hpThreshold; }
                        catch { return false; }
                    },
                    a => ScoreAllyForHealing(a, situation),
                    out bestScore);

                if (best != null)
                {
                    Log.Analysis.Debug($"[TargetScorer] Best ally for healing: {best.CharacterName} (score={bestScore:F1})");
                    return best;
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] SelectBestAllyForHealing error");
            }

            return null;
        }

        public static BaseUnitEntity SelectBestAllyForBuff(
            List<BaseUnitEntity> allies,
            Situation situation)
        {
            if (allies == null || allies.Count == 0)
                return null;

            try
            {
                float bestScore;
                var best = CollectionHelper.MaxByWhere(allies,
                    a => {
                        try { return a.LifeState?.IsDead != true && a.IsConscious; }
                        catch { return false; }
                    },
                    a => GetBuffPriority(a, situation),
                    out bestScore);

                if (best != null)
                {
                    Log.Analysis.Debug($"[TargetScorer] Best ally for buff: {best.CharacterName} (score={bestScore:F1})");
                    return best;
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] SelectBestAllyForBuff error");
            }

            return allies.FirstOrDefault();
        }

        #endregion

        #region Turn Order Awareness ()

        internal static int _turnOrderCacheFrame = -1;
        internal static List<BaseUnitEntity> _cachedTurnOrder;

        internal static void RefreshTurnOrderCache(BaseUnitEntity currentUnit)
        {
            int frame = UnityEngine.Time.frameCount;
            if (frame == _turnOrderCacheFrame && _cachedTurnOrder != null)
                return;

            _turnOrderCacheFrame = frame;
            _cachedTurnOrder = new List<BaseUnitEntity>(12);

            try
            {
                var turnOrder = Kingmaker.Game.Instance?.TurnController?.TurnOrder;
                if (turnOrder == null) return;

                var remaining = turnOrder.CurrentRoundUnitsOrder;
                if (remaining == null) return;

                bool pastCurrentUnit = false;
                foreach (var entity in remaining)
                {
                    var unit = entity as BaseUnitEntity;
                    if (unit == null) continue;

                    if (unit == currentUnit)
                    {
                        pastCurrentUnit = true;
                        continue;
                    }

                    if (pastCurrentUnit)
                        _cachedTurnOrder.Add(unit);
                }

                if (Main.IsDebugEnabled && _cachedTurnOrder.Count > 0)
                {
                    Log.Analysis.Debug($"[TargetScorer] TurnOrder cache: {_cachedTurnOrder.Count} units remaining after {currentUnit?.CharacterName}");
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] TurnOrder cache error");
            }
        }

        private static float GetTurnUrgencyScore(BaseUnitEntity target, BaseUnitEntity currentUnit)
        {
            try
            {
                RefreshTurnOrderCache(currentUnit);

                if (_cachedTurnOrder == null || _cachedTurnOrder.Count == 0)
                    return 0f;

                if (target.Initiative?.ActedThisRound == true)
                    return -TURN_ALREADY_ACTED_PENALTY;

                int position = _cachedTurnOrder.IndexOf(target);
                if (position < 0) return 0f;

                float bonus = Math.Max(0f, TURN_URGENCY_BASE - position * TURN_URGENCY_POSITION_RATE);

                if (bonus > 0f && Main.IsDebugEnabled)
                {
                    Log.Analysis.Debug($"[TargetScorer] {target.CharacterName}: TurnUrgency +{bonus:F0} (position {position} in turn order)");
                }

                return bonus;
            }
            catch
            {
                return 0f;
            }
        }

        internal static float GetAllyTurnOrderBonus(BaseUnitEntity ally, BaseUnitEntity currentUnit)
        {
            try
            {
                RefreshTurnOrderCache(currentUnit);

                if (_cachedTurnOrder == null || _cachedTurnOrder.Count == 0)
                    return 0f;

                if (ally.Initiative?.ActedThisRound == true)
                    return -TURN_ALREADY_ACTED_PENALTY;

                int position = _cachedTurnOrder.IndexOf(ally);
                if (position >= 0 && position <= 2)
                    return ALLY_IMMINENT_TURN_BONUS;

                return 0f;
            }
            catch
            {
                return 0f;
            }
        }

        #endregion

        #region Helper Methods

        /// <summary>
        ///
        ///
        /// </summary>
        private static float EvaluateThreat(BaseUnitEntity target, Situation situation)
        {
            float threat = 0f;

            try
            {
                float hpPercent = CombatCache.GetHPPercent(target);
                float hpNormalized = hpPercent / 100f;
                float lethalityScore = CurvePresets.EnemyLethality.Evaluate(hpNormalized);
                threat += lethalityScore * SC.LethalityWeight;

                float distance = CombatCache.GetDistance(situation.Unit, target);
                float proximityNormalized = 1f - Math.Min(1f, distance / SC.ThreatMaxDistance);
                float proximityScore = CurvePresets.EnemyProximity.Evaluate(proximityNormalized);
                threat += proximityScore * SC.ProximityWeight;

                if (IsHealer(target))
                    threat += SC.HealerRoleBonus;
                if (IsCaster(target))
                    threat += SC.CasterRoleBonus;

                if (HasRangedWeapon(target))
                    threat += SC.RangedWeaponBonus;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[TargetScorer] EvaluateThreat error");
                return THREAT_FALLBACK;
            }

            return Math.Max(0f, Math.Min(1f, threat));
        }

        private static bool HasRangedWeapon(BaseUnitEntity unit)
        {
            try
            {
                var weapon = unit.Body?.PrimaryHand?.Weapon;
                if (weapon == null) return false;
                return weapon.Blueprint?.IsMelee == false;
            }
            catch { return false; }
        }

        private static bool IsHealer(BaseUnitEntity unit)
            => CombatHelpers.IsHealer(unit);

        private static bool IsCaster(BaseUnitEntity unit)
        {
            try
            {
                var abilities = unit.Abilities?.Enumerable;
                if (abilities == null) return false;

                return abilities.Any(a => a?.Data != null &&
                    AbilityDatabase.IsPsychic(a.Data));
            }
            catch { return false; }
        }

        private static bool HasHarmfulDebuff(BaseUnitEntity unit)
        {
            try
            {
                var buffs = unit.Buffs?.Enumerable;
                if (buffs == null) return false;

                return buffs.Any(b => {
                    var bp = b.Blueprint;
                    if (bp == null) return false;

                    var caster = b.Context?.MaybeCaster;
                    if (caster != null && unit.CombatGroup?.IsEnemy(caster) == true)
                        return true;

                    if (bp.IsHardCrowdControl)
                        return true;

                    if (bp.IsDOTVisual)
                        return true;

                    if (bp.DynamicDamage)
                        return true;

                    return false;
                });
            }
            catch { return false; }
        }

        private static float GetNearestEnemyDistance(
            BaseUnitEntity ally,
            Situation situation)
        {
            if (situation.Enemies == null || situation.Enemies.Count == 0)
                return float.MaxValue;

            try
            {
                return situation.Enemies
                    .Where(e => e != null)
                    .Where(e => {
                        try { return e.LifeState?.IsDead != true; }
                        catch { return true; }
                    })
                    .Select(e => CombatCache.GetDistance(ally, e))
                    .DefaultIfEmpty(float.MaxValue)
                    .Min();
            }
            catch { return float.MaxValue; }
        }

        private static AIRole GetUnitRole(BaseUnitEntity unit)
        {
            try
            {
                var settings = ModSettings.Instance?.GetOrCreateSettings(
                    unit.UniqueId, unit.CharacterName);
                return settings?.Role ?? AIRole.Auto;
            }
            catch { return AIRole.Auto; }
        }

        private static float GetBuffPriority(
            BaseUnitEntity ally,
            Situation situation)
        {
            float priority = 0f;

            try
            {
                var role = GetUnitRole(ally);

                switch (role)
                {
                    case AIRole.Tank: priority += BUFF_TANK_PRIORITY; break;
                    case AIRole.DPS: priority += BUFF_DPS_PRIORITY; break;
                    case AIRole.Support: priority += BUFF_SUPPORT_PRIORITY; break;
                }

                if (ally == situation.Unit)
                    priority -= BUFF_SELF_PENALTY;

                float hpPercent = CombatCache.GetHPPercent(ally);
                if (hpPercent < SC.PreAttackBuffMinHP)
                    priority += BUFF_LOW_HP_BONUS;

                float allyTurnBonus = GetAllyTurnOrderBonus(ally, situation.Unit);
                priority += allyTurnBonus;
            }
            catch { }

            return priority;
        }

        #endregion
    }
}
