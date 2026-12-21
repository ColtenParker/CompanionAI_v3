using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;  // UsingInOverwatchAreaType
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.UnitLogic.Mechanics.Actions;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.LLM;
using CompanionAI_v3.Settings;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class UtilityScorer
    {
        public const float SCORE_IMPOSSIBLE = float.MinValue;

        #region Scoring Constants

        // ── ScoreBuff ──
        private const float BUFF_BASE_SCORE = 50f;
        private const float ULTIMATE_BUFF_BONUS = 500f;
        private const float NON_ULTIMATE_PENALTY = 1000f;
        private const float HEROIC_MANY_ENEMIES_BONUS = 30f;
        private const float HEROIC_FEW_ENEMIES_PENALTY = 10f;
        private const float RIGHTEOUS_FURY_BONUS = 20f;
        private const float SELF_DAMAGE_HP_BONUS = 10f;
        private const float SELF_DAMAGE_LOW_HP_PENALTY = 30f;
        private const float POST_ACTION_NEARBY_THRESHOLD = 1.5f;
        private const float POST_ACTION_NEARBY_BONUS = 40f;
        private const float POST_ACTION_NO_ENEMY_PENALTY = 50f;
        private const float BUFF_SYNERGY_FALLBACK = 10f;
        private const float BUFF_DAMAGE_GAIN_DIVISOR = 3f;
        private const float BUFF_SYNERGY_MIN = 5f;
        private const float BUFF_SYNERGY_MAX = 40f;
        private const float DEFENSIVE_DANGER_BONUS = 25f;
        private const float DUPLICATE_BUFF_PENALTY = 100f;
        private const float MULTI_BUFF_TURN_PENALTY = 10f;

        // ── ScoreAttack ──
        private const float ATTACK_BASE_SCORE = 50f;
        private const float CLEARMP_PROXIMITY_RATE = 5f;
        private const float OVERWATCH_PER_ENEMY_PENALTY = 20f;
        private const float OVERWATCH_SAFE_BONUS = 15f;
        private const float ONE_HIT_KILL_THRESHOLD = 0.8f;
        private const float AOO_BASE_PENALTY = 15f;
        private const float AOO_PER_ENEMY_PENALTY = 10f;
        private const float AOO_SAFE_BONUS = 5f;
        private const float FINISHER_VALID_BONUS = 40f;
        private const float FINISHER_INVALID_PENALTY = 30f;
        private const float AOE_ALLIES_BLOCK_PENALTY = 1000f;
        private const float DEFAULT_AOE_CHECK_RADIUS = 3f;

        // ── ScoreTarget ──
        private const float TARGET_BASE_SCORE = 50f;
        private const float THREAT_SCORE_MULTIPLIER = 30f;
        private const float HITTABLE_TARGET_BONUS = 25f;
        private const float NOT_HITTABLE_PENALTY = 15f;
        private const float HEALER_TARGET_BONUS = 20f;
        private const float HEALER_WOUNDED_ALLY_BONUS = 15f;
        private const float CASTER_TARGET_BONUS = 15f;

        // ── EvaluateThreat ──
        private const float THREAT_BASE = 0.5f;
        private const float THREAT_RANGED_BONUS = 0.2f;
        private const int THREAT_LONG_RANGE_THRESHOLD = 10;
        private const float THREAT_PROXIMITY_BONUS = 0.2f;
        private const float THREAT_LOW_HP_REDUCTION = 0.2f;

        // ── ScoreHeal ──
        private const float HEAL_DESPERATE_BONUS = 30f;
        private const float HEAL_LOW_AP_BONUS = 10f;
        private const float HEAL_HIGH_AP_PENALTY = 15f;
        private const float HEAL_EFFICIENCY_MULTIPLIER = 20f;
        private const float HEAL_ESTIMATE_FALLBACK = 30f;

        // ── GetRoleSafetyWeight ──
        private const float SAFETY_WEIGHT_SUPPORT = 0.8f;
        private const float SAFETY_WEIGHT_DPS = 0.5f;
        private const float SAFETY_WEIGHT_TANK = 0.2f;
        private const float SAFETY_WEIGHT_RANGED_AUTO = 0.7f;
        private const float SAFETY_WEIGHT_MELEE_AUTO = 0.4f;

        #endregion

        #region Combat Phase Detection

        public enum CombatPhase
        {
            Opening,
            Midgame,
            Cleanup,
            Desperate
        }

        public static CombatPhase DetectPhase(Situation situation)
        {
            float allyAvgHP = 100f;
            if (situation.Allies != null && situation.Allies.Count > 0)
            {
                allyAvgHP = situation.Allies
                    .Where(a => a != null && a.LifeState != null && !a.LifeState.IsDead)
                    .Select(a => CombatCache.GetHPPercent(a))
                    .DefaultIfEmpty(100f)
                    .Average();
            }

            if (allyAvgHP < SC.DesperatePhaseHP || situation.HPPercent < SC.DesperateSelfHP)
                return CombatPhase.Desperate;

            if ((situation.Enemies?.Count ?? 0) <= SC.CleanupEnemyCount)
                return CombatPhase.Cleanup;

            if (!situation.HasBuffedThisTurn && !situation.HasAttackedThisTurn && situation.CurrentAP >= SC.OpeningPhaseMinAP)
                return CombatPhase.Opening;

            return CombatPhase.Midgame;
        }

        #endregion

        #region Buff Scoring

        public static float ScoreBuff(AbilityData buff, Situation situation)
        {
            if (buff == null) return SCORE_IMPOSSIBLE;

            float score = BUFF_BASE_SCORE;

            bool hasFreeUltimateBuff = CombatAPI.HasFreeUltimateBuff(situation.Unit);
            bool isUltimate = CombatAPI.IsUltimateAbility(buff);

            if (hasFreeUltimateBuff)
            {
                if (isUltimate)
                {
                    score += ULTIMATE_BUFF_BONUS;

                    score += ScoreUltimateByType(buff, situation);
                }
                else
                {
                    score -= NON_ULTIMATE_PENALTY;
                    Log.Analysis.Debug($"[UtilityScorer] {buff.Name}: Non-ultimate during FreeUltimate turn - skipped");
                }
            }

            float cost = CombatAPI.GetAbilityAPCost(buff);
            score += CurvePresets.BuffAPCost.Evaluate(cost);

            var timing = AbilityDatabase.GetTiming(buff);
            var phase = DetectPhase(situation);

            switch (timing)
            {
                case AbilityTiming.PreCombatBuff:
                    if (phase == CombatPhase.Opening) score += SC.PreCombatOpeningBonus;
                    else if (phase == CombatPhase.Cleanup) score -= SC.PreCombatCleanupPenalty;
                    break;

                case AbilityTiming.PreAttackBuff:
                    bool hasAvailableAttacks = situation.AvailableAttacks != null && situation.AvailableAttacks.Count > 0;
                    if (!hasAvailableAttacks)
                    {
                        score = SCORE_IMPOSSIBLE;
                    }
                    else if (situation.HasHittableEnemies)
                    {
                        score += SC.PreAttackHittableBonus;
                    }
                    else
                    {
                        score -= SC.PreAttackNoEnemyPenalty;
                    }
                    break;

                case AbilityTiming.HeroicAct:
                    bool hasAttacksForHeroic = situation.AvailableAttacks != null && situation.AvailableAttacks.Count > 0;
                    if (!hasAttacksForHeroic)
                    {
                        score = SCORE_IMPOSSIBLE;
                    }
                    else
                    {
                        int enemyCount = situation.Enemies?.Count ?? 0;
                        if (enemyCount >= 4) score += HEROIC_MANY_ENEMIES_BONUS;
                        else if (enemyCount <= 2) score -= HEROIC_FEW_ENEMIES_PENALTY;
                    }
                    break;

                case AbilityTiming.RighteousFury:
                    bool hasAttacksForFury = situation.AvailableAttacks != null && situation.AvailableAttacks.Count > 0;
                    if (!hasAttacksForFury)
                    {
                        score = SCORE_IMPOSSIBLE;
                    }
                    else if (situation.HasHittableEnemies)
                    {
                        score += RIGHTEOUS_FURY_BONUS;
                    }
                    break;

                case AbilityTiming.SelfDamage:
                    if (situation.HPPercent >= SC.SelfDamageMinHP) score += SELF_DAMAGE_HP_BONUS;
                    else if (situation.HPPercent < SC.PreAttackBuffMinHP) score -= SELF_DAMAGE_LOW_HP_PENALTY;
                    break;

                case AbilityTiming.Emergency:
                    if (phase == CombatPhase.Desperate) score += SC.EmergencyDesperateBonus;
                    else score -= SC.EmergencyNonDesperatePenalty;
                    break;

                case AbilityTiming.Taunt:
                    int nearbyEnemies = situation.Enemies?.Count(e =>
                        e != null && CombatAPI.GetDistance(situation.Unit, e) <= SC.ThreatProximity) ?? 0;
                    if (nearbyEnemies >= 2) score += SC.TauntNearEnemiesBonus;
                    else score -= SC.TauntFewEnemiesPenalty;
                    break;

                case AbilityTiming.PostFirstAction:
                    bool hasNearbyEnemyForPost = situation.Enemies?.Any(e =>
                        e != null && CombatCache.GetDistanceInTiles(situation.Unit, e) <= POST_ACTION_NEARBY_THRESHOLD) ?? false;

                    if (hasNearbyEnemyForPost)
                        score += POST_ACTION_NEARBY_BONUS;
                    else
                        score -= POST_ACTION_NO_ENEMY_PENALTY;
                    break;
            }

            if (situation.HasHittableEnemies && IsOffensiveBuff(buff))
            {
                float gainScore = BUFF_SYNERGY_FALLBACK;

                if (situation.BestTarget != null && situation.PrimaryAttack != null)
                {
                    float buffMultiplier = KillSimulator.EstimateBuffMultiplier(buff);
                    if (buffMultiplier > 1f)
                    {
                        var (minDmg, maxDmg, _) = CombatAPI.GetDamagePrediction(situation.PrimaryAttack, situation.BestTarget);
                        float baseDamage = (minDmg + maxDmg) / 2f;
                        float damageGain = baseDamage * (buffMultiplier - 1f);

                        gainScore = Mathf.Clamp(damageGain / BUFF_DAMAGE_GAIN_DIVISOR, BUFF_SYNERGY_MIN, BUFF_SYNERGY_MAX);

                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[UtilityScorer] BuffCoupling: {buff.Name} mult={buffMultiplier:F2}, " +
                                $"baseDmg={baseDamage:F0}, gain={damageGain:F0}, score={gainScore:F1} (was fixed +20)");
                    }
                }

                score += gainScore;
            }

            if (situation.IsInDanger && IsDefensiveBuff(buff))
                score += DEFENSIVE_DANGER_BONUS;

            if (AllyStateCache.HasBuff(situation.Unit, buff))
                score -= DUPLICATE_BUFF_PENALTY;

            if (situation.HasBuffedThisTurn)
                score -= MULTI_BUFF_TURN_PENALTY;

            switch (phase)
            {
                case CombatPhase.Opening:
                    score *= RoleTuning.OpeningBuffMult(situation);
                    break;
                case CombatPhase.Cleanup:
                    score *= RoleTuning.CleanupBuffMult(situation);
                    break;
                case CombatPhase.Desperate:
                    if (!IsDefensiveBuff(buff)) score *= SC.DesperateNonDefMult;
                    break;
            }

            if (TargetScorer.GetActiveScorerWeights() is ScorerWeights buffWeights
                && Math.Abs(buffWeights.BuffPriority - 1f) > 0.01f)
            {
                float prevScore = score;
                score *= buffWeights.BuffPriority;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[UtilityScorer] {buff.Name}: {prevScore:F0} -> {score:F0} LLM buff priority (x{buffWeights.BuffPriority:F1})");
            }

            return score;
        }

        private static bool IsOffensiveBuff(AbilityData buff)
        {
            if (buff == null) return false;
            var timing = AbilityDatabase.GetTiming(buff);
            if (timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.HeroicAct)
                return true;
            if (timing == AbilityTiming.PreCombatBuff)
                return AbilityDatabase.IsOffensiveBuff(buff);
            return false;
        }

        private static bool IsDefensiveBuff(AbilityData buff)
        {
            if (buff == null) return false;
            var timing = AbilityDatabase.GetTiming(buff);
            if (timing == AbilityTiming.Emergency)
                return true;
            if (timing == AbilityTiming.PreCombatBuff)
            {
                bool isDef = AbilityDatabase.IsDefensiveBuff(buff);
                bool isOff = AbilityDatabase.IsOffensiveBuff(buff);
                if (isDef || isOff) return isDef;
                return true;
            }
            return false;
        }

        /// <summary>
        ///
        ///
        ///   Steady Superiority, Carnival, Overcharge, Firearm Mastery, Unyielding Guard, Daring Breach
        ///   Dispatch, Death Waltz, Wild Hunt, Dismantling Attack
        ///   Finest Hour!
        ///   Take and Hold, Orchestrated Firestorm
        /// </summary>
        private static float ScoreUltimateByType(AbilityData ultimate, Situation situation)
        {
            float score = 0f;
            var info = CombatAPI.GetUltimateInfo(ultimate);

            // ========================================
            // ========================================
            int livingEnemies = situation.Enemies?.Count(e => e != null && e.IsConscious) ?? 0;
            int livingAllies = situation.Allies?.Count(a => a != null && a.IsConscious) ?? 0;
            float hpPercent = situation.HPPercent;
            bool isInDanger = situation.IsInDanger;
            int hittableEnemies = situation.HittableEnemies?.Count ?? 0;

            int lowHPAllies = situation.Allies?.Count(a =>
                a != null && a.IsConscious && a != situation.Unit &&
                CombatCache.GetHPPercent(a) < 50f) ?? 0;

            Log.Analysis.Debug($"[UtilityScorer] Ultimate {ultimate.Name}: TargetType={info.TargetType}, " +
                $"HeroicAct={info.IsHeroicAct}, HP={hpPercent:F0}%, Danger={isInDanger}, " +
                $"Enemies={livingEnemies}, Hittable={hittableEnemies}, LowHPAllies={lowHPAllies}");

            switch (info.TargetType)
            {
                case CombatAPI.UltimateTargetType.SelfBuff:
                    // ========================================
                    // ========================================
                    //

                    score += 100f;

                    score += livingEnemies * 15f;

                    if (isInDanger)
                        score += 30f;

                    Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: SELF_BUFF score={score:F0}");
                    break;

                case CombatAPI.UltimateTargetType.ImmediateAttack:
                    // ========================================
                    // ========================================
                    //

                    if (hittableEnemies > 0)
                    {
                        score += 120f;

                        score += Math.Min(livingEnemies * 20f, 100f);
                    }
                    else
                    {
                        score -= 200f;
                        Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: No hittable enemies - heavily penalized");
                    }

                    Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: IMMEDIATE_ATTACK score={score:F0}");
                    break;

                case CombatAPI.UltimateTargetType.AllyBuff:
                    // ========================================
                    // ========================================

                    if (livingAllies > 0)
                    {
                        score += 80f;

                        score += livingAllies * 10f;

                        score += lowHPAllies * 20f;

                        score += Math.Min(livingEnemies * 15f, 75f);
                    }
                    else
                    {
                        score -= 200f;
                    }

                    Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: ALLY_BUFF score={score:F0} (allies={livingAllies})");
                    break;

                case CombatAPI.UltimateTargetType.AreaEffect:
                    // ========================================
                    // ========================================
                    //

                    score += 80f;

                    if (info.NotOffensive)
                    {
                        score += livingAllies * 20f;

                        score += livingEnemies * 10f;
                    }
                    else
                    {
                        score += livingEnemies * 20f;
                        score += livingAllies * 15f;

                        if (livingEnemies == 0)
                            score -= 150f;
                    }

                    Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: AREA_EFFECT score={score:F0} " +
                        $"(offensive={!info.NotOffensive}, allies={livingAllies}, enemies={livingEnemies})");
                    break;

                default:
                    score += 50f;
                    Log.Analysis.Debug($"[UtilityScorer] {ultimate.Name}: UNKNOWN type, default score");
                    break;
            }

            // ========================================
            // ========================================
            if (info.IsHeroicAct)
                score += 100f;

            return score;
        }

        public static AbilityData SelectBestBuff(List<AbilityData> buffs, Situation situation)
        {
            if (buffs == null || buffs.Count == 0) return null;

            return CollectionHelper.MaxByWithThreshold(buffs, b => ScoreBuff(b, situation), 0f);
        }

        #endregion

        #region Attack Scoring

        public static float ScoreAttack(AbilityData attack, BaseUnitEntity target, Situation situation)
        {
            if (attack == null || target == null) return SCORE_IMPOSSIBLE;

            float score = ATTACK_BASE_SCORE;

            bool clearsMPAfterUse = CombatAPI.AbilityClearsMPAfterUse(attack, situation.Unit);
            if (clearsMPAfterUse)
            {
                float safetyWeight = GetRoleSafetyWeight(situation);

                if (situation.IsInDanger)
                {
                    float dangerPenalty = SC.ClearMPDangerBase * safetyWeight;
                    score -= dangerPenalty;
                    Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: ClearMP + InDanger penalty={dangerPenalty:F0} (safetyWeight={safetyWeight:F1})");
                }

                if (situation.NearestEnemyDistanceTiles < situation.MinSafeDistance)
                {
                    float proximityPenalty = (situation.MinSafeDistance - situation.NearestEnemyDistanceTiles) * CLEARMP_PROXIMITY_RATE * safetyWeight;
                    score -= proximityPenalty;
                }
            }

            if (situation.IsInEnemyOverwatchZone)
            {
                try
                {
                    bool willTriggerOverwatch = attack.Blueprint?.UsingInOverwatchArea
                        != BlueprintAbility.UsingInOverwatchAreaType.WillNotCauseAttack;
                    if (willTriggerOverwatch)
                    {
                        float overwatchPenalty = situation.EnemyOverwatchCount * OVERWATCH_PER_ENEMY_PENALTY;
                        score -= overwatchPenalty;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: Overwatch trigger penalty={overwatchPenalty:F0} ({situation.EnemyOverwatchCount} overwatchers)");
                    }
                    else
                    {
                        score += OVERWATCH_SAFE_BONUS;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: Overwatch-safe ability bonus=+15");
                    }
                }
                catch { }
            }

            float estimatedDamage = CombatAPI.EstimateDamage(attack, target);
            float targetHP = CombatAPI.GetActualHP(target);

            if (estimatedDamage < SC.LowDamageThreshold)
            {
                score -= SC.LowDamageAttackPenalty;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: -{SC.LowDamageAttackPenalty:F0} near-zero damage ({estimatedDamage:F0}) vs {target.CharacterName}");
            }

            float hitFractionForEV = 1.0f;
            var hitInfoForEV = CombatCache.GetHitChance(attack, situation.Unit, target);
            if (hitInfoForEV != null)
                hitFractionForEV = hitInfoForEV.HitChance / 100f;

            float expectedDmg = hitFractionForEV * estimatedDamage;
            float damageRatio = expectedDmg / Mathf.Max(targetHP, 1f);

            score += CurvePresets.DamageRatio.Evaluate(damageRatio);

            float rawDamageRatio = estimatedDamage / Mathf.Max(targetHP, 1f);
            if (rawDamageRatio >= ONE_HIT_KILL_THRESHOLD)
            {
                score += CurvePresets.OneHitKillBonus.Evaluate(rawDamageRatio) * hitFractionForEV;
            }

            float cost = CombatAPI.GetAbilityAPCost(attack);
            float damagePerAP = estimatedDamage / Mathf.Max(cost, 0.5f);
            score += CurvePresets.APEfficiency.Evaluate(damagePerAP);

            float distanceTiles = CombatCache.GetDistanceInTiles(situation.Unit, target);
            bool isDamagingGapCloser = AbilityDatabase.IsGapCloser(attack) && estimatedDamage > 0;

            if (isDamagingGapCloser)
            {
                float abilityRange = CombatAPI.GetAbilityRangeInTiles(attack);
                if (distanceTiles <= 1.5f)
                {
                    score -= 5f;
                }
                else if (distanceTiles <= abilityRange || abilityRange <= 0)
                {
                    score += Math.Min(distanceTiles * 2f, 20f);
                }
                else
                {
                    score -= distanceTiles * 2f;
                }
            }
            else if (attack.IsMelee)
            {
                if (distanceTiles <= 1.5f)
                    score += 15f;
                else if (distanceTiles <= 4f)
                    score -= (distanceTiles - 1.5f) * 2f;
                else if (distanceTiles <= 11f)
                    score -= 10f + (distanceTiles - 4f) * 1.5f;
                else
                    score -= distanceTiles * 2f;
            }
            else
            {
                if (distanceTiles >= 4f && distanceTiles <= 11f) score += 10f;
                else if (distanceTiles < 2f) score -= 10f;
            }


            var preference = situation.RangePreference;
            if (preference == RangePreference.PreferRanged)
            {
                if (!attack.IsMelee) score += 15f;
                else score -= 20f;
            }
            else if (preference == RangePreference.PreferMelee)
            {
                if (attack.IsMelee) score += 15f;
                else score -= 10f;
            }

            if (CombatAPI.IsInThreateningArea(situation.Unit))
            {
                var aooStatus = CombatAPI.CheckAOOStatus(attack, situation.Unit);
                if (aooStatus.WillTriggerAOO)
                {
                    float aooPenalty = AOO_BASE_PENALTY + (aooStatus.ThreateningEnemyCount * AOO_PER_ENEMY_PENALTY);
                    score -= aooPenalty;
                    Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: AOO penalty={aooPenalty:F0} " +
                        $"({aooStatus.ThreateningEnemyCount} threatening enemies)");
                }
                else if (aooStatus.IsSafe)
                {
                    score += AOO_SAFE_BONUS;
                }
            }

            try
            {
                var targetBuffs = target.Buffs?.Enumerable;
                if (targetBuffs != null)
                {
                    bool hasHardCC = targetBuffs.Any(b => b.Blueprint?.IsHardCrowdControl == true);
                    bool hasDOT = targetBuffs.Any(b =>
                        b.Blueprint?.IsDOTVisual == true || b.Blueprint?.DynamicDamage == true);

                    if (hasHardCC)
                    {
                        score += SC.HardCCExploitBonus;
                        Log.Analysis.Debug($"[UtilityScorer] +{SC.HardCCExploitBonus:F0} HardCC exploit: {target.CharacterName}");
                    }
                    if (hasDOT)
                    {
                        score += SC.DOTFollowUpBonus;
                        Log.Analysis.Debug($"[UtilityScorer] +{SC.DOTFollowUpBonus:F0} DOT follow-up: {target.CharacterName}");
                    }
                }
            }
            catch (Exception ex) { Log.Analysis.Debug($"[UtilityScorer] {ex.Message}"); }

            var timing = AbilityDatabase.GetTiming(attack);
            float targetHPPercent = CombatCache.GetHPPercent(target);

            if (timing == AbilityTiming.Finisher)
            {
                if (targetHPPercent <= SC.FinisherTargetHP) score += FINISHER_VALID_BONUS;
                else score -= FINISHER_INVALID_PENALTY;
            }

            if (timing == AbilityTiming.Grenade && situation.PrefersRanged)
            {
                float grenadeRange = CombatAPI.GetAbilityRangeInTiles(attack);
                if (distanceTiles > grenadeRange)
                    score -= SC.GrenadeOutOfRangePenalty;
            }

            if (CombatAPI.IsPlasmaWeapon(attack))
            {
                int overheatRank = CombatAPI.GetPlasmaOverheatRank(situation.Unit);
                if (overheatRank >= SC.PlasmaOverheatDangerRank)
                {
                    float overheatPenalty = (overheatRank - SC.PlasmaOverheatDangerRank + 1) * SC.PlasmaOverheatPenaltyPerRank;
                    score -= overheatPenalty;
                    if (Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: Plasma overheat penalty={overheatPenalty:F0} (rank={overheatRank})");
                }
            }

            bool useAoEOptimization = situation.CharacterSettings?.UseAoEOptimization ?? true;
            if (useAoEOptimization && situation.Enemies != null && situation.Enemies.Count >= 2)
            {
                Vector3 patternCenter = CombatAPI.IsSelfTargetedAoEAttack(attack)
                    ? situation.Unit.Position
                    : target.Position;

                int enemiesInPattern = CombatAPI.CountEnemiesInPattern(
                    attack,
                    patternCenter,
                    situation.Unit.Position,
                    situation.Enemies);

                if (enemiesInPattern >= 2)
                {
                    int additionalEnemies = enemiesInPattern - 1;
                    score += additionalEnemies * SC.AoEBonusPerEnemy;
                    Log.Analysis.Debug($"[UtilityScorer] AOE {attack.Name} -> {target.CharacterName}: " +
                        $"hits {enemiesInPattern} enemies (+{additionalEnemies} additional) = +{additionalEnemies * SC.AoEBonusPerEnemy:F0}");
                }
            }

            float aoeRadius = CombatAPI.GetAoERadius(attack);
            bool isPointAoE = CombatAPI.IsPointTargetAbility(attack) && aoeRadius > 0f;
            bool isDangerousAoE = AbilityDatabase.IsDangerousAoE(attack);

            if (isPointAoE || isDangerousAoE)
            {
                float checkRadius = aoeRadius > 0f ? aoeRadius : DEFAULT_AOE_CHECK_RADIUS;
                int alliesInDanger = 0;

                var aoeConfig = AIConfig.GetAoEConfig();
                int maxAlliesAllowed = aoeConfig?.MaxPlayerAlliesHit ?? 1;

                var patternInfo = CombatAPI.GetPatternInfo(attack);
                bool isActuallyDirectional = patternInfo?.IsDirectional ?? false;
                var patternType = patternInfo?.Type;

                if (isActuallyDirectional && patternType.HasValue)
                {
                    Vector3 direction = (target.Position - situation.Unit.Position).normalized;
                    float angle = patternInfo.Angle;

                    OrientedPatternData nativePattern = default;
                    bool nativePatternReady = false;
                    if (SC.UseNativePattern && attack != null && target != null)
                    {
                        try
                        {
                            nativePattern = CombatAPI.GetAffectedNodes(attack, target.Position, situation.Unit.Position);
                            nativePatternReady = !nativePattern.IsEmpty;
                            if (nativePatternReady && Main.IsDebugEnabled)
                                Log.Analysis.Debug($"[AoESafety][Native] UtilityAllyDanger {attack.Name}: pattern precomputed");
                        }
                        catch (Exception ex)
                        {
                            Log.Analysis.Warn($"[AoESafety][Native] UtilityAllyDanger precompute failed for {attack.Name}: {ex.Message}");
                        }
                    }

                    foreach (var ally in situation.Allies)
                    {
                        if (ally == null || ally.LifeState.IsDead) continue;
                        if (ally == situation.Unit) continue;

                        bool inRange;
                        if (nativePatternReady)
                        {
                            inRange = false;
                            foreach (var occ in ally.GetOccupiedNodes())
                            {
                                if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                            }
                        }
                        else
                        {
                            inRange = CombatAPI.IsUnitInDirectionalAoERange(
                                situation.Unit.Position, direction, ally, checkRadius, angle, patternType.Value);
                        }

                        if (inRange)
                        {
                            alliesInDanger++;
                        }
                    }
                }
                else
                {
                    alliesInDanger = CountAlliesNear(target, situation, checkRadius);
                }

                if (alliesInDanger > maxAlliesAllowed)
                {
                    score -= AOE_ALLIES_BLOCK_PENALTY;
                    if (Main.IsDebugEnabled)
                        Log.Analysis.Debug($"[Scorer] AOE {attack.Name}: {alliesInDanger} allies > max {maxAlliesAllowed} - BLOCKED");
                }
                else if (alliesInDanger > 0 && Main.IsDebugEnabled)
                {
                    Log.Analysis.Debug($"[Scorer] AOE {attack.Name}: {alliesInDanger} allies ≤ max {maxAlliesAllowed} - ALLOWED (no penalty)");
                }
            }

            var turnState = Core.TurnOrchestrator.Instance.GetCurrentTurnState();
            if (turnState != null && turnState.LastAttackCategory != Data.AttackCategory.Normal
                && turnState.HasAttackedThisTurn)
            {
                var archetype = CombatAPI.DetectArchetype(situation.Unit);
                if (archetype == CombatAPI.UnitArchetype.ArchMilitant)
                {
                    var currentCategory = CombatAPI.GetAbilityTypeInfo(attack).Category;
                    if (currentCategory != turnState.LastAttackCategory)
                    {
                        score += SC.VersatilityDiversityBonus;
                        if (Main.IsDebugEnabled)
                            Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: +{SC.VersatilityDiversityBonus:F0} Versatility diversity " +
                                $"(last={turnState.LastAttackCategory}, current={currentCategory})");
                    }
                }
            }

            if (TargetScorer.GetActiveScorerWeights() is ScorerWeights atkWeights
                && atkWeights.AoEWeight > 1.01f
                && CombatHelpers.IsAoEAbility(attack))
            {
                float aoeBoost = score * (atkWeights.AoEWeight - 1f);
                score += aoeBoost;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[UtilityScorer] {attack.Name}: +{aoeBoost:F0} LLM AoE weight (x{atkWeights.AoEWeight:F1})");
            }

            return score;
        }

        #endregion

        #region Target Scoring

        public static float ScoreTarget(BaseUnitEntity target, Situation situation)
        {
            if (target == null || target.LifeState.IsDead) return SCORE_IMPOSSIBLE;

            float score = TARGET_BASE_SCORE;

            float hpPercent = CombatCache.GetHPPercent(target);
            score += CurvePresets.HPPriority.Evaluate(hpPercent);

            if (situation.PrimaryAttack != null)
            {
                float estimatedDamage = CombatAPI.EstimateDamage(situation.PrimaryAttack, target);
                float targetHP = CombatAPI.GetActualHP(target);
                float damageRatio = estimatedDamage / Mathf.Max(targetHP, 1f);

                if (damageRatio >= 0.8f)
                {
                    score += CurvePresets.OneHitKillBonus.Evaluate(damageRatio);
                }
            }

            float threat = EvaluateThreat(target, situation);
            score += threat * THREAT_SCORE_MULTIPLIER;

            float distance = CombatAPI.GetDistance(situation.Unit, target);
            score += CurvePresets.DistancePenalty.Evaluate(distance);

            bool isHittable = situation.HittableEnemies?.Contains(target) ?? false;
            if (isHittable) score += HITTABLE_TARGET_BONUS;
            else score -= NOT_HITTABLE_PENALTY;

            if (IsHealer(target))
            {
                score += HEALER_TARGET_BONUS;
                if (situation.MostWoundedAlly != null && CombatCache.GetHPPercent(situation.MostWoundedAlly) < 50f)
                    score += HEALER_WOUNDED_ALLY_BONUS;
            }

            if (IsCaster(target))
            {
                score += CASTER_TARGET_BONUS;
            }

            return score;
        }

        private static float EvaluateThreat(BaseUnitEntity target, Situation situation)
        {
            float threat = THREAT_BASE;

            try
            {
                var weapon = target.Body?.PrimaryHand?.Weapon;
                if (weapon != null)
                {
                    if (!weapon.Blueprint.IsMelee) threat += THREAT_RANGED_BONUS;
                    int range = weapon.AttackRange;
                    if (range > THREAT_LONG_RANGE_THRESHOLD) threat += THREAT_RANGED_BONUS;
                }
            }
            catch { }

            float distance = CombatAPI.GetDistance(situation.Unit, target);
            if (distance <= SC.ThreatProximity) threat += THREAT_PROXIMITY_BONUS;

            float hpPercent = CombatCache.GetHPPercent(target);
            if (hpPercent < SC.LowThreatHP) threat -= THREAT_LOW_HP_REDUCTION;

            return Math.Max(0f, Math.Min(1f, threat));
        }

        private static bool IsHealer(BaseUnitEntity unit)
            => CombatHelpers.IsHealer(unit);

        private static bool IsCaster(BaseUnitEntity unit)
        {
            try
            {
                var abilities = unit.Abilities?.Enumerable;
                if (abilities == null) return false;
                return abilities.Any(a => a?.Data != null && AbilityDatabase.IsPsychic(a.Data));
            }
            catch { return false; }
        }

        public static BaseUnitEntity SelectBestTarget(List<BaseUnitEntity> targets, Situation situation)
        {
            if (targets == null || targets.Count == 0) return null;

            return CollectionHelper.MaxByWhere(targets,
                t => t != null && !t.LifeState.IsDead,
                t => ScoreTarget(t, situation));
        }

        #endregion

        #region Heal Scoring

        public static float ScoreHeal(AbilityData heal, BaseUnitEntity target, Situation situation)
        {
            if (heal == null || target == null) return SCORE_IMPOSSIBLE;

            float score = 0f;

            float targetHP = CombatCache.GetHPPercent(target);
            score += CurvePresets.HealUrgency.Evaluate(targetHP);

            bool isSelfHeal = target == situation.Unit;
            if (isSelfHeal)
            {
                score += CurvePresets.SelfHealBonus.Evaluate(situation.HPPercent);
            }

            var phase = DetectPhase(situation);
            if (phase == CombatPhase.Desperate)
                score += HEAL_DESPERATE_BONUS;

            float cost = CombatAPI.GetAbilityAPCost(heal);
            if (cost <= 1f) score += HEAL_LOW_AP_BONUS;
            else if (cost >= 3f) score -= HEAL_HIGH_AP_PENALTY;

            float missingHP = 100f - targetHP;
            float expectedHeal = EstimateHealAmount(heal, target);
            float efficiency = Math.Min(expectedHeal / Math.Max(missingHP, 1f), 1f);
            score += efficiency * HEAL_EFFICIENCY_MULTIPLIER;

            if (TargetScorer.GetActiveScorerWeights() is ScorerWeights healWeights
                && Math.Abs(healWeights.HealPriority) > 0.01f)
            {
                float healOffset = score * healWeights.HealPriority;
                score += healOffset;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[UtilityScorer] {heal.Name}: {healOffset:+0;-0} LLM heal priority ({healWeights.HealPriority:+0.0;-0.0})");
            }

            return score;
        }

        private static float EstimateHealAmount(AbilityData heal, BaseUnitEntity target)
        {
            if (heal?.Blueprint == null || target == null) return HEAL_ESTIMATE_FALLBACK;

            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(heal.Blueprint);
                if (runAction?.Actions?.Actions == null) return HEAL_ESTIMATE_FALLBACK;

                float rawHeal = FindHealAmountInActions(runAction.Actions.Actions);
                if (rawHeal > 0f)
                {
                    int maxHP = CombatAPI.GetActualMaxHP(target);
                    if (maxHP > 0)
                    {
                        float healPercent = (rawHeal / maxHP) * 100f;
                        Log.Analysis.Debug($"[UtilityScorer] EstimateHealAmount: {heal.Name} → avg {rawHeal:F0} HP ({healPercent:F1}% of {maxHP} maxHP)");
                        return healPercent;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[UtilityScorer] EstimateHealAmount error");
            }

            return HEAL_ESTIMATE_FALLBACK;
        }

        private static float FindHealAmountInActions(Kingmaker.ElementsSystem.GameAction[] actions)
        {
            if (actions == null) return 0f;

            foreach (var action in actions)
            {
                if (action == null) continue;

                if (action is ContextActionHealTarget healAction)
                {
                    return CalculateAverageHeal(healAction);
                }

                try
                {
                    var actionType = action.GetType();

                    var actionsField = actionType.GetField("Actions");
                    if (actionsField != null)
                    {
                        var nestedActionList = actionsField.GetValue(action);
                        if (nestedActionList != null)
                        {
                            var nestedActionsField = nestedActionList.GetType().GetField("Actions");
                            if (nestedActionsField != null)
                            {
                                var nestedActions = nestedActionsField.GetValue(nestedActionList) as Kingmaker.ElementsSystem.GameAction[];
                                float nested = FindHealAmountInActions(nestedActions);
                                if (nested > 0f) return nested;
                            }
                        }
                    }

                    foreach (var fieldName in new[] { "Succeed", "Failed" })
                    {
                        var field = actionType.GetField(fieldName);
                        if (field == null) continue;

                        var actionList = field.GetValue(action);
                        if (actionList == null) continue;

                        var listActionsField = actionList.GetType().GetField("Actions");
                        if (listActionsField == null) continue;

                        var subActions = listActionsField.GetValue(actionList) as Kingmaker.ElementsSystem.GameAction[];
                        float nested = FindHealAmountInActions(subActions);
                        if (nested > 0f) return nested;
                    }
                }
                catch { }
            }

            return 0f;
        }

        private static float CalculateAverageHeal(ContextActionHealTarget healAction)
        {
            try
            {
                if (!healAction.UseMinMaxValues)
                {
                    var diceValue = healAction.Value;
                    if (diceValue == null) return 0f;

                    int diceCount = diceValue.DiceCountValue?.Value ?? 0;
                    int bonus = diceValue.BonusValue?.Value ?? 0;
                    var diceType = diceValue.DiceType;

                    if (diceCount <= 0 && bonus <= 0)
                        return 0f;

                    // DiceFormula: min = rolls + bonus, max = diceType × rolls + bonus
                    var formula = new DiceFormula(diceCount, diceType);
                    float avg = (formula.MinValue(bonus) + formula.MaxValue(bonus)) / 2f;
                    return Math.Max(avg, 1f);
                }
                else
                {
                    int min = healAction.MinHealing?.Value ?? 0;
                    int max = healAction.MaxHealing?.Value ?? 0;
                    int bonus = healAction.Bonus?.Value ?? 0;

                    if (min <= 0 && max <= 0 && bonus <= 0)
                        return 0f;

                    return (min + max) / 2f + bonus;
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[UtilityScorer] CalculateAverageHeal error");
                return 0f;
            }
        }

        #endregion

        #region Action Combination Scoring

        public static float ScoreTurnPlan(List<PlannedAction> plan, Situation situation)
        {
            if (plan == null || plan.Count == 0) return 0f;

            float totalScore = 0f;

            foreach (var action in plan)
            {
                totalScore += ScoreAction(action, situation);
            }

            totalScore += CalculateSynergyBonus(plan, situation);

            float totalCost = plan.Sum(a => a.APCost);
            if (totalCost > 0 && totalCost <= situation.CurrentAP)
            {
                float apEfficiency = situation.CurrentAP / totalCost;
                totalScore += Math.Min(apEfficiency * 10f, 20f);
            }

            return totalScore;
        }

        private static float ScoreAction(PlannedAction action, Situation situation)
        {
            var targetUnit = action.Target?.Entity as BaseUnitEntity;

            switch (action.Type)
            {
                case ActionType.Buff:
                    return ScoreBuff(action.Ability, situation);
                case ActionType.Attack:
                    return targetUnit != null ? ScoreAttack(action.Ability, targetUnit, situation) : 10f;
                case ActionType.Heal:
                    return targetUnit != null ? ScoreHeal(action.Ability, targetUnit, situation) : 10f;
                case ActionType.Move:
                    return 20f;
                default:
                    return 10f;
            }
        }

        private static float CalculateSynergyBonus(List<PlannedAction> plan, Situation situation)
        {
            float bonus = 0f;

            bool hasBuff = plan.Any(a => a.Type == ActionType.Buff);
            bool hasAttack = plan.Any(a => a.Type == ActionType.Attack);
            bool hasMove = plan.Any(a => a.Type == ActionType.Move);

            if (hasBuff && hasAttack)
            {
                var buff = plan.First(a => a.Type == ActionType.Buff);
                if (IsOffensiveBuff(buff.Ability))
                    bonus += SC.BuffAttackSynergy;
            }

            if (hasMove && hasAttack)
                bonus += SC.MoveAttackSynergy;

            int attackCount = plan.Count(a => a.Type == ActionType.Attack);
            if (attackCount >= 2)
                bonus += attackCount * SC.MultiAttackPerAttack;

            if (hasBuff && hasMove)
            {
                var buff = plan.First(a => a.Type == ActionType.Buff);
                if (IsDefensiveBuff(buff.Ability))
                    bonus += SC.DefenseRetreatSynergy;
            }

            if (hasAttack && situation.BestTarget != null)
            {
                float totalPlanDamage = 0f;
                BaseUnitEntity planTarget = null;

                foreach (var action in plan.Where(a => a.Type == ActionType.Attack))
                {
                    var targetUnit = action.Target?.Entity as BaseUnitEntity;
                    if (targetUnit == null) continue;
                    if (planTarget == null) planTarget = targetUnit;
                    if (targetUnit != planTarget) continue;
                    if (action.Ability != null)
                        totalPlanDamage += CombatAPI.EstimateDamage(action.Ability, targetUnit);
                }

                if (planTarget != null && totalPlanDamage > 0f)
                {
                    float targetHP = CombatAPI.GetActualHP(planTarget);
                    float ratio = totalPlanDamage / Mathf.Max(targetHP, 1f);

                    if (ratio >= 1.0f)
                    {
                        bonus += SC.KillConfirmSynergy;
                        Log.Analysis.Debug($"[UtilityScorer] Kill confirm synergy: +{SC.KillConfirmSynergy:F0} ({planTarget.CharacterName}, ratio={ratio:F2})");
                    }
                    else if (ratio >= 0.9f)
                    {
                        bonus += SC.AlmostKillSynergy;
                        Log.Analysis.Debug($"[UtilityScorer] Almost-kill synergy: +{SC.AlmostKillSynergy:F0} ({planTarget.CharacterName}, ratio={ratio:F2})");
                    }
                }
            }

            return bonus;
        }

        #endregion

        #region Helper Methods

        private static int CountAlliesNear(BaseUnitEntity center, Situation situation, float radius)
        {
            if (center == null || situation.Allies == null) return 0;
            return situation.Allies.Count(a =>
                a != null && !a.LifeState.IsDead &&
                CombatCache.GetDistanceInTiles(center, a) <= radius);
        }

        public static float GetRoleSafetyWeight(Situation situation)
        {
            var role = situation.CharacterSettings?.Role ?? Settings.AIRole.Auto;
            switch (role)
            {
                case Settings.AIRole.Support:
                    return SAFETY_WEIGHT_SUPPORT;
                case Settings.AIRole.DPS:
                    return SAFETY_WEIGHT_DPS;
                case Settings.AIRole.Tank:
                    return SAFETY_WEIGHT_TANK;
                case Settings.AIRole.Auto:
                default:
                    if (situation.PrefersRanged)
                        return SAFETY_WEIGHT_RANGED_AUTO;
                    else
                        return SAFETY_WEIGHT_MELEE_AUTO;
            }
        }


        public static bool ShouldMoveBeforeClearMPAbility(Situation situation, AbilityData ability)
        {
            if (ability == null) return false;
            if (!CombatAPI.AbilityClearsMPAfterUse(ability, situation.Unit)) return false;

            if (!situation.CanMove || situation.CurrentMP <= 0) return false;

            if (!situation.PrefersRanged) return false;

            float safetyWeight = GetRoleSafetyWeight(situation);
            if (safetyWeight < SAFETY_WEIGHT_MELEE_AUTO) return false;

            if (situation.IsInDanger) return true;

            if (situation.NearestEnemyDistanceTiles < situation.MinSafeDistance) return true;

            return false;
        }

        #endregion
    }
}
