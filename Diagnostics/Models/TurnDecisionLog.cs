using System.Collections.Generic;
using Newtonsoft.Json;

namespace CompanionAI_v3.Diagnostics.Models
{
    public class TurnDecisionLog
    {
        public string UnitName { get; set; }
        public string UnitId { get; set; }
        public string Role { get; set; }       // "Tank", "DPS", "Support", "Overseer"
        public int Round { get; set; }

        public float HP { get; set; }
        public float StartAP { get; set; }
        public float StartMP { get; set; }
        public float TeamConfidence { get; set; }
        public string Tactic { get; set; }     // "Attack", "Defend", "Retreat"

        public string PlanReason { get; set; }     // "Support -> Buff -> Move -> Attack"
        public string PlanPriority { get; set; }
        public List<PlannedActionLog> PlannedActions { get; set; } = new List<PlannedActionLog>();

        public List<string> Phases { get; set; } = new List<string>();

        public List<ExecutionResultLog> Results { get; set; } = new List<ExecutionResultLog>();

        public float EndAP { get; set; }
        public float EndMP { get; set; }

        public List<string> Issues { get; set; } = new List<string>();

        [JsonIgnore]
        public int HittableEnemyCount { get; set; }
    }

    public class PlannedActionLog
    {
        public string Type { get; set; }
        public string Ability { get; set; }
        public string Target { get; set; }
        public float APCost { get; set; }
    }

    public class ExecutionResultLog
    {
        public string Action { get; set; }     // "HeavyStrike → Cultist"
        public bool Success { get; set; }
        public string Detail { get; set; }
    }
}
