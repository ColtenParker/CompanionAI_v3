using System;
using UnityEngine;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.UI;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Diagnostics
{
    public static class TacticalNarrator
    {
        public static bool IsEnabled => ModSettings.Instance?.EnableDecisionOverlay ?? false;

        public enum SpeechCategory
        {
            Emergency,
            Retreat,
            KillTarget,
            Attack,
            AoE,
            Support,
            EndTurn
        }

        public static void Narrate(BaseUnitEntity unit, TurnPlan plan, Situation situation, TurnStrategy strategy)
        {
            if (!IsEnabled) return;
            if (unit == null || plan == null || situation == null) return;

            try
            {
                var category = DetermineCategory(plan, situation, strategy);

                var companionId = CompanionDialogue.IdentifyCompanion(unit);
                string companionKey = companionId.ToString();

                var lines = TacticalDialogueDB.GetLines(category, companionKey, situation);
                if (lines == null || lines.Length == 0) return;

                Color nameColor = GetCompanionColor(companionId);

                TacticalOverlayUI.Show(unit.CharacterName, lines, nameColor, 5f);

                string summary = string.Join(" | ", lines);
                CombatReportCollector.Instance.LogPhase(
                    $"[Narrator] {unit.CharacterName} ({category}): {summary}");

                Log.Diagnostics.Debug($"[TacticalNarrator] {unit.CharacterName}: category={category}, lines={lines.Length}");
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Error($"[TacticalNarrator] Error: {ex.Message}");
            }
        }

        public static void OnTurnEnd()
        {
            TacticalOverlayUI.Hide();
        }

        public static void OnCombatEnd()
        {
            TacticalOverlayUI.Hide();
            TacticalDialogueDB.ResetHistory();
        }

        /// <summary>
        /// Priority order: Emergency > Retreat > KillTarget > AoE > Support > Attack > EndTurn
        /// </summary>
        private static SpeechCategory DetermineCategory(TurnPlan plan, Situation situation, TurnStrategy strategy)
        {
            var priority = plan.Priority;

            if (priority == TurnPriority.Emergency || priority == TurnPriority.Critical)
                return SpeechCategory.Emergency;

            // Retreat
            if (priority == TurnPriority.Retreat)
                return SpeechCategory.Retreat;

            if (situation.CanKillBestTarget)
                return SpeechCategory.KillTarget;

            if (strategy != null)
            {
                var seqType = strategy.Sequence;
                if (seqType == SequenceType.AoEFocus ||
                    seqType == SequenceType.BuffedAoE ||
                    seqType == SequenceType.AoERnGChain ||
                    seqType == SequenceType.BuffedRnGAoE)
                    return SpeechCategory.AoE;
            }

            if (priority == TurnPriority.Support || priority == TurnPriority.BuffedAttack)
            {
                if (plan.AllActions != null)
                {
                    foreach (var action in plan.AllActions)
                    {
                        if (action.Type == ActionType.Heal || action.Type == ActionType.Support)
                            return SpeechCategory.Support;
                    }
                }
                if (priority == TurnPriority.BuffedAttack)
                    return SpeechCategory.Attack;
                return SpeechCategory.Support;
            }

            if (priority == TurnPriority.DirectAttack || priority == TurnPriority.MoveAndAttack ||
                priority == TurnPriority.Reload)
                return SpeechCategory.Attack;

            // EndTurn
            if (priority == TurnPriority.EndTurn)
                return SpeechCategory.EndTurn;

            return SpeechCategory.Attack;
        }

        private static Color GetCompanionColor(CompanionDialogue.CompanionId id)
        {
            switch (id)
            {
                case CompanionDialogue.CompanionId.Abelard:   return HexColor("FFD700");
                case CompanionDialogue.CompanionId.Heinrix:   return HexColor("B0C4DE");
                case CompanionDialogue.CompanionId.Argenta:   return HexColor("FF8C42");
                case CompanionDialogue.CompanionId.Pasqal:    return HexColor("90EE90");
                case CompanionDialogue.CompanionId.Idira:     return HexColor("DDA0DD");
                case CompanionDialogue.CompanionId.Cassia:    return HexColor("FFB6C1");
                case CompanionDialogue.CompanionId.Yrliet:    return HexColor("E0FFFF");
                case CompanionDialogue.CompanionId.Jae:       return HexColor("FFEC8B");
                case CompanionDialogue.CompanionId.Marazhai:  return HexColor("FF6B6B");
                case CompanionDialogue.CompanionId.Ulfar:     return HexColor("87CEEB");
                case CompanionDialogue.CompanionId.Kibellah:  return HexColor("C9A0DC");
                case CompanionDialogue.CompanionId.Solomorne: return HexColor("C0C0C0");
                default: return Color.white;
            }
        }

        private static Color HexColor(string hex)
        {
            if (ColorUtility.TryParseHtmlString("#" + hex, out Color c))
                return c;
            return Color.white;
        }
    }
}
