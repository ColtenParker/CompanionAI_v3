using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Pathfinding;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public class PredictedEnemyMoves
    {
        private readonly List<BaseUnitEntity> _trackedEnemies;

        private PredictedEnemyMoves(List<BaseUnitEntity> enemies)
        {
            _trackedEnemies = enemies;
        }

        public static PredictedEnemyMoves Compute(List<BaseUnitEntity> enemies)
        {
            var result = new PredictedEnemyMoves(enemies);

            int total = enemies?.Count ?? 0;
            int hits = 0;
            if (enemies != null)
            {
                foreach (var e in enemies)
                {
                    if (EnemyMoveCache.Get(e) != null) hits++;
                }
            }

            if (total > 0 && hits < total)
            {
                int round = -1;
                try { round = Kingmaker.Game.Instance?.TurnController?.CombatRound ?? -1; }
                catch { }

                Log.Analysis.Info($"[PredictedMoves] R{round}: {hits}/{total} enemies have predicted moves — " +
                    $"{total - hits} uncached (their cover/exposure judged from current position only)");
            }
            else if (Main.IsDebugEnabled)
            {
                Log.Analysis.Debug($"[PredictedMoves] Cache query: {hits}/{total} enemies have cached moves (total cache size: {EnemyMoveCache.Count})");
            }
            return result;
        }

        public List<GraphNode> GetMovesFor(BaseUnitEntity enemy)
        {
            return EnemyMoveCache.Get(enemy);
        }

        public int EnemyCount
        {
            get
            {
                if (_trackedEnemies == null) return 0;
                int n = 0;
                foreach (var e in _trackedEnemies)
                {
                    if (EnemyMoveCache.Get(e) != null) n++;
                }
                return n;
            }
        }
    }
}
