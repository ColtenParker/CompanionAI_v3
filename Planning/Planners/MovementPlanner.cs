using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.Utility;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Planning.LLM;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    public static class MovementPlanner
    {
        public static PlannedAction PlanMoveOrGapCloser(Situation situation, ref float remainingAP, string roleName, bool forceMove = false, bool bypassCanMoveCheck = false, float predictedMP = 0f, AttackPhaseContext attackContext = null)
        {
            MoveDecisionTracker.Reset();

            if (!forceMove && situation.HasHittableEnemies)
            {
                bool isRangedInDanger = situation.PrefersRanged && situation.IsInDanger;
                bool llmBypass = ShouldBypassHittableGate(situation);
                bool heuristicBypass = !llmBypass && ShouldBypassForHighValueNonHittable(situation, roleName);
                if (!isRangedInDanger && !llmBypass && !heuristicBypass)
                {
                    MoveDecisionTracker.Set(MoveDecisionReason.NoMoveNeeded_Hittable);
                    return null;
                }
                if (llmBypass)
                    Log.Planning.Info($"[{roleName}] LLM PriorityTarget is non-hittable — bypassing hittable gate for approach");
                else if (heuristicBypass)
                    Log.Planning.Info($"[{roleName}] Heuristic: high-value non-hittable enemy exists — bypassing hittable gate");
                else if (Main.IsDebugEnabled)
                    Log.Planning.Debug($"[{roleName}] Ranged in danger - allowing movement despite hittable enemies");
            }
            if (!situation.HasLivingEnemies) { MoveDecisionTracker.Set(MoveDecisionReason.NoLivingEnemies); return null; }
            if (situation.NearestEnemy == null) { MoveDecisionTracker.Set(MoveDecisionReason.NoNearestEnemy); return null; }

            if (!forceMove && attackContext?.AllAbilitiesFiltered == true)
            {
                bool needsRetreat = situation.PrefersRanged && situation.IsInDanger;
                if (!needsRetreat)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveOrGapCloser: All abilities filtered and not in danger — skip movement");
                    MoveDecisionTracker.Set(MoveDecisionReason.AllAbilitiesFiltered, "all attacks filtered, not in danger");
                    return null;
                }
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveOrGapCloser: All abilities filtered but ranged in danger — allowing retreat movement");
            }

            var tacticalTarget = GetTacticalMoveTarget(situation);
            float tacticalTargetDistance = tacticalTarget != null
                ? CombatCache.GetDistance(situation.Unit, tacticalTarget)
                : situation.NearestEnemyDistance;

            Log.Planning.Info($"[{roleName}] TacticalTarget={tacticalTarget?.CharacterName ?? "null"}, Distance={tacticalTargetDistance:F1}m");

            if (!situation.PrefersRanged && tacticalTargetDistance > 3f)
            {
                float effectiveMP = Math.Max(situation.CurrentMP, predictedMP);
                var gapCloserAction = PlanGapCloser(situation, tacticalTarget, ref remainingAP, ref effectiveMP, roleName);
                if (gapCloserAction != null)
                {
                    Log.Planning.Info($"[{roleName}] GapCloser instead of move: {gapCloserAction.Ability?.Name}");
                    return gapCloserAction;
                }
            }

            return PlanMoveToEnemy(situation, roleName, bypassCanMoveCheck, predictedMP, tacticalTarget, attackContext);
        }

        private static bool ShouldBypassHittableGate(Situation situation)
        {
            if (situation?.Enemies == null) return false;
            var weights = TargetScorer.GetActiveScorerWeights();
            if (weights == null) return false;
            if (weights.PriorityTarget < 0 || weights.PriorityTarget >= situation.Enemies.Count) return false;

            var priorityEnemy = situation.Enemies[weights.PriorityTarget];
            if (priorityEnemy == null) return false;

            bool isPriorityHittable = situation.HittableEnemies != null
                && situation.HittableEnemies.Contains(priorityEnemy);
            return !isPriorityHittable;
        }

        private static bool ShouldBypassForHighValueNonHittable(Situation situation, string roleName)
        {
            if (situation?.Enemies == null || situation.HittableEnemies == null) return false;
            if (situation.HittableEnemies.Count == 0) return false;
            if (situation.Enemies.Count == situation.HittableEnemies.Count) return false;

            if (situation.BestNonHittableEnemy == null) return false;
            if (situation.BestHittableScore == float.MinValue) return false;

            bool bypass = situation.BestNonHittableScore > situation.BestHittableScore * SC.NonHittableBypassRatio;
            if (bypass && Main.IsDebugEnabled)
            {
                Log.Planning.Debug($"[{roleName}] HeuristicBypass: non-hittable {situation.BestNonHittableEnemy.CharacterName} " +
                              $"score={situation.BestNonHittableScore:F1} > best-hittable={situation.BestHittableScore:F1} × {SC.NonHittableBypassRatio:F2}");
            }
            return bypass;
        }

        private static BaseUnitEntity GetTacticalMoveTarget(Situation situation)
        {
            var sharedTarget = TeamBlackboard.Instance?.SharedTarget;
            if (sharedTarget != null && !sharedTarget.LifeState.IsDead && situation.Enemies.Contains(sharedTarget))
            {
                if (CombatAPI.IsTargetOffLimits(sharedTarget, situation.Unit))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] SharedTarget {sharedTarget.CharacterName} is off limits (damage-immune or held back), skipping");
                }
                else
                {
                    Log.Planning.Info($"[MovementPlanner] ★ Using SharedTarget: {sharedTarget.CharacterName}");
                    return sharedTarget;
                }
            }

            if (situation.BestTarget != null && !situation.BestTarget.LifeState.IsDead)
            {
                if (CombatAPI.IsTargetOffLimits(situation.BestTarget, situation.Unit))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] BestTarget {situation.BestTarget.CharacterName} is off limits (damage-immune or held back), skipping");
                }
                else
                {
                    Log.Planning.Info($"[MovementPlanner] Using BestTarget: {situation.BestTarget.CharacterName}");
                    return situation.BestTarget;
                }
            }

            var nearest = SituationAnalyzer.NearestAllowedEnemy(situation, situation.Unit);
            if (nearest == null && Main.IsDebugEnabled)
                Log.Planning.Debug($"[MovementPlanner] every enemy is off limits (damage-immune or held back), returning null");
            return nearest;
        }

        private static int CountHittableFromPosition(Situation situation, UnityEngine.Vector3 position)
        {
            var node = position.GetNearestNodeXZ() as CustomGridNodeBase;
            if (node == null || situation?.Enemies == null || situation.AvailableAttacks == null) return 0;
            int count = 0;
            for (int i = 0; i < situation.Enemies.Count; i++)
            {
                var en = situation.Enemies[i];
                if (en == null || en.LifeState.IsDead || CombatAPI.IsTargetOffLimits(en, situation.Unit)) continue;
                for (int j = 0; j < situation.AvailableAttacks.Count; j++)
                    if (CombatAPI.CanTargetFromPosition(situation.AvailableAttacks[j], node, en, out _)) { count++; break; }
            }
            return count;
        }

        private static PlannedAction MarkChainLeap(PlannedAction action, Situation situation)
        {
            if (action?.Target != null && action.Target.IsPoint && LandingDamage.IsLandingDamageAbility(action.Ability))
                action.IsChainLeap = LandingDamage.CountAdjacentEnemies(situation.Unit, action.Target.Point, situation) == 0;
            return action;
        }

        /// <summary>The dangerous melee boss this front-line holder is engaged with (in each other's reach), or null.</summary>
        private static BaseUnitEntity HeldBoss(BaseUnitEntity unit)
        {
            if (!Characters.CharacterLayer.HoldsFrontline(unit)) return null;
            foreach (var enemy in CombatAPI.GetThreateningEnemies(unit))
                if (MovementAPI.IsDangerousMeleeBoss(enemy)) return enemy;
            return null;
        }

        public static PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP, ref float remainingMP, string roleName, out PlannedAction preMoveAction)
        {
            preMoveAction = null;
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: target={target?.CharacterName}, AP={remainingAP:F1}, MP={remainingMP:F1}, attacks={situation.AvailableAttacks?.Count ?? 0}");

            var gapClosers = situation.AvailableAttacks
                .Where(a => AbilityDatabase.IsGapCloser(a))
                .Where(a => !BlueprintCache.IsMultiTarget(a))
                .Where(a => !FamiliarAbilities.IsMultiTargetFamiliarAbility(a))
                .ToList();

            if (gapClosers.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: No GapClosers in AvailableAttacks");
                return null;
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: Found {gapClosers.Count} GapClosers: {string.Join(", ", gapClosers.Select(g => g.Name))}");

            foreach (var gapCloser in gapClosers)
            {
                float cost = CombatAPI.GetAbilityAPCost(gapCloser);
                if (cost > remainingAP)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} skipped - AP cost {cost:F1} > remaining {remainingAP:F1}");
                    continue;
                }

                var info = AbilityDatabase.GetInfo(gapCloser);
                if (info?.HPThreshold > 0 && situation.HPPercent < info.HPThreshold)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} skipped - HP {situation.HPPercent:F0}% < threshold {info.HPThreshold}%");
                    continue;
                }

                bool isPointTarget = info != null && (info.Flags & AbilityFlags.PointTarget) != 0;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} isPointTarget={isPointTarget}");

                var targetsToTry = new List<BaseUnitEntity>();
                if (target != null && !CombatAPI.IsTargetOffLimits(target, situation.Unit)) targetsToTry.Add(target);
                targetsToTry.AddRange(situation.Enemies.Where(e => e != target && e != null && e.IsConscious && !CombatAPI.IsTargetOffLimits(e, situation.Unit)));

                // A front-line holder engaged with a dangerous melee boss stays on it: charging anyone else pulls it off
                // the boss, which then turns on the back line.
                var heldBoss = HeldBoss(situation.Unit);
                if (heldBoss != null)
                {
                    int before = targetsToTry.Count;
                    targetsToTry.RemoveAll(e => e != heldBoss);
                    if (targetsToTry.Count < before)
                        Log.Planning.Info($"[{roleName}] PlanGapCloser: {gapCloser.Name} kept on {heldBoss.CharacterName} - holding it, no charge at other enemies");
                }

                foreach (var candidateTarget in targetsToTry)
                {
                    float mpCost = CombatAPI.GetAbilityExpectedMPCost(gapCloser, candidateTarget);
                    if (remainingMP > 0 && mpCost > remainingMP && mpCost < float.MaxValue)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} skipped - MP cost {mpCost:F1} > remaining {remainingMP:F1}");
                        continue;
                    }

                    if (isPointTarget)
                    {
                        var landingPosition = FindGapCloserLandingPosition(situation.Unit, candidateTarget, gapCloser, situation);
                        if (landingPosition.HasValue)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: Landing position found at ({landingPosition.Value.x:F1},{landingPosition.Value.z:F1}) for {candidateTarget.CharacterName}");

                            if (!LandingDamage.IsLandingDamageAbility(gapCloser) &&
                                CountHittableFromPosition(situation, landingPosition.Value) == 0)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: landing ({landingPosition.Value.x:F1},{landingPosition.Value.z:F1}) hits no enemy (AoE invalid, game would fail) — skip");
                                continue;
                            }

                            var pointTarget = new TargetWrapper(landingPosition.Value);
                            string reason;
                            if (CombatAPI.CanUseAbilityOn(gapCloser, pointTarget, out reason))
                            {
                                remainingAP -= cost;
                                if (mpCost < float.MaxValue)
                                {
                                    remainingMP -= mpCost;
                                    if (remainingMP < 0) remainingMP = 0;
                                }
                                Log.Planning.Info($"[{roleName}] Position gap closer: {gapCloser.Name} -> near {candidateTarget.CharacterName} (AP:{cost:F1}, MP:{mpCost:F1})");
                                return MarkChainLeap(PlannedAction.PositionalAttack(gapCloser, landingPosition.Value, $"Jump to {candidateTarget.CharacterName}", cost), situation);
                            }
                            else
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} failed: {reason}");
                            }
                        }
                        else
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} - no landing position");
                        }
                    }
                    else
                    {

                        bool hasValidPath = false;
                        try
                        {
                            var agent = situation.Unit.View?.AgentASP;
                            if (agent != null)
                            {
                                var chargePath = TurnBasedPathfindingService.Instance.FindPathChargeTB_Blocking(
                                    agent,
                                    situation.Unit.Position,
                                    candidateTarget.Position,
                                    false,  // ignoreBlockers
                                    candidateTarget  // targetEntity
                                );
                                hasValidPath = chargePath?.path != null && chargePath.path.Count >= 2;

                                if (!hasValidPath)
                                {
                                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} - NO CHARGE PATH");
                                    continue;
                                }

                                // The charge walks its path (AbilityCustomCharge forces it), so leaving an enemy's reach on
                                // the way draws its attack of opportunity, as on any walk: same check and tolerance.
                                var chargeHitters = new List<BaseUnitEntity>();
                                foreach (var aoo in situation.Unit.CalculateAttackOfOpportunity(chargePath.path))
                                    if (aoo.Attacker != null && aoo.Attacker != candidateTarget && !chargeHitters.Contains(aoo.Attacker))
                                        chargeHitters.Add(aoo.Attacker);
                                if (chargeHitters.Count > 0 && !MovementAPI.FreeHitsTolerable(situation.Unit, chargeHitters, out float freeHitDamage))
                                {
                                    Log.Planning.Info($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} skipped - leaving the reach of " +
                                        $"{string.Join(", ", chargeHitters.Select(h => h.CharacterName))} draws ~{freeHitDamage:F0} damage in free attacks");
                                    continue;
                                }
                            }
                            else
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: Agent is null, skipping path validation");
                            }
                        }
                        catch (Exception ex)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[{roleName}] PlanGapCloser: Path validation error");
                        }

                        var targetWrapper = new TargetWrapper(candidateTarget);
                        string reason;
                        if (CombatAPI.CanUseAbilityOn(gapCloser, targetWrapper, out reason))
                        {
                            remainingAP -= cost;
                            if (mpCost < float.MaxValue)
                            {
                                remainingMP -= mpCost;
                                if (remainingMP < 0) remainingMP = 0;
                            }
                            Log.Planning.Info($"[{roleName}] Gap closer: {gapCloser.Name} -> {candidateTarget.CharacterName} (AP:{cost:F1}, MP:{mpCost:F1}, pathOK={hasValidPath})");
                            return PlannedAction.Attack(gapCloser, candidateTarget, $"Gap closer on {candidateTarget.CharacterName}", cost);
                        }
                        else
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: {gapCloser.Name} -> {candidateTarget.CharacterName} failed: {reason}");
                        }
                    }
                }
            }

            if (gapClosers.Count > 0 && remainingMP > 0 && situation.CurrentMP > 0)
            {
                foreach (var gapCloser in gapClosers)
                {
                    float cost = CombatAPI.GetAbilityAPCost(gapCloser);
                    if (cost > remainingAP) continue;

                    var info = AbilityDatabase.GetInfo(gapCloser);
                    bool isPointTarget = info != null && (info.Flags & AbilityFlags.PointTarget) != 0;
                    if (!isPointTarget) continue;

                    float gcRange = CombatAPI.GetAbilityRangeInTiles(gapCloser);
                    float maxReachWithWalk = gcRange + remainingMP + 1;  // +1 for adjacency

                    foreach (var candidateTarget in situation.Enemies)
                    {
                        if (candidateTarget == null || !candidateTarget.IsConscious) continue;
                        if (CombatAPI.IsTargetOffLimits(candidateTarget, situation.Unit)) continue;
                        float dist = CombatCache.GetDistanceInTiles(situation.Unit, candidateTarget);

                        if (dist <= gcRange + 2) continue;
                        if (dist > maxReachWithWalk) continue;

                        float approachRange = gcRange + 1;
                        AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;
                        var walkDest = MovementAPI.FindMeleeAttackPositionSync(
                            situation.Unit, candidateTarget, approachRange, 0f,
                            role, null, situation.Enemies);

                        if (walkDest == null) continue;

                        float walkDist = CombatAPI.MetersToTiles(Vector3.Distance(situation.Unit.Position, walkDest.Position));
                        if (walkDist > remainingMP) continue;

                        var landing = FindGapCloserLandingPosition(
                            situation.Unit, candidateTarget, gapCloser, situation, walkDest.Position);

                        if (!landing.HasValue) continue;

                        preMoveAction = PlannedAction.Move(walkDest.Position, $"Approach for {gapCloser.Name}");
                        remainingAP -= cost;
                        remainingMP -= walkDist;
                        if (remainingMP < 0) remainingMP = 0;

                        Log.Planning.Info($"[{roleName}] ★ Walk+GapCloser: walk {walkDist:F1} tiles → {gapCloser.Name} → near {candidateTarget.CharacterName} (dist={dist:F1}, gcRange={gcRange:F0})");
                        return MarkChainLeap(PlannedAction.PositionalAttack(gapCloser, landing.Value, $"Jump to {candidateTarget.CharacterName} after walk", cost), situation);
                    }
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanGapCloser: All GapClosers failed on all targets");
            return null;
        }

        public static PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP, string roleName)
        {
            float remainingMP = situation.CurrentMP;
            PlannedAction preMove;
            return PlanGapCloser(situation, target, ref remainingAP, ref remainingMP, roleName, out preMove);
        }

        public static PlannedAction PlanGapCloser(Situation situation, BaseUnitEntity target, ref float remainingAP, ref float remainingMP, string roleName)
        {
            float savedAP = remainingAP;
            float savedMP = remainingMP;
            PlannedAction preMove;
            var result = PlanGapCloser(situation, target, ref remainingAP, ref remainingMP, roleName, out preMove);
            if (preMove != null)
            {
                remainingAP = savedAP;
                remainingMP = savedMP;
                return null;
            }
            return result;
        }

        /// <summary>
        ///
        /// </summary>
        private static Vector3? FindGapCloserLandingPosition(BaseUnitEntity unit, BaseUnitEntity target, AbilityData gapCloserAbility, Situation situation = null, Vector3? casterOverridePosition = null)
        {
            float abilityRange = CombatAPI.GetAbilityRangeInTiles(gapCloserAbility);
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: ability={gapCloserAbility.Name}, range={abilityRange:F1} tiles");

            Vector3 effectiveCasterPos = casterOverridePosition ?? unit.Position;

            // Death From Above damages only enemies adjacent to the landing cell; a landing next to nobody wastes the charge
            bool landingDamage = situation != null && LandingDamage.IsLandingDamageAbility(gapCloserAbility);

            float targetDistance = casterOverridePosition.HasValue
                ? CombatAPI.MetersToTiles(Vector3.Distance(effectiveCasterPos, target.Position))
                : CombatCache.GetDistanceInTiles(unit, target);

            float meleeAttackRange = GetUnitMeleeRange(unit);
            float maxEffectiveRange = abilityRange + meleeAttackRange;
            if (targetDistance > maxEffectiveRange)
            {
                if (landingDamage)
                    return LandingDamage.FindChainStep(unit, target, gapCloserAbility, situation,
                        effectiveCasterPos, abilityRange, !situation.NeedsAoEEvacuation);
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: target too far ({targetDistance:F1} > {maxEffectiveRange:F1} tiles), skipping gap closer");
                return null;
            }

            if (situation != null)
            {
                float gapCloserDamage = CombatAPI.EstimateDamage(gapCloserAbility, target);
                bool isDamagingGapCloser = gapCloserDamage > 0;

                if (!isDamagingGapCloser)
                {
                    float gapCloserCost = CombatAPI.GetAbilityAPCost(gapCloserAbility);
                    float apAfterLanding = situation.CurrentAP - gapCloserCost;

                    bool hasMeleeAfter = situation.AvailableAttacks != null &&
                        situation.AvailableAttacks.Any(a => a.IsMelee &&
                            CombatAPI.GetAbilityAPCost(a) <= apAfterLanding);
                    if (!hasMeleeAfter && apAfterLanding < 1f)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] Movement-only GapCloser {gapCloserAbility.Name} skipped - no follow-up attack possible (AP after={apAfterLanding:F1})");
                        return null;
                    }
                }
            }

            bool avoidHazardZones = situation != null ? !situation.NeedsAoEEvacuation : !CombatAPI.IsUnitInHazardZone(unit);

            bool hasSelfAoE = false;
            float selfAoERadius = 1f;
            if (situation?.AvailableAttacks != null)
            {
                for (int i = 0; i < situation.AvailableAttacks.Count; i++)
                {
                    if (CombatAPI.IsSelfTargetedAoEAttack(situation.AvailableAttacks[i]))
                    {
                        hasSelfAoE = true;
                        float r = CombatAPI.GetAoERadius(situation.AvailableAttacks[i]);
                        if (r > selfAoERadius) selfAoERadius = r;
                    }
                }
                if (hasSelfAoE && Main.IsDebugEnabled)
                    Log.Planning.Debug($"[MovementPlanner] GapCloser: Self-AoE detected, radius={selfAoERadius:F1} — will penalize ally-adjacent positions");
            }

            try
            {
                var targetNode = target.CurrentUnwalkableNode;
                if (targetNode == null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: target has no valid node");
                    return null;
                }

                var nodesAroundTarget = GridAreaHelper.GetNodesSpiralAround(
                    targetNode,
                    target.SizeRect,
                    1
                );

                Vector3? bestLandingPos = null;
                float bestScore = float.MinValue;

                foreach (var node in nodesAroundTarget)
                {
                    if (node == null || !node.Walkable)
                        continue;

                    if (node.TryGetUnit(out var occupant) && occupant != null && occupant.IsConscious && occupant != unit)
                        continue;

                    if (!casterOverridePosition.HasValue && unit.GetOccupiedNodes().Contains(node))
                        continue;

                    if (!BattlefieldGrid.Instance.ValidateNode(unit, node))
                        continue;

                    Vector3 nodePos = node.Vector3Position;

                    if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(nodePos, unit))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] GapCloser node ({nodePos.x:F1},{nodePos.z:F1}) in damaging AoE — skipped");
                        continue;
                    }

                    float distFromCaster = CombatAPI.MetersToTiles(Vector3.Distance(effectiveCasterPos, nodePos));
                    if (distFromCaster > abilityRange)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] Node at ({nodePos.x:F1},{nodePos.z:F1}) out of ability range ({distFromCaster:F1} > {abilityRange:F1})");
                        continue;
                    }

                    int adjacentEnemies = 0;
                    if (landingDamage)
                    {
                        adjacentEnemies = LandingDamage.CountAdjacentEnemies(unit, nodePos, situation);
                        if (adjacentEnemies == 0) continue;
                    }

                    // Closer is better (difference ~0-2); each enemy hit on landing outweighs distance
                    float candidateScore = -distFromCaster + adjacentEnemies * 50f;

                    if (hasSelfAoE && situation.Allies != null)
                    {
                        int nearbyAllies = 0;
                        for (int a = 0; a < situation.Allies.Count; a++)
                        {
                            var ally = situation.Allies[a];
                            if (ally == null || ally == unit) continue;
                            float allyDist = CombatAPI.MetersToTiles(Vector3.Distance(nodePos, ally.Position));
                            if (allyDist <= selfAoERadius)
                                nearbyAllies++;
                        }
                        candidateScore -= nearbyAllies * 100f;
                        if (Main.IsDebugEnabled && nearbyAllies > 0)
                            Log.Planning.Debug($"[MovementPlanner] GapCloser node ({nodePos.x:F1},{nodePos.z:F1}): {nearbyAllies} allies within selfAoE range {selfAoERadius:F1}, score={candidateScore:F1}");
                    }

                    if (candidateScore > bestScore)
                    {
                        bestScore = candidateScore;
                        bestLandingPos = nodePos;
                    }
                }

                if (bestLandingPos.HasValue)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: found landing at ({bestLandingPos.Value.x:F1},{bestLandingPos.Value.z:F1}), score={bestScore:F1}");
                    return bestLandingPos;
                }

                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: no valid landing position around target");

                if (landingDamage)
                {
                    var chainStep = LandingDamage.FindChainStep(unit, target, gapCloserAbility, situation,
                        effectiveCasterPos, abilityRange, avoidHazardZones);
                    if (chainStep.HasValue) return chainStep;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[MovementPlanner] FindGapCloserLanding grid search failed");
            }

            AIRole role = situation?.CharacterSettings?.Role ?? AIRole.Auto;
            var bestMeleeAoE = situation?.AvailableAttacks != null
                ? CombatHelpers.GetBestMeleeAoEAbility(situation.AvailableAttacks)
                : null;
            var meleePosition = MovementAPI.FindMeleeAttackPositionSync(
                unit, target, meleeAttackRange, 0f,
                role,
                bestMeleeAoE,
                situation?.Enemies);

            if (meleePosition != null && avoidHazardZones && CombatAPI.IsPositionInHazardZone(meleePosition.Position, unit))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding (fallback): melee position in damaging AoE — rejected");
                meleePosition = null;
            }

            if (meleePosition != null && hasSelfAoE && situation?.Allies != null)
            {
                int nearbyAllies = 0;
                for (int a = 0; a < situation.Allies.Count; a++)
                {
                    var ally = situation.Allies[a];
                    if (ally == null || ally == unit) continue;
                    float allyDist = CombatAPI.MetersToTiles(Vector3.Distance(meleePosition.Position, ally.Position));
                    if (allyDist <= selfAoERadius)
                        nearbyAllies++;
                }
                if (nearbyAllies >= 2)
                {
                    Log.Planning.Info($"[MovementPlanner] GapCloser fallback: WARNING — {nearbyAllies} allies within selfAoE range {selfAoERadius:F1} at landing position. Self-AoE after landing may hit allies.");
                }
            }

            if (meleePosition != null)
            {
                float distToLandingTiles = CombatAPI.MetersToTiles(Vector3.Distance(effectiveCasterPos, meleePosition.Position));
                float distLandingToTarget = CombatAPI.MetersToTiles(Vector3.Distance(meleePosition.Position, target.Position));
                bool fallbackHitsOnLanding = !landingDamage ||
                    LandingDamage.CountAdjacentEnemies(unit, meleePosition.Position, situation) > 0;
                if (distToLandingTiles <= abilityRange && distLandingToTarget <= meleeAttackRange + 0.5f && fallbackHitsOnLanding)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding (fallback): melee position at caster-dist={distToLandingTiles:F1}, target-dist={distLandingToTarget:F1} tiles (meleeRange={meleeAttackRange:F0})");
                    return meleePosition.Position;
                }
                else if (Main.IsDebugEnabled)
                {
                    Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding (fallback): rejected — caster-dist={distToLandingTiles:F1} (max={abilityRange:F1}), target-dist={distLandingToTarget:F1} (max={meleeAttackRange + 0.5f:F1}), hitsOnLanding={fallbackHitsOnLanding}");
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindGapCloserLanding: all methods failed");
            return null;
        }

        public static PlannedAction PlanMoveToEnemy(Situation situation, string roleName, bool bypassCanMoveCheck = false, float predictedMP = 0f, BaseUnitEntity tacticalTarget = null, AttackPhaseContext attackContext = null)
        {
            bool isChaseMove = false;

            if (situation.HasMovedThisTurn)
            {
                if (situation.AllowPostAttackMove)
                {
                    Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: Post-attack move allowed");
                    isChaseMove = true;
                }
                else if (situation.AllowChaseMove)
                {
                    Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: Chase move allowed");
                    isChaseMove = true;
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Already moved this turn, skipping");
                    return null;
                }
            }

            if (isChaseMove)
            {
                if (situation.CurrentMP <= 0 && predictedMP <= 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Chase move blocked - no MP (predictedMP={predictedMP:F1})");
                    return null;
                }
            }
            else
            {
                if (!bypassCanMoveCheck && !situation.CanMove)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: CanMove=false, skipping");
                    return null;
                }
            }

            if (situation.NearestEnemy == null) return null;

            var unit = situation.Unit;
            var target = tacticalTarget ?? situation.NearestEnemy;
            if (target != null && CombatAPI.IsTargetOffLimits(target, unit))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: target {target.CharacterName} is off limits (damage-immune or held back), skipping movement");
                return null;
            }

            float effectiveMP = Math.Max(situation.CurrentMP, predictedMP);

            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: effectiveMP={effectiveMP:F1}, role={role}");

            if (situation.PrefersRanged)
            {

                float weaponRange = GetEffectiveRange(situation, attackContext);

                var bestPosition = MovementAPI.FindRangedAttackPositionSync(
                    unit,
                    situation.Enemies,
                    weaponRange,
                    situation.MinSafeDistance,
                    effectiveMP,
                    role,
                    situation.LastMoveOrigin,
                    situation
                );

                if (bestPosition != null && bestPosition.HittableEnemyCount == 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Best position has no hittable enemies (HittableEnemyCount=0) - using approach fallback");
                    bestPosition = null;
                }

                if (bestPosition == null)
                {
                    if (situation.PrefersRanged)
                    {
                        float nearestEnemyTiles = CombatCache.GetDistanceInTiles(unit, target);
                        if (nearestEnemyTiles <= weaponRange)
                        {
                            var currentNode = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                            int currentHittable = currentNode != null
                                ? CombatAPI.CountHittableEnemiesFromPosition(unit, currentNode, situation.Enemies, null, null)
                                : 0;
                            if (currentHittable > 0)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: staying put (currentHittable={currentHittable}, enemy {nearestEnemyTiles:F1}t)");
                                MoveDecisionTracker.Set(MoveDecisionReason.StayingPut_Hittable, $"currentHittable={currentHittable}");
                                return null;
                            }
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: current position unhittable (enemy {nearestEnemyTiles:F1}t), trying approach");
                        }

                        var safeApproach = MovementAPI.FindBestApproachPosition(unit, target, effectiveMP);
                        if (ApproachHoldsPosition(unit, safeApproach, roleName)) return null;
                        if (safeApproach != null)
                        {
                            float approachDistToEnemy = CombatAPI.MetersToTiles(
                                Vector3.Distance(safeApproach.Position, target.Position));
                            if (approachDistToEnemy < situation.MinSafeDistance)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Approach cancelled - would enter danger zone ({approachDistToEnemy:F1} < MinSafe={situation.MinSafeDistance:F1})");
                                MoveDecisionTracker.Set(MoveDecisionReason.ApproachCancelledBySafety, $"approach {approachDistToEnemy:F1} < MinSafe {situation.MinSafeDistance:F1}");
                                return null;
                            }
                            Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: Safe approach ({approachDistToEnemy:F1} tiles from enemy)");
                            return PlannedAction.Move(safeApproach.Position, $"Safe approach {target.CharacterName}");
                        }
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: No safe ranged position found (effectiveMP={effectiveMP:F1})");
                        return null;
                    }

                    var fallbackPosition = MovementAPI.FindBestApproachPosition(
                        unit, target, effectiveMP);
                    if (ApproachHoldsPosition(unit, fallbackPosition, roleName)) return null;

                    if (fallbackPosition != null)
                    {
                        Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: No attack position, fallback to approach ({fallbackPosition.Position.x:F1},{fallbackPosition.Position.z:F1})");
                        return PlannedAction.Move(fallbackPosition.Position, $"Approach {target.CharacterName}");
                    }

                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: No safe ranged position found (effectiveMP={effectiveMP:F1})");
                    return null;
                }

                float moveDistance = Vector3.Distance(unit.Position, bestPosition.Position);
                if (moveDistance < 1f)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Already at optimal position");
                    return null;
                }

                Log.Planning.Info($"[{roleName}] Safe ranged position: ({bestPosition.Position.x:F1},{bestPosition.Position.z:F1}) " +
                    $"score={bestPosition.TotalScore:F1}, cover={bestPosition.BestCover}");
                Core.TeamBlackboard.Instance?.ReserveMovePosition(bestPosition.Position);
                return PlannedAction.Move(bestPosition.Position, $"Safe attack position");
            }
            else
            {

                float meleeRange = GetUnitMeleeRange(unit);

                var bestMeleeAoEForMove = CombatHelpers.GetBestMeleeAoEAbility(situation.AvailableAttacks);
                var bestPosition = MovementAPI.FindMeleeAttackPositionSync(
                    unit,
                    target,
                    meleeRange,
                    effectiveMP,
                    role,
                    bestMeleeAoEForMove,
                    situation.Enemies,
                    situation.LastMoveOrigin
                );

                if (bestPosition != null && !situation.NeedsAoEEvacuation &&
                    CombatAPI.IsPositionInHazardZone(bestPosition.Position, unit))
                {
                    Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: Melee position REJECTED — in damaging AoE ({bestPosition.Position.x:F1},{bestPosition.Position.z:F1})");
                    bestPosition = null;
                }

                if (bestPosition == null)
                {
                    var approachPosition = MovementAPI.FindBestApproachPosition(unit, target, effectiveMP);
                    if (ApproachHoldsPosition(unit, approachPosition, roleName)) return null;
                    if (approachPosition != null)
                    {
                        Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: No melee position, approach via pathfinding ({approachPosition.Position.x:F1},{approachPosition.Position.z:F1})");
                        return PlannedAction.Move(approachPosition.Position, $"Approach {target.CharacterName}");
                    }

                    if (!situation.NeedsAoEEvacuation && CombatAPI.IsPositionInHazardZone(target.Position, unit))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Target position in damaging AoE — staying put");
                        return null;
                    }

                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: No approach position found, falling back to target position");
                    return PlannedAction.Move(target.Position, $"Approach {target.CharacterName}");
                }

                float moveDistance = Vector3.Distance(unit.Position, bestPosition.Position);
                if (moveDistance < 1f)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}] PlanMoveToEnemy: Already at melee position");
                    return null;
                }

                Log.Planning.Info($"[{roleName}] Melee attack position: ({bestPosition.Position.x:F1},{bestPosition.Position.z:F1}) " +
                    $"score={bestPosition.TotalScore:F1}");
                return PlannedAction.Move(bestPosition.Position, $"Melee position near {target.CharacterName}");
            }
        }

        /// <summary>
        /// The best approach cell is where the unit already stands (every step closer costs free hits it cannot take):
        /// stay, rather than plan a move that goes nowhere or fall back to walking at the target.
        /// </summary>
        private static bool ApproachHoldsPosition(BaseUnitEntity unit, MovementAPI.PositionScore approach, string roleName)
        {
            if (approach == null || Vector3.Distance(unit.Position, approach.Position) >= 1f) return false;
            Log.Planning.Info($"[{roleName}] PlanMoveToEnemy: holding position - no step closer is worth its free hits");
            return true;
        }

        public static PlannedAction PlanRetreat(Situation situation)
        {
            if (situation.HasMovedThisTurn) return null;
            if (!situation.CanMove) return null;

            var unit = situation.Unit;
            var nearestEnemy = situation.NearestEnemy;
            if (nearestEnemy == null) return null;

            if (situation.NearestEnemyDistanceTiles >= situation.MinSafeDistance)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: Already safe, no retreat needed");
                return null;
            }

            var dashRetreatAction = PlanRetreatWithDash(situation);
            if (dashRetreatAction != null)
            {
                Log.Planning.Info($"[MovementPlanner] {unit.CharacterName}: Retreating with dash ability");
                return dashRetreatAction;
            }

            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;

            float weaponRangeTiles = situation.WeaponRange.EffectiveRange;
            float maxSafeDistance = situation.WeaponRange.MaxRetreatDistance;
            if (maxSafeDistance < 2f && !situation.WeaponRange.IsScatter)
                maxSafeDistance = 2f;
            Log.Planning.Info($"[MovementPlanner] {unit.CharacterName}: Retreat range check - WeaponRange={weaponRangeTiles:F1}, MinSafe={situation.MinSafeDistance:F1}, MaxSafe={maxSafeDistance:F1}");

            UnityEngine.Vector3? familiarPos = null;
            float maxFamiliarDist = 0f;
            if (situation.HasFamiliar && situation.Familiar != null &&
                (situation.FamiliarType == Kingmaker.Enums.PetType.ServoskullSwarm ||
                 situation.FamiliarType == Kingmaker.Enums.PetType.Raven))
            {
                familiarPos = situation.FamiliarPosition;
                maxFamiliarDist = FamiliarAPI.GetMaxFamiliarAbilityRange(unit);
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: Retreat with familiar constraint (max {maxFamiliarDist:F1}m from familiar)");
            }

            var retreatScore = MovementAPI.FindRetreatPositionSync(
                unit,
                situation.Enemies,
                situation.MinSafeDistance,
                maxSafeDistance,
                0f,
                role,
                familiarPos,
                maxFamiliarDist
            );

            if (retreatScore == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: No reachable retreat position");
                return null;
            }

            Core.TeamBlackboard.Instance?.ReserveMovePosition(retreatScore.Position);
            return PlannedAction.Move(retreatScore.Position, $"Retreat from {nearestEnemy.CharacterName}");
        }

        private static PlannedAction PlanRetreatWithDash(Situation situation)
        {
            var unit = situation.Unit;
            if (situation.NearestEnemy == null) return null;

            var retreatDashes = situation.AvailableAttacks?
                .Where(a => AbilityDatabase.IsRetreatCapable(a))
                .Where(a => AbilityDatabase.IsGapCloser(a))
                .ToList();

            if (retreatDashes == null || retreatDashes.Count == 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: No retreat-capable dash abilities");
                return null;
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: Found {retreatDashes.Count} retreat dash(es): {string.Join(", ", retreatDashes.Select(d => d.Name))}");

            foreach (var dashAbility in retreatDashes)
            {
                float apCost = CombatAPI.GetAbilityAPCost(dashAbility);
                if (apCost > situation.CurrentAP)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: {dashAbility.Name} skipped - AP cost {apCost:F1} > current {situation.CurrentAP:F1}");
                    continue;
                }

                var info = AbilityDatabase.GetInfo(dashAbility);
                bool isPointTarget = info != null && (info.Flags & AbilityFlags.PointTarget) != 0;

                if (!isPointTarget)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: {dashAbility.Name} skipped - not PointTarget");
                    continue;
                }

                var landingPosition = FindRetreatDashLandingPosition(situation, dashAbility);
                if (landingPosition == null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: {dashAbility.Name} - no safe landing position");
                    continue;
                }

                float currentDistToEnemy = situation.NearestEnemyDistance;
                float newDistToEnemy = Vector3.Distance(landingPosition.Value, situation.NearestEnemy.Position);

                if (newDistToEnemy <= currentDistToEnemy)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: {dashAbility.Name} landing not safer (current={currentDistToEnemy:F1}, new={newDistToEnemy:F1})");
                    continue;
                }

                var pointTarget = new TargetWrapper(landingPosition.Value);
                string reason;
                if (!CombatAPI.CanUseAbilityOn(dashAbility, pointTarget, out reason))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: {dashAbility.Name} cannot use: {reason}");
                    continue;
                }

                Log.Planning.Info($"[MovementPlanner] {unit.CharacterName}: Retreat dash {dashAbility.Name} to ({landingPosition.Value.x:F1},{landingPosition.Value.z:F1}), " +
                    $"distance {currentDistToEnemy:F1}m → {newDistToEnemy:F1}m (AP:{apCost:F1})");

                return PlannedAction.PositionalAttack(dashAbility, landingPosition.Value, $"Dash retreat from {situation.NearestEnemy.CharacterName}", apCost, requiresEnemyOccupancy: false);
            }

            return null;
        }

        private static Vector3? FindRetreatDashLandingPosition(Situation situation, AbilityData dashAbility)
        {
            var unit = situation.Unit;
            var nearestEnemy = situation.NearestEnemy;
            if (nearestEnemy == null) return null;

            float dashRange = CombatAPI.GetAbilityRangeInTiles(dashAbility);
            if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindRetreatDashLanding: {dashAbility.Name} range={dashRange:F1} tiles");

            float weaponRangeTiles = situation.WeaponRange.EffectiveRange;

            Vector3 retreatDirection = (unit.Position - nearestEnemy.Position).normalized;

            try
            {
                var unitNode = unit.CurrentUnwalkableNode;
                if (unitNode == null)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindRetreatDashLanding: unit has no valid node");
                    return null;
                }

                int searchRadius = Mathf.CeilToInt(dashRange);
                var nodesInRange = GridAreaHelper.GetNodesSpiralAround(
                    unitNode,
                    unit.SizeRect,
                    searchRadius
                );

                Vector3? bestPosition = null;
                float bestScore = float.MinValue;

                bool avoidHazardZones = !situation.NeedsAoEEvacuation;

                foreach (var node in nodesInRange)
                {
                    if (node == null || !node.Walkable)
                        continue;

                    if (node.TryGetUnit(out var occupant) && occupant != null && occupant.IsConscious && occupant != unit)
                        continue;

                    if (!BattlefieldGrid.Instance.ValidateNode(unit, node))
                        continue;

                    Vector3 nodePos = node.Vector3Position;

                    if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(nodePos, unit))
                        continue;

                    float distFromUnit = CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, nodePos));
                    if (distFromUnit > dashRange || distFromUnit < 0.5f)
                        continue;

                    float distFromEnemy = Vector3.Distance(nodePos, nearestEnemy.Position);
                    float distFromEnemyTiles = CombatAPI.MetersToTiles(distFromEnemy);

                    if (distFromEnemyTiles > weaponRangeTiles)
                        continue;

                    Vector3 toNode = (nodePos - unit.Position).normalized;
                    float directionScore = Vector3.Dot(toNode, retreatDirection);  // -1 ~ 1

                    float score = distFromEnemy + (directionScore * 3f);

                    int hittable = CombatAPI.CountHittableEnemiesFromPosition(
                        unit, node, situation.Enemies);
                    if (hittable > 0)
                        score += hittable * 5f;
                    else
                        score -= 8f;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPosition = nodePos;
                    }
                }

                if (bestPosition.HasValue)
                {
                    float bestDistFromEnemy = Vector3.Distance(bestPosition.Value, nearestEnemy.Position);
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] FindRetreatDashLanding: best position at ({bestPosition.Value.x:F1},{bestPosition.Value.z:F1}), " +
                        $"dist from enemy={bestDistFromEnemy:F1}m, score={bestScore:F1}");
                }

                return bestPosition;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[MovementPlanner] FindRetreatDashLanding grid search failed");
            }

            return null;
        }

        public static PlannedAction PlanPostActionSafeRetreat(Situation situation)
        {
            if (!situation.CanMove) return null;
            if (situation.CurrentMP <= 0) return null;
            //   v3.111.9 sprinkle(DPS:1121, Support:485) push-down.
            if (situation.IsExtraTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {situation.Unit?.CharacterName}: PlanPostActionSafeRetreat — skip (extra turn)");
                return null;
            }

            var unit = situation.Unit;
            var nearestEnemy = situation.NearestEnemy;
            if (nearestEnemy == null) return null;

            if (situation.NearestEnemyDistanceTiles >= situation.MinSafeDistance)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: Already safe (dist={situation.NearestEnemyDistance:F1}m >= {situation.MinSafeDistance}m), no retreat needed");
                return null;
            }

            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;

            float weaponRangeTiles = situation.WeaponRange.EffectiveRange;
            float maxSafeDistance = situation.WeaponRange.MaxRetreatDistance;
            if (maxSafeDistance < 2f && !situation.WeaponRange.IsScatter)
                maxSafeDistance = 2f;

            UnityEngine.Vector3? familiarPos = null;
            float maxFamiliarDist = 0f;
            if (situation.HasFamiliar && situation.Familiar != null &&
                (situation.FamiliarType == Kingmaker.Enums.PetType.ServoskullSwarm ||
                 situation.FamiliarType == Kingmaker.Enums.PetType.Raven))
            {
                familiarPos = situation.FamiliarPosition;
                maxFamiliarDist = FamiliarAPI.GetMaxFamiliarAbilityRange(unit);
            }

            var retreatScore = MovementAPI.FindRetreatPositionSync(
                unit,
                situation.Enemies,
                situation.MinSafeDistance,
                maxSafeDistance,
                0f,
                role,
                familiarPos,
                maxFamiliarDist
            );

            if (retreatScore == null)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: No reachable safe retreat position");
                return null;
            }

            float currentDistToEnemy = situation.NearestEnemyDistance;
            float newDistToEnemy = Vector3.Distance(retreatScore.Position, nearestEnemy.Position);

            if (newDistToEnemy < currentDistToEnemy + 2f)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {unit.CharacterName}: Retreat not worth it (current={currentDistToEnemy:F1}m, after={newDistToEnemy:F1}m)");
                return null;
            }

            Core.TeamBlackboard.Instance?.ReserveMovePosition(retreatScore.Position);
            return PlannedAction.Move(retreatScore.Position, $"Safe retreat from {nearestEnemy.CharacterName}");
        }

        public static bool ShouldRetreat(Situation situation)
        {
            var rangePreference = situation.RangePreference;
            if (rangePreference != Settings.RangePreference.PreferRanged)
                return false;

            return situation.NearestEnemyDistanceTiles < situation.MinSafeDistance;
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static PlannedAction PlanTacticalReposition(Situation situation, float remainingMP)
        {
            if (!situation.PrefersRanged) return null;
            if (remainingMP <= 0) return null;
            // Positioning for next turn is done once: each replan after a move re-scored and picked another spot
            if (situation.HasMovedThisTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {situation.Unit?.CharacterName}: PlanTacticalReposition — skip (already moved this turn)");
                return null;
            }
            //   v3.111.9 sprinkle(DPS:1149, Support:619) push-down.
            if (situation.IsExtraTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] {situation.Unit?.CharacterName}: PlanTacticalReposition — skip (extra turn)");
                return null;
            }

            var unit = situation.Unit;
            if (situation.NearestEnemy == null) return null;

            float weaponRange = situation.WeaponRange.EffectiveRange;
            float maxSafeDistance = situation.WeaponRange.MaxRetreatDistance;
            if (maxSafeDistance < 2f && !situation.WeaponRange.IsScatter)
                maxSafeDistance = 2f;

            float returnableMP = CombatAPI.GetNextTurnMP(unit);
            if (returnableMP <= 0f) returnableMP = remainingMP;
            float returnableTiles = returnableMP / CombatAPI.GridCellSize;
            maxSafeDistance = Math.Max(maxSafeDistance, weaponRange + returnableTiles);

            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;


            UnityEngine.Vector3? familiarPos = null;
            float maxFamiliarDist = 0f;
            if (situation.HasFamiliar && situation.Familiar != null &&
                (situation.FamiliarType == Kingmaker.Enums.PetType.ServoskullSwarm ||
                 situation.FamiliarType == Kingmaker.Enums.PetType.Raven))
            {
                familiarPos = situation.FamiliarPosition;
                maxFamiliarDist = FamiliarAPI.GetMaxFamiliarAbilityRange(unit);
            }

            var bestPosition = MovementAPI.FindRetreatPositionSync(
                unit, situation.Enemies, situation.MinSafeDistance, maxSafeDistance,
                remainingMP, role, familiarPos, maxFamiliarDist);

            if (bestPosition == null) return null;

            float moveDistance = Vector3.Distance(unit.Position, bestPosition.Position);
            if (moveDistance < 2f)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] TacticalReposition: Already at good position ({moveDistance:F1}m)");
                return null;
            }

            float landedDist = situation.NearestEnemy != null
                ? CombatAPI.MetersToTiles(Vector3.Distance(bestPosition.Position, situation.NearestEnemy.Position))
                : -1f;
            Log.Planning.Info($"[MovementPlanner] TacticalReposition: ({bestPosition.Position.x:F1},{bestPosition.Position.z:F1}), " +
                $"score={bestPosition.TotalScore:F1}, move={moveDistance:F1}m, cover={bestPosition.CoverScore:F1}, " +
                $"nearestEnemy={landedDist:F1}t, enemyTurnThreat={bestPosition.EnemyTurnThreatSum:F0}, maxSafe={maxSafeDistance:F1}t");

            Core.TeamBlackboard.Instance?.ReserveMovePosition(bestPosition.Position);
            return PlannedAction.Move(bestPosition.Position, "Tactical reposition (cooldown)");
        }

        #region Helper Methods

        private static float GetUnitMeleeRange(BaseUnitEntity unit)
        {
            float meleeRange = 2f;
            try
            {
                var primaryHand = unit.Body?.PrimaryHand;
                if (primaryHand?.HasWeapon == true && primaryHand.Weapon.Blueprint.IsMelee)
                {
                    int attackRange = primaryHand.Weapon.AttackRange;
                    if (attackRange > 0 && attackRange < 100)
                        meleeRange = attackRange;
                }
            }
            catch (Exception ex) { if (Main.IsDebugEnabled) Log.Planning.Error(ex, $"[MovePlanner] GetUnitMeleeRange"); }
            return meleeRange;
        }


        private static float GetEffectiveRange(Situation situation, AttackPhaseContext attackContext)
        {
            float range;

            if (attackContext?.HasValidRange == true && attackContext.BestAbilityRange < 1000f)
            {
                range = attackContext.BestAbilityRange;
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] GetEffectiveRange: ability={range:F1} (from context)");
            }
            else
            {
                range = situation.BlendedAttackRange > 0
                    ? situation.BlendedAttackRange
                    : situation.WeaponRange.EffectiveRange;
                if (range <= 0f || range >= 1000f) range = 15f;
            }

            if (situation.WeaponRotationAvailable && situation.HasWeaponSwitchBonus && situation.WeaponSetData != null
                && !situation.HasAttackedThisTurn)
            {
                int currentIdx = situation.CurrentWeaponSetIndex;
                int altIdx = currentIdx == 0 ? 1 : 0;
                if (altIdx < situation.WeaponSetData.Length && currentIdx < situation.WeaponSetData.Length)
                {
                    var currentSet = situation.WeaponSetData[currentIdx];
                    var altSet = situation.WeaponSetData[altIdx];
                    float altRange = altSet.PrimaryWeaponRange;

                    bool bothRanged = currentSet.HasRangedWeapon && altSet.HasRangedWeapon;
                    bool bothMelee = currentSet.HasMeleeWeapon && altSet.HasMeleeWeapon;
                    if ((bothRanged || bothMelee) && altRange > 0 && altRange < range)
                    {
                        float original = range;
                        range = altRange;
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] GetEffectiveRange: rotation → {original:F1} → {range:F1} " +
                            $"(same-type shorter weapon range={altRange:F0})");
                    }
                }
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[MovementPlanner] GetEffectiveRange: {range:F1} " +
                $"(blended={situation.BlendedAttackRange:F1}, weapon={situation.WeaponRange.EffectiveRange:F1})");
            return range;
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

        #endregion
    }
}
