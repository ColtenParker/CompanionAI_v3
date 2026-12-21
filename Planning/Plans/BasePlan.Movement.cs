using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Planning.Planners;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Movement - Delegates to MovementPlanner

        protected PlannedAction PlanMoveOrGapCloser(Situation situation, ref float remainingAP, bool forceMove, bool bypassCanMoveCheck, float predictedMP, AttackPhaseContext attackContext)
            => MovementPlanner.PlanMoveOrGapCloser(situation, ref remainingAP, RoleName, forceMove, bypassCanMoveCheck, predictedMP, attackContext);

        protected PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP)
            => MovementPlanner.PlanGapCloser(situation, target, ref remainingAP, RoleName);

        protected PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP, ref float remainingMP)
            => MovementPlanner.PlanGapCloser(situation, target, ref remainingAP, ref remainingMP, RoleName);

        protected PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP, ref float remainingMP, out PlannedAction preMoveAction)
            => MovementPlanner.PlanGapCloser(situation, target, ref remainingAP, ref remainingMP, RoleName, out preMoveAction);

        protected PlannedAction TryPlanPushRecoveryGapCloser(
            Situation situation, PlannedAction attackAction,
            ref float remainingAP, ref float remainingMP, APBudget budget)
        {
            if (attackAction?.Ability?.Weapon == null) return null;
            if (!attackAction.Ability.Weapon.Blueprint.IsMelee) return null;
            if (!CombatAPI.CanMeleeAttackCausePush(situation.Unit)) return null;
            if (!budget.CanAfford(0, remainingAP)) return null;

            var pushTarget = attackAction.Target?.Entity as BaseUnitEntity;
            if (pushTarget == null) return null;

            var gapCloser = PlanGapCloser(situation, pushTarget, ref remainingAP, ref remainingMP);
            if (gapCloser != null)
            {
                Log.Planning.Info($"[{RoleName}] Push recovery: {gapCloser.Ability?.Name} → {pushTarget.CharacterName} (melee push detected)");
            }
            return gapCloser;
        }

        protected PlannedAction EvaluateGapCloserAsAttack(
            Situation situation,
            ref float remainingAP,
            ref float remainingMP,
            out PlannedAction preMoveAction)
        {
            preMoveAction = null;

            if (situation.PrefersRanged) return null;

            var attacks = situation.AvailableAttacks;
            if (attacks == null || attacks.Count == 0) return null;

            BaseUnitEntity bestTarget = situation.BestTarget ?? situation.NearestEnemy;
            if (bestTarget == null) return null;

            AbilityData bestGapCloser = null;
            float bestScore = 0f;

            for (int i = 0; i < attacks.Count; i++)
            {
                var attack = attacks[i];
                if (!AbilityDatabase.IsGapCloser(attack)) continue;

                float apCost = CombatAPI.GetAbilityAPCost(attack);
                if (apCost > remainingAP) continue;

                float score = UtilityScorer.ScoreAttack(attack, bestTarget, situation);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestGapCloser = attack;
                }
            }

            if (bestGapCloser == null) return null;

            float tempAP = remainingAP;
            float tempMP = remainingMP;
            PlannedAction preMove;
            var action = MovementPlanner.PlanGapCloser(
                situation, bestTarget, ref tempAP, ref tempMP, RoleName, out preMove);

            if (action == null) return null;

            remainingAP = tempAP;
            remainingMP = tempMP;
            preMoveAction = preMove;

            Log.Planning.Info($"[{RoleName}] ★ GapCloser as attack: {bestGapCloser.Name} -> " +
                $"{bestTarget.CharacterName} (score={bestScore:F0}, dist={CombatCache.GetDistanceInTiles(situation.Unit, bestTarget):F1}" +
                (preMove != null ? ", walk+jump combo" : "") + ")");

            return action;
        }

        protected PlannedAction PlanMoveToEnemy(Situation situation)
            => MovementPlanner.PlanMoveToEnemy(situation, RoleName);

        protected PlannedAction PlanRetreat(Situation situation)
            => MovementPlanner.PlanRetreat(situation);

        protected PlannedAction PlanPostActionSafeRetreat(Situation situation)
            => MovementPlanner.PlanPostActionSafeRetreat(situation);

        // Tactical Reposition delegate
        protected PlannedAction PlanTacticalReposition(Situation situation, float remainingMP)
            => MovementPlanner.PlanTacticalReposition(situation, remainingMP);

        protected bool ShouldRetreat(Situation situation)
            => MovementPlanner.ShouldRetreat(situation);

        protected PlannedAction PlanMPBuffBeforeMove(Situation situation, ref float remainingAP, ref float remainingMP)
        {
            if (situation.MPBuffAbility == null) return null;
            if (situation.HasHittableEnemies) return null;
            if (!situation.HasLivingEnemies) return null;
            if (situation.CurrentMP > 3f) return null;

            var ability = situation.MPBuffAbility;
            float cost = CombatAPI.GetAbilityAPCost(ability);
            if (remainingAP < cost + 1f) return null;

            if (ability.GetUnavailabilityReasons().Any()) return null;
            if (ability.IsRestricted) return null;

            remainingAP -= cost;
            remainingMP += situation.MPBuffExpectedRecovery;

            Log.Planning.Info($"[{RoleName}] MPBuff before move: {ability.Name} (cost={cost:F1} AP, +{situation.MPBuffExpectedRecovery:F0} MP, predicted MP={remainingMP:F1})");

            return new PlannedAction
            {
                Type = ActionType.Buff,
                Ability = ability,
                Target = new TargetWrapper(situation.Unit),
                Priority = 18
            };
        }

        protected void PlanFreeAttackBuffs(List<PlannedAction> actions, Situation situation)
        {
            if (!situation.HasHittableEnemies) return;
            if (situation.AvailableBuffs == null || situation.AvailableBuffs.Count == 0) return;

            var selfTarget = new TargetWrapper(situation.Unit);

            foreach (var buff in situation.AvailableBuffs)
            {
                var timing = AbilityDatabase.GetTiming(buff);
                if (timing != AbilityTiming.PreAttackBuff && timing != AbilityTiming.RighteousFury
                    && timing != AbilityTiming.SelfDamage)
                    continue;

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > 0f) continue;

                if (AbilityDatabase.IsRunAndGun(buff)) continue;
                if (AbilityDatabase.IsPostFirstAction(buff)) continue;
                if (AllyStateCache.HasBuff(situation.Unit, buff)) continue;

                string buffGuid = buff.Blueprint?.AssetGuid?.ToString() ?? buff.Name ?? "";
                if (_plannedBuffGuids.Contains(buffGuid)) continue;

                string reason;
                if (!CombatAPI.CanUseAbilityOn(buff, selfTarget, out reason)) continue;

                actions.Add(PlannedAction.Buff(buff, situation.Unit, $"Free attack buff: {buff.Name}", 0f));
                _plannedBuffGuids.Add(buffGuid);
                Log.Planning.Info($"[{RoleName}] Phase 4.05: Free buff {buff.Name}");
            }
        }

        protected void PlanZeroAPAttacks(List<PlannedAction> actions, Situation situation,
            HashSet<string> plannedAbilityGuids = null, int maxAttacks = 3)
        {
            if (!situation.HasHittableEnemies) return;

            var zeroAPAttacks = CombatAPI.GetZeroAPAttacks(situation.Unit, situation.RangePreference);
            if (zeroAPAttacks.Count == 0) return;

            int planned = 0;
            foreach (var attack in zeroAPAttacks)
            {
                if (planned >= maxAttacks) break;

                var guid = attack.Blueprint?.AssetGuid?.ToString();
                if (plannedAbilityGuids != null && !string.IsNullOrEmpty(guid) && plannedAbilityGuids.Contains(guid))
                    continue;

                bool alreadyPlanned = false;
                for (int i = 0; i < actions.Count; i++)
                {
                    if (actions[i].Ability == attack) { alreadyPlanned = true; break; }
                }
                if (alreadyPlanned) continue;

                if (attack.GetUnavailabilityReasons().Any()) continue;
                if (attack.IsRestricted) continue;

                foreach (var enemy in situation.HittableEnemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;

                    var targetWrapper = new TargetWrapper(enemy);
                    string reason;
                    if (!CombatAPI.CanUseAbilityOn(attack, targetWrapper, out reason)) continue;

                    if (situation.Allies != null
                        && !AoESafetyChecker.IsAoESafeForUnitTarget(attack, situation.Unit, enemy, situation.Allies))
                    {
                        if (Main.IsDebugEnabled)
                            Log.Planning.Debug($"[{RoleName}] 0-AP attack BLOCKED by ally safety: {attack.Name} -> {enemy.CharacterName}");
                        continue;
                    }

                    actions.Add(PlannedAction.Attack(attack, enemy,
                        $"0-AP attack: {attack.Name}", 0f));
                    Log.Planning.Info($"[{RoleName}] 0-AP attack: {attack.Name} -> {enemy.CharacterName}");
                    planned++;
                    break;
                }
            }
        }

        protected PlannedAction PlanAoEEvacuation(Situation situation)
        {
            if (!situation.NeedsAoEEvacuation) return null;
            if (!situation.CanMove || situation.CurrentMP <= 0) return null;

            var unit = situation.Unit;
            bool inDamage = situation.IsInDamagingAoE;
            bool inPsychicNull = situation.IsInPsychicNullZone;
            string reason = inDamage && inPsychicNull ? "damaging AoE + psychic null zone"
                          : inDamage ? "damaging AoE"
                          : "psychic null zone";
            Log.Planning.Info($"[{RoleName}] ★ AoE Evacuation: {unit.CharacterName} is in {reason}, searching for safe tile");

            try
            {
                var reachableTiles = MovementAPI.GetTickMoveVariants(unit)
                    ?? MovementAPI.FindAllReachableTilesWithThreatsSync(unit);
                if (reachableTiles == null || reachableTiles.Count == 0)
                {
                    Log.Planning.Info($"[{RoleName}] AoE Evacuation: No reachable tiles");
                    return null;
                }

                GraphNode bestNode = null;
                float bestCost = float.MaxValue;

                var currentNode = unit.Position.GetNearestNodeXZ();

                foreach (var kvp in reachableTiles)
                {
                    var node = kvp.Key as CustomGridNodeBase;
                    if (node == null) continue;

                    if (node == currentNode) continue;

                    if (!kvp.Value.IsCanStand) continue;

                    var pos = node.Vector3Position;

                    if (inDamage && CombatAPI.IsPositionInDamagingAoE(pos, unit)) continue;
                    if (inPsychicNull && CombatAPI.IsPositionInPsychicNullZone(pos)) continue;

                    float pathCost = kvp.Value.Length;
                    if (pathCost < bestCost)
                    {
                        bestCost = pathCost;
                        bestNode = kvp.Key;
                    }
                }

                if (bestNode == null)
                {
                    Log.Planning.Info($"[{RoleName}] AoE Evacuation: No safe tile found within movement range!");
                    return null;
                }

                var safePos = ((CustomGridNodeBase)bestNode).Vector3Position;
                Log.Planning.Info($"[{RoleName}] ★ AoE Evacuation: Moving to ({safePos.x:F1},{safePos.z:F1}), pathCost={bestCost:F1}MP");

                var evacMove = PlannedAction.Move(safePos, $"Emergency evacuation ({reason})");
                evacMove.IsEvacuationMove = true;
                return evacMove;
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[{RoleName}] AoE Evacuation error");
                return null;
            }
        }

        protected TurnPlan CreatePlanWithSnapshot(List<PlannedAction> actions, TurnPriority priority, string reasoning, Situation situation)
        {
            return new TurnPlan(actions, priority, reasoning, situation.HPPercent, situation.NearestEnemyDistance,
                situation.NormalHittableCount, situation.CurrentAP, situation.CurrentMP,
                CombatAPI.GetZeroAPAttacks(situation.Unit).Count);
        }

        protected TurnPlan ExecuteCommonEarlyPhases(
            List<PlannedAction> actions,
            Situation situation,
            ref float remainingAP)
        {
            if (CombatAPI.HasFreeUltimateBuff(situation.Unit))
            {
                var ultimateAction = PlanUltimate(situation, ref remainingAP);
                if (ultimateAction != null)
                {
                    actions.Add(ultimateAction);
                    return CreatePlanWithSnapshot(actions, TurnPriority.Critical,
                        $"{RoleName} ultimate (Transcend Potential)", situation);
                }
                Log.Planning.Info($"[{RoleName}] Ultimate failed during Transcend Potential - ending turn");
                actions.Add(PlannedAction.EndTurn($"{RoleName} no ultimate available"));
                return CreatePlanWithSnapshot(actions, TurnPriority.EndTurn,
                    $"{RoleName} ultimate failed (Transcend Potential)", situation);
            }

            // Phase 0.5: AoE Evacuation
            if (situation.NeedsAoEEvacuation && situation.CanMove && !situation.HasEvacuatedThisTurn)
            {
                var evacAction = PlanAoEEvacuation(situation);
                if (evacAction != null)
                {
                    actions.Add(evacAction);
                    return CreatePlanWithSnapshot(actions, TurnPriority.Emergency,
                        $"{RoleName} AoE evacuation", situation);
                }
            }

            // Phase 1: Emergency Heal
            var healAction = PlanEmergencyHeal(situation, ref remainingAP);
            if (healAction != null)
            {
                actions.Add(healAction);
                return CreatePlanWithSnapshot(actions, TurnPriority.Emergency,
                    $"{RoleName} emergency heal", situation);
            }

            // Phase 1.2: an ally in critical danger is healed before this unit attacks. Other roles otherwise
            // heal only with AP left over after attacking (Phase 6.5), which is usually none. Support plans its
            // own heals first, at a higher threshold.
            if (!RoleTuning.IsSupport(situation))
            {
                var criticalHeal = PlanOpportunisticAllyHeal(situation, ref remainingAP, situation.CurrentMP, SC.EmergencyHealHP);
                if (criticalHeal != null && criticalHeal.Count > 0)
                {
                    actions.AddRange(criticalHeal);
                    Log.Planning.Info($"[{RoleName}] Phase 1.2: Healing an ally below {SC.EmergencyHealHP:F0}% before attacking");
                    return CreatePlanWithSnapshot(actions, TurnPriority.Emergency,
                        $"{RoleName} critical ally heal", situation);
                }
            }

            var reloadAction = PlanReload(situation, ref remainingAP);
            if (reloadAction != null)
                actions.Add(reloadAction);

            return null;
        }

        #region Phase 0.2: Common Early Phase Methods

        /// <summary>
        ///
        /// Phase 1.8:  Approach Stance
        /// </summary>
        protected TurnPlan ExecuteCommonEarlyPhases(PlanContext ctx)
        {
            var earlyReturn = ExecuteCommonEarlyPhases(ctx.Actions, ctx.Situation, ref ctx.RemainingAP);
            if (earlyReturn != null) return earlyReturn;

            var switchReturn = ExecuteWeaponSwitchPhase(ctx);
            if (switchReturn != null) return switchReturn;

            // Phase 1.8: Approach Stance
            ExecuteApproachStancePhase(ctx);

            return null;
        }

        protected virtual TurnPlan ExecuteWeaponSwitchPhase(PlanContext ctx)
        {
            var situation = ctx.Situation;
            if (situation.WeaponRotationAvailable
                && (!situation.HasHittableEnemies || ShouldSwitchForEffectiveness(situation))
                && ShouldSwitchFirst(situation))
            {
                var switchActions = PlanWeaponSetRotationAttack(situation, ref ctx.RemainingAP);
                if (switchActions.Count > 0)
                {
                    ctx.Actions.AddRange(switchActions);
                    Log.Planning.Info($"[{ctx.RoleName}] Phase 1.55: Switch-First — switching weapon for better effectiveness");
                    return CreatePlanWithSnapshot(ctx.Actions, TurnPriority.DirectAttack,
                        $"{ctx.RoleName} weapon switch-first", ctx.Situation);
                }
            }

            return null;
        }

        protected void ExecuteApproachStancePhase(PlanContext ctx)
        {
            bool preferOffensive = ctx.Role == AIRole.DPS || ctx.Role == AIRole.Overseer;
            var approachStance = PlanApproachStance(ctx.Situation, preferOffensive: preferOffensive);
            if (approachStance != null)
                ctx.Actions.Add(approachStance);
        }

        #endregion

        protected static bool HasUsedWarpRelayThisTurn(Situation situation, TurnState turnState)
        {
            return situation.FamiliarType == PetType.Raven
                && (turnState?.HasExecutedAbilityMatching(FamiliarAbilities.IsWarpRelayTarget) ?? false);
        }

        protected bool ExecuteFamiliarSupportPhase(
            List<PlannedAction> actions,
            Situation situation,
            TurnState turnState,
            ref float remainingAP,
            bool supportMode,
            out HashSet<string> usedKeystoneGuids)
        {
            usedKeystoneGuids = supportMode ? new HashSet<string>() : null;
            bool usedWarpRelay = HasUsedWarpRelayThisTurn(situation, turnState);

            if (!situation.HasFamiliar) return false;

            var prioritySignal = PlanFamiliarPrioritySignal(situation, ref remainingAP);
            if (prioritySignal != null)
                actions.Add(prioritySignal);

            bool mastiffApprehendActive = false;
            if (situation.FamiliarType == PetType.Mastiff)
            {
                string apprehendTargetId = TeamBlackboard.Instance.GetMastiffApprehendTarget(situation.Unit.UniqueId);
                if (apprehendTargetId != null)
                {
                    var apprehendTarget = CollectionHelper.FirstOrDefault(situation.Enemies,
                        e => e.IsConscious && e.UniqueId == apprehendTargetId);
                    mastiffApprehendActive = apprehendTarget != null;
                    if (mastiffApprehendActive && Main.IsDebugEnabled)
                        Log.Planning.Debug($"[{RoleName}] Phase 1.75: Mastiff Apprehend active — skipping mastiff commands (AP saved)");
                }
            }

            if (!mastiffApprehendActive)
            {
                var mastiffFast = PlanFamiliarFast(situation, ref remainingAP);
                if (mastiffFast != null)
                    actions.Add(mastiffFast);
            }

            var familiarRelocate = PlanFamiliarRelocate(situation, ref remainingAP);
            if (familiarRelocate != null)
                actions.Add(familiarRelocate);

            var keystoneActions = PlanAllFamiliarKeystoneBuffs(situation, ref remainingAP);
            if (keystoneActions.Count > 0)
            {
                actions.AddRange(keystoneActions);
                Log.Planning.Info($"[{RoleName}] Phase 1.75: {keystoneActions.Count} keystone abilities planned");
                usedWarpRelay = situation.FamiliarType == PetType.Raven;

                if (supportMode)
                {
                    foreach (var action in keystoneActions)
                    {
                        if (action.Ability?.Blueprint != null)
                        {
                            string guid = action.Ability.Blueprint.AssetGuid?.ToString();
                            if (!string.IsNullOrEmpty(guid))
                                usedKeystoneGuids.Add(guid);
                        }
                    }
                }
            }

            if (usedWarpRelay)
            {
                var cycle = PlanFamiliarCycle(situation, ref remainingAP, usedWarpRelay);
                if (cycle != null)
                    actions.Add(cycle);
            }

            var hex = PlanFamiliarHex(situation, ref remainingAP);
            if (hex != null)
                actions.Add(hex);

            if (!mastiffApprehendActive)
            {
                var familiarApprehend = PlanFamiliarApprehend(situation, ref remainingAP);
                if (familiarApprehend != null)
                    actions.Add(familiarApprehend);
                else
                {
                    var jumpClaws = PlanFamiliarJumpClaws(situation, ref remainingAP);
                    if (jumpClaws != null)
                        actions.Add(jumpClaws);
                    else
                    {
                        var mastiffClaws = PlanFamiliarClaws(situation, ref remainingAP);
                        if (mastiffClaws != null)
                            actions.Add(mastiffClaws);
                        else
                        {
                            var roam = PlanFamiliarRoam(situation, ref remainingAP);
                            if (roam != null)
                                actions.Add(roam);
                        }
                    }
                }
            }

            if (supportMode && !HasPlannedApprehend(actions))
            {
                var familiarProtect = PlanFamiliarProtect(situation, ref remainingAP);
                if (familiarProtect != null)
                    actions.Add(familiarProtect);
            }

            var familiarObstruct = PlanFamiliarObstruct(situation, ref remainingAP);
            if (familiarObstruct != null)
                actions.Add(familiarObstruct);

            var blindingDive = PlanFamiliarBlindingDive(situation, ref remainingAP);
            if (blindingDive != null)
                actions.Add(blindingDive);

            if (supportMode)
            {
                var familiarScreen = PlanFamiliarScreen(situation, ref remainingAP);
                if (familiarScreen != null)
                    actions.Add(familiarScreen);
            }

            var aerialRush = PlanFamiliarAerialRush(situation, ref remainingAP);
            if (aerialRush != null)
                actions.Add(aerialRush);

            if (blindingDive == null && aerialRush == null)
            {
                var eagleClaws = PlanFamiliarClaws(situation, ref remainingAP);
                if (eagleClaws != null)
                    actions.Add(eagleClaws);
            }

            return usedWarpRelay;
        }

        protected int ExecutePositionalBuffPhase(
            List<PlannedAction> actions,
            Situation situation,
            ref float remainingAP,
            HashSet<string> usedBuffGuids = null)
        {
            if (usedBuffGuids == null)
                usedBuffGuids = _plannedBuffGuids;

            int positionalBuffCount = 0;
            while (positionalBuffCount < MAX_POSITIONAL_BUFFS && remainingAP >= 1f)
            {
                var positionalBuffAction = PlanPositionalBuff(situation, ref remainingAP, usedBuffGuids, actions);
                if (positionalBuffAction == null) break;
                actions.Add(positionalBuffAction);
                positionalBuffCount++;
            }

            return positionalBuffCount;
        }

        protected void ExecuteFallbackBuffsPhase(
            List<PlannedAction> actions,
            Situation situation,
            ref float remainingAP,
            bool didPlanAttack,
            TacticalEvaluation tacticalEval,
            bool tryAllyBuffFirst = true,
            bool includeFallbackDebuff = false)
        {
            bool skipFallbackForMelee = !situation.PrefersRanged &&
                tacticalEval?.ChosenStrategy == TacticalStrategy.MoveOnly &&
                situation.HasLivingEnemies;

            if (skipFallbackForMelee)
            {
                Log.Planning.Info($"[{RoleName}] Fallback buffs: Skipping (melee MoveOnly — save for post-move attack)");
            }
            else if (!didPlanAttack && remainingAP >= 1f && situation.AvailableBuffs.Count > 0)
            {
                Log.Planning.Info($"[{RoleName}] Fallback buffs: No attack possible, using remaining buffs (AP={remainingAP:F1})");

                foreach (var buff in situation.AvailableBuffs)
                {
                    if (remainingAP < 1f) break;

                    var timing = AbilityDatabase.GetTiming(buff);
                    if (timing == AbilityTiming.PreAttackBuff ||
                        timing == AbilityTiming.HeroicAct ||
                        timing == AbilityTiming.RighteousFury ||
                        timing == AbilityTiming.TurnEnding)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Fallback buffs: Skip {buff.Name} (timing={timing})");
                        continue;
                    }

                    if (AbilityDatabase.IsSpringAttackAbility(buff))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Fallback buffs: Skip {buff.Name} (SpringAttack)");
                        continue;
                    }

                    string buffGuid = buff.Blueprint?.AssetGuid?.ToString() ?? buff.Name ?? "";
                    if (_plannedBuffGuids.Contains(buffGuid))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Fallback buffs: Skip {buff.Name} (already planned this turn)");
                        continue;
                    }

                    float cost = CombatAPI.GetAbilityAPCost(buff);
                    if (cost > remainingAP) continue;

                    if (AllyStateCache.HasBuff(situation.Unit, buff)) continue;

                    var bp = buff.Blueprint;
                    if (bp?.CanTargetSelf != true && bp?.CanTargetFriends != true) continue;

                    bool usedOnAlly = false;
                    if (tryAllyBuffFirst && bp?.CanTargetFriends == true && situation.CombatantAllies != null)
                    {
                        foreach (var ally in situation.CombatantAllies)
                        {
                            if (ally == null || ally.LifeState.IsDead || ally == situation.Unit) continue;
                            if (AllyStateCache.HasBuff(ally, buff)) continue;
                            if (!CombatAPI.NeedsBuffRefresh(ally, buff)) continue;

                            var allyTarget = new TargetWrapper(ally);
                            string allyReason;
                            if (CombatAPI.CanUseAbilityOn(buff, allyTarget, out allyReason))
                            {
                                remainingAP -= cost;
                                actions.Add(PlannedAction.Buff(buff, ally, $"Fallback buff ally: {buff.Name}", cost));
                                _plannedBuffGuids.Add(buffGuid);
                                Log.Planning.Info($"[{RoleName}] Fallback buff (ally): {buff.Name} -> {ally.CharacterName}");
                                usedOnAlly = true;
                                break;
                            }
                        }
                    }

                    if (!usedOnAlly)
                    {
                        var target = new TargetWrapper(situation.Unit);
                        string reason;
                        if (CombatAPI.CanUseAbilityOn(buff, target, out reason))
                        {
                            remainingAP -= cost;
                            actions.Add(PlannedAction.Buff(buff, situation.Unit, "Fallback buff - no attack available", cost));
                            _plannedBuffGuids.Add(buffGuid);
                            Log.Planning.Info($"[{RoleName}] Fallback buff: {buff.Name}");
                        }
                    }
                }
            }

            if (includeFallbackDebuff && !didPlanAttack && remainingAP >= 1f
                && situation.AvailableDebuffs.Count > 0 && situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                var debuffAction = PlanDebuff(situation, situation.NearestEnemy, ref remainingAP);
                if (debuffAction != null)
                {
                    actions.Add(debuffAction);
                    Log.Planning.Info($"[{RoleName}] Fallback debuff: {debuffAction.Ability?.Name}");
                }
            }
        }

        #endregion
    }
}
