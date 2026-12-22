using System;
using System.Collections.Generic;
using System.Linq;
using Code.Enums;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Components;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    /// <summary>
    ///
    /// </summary>
    public static class SpecialAbilityHandler
    {
        #region DOT Types

        public enum DOTType
        {
            Bleeding,
            Burning,
            Toxic,
            PsykerBurning,
            NavigatorBurning,
            PsykerToxin,
            AssassinHaemorrhage
        }

        #endregion

        #region Special Ability Types

        public enum SpecialAbilityType
        {
            None,
            DOTIntensify,
            ChainEffect,
            ComboFollowup,
            BuffRequired,
            DebuffEnhancer,
            StackBased
        }

        #endregion

        #region GUID Registry

        public static readonly HashSet<string> DOTIntensifyAbilities = new HashSet<string>
        {
            "7720d74e51f94184bb43b97ce9c9e53f",  // Pyromancy_ShapeFlames_Ability
            "24f1e49a2294434da2dc17edb6808517",  // Pyromancy_FanTheFlames_Ability
            "cb3a7a2b865d424183d290b4ff8d3f34",  // Pyromancy_FanTheFlames_EnemiesOnly
        };

        public static readonly HashSet<string> ChainEffectAbilities = new HashSet<string>
        {
            "635161f3087c4294bf39c5fefe3d01af",  // ChainLightningPush_Ability
            "7b68b4aa3c024f348a20dce3ef172e40",  // ChainLightning_Ability
            "3c48374cbe244fc2bb8b6293230a6829",  // ChainLightningDesperatePush_Ability
        };

        public static readonly HashSet<string> BurningDOTAbilities = new HashSet<string>
        {
            "8a759cdc2b754309b1fb75397798fbf1",  // Pyromancy_Weapon_Inferno_Ability
            "c4ea2ad9fe1e4509916cb5f1787b1530",  // Pyromancy_Weapon_Inferno_Desperate
            "84ddefd28f224d5fb3f5e176375c1f05",  // Pyromancy_Weapon_Inferno_Heroic
            "321a9274e3454d69ada142f4ce540b12",  // Pyromancy_FireStorm_Ability
        };

        #endregion

        #region DOT Patterns

        private static readonly string[] BurningDOTPatterns = new[]
        {
            "burning", "burn", "flame", "fire", "inferno", "immolat", "pyro"
        };

        private static readonly string[] BleedingDOTPatterns = new[]
        {
            "bleed", "haemorrhage", "hemorrhage", "blood", "wound"
        };

        private static readonly string[] ToxicDOTPatterns = new[]
        {
            "toxic", "poison", "venom", "blight"
        };

        #endregion

        #region Main API

        public static bool IsSpecialAbility(AbilityData ability)
        {
            return GetSpecialType(ability) != SpecialAbilityType.None;
        }

        public static SpecialAbilityType GetSpecialType(AbilityData ability)
        {
            if (ability == null) return SpecialAbilityType.None;

            string guid = AbilityDatabase.GetGuid(ability);
            if (string.IsNullOrEmpty(guid)) return SpecialAbilityType.None;

            if (DOTIntensifyAbilities.Contains(guid)) return SpecialAbilityType.DOTIntensify;
            if (ChainEffectAbilities.Contains(guid)) return SpecialAbilityType.ChainEffect;

            return SpecialAbilityType.None;
        }

        public static bool CanUseSpecialAbilityEffectively(
            AbilityData ability,
            BaseUnitEntity target,
            List<BaseUnitEntity> enemies)
        {
            if (ability == null || target == null) return false;

            var specialType = GetSpecialType(ability);

            switch (specialType)
            {
                case SpecialAbilityType.None:
                    return true;

                case SpecialAbilityType.DOTIntensify:
                    var dotType = InferDOTTypeFromAbility(ability);
                    bool hasDoT = HasDoT(target, dotType);
                    if (!hasDoT)
                    {
                        Log.Persistence.Debug($"[SpecialAbility] {ability.Name} skipped - target has no {dotType} DoT");
                        return false;
                    }
                    Log.Persistence.Info($"[SpecialAbility] {ability.Name} effective - target has {dotType} DoT!");
                    return true;

                case SpecialAbilityType.ChainEffect:
                    int chainTargets = CountChainTargets(ability, target, enemies);
                    if (chainTargets < 2)
                    {
                        Log.Persistence.Debug($"[SpecialAbility] {ability.Name} skipped - only {chainTargets} chain target(s)");
                        return false;
                    }
                    Log.Persistence.Info($"[SpecialAbility] {ability.Name} effective - {chainTargets} chain targets!");
                    return true;

                case SpecialAbilityType.DebuffEnhancer:
                    bool hasDebuff = HasDebuff(target);
                    if (!hasDebuff)
                    {
                        Log.Persistence.Debug($"[SpecialAbility] {ability.Name} skipped - target has no debuff");
                        return false;
                    }
                    return true;

                default:
                    return true;
            }
        }

        public static int GetSpecialAbilityEffectivenessScore(
            AbilityData ability,
            BaseUnitEntity target,
            List<BaseUnitEntity> enemies)
        {
            if (ability == null || target == null) return 0;

            var specialType = GetSpecialType(ability);

            switch (specialType)
            {
                case SpecialAbilityType.DOTIntensify:
                    var dotType = InferDOTTypeFromAbility(ability);
                    int dotStacks = CountDOTStacks(target, dotType);
                    if (dotStacks == 0) return 0;
                    return Math.Min(100, 50 + dotStacks * 10);

                case SpecialAbilityType.ChainEffect:
                    int chainCount = CountChainTargets(ability, target, enemies);
                    if (chainCount < 2) return 20;
                    return Math.Min(100, chainCount * 25);

                case SpecialAbilityType.DebuffEnhancer:
                    int debuffCount = CountDebuffs(target);
                    return Math.Min(100, 40 + debuffCount * 15);

                default:
                    return 50;
            }
        }

        #endregion

        #region DOT Detection

        public static bool HasDoT(BaseUnitEntity target, DOTType? specificType = null)
        {
            if (target == null) return false;

            try
            {
                if (specificType.HasValue)
                {
                    return DOTLogic.GetDamageOfTypeInstancesCount(target, MapToGameDOT(specificType.Value)) > 0;
                }

                return target.GetOptional<DOTLogic.PartDOTDirector>() != null;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[SpecialAbility] HasDoT error");
                return false;
            }
        }

        public static int CountDOTStacks(BaseUnitEntity target, DOTType? specificType = null)
        {
            if (target == null) return 0;

            try
            {
                if (specificType.HasValue)
                {
                    return DOTLogic.GetDamageOfTypeInstancesCount(target, MapToGameDOT(specificType.Value));
                }

                int count = 0;
                foreach (DOT dotValue in Enum.GetValues(typeof(DOT)))
                {
                    count += DOTLogic.GetDamageOfTypeInstancesCount(target, dotValue);
                }
                return count;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[SpecialAbility] CountDOTStacks error");
                return 0;
            }
        }


        private static DOTType? InferDOTTypeFromAbility(AbilityData ability)
        {
            if (ability == null) return null;

            string guid = AbilityDatabase.GetGuid(ability);
            if (!string.IsNullOrEmpty(guid))
            {
                if (DOTIntensifyAbilities.Contains(guid) || BurningDOTAbilities.Contains(guid))
                    return DOTType.Burning;
            }

            string bpName = ability.Blueprint?.name?.ToLower() ?? "";

            if (ContainsAny(bpName, BurningDOTPatterns))
                return DOTType.Burning;

            if (ContainsAny(bpName, BleedingDOTPatterns))
                return DOTType.Bleeding;

            if (ContainsAny(bpName, ToxicDOTPatterns))
                return DOTType.Toxic;

            return null;
        }

        #endregion

        #region Chain Effect Detection

        public static List<BaseUnitEntity> PredictChainTargets(AbilityData ability, BaseUnitEntity initialTarget)
        {
            var result = new List<BaseUnitEntity>();
            if (ability == null || initialTarget == null) return result;

            result.Add(initialTarget);

            try
            {
                var deliverChain = ability.Blueprint?.GetComponent<AbilityDeliverChain>();
                if (deliverChain == null) return result;

                int radiusCells = deliverChain.Radius;
                if (radiusCells <= 0) return result;

                int maxTargets = 5;
                try
                {
                    int targets = deliverChain.TargetsCount.Value;
                    if (targets > 0) maxTargets = targets;
                }
                catch { }

                var usedTargets = new HashSet<BaseUnitEntity> { initialTarget };
                // The game (AbilityDeliverChain.SelectNextTarget) measures every hop from the original target's point,
                // not from the previous hop, and picks the nearest unused valid unit within Radius cells of it.
                Vector3 originPoint = initialTarget.Position;

                for (int i = 1; i < maxTargets; i++)
                {
                    BaseUnitEntity nextTarget = null;
                    float minDist = float.MaxValue;

                    foreach (var unit in Game.Instance.State.AllBaseUnits)
                    {
                        if (!ability.IsValidTargetForAttack(unit)) continue;
                        if (!unit.IsInCombat) continue;

                        float dist = (float)unit.DistanceToInCells(originPoint);

                        if (!CheckChainTarget(ability, deliverChain, unit)) continue;

                        if (dist <= radiusCells && !usedTargets.Contains(unit) && dist < minDist)
                        {
                            minDist = dist;
                            nextTarget = unit;
                        }
                    }

                    if (nextTarget == null) break;

                    result.Add(nextTarget);
                    usedTargets.Add(nextTarget);
                }

                if (Main.IsDebugEnabled)
                    Log.Persistence.Debug($"[SpecialAbility] Chain prediction: {ability.Name} -> {result.Count} targets (radius={radiusCells} cells, max={maxTargets})");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[SpecialAbility] Chain prediction error");
            }

            return result;
        }

        private static bool CheckChainTarget(AbilityData ability, AbilityDeliverChain chain, BaseUnitEntity unit)
        {
            if (ability.Caster == null) return false;
            if (unit.LifeState.IsDead && !chain.TargetDead) return false;
            if (chain.TargetType == TargetType.Enemy && !ability.Caster.IsEnemy(unit)) return false;
            if (chain.TargetType == TargetType.Ally && ability.Caster.IsEnemy(unit)) return false;
            return true;
        }

        public static int CountChainTargets(AbilityData ability, BaseUnitEntity initialTarget, List<BaseUnitEntity> enemies)
        {
            return PredictChainTargets(ability, initialTarget).Count;
        }

        #endregion

        #region Debuff Detection

        public static bool HasDebuff(BaseUnitEntity target)
        {
            if (target == null) return false;

            try
            {
                if (target.GetOptional<DOTLogic.PartDOTDirector>() != null)
                    return true;

                foreach (var buff in target.Buffs.Enumerable)
                {
                    var caster = buff.Context?.MaybeCaster as BaseUnitEntity;
                    if (caster != null && target.CombatGroup?.IsEnemy(caster) == true)
                        return true;
                    if (buff.Blueprint != null && buff.Blueprint.IsDOTVisual)
                        return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static int CountDebuffs(BaseUnitEntity target)
        {
            if (target == null) return 0;

            int count = 0;

            try
            {
                foreach (var buff in target.Buffs.Enumerable)
                {
                    var caster = buff.Context?.MaybeCaster as BaseUnitEntity;
                    if (caster != null && target.CombatGroup?.IsEnemy(caster) == true)
                    {
                        count++;
                        continue;
                    }
                    if (buff.Blueprint != null && buff.Blueprint.IsDOTVisual)
                        count++;
                }
            }
            catch (Exception ex) { Log.Persistence.Error(ex, $"[SpecialAbility] CountDebuffs error"); }

            return count;
        }

        #endregion

        #region Combo Detection

        public static bool AppliesBurningDOT(AbilityData ability)
        {
            if (ability == null) return false;

            string guid = AbilityDatabase.GetGuid(ability);
            return !string.IsNullOrEmpty(guid) && BurningDOTAbilities.Contains(guid);
        }

        public static bool IsDOTIntensifyAbility(AbilityData ability)
        {
            if (ability == null) return false;

            string guid = AbilityDatabase.GetGuid(ability);
            return !string.IsNullOrEmpty(guid) && DOTIntensifyAbilities.Contains(guid);
        }

        public static bool IsChainEffectAbility(AbilityData ability)
        {
            if (ability == null) return false;

            string guid = AbilityDatabase.GetGuid(ability);
            return !string.IsNullOrEmpty(guid) && ChainEffectAbilities.Contains(guid);
        }

        public static AbilityData GetComboPrerequisite(
            AbilityData ability,
            BaseUnitEntity target,
            List<AbilityData> availableAbilities)
        {
            if (ability == null || target == null) return null;

            var specialType = GetSpecialType(ability);

            if (specialType == SpecialAbilityType.DOTIntensify)
            {
                var dotType = InferDOTTypeFromAbility(ability);
                if (!HasDoT(target, dotType))
                {
                    if (dotType == DOTType.Burning || dotType == DOTType.PsykerBurning)
                    {
                        foreach (var avail in availableAbilities)
                        {
                            if (AppliesBurningDOT(avail))
                            {
                                Log.Persistence.Info($"[SpecialAbility] Combo: Use {avail.Name} first before {ability.Name}");
                                return avail;
                            }
                        }
                    }
                }
            }

            return null;
        }

        #endregion

        #region Helper Methods

        private static DOT MapToGameDOT(DOTType dotType)
        {
            return (DOT)(int)dotType;
        }

        private static bool ContainsAny(string text, string[] patterns)
        {
            if (string.IsNullOrEmpty(text)) return false;

            foreach (var pattern in patterns)
            {
                if (text.Contains(pattern))
                    return true;
            }

            return false;
        }

        #endregion
    }
}
