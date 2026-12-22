using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Controllers;                          // AreaEffectsController
using Kingmaker.EntitySystem.Entities;                // BaseUnitEntity
using Kingmaker.Pathfinding;                          // CustomGridNodeBase
using Kingmaker.UnitLogic.Abilities;                  // AbilityData
using Kingmaker.UnitLogic.Abilities.Blueprints;       // BlueprintAbility
using Kingmaker.UnitLogic.Buffs.Components;           // WarhammerAbilityRestriction, WarhammerFreeUltimateBuff
using Kingmaker.Utility;                              // TargetWrapper
using Kingmaker.View.Covers;                          // LosCalculations
using CompanionAI_v3.Data;                            // AbilityDatabase, AbilityTiming
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Ability Checks

        public static bool CanUseAbilityOn(AbilityData ability, TargetWrapper target, out string reason)
        {
            reason = null;

            if (ability == null || target == null)
            {
                reason = "Null ability or target";
                return false;
            }

            try
            {
                if (ability.IsRestricted)
                {
                    reason = GetRestrictionReason(ability);
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CanUseAbilityOn: {ability.Name} IsRestricted=true - {reason}");
                    return false;
                }

                if (IsAllyHittingAbilityUnsafe(ability, out reason))
                    return false;

                AbilityData.UnavailabilityReasonType? unavailableReason;
                bool canTarget = ability.CanTarget(target, out unavailableReason);

                if (!canTarget && unavailableReason.HasValue)
                {
                    reason = unavailableReason.Value.ToString();
                    return false;
                }

                var caster = ability.Caster as BaseUnitEntity;
                var targetEntity = target.Entity as BaseUnitEntity;

                if (canTarget && caster != null && targetEntity != null && targetEntity.IsEnemy(caster)
                    && IsImmuneToAllAppliedEffects(ability, targetEntity))
                {
                    reason = "TargetImmuneToEffects";
                    return false;
                }

                if (caster != null && targetEntity != null)
                {
                    var casterNode = caster.CurrentUnwalkableNode;
                    var targetNode = targetEntity.CurrentUnwalkableNode;

                    if (casterNode != null && targetNode != null)
                    {
                        int distance;
                        LosCalculations.CoverType coverType;

                        bool canTargetFromNode = ability.CanTargetFromNode(
                            casterNode, targetNode, target, out distance, out coverType);

                        if (!canTargetFromNode)
                        {
                            bool hasLos = coverType != LosCalculations.CoverType.Invisible;
                            reason = hasLos ? "OutOfRange" : "NoLineOfSight";
                            return false;
                        }
                    }
                }

                return canTarget;
            }
            catch (Exception ex)
            {
                reason = $"Exception: {ex.Message}";
                return false;
            }
        }

        public static bool MeetsCasterFactRequirements(AbilityData ability, out string reason)
        {
            reason = null;
            if (ability == null) return true;

            try
            {
                // - CombatStateRestriction (InCombatOnly/NotInCombatOnly)
                // - InterruptionAbilityRestrictions
                // - WeaponReloadLogic
                // - UsingInThreateningArea
                // - ConcussionEffect
                if (ability.IsRestricted)
                {
                    reason = GetRestrictionReason(ability);
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] IsRestricted=true for {ability.Name}: {reason}");
                    return false;
                }

                if (!ability.IsAvailable)
                {
                    reason = GetUnavailabilityReason(ability);
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] IsAvailable=false for {ability.Name}: {reason}");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] MeetsCasterFactRequirements error for {ability?.Name}");
                return true;
            }
        }

        private static string GetRestrictionReason(AbilityData ability)
        {
            var reasons = new List<string>();

            try
            {
                var bp = ability.Blueprint;
                var caster = ability.Caster;
                var unitCaster = caster as BaseUnitEntity;

                // Check 2: CombatStateRestriction
                if (bp.CombatStateRestriction == BlueprintAbility.CombatStateRestrictionType.InCombatOnly && !caster.IsInCombat)
                    reasons.Add("InCombatOnly but not in combat");
                if (bp.CombatStateRestriction == BlueprintAbility.CombatStateRestrictionType.NotInCombatOnly && caster.IsInCombat)
                    reasons.Add("NotInCombatOnly but in combat");


                // Check 4: CasterRestrictions
                foreach (var restriction in bp.CasterRestrictions)
                {
                    if (!restriction.IsCasterRestrictionPassed(caster))
                    {
                        var text = restriction.GetAbilityCasterRestrictionUIText(caster);
                        reasons.Add($"CasterRestriction: {restriction.GetType().Name}: {text}");
                    }
                }

                // Check 6: UsingInThreateningArea
                if (unitCaster?.CombatState != null && unitCaster.CombatState.IsEngaged)
                {
                    if (ability.UsingInThreateningArea == BlueprintAbility.UsingInThreateningAreaType.CannotUse)
                        reasons.Add("CannotUse in threatening area (engaged)");
                }

                if (unitCaster != null)
                {
                    try
                    {
                        var node = (CustomGridNodeBase)(Pathfinding.GraphNode)unitCaster.CurrentNode;
                        if (node != null)
                        {
                            if (!bp.IsWeaponAbility && AreaEffectsController.CheckConcussionEffect(node))
                                reasons.Add("ConcussionEffect (weapon-only zone)");
                            if (bp.IsWeaponAbility && AreaEffectsController.CheckCantAttackEffect(node))
                                reasons.Add("CantAttackEffect (no weapon zone)");
                            if (bp.IsPsykerAbility && AreaEffectsController.CheckInertWarpEffect(node))
                                reasons.Add("InertWarpEffect (psychic null zone)");
                        }
                    }
                    catch { }
                }

                // Check 11: Blueprint.Restrictions (IAbilityRestriction[])
                try
                {
                    foreach (var restriction in bp.Restrictions)
                    {
                        if (!restriction.IsAbilityRestrictionPassed(ability))
                        {
                            var uiText = restriction.GetAbilityRestrictionUIText();
                            reasons.Add($"AbilityRestriction: {restriction.GetType().Name}: {uiText}");
                        }
                    }
                }
                catch { }

                if (unitCaster != null)
                {
                    try
                    {
                        var buffs = unitCaster.Buffs;
                        if (buffs != null)
                        {
                            foreach (var buff in buffs.RawFacts)
                            {
                                if (buff.Blueprint?.ComponentsArray == null) continue;
                                foreach (var comp in buff.Blueprint.ComponentsArray)
                                {
                                    string compName = comp.GetType().Name;
                                    if (compName == "AbilityGroupLimitation" ||
                                        compName == "AbilitySourceLimitation" ||
                                        compName == "TargetLimitation")
                                    {
                                        reasons.Add($"ForbiddenAbility: {buff.Name} ({compName})");
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }

                if (unitCaster != null)
                {
                    try
                    {
                        bool hasFactRestriction = unitCaster.Facts
                            .GetComponents<Kingmaker.UnitLogic.Buffs.Components.WarhammerAbilityRestriction>(
                                r => r.AbilityIsRestricted(ability)).Any();
                        if (hasFactRestriction)
                        {
                            reasons.Add("FactRestriction (WarhammerAbilityRestriction on caster fact)");
                        }
                    }
                    catch { }
                }

                // Final check: HasRequiredParams / Fact.Active
                //   if (HasRequiredParams) { if (Fact == null || Fact.Active) { ...checks... } } return true;
                try
                {
                    bool hasReqParams = ability.HasRequiredParams;
                    var fact = ability.Fact;
                    bool factActive = fact?.Active ?? true;

                    if (!hasReqParams)
                        reasons.Add($"HasRequiredParams=false (RequireParamUnitFact)");
                    if (fact != null && !factActive)
                        reasons.Add($"Fact.Active=false (ability fact deactivated, fact={fact.Name})");
                }
                catch { }
            }
            catch { }

            return reasons.Count > 0 ? string.Join(", ", reasons) : "Unknown restriction";
        }

        private static string GetUnavailabilityReason(AbilityData ability)
        {
            var reasons = new List<string>();

            try
            {
                if (ability.GetAvailableForCastCount() == 0)
                    reasons.Add("No casts available");
                if (!ability.HasEnoughActionPoint)
                    reasons.Add("Not enough AP");
                if (!ability.HasEnoughAmmo)
                    reasons.Add("Not enough ammo");
                if (ability.IsRestricted)
                    reasons.Add("IsRestricted");
                if (ability.IsOnCooldown && !ability.IsBonusUsage)
                    reasons.Add("On cooldown");
            }
            catch { }

            return reasons.Count > 0 ? string.Join(", ", reasons) : "Unknown unavailability";
        }

        public static bool IsAbilityAvailable(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                return ability.IsAvailable;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsAbilityAvailable error for {ability.Name}");
                return false;
            }
        }

        public static bool CanTargetFromPosition(
            AbilityData ability,
            CustomGridNodeBase fromNode,
            BaseUnitEntity target,
            out string unavailableReason)
        {
            unavailableReason = null;

            if (ability == null || fromNode == null || target == null)
            {
                unavailableReason = "Null parameter";
                return false;
            }

            try
            {
                var targetNode = target.CurrentUnwalkableNode;
                if (targetNode == null)
                {
                    unavailableReason = "NoTargetNode";
                    return false;
                }

                var targetWrapper = new TargetWrapper(target);
                int distance;
                LosCalculations.CoverType coverType;
                AbilityData.UnavailabilityReasonType? gameReason;

                bool canTarget = ability.CanTargetFromNode(
                    fromNode,
                    targetNode,
                    targetWrapper,
                    out distance,
                    out coverType,
                    out gameReason);

                if (!canTarget && gameReason.HasValue)
                {
                    unavailableReason = gameReason.Value.ToString();
                }

                return canTarget;
            }
            catch (Exception ex)
            {
                unavailableReason = $"Exception: {ex.Message}";
                return false;
            }
        }

        public static int CountHittableEnemiesFromPosition(
            BaseUnitEntity unit,
            CustomGridNodeBase fromNode,
            List<BaseUnitEntity> enemies,
            AbilityData primaryAttack = null,
            List<BaseUnitEntity> allies = null,
            float maxRangeOverride = 0f)
        {
            if (unit == null || fromNode == null || enemies == null || enemies.Count == 0)
                return 0;

            var grid = Analysis.BattlefieldGrid.Instance;
            if (grid != null && grid.IsValid && !grid.CanUnitStandOn(unit, fromNode))
            {
                return 0;
            }

            if (primaryAttack == null)
            {
                primaryAttack = FindAnyAttackAbility(unit, GetRangePreference(unit));
            }
            if (primaryAttack == null)
            {
                primaryAttack = FindAnyAttackAbility(unit, GetRangePreference(unit), includeDangerousAoE: true);
            }

            if (primaryAttack == null)
                return 0;

            bool isDangerousAoEPointTarget = AbilityDatabase.IsDangerousAoE(primaryAttack)
                && primaryAttack.Blueprint != null && !primaryAttack.Blueprint.CanTargetEnemies;
            float dangerousAoERadius = 0f;
            if (isDangerousAoEPointTarget)
            {
                var patternInfo = GetPatternInfo(primaryAttack);
                dangerousAoERadius = (patternInfo != null && patternInfo.IsValid)
                    ? patternInfo.Radius
                    : (float)GetAbilityRangeInTiles(primaryAttack);
            }

            int count = 0;
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;
                if (IsTargetOffLimits(enemy, unit)) continue;

                if (isDangerousAoEPointTarget)
                {
                    float distTiles = GetDistanceInTiles(fromNode.Vector3Position, enemy);
                    if (distTiles > dangerousAoERadius) continue;

                    try
                    {
                        var enemyNode = enemy.CurrentUnwalkableNode;
                        if (enemyNode == null) continue;
                        var los = LosCalculations.GetWarhammerLos(
                            fromNode, unit.SizeRect, enemyNode, enemy.SizeRect);
                        if (los.CoverType == LosCalculations.CoverType.Invisible) continue;
                    }
                    catch { continue; }

                    if (allies != null)
                    {
                        if (!CombatHelpers.IsAttackSafeForTargetFromPosition(
                            primaryAttack, fromNode.Vector3Position, unit, enemy, allies))
                            continue;
                    }
                    count++;
                    continue;
                }

                string reason;
                if (CanTargetFromPosition(primaryAttack, fromNode, enemy, out reason))
                {
                    if (!IsPointTargetAbility(primaryAttack))
                    {
                        float rangeTiles = maxRangeOverride > 0f
                            ? maxRangeOverride
                            : (float)GetAbilityRangeInTiles(primaryAttack);
                        float distTiles = GetDistanceInTiles(fromNode.Vector3Position, enemy);
                        if (distTiles > rangeTiles)
                            continue;
                    }

                    if (AbilityDatabase.IsDangerousAoE(primaryAttack))
                    {
                        var patternInfo = GetPatternInfo(primaryAttack);
                        if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                        {
                            float distTiles = GetDistanceInTiles(fromNode.Vector3Position, enemy);
                            if (distTiles > patternInfo.Radius)
                                continue;
                        }
                    }

                    if (allies != null)
                    {
                        if (!CombatHelpers.IsAttackSafeForTargetFromPosition(
                            primaryAttack, fromNode.Vector3Position, unit, enemy, allies))
                            continue;
                    }
                    count++;
                }
            }

            return count;
        }

        public static bool IsAbilityOnCooldownWithGroups(AbilityData ability)
        {
            if (ability == null) return true;

            try
            {
                string abilityName = "Unknown";
                try { abilityName = ability.Blueprint?.name ?? ability.Name ?? "Unknown"; }
                catch { }

                if (ability.IsAvailable)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CooldownCheck: {abilityName} - IsAvailable=true (bonus usage available)");
                    return false;
                }

                var caster = ability.Caster as BaseUnitEntity;
                if (caster == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CooldownCheck: {abilityName} - caster is null");
                    return false;
                }

                var cooldownPart = caster.AbilityCooldowns;
                if (cooldownPart == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CooldownCheck: {abilityName} - cooldownPart is null");
                    return false;
                }

                bool isOnCooldown = cooldownPart.IsOnCooldown(ability);
                if (isOnCooldown)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CooldownCheck: {abilityName} - ability on cooldown");
                    return true;
                }

                var groups = ability.AbilityGroups;
                if (groups != null && groups.Count > 0)
                {
                    var seenGroups = new HashSet<string>();
                    foreach (var group in groups)
                    {
                        if (group == null) continue;
                        string groupId = group.AssetGuid?.ToString() ?? group.name ?? "unknown";
                        if (seenGroups.Contains(groupId))
                        {
                            Log.Engine.Info($"[CombatAPI] ★ {abilityName}: BLOCKED - duplicate group detected (game data bug)");
                            return true;
                        }
                        seenGroups.Add(groupId);

                        bool groupOnCooldown = cooldownPart.GroupIsOnCooldown(group);
                        if (groupOnCooldown)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] CooldownCheck: {abilityName} - Group '{group.name}' on cooldown");
                            return true;
                        }
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CombatAPI] IsAbilityOnCooldownWithGroups error: {ex.Message}\n{ex.StackTrace}");
                return false;
            }
        }

        /// <summary>
        /// True when the unit has weapon attacks and every one of them is on cooldown. Weapon
        /// attacks of both hand sets share one cooldown group, so swapping sets cannot bring an
        /// attack back unless a weapon-swap trigger grants a bonus use.
        /// </summary>
        public static bool AreAllWeaponAttacksOnCooldown(BaseUnitEntity unit)
        {
            var facts = unit?.Abilities?.RawFacts;
            if (facts == null) return false;

            bool anyWeaponAttack = false;
            foreach (var fact in facts)
            {
                var ability = fact?.Data;
                if (ability?.Weapon == null || !IsOffensiveAbility(ability)) continue;
                anyWeaponAttack = true;
                if (!IsAbilityOnCooldownWithGroups(ability)) return false;
            }
            return anyWeaponAttack;
        }

        public static bool HasDuplicateAbilityGroups(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var groups = ability.AbilityGroups;
                if (groups == null || groups.Count <= 1) return false;

                var seenGroups = new HashSet<string>();
                foreach (var group in groups)
                {
                    if (group == null) continue;
                    string groupId = group.AssetGuid?.ToString() ?? group.name ?? "unknown";
                    if (seenGroups.Contains(groupId))
                    {
                        return true;
                    }
                    seenGroups.Add(groupId);
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAbilityAvailable(AbilityData ability, out List<string> reasons)
        {
            reasons = new List<string>();

            if (ability == null)
            {
                reasons.Add("Null ability");
                return false;
            }

            try
            {
                if (ability.SourceItem != null)
                {
                    var usableItem = ability.SourceItem as Kingmaker.Items.ItemEntityUsable;
                    if (usableItem != null && usableItem.Charges <= 0)
                    {
                        reasons.Add("No charges remaining");
                        return false;
                    }
                }

                bool onlyOnCooldown = true;
                bool onlyUltimateRoundLimit = true;
                List<AbilityData.UnavailabilityReasonType> unavailabilityReasons = null;
                foreach (var r in ability.GetUnavailabilityReasons())
                {
                    if (unavailabilityReasons == null)
                        unavailabilityReasons = new List<AbilityData.UnavailabilityReasonType>(4);
                    unavailabilityReasons.Add(r);

                    if (r != AbilityData.UnavailabilityReasonType.IsOnCooldown &&
                        r != AbilityData.UnavailabilityReasonType.IsOnCooldownUntilEndOfCombat)
                        onlyOnCooldown = false;
                    if (r != AbilityData.UnavailabilityReasonType.IsDesperateMeasureUsedThisRound)
                        onlyUltimateRoundLimit = false;
                }

                if (unavailabilityReasons != null)
                {
                    if (onlyOnCooldown && ability.IsAvailable)
                    {
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] IsAbilityAvailable: {ability.Name} on cooldown but has bonus usage");
                        return true;
                    }

                    if (onlyUltimateRoundLimit)
                    {
                        var caster = ability.Caster;
                        if (caster != null && caster.Facts.HasComponent<WarhammerFreeUltimateBuff>(null))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] IsAbilityAvailable: {ability.Name} has WarhammerFreeUltimateBuff - bypassing round limit");
                            return true;
                        }
                    }

                    foreach (var r in unavailabilityReasons)
                        reasons.Add(r.ToString());
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                reasons.Add($"Exception: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// True if the ability hits creatures around the caster regardless of side (AbilityInfo.AllyHitRadiusTiles)
        /// and an ally is inside that radius.
        /// </summary>
        public static bool IsAllyHittingAbilityUnsafe(AbilityData ability, out string reason)
        {
            reason = null;
            int radius = AbilityDatabase.GetInfo(ability)?.AllyHitRadiusTiles ?? 0;
            if (radius <= 0) return false;
            if (!(ability.Caster is BaseUnitEntity caster)) return false;

            foreach (var ally in GetAllies(caster))
            {
                if (GetDistanceInTiles(caster, ally) > radius) continue;
                reason = $"Hits everything within {radius} cells, including ally {ally.CharacterName}";
                return true;
            }
            return false;
        }

        public static bool IsOffensiveAbility(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                // Familiar commands are planned by the familiar phases only, never as the master's own attack
                var timing = AbilityDatabase.GetTiming(ability);
                if (timing == AbilityTiming.FamiliarOnly || timing == AbilityTiming.ManualOnly || timing == AbilityTiming.DrawbackGated) return false;
                var bp = ability.Blueprint;
                return bp.CanTargetEnemies && !bp.CanTargetFriends;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsOffensiveAbility failed");
                return false;
            }
        }

        #endregion

        #region Ability Filtering (Timing-Aware)

        public static List<AbilityData> FilterProactiveBuffs(List<AbilityData> abilities, BaseUnitEntity unit)
        {
            if (abilities == null) return new List<AbilityData>();

            return abilities.Where(a => {
                var timing = AbilityDatabase.GetTiming(a);
                bool isProactive = timing == AbilityTiming.PreCombatBuff || timing == AbilityTiming.PreAttackBuff;

                if (isProactive && HasActiveBuff(unit, a))
                    return false;

                return isProactive;
            }).ToList();
        }

        public static List<AbilityData> FilterPostFirstActionAbilities(List<AbilityData> abilities)
        {
            if (abilities == null) return new List<AbilityData>();

            return abilities.Where(a => AbilityDatabase.IsPostFirstAction(a)).ToList();
        }

        public static List<AbilityData> FilterTurnEndingAbilities(List<AbilityData> abilities)
        {
            if (abilities == null) return new List<AbilityData>();

            return abilities.Where(a => AbilityDatabase.IsTurnEnding(a)).ToList();
        }

        public static List<AbilityData> FilterFinisherAbilities(List<AbilityData> abilities)
        {
            if (abilities == null) return new List<AbilityData>();

            return abilities.Where(a => AbilityDatabase.IsFinisher(a)).ToList();
        }

        #endregion
    }
}
