using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using Kingmaker.AI;
using Kingmaker.AI.BehaviourTrees.Nodes;
using Kingmaker.EntitySystem.Entities;
using Pathfinding;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    /// </summary>
    public static class EnemyMoveCache
    {
        private static readonly Dictionary<BaseUnitEntity, List<GraphNode>> _cache
            = new Dictionary<BaseUnitEntity, List<GraphNode>>();
        private static readonly object _lock = new object();

        public static void Store(BaseUnitEntity enemy, List<GraphNode> moves)
        {
            if (enemy == null || moves == null) return;
            lock (_lock)
            {
                _cache[enemy] = new List<GraphNode>(moves);
            }
        }

        public static List<GraphNode> Get(BaseUnitEntity enemy)
        {
            if (enemy == null) return null;
            lock (_lock)
            {
                return _cache.TryGetValue(enemy, out var list) ? list : null;
            }
        }

        public static int Count
        {
            get { lock (_lock) return _cache.Count; }
        }

        public static void Clear()
        {
            lock (_lock) _cache.Clear();
        }
    }

    [HarmonyPatch]
    public static class EnemyMoveCachePatch
    {
        [HarmonyPatch(typeof(AsyncTaskNodeInitializeDecisionContext), "AsyncUpdateEnemyMoveVariants")]
        [HarmonyPostfix]
        public static void AsyncUpdateEnemyMoveVariants_Postfix(TargetInfo enemy, ref Task __result)
        {
            if (__result == null || enemy == null) return;
            var originalTask = __result;
            __result = CaptureAfterCompletion(originalTask, enemy);
        }

        private static async Task CaptureAfterCompletion(Task original, TargetInfo enemy)
        {
            await original;
            try
            {
                if (enemy?.Entity is BaseUnitEntity bue
                    && enemy.AiConsideredMoveVariants != null
                    && enemy.AiConsideredMoveVariants.Count > 0)
                {
                    EnemyMoveCache.Store(bue, enemy.AiConsideredMoveVariants);
                    if (Main.IsDebugEnabled)
                        Log.Engine.Debug($"[EnemyMoveCache] Captured {enemy.AiConsideredMoveVariants.Count} nodes for {bue.CharacterName}");
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Warn($"[EnemyMoveCache] Postfix capture failed: {ex.Message}");
            }
        }
    }
}
