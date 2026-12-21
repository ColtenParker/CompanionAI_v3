using System.Collections.Generic;
using System.Linq;
using CompanionAI_v3.Diagnostics.Models;

namespace CompanionAI_v3.Diagnostics
{
    public static class IssueDetector
    {
        public static List<DetectedIssue> Detect(TurnDecisionLog log)
        {
            var issues = new List<DetectedIssue>();
            if (log == null) return issues;

            if (log.EndAP >= 1.5f)
            {
                bool noMovePossible = log.HittableEnemyCount == 0 && log.EndMP <= 0f;
                bool noTargetsAndEndedTurn = log.HittableEnemyCount == 0 && log.PlanPriority == "EndTurn";
                if (!noMovePossible && !noTargetsAndEndedTurn)
                {
                    issues.Add(new DetectedIssue
                    {
                        Round = log.Round,
                        Unit = log.UnitName,
                        Type = "AP_WASTE",
                        Detail = $"{log.EndAP:F1} AP unused (started with {log.StartAP:F1})"
                    });
                }
            }

            if (log.Results != null)
            {
                var failures = log.Results
                    .Where(r => !r.Success && r.Detail != "Continue to next action")
                    .ToList();
                if (failures.Count > 0)
                {
                    var failDetails = string.Join(", ", failures.Select(r => r.Action));
                    issues.Add(new DetectedIssue
                    {
                        Round = log.Round,
                        Unit = log.UnitName,
                        Type = "EXECUTION_FAILURE",
                        Detail = $"{failures.Count} failed: {failDetails}"
                    });
                }
            }

            if (log.HP < 40f && log.PlannedActions != null)
            {
                bool healPlanned = log.PlannedActions.Any(a => a.Type == "Heal");
                bool healReceived = log.Results?.Any(r =>
                    r.Action != null && r.Action.Contains("Heal") && r.Success) ?? false;

                if (!healPlanned && !healReceived)
                {
                    issues.Add(new DetectedIssue
                    {
                        Round = log.Round,
                        Unit = log.UnitName,
                        Type = "LOW_HP_NO_HEAL",
                        Detail = $"HP {log.HP:F0}% - no heal planned or received"
                    });
                }
            }

            if (log.HittableEnemyCount == 0 && log.StartAP >= 2f)
            {
                bool hasAttack = log.PlannedActions?.Any(a => a.Type == "Attack") ?? false;
                bool hasSuccessfulAction = log.Results?.Any(r => r.Success) ?? false;
                if (!hasAttack && !hasSuccessfulAction)
                {
                    issues.Add(new DetectedIssue
                    {
                        Round = log.Round,
                        Unit = log.UnitName,
                        Type = "NO_HITTABLE_TARGETS",
                        Detail = $"Had {log.StartAP:F1} AP but 0 hittable enemies and no useful actions taken"
                    });
                }
            }

            if (log.PlannedActions != null && log.EndAP >= 1f && log.HittableEnemyCount > 0)
            {
                int moveIdx = log.PlannedActions.FindIndex(a => a.Type == "Move");
                if (moveIdx >= 0)
                {
                    bool hasAttackAfterMove = log.PlannedActions
                        .Skip(moveIdx + 1)
                        .Any(a => a.Type == "Attack");

                    if (!hasAttackAfterMove)
                    {
                        issues.Add(new DetectedIssue
                        {
                            Round = log.Round,
                            Unit = log.UnitName,
                            Type = "MOVE_NO_ATTACK",
                            Detail = $"Moved but no attack after ({log.EndAP:F1} AP remaining)"
                        });
                    }
                }
            }

            if (log.TeamConfidence < 0.2f)
            {
                issues.Add(new DetectedIssue
                {
                    Round = log.Round,
                    Unit = log.UnitName,
                    Type = "CRITICAL_CONFIDENCE",
                    Detail = $"Team confidence {log.TeamConfidence:F2} (critical)"
                });
            }

            return issues;
        }
    }
}
