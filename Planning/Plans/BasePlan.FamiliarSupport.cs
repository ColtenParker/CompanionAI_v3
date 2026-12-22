using System;
using System.Collections.Generic;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Familiar Support (v3.7.00)

        protected List<PlannedAction> PlanAllFamiliarKeystoneBuffs(Situation situation, ref float remainingAP, bool heroicActPlanned = false, Vector3? overrideCheckPosition = null)
        {
            var actions = new List<PlannedAction>();

            if (!situation.HasFamiliar || situation.Familiar == null)
                return actions;
            if (situation.FamiliarType != PetType.ServoskullSwarm &&
                situation.FamiliarType != PetType.Raven)
                return actions;

            var optimalPos = situation.OptimalFamiliarPosition;
            if (optimalPos == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: No optimal position");
                return actions;
            }

            var keystoneBuffs = FamiliarAbilities.FilterAbilitiesForFamiliarSpread(
                situation.AvailableBuffs,
                situation.FamiliarType.Value);

            var keystoneDebuffs = new List<AbilityData>();
            if (situation.FamiliarType == PetType.Raven)
            {
                if (situation.AvailableDebuffs != null)
                {
                    var debuffCandidates = FamiliarAbilities.FilterAbilitiesForFamiliarSpread(
                        situation.AvailableDebuffs,
                        PetType.Raven);
                    keystoneDebuffs.AddRange(debuffCandidates);
                }

                if (situation.AvailableAttacks != null)
                {
                    foreach (var attack in situation.AvailableAttacks)
                    {
                        string guid = attack.Blueprint?.AssetGuid?.ToString();
                        if (CollectionHelper.Any(keystoneDebuffs, d => d.Blueprint?.AssetGuid?.ToString() == guid))
                            continue;

                        if (FamiliarAbilities.IsWarpRelayTarget(attack) &&
                            attack.Blueprint?.CanTargetEnemies == true)
                        {
                            keystoneDebuffs.Add(attack);
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: Found {attack.Name} in AvailableAttacks for Warp Relay");
                        }
                    }
                }

                if (keystoneDebuffs.Count > 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: {keystoneDebuffs.Count} debuffs eligible for Warp Relay");
                }
            }

            if (keystoneBuffs.Count == 0 && keystoneDebuffs.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: No keystone-eligible abilities found");
                return actions;
            }

            var usedAbilityGuids = new HashSet<string>();
            var familiarTarget = new TargetWrapper(situation.Familiar);
            var typeName = FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType);

            CollectionHelper.FillWhere(situation.Allies, _tempUnits,
                a => a.IsConscious && !FamiliarAPI.IsFamiliar(a));
            Vector3 checkPosition = overrideCheckPosition ?? optimalPos.Position;
            var alliesInRange = FamiliarAPI.GetAlliesInRadius(
                checkPosition,
                situation.FamiliarEffectRadius,
                _tempUnits);

            if (keystoneBuffs.Count > 0 && alliesInRange.Count >= 1)
            {
                foreach (var buff in keystoneBuffs)
                {
                    if (remainingAP < 1f) break;

                    string guid = buff.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid) && usedAbilityGuids.Contains(guid))
                        continue;

                    float cost = CombatAPI.GetAbilityAPCost(buff);
                    if (cost > remainingAP) continue;

                    if (AllyStateCache.HasBuff(situation.Familiar, buff)) continue;

                    int alliesNeedingBuff = 0;
                    foreach (var ally in alliesInRange)
                    {
                        if (!AllyStateCache.HasBuff(ally, buff))
                            alliesNeedingBuff++;
                    }

                    if (alliesNeedingBuff < 1)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: {buff.Name} skipped - no allies need it (all {alliesInRange.Count} already have it)");
                        continue;
                    }

                    bool isPointTarget = CombatAPI.IsPointTargetAbility(buff);
                    Vector3 familiarPos = situation.Familiar.Position;

                    string reason;
                    if (isPointTarget)
                    {
                        if (!CombatAPI.CanUseAbilityOnPoint(buff, familiarPos, out reason))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: {buff.Name} blocked (point target) - {reason}");
                            continue;
                        }
                    }
                    else
                    {
                        if (!CombatAPI.CanUseAbilityOn(buff, familiarTarget, out reason))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Loop: {buff.Name} blocked - {reason}");
                            continue;
                        }
                    }

                    remainingAP -= cost;
                    if (!string.IsNullOrEmpty(guid))
                        usedAbilityGuids.Add(guid);

                    Log.Planning.Info($"[{RoleName}] ★ Familiar Keystone Buff: {buff.Name} on {typeName} " +
                        $"({alliesNeedingBuff}/{alliesInRange.Count} allies need buff)" +
                        (isPointTarget ? " [Point AOE]" : ""));

                    PlannedAction buffAction;
                    if (isPointTarget)
                    {
                        buffAction = PlannedAction.PositionalBuff(
                            buff,
                            familiarPos,
                            $"Keystone spread: {buff.Name} ({alliesNeedingBuff} allies need it)",
                            cost);
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Point AOE: {buff.Name} at ({familiarPos.x:F1}, {familiarPos.z:F1})");
                    }
                    else
                    {
                        buffAction = PlannedAction.Buff(
                            buff,
                            situation.Familiar,
                            $"Keystone spread: {buff.Name} ({alliesNeedingBuff} allies need it)",
                            cost);
                        buffAction.IsFamiliarTarget = true;
                    }
                    actions.Add(buffAction);
                }
            }

            bool buffActive = FamiliarAPI.IsRavenOverchargeActive(situation.Unit);
            bool hasMomentum = situation.FamiliarType == PetType.Raven &&
                               (heroicActPlanned || buffActive);

            if (situation.FamiliarType == PetType.Raven)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone: Momentum check - heroicActPlanned={heroicActPlanned}, buffActive={buffActive}, hasMomentum={hasMomentum}");
            }

            bool isRavenBuffPhase = optimalPos.IsBuffPhase;
            if (situation.FamiliarType == PetType.Raven && keystoneDebuffs.Count > 0)
            {
                Log.Planning.Info($"[{RoleName}] Raven Phase: {(isRavenBuffPhase ? "BUFF (ally buffs first)" : "DEBUFF (switch to enemy debuffs)")}");
            }

            int actualEnemiesNearRaven = 0;
            bool hasEnoughEnemiesForDebuff = false;
            bool willRelocateForDebuff = false;
            Vector3 ravenPosForDebuff = default;
            if (!isRavenBuffPhase && keystoneDebuffs.Count > 0 && situation.Familiar != null)
            {
                ravenPosForDebuff = situation.Familiar.Position;
                CollectionHelper.FillWhere(situation.Enemies, _tempUnits,
                    e => e.IsConscious);
                actualEnemiesNearRaven = FamiliarAPI.CountEnemiesInRadius(
                    ravenPosForDebuff, situation.FamiliarEffectRadius, _tempUnits);

                willRelocateForDebuff = situation.NeedsFamiliarRelocate;
                int effectiveEnemyEstimate = willRelocateForDebuff
                    ? Math.Max(actualEnemiesNearRaven, optimalPos.EnemiesInRange)
                    : actualEnemiesNearRaven;

                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Debuff: Enemies near Raven current={actualEnemiesNearRaven}, " +
                    $"optimal={optimalPos.EnemiesInRange}, willRelocate={willRelocateForDebuff}, effective={effectiveEnemyEstimate}");
                hasEnoughEnemiesForDebuff = effectiveEnemyEstimate >= 1;
            }
            else if (isRavenBuffPhase && keystoneDebuffs.Count > 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Debuff: Skipped (Raven in BUFF phase - prioritizing ally buff distribution)");
            }

            if (keystoneDebuffs.Count > 0 && hasEnoughEnemiesForDebuff)
            {
                int baseEffectiveEnemyCount = willRelocateForDebuff
                    ? Math.Max(actualEnemiesNearRaven, optimalPos.EnemiesInRange)
                    : actualEnemiesNearRaven;
                foreach (var debuff in keystoneDebuffs)
                {
                    if (remainingAP < 1f) break;

                    string guid = debuff.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid) && usedAbilityGuids.Contains(guid))
                        continue;

                    float cost = CombatAPI.GetAbilityAPCost(debuff);
                    if (cost > remainingAP) continue;

                    int debuffEnemyCount = baseEffectiveEnemyCount;
                    if (!willRelocateForDebuff)
                    {
                        float debuffAoE = CombatAPI.GetAoERadius(debuff);
                        if (debuffAoE > 0)
                        {
                            debuffEnemyCount = FamiliarAPI.CountEnemiesInRadius(
                                ravenPosForDebuff, debuffAoE, _tempUnits);
                            if (debuffEnemyCount < 1)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Debuff: {debuff.Name} skipped - " +
                                    $"0 enemies in actual AoE ({debuffAoE:F1} tiles, effectRadius={situation.FamiliarEffectRadius:F1})");
                                continue;
                            }
                        }
                    }

                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(debuff, familiarTarget, out reason))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Debuff: {debuff.Name} can't target Raven - {reason}");
                        continue;
                    }

                    remainingAP -= cost;
                    if (!string.IsNullOrEmpty(guid))
                        usedAbilityGuids.Add(guid);

                    Log.Planning.Info($"[{RoleName}] ★ Familiar Keystone Debuff: {debuff.Name} on {typeName} " +
                        $"({debuffEnemyCount} enemies in range) - Warp Relay spread");

                    var debuffAction = PlannedAction.Attack(
                        debuff,
                        situation.Familiar,
                        $"Warp Relay debuff: {debuff.Name} ({debuffEnemyCount} enemies)",
                        cost);
                    debuffAction.IsFamiliarTarget = true;
                    actions.Add(debuffAction);
                }
            }
            else if (keystoneDebuffs.Count > 0 && !isRavenBuffPhase)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Keystone Debuff: Not enough enemies near Raven (current={actualEnemiesNearRaven}, optimal={optimalPos.EnemiesInRange})");
            }

            if (hasMomentum && hasEnoughEnemiesForDebuff && !isRavenBuffPhase && situation.AvailableAttacks != null)
            {
                foreach (var attack in situation.AvailableAttacks)
                {
                    if (remainingAP < 1f) break;

                    string guid = attack.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid) && usedAbilityGuids.Contains(guid))
                        continue;

                    if (!FamiliarAbilities.IsPsychicAbility(attack))
                        continue;

                    if (!FamiliarAbilities.IsDamagingPsychicAttack(attack))
                        continue;

                    if (attack.Blueprint?.CanTargetPoint == true && !attack.Blueprint.CanTargetEnemies)
                        continue;

                    float cost = CombatAPI.GetAbilityAPCost(attack);
                    if (cost > remainingAP) continue;

                    int attackEnemyCount = willRelocateForDebuff
                        ? Math.Max(actualEnemiesNearRaven, optimalPos.EnemiesInRange)
                        : actualEnemiesNearRaven;
                    if (!willRelocateForDebuff)
                    {
                        float attackAoE = CombatAPI.GetAoERadius(attack);
                        if (attackAoE > 0)
                        {
                            attackEnemyCount = FamiliarAPI.CountEnemiesInRadius(
                                ravenPosForDebuff, attackAoE, _tempUnits);
                            if (attackEnemyCount < 1)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Warp Relay Attack: {attack.Name} skipped - " +
                                    $"0 enemies in actual AoE ({attackAoE:F1} tiles)");
                                continue;
                            }
                        }
                    }

                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(attack, familiarTarget, out reason))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Warp Relay Attack: {attack.Name} can't target Raven - {reason}");
                        continue;
                    }

                    bool relayHitsEnemiesOnly = CombatAPI.IsRelayRedirectEnemyOnly(attack);
                    var warpProbePos = willRelocateForDebuff ? optimalPos.Position : ravenPosForDebuff;
                    if (!relayHitsEnemiesOnly
                        && !AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(
                            attack, warpProbePos, situation.Unit, situation.Familiar, situation.Allies))
                    {
                        Log.Planning.Warn($"[{RoleName}] [Diag] Warp Relay attack '{attack.Name}': AoE pattern may include allies " +
                            $"(redirect={CombatAPI.GetRelayRedirectTypeName(attack)}, probe={(willRelocateForDebuff ? "relocate-dest" : "current")}) — not blocked; check friendly fire in game");
                    }

                    remainingAP -= cost;
                    if (!string.IsNullOrEmpty(guid))
                        usedAbilityGuids.Add(guid);

                    Log.Planning.Info($"[{RoleName}] ★ Warp Relay Psychic Attack: {attack.Name} on {typeName} " +
                        $"({attackEnemyCount} enemies) - Momentum active, damage spreads!");

                    var attackAction = PlannedAction.Attack(
                        attack,
                        situation.Familiar,
                        $"Warp Relay attack: {attack.Name} ({attackEnemyCount} enemies)",
                        cost);
                    attackAction.IsFamiliarTarget = true;
                    actions.Add(attackAction);
                }
            }
            else if (hasMomentum && isRavenBuffPhase)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Warp Relay Attack: Momentum active but in BUFF phase - psychic attacks available as direct cast in Phase 5");
            }
            else if (hasMomentum && !hasEnoughEnemiesForDebuff)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Warp Relay Attack: Momentum active but no enemies near Raven - psychic attacks available as direct cast in Phase 5");
            }
            else if (!hasMomentum && situation.FamiliarType == PetType.Raven)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] No Momentum: psychic attacks available as direct cast in Phase 5 (no Warp Relay AOE spread)");
            }

            if (actions.Count > 0)
            {
                Log.Planning.Info($"[{RoleName}] Keystone Loop: {actions.Count} abilities planned for familiar");
            }

            return actions;
        }

        protected PlannedAction PlanFamiliarRelocate(Situation situation, ref float remainingAP)
        {
            if (!situation.HasFamiliar || !situation.NeedsFamiliarRelocate)
                return null;

            if (situation.FamiliarType == PetType.Mastiff)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Relocate: Mastiff has no Relocate ability");
                return null;
            }

            var relocate = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsRelocateAbility(a));

            if (relocate == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Relocate: No relocate ability found");
                return null;
            }

            float apCost = CombatAPI.GetAbilityAPCost(relocate);
            if (remainingAP < apCost)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Relocate: Not enough AP ({remainingAP:F1} < {apCost:F1})");
                return null;
            }

            var optimalPos = situation.OptimalFamiliarPosition;
            if (optimalPos == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Relocate: No optimal position");
                return null;
            }

            string reason;
            if (!CombatAPI.CanUseAbilityOnPoint(relocate, optimalPos.Position, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Relocate blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;

            var typeName = FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType);
            Log.Planning.Info($"[{RoleName}] ★ Familiar Relocate: {typeName} to optimal position " +
                $"({optimalPos.AlliesInRange} allies, {optimalPos.EnemiesInRange} enemies in range)");

            return PlannedAction.PositionalBuff(
                relocate,
                optimalPos.Position,
                $"Relocate {typeName} to optimal position",
                apCost);
        }

        protected PlannedAction PlanFamiliarKeystone(
            Situation situation,
            AbilityData buffAbility,
            ref float remainingAP)
        {
            if (!situation.HasFamiliar || situation.Familiar == null)
                return null;

            bool canUseKeystone = situation.FamiliarType switch
            {
                PetType.ServoskullSwarm => FamiliarAbilities.IsExtrapolationTarget(buffAbility),
                PetType.Raven => FamiliarAbilities.IsWarpRelayTarget(buffAbility),
                _ => false
            };

            if (!canUseKeystone)
                return null;

            var optimalPos = situation.OptimalFamiliarPosition;
            if (optimalPos == null || optimalPos.AlliesInRange < 2)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Keystone: Not enough allies in range ({optimalPos?.AlliesInRange ?? 0})");
                return null;
            }

            float apCost = CombatAPI.GetAbilityAPCost(buffAbility);
            if (remainingAP < apCost)
                return null;

            bool isPointTarget = CombatAPI.IsPointTargetAbility(buffAbility);
            Vector3 familiarPos = situation.Familiar.Position;

            string reason;
            if (isPointTarget)
            {
                if (!CombatAPI.CanUseAbilityOnPoint(buffAbility, familiarPos, out reason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Keystone blocked (point): {buffAbility.Name} -> {reason}");
                    return null;
                }
            }
            else
            {
                var familiarTarget = new TargetWrapper(situation.Familiar);
                if (!CombatAPI.CanUseAbilityOn(buffAbility, familiarTarget, out reason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Familiar Keystone blocked: {buffAbility.Name} -> {reason}");
                    return null;
                }
            }

            remainingAP -= apCost;

            var typeName = FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType);
            Log.Planning.Info($"[{RoleName}] ★ Familiar Keystone: {buffAbility.Name} on {typeName} " +
                $"for AoE spread ({optimalPos.AlliesInRange} allies)" +
                (isPointTarget ? " [Point AOE]" : ""));

            PlannedAction action;
            if (isPointTarget)
            {
                action = PlannedAction.PositionalBuff(
                    buffAbility,
                    familiarPos,
                    $"Cast on {typeName} for AoE spread ({optimalPos.AlliesInRange} allies)",
                    apCost);
            }
            else
            {
                action = PlannedAction.Buff(
                    buffAbility,
                    situation.Familiar,
                    $"Cast on {typeName} for AoE spread ({optimalPos.AlliesInRange} allies)",
                    apCost);
                action.IsFamiliarTarget = true;
            }
            return action;
        }

        protected PlannedAction PlanFamiliarApprehend(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Mastiff) return null;

            var apprehend = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsApprehendAbility(a));
            if (apprehend == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(apprehend);
            if (remainingAP < apCost) return null;

            string masterId = situation.Unit.UniqueId;
            string existingTargetId = TeamBlackboard.Instance.GetMastiffApprehendTarget(masterId);
            if (existingTargetId != null)
            {
                var existingTarget = CollectionHelper.FirstOrDefault(situation.Enemies,
                    e => e.IsConscious && e.UniqueId == existingTargetId);
                if (existingTarget != null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Mastiff Apprehend: Already active on {existingTarget.CharacterName}, skipping");
                    return null;
                }
                TeamBlackboard.Instance.ClearMastiffApprehendTarget(masterId);
                Log.Planning.Info($"[{RoleName}] Mastiff Apprehend: Previous target eliminated, selecting new target");
            }

            BaseUnitEntity targetEnemy = null;

            if (situation.BestTarget != null && situation.BestTarget.IsConscious
                && IsMastiffReachable(situation, situation.BestTarget))
            {
                string reason;
                if (CombatAPI.CanUseAbilityOn(apprehend, new TargetWrapper(situation.BestTarget), out reason))
                {
                    targetEnemy = situation.BestTarget;
                    Log.Planning.Info($"[{RoleName}] Mastiff Apprehend: BestTarget {targetEnemy.CharacterName} (coordinated)");
                }
            }

            if (targetEnemy == null && situation.HittableEnemies != null)
            {
                float bestDist = float.MaxValue;
                for (int i = 0; i < situation.HittableEnemies.Count; i++)
                {
                    var enemy = situation.HittableEnemies[i];
                    if (!enemy.IsConscious) continue;
                    if (!IsMastiffReachable(situation, enemy)) continue;
                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(apprehend, new TargetWrapper(enemy), out reason)) continue;
                    float dist = Vector3.Distance(situation.Familiar.Position, enemy.Position);
                    if (dist < bestDist) { bestDist = dist; targetEnemy = enemy; }
                }
                if (targetEnemy != null)
                    Log.Planning.Info($"[{RoleName}] Mastiff Apprehend: Reachable hittable {targetEnemy.CharacterName} (dist={CombatAPI.MetersToTiles(bestDist):F1}tiles)");
            }

            if (targetEnemy == null && situation.NearestEnemy != null && situation.NearestEnemy.IsConscious
                && !CombatAPI.IsTargetOffLimits(situation.NearestEnemy, situation.Unit))
            {
                string reason;
                if (CombatAPI.CanUseAbilityOn(apprehend, new TargetWrapper(situation.NearestEnemy), out reason))
                {
                    targetEnemy = situation.NearestEnemy;
                    Log.Planning.Info($"[{RoleName}] Mastiff Apprehend: NearestEnemy fallback {targetEnemy.CharacterName}");
                }
            }

            if (targetEnemy == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Mastiff Apprehend: No valid reachable target found");
                return null;
            }

            // The lock is recorded by TurnOrchestrator once the cast succeeds, not here:
            // a replan before the cast would otherwise see a lock for an Apprehend that never happened.
            remainingAP -= apCost;

            Log.Planning.Info($"[{RoleName}] Mastiff Apprehend planned: {targetEnemy.CharacterName}");
            return PlannedAction.Attack(apprehend, targetEnemy,
                $"Mastiff Apprehend on {targetEnemy.CharacterName}", apCost);
        }

        /// <summary>True if this plan already queues an Apprehend! (Protect would cancel it).</summary>
        protected static bool HasPlannedApprehend(List<PlannedAction> actions)
        {
            if (actions == null) return false;
            for (int i = 0; i < actions.Count; i++)
            {
                var ability = actions[i].Ability;
                if (ability != null && FamiliarAbilities.IsApprehendAbility(ability)) return true;
            }
            return false;
        }

        private bool IsMastiffReachable(Situation situation, BaseUnitEntity enemy)
        {
            if (situation.Familiar == null) return false;
            float dist = Vector3.Distance(situation.Familiar.Position, enemy.Position);
            float distTiles = CombatAPI.MetersToTiles(dist);
            return distTiles <= SC.MastiffApprehendMaxReachTiles;
        }

        protected PlannedAction PlanFamiliarObstruct(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Eagle)
                return null;

            var obstruct = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsObstructVisionAbility(a) &&
                                     !FamiliarAbilities.IsMultiTargetFamiliarAbility(a));

            if (obstruct == null)
            {
                obstruct = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                    a => FamiliarAbilities.IsBlindingStrikeAbility(a) &&
                                        !FamiliarAbilities.IsMultiTargetFamiliarAbility(a));
            }

            if (obstruct == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(obstruct);
            if (remainingAP < apCost)
                return null;

            var targetEnemy = CollectionHelper.MaxByWhere(situation.Enemies,
                e => e.IsConscious && !CombatAPI.IsTargetOffLimits(e, situation.Unit),
                e =>
                {
                    int nearbyCount = CollectionHelper.CountWhere(situation.Enemies,
                        other => other.IsConscious && other != e &&
                        CombatCache.GetDistanceInTiles(e, other) <= 3f);
                    return nearbyCount * 10000f + (float)(e.Health?.MaxHitPoints ?? 0);
                });

            if (targetEnemy == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Eagle Obstruct: No suitable target found");
                return null;
            }

            var targetWrapper = new TargetWrapper(targetEnemy);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(obstruct, targetWrapper, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Eagle Obstruct blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;

            Log.Planning.Info($"[{RoleName}] ★ Eagle Obstruct Vision: {targetEnemy.CharacterName}");

            return PlannedAction.Attack(
                obstruct,
                targetEnemy,
                $"Eagle Obstruct Vision on {targetEnemy.CharacterName}",
                apCost);
        }

        protected PlannedAction PlanFamiliarProtect(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Mastiff) return null;

            var protect = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsProtectAbility(a));
            if (protect == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(protect);
            if (remainingAP < apCost) return null;

            string masterId = situation.Unit.UniqueId;
            string apprehendTargetId = TeamBlackboard.Instance.GetMastiffApprehendTarget(masterId);
            if (apprehendTargetId != null)
            {
                var apprehendTarget = CollectionHelper.FirstOrDefault(situation.Enemies,
                    e => e.IsConscious && e.UniqueId == apprehendTargetId);
                if (apprehendTarget != null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Mastiff Protect: Skipped — Apprehend active on {apprehendTarget.CharacterName}");
                    return null;
                }
            }

            var allyToProtect = CollectionHelper.MinByWhere(situation.Allies,
                a => a.IsConscious && !FamiliarAPI.IsFamiliar(a) && a != situation.Unit
                     && CombatCache.GetHPPercent(a) < SC.MastiffProtectMaxHP
                     && HasNearbyMeleeEnemy(situation, a),
                a => CombatCache.GetHPPercent(a));

            if (allyToProtect == null
                && CombatCache.GetHPPercent(situation.Unit) < 60f
                && HasNearbyMeleeEnemy(situation, situation.Unit))
            {
                allyToProtect = situation.Unit;
            }

            if (allyToProtect == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Mastiff Protect: No threatened ally needs protection");
                return null;
            }

            var targetWrapper = new TargetWrapper(allyToProtect);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(protect, targetWrapper, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Mastiff Protect blocked: {reason}");
                return null;
            }

            float allyHP = CombatCache.GetHPPercent(allyToProtect);
            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Mastiff Protect: {allyToProtect.CharacterName} (HP={allyHP:F0}%)");

            return PlannedAction.Buff(protect, allyToProtect,
                $"Mastiff Protect {allyToProtect.CharacterName}", apCost);
        }

        private bool HasNearbyMeleeEnemy(Situation situation, BaseUnitEntity ally)
        {
            return CollectionHelper.Any(situation.Enemies,
                e => e.IsConscious && !CombatAPI.HasRangedWeapon(e)
                     && CombatCache.GetDistanceInTiles(ally, e) <= 3f);
        }

        /// <summary>
        ///
        ///
        /// </summary>
        protected PlannedAction PlanFamiliarAerialRush(Situation situation, ref float remainingAP)
        {
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Entry - FamiliarType={situation.FamiliarType}, " +
                $"FamiliarAbilities={situation.FamiliarAbilities?.Count ?? 0}, AP={remainingAP:F1}");

            if (situation.FamiliarType != PetType.Eagle)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Skip - Not Eagle (type={situation.FamiliarType})");
                return null;
            }

            AbilityData aerialRush = null;

            aerialRush = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsAerialRushAbility(a));

            if (aerialRush == null)
            {
                aerialRush = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                    a => FamiliarAbilities.IsAerialRushSupportAbility(a));
            }

            if (aerialRush == null)
            {
                aerialRush = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                    a => FamiliarAbilities.IsObstructVisionAbility(a) &&
                                         FamiliarAbilities.IsMultiTargetFamiliarAbility(a));
            }

            if (aerialRush == null)
            {
                aerialRush = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                    a => FamiliarAbilities.IsMultiTargetFamiliarAbility(a));
            }

            if (aerialRush == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: No MultiTarget ability found. Available abilities:");
                if (situation.FamiliarAbilities != null)
                {
                    foreach (var ab in situation.FamiliarAbilities)
                    {
                        bool isMulti = FamiliarAbilities.IsMultiTargetFamiliarAbility(ab);
                        bool isAerial = FamiliarAbilities.IsAerialRushAbility(ab);
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"  - {ab.Name} [{ab.Blueprint?.AssetGuid}] MultiTarget={isMulti}, AerialRush={isAerial}");
                    }
                }
                return null;
            }

            float apCost = CombatAPI.GetAbilityAPCost(aerialRush);
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Found ability={aerialRush.Name}, APCost={apCost:F1}, RemainingAP={remainingAP:F1}");

            try
            {
                var restrictions = aerialRush.Blueprint?.TargetRestrictions;
                if (restrictions != null && restrictions.Length > 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: TargetRestrictions ({restrictions.Length} total):");
                    foreach (var restriction in restrictions)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"  - {restriction.GetType().Name}");
                    }
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: No TargetRestrictions");
                }

            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[{RoleName}] Aerial Rush: Error dumping restrictions");
            }

            if (remainingAP < apCost)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Insufficient AP ({remainingAP:F1} < {apCost:F1})");
                return null;
            }

            var masterNode = situation.Unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
            if (masterNode == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Master node is null");
                return null;
            }

            //
            //
            var familiar = FamiliarAPI.GetFamiliar(situation.Unit);
            float familiarMP = familiar != null ? CombatAPI.GetCurrentMP(familiar) : 0f;

            bool hasOverrideCasterByPet = false;
            try
            {
                var components = aerialRush.Blueprint?.ComponentsArray;
                if (components != null)
                {
                    foreach (var comp in components)
                    {
                        if (comp is WarhammerOverrideAbilityCasterPositionByPet ||
                            comp is WarhammerOverrideAbilityCasterPositionContextual)
                        {
                            hasOverrideCasterByPet = true;
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Found {comp.GetType().Name} - distance calc uses Pet position");
                            break;
                        }
                    }
                }
            }
            catch { }

            int point1RangeTiles;

            float maxEnemyDist = 0f;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;
                float dist = CombatCache.GetDistanceInTiles(situation.Unit, enemy);
                if (dist > maxEnemyDist) maxEnemyDist = dist;
            }

            point1RangeTiles = Math.Max(10, Math.Min((int)(maxEnemyDist + familiarMP + 5), 60));

            int point2RangeTiles = CombatAPI.GetMultiTargetPoint2RangeInTiles(aerialRush);

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Point1={point1RangeTiles} tiles (maxEnemy={maxEnemyDist:F0}), " +
                $"Point2={point2RangeTiles} tiles (from Support ability RangeCells), EagleMP={familiarMP:F0}, OverrideCaster={hasOverrideCasterByPet}");

            CustomGridNodeBase eagleNode = null;
            if (familiar != null)
            {
                eagleNode = situation.FamiliarPosition.GetNearestNodeXZ() as CustomGridNodeBase;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Using Eagle position ({situation.FamiliarPosition.x:F1},{situation.FamiliarPosition.z:F1})");
            }

            CustomGridNodeBase bestPoint1Node, bestPoint2Node;
            bool foundPath = PointTargetingHelper.FindBestAerialRushPath(
                masterNode,
                situation.Unit.SizeRect,
                point1RangeTiles,
                point2RangeTiles,
                situation.Enemies,
                out bestPoint1Node,
                out bestPoint2Node,
                eagleNode,
                familiar);

            CustomGridNodeBase masterMoveNode = null;
            if (!foundPath)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: No path from current position, checking Master movement...");

                float masterMP = CombatAPI.GetCurrentMP(situation.Unit);
                int masterMPTiles = (int)masterMP;

                if (masterMPTiles >= 2)
                {
                    foundPath = PointTargetingHelper.FindBestMasterPositionForAerialRush(
                        masterNode,
                        situation.Unit.SizeRect,
                        masterMPTiles,
                        point1RangeTiles,
                        point2RangeTiles,
                        situation.Enemies,
                        out masterMoveNode,
                        out bestPoint1Node,
                        out bestPoint2Node,
                        eagleNode,
                        familiar);

                    if (foundPath && masterMoveNode != null)
                    {
                        Vector3 movePos = (Vector3)masterMoveNode.Vector3Position;
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: Found path after Master moves to ({movePos.x:F1},{movePos.z:F1})");
                    }
                }
            }

            if (!foundPath || bestPoint1Node == null || bestPoint2Node == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Aerial Rush: No valid path found (even with movement)");
                return null;
            }

            UnityEngine.Vector3 point1 = (UnityEngine.Vector3)bestPoint1Node.Vector3Position;
            UnityEngine.Vector3 point2 = (UnityEngine.Vector3)bestPoint2Node.Vector3Position;

            var familiarAgent = familiar?.MaybeMovementAgent;
            int estimatedPathTargets = familiarAgent != null
                ? PointTargetingHelper.CountEnemiesInChargePath(point1, point2, situation.Enemies, familiarAgent)
                : PointTargetingHelper.CountEnemiesInChargePath(point1, point2, situation.Enemies);

            string targetName = "path";
            UnityEngine.Vector3 direction = (point2 - point1).normalized;
            float pathLength = UnityEngine.Vector3.Distance(point1, point2);
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;
                UnityEngine.Vector3 toEnemy = enemy.Position - point1;
                float proj = UnityEngine.Vector3.Dot(toEnemy, direction);
                if (proj >= 0 && proj <= pathLength)
                {
                    UnityEngine.Vector3 closestPoint = point1 + direction * proj;
                    float perpDist = UnityEngine.Vector3.Distance(enemy.Position, closestPoint);
                    if (perpDist <= 2.7f)
                    {
                        targetName = enemy.CharacterName ?? "enemy";
                        break;
                    }
                }
            }

            if (masterMoveNode != null)
            {
                Vector3 masterMovePos = (Vector3)masterMoveNode.Vector3Position;

                if (!situation.NeedsAoEEvacuation &&
                    CombatAPI.IsPositionInHazardZone(masterMovePos, situation.Unit))
                {
                    Log.Planning.Info($"[{RoleName}] Aerial Rush move position in hazard zone — cancelled");
                    return null;
                }

                Log.Planning.Info($"[{RoleName}] ★ Eagle Aerial Rush requires movement: " +
                    $"Master moves to ({masterMovePos.x:F1},{masterMovePos.z:F1}) first, " +
                    $"then will use Point1({point1.x:F1},{point1.z:F1}) -> Point2({point2.x:F1},{point2.z:F1}) " +
                    $"through {targetName} ({estimatedPathTargets} enemies in path)");

                return PlannedAction.Move(masterMovePos, $"Move for Aerial Rush ({estimatedPathTargets} enemies)");
            }

            remainingAP -= apCost;

            var targets = new System.Collections.Generic.List<TargetWrapper>
            {
                new TargetWrapper(point1),
                new TargetWrapper(point2)
            };

            Log.Planning.Info($"[{RoleName}] ★ Eagle Aerial Rush: Point1({point1.x:F1},{point1.z:F1}) -> Point2({point2.x:F1},{point2.z:F1}) through {targetName} ({estimatedPathTargets} enemies in path)");

            return PlannedAction.MultiTargetAttack(
                aerialRush,
                targets,
                $"Aerial Rush through {targetName} ({estimatedPathTargets} in path)",
                apCost);
        }


        protected PlannedAction PlanFamiliarBlindingDive(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Eagle)
                return null;

            var blindingDive = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsBlindingDiveAbility(a));

            if (blindingDive == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(blindingDive);
            if (remainingAP < apCost)
                return null;

            CollectionHelper.FillWhere(situation.Enemies, _tempUnits,
                e => e.IsConscious && !CombatAPI.IsTargetOffLimits(e, situation.Unit));
            var enemies = _tempUnits;

            if (enemies.Count == 0)
                return null;

            BaseUnitEntity targetEnemy = null;

            {
                float bestHP = float.MinValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    if (!CombatAPI.HasRangedWeapon(e)) continue;
                    float hp = CombatCache.GetHPPercent(e);
                    if (hp > bestHP)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(blindingDive, tw, out _))
                        {
                            targetEnemy = e;
                            bestHP = hp;
                        }
                    }
                }
            }

            if (targetEnemy == null)
            {
                float bestHP = float.MinValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    float hp = CombatCache.GetHPPercent(e);
                    if (hp > bestHP)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(blindingDive, tw, out _))
                        {
                            targetEnemy = e;
                            bestHP = hp;
                        }
                    }
                }
            }

            if (targetEnemy == null)
                return null;

            remainingAP -= apCost;
            bool isRanged = CombatAPI.HasRangedWeapon(targetEnemy);

            Log.Planning.Info($"[{RoleName}] ★ Eagle Blinding Dive: {targetEnemy.CharacterName} ({(isRanged ? "Ranged" : "Melee")}, HP={CombatCache.GetHPPercent(targetEnemy):F0}%)");

            return PlannedAction.Attack(
                blindingDive,
                targetEnemy,
                $"Blinding Dive to {targetEnemy.CharacterName} (Blind debuff)",
                apCost);
        }

        protected PlannedAction PlanFamiliarJumpClaws(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Mastiff)
                return null;

            var jumpClaws = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsJumpClawsAbility(a));

            if (jumpClaws == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(jumpClaws);
            if (remainingAP < apCost)
                return null;

            CollectionHelper.FillWhere(situation.Enemies, _tempUnits,
                e => e.IsConscious && !CombatAPI.IsTargetOffLimits(e, situation.Unit));
            var enemies = _tempUnits;

            if (enemies.Count == 0)
                return null;

            BaseUnitEntity targetEnemy = null;

            {
                float bestClusterScore = float.MinValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    int nearbyCount = 0;
                    for (int j = 0; j < enemies.Count; j++)
                    {
                        var other = enemies[j];
                        if (other != e && CombatCache.GetDistance(e, other) <= 4f)
                            nearbyCount++;
                    }
                    if (nearbyCount < 1) continue;
                    float score = nearbyCount * 10000f - CombatCache.GetHPPercent(e);
                    if (score > bestClusterScore)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(jumpClaws, tw, out _))
                        {
                            targetEnemy = e;
                            bestClusterScore = score;
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Jump Claws cluster target: {nearbyCount} nearby");
                        }
                    }
                }
            }

            if (targetEnemy == null)
            {
                float bestHP = float.MaxValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    float hp = CombatCache.GetHPPercent(e);
                    if (hp < bestHP)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(jumpClaws, tw, out _))
                        {
                            targetEnemy = e;
                            bestHP = hp;
                        }
                    }
                }
            }

            if (targetEnemy == null)
            {
                float bestDist = float.MaxValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    float dist = CombatCache.GetDistance(situation.Unit, e);
                    if (dist < bestDist)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(jumpClaws, tw, out _))
                        {
                            targetEnemy = e;
                            bestDist = dist;
                        }
                    }
                }
            }

            if (targetEnemy == null)
                return null;

            remainingAP -= apCost;

            Log.Planning.Info($"[{RoleName}] ★ Mastiff Jump Claws: {targetEnemy.CharacterName} (HP={CombatCache.GetHPPercent(targetEnemy):F0}%)");

            return PlannedAction.Attack(
                jumpClaws,
                targetEnemy,
                $"Jump Claws to {targetEnemy.CharacterName}",
                apCost);
        }

        protected PlannedAction PlanFamiliarClaws(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Eagle && situation.FamiliarType != PetType.Mastiff)
                return null;

            var claws = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsClawsAbility(a, situation.FamiliarType));

            if (claws == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(claws);
            if (remainingAP < apCost)
                return null;

            CollectionHelper.FillWhere(situation.Enemies, _tempUnits,
                e => e.IsConscious && !CombatAPI.IsTargetOffLimits(e, situation.Unit));
            var enemies = _tempUnits;

            if (enemies.Count == 0)
                return null;

            BaseUnitEntity targetEnemy = null;

            {
                float bestHP = float.MaxValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    float hp = CombatCache.GetHPPercent(e);
                    if (hp < bestHP)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(claws, tw, out _))
                        {
                            targetEnemy = e;
                            bestHP = hp;
                        }
                    }
                }
            }

            if (targetEnemy == null)
            {
                float bestDist = float.MaxValue;
                for (int i = 0; i < enemies.Count; i++)
                {
                    var e = enemies[i];
                    float dist = CombatCache.GetDistance(situation.Unit, e);
                    if (dist < bestDist)
                    {
                        var tw = new TargetWrapper(e);
                        if (CombatAPI.CanUseAbilityOn(claws, tw, out _))
                        {
                            targetEnemy = e;
                            bestDist = dist;
                        }
                    }
                }
            }

            if (targetEnemy == null)
                return null;

            remainingAP -= apCost;
            string familiarName = situation.FamiliarType == PetType.Eagle ? "Eagle" : "Mastiff";

            Log.Planning.Info($"[{RoleName}] ★ {familiarName} Claws: {targetEnemy.CharacterName} (HP={CombatCache.GetHPPercent(targetEnemy):F0}%)");

            return PlannedAction.Attack(
                claws,
                targetEnemy,
                $"{familiarName} Claws to {targetEnemy.CharacterName}",
                apCost);
        }

        protected PlannedAction PlanFamiliarScreen(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Eagle)
                return null;

            var screen = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsScreenAbility(a));

            if (screen == null)
                return null;

            float apCost = CombatAPI.GetAbilityAPCost(screen);
            if (remainingAP < apCost)
                return null;

            var allyToScreen = CollectionHelper.MinByWhere(situation.Allies,
                a => a.IsConscious && !FamiliarAPI.IsFamiliar(a) && a != situation.Unit,
                a => CombatCache.GetHPPercent(a));

            if (allyToScreen == null)
                return null;

            float allyHP = CombatCache.GetHPPercent(allyToScreen);
            if (allyHP > 60f)
                return null;

            var targetWrapper = new TargetWrapper(allyToScreen);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(screen, targetWrapper, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Eagle Screen blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;

            Log.Planning.Info($"[{RoleName}] ★ Eagle Screen: {allyToScreen.CharacterName} (HP={allyHP:F0}%)");

            return PlannedAction.Buff(
                screen,
                allyToScreen,
                $"Eagle Screen {allyToScreen.CharacterName}",
                apCost);
        }

        protected PlannedAction PlanBuffWithFamiliarCheck(
            Situation situation,
            AbilityData buff,
            BaseUnitEntity normalTarget,
            ref float remainingAP)
        {
            if (situation.HasFamiliar)
            {
                var keystoneAction = PlanFamiliarKeystone(situation, buff, ref remainingAP);
                if (keystoneAction != null)
                    return keystoneAction;
            }

            float apCost = CombatAPI.GetAbilityAPCost(buff);
            if (remainingAP < apCost)
                return null;

            var target = new TargetWrapper(normalTarget);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(buff, target, out reason))
                return null;

            remainingAP -= apCost;
            return PlannedAction.Buff(buff, normalTarget, $"Buff on {normalTarget.CharacterName}", apCost);
        }

        protected PlannedAction PlanFamiliarPrioritySignal(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.ServoskullSwarm)
                return null;

            var signal = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsPrioritySignal(a));

            if (signal == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(signal);
            if (remainingAP < apCost) return null;

            if (AllyStateCache.HasBuff(situation.Familiar, signal)) return null;

            var selfTarget = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(signal, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Priority Signal blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Servo-Skull Priority Signal");

            return PlannedAction.Buff(signal, situation.Unit,
                "Priority Signal (Servo-Skull defense)", apCost);
        }

        protected PlannedAction PlanFamiliarVitalitySignal(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.ServoskullSwarm)
                return null;

            var signal = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsVitalitySignal(a));

            if (signal == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(signal);
            if (remainingAP < apCost) return null;

            float signalRadius = CombatAPI.GetAoERadius(signal);
            float signalCheckRadius = signalRadius > 0 ? signalRadius : situation.FamiliarEffectRadius;
            int woundedInRange = situation.Familiar != null
                ? CollectionHelper.CountWhere(situation.Allies, a =>
                    a.IsConscious && CombatCache.GetHPPercent(a) < 70f &&
                    CombatCache.GetDistanceInTiles(situation.Familiar, a) <= signalCheckRadius)
                : 0;

            if (woundedInRange < 2)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Vitality Signal: Only {woundedInRange} wounded in range (need 2+)");
                return null;
            }

            var selfTarget = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(signal, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Vitality Signal blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Servo-Skull Vitality Signal ({woundedInRange} wounded in range)");

            return PlannedAction.Buff(signal, situation.Unit,
                $"Vitality Signal (AoE heal, {woundedInRange} wounded)", apCost);
        }

        protected PlannedAction PlanFamiliarHex(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Raven)
                return null;

            var hex = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsHexAbility(a));

            if (hex == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(hex);
            if (remainingAP < apCost) return null;

            var raven = situation.Familiar;
            if (raven == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Hex: No raven available");
                return null;
            }

            float maxHexRange = CombatAPI.TilesToMeters(FamiliarPositioner.EFFECT_RADIUS_TILES * 2f);
            BaseUnitEntity target = null;
            float bestHP = 0f;
            for (int i = 0; i < situation.Enemies.Count; i++)
            {
                var enemy = situation.Enemies[i];
                if (!enemy.IsConscious) continue;
                if (CombatAPI.IsTargetOffLimits(enemy, situation.Unit)) continue;

                float distToRaven = CombatCache.GetDistance(raven, enemy);
                if (distToRaven > maxHexRange) continue;

                float hp = (float)(enemy.Health?.MaxHitPoints ?? 0);
                if (hp > bestHP)
                {
                    bestHP = hp;
                    target = enemy;
                }
            }

            if (target == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Hex: No enemies within Raven range ({maxHexRange:F1}m)");
                return null;
            }

            var targetWrapper = new TargetWrapper(target);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(hex, targetWrapper, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Hex blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Raven Hex: {target.CharacterName} (within Raven range)");

            return PlannedAction.Attack(hex, target,
                $"Hex on {target.CharacterName}", apCost);
        }

        protected PlannedAction PlanFamiliarPurificationDischarge(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Raven) return null;
            if (situation.Familiar == null || !situation.Familiar.IsConscious) return null;

            if (!FamiliarAPI.CanRavenUseAttackAbilities(situation.Unit)) return null;

            var abilities = situation.FamiliarAbilities;
            if (abilities == null) return null;

            AbilityData discharge = null;
            for (int i = 0; i < abilities.Count; i++)
            {
                if (FamiliarAbilities.IsPurificationDischarge(abilities[i]))
                {
                    discharge = abilities[i];
                    break;
                }
            }
            if (discharge == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(discharge);
            if (apCost > remainingAP) return null;

            int enemiesNearRaven = 0;
            float ravenEffectRadius = CombatAPI.TilesToMeters(4);
            for (int i = 0; i < situation.Enemies.Count; i++)
            {
                var enemy = situation.Enemies[i];
                if (enemy == null || !enemy.IsConscious) continue;
                if (CombatAPI.IsTargetOffLimits(enemy, situation.Unit)) continue;
                float dist = Vector3.Distance(situation.Familiar.Position, enemy.Position);
                if (dist <= ravenEffectRadius) enemiesNearRaven++;
            }
            if (enemiesNearRaven == 0) return null;

            List<string> unavailReasons;
            if (!CombatAPI.IsAbilityAvailable(discharge, out unavailReasons)) return null;
            if (discharge.IsRestricted) return null;

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Purification Discharge: {enemiesNearRaven} enemies near Raven");

            return PlannedAction.Buff(discharge, situation.Familiar,
                $"Purification Discharge ({enemiesNearRaven} enemies)", apCost);
        }

        protected PlannedAction PlanFamiliarCycle(Situation situation, ref float remainingAP,
            bool hasUsedWarpRelayThisTurn)
        {
            if (!hasUsedWarpRelayThisTurn)
                return null;

            if (situation.FamiliarType != PetType.Raven)
                return null;

            var cycle = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsCycleAbility(a));

            if (cycle == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(cycle);
            if (remainingAP < apCost) return null;

            var selfTarget = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(cycle, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Cycle blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Raven Complete the Cycle");

            return PlannedAction.Buff(cycle, situation.Unit,
                "Complete the Cycle (re-cast relay)", apCost);
        }

        protected PlannedAction PlanFamiliarFast(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Mastiff)
                return null;

            var fast = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsFastAbility(a));

            if (fast == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(fast);
            if (remainingAP < apCost) return null;

            if (AllyStateCache.HasBuff(situation.Familiar, fast)) return null;

            var selfTarget = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(fast, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Fast blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Mastiff Fast (mobility buff)");

            return PlannedAction.Buff(fast, situation.Unit,
                "Mastiff Fast (mobility)", apCost);
        }

        protected PlannedAction PlanFamiliarRoam(Situation situation, ref float remainingAP)
        {
            if (situation.FamiliarType != PetType.Mastiff)
                return null;

            var roam = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                a => FamiliarAbilities.IsRoamAbility(a));

            if (roam == null) return null;

            float apCost = CombatAPI.GetAbilityAPCost(roam);
            if (remainingAP < apCost) return null;

            var selfTarget = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(roam, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Roam blocked: {reason}");
                return null;
            }

            remainingAP -= apCost;
            Log.Planning.Info($"[{RoleName}] ★ Mastiff Roam (auto-attack mode)");

            return PlannedAction.Buff(roam, situation.Unit,
                "Mastiff Roam (autonomous)", apCost);
        }

        #endregion
    }
}
