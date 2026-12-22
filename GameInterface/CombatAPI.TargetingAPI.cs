//   - Target Scoring System (nested: Accurate Damage Prediction)
//   - Targeting Detection (v3.1.25)
//   - Hit Chance API (v3.6.7)
//   - Flanking API (v3.28.0)
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints.Classes.Experience;  // UnitDifficultyType (Damage Prediction)
using Kingmaker.EntitySystem.Entities;           // BaseUnitEntity
using Kingmaker.Pathfinding;                     // CustomGraphHelper (Flanking)
using Kingmaker.RuleSystem;                      // Rulebook (Hit Chance)
using Kingmaker.RuleSystem.Rules;                // RuleCalculateHitChances (Hit Chance)
using Kingmaker.UnitLogic.Abilities;             // AbilityData
using Kingmaker.UnitLogic.Parts;                 // WarhammerCombatSide (Flanking)
using Kingmaker.Utility;                         // TargetWrapper
using Kingmaker.View.Covers;                     // LosCalculations (Hit Chance CoverType)
using UnityEngine;                               // Vector3
using CompanionAI_v3.Settings;                   // SC, RangePreference
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Target Scoring System

        public class TargetScore
        {
            public BaseUnitEntity Target { get; set; }
            public float Score { get; set; }
            public string Reason { get; set; }
            public bool IsHittable { get; set; }
            public float Distance { get; set; }
            public float HPPercent { get; set; }
            public int ActualHP { get; set; }
            public int PredictedMinDamage { get; set; }
            public int PredictedMaxDamage { get; set; }
            public bool CanKillInOneHit { get; set; }
            public bool CanKillInTwoHits { get; set; }
        }

        #region Accurate Damage Prediction (v3.0.1)

        public static int GetActualHP(BaseUnitEntity unit)
        {
            if (unit == null) return 0;
            try
            {
                return unit.Health?.HitPointsLeft ?? 0;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetActualHP failed for {unit?.CharacterName}: {ex.Message}");
                return 1;
            }
        }

        public static int GetActualMaxHP(BaseUnitEntity unit)
        {
            if (unit == null) return 0;
            try
            {
                return unit.Health?.MaxHitPoints ?? 0;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetActualMaxHP failed for {unit?.CharacterName}: {ex.Message}");
                return 1;
            }
        }

        public static UnitDifficultyType GetDifficultyType(BaseUnitEntity unit)
        {
            if (unit == null) return UnitDifficultyType.Common;
            try
            {
                return unit.Blueprint.DifficultyType;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetDifficultyType failed for {unit?.CharacterName}");
                return UnitDifficultyType.Common;
            }
        }

        private static bool _damagePredictionFailureWarned;

        public static (int MinDamage, int MaxDamage, int Penetration) GetDamagePrediction(
            AbilityData ability,
            BaseUnitEntity target)
        {
            if (ability == null || target == null)
                return (0, 0, 0);

            try
            {
                var caster = ability.Caster as BaseUnitEntity;
                if (caster == null) return (0, 0, 0);

                var prediction = ability.GetDamagePrediction(target, caster.Position, null);
                if (prediction == null) return (0, 0, 0);

                return (prediction.MinDamage, prediction.MaxDamage, prediction.Penetration);
            }
            catch (Exception ex)
            {
                if (!_damagePredictionFailureWarned)
                {
                    _damagePredictionFailureWarned = true;
                    Log.Engine.Warn($"[CombatAPI] GetDamagePrediction failed for '{ability?.Name}' — treated as 0 damage. " +
                        $"If this repeats all fight, a game update broke the prediction API: {ex.Message} ({ex.GetType().Name})");
                }
                else if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetDamagePrediction error");
                return (0, 0, 0);
            }
        }

        public static bool CanKillInOneHit(AbilityData ability, BaseUnitEntity target)
        {
            if (ability == null || target == null) return false;

            try
            {
                int hp = GetActualHP(target);
                if (hp <= 0) return false;

                var (minDamage, maxDamage, _) = GetDamagePrediction(ability, target);

                return minDamage >= hp;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanKillInOneHit failed");
                return false;
            }
        }

        public static bool CanKillInTwoHits(AbilityData ability, BaseUnitEntity target)
        {
            if (ability == null || target == null) return false;

            try
            {
                int hp = GetActualHP(target);
                if (hp <= 0) return false;

                var (minDamage, maxDamage, _) = GetDamagePrediction(ability, target);

                return maxDamage * 2 >= hp;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanKillInTwoHits failed");
                return false;
            }
        }

        public static float CalculateKillProbability(AbilityData ability, BaseUnitEntity target)
        {
            if (ability == null || target == null) return 0f;

            try
            {
                int hp = GetActualHP(target);
                if (hp <= 0) return 1f;

                var (minDamage, maxDamage, _) = GetDamagePrediction(ability, target);
                if (maxDamage <= 0) return 0f;

                if (minDamage >= hp) return 1.0f;

                if (maxDamage >= hp)
                {
                    // (maxDamage - hp) / (maxDamage - minDamage)
                    float range = maxDamage - minDamage;
                    if (range <= 0) return 0.5f;
                    return (float)(maxDamage - hp) / range;
                }

                if (maxDamage * 2 >= hp)
                {
                    return 0.25f;
                }

                return 0.1f;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CalculateKillProbability failed");
                return 0f;
            }
        }

        public static float EstimateDamage(AbilityData ability, BaseUnitEntity target)
        {
            if (ability == null || target == null) return 0f;

            try
            {
                var (minDamage, maxDamage, _) = GetDamagePrediction(ability, target);
                // The prediction is per bullet; a burst lands several on the target.
                return (minDamage + maxDamage) / 2f * ScatterShotPredictor.ShotsWorth(ability, target);
            }
            catch
            {
                return Settings.SC.FallbackEstimateDamage;
            }
        }

        /// <summary>The enemy's strongest weapon attack against the unit, by the game's own damage prediction.</summary>
        public static float StrongestAttackOn(BaseUnitEntity enemy, BaseUnitEntity unit)
        {
            float best = 0f;
            try
            {
                var abilities = enemy?.Abilities?.Enumerable;
                if (abilities == null) return 0f;
                foreach (var ability in abilities)
                {
                    var data = ability?.Data;
                    if (data == null || data.Weapon == null) continue;
                    float dmg = EstimateDamage(data, unit);
                    if (dmg > best) best = dmg;
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] damage estimate failed: {enemy?.CharacterName} -> {unit?.CharacterName}");
            }
            return best;
        }

        #endregion

        public static List<TargetScore> ScoreAllTargets(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            AbilityData attackAbility,
            RangePreference preference)
        {
            var scores = new List<TargetScore>();
            if (unit == null || enemies == null) return scores;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;

                var score = new TargetScore
                {
                    Target = enemy,
                    Distance = GetDistance(unit, enemy),
                    HPPercent = GetHPPercent(enemy),
                    ActualHP = GetActualHP(enemy),
                    IsHittable = false,
                    Score = 0f,
                    Reason = ""
                };

                if (attackAbility != null)
                {
                    var target = new TargetWrapper(enemy);
                    string reason;
                    score.IsHittable = CanUseAbilityOn(attackAbility, target, out reason);
                    if (!score.IsHittable)
                    {
                        score.Reason = reason;
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Not hittable: {enemy.CharacterName} - {reason} (dist={score.Distance:F1}m, ability={attackAbility.Name})");
                    }

                    var (minDmg, maxDmg, _) = GetDamagePrediction(attackAbility, enemy);
                    score.PredictedMinDamage = minDmg;
                    score.PredictedMaxDamage = maxDmg;
                    score.CanKillInOneHit = minDmg >= score.ActualHP && score.ActualHP > 0;
                    score.CanKillInTwoHits = maxDmg * 2 >= score.ActualHP && score.ActualHP > 0;
                }

                score.Score = CalculateTargetScore(unit, enemy, attackAbility, score.IsHittable, preference, score);

                scores.Add(score);
            }

            return scores.OrderByDescending(s => s.Score).ToList();
        }

        public static BaseUnitEntity FindBestTarget(
            BaseUnitEntity unit,
            List<BaseUnitEntity> enemies,
            AbilityData attackAbility,
            RangePreference preference)
        {
            var scores = ScoreAllTargets(unit, enemies, attackAbility, preference);

            var hittable = scores.FirstOrDefault(s => s.IsHittable);
            if (hittable != null)
            {
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Best target: {hittable.Target.CharacterName} (score={hittable.Score:F1})");
                return hittable.Target;
            }

            var nearest = scores.OrderBy(s => s.Distance).FirstOrDefault();
            return nearest?.Target;
        }

        private static float CalculateTargetScore(
            BaseUnitEntity caster,
            BaseUnitEntity target,
            AbilityData attackAbility,
            bool isHittable,
            RangePreference preference,
            TargetScore scoreData = null)
        {
            float score = 0f;

            if (isHittable) score += 100f;

            if (scoreData != null && scoreData.CanKillInOneHit && isHittable)
            {
                score += 50f;
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[Scoring] {target.CharacterName}: +50 (1-hit kill possible, HP={scoreData.ActualHP}, MinDmg={scoreData.PredictedMinDamage})");
            }
            else if (scoreData != null && scoreData.CanKillInTwoHits && isHittable)
            {
                score += 25f;
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[Scoring] {target.CharacterName}: +25 (2-hit kill possible)");
            }

            int actualHP = scoreData?.ActualHP ?? GetActualHP(target);
            if (actualHP > 0)
            {
                float hpScore = Math.Min(30f, 1000f / actualHP);
                score += hpScore;
            }
            else
            {
                float hpPercent = GetHPPercent(target);
                score += (100f - hpPercent) * 0.3f;
            }

            float distance = GetDistance(caster, target);
            if (distance < 30f)
            {
                score += (30f - distance) * 0.3f;
            }

            if (preference == RangePreference.PreferMelee && distance <= 3f)
            {
                score += 15f;
            }
            else if (preference == RangePreference.PreferRanged && distance >= 5f && distance <= 15f)
            {
                score += 12f;
            }

            if (attackAbility != null && isHittable)
            {
                float killProb = CalculateKillProbability(attackAbility, target);
                score += killProb * 20f;
            }

            return score;
        }

        private static float CalculateTargetScore(
            BaseUnitEntity caster,
            BaseUnitEntity target,
            bool isHittable,
            RangePreference preference)
        {
            return CalculateTargetScore(caster, target, null, isHittable, preference, null);
        }

        public static bool CheckIfHittable(BaseUnitEntity unit, BaseUnitEntity target, AbilityData attackAbility)
        {
            if (unit == null || target == null) return false;

            if (attackAbility != null)
            {
                var targetWrapper = new TargetWrapper(target);
                string reason;
                return CanUseAbilityOn(attackAbility, targetWrapper, out reason);
            }

            float dist = GetDistance(unit, target);
            return dist <= 15f;
        }

        #endregion

        #region Targeting Detection (v3.1.25)

        public static bool IsTargeting(BaseUnitEntity enemy, BaseUnitEntity target)
        {
            if (enemy?.CombatState == null || target == null) return false;
            try
            {
                return enemy.CombatState.LastTarget == target;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsTargeting failed");
                return false;
            }
        }

        public static List<BaseUnitEntity> GetEnemiesTargeting(
            BaseUnitEntity ally,
            List<BaseUnitEntity> enemies)
        {
            var targeting = new List<BaseUnitEntity>();
            if (ally == null || enemies == null) return targeting;

            foreach (var enemy in enemies)
            {
                if (enemy?.CombatState?.LastTarget == ally)
                    targeting.Add(enemy);
            }
            return targeting;
        }

        public static List<BaseUnitEntity> GetEnemiesTargetingAllies(
            BaseUnitEntity excludeUnit,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies)
        {
            var targeting = new List<BaseUnitEntity>();
            if (allies == null || enemies == null) return targeting;

            foreach (var enemy in enemies)
            {
                if (enemy?.CombatState == null) continue;
                var lastTarget = enemy.CombatState.LastTarget as BaseUnitEntity;
                if (lastTarget != null && lastTarget != excludeUnit && allies.Contains(lastTarget))
                {
                    targeting.Add(enemy);
                }
            }
            return targeting;
        }

        public static int CountAlliesUnderThreat(
            BaseUnitEntity excludeUnit,
            List<BaseUnitEntity> allies,
            List<BaseUnitEntity> enemies)
        {
            if (allies == null || enemies == null) return 0;

            var threatenedAllies = new HashSet<BaseUnitEntity>();
            foreach (var enemy in enemies)
            {
                if (enemy?.CombatState == null) continue;
                var lastTarget = enemy.CombatState.LastTarget as BaseUnitEntity;
                if (lastTarget != null && lastTarget != excludeUnit && allies.Contains(lastTarget))
                {
                    threatenedAllies.Add(lastTarget);
                }
            }
            return threatenedAllies.Count;
        }

        #endregion

        #region Hit Chance API (v3.6.7)

        public class HitChanceInfo
        {
            public int HitChance { get; set; }

            public int RawBSHitChance { get; set; }

            public int EstimatedDodgeChance { get; set; }

            public int EstimatedParryChance { get; set; }

            public float DistanceFactor { get; set; }

            public LosCalculations.CoverType CoverType { get; set; }

            public bool IsInOptimalRange => DistanceFactor >= 1.0f;

            public bool IsInRange => DistanceFactor > 0f;

            public bool IsLowHitChance => HitChance < 50;

            public bool IsVeryLowHitChance => HitChance < 30;

            public override string ToString()
            {
                return $"HitChance={HitChance}%(BS={RawBSHitChance}% dodge={EstimatedDodgeChance}% parry={EstimatedParryChance}%), DistFactor={DistanceFactor:F1}, Cover={CoverType}";
            }
        }

        public static HitChanceInfo GetHitChance(AbilityData ability, BaseUnitEntity attacker, BaseUnitEntity target)
        {
            if (ability == null || attacker == null || target == null)
                return null;

            try
            {
                int rawHitChance;
                float distanceFactor = 1.0f;
                var coverType = LosCalculations.CoverType.None;

                if (ability.IsMelee || ability.IsScatter)
                {
                    rawHitChance = 100;
                }
                else
                {
                    var hitRule = new RuleCalculateHitChances(
                        attacker, target, ability,
                        0,
                        attacker.Position, target.Position
                    );
                    Rulebook.Trigger(hitRule);

                    rawHitChance = hitRule.ResultHitChance;
                    distanceFactor = hitRule.DistanceFactor;
                    coverType = hitRule.ResultLos;
                }

                int dodgeChance = EstimateDodgeChance(target, attacker, ability);
                int parryChance = EstimateParryChance(target, attacker, ability);
                // Helper: CombatAPI.UnitQueries.cs
                int effectiveHitChance = CalculateEffectiveHitChance(rawHitChance, dodgeChance, parryChance);

                var result = new HitChanceInfo
                {
                    HitChance = effectiveHitChance,
                    RawBSHitChance = rawHitChance,
                    EstimatedDodgeChance = dodgeChance,
                    EstimatedParryChance = parryChance,
                    DistanceFactor = distanceFactor,
                    CoverType = coverType
                };

                if (Main.IsDebugEnabled)
                    Log.Engine.Debug($"[CombatAPI] HitChance: {attacker.CharacterName} -> {target.CharacterName}: " +
                        $"BS={rawHitChance}% dodge={dodgeChance}% parry={parryChance}% → effective={effectiveHitChance}%");

                return result;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetHitChance error");
                return null;
            }
        }

        public static HitChanceInfo GetHitChanceFromPosition(
            AbilityData ability,
            BaseUnitEntity attacker,
            Vector3 attackerPosition,
            BaseUnitEntity target)
        {
            if (ability == null || attacker == null || target == null)
                return null;

            try
            {
                int rawHitChance;
                float distanceFactor = 1.0f;
                var coverType = LosCalculations.CoverType.None;

                if (ability.IsMelee || ability.IsScatter)
                {
                    rawHitChance = 100;
                }
                else
                {
                    var hitRule = new RuleCalculateHitChances(
                        attacker, target, ability,
                        0,
                        attackerPosition,
                        target.Position
                    );
                    Rulebook.Trigger(hitRule);

                    rawHitChance = hitRule.ResultHitChance;
                    distanceFactor = hitRule.DistanceFactor;
                    coverType = hitRule.ResultLos;
                }

                int dodgeChance = EstimateDodgeChance(target, attacker, ability);
                int parryChance = EstimateParryChance(target, attacker, ability);
                // Helper: CombatAPI.UnitQueries.cs
                int effectiveHitChance = CalculateEffectiveHitChance(rawHitChance, dodgeChance, parryChance);

                return new HitChanceInfo
                {
                    HitChance = effectiveHitChance,
                    RawBSHitChance = rawHitChance,
                    EstimatedDodgeChance = dodgeChance,
                    EstimatedParryChance = parryChance,
                    DistanceFactor = distanceFactor,
                    CoverType = coverType
                };
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetHitChanceFromPosition error");
                return null;
            }
        }

        public static float GetDistanceFactor(AbilityData ability, Vector3 attackerPos, Vector3 targetPos)
        {
            if (ability == null) return 0f;

            try
            {
                int maxRange = ability.RangeCells;
                if (maxRange <= 0 || maxRange >= 1000) return 1.0f;  // Unlimited

                float distanceTiles = GetDistanceInTiles(attackerPos, targetPos);

                float halfRange = maxRange / 2f;
                if (distanceTiles <= halfRange)
                    return 1.0f;
                else if (distanceTiles <= maxRange)
                    return 0.5f;
                else
                    return 0.0f;
            }
            catch
            {
                return 1.0f;
            }
        }

        public static float GetOptimalRangeInTiles(AbilityData ability)
        {
            if (ability == null) return 0f;

            try
            {
                int maxRange = ability.RangeCells;
                if (maxRange <= 0 || maxRange >= 1000) return 1000f;  // Unlimited
                return maxRange / 2f;
            }
            catch
            {
                return 10f;
            }
        }

        #endregion

        #region Flanking API (v3.28.0)


        public static WarhammerCombatSide GetAttackSide(BaseUnitEntity target, Vector3 attackerPosition)
        {
            try
            {
                Vector3 attackDir = (target.Position - attackerPosition).normalized;
                return CustomGraphHelper.GetWarhammerAttackSide(target.Forward, attackDir, target.Size);
            }
            catch
            {
                return WarhammerCombatSide.Front;
            }
        }

        public static float GetFlankingBonus(BaseUnitEntity target, Vector3 attackerPosition)
        {
            var side = GetAttackSide(target, attackerPosition);
            switch (side)
            {
                case WarhammerCombatSide.Back: return 1.0f;
                case WarhammerCombatSide.Left:
                case WarhammerCombatSide.Right: return 0.5f;
                default: return 0f;
            }
        }

        #endregion
    }
}
