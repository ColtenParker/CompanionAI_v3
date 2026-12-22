using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using Kingmaker.Utility;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    public static class AttackPlanner
    {
        private static readonly List<BaseUnitEntity> _sharedCandidateTargets = new List<BaseUnitEntity>(16);
        private static readonly List<AbilityData> _sharedAbilityList = new List<AbilityData>(8);

        public static PlannedAction PlanAttack(Situation situation, ref float remainingAP,
            string roleName, BaseUnitEntity preferTarget = null,
            HashSet<string> excludeTargetIds = null, HashSet<string> excludeAbilityGuids = null,
            AttackPhaseContext context = null)
        {
            _sharedCandidateTargets.Clear();
            var candidateTargets = _sharedCandidateTargets;

            if (preferTarget != null && !IsExcluded(preferTarget, excludeTargetIds))
                candidateTargets.Add(preferTarget);

            if (situation.BestTarget != null && !candidateTargets.Contains(situation.BestTarget) && !IsExcluded(situation.BestTarget, excludeTargetIds))
                candidateTargets.Add(situation.BestTarget);

            foreach (var hittable in situation.HittableEnemies)
            {
                if (hittable != null && !candidateTargets.Contains(hittable) && !IsExcluded(hittable, excludeTargetIds))
                    candidateTargets.Add(hittable);
            }

            var nearestAllowed = SituationAnalyzer.NearestAllowedEnemy(situation, situation.Unit);
            if (nearestAllowed != null && !candidateTargets.Contains(nearestAllowed) && !IsExcluded(nearestAllowed, excludeTargetIds))
                candidateTargets.Add(nearestAllowed);

            if (candidateTargets.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttack: No candidate targets");
                return null;
            }

            int attackNullCount = 0;
            int apInsufficientCount = 0;
            int canUseFailedCount = 0;

            foreach (var target in candidateTargets)
            {
                var attack = SelectBestAttack(situation, target, excludeAbilityGuids, context);
                if (attack == null)
                {
                    attackNullCount++;
                    continue;
                }

                float cost = CombatAPI.GetEffectiveAPCost(attack);
                if (cost > remainingAP)
                {
                    apInsufficientCount++;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttack: {attack.Name} too expensive ({cost:F1} > {remainingAP:F1} AP)");
                    continue;
                }

                var targetWrapper = new TargetWrapper(target);
                string reason;
                if (CombatAPI.CanUseAbilityOn(attack, targetWrapper, out reason))
                {
                    remainingAP -= cost;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Attack: {attack.Name} -> {target.CharacterName}");
                    return PlannedAction.Attack(attack, target, $"Attack with {attack.Name}", cost);
                }
                else
                {
                    if (context != null && context.HasPendingMove && situation.HittableEnemies.Contains(target))
                    {
                        remainingAP -= cost;
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Attack (pending move bypass): {attack.Name} -> {target.CharacterName} (was: {reason})");
                        return PlannedAction.Attack(attack, target, $"Attack with {attack.Name}", cost);
                    }

                    canUseFailedCount++;
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttack: CanUseAbility failed for {attack.Name} -> {target.CharacterName} ({reason})");
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanAttack failed: {candidateTargets.Count} targets checked - " +
                $"SelectBestAttack null={attackNullCount}, AP insufficient={apInsufficientCount}, CanUse failed={canUseFailedCount}");

            return null;
        }

        public static AbilityData SelectBestAttack(Situation situation, BaseUnitEntity target, HashSet<string> excludeAbilityGuids = null)
            => SelectBestAttack(situation, target, excludeAbilityGuids, null);

        public static AbilityData SelectBestAttack(Situation situation, BaseUnitEntity target, HashSet<string> excludeAbilityGuids, AttackPhaseContext context)
        {
            if (situation.AvailableAttacks.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] SelectBestAttack: No attacks available");
                if (context != null) context.AllAbilitiesFiltered = true;
                return null;
            }

            var targetWrapper = new TargetWrapper(target);
            var rangePreference = situation.RangePreference;

            bool isInThreatArea = CombatAPI.IsInThreateningArea(situation.Unit);
            if (isInThreatArea)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] Unit is in threatening area - applying AOO filters");
            }

            var filteredAttacks = situation.AvailableAttacks
                .Where(a => !CombatHelpers.ShouldExcludeFromAttack(a, isInThreatArea))
                .Where(a => !IsAbilityExcluded(a, excludeAbilityGuids))
                .Where(a => !(rangePreference == RangePreference.PreferRanged && AbilityDatabase.IsGapCloser(a)))
                .ToList();

            if (filteredAttacks.Count > 1)
            {
                var unit = situation.Unit;
                var primaryWeapon = unit?.Body?.PrimaryHand?.MaybeWeapon;
                var secondaryWeapon = unit?.Body?.SecondaryHand?.MaybeWeapon;

                var weaponAttacks = new List<AbilityData>();
                for (int i = 0; i < filteredAttacks.Count; i++)
                {
                    var atk = filteredAttacks[i];
                    var atkWeapon = atk.Weapon;
                    if (atkWeapon == null)
                    {
                        weaponAttacks.Add(atk);
                    }
                    else if (atkWeapon == primaryWeapon || atkWeapon == secondaryWeapon)
                    {
                        weaponAttacks.Add(atk);
                    }
                }

                if (weaponAttacks.Count > 0)
                {
                    if (weaponAttacks.Count < filteredAttacks.Count)
                    {
                        Log.Planning.Info($"[AttackPlanner] ★ Filtered {filteredAttacks.Count - weaponAttacks.Count} accessory-slot attacks (Stinger Ring etc.)");
                    }
                    filteredAttacks = weaponAttacks;
                }
            }

            if (filteredAttacks.Count == 0 && situation.AvailableAttacks.Count > 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] SelectBestAttack: All {situation.AvailableAttacks.Count} attacks filtered out");
                if (context != null) context.AllAbilitiesFiltered = true;
            }

            if (context != null && filteredAttacks.Count > 0)
            {
                foreach (var atk in filteredAttacks)
                {
                    float range = CombatAPI.GetAbilityRangeInTiles(atk);
                    if (range >= 1000f) continue;
                    if (range > context.BestAbilityRange)
                        context.BestAbilityRange = range;
                }
            }


            var scoredAttacks = new List<(AbilityData Attack, float Score)>();
            for (int i = 0; i < filteredAttacks.Count; i++)
            {
                var a = filteredAttacks[i];
                float s = UtilityScorer.ScoreAttack(a, target, situation);
                if (s > 0) scoredAttacks.Add((a, s));
            }
            scoredAttacks.Sort((x, y) => y.Score.CompareTo(x.Score));

            if (scoredAttacks.Count == 0 && filteredAttacks.Count > 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] SelectBestAttack: {filteredAttacks.Count} filtered attacks, but all scored 0 or less");
            }

            for (int i = 0; i < scoredAttacks.Count; i++)
            {
                var attack = scoredAttacks[i].Attack;
                var score = scoredAttacks[i].Score;

                if (CombatAPI.IsPointTargetAbility(attack))
                {
                    if (!CombatAPI.IsAoEHeightInRange(attack, situation.Unit, target))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] AOE height failed: {attack.Name} -> {target.CharacterName}");
                        if (context != null) context.HeightCheckFailed = true;
                        continue;
                    }
                }

                if (AbilityDatabase.IsDangerousAoE(attack))
                {
                    var patternInfo = CombatAPI.GetPatternInfo(attack);
                    if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                    {
                        float patternRadius = patternInfo.Radius;
                        float distanceToTarget = CombatCache.GetDistanceInTiles(situation.Unit, target);

                        if (distanceToTarget > patternRadius)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] DangerousAoE pattern range failed: {attack.Name} -> {target.CharacterName} " +
                                $"(dist={distanceToTarget:F1} > patternRadius={patternRadius:F0} tiles)");
                            continue;
                        }
                    }

                    var aoeConfig = AIConfig.GetAoEConfig();
                    float dangerAoERadius = CombatAPI.GetAoERadius(attack);
                    if (dangerAoERadius <= 0 && patternInfo != null && patternInfo.IsValid)
                        dangerAoERadius = patternInfo.Radius;

                    if (dangerAoERadius > 0 && aoeConfig != null)
                    {
                        UnityEngine.Vector3 direction = (target.Position - situation.Unit.Position).normalized;
                        int alliesInAoE = 0;

                        OrientedPatternData nativePattern = default;
                        bool nativePatternReady = false;
                        if (SC.UseNativePattern && attack != null && target != null)
                        {
                            try
                            {
                                nativePattern = CombatAPI.GetAffectedNodes(attack, target.Position, situation.Unit.Position);
                                nativePatternReady = !nativePattern.IsEmpty;
                                if (nativePatternReady && Main.IsDebugEnabled)
                                    Log.Planning.Debug($"[AoESafety][Native] DangerousAoE {attack.Name}: pattern precomputed");
                            }
                            catch (Exception ex)
                            {
                                Log.Planning.Warn($"[AoESafety][Native] DangerousAoE precompute failed for {attack.Name}: {ex.Message}");
                            }
                        }

                        for (int a = 0; a < situation.Allies.Count; a++)
                        {
                            var ally = situation.Allies[a];
                            if (ally == null || ally == situation.Unit || !ally.IsConscious) continue;
                            if (!ally.IsInPlayerParty) continue;

                            bool inRange;
                            if (nativePatternReady)
                            {
                                inRange = false;
                                foreach (var occ in ally.GetOccupiedNodes())
                                {
                                    if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                                }
                            }
                            else if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                            {
                                // Legacy directional
                                inRange = CombatAPI.IsUnitInDirectionalAoERange(
                                    situation.Unit.Position, direction, ally, dangerAoERadius,
                                    patternInfo.Angle > 0 ? patternInfo.Angle : 90f,
                                    patternInfo.Type ?? Kingmaker.Blueprints.PatternType.Cone);
                            }
                            else
                            {
                                // Legacy circle
                                inRange = CombatAPI.IsUnitInAoERange(attack, target.Position, ally, dangerAoERadius);
                            }

                            if (inRange)
                                alliesInAoE++;
                        }

                        if (alliesInAoE > aoeConfig.MaxPlayerAlliesHit)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] DangerousAoE {attack.Name} rejected: {alliesInAoE} allies in AoE (max {aoeConfig.MaxPlayerAlliesHit})");
                            continue;
                        }
                    }
                }

                string reason;
                if (CombatAPI.CanUseAbilityOn(attack, targetWrapper, out reason))
                {
                    if (!CombatHelpers.IsAttackSafeForTarget(attack, situation.Unit, target, situation.Allies))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] Ally safety blocked: {attack.Name} -> {target.CharacterName}");
                        continue;
                    }

                    return attack;
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] CanUseAbilityOn failed: {attack.Name} -> {target.CharacterName} ({reason})");

                    if (context != null)
                    {
                        float abilityRange = CombatAPI.GetAbilityRangeInTiles(attack);
                        float distToTarget = CombatCache.GetDistanceInTiles(situation.Unit, target);
                        if (distToTarget > abilityRange)
                            context.RangeWasIssue = true;
                    }
                }
            }

            if (situation.PrimaryAttack != null)
            {
                if (CombatAPI.IsPointTargetAbility(situation.PrimaryAttack))
                {
                    if (!CombatAPI.IsAoEHeightInRange(situation.PrimaryAttack, situation.Unit, target))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] PrimaryAttack AOE height failed: {situation.PrimaryAttack.Name} -> {target.CharacterName}");
                        if (context != null) context.HeightCheckFailed = true;
                        return null;
                    }
                }

                if (AbilityDatabase.IsDangerousAoE(situation.PrimaryAttack))
                {
                    var patternInfo = CombatAPI.GetPatternInfo(situation.PrimaryAttack);
                    if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                    {
                        float patternRadius = patternInfo.Radius;
                        float distanceToTarget = CombatCache.GetDistanceInTiles(situation.Unit, target);

                        if (distanceToTarget > patternRadius)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] PrimaryAttack DangerousAoE pattern range failed: {situation.PrimaryAttack.Name} -> {target.CharacterName} " +
                                $"(dist={distanceToTarget:F1} > patternRadius={patternRadius:F0} tiles)");
                            return null;
                        }
                    }
                }

                string fallbackReason;
                bool canUsePrimary = CombatAPI.CanUseAbilityOn(situation.PrimaryAttack, targetWrapper, out fallbackReason);
                if (!canUsePrimary)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] PrimaryAttack fallback also failed: {situation.PrimaryAttack.Name} -> {target.CharacterName} ({fallbackReason})");

                    if (context != null)
                    {
                        float abilityRange = CombatAPI.GetAbilityRangeInTiles(situation.PrimaryAttack);
                        float distToTarget = CombatCache.GetDistanceInTiles(situation.Unit, target);
                        if (distToTarget > abilityRange)
                            context.RangeWasIssue = true;
                    }

                    return null;
                }

                if (!AoESafetyChecker.IsAoESafeForUnitTarget(situation.PrimaryAttack, situation.Unit, target, situation.Allies))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] PrimaryAttack ally safety blocked: {situation.PrimaryAttack.Name} -> {target.CharacterName}");
                    return null;
                }

                return situation.PrimaryAttack;
            }

            if (context != null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] {context}");
            }

            return null;
        }

        public static PlannedAction PlanPostMoveAttack(Situation situation, BaseUnitEntity target, ref float remainingAP, string roleName, UnityEngine.Vector3? moveDestination = null)
        {
            var effectiveTarget = target;
            if (moveDestination.HasValue && situation.Enemies != null)
            {
                effectiveTarget = FindNearestEnemyFromPosition(moveDestination.Value, situation.Enemies, situation.Unit);
                if (effectiveTarget == null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanPostMoveAttack: No enemy reachable from destination");
                    return null;
                }

                if (effectiveTarget != target)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanPostMoveAttack: Target changed from {target?.CharacterName} to {effectiveTarget.CharacterName} based on move destination");
                }
            }

            if (effectiveTarget == null) return null;

            if (CombatAPI.IsTargetOffLimits(effectiveTarget, situation.Unit))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanPostMoveAttack: {effectiveTarget.CharacterName} is off limits (damage-immune or held back), skipping");
                return null;
            }

            var attack = SelectBestAttack(situation, effectiveTarget);
            if (attack == null)
            {
                if (situation.AvailableAttacks.Count > 0)
                {
                    var safeAttacks = situation.AvailableAttacks
                        .Where(a => IsAoESafeForTarget(a, effectiveTarget, situation))
                        .ToList();

                    var rangePreference = situation.RangePreference;
                    if (rangePreference == RangePreference.PreferRanged)
                    {
                        attack = safeAttacks.FirstOrDefault(a => !a.IsMelee);
                    }
                    else if (rangePreference == RangePreference.PreferMelee)
                    {
                        attack = safeAttacks.FirstOrDefault(a => a.IsMelee);
                    }

                    if (attack == null && rangePreference != RangePreference.PreferRanged)
                    {
                        attack = safeAttacks.FirstOrDefault();
                    }
                }

                if (attack == null)
                {
                    attack = CombatAPI.FindAnyAttackAbility(situation.Unit, situation.RangePreference);

                    if (attack != null && effectiveTarget != null)
                    {
                        UnityEngine.Vector3 effPos = moveDestination ?? situation.Unit.Position;
                        if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(attack, effPos, situation.Unit, effectiveTarget, situation.Allies))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PostMoveAttack FindAny ally safety blocked: {attack.Name} -> {effectiveTarget.CharacterName} (from {(moveDestination.HasValue ? "destination" : "current")})");
                            attack = null;
                        }
                    }
                }
            }

            if (attack == null) return null;

            if (CombatAPI.IsSelfTargetedAoEAttack(attack))
            {
                return PlanSelfTargetedAoEAttack(situation, attack, ref remainingAP, roleName);
            }

            // The attack is cast after the move: judge ally safety from the destination, the way the executor will.
            // SelectBestAttack and IsAoESafeForTarget judge from where the unit stands now.
            UnityEngine.Vector3 castFrom = moveDestination ?? situation.Unit.Position;
            if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(attack, castFrom, situation.Unit, effectiveTarget, situation.Allies))
            {
                var unsafeAttack = attack;
                float apLeft = remainingAP;
                attack = situation.AvailableAttacks.FirstOrDefault(a =>
                    a != unsafeAttack
                    && !CombatAPI.IsSelfTargetedAoEAttack(a)
                    && CombatAPI.GetEffectiveAPCost(a) <= apLeft
                    && (!moveDestination.HasValue
                        || CombatAPI.GetDistanceInTiles(castFrom, effectiveTarget) <= CombatAPI.GetAbilityRangeInTiles(a))
                    && AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(a, castFrom, situation.Unit, effectiveTarget, situation.Allies));
                Log.Planning.Info($"[{roleName}] PostMoveAttack: {unsafeAttack.Name} -> {effectiveTarget.CharacterName} unsafe from " +
                    $"{(moveDestination.HasValue ? "destination" : "current position")}; {(attack != null ? $"using {attack.Name}" : "no safe attack")}");
                if (attack == null) return null;
            }

            if (moveDestination.HasValue)
            {
                // Cells to the target's footprint: centre distance puts a large target (Chaos Spawn) out of melee range.
                float distFromDest = CombatAPI.GetDistanceInTiles(moveDestination.Value, effectiveTarget);
                float attackRange = CombatAPI.GetAbilityRangeInTiles(attack);
                if (distFromDest > attackRange)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PostMoveAttack: {attack.Name} out of range ({distFromDest:F1} > {attackRange:F1} tiles)");
                    return null;
                }
            }

            float cost = CombatAPI.GetEffectiveAPCost(attack);
            if (cost > remainingAP) return null;

            remainingAP -= cost;
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PostMoveAttack: {attack.Name} -> {effectiveTarget.CharacterName}");
            return PlannedAction.Attack(attack, effectiveTarget, $"Post-move attack with {attack.Name}", cost);
        }

        private static BaseUnitEntity FindNearestEnemyFromPosition(UnityEngine.Vector3 position, List<BaseUnitEntity> enemies, BaseUnitEntity attacker)
        {
            if (enemies == null || enemies.Count == 0) return null;

            return CollectionHelper.MinByWhere(enemies,
                e => e.IsConscious && !CombatAPI.IsTargetOffLimits(e, attacker),
                e => UnityEngine.Vector3.Distance(position, e.Position));
        }

        private static bool IsAoESafeForTarget(AbilityData ability, BaseUnitEntity target, Situation situation)
        {
            if (ability == null || target == null) return false;

            var aoeConfig = AIConfig.GetAoEConfig();
            int maxAlliesAllowed = aoeConfig?.MaxPlayerAlliesHit ?? 1;

            if (AbilityDatabase.IsDangerousAoE(ability))
            {
                float radius = CombatAPI.GetAoERadius(ability);
                if (radius <= 0f) radius = 3f;
                return CountAlliesNearTarget(target, situation, radius) <= maxAlliesAllowed;
            }

            if (CombatAPI.IsPointTargetAbility(ability))
            {
                float radius = CombatAPI.GetAoERadius(ability);
                if (radius > 0f)
                {
                    return CountAlliesNearTarget(target, situation, radius) <= maxAlliesAllowed;
                }
            }

            return AoESafetyChecker.IsAoESafeForUnitTarget(ability, situation.Unit, target, situation.Allies);
        }

        private static int CountAlliesNearTarget(BaseUnitEntity target, Situation situation, float radius)
        {
            if (target == null || situation.Allies == null) return 0;

            return situation.Allies.Count(ally =>
                ally != null &&
                !ally.LifeState.IsDead &&
                CombatAPI.MetersToTiles(CombatAPI.GetDistance(target, ally)) <= radius);
        }

        public static PlannedAction PlanFinisher(Situation situation, BaseUnitEntity target, ref float remainingAP, string roleName)
        {
            var finishers = situation.AvailableAttacks
                .Where(a => AbilityDatabase.IsFinisher(a))
                .ToList();

            if (finishers.Count == 0) return null;

            var targetWrapper = new TargetWrapper(target);
            float currentAP = remainingAP;

            var scoredFinishers = new List<(AbilityData Finisher, float Cost, bool CanKill, float Score)>();
            for (int i = 0; i < finishers.Count; i++)
            {
                var f = finishers[i];
                float cost = CombatAPI.GetEffectiveAPCost(f);
                string r;
                bool canUse = cost <= currentAP && CombatAPI.CanUseAbilityOn(f, targetWrapper, out r);
                if (!canUse) continue;
                bool canKill = CombatAPI.CanKillInOneHit(f, target);
                float score = UtilityScorer.ScoreAttack(f, target, situation);
                scoredFinishers.Add((f, cost, canKill, score));
            }
            scoredFinishers.Sort((x, y) => {
                int killCmp = y.CanKill.CompareTo(x.CanKill);
                return killCmp != 0 ? killCmp : y.Score.CompareTo(x.Score);
            });

            if (scoredFinishers.Count > 0)
            {
                var best = scoredFinishers[0];
                remainingAP -= best.Cost;

                if (best.CanKill)
                {
                    int hp = CombatAPI.GetActualHP(target);
                    Log.Planning.Info($"[{roleName}] Finisher (KILL): {best.Finisher.Name} -> {target.CharacterName} (HP={hp}, Score={best.Score:F0})");
                    return PlannedAction.Attack(best.Finisher, target, $"Finisher KILL on {target.CharacterName}", best.Cost);
                }
                else
                {
                    Log.Planning.Info($"[{roleName}] Finisher: {best.Finisher.Name} -> {target.CharacterName} (Score={best.Score:F0})");
                    return PlannedAction.Attack(best.Finisher, target, $"Finisher on {target.CharacterName}", best.Cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanSpecialAbility(Situation situation, ref float remainingAP, string roleName)
        {
            if (situation.AvailableSpecialAbilities == null || situation.AvailableSpecialAbilities.Count == 0)
                return null;

            if (situation.BestTarget == null)
                return null;

            var target = situation.BestTarget;
            var enemies = situation.Enemies;
            var targetWrapper = new TargetWrapper(target);
            float currentAP = remainingAP;

            var scoredAbilities = new List<(AbilityData Ability, float Score, float Cost)>();
            for (int i = 0; i < situation.AvailableSpecialAbilities.Count; i++)
            {
                var a = situation.AvailableSpecialAbilities[i];
                float cost = CombatAPI.GetEffectiveAPCost(a);
                if (cost > currentAP) continue;
                float score = SpecialAbilityHandler.GetSpecialAbilityEffectivenessScore(a, target, enemies);
                if (score > 0) scoredAbilities.Add((a, score, cost));
            }
            scoredAbilities.Sort((x, y) => y.Score.CompareTo(x.Score));

            for (int i = 0; i < scoredAbilities.Count; i++)
            {
                var entry = scoredAbilities[i];
                var ability = entry.Ability;

                if (!SpecialAbilityHandler.CanUseSpecialAbilityEffectively(ability, target, enemies))
                    continue;

                string reason;
                if (CombatAPI.CanUseAbilityOn(ability, targetWrapper, out reason))
                {
                    if (!CombatHelpers.IsAttackSafeForTarget(ability, situation.Unit, target, situation.Allies))
                    {
                        Log.Planning.Debug($"[{roleName}] Special ability ally safety blocked: {ability.Name} -> {target.CharacterName}");
                        continue;
                    }

                    remainingAP -= entry.Cost;

                    string abilityType = AbilityDatabase.IsDOTIntensify(ability) ? "DoT Intensify" :
                                        AbilityDatabase.IsChainEffect(ability) ? "Chain Effect" : "Special";

                    Log.Planning.Info($"[{roleName}] {abilityType}: {ability.Name} -> {target.CharacterName}");
                    return PlannedAction.Attack(ability, target, $"{abilityType} on {target.CharacterName}", entry.Cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanSafeRangedAttack(Situation situation, ref float remainingAP,
            string roleName, HashSet<string> excludeTargetIds = null, HashSet<string> excludeAbilityGuids = null)
        {
            var rangedAttacks = new List<AbilityData>();
            for (int i = 0; i < situation.AvailableAttacks.Count; i++)
            {
                var a = situation.AvailableAttacks[i];
                if (!a.IsMelee && !AbilityDatabase.IsDangerousAoE(a) && !IsAbilityExcluded(a, excludeAbilityGuids))
                    rangedAttacks.Add(a);
            }
            rangedAttacks.Sort((x, y) => CombatAPI.GetAbilityAPCost(x).CompareTo(CombatAPI.GetAbilityAPCost(y)));

            if (rangedAttacks.Count == 0) return null;

            var candidateTargets = new List<BaseUnitEntity>();

            if (situation.BestTarget != null && !IsExcluded(situation.BestTarget, excludeTargetIds))
                candidateTargets.Add(situation.BestTarget);

            foreach (var hittable in situation.HittableEnemies)
            {
                if (hittable != null && !candidateTargets.Contains(hittable) && !IsExcluded(hittable, excludeTargetIds))
                    candidateTargets.Add(hittable);
            }

            var nearestAllowed = SituationAnalyzer.NearestAllowedEnemy(situation, situation.Unit);
            if (nearestAllowed != null && !candidateTargets.Contains(nearestAllowed) && !IsExcluded(nearestAllowed, excludeTargetIds))
                candidateTargets.Add(nearestAllowed);

            if (candidateTargets.Count == 0) return null;

            foreach (var target in candidateTargets)
            {
                var targetWrapper = new TargetWrapper(target);

                foreach (var attack in rangedAttacks)
                {
                    float cost = CombatAPI.GetEffectiveAPCost(attack);
                    if (cost > remainingAP) continue;

                    if (attack.Blueprint?.CanTargetFriends == true)
                    {
                        if (!AoESafetyChecker.IsAoESafeForUnitTarget(attack, situation.Unit, target, situation.Allies))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Skipping {attack.Name} - ally in scatter zone of {target.CharacterName}");
                            continue;
                        }
                    }

                    string reason;
                    if (CombatAPI.CanUseAbilityOn(attack, targetWrapper, out reason))
                    {
                        remainingAP -= cost;
                        Log.Planning.Info($"[{roleName}] Safe attack: {attack.Name} -> {target.CharacterName}");
                        return PlannedAction.Attack(attack, target, $"Safe attack on {target.CharacterName}", cost);
                    }
                }
            }

            return null;
        }

        #region Target Selection

        public static BaseUnitEntity FindLowHPEnemy(Situation situation, float threshold)
        {
            var primaryAttack = situation.PrimaryAttack;

            if (primaryAttack != null)
            {
                var oneHitKill = CollectionHelper.MinByWhere(situation.HittableEnemies,
                    e => !e.LifeState.IsDead && CombatAPI.CanKillInOneHit(primaryAttack, e),
                    e => (float)CombatAPI.GetActualHP(e));

                if (oneHitKill != null) return oneHitKill;
            }

            var hittableLowHP = CollectionHelper.MinByWhere(situation.HittableEnemies,
                e => !e.LifeState.IsDead && CombatCache.GetHPPercent(e) <= threshold,
                e => (float)CombatAPI.GetActualHP(e));

            return hittableLowHP ?? CollectionHelper.MinByWhere(situation.Enemies,
                e => !e.LifeState.IsDead && CombatCache.GetHPPercent(e) <= threshold
                     && !CombatAPI.IsTargetOffLimits(e, situation.Unit),
                e => (float)CombatAPI.GetActualHP(e));
        }

        public static BaseUnitEntity FindWeakestEnemy(Situation situation, HashSet<string> excludeTargetIds = null)
        {
            var role = situation.CharacterSettings?.Role ?? Settings.AIRole.Auto;
            var effectiveRole = role == Settings.AIRole.Auto ? Settings.AIRole.DPS : role;

            var candidates = situation.HittableEnemies
                .Where(e => e != null && !e.LifeState.IsDead)
                .Where(e => !IsExcluded(e, excludeTargetIds))
                .ToList();

            if (candidates.Count > 0)
            {
                var best = TargetScorer.SelectBestEnemy(candidates, situation, effectiveRole);
                if (best != null) return best;
            }

            var allCandidates = situation.Enemies
                .Where(e => e != null && !e.LifeState.IsDead)
                .Where(e => !IsExcluded(e, excludeTargetIds))
                .ToList();

            return TargetScorer.SelectBestEnemy(allCandidates, situation, effectiveRole);
        }

        #endregion

        #region AOE Attack (v3.1.16)

        public static PlannedAction PlanAoEAttack(
            Situation situation,
            ref float remainingAP,
            string roleName,
            UnityEngine.Vector3? effectiveCasterPosition = null)
        {
            // Every usable AoE is planned at its best spot, then the one with the highest expected damage per AP
            // (summed over everything it hits, see AoEDamageEstimator) is kept.
            UnityEngine.Vector3 casterPos = effectiveCasterPosition ?? situation.Unit.Position;
            PlannedAction best = null;
            float bestPerAP = float.MinValue;
            foreach (var ability in situation.AvailableAttacks)
            {
                if (!CombatAPI.IsPointTargetAbility(ability) || AbilityDatabase.IsReload(ability) || AbilityDatabase.IsTurnEnding(ability))
                    continue;

                float ap = remainingAP;
                var action = PlanAoEAttackWith(ability, situation, ref ap, roleName, effectiveCasterPosition);
                if (action == null) continue;

                var est = AoEDamageEstimator.Estimate(ability, action.Target, casterPos);
                float damage = est.Valid ? est.EnemyDamage - est.AllyDamage : Settings.SC.FallbackEstimateDamage;
                float perAP = damage / UnityEngine.Mathf.Max(1f, action.APCost);
                Log.Planning.Info($"[{roleName}] AoE option {ability.Name}: expected {damage:F0} dmg on {est.EnemiesHit} enemies " +
                    $"({perAP:F1}/AP){(est.AlliesHit > 0 ? $", {est.AllyDamage:F0} to {est.AlliesHit} allies" : "")}");
                if (perAP > bestPerAP)
                {
                    bestPerAP = perAP;
                    best = action;
                }
            }

            if (best != null) remainingAP -= best.APCost;
            return best;
        }

        /// <summary>Plans one AoE ability at its best safe spot (null if it cannot be used well).</summary>
        private static PlannedAction PlanAoEAttackWith(
            AbilityData onlyAbility,
            Situation situation,
            ref float remainingAP,
            string roleName,
            UnityEngine.Vector3? effectiveCasterPosition)
        {
            UnityEngine.Vector3 casterPos = effectiveCasterPosition ?? situation.Unit.Position;
            bool fromDestination = effectiveCasterPosition.HasValue;

            var aoEAbilities = new List<AbilityData> { onlyAbility };

            if (aoEAbilities.Count == 0) return null;

            foreach (var ability in aoEAbilities)
            {
                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > remainingAP) continue;

                var patternType = CombatAPI.GetPatternType(ability);
                AoESafetyChecker.AoEScore bestResult = null;

                int minEnemiesForAoE = ClusterDetector.MIN_CLUSTER_SIZE;
                bool isActuallyDirectional = CombatAPI.GetActualIsDirectional(ability);

                if (isActuallyDirectional)
                {
                    bestResult = fromDestination
                        ? AoESafetyChecker.FindBestDirectionalAoETargetFromPosition(
                            ability, situation.Unit, casterPos,
                            situation.Enemies, situation.Allies,
                            minEnemiesRequired: minEnemiesForAoE)
                        : AoESafetyChecker.FindBestDirectionalAoETarget(
                            ability, situation.Unit,
                            situation.Enemies, situation.Allies,
                            minEnemiesRequired: minEnemiesForAoE);

                    if (bestResult == null || !bestResult.IsSafe) continue;

                    // Cast at the unit the safe pattern was evaluated for: another affected enemy would turn the cone
                    var primaryTarget = bestResult.PrimaryTarget;

                    if (primaryTarget == null) continue;

                    bool isDangerousAoENoUnitTarget = AbilityDatabase.IsDangerousAoE(ability)
                        && ability.Blueprint != null && !ability.Blueprint.CanTargetEnemies;

                    if (isDangerousAoENoUnitTarget)
                    {
                        var toTarget = primaryTarget.Position - casterPos;
                        float distMeters = toTarget.magnitude;
                        if (distMeters < 0.01f) continue;
                        var direction = toTarget / distMeters;

                        float clickRangeMeters = CombatAPI.TilesToMeters(CombatAPI.GetAbilityRangeInTiles(ability));
                        float targetDist = Math.Min(clickRangeMeters * 0.95f, distMeters);
                        var directionPoint = casterPos + direction * targetDist;

                        if (fromDestination)
                        {
                            float distTiles = CombatAPI.MetersToTiles(targetDist);
                            float maxRangeTiles = CombatAPI.GetAbilityRangeInTiles(ability);
                            if (distTiles > maxRangeTiles)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] DangerousAoE direction out of range from destination: {ability.Name} ({distTiles:F1}/{maxRangeTiles:F1} tiles)");
                                continue;
                            }
                        }
                        else
                        {
                            string dirReason;
                            if (!CombatAPI.CanUseAbilityOnPoint(ability, directionPoint, out dirReason))
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] DangerousAoE direction blocked: {ability.Name} - {dirReason}");
                                continue;
                            }
                        }

                        remainingAP -= cost;
                        Log.Planning.Info($"[{roleName}] Directional DangerousAoE ({patternType}): {ability.Name} -> direction of {primaryTarget.CharacterName} " +
                            $"- {bestResult.EnemiesHit} enemies, {bestResult.AlliesHit} allies{(fromDestination ? " (from destination)" : "")}");

                        return PlannedAction.PositionalAttack(
                            ability,
                            directionPoint,
                            $"Directional DangerousAoE ({patternType}) on {bestResult.EnemiesHit} enemies",
                            cost);
                    }

                    var targetWrapper = new TargetWrapper(primaryTarget);
                    if (fromDestination)
                    {
                        float distTiles = CombatAPI.MetersToTiles(UnityEngine.Vector3.Distance(casterPos, primaryTarget.Position));
                        float maxRangeTiles = CombatAPI.GetAbilityRangeInTiles(ability);
                        if (distTiles > maxRangeTiles)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Directional AOE out of range from destination: {ability.Name} ({distTiles:F1}/{maxRangeTiles:F1} tiles)");
                            continue;
                        }
                    }
                    else
                    {
                        string reason;
                        if (!CombatAPI.CanUseAbilityOn(ability, targetWrapper, out reason))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Directional AOE blocked: {ability.Name} - {reason}");
                            continue;
                        }
                    }

                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Directional AOE ({patternType}): {ability.Name} -> {primaryTarget.CharacterName} " +
                        $"- {bestResult.EnemiesHit} enemies, {bestResult.AlliesHit} allies{(fromDestination ? " (from destination)" : "")}");

                    return PlannedAction.Attack(
                        ability,
                        primaryTarget,
                        $"Directional AOE ({patternType}) on {bestResult.EnemiesHit} enemies",
                        cost);
                }
                else
                {
                    bool useAoEOptimization = situation.CharacterSettings?.UseAoEOptimization ?? true;

                    if (fromDestination)
                    {
                        bestResult = AoESafetyChecker.FindBestAoEPositionFromPosition(
                            ability, situation.Unit, casterPos,
                            situation.Enemies, situation.Allies,
                            minEnemiesRequired: minEnemiesForAoE);
                    }
                    else if (useAoEOptimization)
                    {
                        bestResult = AoESafetyChecker.FindBestAoEPositionWithClusters(
                            ability,
                            situation.Unit,
                            situation.Enemies,
                            situation.Allies,
                            minEnemiesRequired: minEnemiesForAoE);
                    }
                    else
                    {
                        bestResult = AoESafetyChecker.FindBestAoEPosition(
                            ability,
                            situation.Unit,
                            situation.Enemies,
                            situation.Allies,
                            minEnemiesRequired: minEnemiesForAoE);
                    }

                    if (bestResult == null || !bestResult.IsSafe) continue;

                    if (fromDestination)
                    {
                        float distTiles = CombatAPI.MetersToTiles(UnityEngine.Vector3.Distance(casterPos, bestResult.Position));
                        float maxRangeTiles = CombatAPI.GetAbilityRangeInTiles(ability);
                        if (distTiles > maxRangeTiles)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] AOE out of range from destination: {ability.Name} ({distTiles:F1}/{maxRangeTiles:F1} tiles)");
                            continue;
                        }
                    }
                    else
                    {
                        string reason;
                        if (!CombatAPI.CanUseAbilityOnPoint(ability, bestResult.Position, out reason))
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] AOE blocked: {ability.Name} - {reason}");
                            continue;
                        }
                    }

                    remainingAP -= cost;
                    string aoEMethod = fromDestination ? "FromPos" : (useAoEOptimization ? "Cluster" : "Legacy");
                    Log.Planning.Info($"[{roleName}] AOE ({aoEMethod}): {ability.Name} at ({bestResult.Position.x:F1},{bestResult.Position.z:F1}) " +
                        $"- {bestResult.EnemiesHit} enemies, {bestResult.AlliesHit} allies{(fromDestination ? " (from destination)" : "")}");

                    return PlannedAction.PositionalAttack(
                        ability,
                        bestResult.Position,
                        $"AOE on {bestResult.EnemiesHit} enemies",
                        cost);
                }
            }

            return null;
        }

        public static PlannedAction PlanUnitTargetedAoEAttack(
            Situation situation,
            ref float remainingAP,
            string roleName,
            UnityEngine.Vector3? effectiveCasterPosition = null)
        {
            if (situation.AvailableAoEAttacks == null || situation.AvailableAoEAttacks.Count == 0)
                return null;

            UnityEngine.Vector3 casterPos = effectiveCasterPosition ?? situation.Unit.Position;

            _sharedAbilityList.Clear();
            var unitTargetedAoE = _sharedAbilityList;
            foreach (var attack in situation.AvailableAoEAttacks)
            {
                if (CombatAPI.IsPointTargetAbility(attack)) continue;
                if (CombatAPI.IsSelfTargetedAoEAttack(attack)) continue;
                if (CombatAPI.IsMeleeAoEAbility(attack)) continue;

                unitTargetedAoE.Add(attack);
            }

            if (unitTargetedAoE.Count == 0) return null;

            int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;

            PlannedAction bestAction = null;
            int bestEnemyCount = 0;

            foreach (var ability in unitTargetedAoE)
            {
                float cost = CombatAPI.GetEffectiveAPCost(ability);
                if (cost > remainingAP) continue;

                foreach (var enemy in situation.HittableEnemies)
                {
                    if (enemy == null || !enemy.IsConscious) continue;

                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(ability, new TargetWrapper(enemy), out reason))
                        continue;

                    // situation.Unit.Position → casterPos (effectiveCasterPosition or current).
                    CombatAPI.CountUnitsInPattern(
                        ability, enemy.Position, casterPos,
                        situation.Unit, situation.Enemies, situation.Allies,
                        out int enemiesHit, out int alliesHit);

                    if (enemiesHit >= minEnemies && enemiesHit > bestEnemyCount)
                    {
                        var aoeConfig = Settings.AIConfig.GetAoEConfig();
                        int maxAlliesAllowed = aoeConfig?.MaxPlayerAlliesHit ?? 1;

                        if (alliesHit > maxAlliesAllowed)
                        {
                            if (Main.IsDebugEnabled)
                                Log.Planning.Debug($"[{roleName}] Unit AoE {ability.Name} -> {enemy.CharacterName}: " +
                                    $"{alliesHit} allies > max {maxAlliesAllowed} - BLOCKED (from {(effectiveCasterPosition.HasValue ? "destination" : "current")})");
                            continue;
                        }

                        if (situation.Allies != null
                            && !AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(ability, casterPos, situation.Unit, enemy, situation.Allies))
                        {
                            if (Main.IsDebugEnabled)
                                Log.Planning.Debug($"[{roleName}] Unit AoE {ability.Name} -> {enemy.CharacterName}: " +
                                    $"AoESafetyChecker BLOCKED (from {(effectiveCasterPosition.HasValue ? "destination" : "current")})");
                            continue;
                        }

                        bestEnemyCount = enemiesHit;
                        bestAction = PlannedAction.Attack(
                            ability,
                            enemy,
                            $"Unit-targeted AoE ({CombatAPI.GetAttackCategory(ability)}) on {enemiesHit} enemies",
                            cost);

                        if (Main.IsDebugEnabled)
                            Log.Planning.Debug($"[{roleName}] Unit AoE candidate: {ability.Name} -> {enemy.CharacterName} " +
                                $"({enemiesHit} enemies, {alliesHit} allies)");
                    }
                }
            }

            if (bestAction != null)
            {
                remainingAP -= bestAction.APCost;
                Log.Planning.Info($"[{roleName}] Unit-targeted AoE: {bestAction.Ability.Name} -> {(bestAction.Target.Entity as BaseUnitEntity)?.CharacterName} " +
                    $"({bestEnemyCount} enemies)");
            }

            return bestAction;
        }

        #endregion

        #region AoE Reposition (v3.9.08)

        private struct AoERepositionCandidate
        {
            public Kingmaker.Pathfinding.CustomGridNodeBase Node;
            public UnityEngine.Vector3 Position;
            public float Score;
        }

        private const int MAX_AOE_REPOSITION_CANDIDATES = 15;
        private static readonly AoERepositionCandidate[] _repositionBuffer = new AoERepositionCandidate[MAX_AOE_REPOSITION_CANDIDATES];

        public static (PlannedAction moveAction, PlannedAction aoEAction) PlanAoEWithReposition(
            Situation situation,
            ref float remainingAP,
            ref float remainingMP,
            string roleName)
        {
            // Guard
            if (remainingMP <= 0 || remainingAP < 1f)
                return (null, null);
            if (!situation.HasAoEAttacks || situation.AvailableAoEAttacks == null || situation.AvailableAoEAttacks.Count == 0)
                return (null, null);
            if (!situation.CanMove)
                return (null, null);

            var unit = situation.Unit;
            int minEnemies = ClusterDetector.MIN_CLUSTER_SIZE;
            if (situation.Enemies.Count < minEnemies)
                return (null, null);

            var reachableTiles = MovementAPI.FindAllReachableTilesWithThreatsSync(unit);
            if (reachableTiles == null || reachableTiles.Count == 0)
                return (null, null);

            PlannedAction bestMoveAction = null;
            PlannedAction bestAoEAction = null;
            float bestScore = float.MinValue;
            int bestEnemiesHit = 0;
            // Abilities are compared by expected damage per AP from their best spot (each ability's spot is found by
            // the cheaper hit-count search, then estimated once).
            float bestDamagePerAP = float.MinValue;
            float bestDamage = 0f;

            foreach (var aoeAbility in situation.AvailableAoEAttacks)
            {
                float abilityCost = CombatAPI.GetEffectiveAPCost(aoeAbility);
                if (abilityCost > remainingAP) continue;

                if (CombatAPI.IsSelfTargetedAoEAttack(aoeAbility)) continue;
                if (CombatAPI.IsMeleeAoEAbility(aoeAbility)) continue;

                float aoERadius = CombatAPI.GetAoERadius(aoeAbility);
                if (aoERadius <= 0) aoERadius = 5f;

                var clusters = ClusterDetector.FindClusters(situation.Enemies, aoERadius);
                if (clusters == null || clusters.Count == 0) continue;

                EnemyCluster bestCluster = null;
                foreach (var cluster in clusters)
                {
                    if (cluster.Count >= minEnemies)
                    {
                        if (bestCluster == null || cluster.QualityScore > bestCluster.QualityScore)
                            bestCluster = cluster;
                    }
                }
                if (bestCluster == null) continue;

                bool isPointTarget = CombatAPI.IsPointTargetAbility(aoeAbility);
                bool isDirectional = CombatAPI.GetActualIsDirectional(aoeAbility);
                float abilityRange = isDirectional
                    ? aoERadius
                    : CombatAPI.GetAbilityRangeInTiles(aoeAbility);

                int candidateCount = GetAoERepositionCandidates(
                    unit, bestCluster.Center, abilityRange,
                    reachableTiles, situation.PrefersRanged, situation.MinSafeDistance,
                    situation.Enemies, _repositionBuffer, MAX_AOE_REPOSITION_CANDIDATES);

                if (candidateCount == 0) continue;

                var prevMove = bestMoveAction;
                var prevAoE = bestAoEAction;
                float prevScore = bestScore;
                int prevHits = bestEnemiesHit;
                bestScore = float.MinValue;
                bestMoveAction = null;
                bestAoEAction = null;

                for (int i = 0; i < candidateCount; i++)
                {
                    var candidate = _repositionBuffer[i];
                    AoESafetyChecker.AoEScore aoEResult = null;

                    if (isPointTarget)
                    {
                        if (isDirectional)
                        {
                            aoEResult = AoESafetyChecker.FindBestDirectionalAoETargetFromPosition(
                                aoeAbility, unit, candidate.Position,
                                situation.Enemies, situation.Allies, minEnemies);
                        }
                        else
                        {
                            aoEResult = AoESafetyChecker.FindBestAoEPositionFromPosition(
                                aoeAbility, unit, candidate.Position,
                                situation.Enemies, situation.Allies, minEnemies);
                        }
                    }
                    else
                    {
                        int bestUnitTargetHits = 0;
                        BaseUnitEntity bestUnitTarget = null;

                        foreach (var enemy in situation.Enemies)
                        {
                            if (enemy == null || !enemy.IsConscious) continue;

                            float distToEnemy = CombatAPI.MetersToTiles(
                                UnityEngine.Vector3.Distance(candidate.Position, enemy.Position));
                            if (distToEnemy > abilityRange) continue;

                            if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(
                                aoeAbility, candidate.Position, unit, enemy, situation.Allies))
                                continue;

                            CombatAPI.CountUnitsInPattern(
                                aoeAbility, enemy.Position, candidate.Position,
                                unit, situation.Enemies, situation.Allies,
                                out int enemiesHit, out int alliesHit);

                            if (enemiesHit >= minEnemies && enemiesHit > bestUnitTargetHits)
                            {
                                var aoeConfig = Settings.AIConfig.GetAoEConfig();
                                int maxAlliesAllowed = aoeConfig?.MaxPlayerAlliesHit ?? 1;
                                if (alliesHit > maxAlliesAllowed) continue;

                                bestUnitTargetHits = enemiesHit;
                                bestUnitTarget = enemy;
                            }
                        }

                        if (bestUnitTarget != null && bestUnitTargetHits >= minEnemies)
                        {
                            aoEResult = new AoESafetyChecker.AoEScore
                            {
                                Position = bestUnitTarget.Position,
                                PrimaryTarget = bestUnitTarget,
                                EnemiesHit = bestUnitTargetHits,
                                IsSafe = true,
                                Score = bestUnitTargetHits * 100f
                            };
                        }
                    }

                    if (aoEResult == null || !aoEResult.IsSafe || aoEResult.EnemiesHit < minEnemies)
                        continue;

                    float totalScore = aoEResult.EnemiesHit * 40f + candidate.Score;

                    if (totalScore > bestScore)
                    {
                        bestScore = totalScore;
                        bestEnemiesHit = aoEResult.EnemiesHit;
                        bestMoveAction = PlannedAction.Move(candidate.Position,
                            $"AoE reposition for {aoeAbility.Name}");

                        if (isPointTarget && !isDirectional)
                        {
                            bestAoEAction = PlannedAction.PositionalAttack(
                                aoeAbility, aoEResult.Position,
                                $"AoE after reposition on {aoEResult.EnemiesHit} enemies",
                                abilityCost);
                        }
                        else if (isDirectional)
                        {
                            // Cast at the unit the safe pattern was evaluated for: another affected enemy would turn the cone
                            var primaryTarget = aoEResult.PrimaryTarget;
                            if (primaryTarget != null)
                            {
                                bestAoEAction = PlannedAction.Attack(
                                    aoeAbility, primaryTarget,
                                    $"Directional AoE after reposition on {aoEResult.EnemiesHit} enemies",
                                    abilityCost);
                            }
                            else
                            {
                                bestAoEAction = null;
                            }
                        }
                        else
                        {
                            // Unit-targeted AoE
                            var targetEntity = aoEResult.PrimaryTarget;
                            if (targetEntity == null)
                            {
                                foreach (var enemy in situation.Enemies)
                                {
                                    if (enemy != null && enemy.IsConscious &&
                                        UnityEngine.Vector3.Distance(enemy.Position, aoEResult.Position) < 0.5f)
                                    {
                                        targetEntity = enemy;
                                        break;
                                    }
                                }
                            }

                            if (targetEntity != null)
                            {
                                bestAoEAction = PlannedAction.Attack(
                                    aoeAbility, targetEntity,
                                    $"Unit AoE after reposition on {aoEResult.EnemiesHit} enemies",
                                    abilityCost);
                            }
                            else
                            {
                                bestAoEAction = null;
                            }
                        }
                    }
                }

                // This ability's best spot vs the best ability so far, by expected damage per AP
                float damage = 0f;
                if (bestMoveAction?.MoveDestination != null && bestAoEAction?.Target != null)
                {
                    // Move actions keep their destination in MoveDestination; Target is null for them
                    var est = AoEDamageEstimator.Estimate(aoeAbility, bestAoEAction.Target, bestMoveAction.MoveDestination.Value);
                    damage = est.Valid ? est.EnemyDamage - est.AllyDamage : bestEnemiesHit * Settings.SC.FallbackEstimateDamage;
                }
                float damagePerAP = damage / UnityEngine.Mathf.Max(1f, abilityCost);
                if (bestAoEAction != null && damage > 0f && damagePerAP > bestDamagePerAP)
                {
                    bestDamagePerAP = damagePerAP;
                    bestDamage = damage;
                }
                else
                {
                    bestMoveAction = prevMove;
                    bestAoEAction = prevAoE;
                    bestScore = prevScore;
                    bestEnemiesHit = prevHits;
                }
            }

            // Worth moving only if the AoE's expected damage per AP beats the best attack available from here
            // by 20% (the move spends MP and gives up the current position).
            float singleTargetValue = BestSingleTargetDamagePerAP(situation) * 1.2f;
            float aoEValue = bestDamagePerAP;

            if (bestMoveAction != null && bestAoEAction != null && aoEValue > singleTargetValue)
            {
                remainingAP -= bestAoEAction.APCost;

                Log.Planning.Info($"[{roleName}] AoE reposition: {bestAoEAction.Ability?.Name} " +
                    $"({bestEnemiesHit} enemies hit, expected {bestDamage:F0} dmg = {aoEValue:F1}/AP " +
                    $"vs best attack from here {singleTargetValue:F1}/AP incl. 20% margin)");

                return (bestMoveAction, bestAoEAction);
            }

            if (bestMoveAction != null && Main.IsDebugEnabled)
            {
                Log.Planning.Debug($"[{roleName}] AoE reposition rejected: " +
                    $"aoEValue={aoEValue:F0} vs singleTarget={singleTargetValue:F0}");
            }

            return (null, null);
        }

        /// <summary>
        /// Expected damage per AP of the primary attack against the best currently hittable enemy (0 if none).
        /// Same estimator as the AoE side, so hit chance, every bullet of a burst and overkill are counted alike.
        /// </summary>
        private static float BestSingleTargetDamagePerAP(Situation situation)
        {
            var attack = situation.PrimaryAttack;
            var targets = situation.HittableEnemies;
            if (attack == null || targets == null || targets.Count == 0) return 0f;

            float cost = UnityEngine.Mathf.Max(1f, CombatAPI.GetEffectiveAPCost(attack));
            float best = 0f;
            foreach (var enemy in targets)
            {
                if (enemy == null || !enemy.IsConscious) continue;
                var est = AoEDamageEstimator.Estimate(attack, enemy, situation.Unit.Position);
                float damage;
                if (est.Valid)
                {
                    damage = est.EnemyDamage - est.AllyDamage;
                }
                else
                {
                    var (min, max, _) = CombatAPI.GetDamagePrediction(attack, enemy);
                    damage = UnityEngine.Mathf.Min((min + max) * 0.5f, CombatAPI.GetActualHP(enemy));
                }
                if (damage > best) best = damage;
            }
            return best / cost;
        }

        private static int GetAoERepositionCandidates(
            BaseUnitEntity unit,
            UnityEngine.Vector3 clusterCenter,
            float abilityRange,
            Dictionary<Pathfinding.GraphNode, Kingmaker.Pathfinding.WarhammerPathAiCell> reachableTiles,
            bool prefersRanged,
            float minSafeDistance,
            List<BaseUnitEntity> enemies,
            AoERepositionCandidate[] buffer,
            int maxCandidates)
        {
            int count = 0;
            float worstScore = float.MaxValue;
            int worstIndex = 0;

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);

            foreach (var kvp in reachableTiles)
            {
                var node = kvp.Key as Kingmaker.Pathfinding.CustomGridNodeBase;
                if (node == null) continue;

                var pos = node.Vector3Position;

                float distToCluster = CombatAPI.MetersToTiles(
                    UnityEngine.Vector3.Distance(pos, clusterCenter));
                if (distToCluster > abilityRange) continue;

                if (!Analysis.BattlefieldGrid.Instance.IsValid ||
                    !Analysis.BattlefieldGrid.Instance.CanUnitStandOn(unit, node))
                    continue;

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit))
                    continue;

                if (UnityEngine.Vector3.Distance(pos, unit.Position) < 0.5f)
                    continue;

                float tileScore;
                if (prefersRanged)
                {
                    float nearestEnemyDist = float.MaxValue;
                    foreach (var enemy in enemies)
                    {
                        if (enemy == null || !enemy.IsConscious) continue;
                        float d = CombatAPI.MetersToTiles(
                            UnityEngine.Vector3.Distance(pos, enemy.Position));
                        if (d < nearestEnemyDist) nearestEnemyDist = d;
                    }
                    float safetyScore = nearestEnemyDist >= minSafeDistance ? 20f : -30f;
                    float rangeScore = abilityRange - distToCluster;
                    tileScore = safetyScore + rangeScore;
                }
                else
                {
                    float proximityBonus = UnityEngine.Mathf.Max(0f, 10f - distToCluster) * 5f;
                    tileScore = proximityBonus;
                }

                var cell = kvp.Value;
                tileScore -= cell.ProvokedAttacks * 15f;

                if (count < maxCandidates)
                {
                    buffer[count] = new AoERepositionCandidate
                    {
                        Node = node,
                        Position = pos,
                        Score = tileScore
                    };
                    if (tileScore < worstScore)
                    {
                        worstScore = tileScore;
                        worstIndex = count;
                    }
                    count++;
                }
                else if (tileScore > worstScore)
                {
                    buffer[worstIndex] = new AoERepositionCandidate
                    {
                        Node = node,
                        Position = pos,
                        Score = tileScore
                    };
                    worstScore = float.MaxValue;
                    for (int i = 0; i < maxCandidates; i++)
                    {
                        if (buffer[i].Score < worstScore)
                        {
                            worstScore = buffer[i].Score;
                            worstIndex = i;
                        }
                    }
                }
            }

            return count;
        }

        #endregion

        #region AOE Taunt (v3.1.17)

        public static PlannedAction PlanAoETaunt(
            Situation situation,
            ref float remainingAP,
            string roleName)
        {
            _sharedAbilityList.Clear();
            for (int i = 0; i < situation.AvailableBuffs.Count; i++)
            {
                var a = situation.AvailableBuffs[i];
                if (AbilityDatabase.IsTaunt(a) && CombatAPI.IsPointTargetAbility(a))
                    _sharedAbilityList.Add(a);
            }
            var aoeTaunts = _sharedAbilityList;

            if (aoeTaunts.Count == 0) return null;

            foreach (var ability in aoeTaunts)
            {
                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > remainingAP) continue;

                if (AllyStateCache.HasBuff(situation.Unit, ability)) continue;

                int minEnemiesForAoE = ClusterDetector.MIN_CLUSTER_SIZE;

                var bestPosition = AoESafetyChecker.FindBestAoEPosition(
                    ability,
                    situation.Unit,
                    situation.Enemies,
                    situation.Allies,
                    minEnemiesRequired: minEnemiesForAoE);

                if (bestPosition == null || !bestPosition.IsSafe) continue;

                string reason;
                if (!CombatAPI.CanUseAbilityOnPoint(ability, bestPosition.Position, out reason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] AOE Taunt blocked: {ability.Name} - {reason}");
                    continue;
                }

                remainingAP -= cost;
                Log.Planning.Info($"[{roleName}] AOE Taunt: {ability.Name} at ({bestPosition.Position.x:F1},{bestPosition.Position.z:F1}) " +
                    $"- {bestPosition.EnemiesHit} enemies");

                return PlannedAction.PositionalBuff(
                    ability,
                    bestPosition.Position,
                    $"AOE Taunt on {bestPosition.EnemiesHit} enemies",
                    cost);
            }

            return null;
        }

        #endregion

        #region Self-Targeted AOE (v3.1.23)

        public static PlannedAction PlanSelfTargetedAoEAttack(
            Situation situation,
            AbilityData attack,
            ref float remainingAP,
            string roleName)
        {
            if (attack == null) return null;
            if (!CombatAPI.IsSelfTargetedAoEAttack(attack)) return null;

            if (situation.RangePreference == RangePreference.PreferRanged
                && CombatHelpers.GetWeaponAttackType(attack) == CombatHelpers.WeaponAttackType.Melee)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Self-AoE {attack.Name} skipped: PreferRanged + melee-classified");
                return null;
            }

            float cost = CombatAPI.GetAbilityAPCost(attack);
            if (cost > remainingAP) return null;

            var caster = situation.Unit;

            var aoeConfig = AIConfig.GetAoEConfig();

            int adjacentEnemies = CombatAPI.CountEnemiesInPattern(
                attack,
                caster.Position,
                caster.Position,
                situation.Enemies);

            int adjacentAllies = CombatAPI.CountAlliesInPattern(
                attack,
                caster.Position,
                caster.Position,
                caster,
                situation.Allies);

            if (adjacentEnemies == 0 && adjacentAllies == 0)
            {
                for (int i = 0; i < situation.Enemies.Count; i++)
                {
                    var enemy = situation.Enemies[i];
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    if (CombatAPI.GetDistanceInTiles(caster, enemy) <= 1f)
                        adjacentEnemies++;
                }
                for (int i = 0; i < situation.Allies.Count; i++)
                {
                    var ally = situation.Allies[i];
                    if (ally == null || ally == caster) continue;
                    if (CombatAPI.GetDistanceInTiles(caster, ally) <= 1f)
                        adjacentAllies++;
                }
                if (Main.IsDebugEnabled && adjacentEnemies > 0)
                    Log.Planning.Debug($"[{roleName}] Self-AoE {attack.Name}: pattern empty, distance fallback: {adjacentEnemies} enemies, {adjacentAllies} allies within 1 cell");
            }

            if (adjacentAllies > aoeConfig.MaxPlayerAlliesHit)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Self-AoE {attack.Name} skipped: {adjacentAllies} > {aoeConfig.MaxPlayerAlliesHit} allies in pattern");
                return null;
            }

            if (adjacentEnemies < aoeConfig.SelfAoeMinAdjacentEnemies)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Self-AoE {attack.Name} skipped: {adjacentEnemies} < {aoeConfig.SelfAoeMinAdjacentEnemies} enemies in pattern");
                return null;
            }

            var selfTarget = new TargetWrapper(caster);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(attack, selfTarget, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Self-AoE {attack.Name} unavailable: {reason}");
                return null;
            }

            remainingAP -= cost;
            Log.Planning.Info($"[{roleName}] Self-AoE: {attack.Name} (hitting {adjacentEnemies} enemies, {adjacentAllies} allies nearby)");

            return PlannedAction.Buff(attack, caster,
                $"Self-AoE attack hitting {adjacentEnemies} enemies", cost);
        }

        public static PlannedAction PlanMeleeAoEAttack(
            Situation situation,
            ref float remainingAP,
            string roleName)
        {
            if (situation?.AvailableAttacks == null || situation.Enemies == null)
                return null;

            if (situation.RangePreference == RangePreference.PreferRanged)
                return null;

            var aoeConfig = AIConfig.GetAoEConfig();
            int minEnemiesForAoE = ClusterDetector.MIN_CLUSTER_SIZE;
            var caster = situation.Unit;

            _sharedAbilityList.Clear();
            var meleeAoEAbilities = _sharedAbilityList;
            for (int i = 0; i < situation.AvailableAttacks.Count; i++)
            {
                if (CombatAPI.IsMeleeAoEAbility(situation.AvailableAttacks[i]))
                    meleeAoEAbilities.Add(situation.AvailableAttacks[i]);
            }

            if (meleeAoEAbilities.Count == 0)
            {
                var allAbilities = CombatAPI.GetAvailableAbilities(caster);
                if (allAbilities != null)
                {
                    for (int i = 0; i < allAbilities.Count; i++)
                    {
                        if (CombatAPI.IsMeleeAoEAbility(allAbilities[i])
                            && !CombatAPI.IsSelfDamageBlockedAtHP(allAbilities[i], situation.HPPercent))
                            meleeAoEAbilities.Add(allAbilities[i]);
                    }
                }
            }

            if (meleeAoEAbilities.Count == 0) return null;

            for (int abilityIdx = 0; abilityIdx < meleeAoEAbilities.Count; abilityIdx++)
            {
                var ability = meleeAoEAbilities[abilityIdx];
                float cost = CombatAPI.GetAbilityAPCost(ability);
                if (cost > remainingAP) continue;

                BaseUnitEntity bestTarget = null;
                int bestEnemyCount = 0;

                var hittableEnemies = situation.HittableEnemies ?? situation.Enemies;
                for (int enemyIdx = 0; enemyIdx < hittableEnemies.Count; enemyIdx++)
                {
                    var enemy = hittableEnemies[enemyIdx];
                    if (enemy == null) continue;
                    try { if (enemy.LifeState?.IsDead == true) continue; }
                    catch (System.Exception ex) { if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[AttackPlanner] LifeState check silent"); }

                    CombatAPI.CountUnitsInPattern(
                        ability, enemy.Position, caster.Position,
                        caster, situation.Enemies, situation.Allies,
                        out int enemies, out int allies);

                    if (allies > aoeConfig.MaxPlayerAlliesHit) continue;

                    if (enemies > bestEnemyCount)
                    {
                        bestEnemyCount = enemies;
                        bestTarget = enemy;
                    }
                }

                if (bestTarget != null && bestEnemyCount >= minEnemiesForAoE)
                {
                    var targetWrapper = new TargetWrapper(bestTarget);
                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(ability, targetWrapper, out reason))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] Melee AOE {ability.Name} blocked on {bestTarget.CharacterName}: {reason}");
                        continue;
                    }

                    remainingAP -= cost;
                    Log.Planning.Info($"[{roleName}] Melee AOE: {ability.Name} -> {bestTarget.CharacterName} " +
                        $"(hitting {bestEnemyCount} enemies)");

                    return PlannedAction.Attack(ability, bestTarget,
                        $"Melee AOE hitting {bestEnemyCount} enemies", cost);
                }
            }

            return null;
        }

        #endregion

        #region Helper Methods

        public static bool IsExcluded(BaseUnitEntity target, HashSet<string> excludeTargetIds)
        {
            if (target == null || excludeTargetIds == null) return false;
            return excludeTargetIds.Contains(target.UniqueId);
        }

        public static bool IsAbilityExcluded(AbilityData ability, HashSet<string> excludeAbilityGuids)
        {
            if (ability == null || excludeAbilityGuids == null || excludeAbilityGuids.Count == 0)
                return false;

            var guid = ability.Blueprint?.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(guid)) return false;

            return excludeAbilityGuids.Contains(guid);
        }

        #endregion

        #region Kill Sequence (v3.2.30)

        public static List<PlannedAction> PlanKillSequence(Situation situation, BaseUnitEntity target, UnityEngine.Vector3? effectiveCasterPosition = null)
        {
            var actions = new List<PlannedAction>();

            if (situation == null || target == null)
                return actions;

            bool useKillSimulator = situation.CharacterSettings?.UseKillSimulator ?? true;
            if (!useKillSimulator)
                return actions;

            UnityEngine.Vector3 casterPos = effectiveCasterPosition ?? situation.Unit.Position;

            var sequence = KillSimulator.FindKillSequence(situation, target);

            if (sequence == null || !sequence.IsConfirmedKill)
                return actions;

            if (sequence.APCost > situation.CurrentAP)
                return actions;

            foreach (var ability in sequence.Abilities)
            {
                var timing = AbilityDatabase.GetTiming(ability);
                float apCost = CombatAPI.GetAbilityAPCost(ability);

                if (timing == AbilityTiming.PreAttackBuff || timing == AbilityTiming.PreCombatBuff)
                {
                    actions.Add(PlannedAction.Buff(ability, situation.Unit, "Kill sequence buff", apCost));
                }
                else
                {
                    // destination-aware (effectiveCasterPosition)
                    if (!AoESafetyChecker.IsAoESafeForUnitTargetFromPosition(ability, casterPos, situation.Unit, target, situation.Allies))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] Kill sequence BLOCKED by ally safety: {ability.Name} -> {target.CharacterName} (from {(effectiveCasterPosition.HasValue ? "destination" : "current")})");
                        actions.Clear();
                        return actions;
                    }
                    actions.Add(PlannedAction.Attack(ability, target, "Kill sequence attack", apCost));
                }
            }

            if (actions.Count > 0)
            {
                Log.Planning.Info($"[AttackPlanner] Kill sequence: {string.Join(" → ", sequence.Abilities.Select(a => a.Name))} = {sequence.TotalDamage:F0} dmg");
            }

            return actions;
        }

        public static BaseUnitEntity FindBestKillTarget(Situation situation)
        {
            if (situation == null || situation.HittableEnemies == null)
                return null;

            bool useKillSimulator = situation.CharacterSettings?.UseKillSimulator ?? true;
            if (!useKillSimulator)
                return null;

            BaseUnitEntity bestTarget = null;
            float bestEfficiency = 0f;

            foreach (var enemy in situation.HittableEnemies)
            {
                if (enemy == null || enemy.LifeState.IsDead)
                    continue;

                var sequence = KillSimulator.FindKillSequence(situation, enemy);
                if (sequence != null && sequence.IsConfirmedKill && sequence.APCost <= situation.CurrentAP)
                {
                    if (sequence.ExpectedEfficiency > bestEfficiency)
                    {
                        bestEfficiency = sequence.ExpectedEfficiency;
                        bestTarget = enemy;
                    }
                }
            }

            if (bestTarget != null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[AttackPlanner] Best kill target: {bestTarget.CharacterName} (efficiency={bestEfficiency:F1})");
            }

            return bestTarget;
        }

        #endregion
    }
}
