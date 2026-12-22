using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Kingmaker.AI;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using UnityEngine;
using Warhammer.SpaceCombat.AI;
using Warhammer.SpaceCombat.AI.BehaviourTrees;
using Kingmaker.Pathfinding;
using CompanionAI_v3.Core;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    ///
    ///
    /// </summary>
    [HarmonyPatch]
    public static class ShipAIPatch
    {
        #region Patch 1: CalculateDestinationScore

        [HarmonyPatch(typeof(TaskNodeFindBestTrajectory), "CalculateDestinationScore")]
        [HarmonyPrefix]
        public static bool CalculateDestinationScore_Prefix(
            DecisionContext context, Vector3 destination, ref float __result)
        {
            if (context?.Unit?.Brain?.Blueprint is BlueprintStarshipBrain)
                return true;

            if (!TurnOrchestrator.IsShipAIDelegated(context?.Unit as BaseUnitEntity))
                return true;

            __result = CalculateDefaultDestinationScore(context, destination);
            return false;
        }

        #endregion

        #region Patch 2: CalculateTrajectoryScore

        [HarmonyPatch(typeof(TaskNodeFindBestTrajectory), "CalculateTrajectoryScore")]
        [HarmonyPrefix]
        public static bool CalculateTrajectoryScore_Prefix(
            SpaceCombatDecisionContext context,
            HashSet<ShipPath.DirectionalPathNode> reachableTiles,
            ShipPath.DirectionalPathNode targetNode,
            ref float __result)
        {
            if (context?.Unit?.Brain?.Blueprint is BlueprintStarshipBrain)
                return true;

            if (!TurnOrchestrator.IsShipAIDelegated(context?.Unit as BaseUnitEntity))
                return true;

            float destScore = CalculateDefaultDestinationScore(
                context, targetNode.node.Vector3Position);

            var maxAbilityValues = new Dictionary<BlueprintAbility, int>();
            for (var node = targetNode; node != null; node = node.parent)
            {
                foreach (var ability in context.Unit.Abilities.RawFacts)
                {
                    int value = context.AbilityValueCache.GetValue(node, ability);
                    int existing;
                    if (!maxAbilityValues.TryGetValue(ability.Blueprint, out existing)
                        || existing < value)
                    {
                        maxAbilityValues[ability.Blueprint] = value;
                    }
                }
            }
            int totalAbilityValue = maxAbilityValues.Values.Sum();

            __result = destScore + (float)totalAbilityValue;
            return false;
        }

        #endregion

        #region Patch 3: GetAbilityValue

        [HarmonyPatch(typeof(PartUnitBrain), nameof(PartUnitBrain.GetAbilityValue))]
        [HarmonyPostfix]
        public static void GetAbilityValue_Postfix(PartUnitBrain __instance, ref int __result)
        {
            if (__result != 0) return;
            if (!TurnOrchestrator.IsShipAIDelegated(__instance.Owner as BaseUnitEntity)) return;

            __result = 1;
        }

        #endregion

        #region Helper Methods

        private static float CalculateDefaultDestinationScore(
            DecisionContext context, Vector3 destination)
        {
            if (context?.Enemies == null || context.Enemies.Count == 0)
                return 0f;

            int minDist = int.MaxValue;
            foreach (var enemy in context.Enemies)
            {
                var starship = enemy.Entity as StarshipEntity;
                if (starship != null && !starship.Blueprint.IsSoftUnit)
                {
                    int dist = starship.DistanceToInCells(destination);
                    if (dist < minDist) minDist = dist;
                }
            }

            if (minDist == int.MaxValue) return 0f;

            const float desiredDistance = 3f;
            return 0.95f / (1f + Math.Abs((float)minDist - desiredDistance));
        }

        #endregion
    }
}
