using System;
using System.Collections.Generic;

namespace CompanionAI_v3.Diagnostics.Models
{
    public class CombatReport
    {
        public string CombatId { get; set; }           // "20260225_143000"
        public DateTime Timestamp { get; set; }
        public int TotalRounds { get; set; }
        public string Result { get; set; } = "Ongoing"; // "Victory", "Defeat", "Ongoing"

        public List<string> Party { get; set; } = new List<string>();
        public List<string> InitialEnemies { get; set; } = new List<string>();

        public List<TurnDecisionLog> Turns { get; set; } = new List<TurnDecisionLog>();

        public List<DetectedIssue> FlaggedIssues { get; set; } = new List<DetectedIssue>();
    }

    public class DetectedIssue
    {
        public int Round { get; set; }
        public string Unit { get; set; }
        public string Type { get; set; }
        public string Detail { get; set; }
    }
}
