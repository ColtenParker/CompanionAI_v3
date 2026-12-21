using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using Kingmaker.View.Covers;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.Diagnostics;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    /// <summary>
    ///
    /// </summary>
    public class OverseerPlan : BasePlan
    {
        protected override string RoleName => "Overseer";

        public override TurnPlan CreatePlan(Situation situation, TurnState turnState)
        {
            ResetPlannedBuffTracking();

            var actions = new List<PlannedAction>();
            float remainingAP = situation.CurrentAP;
            float remainingMP = situation.CurrentMP;

            if (!situation.HasFamiliar)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] Warning: No familiar detected, unexpected state");
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] CreatePlan: AP={remainingAP:F1}, MP={remainingMP:F1}, " +
                $"FamiliarType={situation.FamiliarType}, HasFamiliar={situation.HasFamiliar}");

            var budget = CreateAPBudget(situation, remainingAP, CalculateMasterMinAttackAP(situation));
            Log.Planning.Info($"[Overseer] {budget}");

            TurnStrategy strategy = EvaluateOrReuseStrategy(situation, turnState, ref budget, "Overseer", Settings.AIRole.Overseer);

            var earlyReturn = ExecuteCommonEarlyPhases(actions, situation, ref remainingAP);
            if (earlyReturn != null) return earlyReturn;

            if (situation.WeaponRotationAvailable
                && (!situation.HasHittableEnemies || ShouldSwitchForEffectiveness(situation))
                && ShouldSwitchFirst(situation))
            {
                var switchActions = PlanWeaponSetRotationAttack(situation, ref remainingAP);
                if (switchActions.Count > 0)
                {
                    actions.AddRange(switchActions);
                    Log.Planning.Info($"[Overseer] Phase 1.55: Switch-First — switching weapon for better effectiveness");
                    return CreatePlanWithSnapshot(actions, TurnPriority.DirectAttack, "Overseer weapon switch-first", situation);
                }
            }

            var approachStance = PlanApproachStance(situation, preferOffensive: true);
            if (approachStance != null) actions.Add(approachStance);

            // Phase 1.9: abilities with drawbacks, each weighed by its own rule
            actions.AddRange(Planners.DrawbackAbilityPlanner.Plan(situation, ref remainingAP));

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            var heroicAction = PlanHeroicAct(situation, ref remainingAP);
            bool heroicActPlanned = heroicAction != null;
            if (heroicActPlanned)
            {
                if (situation.FamiliarType == PetType.Raven)
                {
                    heroicAction.GroupTag = "OverseerHeroicWarp";
                    heroicAction.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                }
                actions.Add(heroicAction);
                Log.Planning.Info($"[Overseer] Phase 2: HeroicAct planned (Momentum will be active for WarpRelay)");
            }

            bool usedWarpRelay = HasUsedWarpRelayThisTurn(situation, turnState);
            bool didAggressiveRelocate = false;

            bool isRavenBuffPhase = situation.OptimalFamiliarPosition?.IsBuffPhase ?? true;
            if (situation.FamiliarType == PetType.Raven && situation.HasFamiliar)
            {
                Log.Planning.Info($"[Overseer] Raven Turn Phase: {(isRavenBuffPhase ? "BUFF MODE (spread ally buffs first)" : "DEBUFF MODE (switch to enemy debuffs)")}");
                CombatReportCollector.Instance.LogPhase($"Raven: {(isRavenBuffPhase ? "BUFF" : "DEBUFF")} MODE");
            }

            var usedKeystoneAbilityGuids = new HashSet<string>();

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (situation.HasFamiliar && !FamiliarAPI.IsFamiliarConscious(situation.Unit))
            {
                var reactivate = CollectionHelper.FirstOrDefault(situation.FamiliarAbilities,
                    a => FamiliarAbilities.IsReactivateAbility(a));
                if (reactivate != null)
                {
                    float apCost = CombatAPI.GetAbilityAPCost(reactivate);
                    if (remainingAP >= apCost)
                    {
                        var familiarTarget = new TargetWrapper(situation.Familiar);
                        string reason;
                        if (CombatAPI.CanUseAbilityOn(reactivate, familiarTarget, out reason))
                        {
                            remainingAP -= apCost;
                            var reactivateAction = PlannedAction.Support(reactivate, situation.Familiar,
                                $"Reactivate {situation.Familiar.CharacterName}", apCost);
                            reactivateAction.IsFamiliarTarget = true;
                            actions.Add(reactivateAction);
                            Log.Planning.Info($"[Overseer] Phase 2.9: ★ Familiar Reactivation — {situation.Familiar.CharacterName}");

                            return CreatePlanWithSnapshot(actions, TurnPriority.Emergency,
                                "Overseer familiar reactivation", situation);
                        }
                        else
                        {
                            Log.Planning.Debug($"[Overseer] Phase 2.9: Reactivate blocked ({reason}), attempting move toward familiar");

                            float reactivateRange = CombatAPI.GetAbilityRangeInTiles(reactivate);
                            float distToFamiliar = CombatAPI.GetDistanceInTiles(situation.Unit, situation.Familiar);
                            Log.Planning.Debug($"[Overseer] Phase 2.9: Familiar dist={distToFamiliar:F1} tiles, reactivate range={reactivateRange} tiles");

                            var approachPos = MovementAPI.FindBestApproachPosition(situation.Unit, situation.Familiar);
                            if (approachPos != null)
                            {
                                float distAfterMove = CombatAPI.GetDistanceInTiles(approachPos.Position, situation.Familiar);
                                Log.Planning.Debug($"[Overseer] Phase 2.9: After move dist={distAfterMove:F1} tiles to familiar");

                                if (distAfterMove <= reactivateRange)
                                {
                                    actions.Add(PlannedAction.Move(approachPos.Position,
                                        $"Move toward unconscious {situation.Familiar.CharacterName} for reactivation"));
                                    remainingAP -= apCost;
                                    var moveReactivateAction = PlannedAction.Support(reactivate, situation.Familiar,
                                        $"Reactivate {situation.Familiar.CharacterName}", apCost);
                                    moveReactivateAction.IsFamiliarTarget = true;
                                    actions.Add(moveReactivateAction);
                                    Log.Planning.Info($"[Overseer] Phase 2.9: ★ Move + Reactivate — {situation.Familiar.CharacterName} (dist after move: {distAfterMove:F1})");

                                    return CreatePlanWithSnapshot(actions, TurnPriority.Emergency,
                                        "Overseer move + familiar reactivation", situation);
                                }
                                else
                                {
                                    actions.Add(PlannedAction.Move(approachPos.Position,
                                        $"Approach unconscious {situation.Familiar.CharacterName} (out of reactivation range)"));
                                    remainingMP = 0;
                                    Log.Planning.Info($"[Overseer] Phase 2.9: Approaching familiar — dist after move: {distAfterMove:F1} (need {reactivateRange})");
                                }
                            }
                            else
                            {
                                Log.Planning.Debug($"[Overseer] Phase 2.9: No reachable tiles toward familiar");
                            }
                        }
                    }
                    else
                    {
                        Log.Planning.Debug($"[Overseer] Phase 2.9: Not enough AP for reactivation (need {apCost}, have {remainingAP})");
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // Phase 3: Familiar Abilities (PRIMARY DAMAGE/UTILITY)
            // ══════════════════════════════════════════════════════════════
            if (situation.HasFamiliar)
            {
                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.ServoskullSwarm)
                {
                    var prioritySignal = PlanFamiliarPrioritySignal(situation, ref remainingAP);
                    if (prioritySignal != null)
                    {
                        actions.Add(prioritySignal);
                        Log.Planning.Info($"[Overseer] Phase 3.1: Priority Signal");
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────

                // ────────────────────────────────────────────────────────────
                // Phase 3.2.5 - Pre-relocate Keystone Buffs (DEBUFF mode)
                // ────────────────────────────────────────────────────────────
                bool preRelocateKeystoneDone = false;
                List<PlannedAction> postRelocateDebuffs = null;
                if (!isRavenBuffPhase && situation.FamiliarType == PetType.Raven && situation.Familiar != null)
                {
                    var preKeystoneActions = PlanAllFamiliarKeystoneBuffs(situation, ref remainingAP, heroicActPlanned,
                        overrideCheckPosition: situation.Familiar.Position);
                    if (preKeystoneActions.Count > 0)
                    {
                        var preRelocateBuffs = new List<PlannedAction>();
                        postRelocateDebuffs = new List<PlannedAction>();
                        foreach (var ka in preKeystoneActions)
                        {
                            if (ka.Type == ActionType.Attack || ka.Type == ActionType.Debuff)
                                postRelocateDebuffs.Add(ka);
                            else
                                preRelocateBuffs.Add(ka);
                        }

                        if (heroicActPlanned)
                        {
                            foreach (var ka in preRelocateBuffs)
                                ka.GroupTag = "OverseerHeroicWarp";
                            foreach (var ka in postRelocateDebuffs)
                                ka.GroupTag = "OverseerHeroicWarp";
                        }

                        if (preRelocateBuffs.Count > 0)
                        {
                            actions.AddRange(preRelocateBuffs);
                            Log.Planning.Info($"[Overseer] Phase 3.2.5: {preRelocateBuffs.Count} keystone BUFFS delivered BEFORE relocate");

                            foreach (var action in preRelocateBuffs)
                            {
                                if (action.Ability?.Blueprint != null)
                                {
                                    string guid = action.Ability.Blueprint.AssetGuid?.ToString();
                                    if (!string.IsNullOrEmpty(guid))
                                        usedKeystoneAbilityGuids.Add(guid);
                                }
                            }
                            usedWarpRelay = true;
                        }

                        if (postRelocateDebuffs.Count > 0)
                        {
                            Log.Planning.Info($"[Overseer] Phase 3.2.5: {postRelocateDebuffs.Count} keystone DEBUFFS deferred to after relocate");
                        }

                        preRelocateKeystoneDone = true;
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                var familiarRelocate = PlanFamiliarRelocate(situation, ref remainingAP);
                if (familiarRelocate != null)
                {
                    actions.Add(familiarRelocate);
                    Log.Planning.Info($"[Overseer] Phase 3.3: Familiar Relocate");
                }

                // Phase 3.3.5 - Post-relocate Debuffs
                if (postRelocateDebuffs != null && postRelocateDebuffs.Count > 0)
                {
                    actions.AddRange(postRelocateDebuffs);
                    Log.Planning.Info($"[Overseer] Phase 3.3.5: {postRelocateDebuffs.Count} keystone DEBUFFS after relocate");

                    foreach (var action in postRelocateDebuffs)
                    {
                        if (action.Ability?.Blueprint != null)
                        {
                            string guid = action.Ability.Blueprint.AssetGuid?.ToString();
                            if (!string.IsNullOrEmpty(guid))
                                usedKeystoneAbilityGuids.Add(guid);
                        }
                    }
                    usedWarpRelay = true;
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (!preRelocateKeystoneDone)
                {
                    UnityEngine.Vector3? keystoneCheckPos = (familiarRelocate == null && situation.Familiar != null)
                        ? (UnityEngine.Vector3?)situation.Familiar.Position
                        : null;
                    var keystoneActions = PlanAllFamiliarKeystoneBuffs(situation, ref remainingAP, heroicActPlanned,
                        overrideCheckPosition: keystoneCheckPos);
                    if (keystoneActions.Count > 0)
                    {
                        if (heroicActPlanned && situation.FamiliarType == PetType.Raven)
                        {
                            foreach (var ka in keystoneActions)
                                ka.GroupTag = "OverseerHeroicWarp";
                        }

                        actions.AddRange(keystoneActions);
                        Log.Planning.Info($"[Overseer] Phase 3.4: {keystoneActions.Count} keystone abilities planned");

                        foreach (var action in keystoneActions)
                        {
                            if (action.Ability?.Blueprint != null)
                            {
                                string guid = action.Ability.Blueprint.AssetGuid?.ToString();
                                if (!string.IsNullOrEmpty(guid))
                                    usedKeystoneAbilityGuids.Add(guid);
                            }
                        }

                        usedWarpRelay = situation.FamiliarType == PetType.Raven;
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (usedWarpRelay)
                {
                    var cycle = PlanFamiliarCycle(situation, ref remainingAP, usedWarpRelay);
                    if (cycle != null)
                    {
                        actions.Add(cycle);
                        Log.Planning.Info($"[Overseer] Phase 3.5: Raven Cycle");
                    }
                }

                // ────────────────────────────────────────────────────────────
                //
                // ────────────────────────────────────────────────────────────
                bool deferDebuffTransition = isRavenBuffPhase && usedWarpRelay && situation.FamiliarType == PetType.Raven;
                if (deferDebuffTransition)
                {
                    Log.Planning.Info($"[Overseer] BUFF→DEBUFF transition DEFERRED — no aggressive relocate on a Warp Relay turn (Raven stays near allies)");
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (usedWarpRelay && situation.FamiliarType == PetType.Raven && !isRavenBuffPhase && !deferDebuffTransition)
                {
                    var aggressiveRelocate = PlanRavenAggressiveRelocate(situation, ref remainingAP, skipCoverageCheck: true);
                    if (aggressiveRelocate != null)
                    {
                        actions.Add(aggressiveRelocate);
                        didAggressiveRelocate = true;
                        Log.Planning.Info($"[Overseer] Phase 3.5.5: Raven aggressive relocate to enemy cluster (DEBUFF MODE)");
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.Raven)
                {
                    var hex = PlanFamiliarHex(situation, ref remainingAP);
                    if (hex != null)
                    {
                        actions.Add(hex);
                        Log.Planning.Info($"[Overseer] Phase 3.6: Raven Hex (DEBUFF MODE)");
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.Raven && heroicActPlanned)
                {
                    var purification = PlanFamiliarPurificationDischarge(situation, ref remainingAP);
                    if (purification != null)
                    {
                        purification.GroupTag = "OverseerHeroicWarp";
                        purification.FailurePolicy = GroupFailurePolicy.SkipRemainingInGroup;
                        actions.Add(purification);
                        Log.Planning.Info($"[Overseer] Phase 3.6.5: Purification Discharge (Overcharge active)");
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.Mastiff)
                {
                    bool mastiffApprehendActive = false;
                    string apprehendTargetId = TeamBlackboard.Instance.GetMastiffApprehendTarget(situation.Unit.UniqueId);
                    if (apprehendTargetId != null)
                    {
                        var existingTarget = CollectionHelper.FirstOrDefault(situation.Enemies,
                            e => e.IsConscious && e.UniqueId == apprehendTargetId);
                        mastiffApprehendActive = existingTarget != null;
                    }

                    if (mastiffApprehendActive)
                    {
                        Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff Apprehend active — all mastiff commands SKIPPED (AP saved for master)");
                    }
                    else
                    {
                        var mastiffFast = PlanFamiliarFast(situation, ref remainingAP);
                        if (mastiffFast != null)
                        {
                            actions.Add(mastiffFast);
                            Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff Fast (pre-Apprehend)");
                        }

                        var apprehend = PlanFamiliarApprehend(situation, ref remainingAP);
                        if (apprehend != null)
                        {
                            actions.Add(apprehend);
                            Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff Apprehend");
                        }
                        else
                        {
                            var jumpClaws = PlanFamiliarJumpClaws(situation, ref remainingAP);
                            if (jumpClaws != null)
                            {
                                actions.Add(jumpClaws);
                                Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff JumpClaws");
                            }
                            else
                            {
                                var claws = PlanFamiliarClaws(situation, ref remainingAP);
                                if (claws != null)
                                {
                                    actions.Add(claws);
                                    Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff Claws");
                                }
                                else
                                {
                                    var roam = PlanFamiliarRoam(situation, ref remainingAP);
                                    if (roam != null)
                                    {
                                        actions.Add(roam);
                                        Log.Planning.Info($"[Overseer] Phase 3.7: Mastiff Roam");
                                    }
                                }
                            }
                        }
                    }
                }

                // ────────────────────────────────────────────────────────────
                // 3.8: Eagle Abilities
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.Eagle)
                {
                    var obstruct = PlanFamiliarObstruct(situation, ref remainingAP);
                    if (obstruct != null)
                    {
                        actions.Add(obstruct);
                        Log.Planning.Info($"[Overseer] Phase 3.8: Eagle Obstruct");
                    }

                    var blindingDive = PlanFamiliarBlindingDive(situation, ref remainingAP);
                    if (blindingDive != null)
                    {
                        actions.Add(blindingDive);
                        Log.Planning.Info($"[Overseer] Phase 3.8: Eagle Blinding Dive");
                    }

                    var aerialRush = PlanFamiliarAerialRush(situation, ref remainingAP);
                    if (aerialRush != null)
                    {
                        actions.Add(aerialRush);
                        Log.Planning.Info($"[Overseer] Phase 3.8: Eagle Aerial Rush");
                    }

                    if (blindingDive == null && aerialRush == null)
                    {
                        var eagleClaws = PlanFamiliarClaws(situation, ref remainingAP);
                        if (eagleClaws != null)
                        {
                            actions.Add(eagleClaws);
                            Log.Planning.Info($"[Overseer] Phase 3.8: Eagle Claws (fallback)");
                        }
                    }

                    var screen = PlanFamiliarScreen(situation, ref remainingAP);
                    if (screen != null)
                    {
                        actions.Add(screen);
                        Log.Planning.Info($"[Overseer] Phase 3.8: Eagle Screen");
                    }
                }

                // ────────────────────────────────────────────────────────────
                // ────────────────────────────────────────────────────────────
                if (situation.FamiliarType == PetType.ServoskullSwarm)
                {
                    var vitalitySignal = PlanFamiliarVitalitySignal(situation, ref remainingAP);
                    if (vitalitySignal != null)
                    {
                        actions.Add(vitalitySignal);
                        Log.Planning.Info($"[Overseer] Phase 3.9: Vitality Signal");
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            var usedBuffGuids = new HashSet<string>();
            int positionalBuffCount = ExecutePositionalBuffPhase(actions, situation, ref remainingAP, usedBuffGuids);
            if (positionalBuffCount > 0)
                Log.Planning.Info($"[Overseer] Phase 4: {positionalBuffCount} Positional Buffs planned");

            // Stratagem
            var stratagemAction = PlanStratagem(situation, ref remainingAP);
            if (stratagemAction != null)
            {
                actions.Add(stratagemAction);
                Log.Planning.Info($"[Overseer] Phase 4: Stratagem");
            }

            // Marker
            if (situation.AvailableMarkers.Count > 0 && situation.BestTarget != null)
            {
                var markerAction = PlanMarker(situation, situation.BestTarget, ref remainingAP);
                if (markerAction != null)
                {
                    actions.Add(markerAction);
                    Log.Planning.Info($"[Overseer] Phase 4: Marker");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            var keystoneOnlyGuids = new HashSet<string>(usedKeystoneAbilityGuids);
            var plannedTurnGrantTargets = new HashSet<string>();
            var plannedBuffTargetPairs = new HashSet<string>();
            var plannedAbilityUseCounts = new Dictionary<string, int>();
            int allyBuffCount = 0;
            // Held out of the AP itself, so a single expensive buff cannot eat into it either
            float buffReserve = budget.MasterMinAttackReserved + budget.TurnEndingReserved;
            remainingAP -= buffReserve;
            while (remainingAP > 1f)
            {
                var allyBuffAction = PlanAllyBuff(situation, ref remainingAP, keystoneOnlyGuids, plannedTurnGrantTargets, plannedBuffTargetPairs, plannedAbilityUseCounts);
                if (allyBuffAction == null) break;

                string buffGuid = allyBuffAction.Ability?.Blueprint?.AssetGuid?.ToString();
                var buffTarget = allyBuffAction.Target?.Entity as BaseUnitEntity;
                string targetId = buffTarget?.UniqueId ?? buffTarget?.CharacterName ?? "unknown";
                if (!string.IsNullOrEmpty(buffGuid))
                {
                    plannedBuffTargetPairs.Add($"{buffGuid}:{targetId}");
                    plannedAbilityUseCounts.TryGetValue(buffGuid, out int count);
                    plannedAbilityUseCounts[buffGuid] = count + 1;
                }

                actions.Add(allyBuffAction);
                allyBuffCount++;
                Log.Planning.Info($"[Overseer] Phase 4.5: Ally Buff #{allyBuffCount} - {allyBuffAction.Ability?.Name} -> {buffTarget?.CharacterName}");
            }
            remainingAP += buffReserve;

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (situation.FamiliarType == PetType.Raven && situation.HasFamiliar && remainingAP >= 1f && !isRavenBuffPhase)
            {
                if (!didAggressiveRelocate)
                {
                    var postBuffRelocate = PlanRavenAggressiveRelocate(situation, ref remainingAP, skipCoverageCheck: true);
                    if (postBuffRelocate != null)
                    {
                        actions.Add(postBuffRelocate);
                        Log.Planning.Info($"[Overseer] Phase 4.6: Raven relocate to enemy cluster (DEBUFF MODE, post-buff)");
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool didPlanGapCloserPhase49 = false;
            TacticalEvaluation tacticalEval = EvaluateTacticalOptions(situation);
            if (tacticalEval != null && tacticalEval.WasEvaluated)
            {
                bool shouldMoveBeforeAttack;
                bool shouldDeferRetreat;
                var tacticalMoveAction = ApplyTacticalStrategy(tacticalEval, situation,
                    out shouldMoveBeforeAttack, out shouldDeferRetreat);

                if (tacticalMoveAction != null)
                {
                    if (tacticalEval.ChosenStrategy == TacticalStrategy.MoveToAttack)
                    {
                        PlannedAction gcPreMove;
                        var gcAction = EvaluateGapCloserAsAttack(
                            situation, ref remainingAP, ref remainingMP, out gcPreMove);

                        if (gcAction != null)
                        {
                            if (gcPreMove != null) actions.Add(gcPreMove);
                            actions.Add(gcAction);
                            didPlanGapCloserPhase49 = true;
                            Log.Planning.Info($"[Overseer] Phase 4.9: GapCloser replaces MoveToAttack{(gcPreMove != null ? " (walk+jump)" : "")}");
                            var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                            if (landingPos.HasValue)
                                RecalculateHittableFromDestination(situation, landingPos.Value);
                        }
                        else
                        {
                            actions.Add(tacticalMoveAction);
                            Log.Planning.Info($"[Overseer] Phase 4.9: Tactical pre-attack move");
                        }
                    }
                    else
                    {
                        actions.Add(tacticalMoveAction);
                        Log.Planning.Info($"[Overseer] Phase 4.9: Tactical pre-attack move");
                    }
                }
                else if (!situation.HasHittableEnemies)
                {
                    PlannedAction gcPreMove;
                    var gcAction = EvaluateGapCloserAsAttack(
                        situation, ref remainingAP, ref remainingMP, out gcPreMove);

                    if (gcAction != null)
                    {
                        if (gcPreMove != null) actions.Add(gcPreMove);
                        actions.Add(gcAction);
                        didPlanGapCloserPhase49 = true;
                        Log.Planning.Info($"[Overseer] Phase 4.9: GapCloser as last resort{(gcPreMove != null ? " (walk+jump)" : "")}");
                        var landingPos = gcAction.MoveDestination ?? gcAction.Target?.Point;
                        if (landingPos.HasValue)
                            RecalculateHittableFromDestination(situation, landingPos.Value);
                    }
                }
            }

            bool hasMoveInPlanOverseer = CollectionHelper.Any(actions, a => a.Type == ActionType.Move);
            if (!hasMoveInPlanOverseer)
            {
                var clearMPRetreat = PlanPreemptiveRetreatForClearMPAbility(situation, remainingAP, ref remainingMP);
                if (clearMPRetreat != null)
                {
                    actions.Add(clearMPRetreat);
                    Log.Planning.Info("[Overseer] Phase 4.95: Preemptive retreat before ClearMP ability");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (situation.HasHittableEnemies && remainingAP >= 2f && !situation.HasBuffedThisTurn)
            {
                float attackReservedAP = situation.PrimaryAttack != null
                    ? CombatAPI.GetAbilityAPCost(situation.PrimaryAttack)
                    : 1f;
                var masterBuff = PlanAttackBuffWithReservation(situation, ref remainingAP, attackReservedAP);
                if (masterBuff != null)
                {
                    actions.Add(masterBuff);
                    Log.Planning.Info($"[Overseer] Phase 4.955: Master PreAttackBuff: {masterBuff.Ability?.Name}");
                }
            }

            PlanFreeAttackBuffs(actions, situation);

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool didPlanAoE = false;
            var plannedTargetIds = new HashSet<string>();
            var plannedAbilityGuids = new HashSet<string>(usedKeystoneAbilityGuids);

            if (!situation.PrefersRanged && remainingAP >= 1f)
            {
                var meleeAoE = PlanMeleeAoE(situation, ref remainingAP);
                if (meleeAoE != null)
                {
                    actions.Add(meleeAoE);
                    didPlanAoE = true;
                    ExcludePlannedAbilityGuid(meleeAoE, situation, plannedAbilityGuids);
                    Log.Planning.Info($"[Overseer] Phase 4.96: Melee AoE planned");
                }
            }

            int minEnemiesForAoE = ClusterDetector.MIN_CLUSTER_SIZE;
            bool strategyRecommendsAoE = strategy?.ShouldPrioritizeAoE == true;
            if (!didPlanAoE && remainingAP >= 1f && situation.HasAoEAttacks &&
                (strategyRecommendsAoE || situation.Enemies.Count >= minEnemiesForAoE))
            {
                UnityEngine.Vector3? effPos = (tacticalEval != null && tacticalEval.ShouldMoveFirst && tacticalEval.MoveDestination.HasValue)
                    ? tacticalEval.MoveDestination
                    : (UnityEngine.Vector3?)null;

                var aoE = PlanAoEAttack(situation, ref remainingAP, effPos);
                if (aoE != null)
                {
                    actions.Add(aoE);
                    didPlanAoE = true;
                    ExcludePlannedAbilityGuid(aoE, situation, plannedAbilityGuids);
                    Log.Planning.Info($"[Overseer] Phase 4.97: Point-target AoE planned{(effPos.HasValue ? " (from destination)" : "")}");
                }
                if (!didPlanAoE)
                {
                    var unitAoE = PlanUnitTargetedAoE(situation, ref remainingAP, effPos);
                    if (unitAoE != null)
                    {
                        actions.Add(unitAoE);
                        didPlanAoE = true;
                        ExcludePlannedAbilityGuid(unitAoE, situation, plannedAbilityGuids);
                        Log.Planning.Info($"[Overseer] Phase 4.97b: Unit-targeted AoE planned{(effPos.HasValue ? " (from destination)" : "")}");
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // Phase 5: Master Attack (SECONDARY)
            // ══════════════════════════════════════════════════════════════
            bool didPlanAttack = didPlanAoE || didPlanGapCloserPhase49;
            var attackContext = new AttackPhaseContext();
            if (CollectionHelper.Any(actions, a => a.Type == ActionType.Move))
                attackContext.HasPendingMove = true;
            int attacksPlanned = 0;

            while (budget.CanAfford(0, remainingAP) && situation.HasHittableEnemies && attacksPlanned < MAX_ATTACKS_PER_PLAN)
            {
                var attackAction = PlanAttack(situation, ref remainingAP, attackContext,
                    excludeTargetIds: plannedTargetIds,
                    excludeAbilityGuids: plannedAbilityGuids);

                if (attackAction == null) break;

                actions.Add(attackAction);
                didPlanAttack = true;
                attacksPlanned++;

                if (attackAction.Ability != null)
                {
                    remainingMP -= CombatAPI.GetAbilityMPCost(attackAction.Ability);
                    if (remainingMP < 0) remainingMP = 0;
                }

                var pushRecovery = TryPlanPushRecoveryGapCloser(situation, attackAction, ref remainingAP, ref remainingMP, budget);
                if (pushRecovery != null)
                    actions.Add(pushRecovery);

                var targetEntity = attackAction.Target?.Entity as BaseUnitEntity;
                if (targetEntity != null && situation.HittableEnemies.Count > 1)
                    plannedTargetIds.Add(targetEntity.UniqueId);

                if (attackAction.Ability != null && situation.HittableEnemies.Count > 1)
                {
                    var guid = attackAction.Ability.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid))
                        plannedAbilityGuids.Add(guid);
                }
            }


            if (didPlanAttack)
            {
                Log.Planning.Info($"[Overseer] Phase 5: {attacksPlanned} attacks planned");
            }

            HandleHittableMismatch(situation, didPlanAttack, attackContext);

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (!didPlanAttack && !situation.PrefersRanged && situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
            {
                Log.Planning.Info($"[Overseer] Phase 5.6: Trying GapCloser fallback");
                PlannedAction gcPreMove;
                var gc = PlanGapCloser(situation, situation.NearestEnemy,
                    ref remainingAP, ref remainingMP, out gcPreMove);
                if (gc != null)
                {
                    if (gcPreMove != null) actions.Add(gcPreMove);
                    actions.Add(gc);
                    didPlanAttack = true;
                    Log.Planning.Info($"[Overseer] Phase 5.6: GapCloser fallback success" +
                        (gcPreMove != null ? " (walk+jump)" : ""));
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (remainingAP >= 1f)
            {
                var selfAoE = PlanSelfTargetedAoE(situation, ref remainingAP);
                if (selfAoE != null)
                {
                    actions.Add(selfAoE);
                    didPlanAttack = true;
                    Log.Planning.Info($"[Overseer] Phase 5.7: Self-AoE finisher");
                }
            }

            PlanZeroAPAttacks(actions, situation, plannedAbilityGuids);

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (situation.HasPerformedFirstAction || didPlanAttack)
            {
                var postAction = PlanPostAction(situation, ref remainingAP, didPlanAttack);
                if (postAction != null)
                {
                    actions.Add(postAction);

                    float expectedMP = AbilityDatabase.GetExpectedMPRecovery(postAction.Ability);
                    if (expectedMP > 0)
                    {
                        remainingMP += expectedMP;
                        Log.Planning.Info($"[Overseer] Phase 6: {postAction.Ability.Name} will restore ~{expectedMP:F0} MP");
                    }
                }
            }

            var oppHealActions = PlanOpportunisticAllyHeal(situation, ref remainingAP, remainingMP);
            if (oppHealActions != null)
            {
                actions.AddRange(oppHealActions);
                remainingMP = 0;
                Log.Planning.Info($"[Overseer] Phase 6.5: Opportunistic ally heal");
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool hasMoveInPlan = actions.Any(a => a.Type == ActionType.Move ||
                (a.Type == ActionType.Attack && a.Ability != null && AbilityDatabase.IsGapCloser(a.Ability)));

            bool shouldRetreat = ShouldRetreat(situation);

            if (!hasMoveInPlan && shouldRetreat && remainingMP > 0)
            {
                var retreatAction = PlanOverseerRetreat(situation, remainingMP);
                if (retreatAction != null)
                {
                    actions.Add(retreatAction);
                    hasMoveInPlan = true;
                    Log.Planning.Info($"[Overseer] Phase 7: Retreat within familiar ability range");
                }
            }

            if (!didPlanAttack && situation.NeedsReposition && situation.MPBuffAbility != null)
            {
                var mpBuff = PlanMPBuffBeforeMove(situation, ref remainingAP, ref remainingMP);
                if (mpBuff != null)
                    actions.Add(mpBuff);
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool canMove = situation.CanMove || remainingMP > 0;
            bool noAttackNoApproach = situation.PrefersRanged && situation.AvailableAttacks.Count == 0;
            bool needsMovement = (situation.NeedsReposition || (!didPlanAttack && situation.HasLivingEnemies)) && !noAttackNoApproach;

            bool prefersApproach = situation.RangePreference == RangePreference.PreferMelee;
            bool needsApproach = prefersApproach && situation.HasLivingEnemies && !situation.HasMeleeHittableEnemies;

            // Moving to an attack position with no AP left cannot lead to an attack; replans would just shuffle the unit
            bool canAttackAfterMove = remainingAP > 0 || CombatAPI.GetZeroAPAttacks(situation.Unit).Count > 0;
            if (!canAttackAfterMove && (needsMovement || needsApproach) && !hasMoveInPlan)
                Log.Planning.Info($"[Overseer] Phase 8: Skipping move - no AP left to attack afterwards");

            if (!hasMoveInPlan && (needsMovement || needsApproach) && canMove && remainingMP > 0 && canAttackAfterMove)
            {
                PlannedAction moveAction;
                if (needsApproach)
                {
                    moveAction = PlanMoveToEnemy(situation);
                    if (moveAction != null)
                    {
                        Log.Planning.Info($"[Overseer] Phase 8: Approach enemy (PreferMelee)");
                    }
                }
                else
                {
                    moveAction = PlanOverseerMovement(situation, remainingMP, !didPlanAttack && attackContext.ShouldForceMove);
                    if (moveAction != null)
                    {
                        Log.Planning.Info($"[Overseer] Phase 8: Movement (within familiar range)");
                    }
                }

                if (moveAction != null)
                {
                    actions.Add(moveAction);

                    if (needsApproach && remainingAP > 0 && situation.NearestEnemy != null
                        && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, situation.Unit))
                    {
                        UnityEngine.Vector3? moveDestination = moveAction.MoveDestination ?? moveAction.Target?.Point;
                        var postMoveAttack = PlanPostMoveAttack(situation, situation.NearestEnemy, ref remainingAP, moveDestination);
                        if (postMoveAttack != null)
                        {
                            actions.Add(postMoveAttack);
                            didPlanAttack = true;
                            Log.Planning.Info($"[Overseer] Phase 8: Post-move attack after approach");
                        }
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            bool hasMoveAfterPhase8 = actions.Any(a => a.Type == ActionType.Move ||
                (a.Type == ActionType.Attack && a.Ability != null && AbilityDatabase.IsGapCloser(a.Ability)));

            if (!hasMoveAfterPhase8 && remainingMP > 0 && situation.CanMove && situation.PrefersRanged)
            {
                bool needsSafeRetreat = false;
                string retreatReason = "";

                if (situation.NearestEnemy != null && situation.NearestEnemyDistanceTiles < situation.MinSafeDistance * 1.2f)
                {
                    needsSafeRetreat = true;
                    retreatReason = $"enemy too close ({situation.NearestEnemyDistanceTiles:F1}t)";
                }

                if (situation.AvgAllyDistanceToNearestEnemy > 0f)
                {
                    float forwardOffset = situation.GetForwardOffsetFromAllies(situation.Unit.Position);
                    if (forwardOffset > 3f)
                    {
                        needsSafeRetreat = true;
                        retreatReason = $"ahead of party ({forwardOffset:F1}m forward)";
                    }
                }

                if (needsSafeRetreat)
                {
                    var safeRetreatAction = PlanOverseerRetreat(situation, remainingMP);
                    if (safeRetreatAction != null)
                    {
                        actions.Add(safeRetreatAction);
                        hasMoveAfterPhase8 = true;
                        Log.Planning.Info($"[Overseer] Phase 8.5: Safe retreat: {retreatReason}");
                    }
                }
            }

            if (!hasMoveAfterPhase8 && noAttackNoApproach && remainingMP > 0 && situation.HasLivingEnemies)
            {
                var tacticalRepos = PlanTacticalReposition(situation, remainingMP);
                if (tacticalRepos != null)
                {
                    actions.Add(tacticalRepos);
                    hasMoveAfterPhase8 = true;
                    Log.Planning.Info($"[Overseer] Phase 8.7: Tactical reposition (all attacks on cooldown, MP={remainingMP:F1})");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // Phase 9: Final AP Utilization
            // ══════════════════════════════════════════════════════════════
            if (remainingAP >= 1f)
            {
                var finalAction = PlanFinalAPUtilization(situation, ref remainingAP);
                if (finalAction != null)
                {
                    actions.Add(finalAction);
                    Log.Planning.Info($"[Overseer] Phase 9: Final AP utilization");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            if (situation.FamiliarType == PetType.Mastiff && remainingAP >= 1f && !HasPlannedApprehend(actions))
            {
                var protect = PlanFamiliarProtect(situation, ref remainingAP);
                if (protect != null)
                {
                    actions.Add(protect);
                    Log.Planning.Info($"[Overseer] Phase 9.5: Mastiff Protect (end-of-turn)");
                }
            }

            int removedAttacks = ValidateAndRemoveUnreachableAttacks(actions, situation, ref didPlanAttack, ref remainingAP);

            if (removedAttacks > 0 && !didPlanAttack)
            {
                bool hasRecoveryMove = actions.Any(a => a.Type == ActionType.Move);
                if (!hasRecoveryMove && situation.HasLivingEnemies && remainingMP > 0)
                {
                    Log.Planning.Info($"[Overseer] ★ Post-validation recovery: attempting movement (AP={remainingAP:F1}, MP={remainingMP:F1})");
                    var recoveryCtx = new AttackPhaseContext { RangeWasIssue = true };
                    var recoveryMove = PlanOverseerMovement(situation, remainingMP, true);
                    if (recoveryMove != null)
                    {
                        actions.Add(recoveryMove);
                        Log.Planning.Info($"[Overseer] ★ Post-validation recovery: movement planned");
                    }
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════
            var turnEndAction = PlanTurnEndingAbility(situation, ref remainingAP, actions);
            if (turnEndAction != null)
            {
                actions.Add(turnEndAction);
            }

            if (actions.Count == 0)
            {
                actions.Add(PlannedAction.EndTurn("Overseer maintaining position"));
            }

            var priority = DeterminePriority(actions, situation);
            var reasoning = $"Overseer: {DetermineReasoning(actions, situation)}";

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] Plan complete: {actions.Count} actions, AP={remainingAP:F1}, MP={remainingMP:F1}");

            return CreatePlanWithSnapshot(actions, priority, reasoning, situation);
        }

        #region Overseer-Specific Methods

        private PlannedAction PlanOverseerRetreat(Situation situation, float remainingMP)
        {
            if (!situation.HasFamiliar || situation.Familiar == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerRetreat: No familiar — delegating to standard retreat");
                return PlanRetreat(situation);
            }

            float maxFamiliarRange = FamiliarAPI.GetMaxFamiliarAbilityRange(situation.Unit);
            float currentDistToFamiliar = Vector3.Distance(situation.Unit.Position, situation.FamiliarPosition);
            Vector3 currentPos = situation.Unit.Position;
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerRetreat: maxFamiliarRange={maxFamiliarRange:F1}m, currentDist={currentDistToFamiliar:F1}m");

            var tiles = MovementAPI.FindAllReachableTilesSync(situation.Unit, remainingMP);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerRetreat: No reachable tiles, using standard retreat");
                return PlanRetreat(situation);
            }

            Vector3? bestPos = null;
            float bestScore = float.MinValue;

            float currentNearestEnemyDist = situation.NearestEnemyDistance;

            bool avoidHazardZones = !situation.NeedsAoEEvacuation;

            Vector3? closestToFamiliarPos = null;
            float closestToFamiliarDist = float.MaxValue;

            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                if (!cell.IsCanStand) continue;

                var node = kvp.Key as CustomGridNodeBase;
                if (node == null) continue;

                var pos = node.Vector3Position;

                float distToFamiliar = Vector3.Distance(pos, situation.FamiliarPosition);

                if (distToFamiliar < closestToFamiliarDist)
                {
                    closestToFamiliarDist = distToFamiliar;
                    closestToFamiliarPos = pos;
                }

                if (distToFamiliar > maxFamiliarRange)
                {
                    continue;
                }

                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, situation.Unit))
                    continue;

                float score = 0f;

                try
                {
                    var coverType = LosCalculations.GetCoverType(pos);
                    switch (coverType)
                    {
                        case LosCalculations.CoverType.Full:
                            score += 35f;
                            break;
                        case LosCalculations.CoverType.Half:
                            score += 18f;
                            break;
                        case LosCalculations.CoverType.Invisible:
                            score += 40f;
                            break;
                    }
                }
                catch { }

                float totalThreat = 0f;
                float nearestEnemyDist = float.MaxValue;
                foreach (var enemy in situation.Enemies)
                {
                    float distToEnemy = Vector3.Distance(pos, enemy.Position);
                    if (distToEnemy < nearestEnemyDist)
                        nearestEnemyDist = distToEnemy;

                    if (distToEnemy < 10f)
                        totalThreat += (10f - distToEnemy) * 2f;
                    else if (distToEnemy < 20f)
                        totalThreat += (20f - distToEnemy) * 0.5f;
                }
                score -= totalThreat;

                score += nearestEnemyDist * 1.5f;

                score -= distToFamiliar * 0.3f;

                score -= MovementAPI.GetAllyClusterPenalty(pos, situation.Unit);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = pos;
                }
            }

            if (bestPos.HasValue)
            {
                float newNearestEnemyDist = float.MaxValue;
                foreach (var enemy in situation.Enemies)
                {
                    float d = Vector3.Distance(bestPos.Value, enemy.Position);
                    if (d < newNearestEnemyDist) newNearestEnemyDist = d;
                }

                float distImprovement = newNearestEnemyDist - currentNearestEnemyDist;
                float distFromCurrent = Vector3.Distance(bestPos.Value, currentPos);

                if (distImprovement < 2f && distFromCurrent < 5f)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerRetreat: Not worth it (enemy dist improvement={distImprovement:F1}m, move dist={distFromCurrent:F1}m)");
                    return null;
                }

                Log.Planning.Info($"[Overseer] Retreat within {maxFamiliarRange:F0}m of familiar (enemy dist +{distImprovement:F1}m)");
                TeamBlackboard.Instance?.ReserveMovePosition(bestPos.Value);
                return PlannedAction.Move(bestPos.Value, $"Safe retreat (within {maxFamiliarRange:F0}m of familiar)");
            }

            if (closestToFamiliarPos.HasValue && closestToFamiliarDist < currentDistToFamiliar)
            {
                Log.Planning.Info($"[Overseer] Retreating toward familiar (current={currentDistToFamiliar:F1}m → {closestToFamiliarDist:F1}m)");
                TeamBlackboard.Instance?.ReserveMovePosition(closestToFamiliarPos.Value);
                return PlannedAction.Move(closestToFamiliarPos.Value, $"Retreat toward familiar ({closestToFamiliarDist:F1}m)");
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerRetreat: Cannot reach familiar, using standard retreat");
            return PlanRetreat(situation);
        }

        private PlannedAction PlanOverseerMovement(Situation situation, float remainingMP, bool needsAttackPosition)
        {
            float maxFamiliarRange = FamiliarAPI.GetMaxFamiliarAbilityRange(situation.Unit);
            float currentDistToFamiliar = Vector3.Distance(situation.Unit.Position, situation.FamiliarPosition);
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerMovement: maxFamiliarRange={maxFamiliarRange:F1}m, currentDist={currentDistToFamiliar:F1}m, needsAttackPosition={needsAttackPosition}");

            var tiles = MovementAPI.FindAllReachableTilesSync(situation.Unit, remainingMP);
            if (tiles == null || tiles.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerMovement: No reachable tiles");
                return null;
            }

            Vector3? bestPos = null;
            float bestScore = float.MinValue;
            Vector3 currentPos = situation.Unit.Position;

            float currentPosScore = CalculatePositionScore(currentPos, situation, maxFamiliarRange, needsAttackPosition);

            bool avoidHazardZonesMove = !situation.NeedsAoEEvacuation;

            Vector3? closestToFamiliarPos = null;
            float closestToFamiliarDist = float.MaxValue;

            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                if (!cell.IsCanStand) continue;

                var node = kvp.Key as CustomGridNodeBase;
                if (node == null) continue;

                var pos = node.Vector3Position;

                float distToFamiliar = Vector3.Distance(pos, situation.FamiliarPosition);

                if (distToFamiliar < closestToFamiliarDist)
                {
                    closestToFamiliarDist = distToFamiliar;
                    closestToFamiliarPos = pos;
                }

                if (distToFamiliar > maxFamiliarRange)
                {
                    continue;
                }

                if (avoidHazardZonesMove && CombatAPI.IsPositionInHazardZone(pos, situation.Unit))
                    continue;

                float score = 0f;

                try
                {
                    var coverType = LosCalculations.GetCoverType(pos);
                    switch (coverType)
                    {
                        case LosCalculations.CoverType.Full:
                            score += 25f;
                            break;
                        case LosCalculations.CoverType.Half:
                            score += 12f;
                            break;
                        case LosCalculations.CoverType.Invisible:
                            score += 30f;
                            break;
                    }
                }
                catch { }

                float totalThreat = 0f;
                float nearestEnemyDist = float.MaxValue;
                foreach (var enemy in situation.Enemies)
                {
                    float distToEnemy = Vector3.Distance(pos, enemy.Position);
                    if (distToEnemy < nearestEnemyDist)
                        nearestEnemyDist = distToEnemy;

                    if (distToEnemy < 10f)
                        totalThreat += (10f - distToEnemy) * 1.5f;
                    else if (distToEnemy < 20f)
                        totalThreat += (20f - distToEnemy) * 0.3f;
                }
                score -= totalThreat;

                if (needsAttackPosition && situation.BestTarget != null)
                {
                    float distToTarget = Vector3.Distance(pos, situation.BestTarget.Position);
                    if (distToTarget >= 10f && distToTarget <= 25f)
                        score += 20f;
                    else if (distToTarget < 10f)
                        score -= (10f - distToTarget) * 3f;
                    else
                        score += 5f;
                }

                score += (maxFamiliarRange - distToFamiliar) * 0.5f;

                float distFromCurrent = Vector3.Distance(pos, currentPos);
                if (distFromCurrent < 3f)
                {
                    score -= 20f;
                }

                score -= MovementAPI.GetAllyClusterPenalty(pos, situation.Unit);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = pos;
                }
            }

            const float MIN_SCORE_IMPROVEMENT = 15f;

            if (bestPos.HasValue)
            {
                float scoreImprovement = bestScore - currentPosScore;
                float distFromCurrent = Vector3.Distance(bestPos.Value, currentPos);

                if (distFromCurrent < 4f && scoreImprovement < MIN_SCORE_IMPROVEMENT)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerMovement: Not worth moving (dist={distFromCurrent:F1}m, improvement={scoreImprovement:F1})");
                    return null;
                }

                float finalDist = Vector3.Distance(bestPos.Value, situation.FamiliarPosition);
                Log.Planning.Info($"[Overseer] Movement within {maxFamiliarRange:F0}m of familiar (dist={finalDist:F1}m, improvement={scoreImprovement:F1})");
                TeamBlackboard.Instance?.ReserveMovePosition(bestPos.Value);
                return PlannedAction.Move(bestPos.Value, $"Attack position (within {maxFamiliarRange:F0}m of familiar)");
            }

            if (closestToFamiliarPos.HasValue && closestToFamiliarDist < currentDistToFamiliar)
            {
                Log.Planning.Info($"[Overseer] Moving toward familiar (current={currentDistToFamiliar:F1}m → {closestToFamiliarDist:F1}m)");
                TeamBlackboard.Instance?.ReserveMovePosition(closestToFamiliarPos.Value);
                return PlannedAction.Move(closestToFamiliarPos.Value, $"Move toward familiar ({closestToFamiliarDist:F1}m)");
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] PlanOverseerMovement: No valid position (familiar too far: {currentDistToFamiliar:F1}m)");
            return null;
        }

        private PlannedAction PlanRavenAggressiveRelocate(Situation situation, ref float remainingAP, bool skipCoverageCheck = false)
        {
            //   v3.111.8 sprinkle(Phase 3.5.5, Phase 4.6) push-down.
            if (situation.IsExtraTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: skip (extra turn, AP={situation.CurrentAP:F1}, MP={situation.CurrentMP:F1})");
                return null;
            }

            var relocate = situation.FamiliarAbilities?
                .FirstOrDefault(a => FamiliarAbilities.IsRelocateAbility(a));

            if (relocate == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: No relocate ability");
                return null;
            }

            float apCost = CombatAPI.GetAbilityAPCost(relocate);
            if (remainingAP < apCost)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Not enough AP ({remainingAP:F1} < {apCost:F1})");
                return null;
            }

            var raven = FamiliarAPI.GetFamiliar(situation.Unit);
            if (raven == null) return null;

            int supportRangeTiles = FamiliarAPI.GetRavenSupportRange(raven);
            float MAX_RAVEN_RELOCATE_METERS = CombatAPI.TilesToMeters(supportRangeTiles);

            float maxKeystoneBuffRangeTiles = 12f;
            if (situation.AvailableBuffs != null && situation.FamiliarType.HasValue)
            {
                var keystoneBuffs = FamiliarAbilities.FilterAbilitiesForFamiliarSpread(
                    situation.AvailableBuffs, situation.FamiliarType.Value);
                foreach (var kb in keystoneBuffs)
                {
                    int rangeTiles = CombatAPI.GetAbilityRangeInTiles(kb);
                    if (rangeTiles > maxKeystoneBuffRangeTiles) maxKeystoneBuffRangeTiles = rangeTiles;
                }
            }
            float masterBuffRangeConstraintTiles = maxKeystoneBuffRangeTiles + 3f;
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Master keystone buff max range={maxKeystoneBuffRangeTiles}t, constraint={masterBuffRangeConstraintTiles}t");

            var validAllies = situation.Allies?
                .Where(a => a != null && a.IsConscious && !FamiliarAPI.IsFamiliar(a))
                .ToList() ?? new List<BaseUnitEntity>();

            if (!skipCoverageCheck)
            {
                int alliesInRavenRange = FamiliarAPI.CountAlliesInRadius(
                    raven.Position, situation.FamiliarEffectRadius, validAllies);

                float buffCoverage = validAllies.Count > 0 ? (float)alliesInRavenRange / validAllies.Count : 0f;

                if (buffCoverage < 0.5f || alliesInRavenRange < 2)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Buff coverage too low ({buffCoverage:P0}, {alliesInRavenRange} allies)");
                    return null;
                }
            }
            else
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Coverage check skipped (post-buff phase)");
            }

            var validEnemies = situation.Enemies?
                .Where(e => e != null && e.IsConscious)
                .ToList() ?? new List<BaseUnitEntity>();

            if (validEnemies.Count < 1)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: No conscious enemies");
                return null;
            }

            Vector3 enemyCenter = Vector3.zero;
            foreach (var enemy in validEnemies)
                enemyCenter += enemy.Position;
            enemyCenter /= validEnemies.Count;

            float distToEnemyCluster = Vector3.Distance(raven.Position, enemyCenter);
            if (distToEnemyCluster < 5f)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Already near enemy cluster ({distToEnemyCluster:F1}m)");
                return null;
            }

            if (distToEnemyCluster > MAX_RAVEN_RELOCATE_METERS)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Enemy cluster beyond support range ({distToEnemyCluster:F1}m > {MAX_RAVEN_RELOCATE_METERS:F1}m) - will find closest reachable position");
            }

            float maxRange = CombatAPI.TilesToMeters(CombatAPI.GetAbilityRangeInTiles(relocate));
            Vector3 ravenPos = raven.Position;

            Vector3? bestPos = null;
            float bestScore = float.MinValue;
            int bestEnemies = 0;

            float TILE_SIZE = CombatAPI.GridCellSize;
            int searchRadius = Math.Min((int)(maxRange / TILE_SIZE), 15);
            Vector3 unitPos = situation.Unit.Position;
            BaseUnitEntity familiar = raven;

            foreach (var node in FamiliarPositioner.GetValidNodesAround(familiar, enemyCenter, searchRadius))
            {
                Vector3 pos = node.Vector3Position;

                float distFromMaster = Vector3.Distance(unitPos, pos);
                if (distFromMaster > maxRange)
                    continue;

                float distFromMasterTilesHardCheck = CombatAPI.MetersToTiles(distFromMaster);
                if (distFromMasterTilesHardCheck > masterBuffRangeConstraintTiles)
                    continue;

                float distFromRaven = Vector3.Distance(ravenPos, pos);
                if (distFromRaven > MAX_RAVEN_RELOCATE_METERS)
                    continue;

                float effectRadius = situation.FamiliarEffectRadius;
                int enemiesInRange = FamiliarAPI.CountEnemiesInRadius(
                    pos, effectRadius, validEnemies);
                int alliesInRange = FamiliarAPI.CountAlliesInRadius(
                    pos, effectRadius, validAllies);

                float score = enemiesInRange * 30f + alliesInRange * 5f;
                if (enemiesInRange >= 2) score += 40f;

                float distFromMasterTiles = CombatAPI.MetersToTiles(Vector3.Distance(pos, unitPos));
                score -= distFromMasterTiles * 1.5f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = pos;
                    bestEnemies = enemiesInRange;
                }
            }

            if (!bestPos.HasValue || bestEnemies < 1)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: No good position found (bestEnemies={bestEnemies})");
                return null;
            }

            string reason;
            if (CombatAPI.CanUseAbilityOnPoint(relocate, bestPos.Value, out reason))
            {
                remainingAP -= apCost;
                float finalDist = Vector3.Distance(ravenPos, bestPos.Value);
                Log.Planning.Info($"[Overseer] ★ Raven aggressive relocate to enemy cluster ({bestEnemies} enemies, dist={finalDist:F1}m from Raven)");
                return PlannedAction.PositionalBuff(
                    relocate,
                    bestPos.Value,
                    $"Raven to enemy cluster ({bestEnemies} enemies)",
                    apCost);
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[Overseer] RavenAggressiveRelocate: Best position blocked ({reason})");
            return null;
        }

        private float CalculatePositionScore(Vector3 pos, Situation situation, float maxFamiliarRange, bool needsAttackPosition)
        {
            float score = 0f;

            try
            {
                var coverType = LosCalculations.GetCoverType(pos);
                switch (coverType)
                {
                    case LosCalculations.CoverType.Full:
                        score += 25f;
                        break;
                    case LosCalculations.CoverType.Half:
                        score += 12f;
                        break;
                    case LosCalculations.CoverType.Invisible:
                        score += 30f;
                        break;
                }
            }
            catch { }

            float nearestEnemyDist = float.MaxValue;
            foreach (var enemy in situation.Enemies)
            {
                float distToEnemy = Vector3.Distance(pos, enemy.Position);
                if (distToEnemy < nearestEnemyDist)
                    nearestEnemyDist = distToEnemy;

                if (distToEnemy < 10f)
                    score -= (10f - distToEnemy) * 1.5f;
                else if (distToEnemy < 20f)
                    score -= (20f - distToEnemy) * 0.3f;
            }

            if (needsAttackPosition && situation.BestTarget != null)
            {
                float distToTarget = Vector3.Distance(pos, situation.BestTarget.Position);
                if (distToTarget >= 10f && distToTarget <= 25f)
                    score += 20f;
                else if (distToTarget < 10f)
                    score -= (10f - distToTarget) * 3f;
                else
                    score += 5f;
            }

            float distToFamiliar = Vector3.Distance(pos, situation.FamiliarPosition);
            if (distToFamiliar <= maxFamiliarRange)
                score += (maxFamiliarRange - distToFamiliar) * 0.5f;
            else
                score -= 50f;

            score -= MovementAPI.GetAllyClusterPenalty(pos, situation.Unit);

            return score;
        }

        #endregion
    }
}
