using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Blueprints;  // BlueprintExtenstions.GetComponent<T>
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;  // BlueprintAbility.UsingInThreateningAreaType
using Kingmaker.UnitLogic.Mechanics.Actions;  // WarhammerContextActionRestoreActionPoints
using Kingmaker.UnitLogic.Parts;               // UnitPartSpringAttack
using UnityEngine;
using CompanionAI_v3.Data;      // BlueprintCache
using CompanionAI_v3.Settings;  // RangePreference
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Attack of Opportunity (AOO) API

        public static bool IsInThreateningArea(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                var engagedBy = unit.GetEngagedByUnits(true);
                return engagedBy != null && engagedBy.Any();
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsInThreateningArea error");
                return false;
            }
        }

        public static List<BaseUnitEntity> GetThreateningEnemies(BaseUnitEntity unit)
        {
            if (unit == null) return new List<BaseUnitEntity>();
            try
            {
                var engagedBy = unit.GetEngagedByUnits(true);
                return engagedBy?.ToList() ?? new List<BaseUnitEntity>();
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetThreateningEnemies error");
                return new List<BaseUnitEntity>();
            }
        }

        public static bool WillCauseAOO(AbilityData ability, BaseUnitEntity caster)
        {
            if (ability == null || caster == null) return false;
            try
            {
                var aooType = ability.UsingInThreateningArea;

                if (aooType != BlueprintAbility.UsingInThreateningAreaType.WillCauseAOO)
                    return false;

                if (!IsInThreateningArea(caster))
                    return false;


                return true;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] WillCauseAOO error");
                return false;
            }
        }

        public static bool CannotUseInThreateningArea(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                return ability.UsingInThreateningArea == BlueprintAbility.UsingInThreateningAreaType.CannotUse;
            }
            catch
            {
                return false;
            }
        }

        public struct AOOCheckResult
        {
            public bool IsInThreatArea;
            public bool WillTriggerAOO;
            public bool CannotUseHere;
            public int ThreateningEnemyCount;
            public List<BaseUnitEntity> ThreateningEnemies;

            public bool IsSafe => !WillTriggerAOO && !CannotUseHere;
        }

        public static AOOCheckResult CheckAOOStatus(AbilityData ability, BaseUnitEntity caster)
        {
            var result = new AOOCheckResult
            {
                ThreateningEnemies = new List<BaseUnitEntity>()
            };

            if (ability == null || caster == null)
                return result;

            try
            {
                result.ThreateningEnemies = GetThreateningEnemies(caster);
                result.ThreateningEnemyCount = result.ThreateningEnemies.Count;
                result.IsInThreatArea = result.ThreateningEnemyCount > 0;

                var aooType = ability.UsingInThreateningArea;

                result.CannotUseHere = result.IsInThreatArea &&
                    aooType == BlueprintAbility.UsingInThreateningAreaType.CannotUse;

                result.WillTriggerAOO = result.IsInThreatArea &&
                    aooType == BlueprintAbility.UsingInThreateningAreaType.WillCauseAOO;

                return result;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CheckAOOStatus error");
                return result;
            }
        }

        #endregion

        #region Retreat & Cover System


        public static Vector3? FindRetreatPosition(
            BaseUnitEntity unit,
            BaseUnitEntity nearestEnemy,
            float minSafeDistance,
            List<BaseUnitEntity> allEnemies)
        {
            if (unit == null || nearestEnemy == null) return null;

            var retreatDir = (unit.Position - nearestEnemy.Position).normalized;
            var baseRetreatPos = unit.Position + retreatDir * minSafeDistance * 1.5f;

            if (allEnemies != null)
            {
                float bestScore = float.MinValue;
                Vector3 bestPos = baseRetreatPos;

                for (int i = 0; i < 8; i++)
                {
                    float angle = i * 45f * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    var testPos = unit.Position + dir * minSafeDistance * 1.5f;

                    float score = EvaluateRetreatPosition(testPos, allEnemies, minSafeDistance);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPos = testPos;
                    }
                }

                return bestPos;
            }

            return baseRetreatPos;
        }

        private static float EvaluateRetreatPosition(Vector3 position, List<BaseUnitEntity> enemies, float minSafeDistance)
        {
            float score = 0f;

            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;

                float dist = Vector3.Distance(position, enemy.Position);

                if (dist >= minSafeDistance)
                {
                    score += 10f;
                }
                else
                {
                    score -= (minSafeDistance - dist) * 5f;
                }
            }

            return score;
        }

        public static bool ShouldRetreat(
            BaseUnitEntity unit,
            RangePreference preference,
            float nearestEnemyDistance,
            float minSafeDistance)
        {
            if (preference != RangePreference.PreferRanged)
                return false;

            return nearestEnemyDistance < minSafeDistance;
        }

        #endregion

        #region Momentum System

        private const int MOMENTUM_START = 100;
        private const int MOMENTUM_HEROIC_THRESHOLD = 175;
        private const int MOMENTUM_DESPERATE_THRESHOLD = 50;

        public static int GetCurrentMomentum()
        {
            try
            {
                var momentumGroups = Game.Instance?.Player?.GetOrCreate<Kingmaker.Controllers.TurnBased.TurnDataPart>()?.MomentumGroups;
                if (momentumGroups == null) return MOMENTUM_START;

                foreach (var group in momentumGroups)
                {
                    if (group.IsParty)
                        return group.Momentum;
                }
                return MOMENTUM_START;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetCurrentMomentum failed: {ex.Message}");
                return 0;
            }
        }

        public static bool IsHeroicActAvailable()
        {
            return GetCurrentMomentum() >= MOMENTUM_HEROIC_THRESHOLD;
        }

        public static bool IsDesperateMeasureActive()
        {
            return GetCurrentMomentum() <= MOMENTUM_DESPERATE_THRESHOLD;
        }

        public static string GetMomentumStatusString()
        {
            int momentum = GetCurrentMomentum();
            string status;

            if (momentum >= 175)
                status = "HEROIC";
            else if (momentum >= 100)
                status = "High";
            else if (momentum >= 50)
                status = "Normal";
            else if (momentum > 25)
                status = "Low";
            else
                status = "DESPERATE";

            return $"Momentum: {momentum} ({status})";
        }

        #endregion

        #region Resource Prediction

        public static float GetAbilityMPRecovery(AbilityData ability, BaseUnitEntity caster = null)
        {
            if (ability?.Blueprint == null) return 0f;

            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(ability.Blueprint);
                if (runAction?.Actions?.Actions == null) return 0f;

                foreach (var action in runAction.Actions.Actions)
                {
                    if (action is WarhammerContextActionRestoreActionPoints restoreAction)
                    {
                        if (restoreAction.MovePointsToMax)
                        {
                            return 10f;
                        }

                        var movePoints = restoreAction.MovePoints;
                        if (movePoints != null)
                        {
                            int staticValue = movePoints.Value;
                            if (staticValue > 0)
                            {
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: MP recovery = {staticValue}");
                                return staticValue;
                            }

                            return 6f;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityMPRecovery error");
            }

            return 0f;
        }

        public static float GetAbilityAPRecovery(AbilityData ability, BaseUnitEntity caster = null)
        {
            if (ability?.Blueprint == null) return 0f;

            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(ability.Blueprint);
                if (runAction?.Actions?.Actions == null) return 0f;

                foreach (var action in runAction.Actions.Actions)
                {
                    if (action is WarhammerContextActionRestoreActionPoints restoreAction)
                    {
                        if (restoreAction.ActionPointsToMax)
                        {
                            return 5f;
                        }

                        var actionPoints = restoreAction.ActionPoints;
                        if (actionPoints != null)
                        {
                            int staticValue = actionPoints.Value;
                            if (staticValue > 0)
                            {
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: AP recovery = {staticValue}");
                                return staticValue;
                            }

                            return 2f;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityAPRecovery error");
            }

            return 0f;
        }

        public static bool IsResourceRecoveryAbility(AbilityData ability)
        {
            return GetAbilityMPRecovery(ability) > 0 || GetAbilityAPRecovery(ability) > 0;
        }

        #endregion

        #region SpringAttack (v3.5.22)

        public static bool CanUseSpringAttackAbility(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                var springAttackPart = unit.GetOptional<UnitPartSpringAttack>();
                if (springAttackPart == null) return false;

                int entryCount = springAttackPart.Entries?.Count ?? 0;

                if (entryCount < 2)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {unit.CharacterName}: SpringAttack skip (entries={entryCount}, need 2+)");
                    return false;
                }

                var enemies = GetEnemies(unit);
                int livingEnemies = enemies.Count;

                if (livingEnemies == 0)
                {
                    Log.Engine.Info($"[CombatAPI] {unit.CharacterName}: SpringAttack skip - all enemies dead");
                    return false;
                }

                Log.Engine.Info($"[CombatAPI] {unit.CharacterName}: SpringAttack {entryCount} entries + {livingEnemies} living enemies - use!");
                return true;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanUseSpringAttackAbility error");
                return false;
            }
        }

        public static bool HasSpringAttackPart(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                return unit.GetOptional<UnitPartSpringAttack>() != null;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasSpringAttackPart failed for {unit?.CharacterName}");
                return false;
            }
        }

        #endregion

        #region Strategist Zones (v3.5.23)

        public static bool IsStrategistZoneAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                return ability.Blueprint?.GetComponent<Kingmaker.UnitLogic.ActivatableAbilities.Restrictions.AbilityRestrictionStrategist>() != null;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsStrategistZoneAbility failed for {ability?.Name}");
                return false;
            }
        }

        #endregion
    }
}
