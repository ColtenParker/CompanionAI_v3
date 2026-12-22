// Planning/LLM/InitiativeTracker.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    ///
    ///
    ///
    /// </summary>
    public static class InitiativeTracker
    {
        public static Dictionary<BaseUnitEntity, int> GetEnemiesBeforeNextTurn(BaseUnitEntity self)
        {
            var result = new Dictionary<BaseUnitEntity, int>();

            if (self == null) return result;

            try
            {
                var turnController = Game.Instance?.TurnController;
                if (turnController == null) return result;

                var currentEnumerable = turnController.UnitsAndSquadsByInitiativeForCurrentTurn;
                var nextEnumerable = turnController.UnitsAndSquadsByInitiativeForNextTurn;

                int counter = 1;

                // Filter to real units — skips UnitSquad containers, InitiativePlaceholderEntity, etc.
                if (currentEnumerable != null)
                {
                    var current = currentEnumerable.OfType<BaseUnitEntity>().ToList();

                    int selfIdx = current.IndexOf(self);
                    int startIdx = (selfIdx >= 0) ? selfIdx + 1 : 0;

                    for (int i = startIdx; i < current.Count; i++)
                    {
                        if (IsEnemy(current[i], self))
                        {
                            result[current[i]] = counter++;
                        }
                    }
                }

                if (nextEnumerable != null)
                {
                    foreach (var entity in nextEnumerable)
                    {
                        if (entity is BaseUnitEntity unit && IsEnemy(unit, self))
                        {
                            if (!result.ContainsKey(unit))
                            {
                                result[unit] = counter++;
                            }
                        }
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[InitiativeTracker] Failed");
                return new Dictionary<BaseUnitEntity, int>();
            }
        }

        private static bool IsEnemy(BaseUnitEntity candidate, BaseUnitEntity self)
        {
            if (candidate == null || self == null) return false;
            if (candidate == self) return false;
            try
            {
                return candidate.IsEnemy(self);
            }
            catch
            {
                return false;
            }
        }
    }
}
