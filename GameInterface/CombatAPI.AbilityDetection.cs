using System;
using System.Collections.Generic;
using Kingmaker;                                                  // Game.Instance
using Kingmaker.AI;                                               // AiBrainHelper.IsThreatningArea
using Kingmaker.Controllers;                                      // AreaEffectsController.CheckInertWarpEffect
using Kingmaker.ElementsSystem;                                   // ActionList
using Kingmaker.EntitySystem.Entities;                            // BaseUnitEntity
using Kingmaker.Pathfinding;                                      // CustomGridNodeBase, GetNearestNodeXZ
using Kingmaker.UnitLogic.Abilities;                              // AbilityData, AbilityRange
using Kingmaker.UnitLogic.Abilities.Blueprints;                   // BlueprintAbility extensions
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;       // AreaEffectEntity, AbilityAreaEffectRunAction, AbilityAreaEffectBuff
using Kingmaker.UnitLogic.Mechanics.Actions;                      // ContextActionDealDamage, ContextActionOnContextCaster
using Kingmaker.UnitLogic.Mechanics.Components;                   // AddFactContextActions
using Kingmaker.Mechanics.Actions;                                // ContextActionApplyDOT
using Kingmaker.Designers.Mechanics.Facts;
using UnityEngine;                                                // Vector3
using CompanionAI_v3.Data;                                        // AbilityDatabase, AbilityClassificationData
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Ability Type Detection


        public static bool IsDefensiveStanceAbility(AbilityData ability)
        {
            return AbilityDatabase.IsDefensiveStance(ability);
        }

        /// <summary>
        /// The game's own Heroic Act flag. AbilityDatabase can file a Heroic Act under another timing
        /// (Daring Breach is PostFirstAction there), so code that must find every Heroic Act uses this.
        /// </summary>
        public static bool IsHeroicActAbility(AbilityData ability)
        {
            return ability?.Blueprint?.IsHeroicAct == true;
        }

        public static bool IsRighteousFuryAbility(AbilityData ability)
        {
            return AbilityDatabase.IsRighteousFury(ability);
        }

        /// <summary>
        /// - Circle AOE (AbilityTargetsAround): AoERadius
        /// </summary>
        public static float GetAbilityRange(AbilityData ability)
        {
            if (ability == null) return 0f;

            try
            {
                var bp = ability.Blueprint;
                if (bp == null) return 0f;

                var patternSettings = bp.PatternSettings;
                if (patternSettings != null)
                {
                    int patternRadius = patternSettings.Pattern?.Radius ?? 0;
                    if (patternRadius > 0)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetAbilityRange: {bp.name} is Pattern AOE, Radius={patternRadius}");
                        return patternRadius;
                    }
                }

                int aoERadius = bp.AoERadius;
                if (aoERadius > 0)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetAbilityRange: {bp.name} is Circle AOE, Radius={aoERadius}");
                    return aoERadius;
                }

                int baseRange = bp.GetRange();

                if (baseRange >= 0)
                {
                    // Personal(0), Touch(1), Unlimited(100000), Custom(CustomRange)
                    if (baseRange == 0) return 0f;
                    if (baseRange >= 100000) return 100f;  // Unlimited
                    return baseRange;
                }

                if (ability.Weapon != null)
                {
                    return ability.Weapon.AttackRange;
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetAbilityRange: {bp.name} has weapon-type range but no weapon — fallback to melee range");
                return GridCellSize * 2;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityRange error");
                return GridCellSize * 2;
            }
        }

        public static bool IsUnlimitedRange(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var bp = ability.Blueprint;
                if (bp == null) return false;

                if (bp.PatternSettings != null)
                {
                    int patternRadius = bp.PatternSettings.Pattern?.Radius ?? 0;
                    if (patternRadius > 0) return false;
                }

                if (bp.AoERadius > 0) return false;

                return bp.Range == AbilityRange.Unlimited;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsUnlimitedRange failed for {ability?.Name}");
                return false;
            }
        }

        public static bool CanReachTargetFromPosition(AbilityData ability, Vector3 fromPosition, BaseUnitEntity target)
        {
            if (ability == null || target == null) return false;

            try
            {
                var fromNode = fromPosition.GetNearestNodeXZ() as Kingmaker.Pathfinding.CustomGridNodeBase;
                if (fromNode == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CanReachFromPos: Node lookup failed, allowing");
                    return true;
                }

                bool canTarget = CanTargetFromPosition(ability, fromNode, target, out string reason);

                if (Main.IsDebugEnabled)
                {
                    if (!canTarget)
                        Log.Engine.Debug($"[CombatAPI] CanReachFromPos: {ability.Name} -> {target.CharacterName}, BLOCKED: {reason}");
                    else
                        Log.Engine.Debug($"[CombatAPI] CanReachFromPos: {ability.Name} -> {target.CharacterName}, OK");
                }

                return canTarget;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanReachTargetFromPosition error");
                return true;
            }
        }

        #endregion

        #region Ability Type Detection API (v3.5.73)

        public class AbilityTypeInfo
        {
            public bool IsBurst { get; set; }
            public bool IsScatter { get; set; }
            public bool IsSingleShot { get; set; }
            public bool IsAoE { get; set; }
            public bool IsCharge { get; set; }
            public bool IsMelee { get; set; }
            public bool IsRanged { get; set; }

            public bool IsPattern { get; set; }
            public Kingmaker.Blueprints.PatternType? PatternType { get; set; }
            public float PatternRadius { get; set; }
            public float PatternAngle { get; set; }

            public bool IsWeaponAbility { get; set; }

            public Data.AttackCategory Category => CalculateCategory();

            private Data.AttackCategory CalculateCategory()
            {
                if (IsCharge) return Data.AttackCategory.GapCloser;
                if (IsAoE || IsPattern) return Data.AttackCategory.AoE;
                if (IsScatter) return Data.AttackCategory.Scatter;
                if (IsBurst) return Data.AttackCategory.Burst;
                if (IsSingleShot) return Data.AttackCategory.SingleTarget;
                return Data.AttackCategory.Normal;
            }
        }

        private static Dictionary<string, AbilityTypeInfo> AbilityTypeCache = new Dictionary<string, AbilityTypeInfo>();

        public static AbilityTypeInfo GetAbilityTypeInfo(AbilityData ability)
        {
            if (ability == null) return new AbilityTypeInfo();

            try
            {
                var guid = ability.Blueprint?.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(guid) && AbilityTypeCache.TryGetValue(guid, out var cached))
                    return cached;

                var info = new AbilityTypeInfo
                {
                    IsBurst = ability.IsBurstAttack,
                    IsScatter = ability.IsScatter,
                    IsSingleShot = ability.IsSingleShot,
                    IsAoE = ability.IsAOE,
                    IsCharge = ability.IsCharge,
                    IsMelee = ability.IsMelee,
                    IsRanged = !ability.IsMelee,
                    IsWeaponAbility = ability.Weapon != null,
                };

                var patternInfo = GetPatternInfo(ability);
                if (patternInfo != null && patternInfo.IsValid)
                {
                    info.IsPattern = true;
                    info.PatternType = patternInfo.Type;
                    info.PatternRadius = patternInfo.Radius;
                    info.PatternAngle = patternInfo.Angle;
                }

                if (!string.IsNullOrEmpty(guid))
                    AbilityTypeCache[guid] = info;

                return info;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAbilityTypeInfo error");
                return new AbilityTypeInfo();
            }
        }

        public static bool IsBurstAttack(AbilityData ability)
            => ability?.IsBurstAttack ?? false;

        public static bool IsScatterAttack(AbilityData ability)
            => ability?.IsScatter ?? false;

        public static bool IsChargeAbility(AbilityData ability)
            => ability?.IsCharge ?? false;

        public static Data.AttackCategory GetAttackCategory(AbilityData ability)
            => GetAbilityTypeInfo(ability).Category;

        public static void ClearAbilityTypeCache()
        {
            AbilityTypeCache.Clear();
            Log.Engine.Debug("[CombatAPI] AbilityType cache cleared");
        }

        #endregion

        #region Ability Classification Data (v3.7.73)

        private static Dictionary<string, AbilityClassificationData> ClassificationCache = new Dictionary<string, AbilityClassificationData>();

        public static AbilityClassificationData GetClassificationData(AbilityData ability)
        {
            if (ability == null) return new AbilityClassificationData();

            try
            {
                var guid = ability.Blueprint?.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(guid) && ClassificationCache.TryGetValue(guid, out var cached))
                    return cached;

                var bp = ability.Blueprint;
                if (bp == null) return new AbilityClassificationData();

                var data = new AbilityClassificationData
                {
                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    Tag = bp.AbilityTag,
                    ParamsSource = bp.AbilityParamsSource,
                    SpellDescriptor = bp.SpellDescriptor,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    AttackType = bp.AttackType,
                    IsMelee = ability.IsMelee,
                    IsRanged = !ability.IsMelee,
                    IsScatter = ability.IsScatter,
                    IsBurst = ability.IsBurstAttack,
                    IsSingleShot = ability.IsSingleShot,
                    IsAoE = ability.IsAOE,
                    IsCharge = ability.IsCharge,
                    IsMoveUnit = bp.IsMoveUnit,
                    BurstCount = ability.BurstAttacksCount,
                    AoERadius = bp.AoERadius,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    Range = bp.Range,
                    RangeCells = (int)GetAbilityRange(ability),
                    MinRangeCells = bp.MinRange,
                    CustomRange = bp.CustomRange,
                    CanTargetEnemies = bp.CanTargetEnemies,
                    CanTargetFriends = bp.CanTargetFriends,
                    CanTargetSelf = bp.CanTargetSelf,
                    CanTargetPoint = bp.CanTargetPoint,
                    CanTargetDead = bp.CanCastToDeadTarget,
                    AoETargets = bp.AoETargets,
                    NeedLoS = true,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    EffectOnAlly = bp.EffectOnAlly,
                    EffectOnEnemy = bp.EffectOnEnemy,
                    NotOffensive = bp.NotOffensive,
                    IsWeaponAbility = bp.IsWeaponAbility,
                    IsPsykerAbility = bp.IsPsykerAbility,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    IsHeroicAct = bp.IsHeroicAct,
                    IsDesperateMeasure = bp.IsDesperateMeasure,
                    IsMomentum = bp.IsMomentum,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    APCost = bp.ActionPointCost,
                    IsFreeAction = ability.IsFreeAction,

                    // ═══════════════════════════════════════════════════════════════
                    // ═══════════════════════════════════════════════════════════════
                    UsingInThreateningArea = (int)bp.UsingInThreateningArea,
                };

                var patternInfo = GetPatternInfo(ability);
                if (patternInfo != null && patternInfo.IsValid)
                {
                    data.PatternType = patternInfo.Type.ToString();
                }

                if (!string.IsNullOrEmpty(guid))
                    ClassificationCache[guid] = data;

                return data;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetClassificationData error");
                return new AbilityClassificationData();
            }
        }

        public static void ClearClassificationCache()
        {
            ClassificationCache.Clear();
            Log.Engine.Debug("[CombatAPI] Classification cache cleared");
        }

        public static void ClearAllAbilityCaches()
        {
            ClearAbilityTypeCache();
            ClearClassificationCache();
            Log.Engine.Debug("[CombatAPI] All ability caches cleared");
        }

        #endregion

        #region Damaging AoE Detection (v3.9.70)

        private static readonly Dictionary<string, bool> _damagingAoECache = new Dictionary<string, bool>();

        public static bool IsUnitInDamagingAoE(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                foreach (var areaEffect in Game.Instance.State.AreaEffects)
                {
                    if (areaEffect == null) continue;

                    if (AiBrainHelper.IsThreatningArea(areaEffect, unit))
                    {
                        if (areaEffect.Contains(unit))
                            return true;
                        continue;
                    }

                    var caster = areaEffect.Context?.MaybeCaster;
                    if (caster != null && !caster.IsEnemy(unit))
                        continue;

                    if (HasDamagingComponents(areaEffect) && areaEffect.Contains(unit))
                    {
                        if (Main.IsDebugEnabled)
                            Log.Engine.Debug($"[CombatAPI] ★ Damaging AoE detected via fallback: {areaEffect.Blueprint?.name ?? "unknown"} (caster={(caster != null ? "enemy" : "null/environmental")})");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsUnitInDamagingAoE error");
            }

            return false;
        }

        public static bool IsPositionInDamagingAoE(Vector3 position, BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                foreach (var areaEffect in Game.Instance.State.AreaEffects)
                {
                    if (areaEffect == null) continue;

                    if (AiBrainHelper.IsThreatningArea(areaEffect, unit))
                    {
                        if (areaEffect.Contains(position))
                            return true;
                        continue;
                    }

                    var caster = areaEffect.Context?.MaybeCaster;
                    if (caster != null && !caster.IsEnemy(unit))
                        continue;

                    if (HasDamagingComponents(areaEffect) && areaEffect.Contains(position))
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsPositionInDamagingAoE error");
            }

            return false;
        }

        private static bool HasDamagingComponents(AreaEffectEntity areaEffect)
        {
            var blueprint = areaEffect?.Blueprint;
            if (blueprint == null) return false;

            string bpId = blueprint.AssetGuid?.ToString();
            if (bpId != null && _damagingAoECache.TryGetValue(bpId, out bool cached))
                return cached;

            bool isDamaging = false;

            foreach (var component in blueprint.ComponentsArray)
            {
                if (component == null) continue;

                if (component is AbilityAreaEffectRunAction runAction)
                {
                    if (ContainsDamageAction(runAction.UnitEnter) ||
                        ContainsDamageAction(runAction.UnitExit) ||
                        ContainsDamageAction(runAction.UnitMove) ||
                        ContainsDamageAction(runAction.Round))
                    {
                        isDamaging = true;
                        break;
                    }
                }

                if (component is AbilityAreaEffectBuff buffComponent)
                {
                    var buff = buffComponent.Buff;
                    if (buff != null)
                    {
                        foreach (var buffComp in buff.ComponentsArray)
                        {
                            if (buffComp is AddFactContextActions contextActions)
                            {
                                if (ContainsDamageAction(contextActions.Activated) ||
                                    ContainsDamageAction(contextActions.NewRound) ||
                                    ContainsDamageAction(contextActions.RoundEnd))
                                {
                                    isDamaging = true;
                                    break;
                                }
                            }
                        }
                        if (isDamaging) break;
                    }
                }
            }

            if (bpId != null)
                _damagingAoECache[bpId] = isDamaging;

            return isDamaging;
        }

        private static bool ContainsDamageAction(ActionList actionList)
        {
            if (actionList?.Actions == null) return false;
            foreach (var action in actionList.Actions)
            {
                if (action is ContextActionDealDamage)
                    return true;
            }
            return false;
        }

        public static void ClearDamagingAoECache()
        {
            _damagingAoECache.Clear();
            _selfHarmRunActionCache.Clear();
            _lastHazardCheckUnit = null;
        }


        private static readonly Dictionary<string, bool> _selfHarmRunActionCache = new Dictionary<string, bool>();

        public static bool IsSelfDamagingAbility(AbilityData ability)
        {
            var bp = ability?.Blueprint;
            if (bp == null) return false;

            try
            {
                var components = bp.ComponentsArray;
                if (components != null)
                {
                    foreach (var component in components)
                    {
                        if (!(component is AbilityResourceWounds woundsCost)) continue;
                        var caster = ability.Caster;
                        bool healsInstead = caster?.Facts != null
                            && woundsCost.HealInsteadOfDamageFact != null
                            && caster.Facts.Contains(woundsCost.HealInsteadOfDamageFact);
                        if (!healsInstead) return true;
                    }
                }

                return HasCasterScopedHarmRunAction(bp, ability);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] IsSelfDamagingAbility scan failed");
                return false;
            }
        }

        private static bool HasCasterScopedHarmRunAction(BlueprintAbility bp, AbilityData ability)
        {
            string bpId = bp.AssetGuid?.ToString();
            if (bpId != null && _selfHarmRunActionCache.TryGetValue(bpId, out bool cached))
                return cached;

            bool result = false;
            var runAction = BlueprintCache.GetCachedRunAction(bp);
            if (runAction?.Actions != null)
            {
                bool selfOnlyTarget = bp.CanTargetSelf && !bp.CanTargetEnemies
                    && !bp.CanTargetFriends && !ability.IsAOE;
                result = ContainsCasterScopedHarm(runAction.Actions, selfOnlyTarget);
            }

            if (bpId != null) _selfHarmRunActionCache[bpId] = result;
            return result;
        }

        private static bool ContainsCasterScopedHarm(ActionList actionList, bool casterScope)
        {
            if (actionList?.Actions == null) return false;
            foreach (var action in actionList.Actions)
            {
                if (action == null) continue;
                if (casterScope && (action is ContextActionDealDamage || action is ContextActionApplyDOT))
                    return true;
                if (action is ContextActionOnContextCaster onCaster
                    && ContainsCasterScopedHarm(onCaster.Actions, true))
                    return true;
            }
            return false;
        }

        // ── Unified Hazard Zone Detection ──

        private static BaseUnitEntity _lastHazardCheckUnit;
        private static bool _lastHazardCheckIsPsychic;

        public static bool IsPositionInHazardZone(Vector3 position, BaseUnitEntity unit)
        {
            if (IsPositionInDamagingAoE(position, unit)) return true;

            if (unit != _lastHazardCheckUnit)
            {
                _lastHazardCheckUnit = unit;
                _lastHazardCheckIsPsychic = HasPsychicAbilities(unit);
            }
            if (_lastHazardCheckIsPsychic && IsPositionInPsychicNullZone(position)) return true;

            return false;
        }

        public static bool IsUnitInHazardZone(BaseUnitEntity unit)
        {
            if (IsUnitInDamagingAoE(unit)) return true;
            if (HasPsychicAbilities(unit) && IsUnitInPsychicNullZone(unit)) return true;
            return false;
        }

        public static bool IsUnitInPsychicNullZone(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                var node = (CustomGridNodeBase)(Pathfinding.GraphNode)unit.CurrentNode;
                if (node == null) return false;
                return AreaEffectsController.CheckInertWarpEffect(node);
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsUnitInPsychicNullZone error");
                return false;
            }
        }

        public static bool IsPositionInPsychicNullZone(Vector3 position)
        {
            try
            {
                foreach (var areaEffect in Game.Instance.State.AreaEffects)
                {
                    if (areaEffect == null) continue;
                    if (areaEffect.Blueprint.HasInertWarpEffect && areaEffect.Contains(position))
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsPositionInPsychicNullZone error");
            }
            return false;
        }

        public static bool HasPsychicAbilities(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                var abilities = unit.Abilities;
                if (abilities == null) return false;
                foreach (var ability in abilities.RawFacts)
                {
                    if (ability?.Blueprint?.IsPsykerAbility == true)
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] HasPsychicAbilities failed for {unit?.CharacterName}");
            }
            return false;
        }

        #endregion
    }
}
