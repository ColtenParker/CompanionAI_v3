using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using Kingmaker.Blueprints.Classes.Experience;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    public static class BuffPlanner
    {
        /// <summary>
        ///
        ///
        /// </summary>
        public static PlannedAction PlanUltimate(Situation situation, ref float remainingAP, string roleName)
        {
            var ultimates = situation.AvailableBuffs
                .Where(a => CombatAPI.IsUltimateAbility(a))
                .ToList();

            if (situation.AvailableAttacks != null)
            {
                var attackUltimates = situation.AvailableAttacks
                    .Where(a => CombatAPI.IsUltimateAbility(a))
                    .ToList();
                ultimates.AddRange(attackUltimates);
            }

            ultimates = ultimates
                .GroupBy(a => a.Blueprint?.AssetGuid?.ToString() ?? a.Name)
                .Select(g => g.First())
                .ToList();

            if (ultimates.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanUltimate: No ultimate abilities available");
                return null;
            }

            Log.Planning.Info($"[{roleName}] PlanUltimate: Found {ultimates.Count} ultimates: {string.Join(", ", ultimates.Select(a => a.Name))}");

            var scored = new List<(AbilityData Ability, float Score)>();
            for (int i = 0; i < ultimates.Count; i++)
            {
                float s = UtilityScorer.ScoreBuff(ultimates[i], situation);
                if (s > 0) scored.Add((ultimates[i], s));
            }
            scored.Sort((x, y) => y.Score.CompareTo(x.Score));

            if (scored.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanUltimate: All ultimates scored <= 0");
                return null;
            }

            for (int idx = 0; idx < scored.Count; idx++)
            {
                var ability = scored[idx].Ability;
                float cost = CombatAPI.GetEffectiveAPCost(ability);

                if (cost > 0 && cost > remainingAP)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanUltimate: {ability.Name} skipped (cost={cost:F1} > AP={remainingAP:F1})");
                    continue;
                }

                var action = BuildUltimateAction(ability, situation, cost, roleName, "★ ULTIMATE");
                if (action != null)
                {
                    remainingAP -= cost;
                    return action;
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanUltimate: All candidates failed");
            return null;
        }

        private static PlannedAction BuildUltimateAction(AbilityData ability, Situation situation, float cost, string roleName, string contextLabel)
        {
            var unit = situation.Unit;
            var targetType = CombatAPI.ClassifyUltimateTarget(ability);
            TargetWrapper target = null;
            string targetDesc = "";

            switch (targetType)
            {
                case CombatAPI.UltimateTargetType.ImmediateAttack:
                    var bestEnemy = situation.BestTarget ?? situation.NearestEnemy;
                    if (bestEnemy != null) { target = new TargetWrapper(bestEnemy); targetDesc = bestEnemy.CharacterName; }
                    break;

                case CombatAPI.UltimateTargetType.AllyBuff:
                    var bestAlly = SelectBestAllyForUltimate(situation);
                    if (bestAlly != null) { target = new TargetWrapper(bestAlly); targetDesc = bestAlly.CharacterName; }
                    break;

                case CombatAPI.UltimateTargetType.AreaEffect:
                    var bestPos = FindBestUltimatePosition(ability, situation);
                    if (bestPos.HasValue) { target = new TargetWrapper(bestPos.Value); targetDesc = $"({bestPos.Value.x:F1},{bestPos.Value.z:F1})"; }
                    break;

                case CombatAPI.UltimateTargetType.SelfBuff:
                    target = new TargetWrapper(unit); targetDesc = "self";
                    break;

                default:
                    target = new TargetWrapper(unit); targetDesc = "self(fallback)";
                    break;
            }

            if (target == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] {contextLabel}: {ability.Name} skipped - no valid target for {targetType}");
                return null;
            }

            string reason;
            if (!CombatAPI.CanUseAbilityOn(ability, target, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] {contextLabel}: {ability.Name} -> {targetDesc} failed: {reason}");
                return null;
            }

            Log.Planning.Info($"[{roleName}] {contextLabel}: {ability.Name} -> {targetDesc} (type={targetType}, heroic={ability.Blueprint?.IsHeroicAct})");

            switch (targetType)
            {
                case CombatAPI.UltimateTargetType.ImmediateAttack:
                    return PlannedAction.Attack(ability, target.Entity as BaseUnitEntity, $"{contextLabel} attack: {ability.Name}", cost);

                case CombatAPI.UltimateTargetType.AreaEffect:
                    return PlannedAction.PositionalBuff(ability, target.Point, $"{contextLabel} area: {ability.Name}", cost);

                default:
                    var buffTarget = (target.Entity as BaseUnitEntity) ?? unit;
                    return PlannedAction.Buff(ability, buffTarget, $"{contextLabel}: {ability.Name}", cost);
            }
        }

        private static BaseUnitEntity SelectBestAllyForUltimate(Situation situation)
        {
            if (situation.CombatantAllies == null || situation.CombatantAllies.Count == 0)
                return null;

            BaseUnitEntity bestAlly = null;
            float bestScore = float.MinValue;

            foreach (var ally in situation.CombatantAllies)
            {
                if (ally == null || !ally.IsConscious) continue;
                if (ally == situation.Unit) continue;

                float score = 0f;

                float hpPercent = CombatCache.GetHPPercent(ally);
                score += hpPercent;

                var settings = ModSettings.Instance?.GetOrCreateSettings(ally.UniqueId, ally.CharacterName);
                var role = settings?.Role ?? AIRole.Auto;
                if (role == AIRole.Auto)
                    role = RoleDetector.DetectOptimalRole(ally);

                if (role == AIRole.DPS) score += 50f;
                else if (role == AIRole.Tank) score += 20f;
                else if (role == AIRole.Support) score += 10f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestAlly = ally;
                }
            }

            if (bestAlly != null)
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[BuffPlanner] Best ally for ultimate: {bestAlly.CharacterName} (score={bestScore:F0})");

            return bestAlly;
        }

        private static Vector3? FindBestUltimatePosition(AbilityData ability, Situation situation)
        {
            bool isOffensive = ability.Blueprint?.NotOffensive != true;
            float radius = CombatAPI.GetAoERadius(ability);
            if (radius <= 0) radius = 3f;

            if (isOffensive)
            {
                var enemies = situation.Enemies?.Where(e => e != null && e.IsConscious
                    && !CombatAPI.IsTargetOffLimits(e, situation.Unit)).ToList();
                if (enemies == null || enemies.Count == 0) return null;

                var clusters = ClusterDetector.FindClusters(enemies, radius);
                if (clusters.Any())
                {
                    var bestCluster = clusters.OrderByDescending(c => c.Count).First();
                    return bestCluster.Center;
                }

                return situation.NearestEnemy?.Position;
            }
            else
            {
                var allies = situation.Allies?.Where(a => a != null && a.IsConscious).ToList();
                if (allies == null || allies.Count == 0) return null;

                return FindBestCoveragePosition(allies, radius,
                    CalculateAveragePosition(allies));
            }
        }

        public static PlannedAction PlanBuffWithReservation(Situation situation, ref float remainingAP, float reservedAP, string roleName, HashSet<string> plannedBuffGuids = null)
        {
            if (situation.BestBuff == null) return null;

            var buff = situation.BestBuff;

            string buffGuid = GetBuffGuid(buff);
            if (plannedBuffGuids != null && plannedBuffGuids.Contains(buffGuid))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Skip buff {buff.Name}: already planned this turn");
                return null;
            }

            float cost = CombatAPI.GetAbilityAPCost(buff);

            bool isEssential = IsEssentialBuff(buff, situation);
            if (!CanAffordBuffWithReservation(cost, remainingAP, reservedAP, isEssential))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Skip buff {buff.Name}: cost={cost:F1}, remaining={remainingAP:F1}, reserved={reservedAP:F1}");
                return null;
            }

            var target = new TargetWrapper(situation.Unit);
            string reason;
            if (CombatAPI.CanUseAbilityOn(buff, target, out reason))
            {
                remainingAP -= cost;
                plannedBuffGuids?.Add(buffGuid);
                Log.Planning.Info($"[{roleName}] Buff: {buff.Name} (cost={cost:F1})");
                return PlannedAction.Buff(buff, situation.Unit, $"Proactive buff: {buff.Name}", cost);
            }

            return null;
        }

        private static string GetBuffGuid(AbilityData buff)
        {
            return buff?.Blueprint?.AssetGuid?.ToString() ?? buff?.Name ?? "";
        }

        public static PlannedAction PlanDefensiveStanceWithReservation(Situation situation, ref float remainingAP, float reservedAP, string roleName, HashSet<string> plannedBuffGuids = null)
        {
            var target = new TargetWrapper(situation.Unit);

            foreach (var ability in situation.AvailableBuffs)
            {
                var info = AbilityDatabase.GetInfo(ability);
                if (info == null) continue;
                if (info.Timing != AbilityTiming.PreCombatBuff) continue;

                if (!AbilityDatabase.IsDefensiveStance(ability))
                    continue;

                string buffGuid = GetBuffGuid(ability);
                if (plannedBuffGuids != null && plannedBuffGuids.Contains(buffGuid)) continue;

                float cost = CombatAPI.GetAbilityAPCost(ability);

                bool isEssential = IsEssentialBuff(ability, situation);
                if (!CanAffordBuffWithReservation(cost, remainingAP, reservedAP, isEssential))
                    continue;

                if (AllyStateCache.HasBuff(situation.Unit, ability)) continue;

                string factReason;
                if (!CombatAPI.MeetsCasterFactRequirements(ability, out factReason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] DefensiveStance skipped - {factReason}");
                    continue;
                }

                string reason;
                if (CombatAPI.CanUseAbilityOn(ability, target, out reason))
                {
                    remainingAP -= cost;
                    plannedBuffGuids?.Add(buffGuid);
                    Log.Planning.Info($"[{roleName}] Defensive stance: {ability.Name}");
                    return PlannedAction.Buff(ability, situation.Unit, "Defensive stance priority", cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanApproachStance(Situation situation, bool preferOffensive, string roleName)
        {
            if (situation.AvailableBuffs == null || situation.AvailableBuffs.Count == 0) return null;

            AbilityData cautiousAbility = null;
            AbilityData confidentAbility = null;

            foreach (var ability in situation.AvailableBuffs)
            {
                if (AbilityDatabase.IsCautiousApproach(ability))
                    cautiousAbility = ability;
                else if (AbilityDatabase.IsConfidentApproach(ability))
                    confidentAbility = ability;
            }

            if (cautiousAbility == null && confidentAbility == null) return null;

            bool wantCautious;
            if (situation.IsHPLow)
            {
                wantCautious = true;
            }
            else if (situation.NearestEnemyDistance > 0f && situation.NearestEnemyDistance <= 2f && !preferOffensive)
            {
                wantCautious = true;
            }
            else if (situation.HasHittableEnemies && preferOffensive)
            {
                wantCautious = false;
            }
            else
            {
                wantCautious = !preferOffensive;
            }

            AbilityData chosen = wantCautious ? cautiousAbility : confidentAbility;
            if (chosen == null)
            {
                chosen = cautiousAbility ?? confidentAbility;
            }

            if (AllyStateCache.HasBuff(situation.Unit, chosen)) return null;

            var target = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(chosen, target, out reason)) return null;

            string stanceName = AbilityDatabase.IsCautiousApproach(chosen) ? "Cautious" : "Confident";
            Log.Planning.Info($"[{roleName}] Phase 1.8: {stanceName} Approach (HP={situation.HPPercent:F0}%, preferOffensive={preferOffensive})");
            return PlannedAction.Buff(chosen, situation.Unit, $"{stanceName} Approach stance", 0f);
        }

        public static PlannedAction PlanAttackBuffWithReservation(Situation situation, ref float remainingAP, float reservedAP, string roleName, HashSet<string> plannedBuffGuids = null)
        {
            if (situation.AvailableAttacks == null || situation.AvailableAttacks.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttackBuff skipped: No available attacks");
                return null;
            }

            if (!situation.HasHittableEnemies)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttackBuff skipped: No hittable enemies (attacks available but no valid targets)");
                return null;
            }

            float effectiveReservedAP = situation.HasHittableEnemies
                ? (situation.PrimaryAttack != null ? CombatAPI.GetAbilityAPCost(situation.PrimaryAttack) : 1f)
                : reservedAP;

            var selfTarget = new TargetWrapper(situation.Unit);

            AbilityData bestBuff = null;
            float bestScore = -1f;
            string bestBuffGuid = null;

            foreach (var buff in situation.AvailableBuffs)
            {
                var timing = AbilityDatabase.GetTiming(buff);
                if (timing != AbilityTiming.PreAttackBuff && timing != AbilityTiming.RighteousFury
                    && timing != AbilityTiming.SelfDamage)
                    continue;

                if (AbilityDatabase.IsRunAndGun(buff)) continue;
                if (AbilityDatabase.IsPostFirstAction(buff)) continue;

                string buffGuid = GetBuffGuid(buff);
                if (plannedBuffGuids != null && plannedBuffGuids.Contains(buffGuid)) continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);

                bool isEssential = IsEssentialBuff(buff, situation);
                if (!CanAffordBuffWithReservation(cost, remainingAP, effectiveReservedAP, isEssential))
                    continue;

                if (AllyStateCache.HasBuff(situation.Unit, buff)) continue;

                string reason;
                if (!CombatAPI.CanUseAbilityOn(buff, selfTarget, out reason))
                    continue;

                float score = ScoreAttackBuff(buff, situation, remainingAP);
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] AttackBuff candidate: {buff.Name} score={score:F0} cost={cost:F1}");

                if (score > bestScore)
                {
                    bestScore = score;
                    bestBuff = buff;
                    bestBuffGuid = buffGuid;
                }
            }

            if (bestBuff != null)
            {
                float cost = CombatAPI.GetAbilityAPCost(bestBuff);
                remainingAP -= cost;
                plannedBuffGuids?.Add(bestBuffGuid);
                Log.Planning.Info($"[{roleName}] Attack buff: {bestBuff.Name} (score={bestScore:F0})");
                return PlannedAction.Buff(bestBuff, situation.Unit, $"Attack buff (score={bestScore:F0})", cost);
            }

            return null;
        }

        private static float ScoreAttackBuff(AbilityData buff, Situation situation, float remainingAP)
        {
            float score = 10f;
            float cost = CombatAPI.GetAbilityAPCost(buff);
            var info = AbilityDatabase.GetInfo(buff);

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            if (cost <= 0f)
                score += 100f;

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            float attackAP = situation.PrimaryAttack != null ? CombatAPI.GetAbilityAPCost(situation.PrimaryAttack) : 2f;
            float apAfterBuff = remainingAP - cost;

            bool grantsExtraAttack = false;
            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(buff.Blueprint);
                if (runAction?.Actions?.Actions != null)
                {
                    foreach (var action in runAction.Actions.Actions)
                    {
                        if (action is ContextActionAddBonusAbilityUsage)
                        {
                            grantsExtraAttack = true;
                            break;
                        }
                    }
                }
            }
            catch { }

            if (grantsExtraAttack)
            {
                if (apAfterBuff < attackAP)
                    score += 80f;
                else
                    score += 40f;
                return score;
            }

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            float buffMultiplier = KillSimulator.EstimateBuffMultiplier(buff);
            score += (buffMultiplier - 1.0f) * 150f; // 1.3 → +45, 1.2 → +30

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            var classData = CombatAPI.GetClassificationData(buff);
            if (classData.HasCC || classData.HasHardCC)
            {
                var bestTarget = situation.BestTarget;
                if (bestTarget != null)
                {
                    var diffType = CombatAPI.GetDifficultyType(bestTarget);
                    bool isHighThreat = diffType >= UnitDifficultyType.Elite;
                    score += isHighThreat ? 35f : 15f;
                }
                else
                {
                    score += 15f;
                }
            }

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            if (buff.Blueprint?.AssetGuid?.ToString() == "0d8923eff3f94a5faf71bfe36ca19d70") // PiercingShot
            {
                var bestTarget = situation.BestTarget;
                if (bestTarget != null && CombatAPI.IsMarkedAsPrey(bestTarget))
                    score += 60f;
            }

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            if (info != null && (info.Flags & AbilityFlags.RequiresBurstAttack) != 0)
            {
                bool hasBurstWeapon = situation.PrimaryAttack != null &&
                    CombatAPI.GetClassificationData(situation.PrimaryAttack).IsBurst;
                if (!hasBurstWeapon)
                    score -= 200f;
                else
                    score += 20f;
            }

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            if (cost >= 2f && apAfterBuff < attackAP)
            {
                score -= 20f;
            }

            // ═══════════════════════════════════════════════
            // ═══════════════════════════════════════════════
            bool isSelfDamageBuff = (info != null && info.Timing == AbilityTiming.SelfDamage)
                || CombatAPI.IsSelfDamagingAbility(buff);
            if (isSelfDamageBuff)
            {
                float sdThreshold = (info != null && info.HPThreshold > 0) ? info.HPThreshold : Settings.SC.SelfDamageDefaultHPThreshold;
                float hpMargin = situation.HPPercent - sdThreshold;
                if (hpMargin < 10f)
                    score -= 30f;
                else if (hpMargin >= 30f)
                    score += 15f;
            }

            return score;
        }

        public static PlannedAction PlanTaunt(Situation situation, ref float remainingAP, string roleName)
        {
            var taunts = situation.AvailableBuffs
                .Where(a => AbilityDatabase.IsTaunt(a))
                .ToList();

            if (taunts.Count == 0) return null;

            foreach (var taunt in taunts)
            {
                float cost = CombatAPI.GetAbilityAPCost(taunt);
                if (cost > remainingAP) continue;

                if (AllyStateCache.HasBuff(situation.Unit, taunt)) continue;

                TargetWrapper target;
                if (taunt.Blueprint?.CanTargetSelf == true)
                {
                    target = new TargetWrapper(situation.Unit);
                }
                else if (taunt.Blueprint?.CanTargetFriends == true && taunt.Blueprint?.CanTargetEnemies == false)
                {
                    var allyToProtect = FindAllyNeedingProtection(situation);
                    if (allyToProtect != null)
                    {
                        target = new TargetWrapper(allyToProtect);
                        Log.Planning.Info($"[{roleName}] AllyTaunt: {taunt.Name} -> protecting {allyToProtect.CharacterName}");
                    }
                    else
                    {
                        continue;
                    }
                }
                else if (SituationAnalyzer.NearestAllowedEnemy(situation, situation.Unit) is BaseUnitEntity nearestAllowed)
                {
                    target = new TargetWrapper(nearestAllowed);
                }
                else
                {
                    continue;
                }

                string reason;
                if (CombatAPI.CanUseAbilityOn(taunt, target, out reason))
                {
                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Taunt: {taunt.Name}");
                    return PlannedAction.Buff(taunt, situation.Unit, "Taunt - enemies nearby", cost);
                }
            }

            return null;
        }

        private static BaseUnitEntity FindAllyNeedingProtection(Situation situation)
        {
            if (situation.CombatantAllies == null || situation.CombatantAllies.Count == 0)
                return null;

            BaseUnitEntity bestAlly = null;
            float bestScore = float.MinValue;

            foreach (var ally in situation.CombatantAllies)
            {
                if (ally == situation.Unit) continue;
                if (!ally.IsConscious) continue;

                float score = 0f;

                int nearbyEnemies = situation.Enemies?.Count(e =>
                    e.IsConscious && CombatCache.GetDistance(ally, e) <= 4.5f) ?? 0;

                score += nearbyEnemies * 50f;

                float hpPercent = CombatCache.GetHPPercent(ally);
                score += (1f - hpPercent / 100f) * 100f;


                if (score > bestScore && nearbyEnemies > 0)
                {
                    bestScore = score;
                    bestAlly = ally;
                }
            }

            return bestAlly;
        }

        public static PlannedAction PlanHeroicAct(Situation situation, ref float remainingAP, string roleName, HashSet<string> plannedBuffGuids = null)
        {
            var heroicAbilities = CollectHeroicActs(situation);
            if (heroicAbilities.Count == 0) return null;

            // Only true Heroic Acts wait for the carry; a Desperate Measure filed here is a low-Momentum tool.
            bool held = IsHeroicActHeld(situation, roleName);

            string unitId = situation.Unit.UniqueId;

            foreach (var heroic in heroicAbilities)
            {
                if (held && CombatAPI.IsHeroicActAbility(heroic)) continue;

                string heroicGuid = GetBuffGuid(heroic);
                if (plannedBuffGuids != null && plannedBuffGuids.Contains(heroicGuid)) continue;

                float cost = CombatAPI.GetEffectiveAPCost(heroic);
                if (cost > remainingAP) continue;

                if (AbilityDatabase.IsSingleUse(heroic) &&
                    AbilityUsageTracker.WasUsedRecently(unitId, heroic, 6000))
                {
                    continue;
                }

                if (AllyStateCache.HasBuff(situation.Unit, heroic)) continue;

                if (AbilityDatabase.PaysPerAttack(heroic) && !EnoughAttackWork(situation, out string why))
                {
                    Log.Planning.Info($"[{roleName}] Heroic Act {heroic.Name} saved: {why}");
                    continue;
                }

                var action = BuildUltimateAction(heroic, situation, cost, roleName, "Heroic Act");
                if (action != null)
                {
                    remainingAP -= cost;
                    plannedBuffGuids?.Add(heroicGuid);
                    return action;
                }
            }

            return null;
        }

        /// <summary>
        /// The turn holds more than one finishing shot's work, so a buff that pays per attack is worth casting: two or more
        /// enemies the unit can hit now (held-back enemies are not hittable), or one its best attack will not kill in one go.
        /// </summary>
        private static bool EnoughAttackWork(Situation situation, out string why)
        {
            var hittable = situation.HittableEnemies;
            int count = hittable?.Count ?? 0;
            if (count >= 2) { why = null; return true; }
            if (count == 0) { why = "no enemy it can hit"; return false; }

            var target = hittable[0];
            float best = 0f;
            foreach (var attack in situation.AvailableAttacks)
            {
                float dmg = CombatAPI.EstimateDamage(attack, target);
                if (dmg > best) best = dmg;
            }
            float hp = CombatAPI.GetActualHP(target);
            if (hp > best) { why = null; return true; }
            why = $"only {target.CharacterName} to hit and one attack (~{best:F0}) kills it ({hp:F0} HP)";
            return false;
        }

        /// <summary>
        /// Whether this unit should leave the Heroic Act window to the team's carry. An emergency or the last few
        /// enemies releases the hold. Used by every path that can cast a Heroic Act (PlanHeroicAct, PlanPostAction,
        /// PlanAllyBuff).
        /// </summary>
        internal static bool IsHeroicActHeld(Situation situation, string roleName)
        {
            if (!TeamBlackboard.Instance.IsHeroicActReservedForOther(situation.Unit)) return false;

            bool isEmergency = CombatAPI.GetHPPercent(situation.Unit) < Settings.SC.EmergencyHealHP;
            bool isCleanup = (situation.Enemies?.Count ?? 0) <= Settings.SC.CleanupEnemyCount;
            if (isEmergency || isCleanup) return false;

            if (Main.IsDebugEnabled)
                Log.Planning.Debug($"[{roleName}] HeroicAct held for priority unit {TeamBlackboard.Instance.HeroicActPriorityUnitId}");
            return true;
        }

        /// <summary>
        /// A momentum ability this phase should plan: a Heroic Act by the game's own flag, or anything the database
        /// files under HeroicAct (several Desperate Measures are filed there). Ones the database times as
        /// PostFirstAction (Daring Breach) are left to the post-action phase, which casts them after the first attack
        /// where they pay off.
        /// </summary>
        public static bool IsHeroicActCandidate(AbilityData ability)
        {
            if (ability == null) return false;
            if (!CombatAPI.IsHeroicActAbility(ability) && !AbilityDatabase.IsHeroicAct(ability)) return false;
            return AbilityDatabase.GetTiming(ability) != AbilityTiming.PostFirstAction;
        }

        /// <summary>
        /// Heroic Acts the unit can use now. Only AvailableBuffs is read: an act the analyzer filed as an attack,
        /// debuff or positional buff is planned by that list's own phase, and reading it here too would plan it twice.
        /// </summary>
        private static List<AbilityData> CollectHeroicActs(Situation situation)
        {
            var result = new List<AbilityData>();
            if (situation.AvailableBuffs == null) return result;

            var seen = new HashSet<string>();
            foreach (var ability in situation.AvailableBuffs)
            {
                if (IsHeroicActCandidate(ability) && seen.Add(GetBuffGuid(ability))) result.Add(ability);
            }
            return result;
        }

        public static PlannedAction PlanDebuff(Situation situation, BaseUnitEntity target, ref float remainingAP, string roleName, HashSet<string> plannedGuids = null)
        {
            var debuffs = situation.AvailableDebuffs;
            if (debuffs.Count == 0) return null;

            var targetWrapper = new TargetWrapper(target);

            foreach (var debuff in debuffs)
            {
                float cost = CombatAPI.GetAbilityAPCost(debuff);
                if (cost > remainingAP) continue;

                string debuffGuid = debuff.Blueprint?.AssetGuid?.ToString() ?? debuff.Name ?? "";
                if (plannedGuids != null && plannedGuids.Contains(debuffGuid)) continue;

                if (AllyStateCache.HasBuff(target, debuff)) continue;

                // Abilities a class module casts itself (a Navigator's pull and fear set up her cast)
                if (Characters.CharacterLayer.ReservesAbility(situation.Unit, debuff)) continue;

                var classData = CombatAPI.GetClassificationData(debuff);
                if (classData != null && (classData.HasHardCC || classData.HasCC))
                {
                    float resistance = CombatAPI.EstimateCCResistance(target);
                    if (resistance > Settings.SC.CCResistanceHighThreshold)
                    {
                        if (Main.IsDebugEnabled)
                            Log.Planning.Debug($"[{roleName}] CC {debuff.Name} suppressed vs {target.CharacterName} (resistance={resistance:F0}%)");
                        continue;
                    }
                }

                if (AbilityDatabase.IsExposeWeakness(debuff))
                {
                    int armor = CombatAPI.GetArmorAbsorption(target);
                    if (armor < Settings.SC.ExposeWeaknessMinArmor)
                    {
                        if (Main.IsDebugEnabled)
                            Log.Planning.Debug($"[{roleName}] ExposeWeakness skipped: {target.CharacterName} armor={armor} < {Settings.SC.ExposeWeaknessMinArmor}");
                        continue;
                    }
                }

                string reason;
                if (CombatAPI.CanUseAbilityOn(debuff, targetWrapper, out reason))
                {
                    if (!CombatHelpers.IsAttackSafeForTarget(debuff, situation.Unit, target, situation.Allies))
                    {
                        Log.Planning.Info($"[{roleName}] Debuff SKIPPED (AoE unsafe): {debuff.Name} -> {target.CharacterName}");
                        continue;
                    }

                    if (!CombatAPI.WillPointCastReachTarget(debuff, situation.Unit, target))
                    {
                        Log.Planning.Info($"[{roleName}] Debuff SKIPPED (target not in pattern): {debuff.Name} -> {target.CharacterName}");
                        continue;
                    }

                    remainingAP -= cost;
                    plannedGuids?.Add(debuffGuid);
                    Log.Planning.Info($"[{roleName}] Debuff: {debuff.Name} -> {target.CharacterName}");
                    return PlannedAction.Debuff(debuff, target, $"Debuff {target.CharacterName}", cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanMarker(Situation situation, BaseUnitEntity target, ref float remainingAP, string roleName)
        {
            var markers = situation.AvailableMarkers;
            if (markers.Count == 0) return null;
            if (target == null) return null;

            bool isHittable = situation.HittableEnemies != null && situation.HittableEnemies.Contains(target);
            if (!isHittable)
            {
                float distToTarget = CombatCache.GetDistanceInTiles(situation.Unit, target);
                float weaponRange = situation.PrimaryAttack != null
                    ? CombatAPI.GetAbilityRangeInTiles(situation.PrimaryAttack) : 1f;
                float moveRange = CombatAPI.GetCurrentMP(situation.Unit);  // MP is spent per cell, so it is already in tiles
                float reachRange = weaponRange + moveRange;

                if (distToTarget > reachRange)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Marker skipped: {target.CharacterName} unreachable " +
                        $"(dist={distToTarget:F1} > reach={reachRange:F1} = weapon {weaponRange:F1} + move {moveRange:F1})");
                    return null;
                }
            }

            var targetWrapper = new TargetWrapper(target);

            foreach (var marker in markers)
            {
                float cost = CombatAPI.GetAbilityAPCost(marker);
                if (cost > remainingAP) continue;

                if (AllyStateCache.HasBuff(target, marker)) continue;

                string reason;
                if (CombatAPI.CanUseAbilityOn(marker, targetWrapper, out reason))
                {
                    if (!CombatAPI.WillPointCastReachTarget(marker, situation.Unit, target))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Marker skipped: {marker.Name} target not in pattern");
                        continue;
                    }

                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Marker: {marker.Name} -> {target.CharacterName}");
                    return PlannedAction.Debuff(marker, target, $"Mark {target.CharacterName}", cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanDefensiveBuff(Situation situation, ref float remainingAP, string roleName, HashSet<string> plannedBuffGuids = null)
        {
            var target = new TargetWrapper(situation.Unit);

            var defensiveBuffs = situation.AvailableBuffs
                .Where(a => !AllyStateCache.HasBuff(situation.Unit, a))
                .Where(a => AbilityDatabase.IsDefensiveStance(a))
                .ToList();

            foreach (var buff in defensiveBuffs)
            {
                string buffGuid = GetBuffGuid(buff);
                if (plannedBuffGuids != null && plannedBuffGuids.Contains(buffGuid)) continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > remainingAP) continue;

                string reason;
                if (CombatAPI.CanUseAbilityOn(buff, target, out reason))
                {
                    remainingAP -= cost;
                    plannedBuffGuids?.Add(buffGuid);
                    return PlannedAction.Buff(buff, situation.Unit, "Defensive buff", cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanPositionalBuff(Situation situation, ref float remainingAP, HashSet<string> usedBuffGuids, string roleName,
            IEnumerable<PlannedAction> plannedActions = null)
        {
            var positionalBuffs = situation.AvailablePositionalBuffs;
            if (positionalBuffs == null || positionalBuffs.Count == 0) return null;

            var allies = situation.CombatantAllies.Where(a => a != null && !a.LifeState.IsDead).ToList();
            allies.Add(situation.Unit);

            if (allies.Count == 0) return null;

            var roleGroups = ClassifyAlliesByRole(allies);
            var plannedZones = StrategistZones.GetPlannedZones(plannedActions);

            foreach (var buff in positionalBuffs)
            {
                string buffGuid = buff.Blueprint?.AssetGuid?.ToString() ?? buff.Name;
                if (usedBuffGuids != null && usedBuffGuids.Contains(buffGuid))
                    continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > remainingAP) continue;

                float aoERadius = CombatAPI.GetAoERadius(buff);
                if (aoERadius <= 0)
                {
                    try
                    {
                        var spawnAction = buff.Blueprint?.ElementsArray?
                            .OfType<ContextActionSpawnAreaEffect>()
                            .FirstOrDefault();
                        aoERadius = spawnAction?.AreaEffect?.Pattern?.Radius ?? 3;
                    }
                    catch
                    {
                        aoERadius = 3f;
                    }
                }

                var zoneTypeEnum = GetZoneTypeFromAbility(buff);
                List<BaseUnitEntity> targetGroup;
                string zoneType;

                if (zoneTypeEnum.HasValue)
                {
                    switch (zoneTypeEnum.Value)
                    {
                        case StrategistTacticsAreaEffectType.Frontline:
                            targetGroup = roleGroups.tankOrMelee;
                            zoneType = "Frontline";
                            break;
                        case StrategistTacticsAreaEffectType.Backline:
                            targetGroup = roleGroups.supports;
                            zoneType = "Backline";
                            break;
                        case StrategistTacticsAreaEffectType.Rear:
                            targetGroup = roleGroups.rangedDPS;
                            zoneType = "Rear";
                            break;
                        default:
                            targetGroup = allies;
                            zoneType = "Zone";
                            break;
                    }
                }
                else
                {
                    targetGroup = allies;
                    zoneType = "Zone";
                }

                Vector3 preferredPosition = FindBestCoveragePosition(
                    targetGroup.Count > 0 ? targetGroup : allies,
                    aoERadius,
                    CalculateAveragePosition(allies));

                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] {buff.Name} ({zoneType}): radius={aoERadius:F1}m, targetGroup={targetGroup.Count} units");

                Vector3 targetPosition = preferredPosition;
                if (CombatAPI.IsStrategistZoneAbility(buff))
                {
                    // Game rule: zones of different types may not overlap, including zones planned earlier this turn
                    var placement = StrategistZones.FindPlacement(buff, situation.Unit, preferredPosition, aoERadius * 2f, plannedZones);
                    if (!placement.HasValue)
                    {
                        Log.Planning.Info($"[{roleName}] PositionalBuff: {buff.Name} skipped - no position that avoids other Strategist zones");
                        usedBuffGuids?.Add(buffGuid);
                        continue;
                    }
                    if (placement.Value != preferredPosition)
                        Log.Planning.Info($"[{roleName}] PositionalBuff: {buff.Name} moved to avoid overlapping another Strategist zone");
                    targetPosition = placement.Value;
                }

                var target = new TargetWrapper(targetPosition);
                string reason;
                if (CombatAPI.CanUseAbilityOn(buff, target, out reason))
                {
                    remainingAP -= cost;
                    usedBuffGuids?.Add(buffGuid);
                    Log.Planning.Info($"[{roleName}] PositionalBuff: {buff.Name} ({zoneType}, r={aoERadius:F1}m) at ({targetPosition.x:F1}, {targetPosition.z:F1})");
                    return PlannedAction.PositionalBuff(buff, targetPosition, $"{zoneType} zone", cost);
                }
            }

            return null;
        }

        private static (List<BaseUnitEntity> tankOrMelee, List<BaseUnitEntity> supports, List<BaseUnitEntity> rangedDPS)
            ClassifyAlliesByRole(List<BaseUnitEntity> allies)
        {
            var tankOrMelee = new List<BaseUnitEntity>();
            var supports = new List<BaseUnitEntity>();
            var rangedDPS = new List<BaseUnitEntity>();

            foreach (var ally in allies)
            {
                var settings = ModSettings.Instance?.GetOrCreateSettings(ally.UniqueId, ally.CharacterName);
                var role = settings?.Role ?? AIRole.Auto;
                var rangePreference = settings?.RangePreference ?? RangePreference.Adaptive;

                if (role == AIRole.Auto)
                    role = RoleDetector.DetectOptimalRole(ally);

                if (role == AIRole.Tank || (role == AIRole.DPS && rangePreference == RangePreference.PreferMelee))
                    tankOrMelee.Add(ally);
                else if (role == AIRole.Support)
                    supports.Add(ally);
                else if (role == AIRole.DPS && rangePreference == RangePreference.PreferRanged)
                    rangedDPS.Add(ally);
                else
                    supports.Add(ally);
            }

            string tankNames = string.Join(", ", tankOrMelee.Select(a => a.CharacterName));
            string supportNames = string.Join(", ", supports.Select(a => a.CharacterName));
            string rangedNames = string.Join(", ", rangedDPS.Select(a => a.CharacterName));
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[BuffPlanner] Role groups: Tank/Melee=[{tankNames}], Support=[{supportNames}], Ranged=[{rangedNames}]");

            return (tankOrMelee, supports, rangedDPS);
        }

        private static Vector3 FindBestCoveragePosition(List<BaseUnitEntity> targets, float radius, Vector3 fallback)
        {
            if (targets == null || targets.Count == 0)
                return fallback;

            if (targets.Count == 1)
                return targets[0].Position;

            var candidates = new List<(Vector3 pos, int count, float score)>();

            foreach (var target in targets)
            {
                if (target == null || !target.IsConscious) continue;

                var (count, score) = EvaluateCoverageAt(target.Position, targets, radius);
                candidates.Add((target.Position, count, score));
            }

            for (int i = 0; i < targets.Count; i++)
            {
                for (int j = i + 1; j < targets.Count; j++)
                {
                    var t1 = targets[i];
                    var t2 = targets[j];
                    if (t1 == null || t2 == null || !t1.IsConscious || !t2.IsConscious) continue;

                    if (CombatCache.GetDistanceInTiles(t1, t2) > radius * 2) continue;

                    Vector3 midpoint = (t1.Position + t2.Position) / 2f;
                    var (count, score) = EvaluateCoverageAt(midpoint, targets, radius);
                    candidates.Add((midpoint, count, score));
                }
            }

            var best = (pos: Vector3.zero, count: 0, score: 0f);
            float bestComposite = float.MinValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                float composite = c.count * 100000f + c.score;
                if (composite > bestComposite)
                {
                    bestComposite = composite;
                    best = c;
                }
            }

            if (best.count > 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[BuffPlanner] Best coverage: {best.count} units at ({best.pos.x:F1}, {best.pos.z:F1}), score={best.score:F0}");
                return best.pos;
            }

            return fallback;
        }

        private static (int count, float score) EvaluateCoverageAt(Vector3 position, List<BaseUnitEntity> targets, float radius)
        {
            int count = 0;
            float score = 0f;
            const float HIT_SCORE = 10000f;

            foreach (var target in targets)
            {
                if (target == null || !target.IsConscious) continue;

                float dist = CombatAPI.MetersToTiles(Vector3.Distance(position, target.Position));
                if (dist <= radius)
                {
                    count++;
                    score += HIT_SCORE - dist * dist;
                }
            }

            return (count, score);
        }

        public static PlannedAction PlanStratagem(Situation situation, ref float remainingAP, string roleName)
        {
            var stratagems = situation.AvailableStratagems;
            if (stratagems == null || stratagems.Count == 0) return null;

            var zoneInfos = GetStrategistZonesWithInfo(situation.Unit, situation);
            if (zoneInfos.Count == 0) return null;

            var sortedStratagems = stratagems
                .OrderBy(s => GetStratagemPriority(s, situation))
                .ToList();

            foreach (var stratagem in sortedStratagems)
            {
                float cost = CombatAPI.GetAbilityAPCost(stratagem);
                if (cost > remainingAP) continue;

                var bestZone = SelectBestZoneForStratagem(stratagem, zoneInfos, situation);
                if (bestZone == null) continue;

                var target = new TargetWrapper(bestZone.Position);
                string reason;
                if (CombatAPI.CanUseAbilityOn(stratagem, target, out reason))
                {
                    remainingAP -= cost;
                    string stratagemType = GetStratagemType(stratagem);
                    Log.Planning.Info($"[{roleName}] Stratagem: {stratagem.Name} ({stratagemType}) -> {bestZone.ZoneType} (allies={bestZone.AllyCount}, enemies={bestZone.EnemyCount})");
                    return PlannedAction.PositionalBuff(stratagem, bestZone.Position,
                        $"Stratagem: {stratagemType} on {bestZone.ZoneType}", cost);
                }
            }

            return null;
        }

        private static ZoneInfo SelectBestZoneForStratagem(AbilityData stratagem, List<ZoneInfo> zones, Situation situation)
        {
            if (zones == null || zones.Count == 0) return null;

            string type = GetStratagemType(stratagem);

            switch (type)
            {
                case "Killzone":
                    return zones.OrderByDescending(z => z.EnemyCount).FirstOrDefault();

                case "Overwhelming":
                    return zones.Where(z => z.EnemyCount > 0 && z.AllyCount > 0)
                               .OrderByDescending(z => z.AllyCount)
                               .FirstOrDefault() ?? zones.FirstOrDefault();

                case "Stronghold":
                    return zones.OrderByDescending(z => z.LowHPAllyCount)
                               .ThenByDescending(z => z.AllyCount)
                               .FirstOrDefault();

                case "Trenchline":
                    return zones.FirstOrDefault(z => z.ZoneType == "Frontline")
                        ?? zones.OrderByDescending(z => z.EnemyCount).FirstOrDefault();

                case "CombatLocus":
                    return zones.OrderByDescending(z => z.AllyCount).FirstOrDefault();

                case "Blitz":
                    return zones.FirstOrDefault(z => z.ZoneType == "Frontline")
                        ?? zones.FirstOrDefault();

                default:
                    return zones.FirstOrDefault();
            }
        }

        private static List<ZoneInfo> GetStrategistZonesWithInfo(BaseUnitEntity caster, Situation situation)
        {
            var zones = new List<ZoneInfo>();

            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return zones;

                foreach (var areaEffect in areaEffects)
                {
                    var bp = areaEffect.Blueprint;
                    if (bp == null || !bp.IsStrategistAbility) continue;
                    if (areaEffect.Context?.MaybeCaster != caster) continue;

                    var zonePos = areaEffect.View?.ViewTransform?.position ?? areaEffect.Position;

                    float zoneRadiusTiles = bp.Pattern?.Radius ?? 3;

                    string zoneType = bp.TacticsAreaEffectType.ToString();  // "Frontline", "Backline", "Rear"

                    int allyCount = 0, enemyCount = 0, lowHPAllyCount = 0;

                    if (situation.CombatantAllies != null)
                    {
                        foreach (var ally in situation.CombatantAllies)
                        {
                            if (ally == null || ally.LifeState.IsDead) continue;
                            float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(ally.Position, zonePos));
                            if (distTiles <= zoneRadiusTiles)
                            {
                                allyCount++;
                                if (CombatCache.GetHPPercent(ally) < 50f)
                                    lowHPAllyCount++;
                            }
                        }
                    }

                    if (situation.Enemies != null)
                    {
                        foreach (var enemy in situation.Enemies)
                        {
                            if (enemy == null || enemy.LifeState.IsDead) continue;
                            float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(enemy.Position, zonePos));
                            if (distTiles <= zoneRadiusTiles)
                                enemyCount++;
                        }
                    }

                    zones.Add(new ZoneInfo
                    {
                        Position = zonePos,
                        ZoneType = zoneType,
                        Radius = zoneRadiusTiles,
                        AllyCount = allyCount,
                        EnemyCount = enemyCount,
                        LowHPAllyCount = lowHPAllyCount
                    });

                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[BuffPlanner] Zone {zoneType} (radius={zoneRadiusTiles:F1} tiles): allies={allyCount}, enemies={enemyCount}, lowHP={lowHPAllyCount}");
                }
            }
            catch (Exception e)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[BuffPlanner] Error getting zone info: {e.Message}");
            }

            return zones;
        }

        /// <summary>
        /// Run and Gun's payoff is one bonus weapon attack (1 AP cheaper, outside the attack limit), and it leaves the caster
        /// Winded for 2 rounds. Worth it only if such an attack can follow: an enemy remains, and some available weapon attack
        /// fits the AP left after it (with the discount) and the ammo left after the attacks already in this plan.
        /// Reads the unit's weapon attacks directly (see the loop), not the available list.
        /// </summary>
        private static bool RunAndGunHasFollowUp(Situation situation, float apAfter, List<PlannedAction> plannedActions)
        {
            if (situation.Enemies == null || situation.Enemies.Count == 0) return false;

            // CurrentAmmo is the primary hand's (-1 when that hand holds no ranged weapon): then skip the ammo test (fails open).
            int ammoLeft = situation.CurrentAmmo;
            bool trackAmmo = ammoLeft >= 0;
            if (trackAmmo && plannedActions != null)
            {
                foreach (var planned in plannedActions)
                {
                    if (planned?.Ability == null) continue;
                    if (planned.Type == ActionType.Reload)
                    {
                        int max = planned.Ability.Weapon?.Blueprint?.WarhammerMaxAmmo ?? -1;
                        if (max > 0) ammoLeft = max;
                    }
                    else if (planned.Type == ActionType.Attack && planned.Ability.IsWeaponAttackThatRequiresAmmo)
                        ammoLeft -= planned.Ability.AmmoRequired;
                }
            }

            // Read the unit's weapon attacks directly: once the turn's first attack is made the game marks the others
            // unavailable (attack limit), but Run and Gun's bonus attack is outside that limit.
            foreach (var fact in situation.Unit.Abilities.RawFacts)
            {
                var attack = fact?.Data;
                if (attack == null || attack.Weapon == null || AbilityDatabase.IsReload(attack)) continue;
                if (trackAmmo && attack.IsWeaponAttackThatRequiresAmmo && AmmoNeededWith(attack, ammoLeft) > ammoLeft) continue;
                if (Math.Max(0f, CombatAPI.GetEffectiveAPCost(attack) - 1f) > apAfter) continue;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Ammo the attack will need once the weapon holds `ammo` rounds. Mirrors AbilityData.AmmoRequired, which uses the ammo
        /// held now: a burst takes min(max(ammo, 2), rate of fire) (no cap for weapons holding at most 1), anything else 1,
        /// plus AdditionalAmmoCost (recovered as AmmoRequired minus the shots at the current ammo).
        /// </summary>
        private static int AmmoNeededWith(AbilityData attack, int ammo)
        {
            int Shots(int held)
            {
                if (!attack.IsBurstAttack) return 1;
                int cap = attack.Weapon != null && attack.Weapon.Blueprint.WarhammerMaxAmmo > 1 ? Math.Max(held, 2) : int.MaxValue;
                return Math.Min(cap, attack.RateOfFire);
            }
            int extra = attack.AmmoRequired - Shots(attack.Weapon?.CurrentAmmo ?? 0);
            return Shots(ammo) + Math.Max(0, extra);
        }

        private class ZoneInfo
        {
            public Vector3 Position { get; set; }
            public string ZoneType { get; set; }
            public float Radius { get; set; }
            public int AllyCount { get; set; }
            public int EnemyCount { get; set; }
            public int LowHPAllyCount { get; set; }
        }

        public static PlannedAction PlanPostAction(Situation situation, ref float remainingAP, string roleName, bool attackPlanned = false,
            List<PlannedAction> plannedActions = null)
        {
            if (!situation.HasPerformedFirstAction && !attackPlanned) return null;

            var runAndGun = situation.RunAndGunAbility;
            if (runAndGun != null)
            {
                float ragCost = CombatAPI.GetAbilityAPCost(runAndGun);
                if (ragCost <= remainingAP && !RunAndGunHasFollowUp(situation, remainingAP - ragCost, plannedActions))
                {
                    Log.Planning.Info($"[{roleName}] Phase 6: {runAndGun.Name} skipped - no attack could follow it (ammo or AP); its bonus attack would be wasted and the caster Winded");
                }
                else if (ragCost <= remainingAP)
                {
                    var selfTarget = new TargetWrapper(situation.Unit);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(runAndGun, selfTarget, out reason))
                    {
                        remainingAP -= ragCost;
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Phase 6: Planning {runAndGun.Name} (attackPlanned={attackPlanned})");
                        return PlannedAction.Buff(runAndGun, situation.Unit, "Run and Gun", ragCost);
                    }
                }
            }

            if (situation.PostFirstActionAbilities == null || situation.PostFirstActionAbilities.Count == 0)
                return null;

            AbilityData bestAbility = null;
            float bestScore = 0f;

            foreach (var ability in situation.PostFirstActionAbilities)
            {
                if (AbilityDatabase.IsRunAndGun(ability)) continue;
                // A Heroic Act filed as a post-action (Daring Breach) follows the same team hold as the others.
                if (CombatAPI.IsHeroicActAbility(ability) && IsHeroicActHeld(situation, roleName)) continue;

                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > remainingAP) continue;

                var info = AbilityDatabase.GetInfo(ability);

                if (info != null && info.HPThreshold > 0f)
                {
                    float hpPct = CombatCache.GetHPPercent(situation.Unit);
                    if (hpPct < info.HPThreshold) continue;
                }

                TargetWrapper target;
                bool isAllyTarget = info != null && (info.Flags & AbilityFlags.AllyTarget) != 0;

                if (isAllyTarget)
                {
                    var bestAlly = TargetScorer.SelectBestAllyForBuff(situation.CombatantAllies, situation);
                    if (bestAlly == null) continue;
                    target = new TargetWrapper(bestAlly);
                }
                else
                {
                    target = new TargetWrapper(situation.Unit);
                }

                string reason;
                if (!CombatAPI.CanUseAbilityOn(ability, target, out reason)) continue;

                float score = 10f;

                float mpRecovery = CombatAPI.GetAbilityMPRecovery(ability);
                if (mpRecovery > 0f)
                {
                    score += 20f;
                    if (situation.NearestEnemyDistanceTiles > situation.CurrentMP + 2f)
                        score += 30f;
                }

                if (isAllyTarget && AbilityDatabase.IsTurnGrantAbility(ability))
                    score += 60f;

                if (info != null && info.Timing == AbilityTiming.PostFirstAction && mpRecovery <= 0f && !isAllyTarget)
                    score += 15f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestAbility = ability;
                }
            }

            if (bestAbility != null)
            {
                float cost = CombatAPI.GetAbilityAPCost(bestAbility);
                var info = AbilityDatabase.GetInfo(bestAbility);
                bool isAllyTarget = info != null && (info.Flags & AbilityFlags.AllyTarget) != 0;

                TargetWrapper finalTarget;
                if (isAllyTarget)
                {
                    var bestAlly = TargetScorer.SelectBestAllyForBuff(situation.CombatantAllies, situation);
                    finalTarget = new TargetWrapper(bestAlly ?? situation.Unit);
                }
                else
                {
                    finalTarget = new TargetWrapper(situation.Unit);
                }

                remainingAP -= cost;
                Log.Planning.Info($"[{roleName}] Phase 6: PostAction {bestAbility.Name} (score={bestScore:F0})");
                return PlannedAction.Buff(bestAbility, finalTarget.Entity as BaseUnitEntity ?? situation.Unit,
                    $"PostAction: {bestAbility.Name}", cost);
            }

            return null;
        }

        public static PlannedAction PlanTurnEndingAbility(Situation situation, ref float remainingAP, string roleName)
        {
            var turnEndingAbilities = situation.AvailableBuffs
                .Where(a => AbilityDatabase.IsTurnEnding(a))
                .ToList();

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: TurnEndingAbilities={turnEndingAbilities.Count}, AP={remainingAP:F1}");

            if (turnEndingAbilities.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: No TurnEnding abilities in AvailableBuffs");
                return null;
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: Found: {string.Join(", ", turnEndingAbilities.Select(a => a.Name))}");

            turnEndingAbilities = turnEndingAbilities
                .Where(a => !CombatAPI.IsAbilityOnCooldownWithGroups(a))
                .ToList();

            if (turnEndingAbilities.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: All TurnEnding abilities on cooldown (including group cooldowns)");
                return null;
            }

            foreach (var ability in turnEndingAbilities)
            {
                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > remainingAP)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: {ability.Name} skipped - AP cost {cost:F1} > remaining {remainingAP:F1}");
                    continue;
                }

                if (AbilityDatabase.IsSpringAttackAbility(ability))
                {
                    if (!CombatAPI.CanUseSpringAttackAbility(situation.Unit))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: {ability.Name} skipped - no gap closer used and at start position");
                        continue;
                    }
                    int reverseHits = LandingDamage.CountSpringAttackLandingHits(situation.Unit, situation);
                    if (reverseHits == 0)
                    {
                        Log.Planning.Info($"[{roleName}] PlanTurnEnding: {ability.Name} skipped - no reverse landing would hit an enemy");
                        continue;
                    }
                    Log.Planning.Info($"[{roleName}] SpringAttack condition met - can use {ability.Name} ({reverseHits} reverse landing(s) hit enemies)");
                }

                bool isPointTarget = ability.Blueprint?.CanTargetPoint == true && ability.Blueprint?.CanTargetSelf != true;
                bool canTargetSelf = ability.Blueprint?.CanTargetSelf ?? true;

                var dbInfo = AbilityDatabase.GetInfo(ability);
                if (dbInfo != null && (dbInfo.Flags & AbilityFlags.PointTarget) != 0)
                    isPointTarget = true;

                bool isOverwatchStyle = isPointTarget && AbilityDatabase.IsDefensiveStance(ability);
                float offsetDistance = isOverwatchStyle ? 5f : 1.5f;

                Vector3 targetPoint = situation.Unit.Position;
                if (isPointTarget && (!canTargetSelf || isOverwatchStyle))
                {
                    var nearestEnemy = situation.NearestEnemy;
                    if (nearestEnemy != null)
                    {
                        var direction = (nearestEnemy.Position - situation.Unit.Position).normalized;
                        if (direction.sqrMagnitude > 0.01f)
                        {
                            targetPoint = situation.Unit.Position + direction * offsetDistance;
                        }
                        else
                        {
                            targetPoint = situation.Unit.Position + Vector3.forward * offsetDistance;
                        }
                    }
                    else
                    {
                        targetPoint = situation.Unit.Position + Vector3.forward * offsetDistance;
                    }
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: {ability.Name} using offset point ({targetPoint.x:F1},{targetPoint.z:F1}){(isOverwatchStyle ? " [Overwatch cone]" : "")}");
                }

                TargetWrapper target = isPointTarget ? new TargetWrapper(targetPoint) : new TargetWrapper(situation.Unit);
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: {ability.Name} isPointTarget={isPointTarget}, canTargetSelf={canTargetSelf}");

                string reason;
                if (CombatAPI.CanUseAbilityOn(ability, target, out reason))
                {
                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Turn ending: {ability.Name}");

                    if (isPointTarget)
                    {
                        return PlannedAction.PositionalAttack(ability, targetPoint, "Turn ending ability (point)", cost, requiresEnemyOccupancy: false);
                    }
                    return PlannedAction.Buff(ability, situation.Unit, "Turn ending ability", cost);
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: {ability.Name} CanUseAbilityOn=false, reason={reason}");
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanTurnEnding: All abilities failed");
            return null;
        }

        #region Helper Methods

        public static bool IsEssentialBuff(AbilityData ability, Situation situation)
        {
            if (ability == null) return false;

            if (situation.IsHPCritical)
            {
                if (AbilityDatabase.IsHealing(ability) ||
                    AbilityDatabase.IsDefensiveStance(ability))
                    return true;
            }

            var role = situation.CharacterSettings?.Role ?? AIRole.Auto;
            if (role == AIRole.Tank)
            {
                if (AbilityDatabase.IsDefensiveStance(ability))
                    return true;
            }

            return false;
        }

        public static bool CanAffordBuffWithReservation(float buffCost, float remainingAP, float reservedAP, bool isEssential)
        {
            if (buffCost <= 0f)
                return true;

            if (isEssential)
                return buffCost <= remainingAP;

            return buffCost <= (remainingAP - reservedAP);
        }

        private static Vector3 CalculateEnemyCenter(Situation situation)
        {
            var livingEnemies = situation.Enemies.Where(e => e != null && !e.LifeState.IsDead).ToList();
            if (livingEnemies.Count > 0)
            {
                return CalculateAveragePosition(livingEnemies);
            }
            else
            {
                var forward = situation.Unit.Forward;
                if (forward == Vector3.zero) forward = Vector3.forward;
                return situation.Unit.Position + forward * 20f;
            }
        }

        private static Vector3 CalculateAveragePosition(IEnumerable<BaseUnitEntity> units)
        {
            var list = units.ToList();
            if (list.Count == 0) return Vector3.zero;

            Vector3 sum = Vector3.zero;
            foreach (var unit in list)
            {
                sum += unit.Position;
            }
            return sum / list.Count;
        }

        private static StrategistTacticsAreaEffectType? GetZoneTypeFromAbility(AbilityData ability)
        {
            if (ability?.Blueprint == null) return null;

            try
            {
                var spawnAction = ability.Blueprint.ElementsArray?
                    .OfType<ContextActionSpawnAreaEffect>()
                    .FirstOrDefault();

                if (spawnAction?.AreaEffect == null) return null;

                return spawnAction.AreaEffect.TacticsAreaEffectType;
            }
            catch
            {
                return null;
            }
        }

        private static readonly Dictionary<string, string> StratagemGuidToType = new Dictionary<string, string>
        {
            { "7005fbf810a64264893cd18fc0187b39", "Blitz" },
            { "b6fa6a9130a64255933ca0144f28dd03", "CombatLocus" },
            { "ab86bcee2036424c90dd12c2ad3fab39", "Killzone" },
            { "7a5637714948456686eeaafa37f51813", "Overwhelming" },
            { "111f6e8111ae4d30a9d5d6d06027281d", "Stronghold" },
            { "0e89f6eda1ae4960aeebfed0737289a3", "Trenchline" }
        };

        private static readonly Dictionary<string, int> StratagemGuidToPriority = new Dictionary<string, int>
        {
            { "ab86bcee2036424c90dd12c2ad3fab39", 2 },  // Killzone
            { "7a5637714948456686eeaafa37f51813", 3 },  // Overwhelming
            { "b6fa6a9130a64255933ca0144f28dd03", 4 },  // CombatLocus
            { "111f6e8111ae4d30a9d5d6d06027281d", 5 },  // Stronghold
            { "0e89f6eda1ae4960aeebfed0737289a3", 6 },  // Trenchline
            { "7005fbf810a64264893cd18fc0187b39", 7 }   // Blitz
        };

        private static readonly HashSet<string> DefensiveStratagemGuids = new HashSet<string>
        {
            "111f6e8111ae4d30a9d5d6d06027281d",  // Stronghold
            "0e89f6eda1ae4960aeebfed0737289a3"   // Trenchline
        };

        private static int GetStratagemPriority(AbilityData stratagem, Situation situation)
        {
            string guid = stratagem.Blueprint?.AssetGuid?.ToString();
            if (guid == null) return 10;

            if (situation.HPPercent < 50f && DefensiveStratagemGuids.Contains(guid))
                return 1;

            if (StratagemGuidToPriority.TryGetValue(guid, out int priority))
                return priority;

            return 10;
        }

        private static string GetStratagemType(AbilityData stratagem)
        {
            string guid = stratagem.Blueprint?.AssetGuid?.ToString();
            if (guid != null && StratagemGuidToType.TryGetValue(guid, out var type))
                return type;

            return "Stratagem";
        }

        #endregion
    }
}
