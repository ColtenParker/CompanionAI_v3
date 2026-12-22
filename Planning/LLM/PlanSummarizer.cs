using System.Collections.Generic;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    /// </summary>
    public static class PlanSummarizer
    {
        private static readonly StringBuilder _sb = new StringBuilder(256);

        private static readonly HashSet<string> _tempUsedAbilities = new HashSet<string>(8);

        public static string Summarize(TurnPlan plan, TurnStrategy strategy, Situation situation, string archetypeTag = null)
        {
            if (plan == null) return "(no plan)";

            _sb.Clear();

            if (!string.IsNullOrEmpty(archetypeTag))
                _sb.Append('[').Append(archetypeTag).Append("] ");

            string seqName = strategy != null ? strategy.Sequence.ToString() : plan.Priority.ToString();
            string focusName = situation?.BestTarget?.CharacterName;
            _sb.Append("Plan [").Append(seqName).Append(']');
            if (!string.IsNullOrEmpty(focusName))
                _sb.Append(" Focus ").Append(focusName);
            _sb.Append(": ");

            bool allowDuplicates = strategy != null && (
                strategy.PrioritizesKillSequence
                || strategy.Sequence == SequenceType.RnGChain
                || strategy.Sequence == SequenceType.BuffedRnGChain
                || strategy.Sequence == SequenceType.AoERnGChain
                || strategy.Sequence == SequenceType.BuffedRnGAoE);
            _tempUsedAbilities.Clear();

            IReadOnlyList<PlannedAction> actions = plan.AllActions;
            bool first = true;

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];

                if (action.Type == ActionType.EndTurn)
                    continue;

                string phrase = DescribeAction(action, strategy, situation);
                if (string.IsNullOrEmpty(phrase))
                    continue;

                //
                //
                bool isWeaponAttack = action.Ability?.Weapon != null;
                if (!allowDuplicates && action.Ability != null && !isWeaponAttack)
                {
                    string abilityName = CombatAPI.GetAbilityDisplayName(action.Ability);
                    string dedupKey = BuildDedupKey(abilityName, action);
                    if (!string.IsNullOrEmpty(abilityName) && !_tempUsedAbilities.Add(dedupKey))
                    {
                        phrase += " [dup:once-per-turn]";
                        string seqLabel = strategy != null ? strategy.Sequence.ToString() : "?";
                        string casterName = situation?.Unit?.CharacterName ?? "?";
                        string targetLabel = GetTargetName(action) ?? "?";
                        Log.Planning.Warn($"[PlanSummarizer] dup once-per-turn: {casterName} seq={seqLabel} ability={abilityName} target={targetLabel} — upstream Planner leak");
                    }
                }

                if (!first)
                    _sb.Append(" → ");
                _sb.Append(phrase);
                first = false;
            }

            if (first)
            {
                _sb.Append("End turn (no actions)");
            }

            return _sb.ToString();
        }

        private static string DescribeAction(PlannedAction action, TurnStrategy strategy, Situation situation)
        {
            string targetName = GetTargetName(action);
            string abilityName = CombatAPI.GetAbilityDisplayName(action.Ability);

            switch (action.Type)
            {
                case ActionType.Attack:
                    return DescribeAttack(action, abilityName, targetName, strategy, situation);

                case ActionType.Buff:
                    return action.Target?.Entity is BaseUnitEntity buffUnit && buffUnit != situation?.Unit
                        ? $"Buff {buffUnit.CharacterName ?? "ally"} with {abilityName}"
                        : $"Buff self with {abilityName}";

                case ActionType.Heal:
                    return DescribeHeal(action, abilityName, targetName);

                case ActionType.Move:
                    return DescribeMove(action);

                case ActionType.Debuff:
                    return $"Debuff {targetName} with {abilityName}";

                case ActionType.Support:
                    return $"Support {targetName} with {abilityName}";

                case ActionType.Reload:
                    return "Reload weapon";

                case ActionType.WeaponSwitch:
                    return $"Switch to weapon set {action.WeaponSetIndex}";

                case ActionType.Special:
                    return $"Use {abilityName} on {targetName}";

                default:
                    return null;
            }
        }

        private static string DescribeAttack(PlannedAction action, string abilityName, string targetName,
            TurnStrategy strategy, Situation situation)
        {
            bool isExpectedKill = false;
            if (strategy != null && strategy.PrioritizesKillSequence && strategy.ExpectedKills > 0)
            {
                var targetUnit = action.Target?.Entity as BaseUnitEntity;
                if (targetUnit != null && situation?.BestTarget != null
                    && targetUnit.UniqueId == situation.BestTarget.UniqueId)
                {
                    isExpectedKill = true;
                }
            }

            bool isAoE = action.AllTargets != null && action.AllTargets.Count > 1;
            if (!isAoE && action.Ability != null)
            {
                var target = action.Target;
                if (target != null && target.Entity == null && target.Point != default)
                    isAoE = true;
            }

            string suffix = isExpectedKill ? " (expected kill)"
                          : isAoE ? " (AoE)"
                          : "";

            return $"Attack {targetName} with {abilityName}{suffix}";
        }

        private static string DescribeHeal(PlannedAction action, string abilityName, string targetName)
        {
            var targetUnit = action.Target?.Entity as BaseUnitEntity;
            if (targetUnit != null)
            {
                float hpPct = targetUnit.Health.HitPointsLeft * 100f / targetUnit.Health.MaxHitPoints;
                return $"Heal {targetName} with {abilityName} ({hpPct:F0}% HP)";
            }
            return $"Heal {targetName} with {abilityName}";
        }

        private static string DescribeMove(PlannedAction action)
        {
            string reason = action.Reason ?? "";
            string lowerReason = reason.ToLowerInvariant();

            if (lowerReason.Contains("retreat") || lowerReason.Contains("safety") || lowerReason.Contains("safe"))
                return "Retreat to safety";
            if (lowerReason.Contains("engage") || lowerReason.Contains("gap") || lowerReason.Contains("close"))
                return "Move to engage";
            if (lowerReason.Contains("cover"))
                return "Move to cover";
            if (lowerReason.Contains("flank"))
                return "Flank enemy";

            if (reason.Length > 0 && reason.Length <= 40)
                return $"Move ({reason})";

            return "Move to position";
        }

        private static string GetTargetName(PlannedAction action)
        {
            if (action.Target == null) return "target";

            var unit = action.Target.Entity as BaseUnitEntity;
            if (unit != null)
                return unit.CharacterName ?? "unit";

            return "area";
        }

        private static string BuildDedupKey(string abilityName, PlannedAction action)
        {
            if (action?.Target == null) return abilityName + ":self";

            var unit = action.Target.Entity as BaseUnitEntity;
            if (unit != null)
                return abilityName + ":" + (unit.UniqueId ?? unit.CharacterName ?? "unit");

            var p = action.Target.Point;
            return abilityName + ":pt(" + p.x.ToString("F1") + "," + p.z.ToString("F1") + ")";
        }
    }
}
