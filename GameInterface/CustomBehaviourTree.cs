using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kingmaker;
using Kingmaker.AI;
using Kingmaker.AI.BehaviourTrees;
using Kingmaker.AI.BehaviourTrees.Nodes;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Components;  // AbilityMultiTarget
using Kingmaker.UnitLogic.Commands;
using Kingmaker.Utility;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;  // FamiliarAbilities
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    ///
    ///
    /// Selector
    /// ├── Sequence
    /// │   ├── TaskNodeWaitCommandsDone
    /// │   └── Condition (Commands.Empty && CanAct)
    /// │       └── Sequence
    /// │           ├── AsyncTaskNodeInitializeDecisionContext
    /// │           └── Selector
    /// │               ├── Condition(Ability != null) → TaskNodeCastAbility
    /// │               └── Condition(FoundBetterPlace) → Movement nodes
    /// └── TaskNodeTryFinishTurn
    /// </summary>
    [HarmonyPatch]
    public static class CustomBehaviourTreePatch
    {
        /// <summary>
        /// <BehaviourTree>
        /// </summary>
        private static readonly FieldInfo _behaviourTreeField =
            typeof(PartUnitBrain).GetField("<BehaviourTree>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? typeof(PartUnitBrain).GetField("m_BehaviourTree", BindingFlags.NonPublic | BindingFlags.Instance);

        private static readonly Dictionary<PartUnitBrain, BehaviourTree> _lastKnownTree
            = new Dictionary<PartUnitBrain, BehaviourTree>();

        private static readonly System.Collections.Generic.Dictionary<string, TimeSpan> _turnStartTimes
            = new System.Collections.Generic.Dictionary<string, TimeSpan>();

        private const float SecondsToWaitAtStart = 0.5f;

        private static readonly HashSet<string> _decisionNodeReached = new HashSet<string>();

        private static readonly Dictionary<string, int> _canActWaitCounts
            = new Dictionary<string, int>();

        private const int MAX_CAN_ACT_WAIT_FRAMES = 180;

        #region PartUnitBrain.Tick Patch

        /// <summary>
        ///
        ///
        /// </summary>
        [HarmonyPatch(typeof(PartUnitBrain), "Tick")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        public static void Tick_Prefix(PartUnitBrain __instance)
        {
            try
            {
                var unit = __instance.Owner as BaseUnitEntity;
                if (unit == null) return;

                if (!TurnOrchestrator.Instance.ShouldControl(unit))
                {
                    if (unit.IsPet && unit.Master?.IsPlayerFaction == true)
                    {
                        try
                        {
                            if (Kingmaker.Settings.SettingsRoot.Game.TurnBased.CameraScrollToCurrentUnit.GetValue())
                                Game.Instance.CameraController?.Follower?.Follow(unit);
                        }
                        catch (Exception ex) { Log.Engine.Error(ex, $"[CustomBehaviourTree] Pet camera follow failed"); }
                    }
                    return;
                }

                if (_behaviourTreeField == null)
                {
                    Log.Engine.Error("[CustomBehaviourTree] BehaviourTree backing field not found (a game update may have changed PartUnitBrain; re-check the decompiled source)");
                    return;
                }

                if (_lastKnownTree.TryGetValue(__instance, out var cachedTree) && cachedTree != null)
                {
                    return;
                }

                var currentTree = _behaviourTreeField.GetValue(__instance) as BehaviourTree;

                if (IsCustomTree(currentTree))
                {
                    _lastKnownTree[__instance] = currentTree;
                    return;
                }

                Log.Engine.Warn($"[CustomBehaviourTree] {unit.CharacterName}: Native tree detected, replacing with custom tree");

                if (!TryCreateCustomTree(unit, out var customTree))
                {
                    Log.Engine.Error($"[CustomBehaviourTree] Failed to create custom tree for {unit.CharacterName}");
                    return;
                }

                _behaviourTreeField.SetValue(__instance, customTree);
                _lastKnownTree[__instance] = customTree;

                customTree.Init();

                Log.Engine.Info($"[CustomBehaviourTree] Replaced tree for {unit.CharacterName} (during Tick)");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CustomBehaviourTree] Tick_Prefix error: {ex.Message}");
            }
        }

        private static bool IsCustomTree(BehaviourTree tree)
        {
            if (tree == null) return false;

            try
            {
                var rootNode = tree.Root;
                if (rootNode == null) return false;

                return rootNode is Loop;
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CustomBehaviourTree] IsCustomTree error: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region PartUnitBrain.UpdateBehaviourTree Patch

        /// <summary>
        ///
        /// </summary>
        [HarmonyPatch(typeof(PartUnitBrain), "UpdateBehaviourTree")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        public static void UpdateBehaviourTree_Postfix(PartUnitBrain __instance)
        {
            try
            {
                var unit = __instance.Owner as BaseUnitEntity;
                if (unit == null) return;

                if (!TurnOrchestrator.Instance.ShouldControl(unit))
                {
                    return;
                }

                if (!TryCreateCustomTree(unit, out var customTree))
                {
                    Log.Engine.Warn($"[CustomBehaviourTree] Failed to create custom tree for {unit.CharacterName}");
                    return;
                }

                if (_behaviourTreeField == null)
                {
                    Log.Engine.Error("[CustomBehaviourTree] BehaviourTree backing field not found (a game update may have changed PartUnitBrain; re-check the decompiled source)");
                    return;
                }

                _behaviourTreeField.SetValue(__instance, customTree);

                Log.Engine.Info($"[CustomBehaviourTree] Replaced tree for {unit.CharacterName}");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CustomBehaviourTree] UpdateBehaviourTree_Postfix error: {ex.Message}");
            }
        }

        private static bool TryCreateCustomTree(BaseUnitEntity unit, out BehaviourTree result)
        {
            result = null;
            try
            {
                Log.Engine.Debug($"[CustomBehaviourTree] Creating custom tree for {unit.CharacterName}");


                var mainSelector = new Selector(
                    new Sequence(
                        new TaskNodeWaitCommandsDone(),
                        new Condition(
                            b => b.Unit.Commands.Empty,
                            "Commands.Empty",
                            new Sequence(
                                new AsyncTaskNodeInitializeDecisionContext(),
                                new AsyncTaskNodeCreateMoveVariants(),
                                new CompanionAIDecisionNode(),
                                new Selector(
                                    new Condition(
                                        b => b.DecisionContext?.Ability != null,
                                        "Ability != null",
                                        new Selector(
                                            new TaskNodeCastAbility(),
                                            new CastFailedNode()  // replan instead of ending the turn
                                        )
                                    ),
                                    new Condition(
                                        b => b.DecisionContext != null &&
                                             !b.DecisionContext.FoundBetterPlace.PathData.IsZero &&
                                             CombatAPI.CanMove(b.DecisionContext.Unit),
                                        "FoundBetterPlace && CanMove",
                                        new Sequence(
                                            TaskNodeSetupMoveCommand.ToBetterPosition(),
                                            new TaskNodeExecuteMoveCommand()
                                        )
                                    )
                                )
                            )
                        )
                    ),
                    new TaskNodeTryFinishTurn()
                );

                var rootNode = new Loop(
                    b => { },
                    b => !b.IsFinishedTurn,
                    "CompanionAI main loop until IsFinishedTurn",  // v3.117.63: description
                    mainSelector,
                    Loop.ExitCondition.NoCondition
                );

                result = new BehaviourTree(unit, rootNode, new DecisionContext());
                return true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CustomBehaviourTree] Error creating custom tree: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Turn Start Time Tracking

        public static void RecordTurnStart(string unitId)
        {
            _turnStartTimes[unitId] = Game.Instance.TimeController.RealTime;
        }

        public static void ClearTurnStart(string unitId)
        {
            _turnStartTimes.Remove(unitId);
            _canActWaitCounts.Remove(unitId);
        }

        public static bool WasDecisionNodeReached(string unitId)
        {
            return _decisionNodeReached.Contains(unitId);
        }

        public static void ClearDecisionNodeTracking(string unitId)
        {
            _decisionNodeReached.Remove(unitId);
        }

        public static void RecordDecisionNodeReached(string unitId)
        {
            _decisionNodeReached.Add(unitId);
        }

        public static CanActCheckResult CheckCanActInTurnBased(BaseUnitEntity unit)
        {
            if (unit.State.CanActInTurnBased)
            {
                _canActWaitCounts.Remove(unit.UniqueId);
                return CanActCheckResult.CanAct;
            }

            string uid = unit.UniqueId;
            if (!_canActWaitCounts.TryGetValue(uid, out int waitCount))
                waitCount = 0;
            waitCount++;
            _canActWaitCounts[uid] = waitCount;

            if (waitCount >= MAX_CAN_ACT_WAIT_FRAMES)
            {
                Log.Engine.Warn($"[CompanionAIDecisionNode] {unit.CharacterName}: ★ CanActInTurnBased=false for {waitCount} frames — ending turn (possible stun/incapacitation)");
                _canActWaitCounts.Remove(uid);
                return CanActCheckResult.Timeout;
            }

            if (waitCount == 1 || waitCount % 60 == 0)
                Log.Engine.Info($"[CompanionAIDecisionNode] {unit.CharacterName}: Waiting for CanActInTurnBased (frame {waitCount})");

            return CanActCheckResult.Waiting;
        }

        public enum CanActCheckResult { CanAct, Waiting, Timeout }

        public static void ClearTreeCache()
        {
            _lastKnownTree.Clear();
            _decisionNodeReached.Clear();
            _canActWaitCounts.Clear();
        }

        public static bool IsActingEnabled(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            if (unit.IsInSquad) return true;

            if (!_turnStartTimes.TryGetValue(unit.UniqueId, out var turnStartTime))
            {
                return true;
            }

            var currentTime = Game.Instance.TimeController.RealTime;
            var waitTime = TimeSpan.FromSeconds(SecondsToWaitAtStart);

            return currentTime >= turnStartTime + waitTime;
        }

        #endregion
    }

    /// <summary>
    /// Runs after a cast the game rejected or interrupted. Success keeps the turn going with a new plan;
    /// Failure (failure cap reached) ends the turn as the game's own tree would.
    /// </summary>
    public class CastFailedNode : TaskNode
    {
        public CastFailedNode() : base("CastFailedNode")
        {
        }

        protected override Status TickInternal(Blackboard blackboard)
            => TurnOrchestrator.Instance.NotifyCastFailed(blackboard.DecisionContext?.Unit as BaseUnitEntity)
                ? Status.Success : Status.Failure;
    }

    /// <summary>
    ///
    /// </summary>
    public class CompanionAIDecisionNode : TaskNode
    {
        public CompanionAIDecisionNode() : base("CompanionAIDecisionNode")
        {
        }

        protected override Status TickInternal(Blackboard blackboard)
        {
            var context = blackboard.DecisionContext;
            if (context == null)
            {
                Log.Engine.Warn("[CompanionAIDecisionNode] DecisionContext is null");
                return Status.Failure;
            }

            var unit = context.Unit;
            if (unit == null)
            {
                Log.Engine.Warn("[CompanionAIDecisionNode] Unit is null");
                return Status.Failure;
            }

            try
            {
                if (FamiliarAPI.IsFamiliar(unit))
                {
                    var master = FamiliarAPI.GetMaster(unit);
                    Log.Engine.Debug($"[CompanionAIDecisionNode] {unit.CharacterName}: Familiar unit - skipping (controlled by {master?.CharacterName ?? "master"})");
                    blackboard.IsFinishedTurn = true;
                    return Status.Success;
                }

                if (!CustomBehaviourTreePatch.IsActingEnabled(unit))
                {
                    return Status.Running;
                }

                var canActResult = CustomBehaviourTreePatch.CheckCanActInTurnBased(unit);
                if (canActResult == CustomBehaviourTreePatch.CanActCheckResult.Timeout)
                {
                    blackboard.IsFinishedTurn = true;
                    return Status.Success;
                }
                if (canActResult == CustomBehaviourTreePatch.CanActCheckResult.Waiting)
                {
                    return Status.Running;
                }

                if (!CombatAPI.IsCommandQueueEmpty(unit))
                {
                    return Status.Running;
                }

                if (blackboard.IsFinishedTurn)
                {
                    return Status.Success;
                }

                CustomBehaviourTreePatch.RecordDecisionNodeReached(unit.UniqueId);

                ExecutionResult result;
                MovementAPI.SetTickMoveVariants(unit,
                    context.UnitMoveVariants.IsZero ? null : context.UnitMoveVariants.cells);
                try
                {
                    result = TurnOrchestrator.Instance.ProcessTurn(unit);
                }
                finally
                {
                    MovementAPI.ClearTickMoveVariants();
                }

                switch (result.Type)
                {
                    case ResultType.CastAbility:
                        if (result.AllTargets != null && result.AllTargets.Count > 0)
                        {
                            //
                            //
                            //
                            var cmd = new UnitUseAbilityParams(result.Ability, result.Target);
                            cmd.AllTargets = result.AllTargets;
                            unit.Commands.Run(cmd);
                            Log.Engine.Info($"[CompanionAIDecisionNode] {unit.CharacterName}: Cast MultiTarget {result.Ability?.Name} ({result.AllTargets.Count} targets)");
                            return Status.Running;
                        }

                        if (FamiliarAbilities.IsMultiTargetFamiliarAbility(result.Ability))
                        {
                            Log.Engine.Error($"[CompanionAIDecisionNode] BLOCKED: MultiTarget ability {result.Ability.Name} without AllTargets! This ability requires 2 Point targets.");
                            return Status.Running;
                        }

                        context.Ability = result.Ability;
                        context.AbilityTarget = result.Target;
                        context.FoundBetterPlace = default;
                        Log.Engine.Info($"[CompanionAIDecisionNode] {unit.CharacterName}: Cast {result.Ability?.Name} -> {result.Target?.Entity}");
                        return Status.Success;

                    case ResultType.MoveTo:
                        if (result.Destination.HasValue)
                        {
                            if (SetupMovement(unit, result.Destination.Value, context))
                            {
                                try
                                {
                                    if (Kingmaker.Settings.SettingsRoot.Game.TurnBased.CameraScrollToCurrentUnit.GetValue())
                                    {
                                        Game.Instance.CameraController?.Follower?.Follow(unit);
                                    }
                                }
                                catch (Exception ex) { Log.Engine.Error(ex, $"[CustomBehaviourTree] Move camera follow failed"); }

                                Log.Engine.Info($"[CompanionAIDecisionNode] {unit.CharacterName}: Move to {result.Destination.Value}");
                                return Status.Success;
                            }
                            else
                            {
                                Log.Engine.Warn($"[CompanionAIDecisionNode] {unit.CharacterName}: Failed to setup movement");
                            }
                        }
                        if (TurnOrchestrator.Instance.NotifyMoveSetupFailed(unit))
                        {
                            return Status.Running;
                        }
                        blackboard.IsFinishedTurn = true;
                        return Status.Success;

                    case ResultType.EndTurn:
                        blackboard.IsFinishedTurn = true;
                        context.Ability = null;
                        context.AbilityTarget = null;
                        Log.Engine.Info($"[CompanionAIDecisionNode] {unit.CharacterName}: End turn - {result.Reason}");
                        return Status.Success;

                    case ResultType.Continue:
                        return Status.Running;

                    case ResultType.Waiting:
                        return Status.Running;

                    case ResultType.Failure:
                    default:
                        Log.Engine.Warn($"[CompanionAIDecisionNode] {unit.CharacterName}: Failure - {result.Reason}");
                        blackboard.IsFinishedTurn = true;
                        return Status.Success;
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[CompanionAIDecisionNode] {unit?.CharacterName}: Error - {ex.Message}");
                blackboard.IsFinishedTurn = true;
                return Status.Success;
            }
        }

        private bool SetupMovement(BaseUnitEntity unit, Vector3 destination, DecisionContext context)
        {
            context.FoundBetterPlace = default;

            try
            {
                if (context.UnitMoveVariants.IsZero)
                {
                    Log.Engine.Warn($"[CompanionAIDecisionNode] No move variants available");
                    return false;
                }

                var cells = context.UnitMoveVariants.cells;
                if (cells == null || cells.Count == 0)
                {
                    Log.Engine.Warn($"[CompanionAIDecisionNode] Move variants cells is empty");
                    return false;
                }

                var targetNode = destination.GetNearestNodeXZ() as CustomGridNodeBase;
                if (targetNode == null)
                {
                    Log.Engine.Warn($"[CompanionAIDecisionNode] Cannot find node for destination {destination}");
                    return false;
                }

                WarhammerPathAiCell bestCell = default;
                bool foundCell = false;
                float bestDistance = float.MaxValue;

                if (cells.TryGetValue(targetNode, out var exactCell) && exactCell.IsCanStand)
                {
                    bestCell = exactCell;
                    foundCell = true;
                }
                else
                {
                    float currentDistToDest = Vector3.Distance(unit.Position, destination);
                    var agent = unit.View?.MovementAgent;
                    if (agent != null)
                    {
                        try
                        {
                            var fullPath = TurnBasedPathfindingService.Instance.FindPathTB_Blocking(
                                agent, destination, limitRangeByActionPoints: false,
                                ignoreThreateningAreaCost: true);

                            if (fullPath != null && !fullPath.error && fullPath.path != null && fullPath.path.Count >= 2)
                            {
                                for (int i = fullPath.path.Count - 1; i >= 1; i--)
                                {
                                    if (cells.TryGetValue(fullPath.path[i], out var pathCell))
                                    {
                                        if (!pathCell.IsCanStand) continue;

                                        var pathNodeBase = fullPath.path[i] as CustomGridNodeBase;
                                        if (pathNodeBase != null)
                                        {
                                            float nodeDist = Vector3.Distance(pathNodeBase.Vector3Position, destination);
                                            if (nodeDist >= currentDistToDest)
                                            {
                                                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CompanionAIDecisionNode] A* step {i} skipped — not closer (dist={nodeDist:F1} >= current={currentDistToDest:F1})");
                                                continue;
                                            }
                                        }

                                        bestCell = pathCell;
                                        foundCell = true;
                                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[CompanionAIDecisionNode] A* path: found reachable node at step {i}/{fullPath.path.Count - 1}");
                                        break;
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CompanionAIDecisionNode] A* path error");
                        }
                    }

                    if (!foundCell)
                    {
                        foreach (var kvp in cells)
                        {
                            var node = kvp.Key as CustomGridNodeBase;
                            if (node == null) continue;

                            if (!kvp.Value.IsCanStand) continue;

                            float dist = Vector3.Distance(node.Vector3Position, destination);
                            if (dist < bestDistance)
                            {
                                bestDistance = dist;
                                bestCell = kvp.Value;
                                foundCell = true;
                            }
                        }
                    }
                }

                if (!foundCell)
                {
                    Log.Engine.Warn($"[CompanionAIDecisionNode] No reachable cell found for destination");
                    return false;
                }

                float availableMP = unit.CombatState?.ActionPointsBlue ?? 0f;
                if (bestCell.Length > availableMP)
                {
                    Log.Engine.Debug($"[CompanionAIDecisionNode] Trimming path (need {bestCell.Length:F1}, have {availableMP:F1})");

                    var trimmedCell = bestCell;
                    while (trimmedCell.Length > availableMP && trimmedCell.ParentNode != null)
                    {
                        if (cells.TryGetValue(trimmedCell.ParentNode, out var parentCell))
                        {
                            if (parentCell.Length < trimmedCell.Length)
                            {
                                trimmedCell = parentCell;
                            }
                            else
                            {
                                Log.Engine.Debug($"[CompanionAIDecisionNode] Parent path not shorter, stopping trim");
                                break;
                            }
                        }
                        else break;
                    }
                    bestCell = trimmedCell;
                }

                while (!bestCell.IsCanStand && bestCell.ParentNode != null
                       && cells.TryGetValue(bestCell.ParentNode, out var standableParent))
                {
                    bestCell = standableParent;
                }
                if (!bestCell.IsCanStand)
                {
                    Log.Engine.Warn($"[CompanionAIDecisionNode] No standable cell toward destination {destination}");
                    return false;
                }

                var currentNode = unit.Position.GetNearestNodeXZ();
                if (bestCell.Node == currentNode)
                {
                    Log.Engine.Debug($"[CompanionAIDecisionNode] Already at destination");
                    return false;
                }

                context.FoundBetterPlace = new DecisionContext.BetterPlace
                {
                    PathData = context.UnitMoveVariants,
                    BestCell = bestCell
                };

                Log.Engine.Info($"[CompanionAIDecisionNode] Movement setup complete - BestCell.Node={bestCell.Node}");
                return true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, "[CompanionAIDecisionNode] SetupMovement error");
                return false;
            }
        }
    }
}
