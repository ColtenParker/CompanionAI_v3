using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;        // WeaponSetChangedTrigger, WarhammerModifyIncomingAttackDamage, WarhammerIncomingDamageNullifier
using Kingmaker.Designers.Mechanics.Facts.Damage; // WarhammerDamageModifier
using Kingmaker.EntitySystem;                     // EntityFact
using Kingmaker.Mechanics.Damage;                 // DamageExtension.Contains
using Kingmaker.EntitySystem.Entities;            // BaseUnitEntity
using Kingmaker.Enums;                            // WeaponFamily
using Kingmaker.Pathfinding;                      // PathfindingService
using Kingmaker.UnitLogic.Abilities;              // AbilityData
using Kingmaker.UnitLogic.Abilities.Components.CasterCheckers; // WarhammerAbilityManageResources
using Kingmaker.UnitLogic.Buffs.Components;       // WarhammerFreeUltimateBuff
using Kingmaker.UnitLogic.FactLogic;              // AddDamageTypeImmunity, ForceMoveTriggerInitiator
using Kingmaker.UnitLogic.Mechanics.Actions;      // ContextActionApplyBuff, ContextActionPush
using UnityEngine;                                // Time, Vector3
using CompanionAI_v3.Data;                        // AbilityDatabase, BlueprintCache
using CompanionAI_v3.Settings;                    // RangePreference
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        private static string _cachedAbilitiesUnitId;
        private static int _cachedAbilitiesFrame;
        private static List<AbilityData> _cachedAbilitiesList;

        #region Abilities

        public static List<AbilityData> GetAvailableAbilities(BaseUnitEntity unit)
        {
            if (unit == null) return new List<AbilityData>();

            int currentFrame = Time.frameCount;
            string unitId = unit.UniqueId;
            if (_cachedAbilitiesList != null
                && _cachedAbilitiesFrame == currentFrame
                && _cachedAbilitiesUnitId == unitId)
            {
                return _cachedAbilitiesList;
            }

            var abilities = new List<AbilityData>();

            try
            {
                var rawAbilities = unit.Abilities?.RawFacts;
                if (rawAbilities == null) return abilities;

                foreach (var ability in rawAbilities)
                {
                    try
                    {
                        var data = ability?.Data;
                        if (data == null) continue;

                        List<string> reasons;
                        if (!IsAbilityAvailable(data, out reasons))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Filtered out {GetAbilityDisplayName(data)}: {string.Join(", ", reasons)}");
                            continue;
                        }

                        if (HasDuplicateAbilityGroups(data))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Filtered out {GetAbilityDisplayName(data)}: duplicate ability groups (game data bug)");
                            continue;
                        }

                        abilities.Add(data);
                    }
                    catch (Exception iterEx)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetAvailableAbilities: skip ability due to {iterEx.GetType().Name}: {iterEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAvailableAbilities error");
            }

            _cachedAbilitiesUnitId = unitId;
            _cachedAbilitiesFrame = currentFrame;
            _cachedAbilitiesList = abilities;

            return abilities;
        }

        public static AbilityData FindAnyAttackAbility(BaseUnitEntity unit, RangePreference preference,
            bool includeDangerousAoE = false)
        {
            if (unit == null) return null;

            try
            {
                var rawAbilities = unit.Abilities?.RawFacts;
                if (rawAbilities == null) return null;

                float hpPercent = CombatCache.GetHPPercent(unit);

                AbilityData preferredAttack = null;
                float preferredRange = 0f;
                AbilityData fallbackAttack = null;

                foreach (var ability in rawAbilities)
                {
                    try
                    {
                        var abilityData = ability?.Data;
                        if (abilityData == null) continue;

                        if (abilityData.Weapon == null) continue;

                        // 2. Same policy as the analyzer
                        if (IsBarredFromFallback(abilityData, hpPercent)) continue;

                        if (CombatHelpers.IsGrenadeOrExplosive(abilityData))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Skipping {GetAbilityDisplayName(abilityData)}: IsGrenadeOrExplosive");
                            continue;
                        }

                        var bp = abilityData.Blueprint;
                        if (bp != null && !bp.CanTargetEnemies)
                        {
                            if (includeDangerousAoE && AbilityDatabase.IsDangerousAoE(abilityData))
                            {
                            }
                            else
                            {
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Skipping {GetAbilityDisplayName(abilityData)}: CanTargetEnemies=false");
                                continue;
                            }
                        }

                        List<string> reasons;
                        if (!IsAbilityAvailable(abilityData, out reasons))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Skipping {GetAbilityDisplayName(abilityData)}: {string.Join(", ", reasons)}");
                            continue;
                        }

                        if (CombatHelpers.IsPreferredWeaponType(abilityData, preference))
                        {
                            float range = GetAbilityRange(abilityData);
                            if (preferredAttack == null || range > preferredRange)
                            {
                                preferredAttack = abilityData;
                                preferredRange = range;
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Found preferred ({preference}) attack: {GetAbilityDisplayName(abilityData)} (range={range:F1})");
                            }
                        }
                        else if (fallbackAttack == null)
                        {
                            fallbackAttack = abilityData;
                        }
                    }
                    catch (Exception iterEx)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] FindAnyAttackAbility: skip ability due to {iterEx.GetType().Name}: {iterEx.Message}");
                    }
                }

                if (preferredAttack != null)
                {
                    return preferredAttack;
                }

                if (preference == RangePreference.PreferRanged)
                {
                    foreach (var ability in rawAbilities)
                    {
                        try
                        {
                            var abilityData = ability?.Data;
                            if (abilityData == null) continue;

                            if (abilityData.Weapon != null) continue;
                            if (!IsOffensiveAbility(abilityData)) continue;

                            if (abilityData.IsMelee) continue;

                            if (IsBarredFromFallback(abilityData, hpPercent)) continue;

                            List<string> reasons;
                            if (IsAbilityAvailable(abilityData, out reasons))
                            {
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Found ranged offensive ability (pref={preference}): {GetAbilityDisplayName(abilityData)}");
                                return abilityData;
                            }
                        }
                        catch (Exception iterEx)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] FindAnyAttackAbility psyker fallback: skip ability due to {iterEx.GetType().Name}: {iterEx.Message}");
                        }
                    }
                }

                if (fallbackAttack != null)
                {
                    if (preference == RangePreference.PreferRanged && fallbackAttack.IsMelee)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Skipping melee fallback (PreferRanged): {GetAbilityDisplayName(fallbackAttack)}");
                    }
                    else
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] No preferred weapon, using fallback: {GetAbilityDisplayName(fallbackAttack)}");
                        return fallbackAttack;
                    }
                }

                foreach (var ability in rawAbilities)
                {
                    try
                    {
                        var abilityData = ability?.Data;
                        if (abilityData == null) continue;

                        if (IsOffensiveAbility(abilityData))
                        {
                            if (preference == RangePreference.PreferRanged && abilityData.IsMelee) continue;

                            if (IsBarredFromFallback(abilityData, hpPercent)) continue;

                            List<string> reasons;
                            if (IsAbilityAvailable(abilityData, out reasons))
                            {
                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Found offensive ability as fallback: {GetAbilityDisplayName(abilityData)}");
                                return abilityData;
                            }
                        }
                    }
                    catch (Exception iterEx)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] FindAnyAttackAbility offensive fallback: skip ability due to {iterEx.GetType().Name}: {iterEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] FindAnyAttackAbility error");
            }

            return null;
        }

        public static bool IsSelfDamageBlockedAtHP(AbilityData ability, float hpPercent)
        {
            if (ability == null) return false;
            if (!IsSelfDamagingAbility(ability)) return false;
            return hpPercent < GetSelfDamageHPThreshold(ability);
        }

        /// <summary>
        /// The analyzer's attack policy for code that searches raw abilities: no HP costs below the threshold, no
        /// reloads, finishers, turn enders, multi-target abilities or familiar orders.
        /// </summary>
        private static bool IsBarredFromFallback(AbilityData ability, float hpPercent)
            => IsSelfDamageBlockedAtHP(ability, hpPercent) || CombatHelpers.ShouldExcludeFromAttack(ability, false);

        public static float GetSelfDamageHPThreshold(AbilityData ability)
        {
            float threshold = ability != null ? AbilityDatabase.GetHPThreshold(ability) : 0f;
            return threshold > 0f ? threshold : SC.SelfDamageDefaultHPThreshold;
        }

        public static RangePreference GetRangePreference(BaseUnitEntity unit)
        {
            if (unit == null) return RangePreference.Adaptive;
            try
            {
                var charSettings = ModSettings.Instance?.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);
                return charSettings?.RangePreference ?? RangePreference.Adaptive;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] GetRangePreference failed for {unit?.CharacterName}");
                return RangePreference.Adaptive;
            }
        }

        public static float GetAbilityAPCost(AbilityData ability)
        {
            if (ability == null) return 1f;
            try
            {
                // The game adds CostBonusAfterMinimum after its floor, so "free attack" effects
                // (e.g. Firearm Mastery, -100) yield negative costs like -99. The game spends that as free.
                return Math.Max(0, ability.CalculateActionPointCost());
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityAPCost failed for {ability?.Name}");
                return 1f;
            }
        }

        public static bool HasBonusUsage(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                bool hasAnyReason = false;
                bool onlyOnCooldown = true;
                foreach (var r in ability.GetUnavailabilityReasons())
                {
                    hasAnyReason = true;
                    if (r != AbilityData.UnavailabilityReasonType.IsOnCooldown &&
                        r != AbilityData.UnavailabilityReasonType.IsOnCooldownUntilEndOfCombat)
                    {
                        onlyOnCooldown = false;
                        break;
                    }
                }
                if (!hasAnyReason) return false;

                return onlyOnCooldown && ability.IsAvailable;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasBonusUsage failed for {ability?.Name}");
                return false;
            }
        }

        public static float GetEffectiveAPCost(AbilityData ability)
        {
            if (ability == null) return 1f;
            if (HasBonusUsage(ability)) return 0f;
            return GetAbilityAPCost(ability);
        }

        public static bool HasZeroAPAttack(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                var abilities = GetAvailableAbilities(unit);
                foreach (var ability in abilities)
                {
                    if (ability == null) continue;

                    bool isAttack = ability.Weapon != null ||
                                   IsOffensiveAbility(ability);
                    if (!isAttack) continue;

                    float cost = GetEffectiveAPCost(ability);
                    if (cost <= 0.01f)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] Found 0 AP attack: {ability.Name} (bonus={HasBonusUsage(ability)})");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasZeroAPAttack error");
            }

            return false;
        }

        public static List<AbilityData> GetZeroAPAttacks(BaseUnitEntity unit, RangePreference preference = RangePreference.Adaptive)
        {
            var result = new List<AbilityData>();
            if (unit == null) return result;

            try
            {
                float hpPercent = CombatCache.GetHPPercent(unit);
                var abilities = GetAvailableAbilities(unit);
                foreach (var ability in abilities)
                {
                    if (ability == null) continue;

                    bool isAttack = ability.Weapon != null ||
                                   IsOffensiveAbility(ability);
                    if (!isAttack) continue;
                    if (Data.FamiliarAbilities.IsMastiffCommand(ability)) continue;

                    if (IsSelfDamageBlockedAtHP(ability, hpPercent)) continue;

                    if (preference == RangePreference.PreferRanged && ability.IsMelee) continue;

                    float cost = GetEffectiveAPCost(ability);
                    if (cost <= 0.01f)
                    {
                        result.Add(ability);
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetZeroAPAttacks error");
            }

            return result;
        }

        public static bool CanAnyZeroAPAttackReachEnemy(BaseUnitEntity unit, float remainingMP)
        {
            if (unit == null) return false;

            try
            {
                var zeroAPAttacks = GetZeroAPAttacks(unit);
                if (zeroAPAttacks.Count == 0) return false;

                var enemies = GetEnemies(unit);
                if (enemies.Count == 0) return false;

                float movableTiles = remainingMP;  // Movement points are spent per cell, so MP is already in tiles

                foreach (var attack in zeroAPAttacks)
                {
                    int rangeTiles = GetAbilityRangeInTiles(attack);

                    foreach (var enemy in enemies)
                    {
                        float distTiles = GetDistanceInTiles(unit, enemy);

                        if (distTiles <= rangeTiles + movableTiles)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug(
                                $"[CombatAPI] 0AP attack {attack.Name} can reach {enemy.CharacterName} " +
                                $"(dist={distTiles:F1}, range={rangeTiles}, movable={movableTiles:F1})");
                            return true;
                        }
                    }
                }

                Log.Engine.Info($"[CombatAPI] No 0AP attack can reach any enemy (MP={remainingMP:F1}, movable={movableTiles:F1} tiles)");
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanAnyZeroAPAttackReachEnemy error");
                return true;
            }

            return false;
        }

        public static float GetAbilityMPCost(AbilityData ability)
        {
            if (ability == null) return 0f;
            try
            {
                if (ability.ClearMPAfterUse)
                {
                    return 999f;
                }

                return 0f;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityMPCost failed for {ability?.Name}");
                return 0f;
            }
        }

        public static bool AbilityClearsMPAfterUse(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                var cached = BlueprintCache.GetOrCache(ability);
                if (cached != null) return cached.ClearMPAfterUse;
                return ability.ClearMPAfterUse;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] AbilityClearsMPAfterUse failed for {ability?.Name}");
                return false;
            }
        }

        public static bool AbilityClearsMPAfterUse(AbilityData ability, BaseUnitEntity caster)
        {
            if (!AbilityClearsMPAfterUse(ability)) return false;
            try
            {
                if (caster?.Features?.DoNotResetMovementPointsOnAttacks ?? false)
                    return false;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] AbilityClearsMPAfterUse(caster) failed");
            }
            return true;
        }

        public static float GetGapCloserMPCost(BaseUnitEntity unit, Vector3 targetPosition)
        {
            if (unit == null) return float.MaxValue;

            try
            {
                var agent = unit.View?.MovementAgent;
                if (agent == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetGapCloserMPCost: agent is null");
                    return float.MaxValue;
                }

                var path = TurnBasedPathfindingService.Instance.FindPathChargeTB_Blocking(
                    agent,
                    unit.Position,
                    targetPosition,
                    false,  // ignoreBlockers
                    null    // targetEntity
                );

                if (path == null || path.path == null || path.path.Count < 2)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetGapCloserMPCost: invalid path (count={path?.path?.Count ?? 0})");
                    return float.MaxValue;
                }

                float mpCost = Math.Max(0, path.path.Count - 1);
                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetGapCloserMPCost: path={path.path.Count} tiles -> MP cost={mpCost}");
                return mpCost;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetGapCloserMPCost error");
                return float.MaxValue;
            }
        }

        public static float GetAbilityExpectedMPCost(AbilityData ability, BaseUnitEntity target = null)
        {
            if (ability == null) return 0f;

            try
            {
                if (ability.ClearMPAfterUse)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: ClearMPAfterUse -> MP cost=MAX");
                    return float.MaxValue;
                }

                var manageResources = ability.Blueprint?.GetComponent<WarhammerAbilityManageResources>();
                if (manageResources != null)
                {
                    if (manageResources.CostsMaximumMovePoints)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: CostsMaximumMovePoints -> MP cost=MAX");
                        return float.MaxValue;
                    }
                    if (manageResources.shouldSpendMovePoints > 0)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: shouldSpendMovePoints={manageResources.shouldSpendMovePoints}");
                        return manageResources.shouldSpendMovePoints;
                    }
                }

                if (ability.Blueprint?.IsMoveUnit == true && target != null)
                {
                    var caster = ability.Caster as BaseUnitEntity;
                    if (caster != null)
                    {
                        float mpCost = GetGapCloserMPCost(caster, target.Position);
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] {ability.Name}: IsMoveUnit -> MP cost={mpCost:F1}");
                        return mpCost;
                    }
                }

                return 0f;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityExpectedMPCost error");
                return 0f;
            }
        }

        public static bool HasActiveBuff(BaseUnitEntity unit, AbilityData ability)
        {
            if (unit == null || ability == null) return false;

            try
            {
                if (ability.Blueprint == null) return false;

                var runAction = BlueprintCache.GetCachedRunAction(ability.Blueprint);
                if (runAction?.Actions?.Actions != null)
                {
                    foreach (var action in runAction.Actions.Actions)
                    {
                        if (action is ContextActionApplyBuff applyBuff)
                        {
                            var buffBlueprint = applyBuff.Buff;
                            if (buffBlueprint == null) continue;

                            var existingBuff = unit.Buffs.GetBuff(buffBlueprint);
                            if (existingBuff != null)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasActiveBuff error");
            }

            return false;
        }

        public static int GetBuffRemainingRounds(BaseUnitEntity unit, AbilityData ability)
        {
            if (unit == null || ability?.Blueprint == null) return 0;

            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(ability.Blueprint);
                if (runAction?.Actions?.Actions != null)
                {
                    foreach (var action in runAction.Actions.Actions)
                    {
                        if (action is ContextActionApplyBuff applyBuff)
                        {
                            var buffBlueprint = applyBuff.Buff;
                            if (buffBlueprint == null) continue;

                            var existingBuff = unit.Buffs.GetBuff(buffBlueprint);
                            if (existingBuff != null)
                            {
                                if (existingBuff.IsPermanent)
                                    return -1;

                                return existingBuff.ExpirationInRounds;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetBuffRemainingRounds error");
            }

            return 0;
        }

        public static bool NeedsBuffRefresh(BaseUnitEntity unit, AbilityData ability, int refreshThreshold = 2)
        {
            int remaining = GetBuffRemainingRounds(unit, ability);

            if (remaining == -1)
                return false;

            return remaining <= refreshThreshold;
        }

        public static List<string> GetAllActiveBuffNames(BaseUnitEntity unit)
        {
            var result = new List<string>();
            if (unit?.Buffs == null) return result;

            try
            {
                foreach (var buff in unit.Buffs)
                {
                    string name = buff.Blueprint?.Name ?? buff.Name ?? "Unknown";
                    int remaining = buff.IsPermanent ? -1 : buff.ExpirationInRounds;
                    string durationStr = remaining == -1 ? "∞" : $"{remaining}R";
                    result.Add($"{name} ({durationStr})");
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAllActiveBuffNames error");
            }

            return result;
        }

        public static bool HasBuffOfType(BaseUnitEntity unit, string buffNameContains)
        {
            if (unit?.Buffs == null || string.IsNullOrEmpty(buffNameContains)) return false;

            try
            {
                foreach (var buff in unit.Buffs)
                {
                    string name = buff.Blueprint?.Name ?? buff.Name ?? "";
                    if (name.IndexOf(buffNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasBuffOfType error");
            }

            return false;
        }

        /// <summary>
        /// PlasmaOverheat_Buff (GUID: 0835dbc012334dd49f849fcc92e9f708) — Stacking: Rank
        /// </summary>
        public static int GetPlasmaOverheatRank(BaseUnitEntity unit)
        {
            if (unit?.Buffs == null) return 0;
            try
            {
                foreach (var buff in unit.Buffs)
                {
                    if (buff.Blueprint?.AssetGuid?.ToString() == "0835dbc012334dd49f849fcc92e9f708")
                        return buff.Rank;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetPlasmaOverheatRank error");
            }
            return 0;
        }

        /// <summary>
        /// AbilityData.Weapon → BlueprintItemWeapon.Family == WeaponFamily.Plasma
        /// </summary>
        public static bool IsPlasmaWeapon(AbilityData ability)
        {
            try
            {
                return ability?.Weapon?.Blueprint.Family == WeaponFamily.Plasma;
            }
            catch { return false; }
        }

        private static readonly HashSet<string> PreyAbilityGuids = new HashSet<string>
        {
            "b97c9e76f6ca46d3bb8ccd86baa9d7c9", // HuntDownThePrey (Bounty Hunter)
            "43ee13d74e824d07a0fa2a651c23df40", // ChoosePrey_Noble
        };

        public static bool IsMarkedAsPrey(BaseUnitEntity target)
        {
            if (target?.Buffs == null) return false;
            try
            {
                foreach (var buff in target.Buffs)
                {
                    var sourceAbility = buff?.Context?.SourceAbility;
                    if (sourceAbility == null) continue;
                    var guid = sourceAbility.AssetGuid?.ToString();
                    if (guid != null && PreyAbilityGuids.Contains(guid))
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsMarkedAsPrey error");
            }
            return false;
        }

        /// <summary>True if the unit carries any buff applied by the ability with this GUID (traced through buff.Context.SourceAbility).</summary>
        public static bool HasBuffFromAbility(BaseUnitEntity unit, string abilityGuid)
        {
            if (unit?.Buffs == null || string.IsNullOrEmpty(abilityGuid)) return false;
            try
            {
                foreach (var buff in unit.Buffs)
                {
                    var guid = buff?.Context?.SourceAbility?.AssetGuid?.ToString();
                    if (guid == abilityGuid) return true;
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] HasBuffFromAbility failed for {unit.CharacterName}");
            }
            return false;
        }

        /// <summary>
        /// 2) WarhammerDamageModifier — UnmodifiablePercentDamageModifier=0 or PercentDamageModifier≤-100
        /// 3) WarhammerModifyIncomingAttackDamage — PercentDamageModifier ≤ -100
        /// </summary>
        /// <summary>
        /// True when this attacker must not pick the target: the target is immune to the attacker's damage type, or it is
        /// a feeder the attacker is held back from while it still has food (TargetScorer.RefreshFeedHoldBack).
        /// </summary>
        public static bool IsTargetOffLimits(BaseUnitEntity target, BaseUnitEntity attacker)
        {
            if (target == null || attacker == null) return false;
            if (CompanionAI_v3.Analysis.TargetScorer.IsHeldBack(target, attacker)) return true;
            return IsTargetImmuneToDamage(target, attacker);
        }

        public static bool IsTargetImmuneToDamage(BaseUnitEntity target, BaseUnitEntity attacker)
        {
            if (target == null || attacker == null) return false;

            try
            {
                var weapon = attacker.Body?.PrimaryHand?.Weapon;
                if (weapon?.Blueprint?.DamageType == null) return false;

                var attackerDmgType = weapon.Blueprint.DamageType.Type;
                bool debugEnabled = Main.IsDebugEnabled;

                foreach (var fact in target.Facts.List)
                {
                    if (fact == null) continue;

                    foreach (var component in fact.SelectComponents<AddDamageTypeImmunity>())
                    {
                        if (component.Types.Contains(attackerDmgType))
                        {
                            if (debugEnabled)
                                Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} IMMUNE via AddDamageTypeImmunity ({attackerDmgType}, fact: {fact.Name})");
                            return true;
                        }
                    }

                    foreach (var component in fact.SelectComponents<WarhammerDamageModifier>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var unmodPct = component.UnmodifiablePercentDamageModifier;
                            if (unmodPct != null && unmodPct.Enabled)
                            {
                                int unmodValue = EvaluateContextValue(unmodPct, fact);
                                if (unmodValue != int.MaxValue && unmodValue == 0)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} IMMUNE via WarhammerDamageModifier.UnmodPctMul=0 (fact: {fact.Name})");
                                    return true;
                                }
                            }

                            var pctMod = component.PercentDamageModifier;
                            if (pctMod != null && pctMod.Enabled)
                            {
                                int pctValue = EvaluateContextValue(pctMod, fact);
                                if (pctValue != int.MaxValue && pctValue <= -100)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} IMMUNE via WarhammerDamageModifier.PctDmgMod={pctValue} (fact: {fact.Name})");
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }

                    // 3. WarhammerModifyIncomingAttackDamage — PctDmgMod ≤ -100
                    foreach (var component in fact.SelectComponents<WarhammerModifyIncomingAttackDamage>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var pctMod = component.PercentDamageModifier;
                            if (pctMod != null)
                            {
                                int pctValue = EvaluateContextValue(pctMod, fact);
                                if (pctValue != int.MaxValue && pctValue <= -100)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} IMMUNE via WarhammerModifyIncomingAttackDamage (PctDmgMod={pctValue}, fact: {fact.Name})");
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }

                    foreach (var component in fact.SelectComponents<WarhammerIncomingDamageNullifier>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var field = typeof(WarhammerIncomingDamageNullifier).GetField("m_NullifyChances",
                                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                            if (field != null)
                            {
                                var nullifyCV = field.GetValue(component) as Kingmaker.UnitLogic.Mechanics.ContextValue;
                                if (nullifyCV != null)
                                {
                                    int chances = EvaluateContextValue(nullifyCV, fact);
                                    if (chances != int.MaxValue)
                                    {
                                        chances = Math.Max(Math.Min(chances, 100), 0);
                                        if (chances <= 0)
                                        {
                                            if (debugEnabled)
                                                Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} IMMUNE via WarhammerIncomingDamageNullifier (DmgChance=0%, fact: {fact.Name})");
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }

            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsTargetImmuneToDamage error");
            }
            return false;
        }

        public static bool IsTargetUnconditionallyImmune(BaseUnitEntity target)
        {
            if (target == null) return false;

            try
            {
                bool debugEnabled = Main.IsDebugEnabled;

                foreach (var fact in target.Facts.List)
                {
                    if (fact == null) continue;

                    foreach (var component in fact.SelectComponents<WarhammerDamageModifier>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var unmodPct = component.UnmodifiablePercentDamageModifier;
                            if (unmodPct != null && unmodPct.Enabled)
                            {
                                int unmodValue = EvaluateContextValue(unmodPct, fact);
                                if (unmodValue != int.MaxValue && unmodValue == 0)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} UNCONDITIONALLY IMMUNE via WarhammerDamageModifier.UnmodPctMul=0 (fact: {fact.Name})");
                                    return true;
                                }
                            }

                            var pctMod = component.PercentDamageModifier;
                            if (pctMod != null && pctMod.Enabled)
                            {
                                int pctValue = EvaluateContextValue(pctMod, fact);
                                if (pctValue != int.MaxValue && pctValue <= -100)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} UNCONDITIONALLY IMMUNE via WarhammerDamageModifier.PctDmgMod={pctValue} (fact: {fact.Name})");
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }

                    // 3. WarhammerModifyIncomingAttackDamage — PctDmgMod ≤ -100
                    foreach (var component in fact.SelectComponents<WarhammerModifyIncomingAttackDamage>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var pctMod = component.PercentDamageModifier;
                            if (pctMod != null)
                            {
                                int pctValue = EvaluateContextValue(pctMod, fact);
                                if (pctValue != int.MaxValue && pctValue <= -100)
                                {
                                    if (debugEnabled)
                                        Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} UNCONDITIONALLY IMMUNE via WarhammerModifyIncomingAttackDamage (PctDmgMod={pctValue}, fact: {fact.Name})");
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }

                    // 4. WarhammerIncomingDamageNullifier — DamageChance = 0%
                    foreach (var component in fact.SelectComponents<WarhammerIncomingDamageNullifier>())
                    {
                        if (!IsUnconditionalModifier(component)) continue;
                        try
                        {
                            var field = typeof(WarhammerIncomingDamageNullifier).GetField("m_NullifyChances",
                                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                            if (field != null)
                            {
                                var nullifyCV = field.GetValue(component) as Kingmaker.UnitLogic.Mechanics.ContextValue;
                                if (nullifyCV != null)
                                {
                                    int chances = EvaluateContextValue(nullifyCV, fact);
                                    if (chances != int.MaxValue)
                                    {
                                        chances = Math.Max(Math.Min(chances, 100), 0);
                                        if (chances <= 0)
                                        {
                                            if (debugEnabled)
                                                Log.Engine.Debug($"[CombatAPI] ★ {target.CharacterName} UNCONDITIONALLY IMMUNE via WarhammerIncomingDamageNullifier (DmgChance=0%, fact: {fact.Name})");
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsTargetUnconditionallyImmune error");
            }
            return false;
        }

        /// <summary>
        /// Reads a ContextValue that is fixed in the blueprint; any value the game resolves at attack time is
        /// unknown here and returns int.MaxValue.
        /// </summary>
        private static int EvaluateContextValue(Kingmaker.UnitLogic.Mechanics.ContextValue cv, EntityFact fact)
        {
            if (cv == null) return int.MaxValue;
            if (cv.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple)
                return cv.Value;

            // Every other value type is resolved by the game during an actual attack (rank, shared values,
            // caster/target properties). Outside one, ContextValue.Calculate returns 0 for Rank, and a property
            // that needs the attack's target throws inside PropertyCalculator, which logs a stack trace and
            // returns 0. A 0 here reads as "damage multiplier 0" = immune, so the value is reported as unknown.
            return int.MaxValue;
        }

        /// <summary>
        ///
        /// - WarhammerDamageModifier: public
        /// - WarhammerModifyIncomingAttackDamage: protected
        /// - WarhammerIncomingDamageNullifier: private
        /// </summary>
        private static bool IsUnconditionalModifier(object component)
        {
            if (component == null) return false;
            try
            {
                System.Reflection.FieldInfo field = null;
                var current = component.GetType();
                while (field == null && current != null && current != typeof(object))
                {
                    field = current.GetField("Restrictions",
                        System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.DeclaredOnly);
                    current = current.BaseType;
                }

                if (field == null) return true;

                var restrictions = field.GetValue(component)
                    as Kingmaker.Designers.Mechanics.Facts.Restrictions.RestrictionCalculator;
                if (restrictions == null) return true;

                var prop = restrictions.Property;
                return prop == null || prop.Empty;
            }
            catch
            {
                return false;
            }
        }

        public static bool CanMeleeAttackCausePush(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                var weapon = unit.Body?.PrimaryHand?.Weapon;
                if (weapon?.Blueprint != null)
                {
                    var onHitEffect = weapon.Blueprint.OnHitActions;
                    var actionList = onHitEffect?.OnHitActions;
                    if (actionList?.Actions != null)
                    {
                        foreach (var action in actionList.Actions)
                        {
                            if (action is ContextActionPush)
                                return true;
                        }
                    }
                }

                if (unit.Facts.HasComponent<ForceMoveTriggerInitiator>(null))
                    return true;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanMeleeAttackCausePush error");
            }
            return false;
        }

        public static bool HasFreeUltimateBuff(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                return unit.Facts.HasComponent<WarhammerFreeUltimateBuff>(null);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        ///
        /// </summary>
        public static bool HasWeaponSwitchBonusAttack(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                return unit.Facts.HasComponent<WeaponSetChangedTrigger>(null);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsUltimateAbility(AbilityData ability)
        {
            if (ability?.Blueprint == null) return false;
            return ability.Blueprint.IsHeroicAct || ability.Blueprint.IsDesperateMeasure;
        }

        /// <summary>
        /// True once the unit has cast its Heroic Act or Desperate Measure: the game marks it with HeroicActBuff until
        /// combat ends (the same buff is the Raven master's Overcharge).
        /// </summary>
        public static bool HasSpentHeroicAct(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            var heroicBuff = Kingmaker.Game.Instance?.BlueprintRoot?.WarhammerRoot?.MomentumRoot?.HeroicActBuff;
            return heroicBuff != null && (unit.Facts?.Contains(heroicBuff) ?? false);
        }

        /// <summary>Party Momentum a Heroic Act needs (the game's HeroicActThreshold, 175 by default).</summary>
        public static int GetHeroicActThreshold()
        {
            return Kingmaker.Game.Instance?.BlueprintRoot?.WarhammerRoot?.MomentumRoot?.HeroicActThreshold ?? 175;
        }

        /// <summary>Current Momentum of the unit's momentum group (the party pool for companions), or -1 if it has none.</summary>
        public static int GetMomentum(BaseUnitEntity unit)
        {
            if (unit == null) return -1;
            try
            {
                var group = Kingmaker.Game.Instance?.TurnController?.MomentumController?.GetGroup(unit);
                return group?.Momentum ?? -1;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] GetMomentum failed for {unit.CharacterName}");
                return -1;
            }
        }

        /// <summary>
        ///
        /// - SelfBuff(Personal): Steady Superiority, Carnival of Misery, Overcharge,
        ///   Firearm Mastery, Unyielding Guard, Daring Breach
        /// </summary>
        public enum UltimateTargetType
        {
            Unknown,
            SelfBuff,
            ImmediateAttack,
            AllyBuff,
            AreaEffect
        }

        public static UltimateTargetType ClassifyUltimateTarget(AbilityData ability)
        {
            if (ability?.Blueprint == null) return UltimateTargetType.Unknown;

            var bp = ability.Blueprint;

            if (bp.CanTargetEnemies)
                return UltimateTargetType.ImmediateAttack;

            if (bp.CanTargetPoint && !bp.CanTargetSelf)
                return UltimateTargetType.AreaEffect;

            if (bp.CanTargetFriends && !bp.CanTargetSelf)
                return UltimateTargetType.AllyBuff;

            //    Steady Superiority, Carnival, Overcharge, Firearm Mastery,
            if (bp.CanTargetSelf)
                return UltimateTargetType.SelfBuff;

            return UltimateTargetType.Unknown;
        }

        public struct UltimateInfo
        {
            public UltimateTargetType TargetType;
            public bool IsHeroicAct;
            public bool IsDesperateMeasure;
            public bool IsAoE;
            public float AoERadius;
            public bool CanTargetSelf;
            public bool CanTargetFriends;
            public bool CanTargetEnemies;
            public bool CanTargetPoint;
            public bool NotOffensive;
            public string EffectOnAlly;
            public string EffectOnEnemy;
        }

        public static UltimateInfo GetUltimateInfo(AbilityData ability)
        {
            var info = new UltimateInfo { TargetType = UltimateTargetType.Unknown };
            if (ability?.Blueprint == null) return info;

            var bp = ability.Blueprint;

            info.TargetType = ClassifyUltimateTarget(ability);
            info.IsHeroicAct = bp.IsHeroicAct;
            info.IsDesperateMeasure = bp.IsDesperateMeasure;
            info.IsAoE = bp.IsAoE || bp.IsAoEDamage;
            info.AoERadius = GetAoERadius(ability);
            info.CanTargetSelf = bp.CanTargetSelf;
            info.CanTargetFriends = bp.CanTargetFriends;
            info.CanTargetEnemies = bp.CanTargetEnemies;
            info.CanTargetPoint = bp.CanTargetPoint;
            info.NotOffensive = bp.NotOffensive;
            info.EffectOnAlly = bp.EffectOnAlly.ToString();
            info.EffectOnEnemy = bp.EffectOnEnemy.ToString();

            return info;
        }

        #endregion
    }
}
