using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    public static class CompanionDialogue
    {
        #region Enums

        public enum CompanionId
        {
            Unknown,
            Abelard,
            Heinrix,
            Argenta,
            Pasqal,
            Idira,
            Cassia,
            Yrliet,
            Jae,
            Marazhai,
            Ulfar,
            Kibellah,   // DLC
            Solomorne   // DLC
        }

        public enum SpeechCategory
        {
            Attack,
            MoveAndAttack,
            Heal,
            Buff,
            Support,
            Retreat,
            Reload,
            Taunt,
            EndTurn,  // Silent — no speech
            Victory
        }

        #endregion

        #region Character Identification

        private static readonly (string pattern, CompanionId id)[] CompanionPatterns = new[]
        {
            ("Abelard",   CompanionId.Abelard),
            ("Heinrix",   CompanionId.Heinrix),
            ("Argenta",   CompanionId.Argenta),
            ("Pascal",    CompanionId.Pasqal),
            ("Idira",     CompanionId.Idira),
            ("Cassia",    CompanionId.Cassia),
            ("Yrliet",    CompanionId.Yrliet),
            ("Jae",       CompanionId.Jae),
            ("Marazhai",  CompanionId.Marazhai),
            ("Ulfar",     CompanionId.Ulfar),
            ("Kibellah",  CompanionId.Kibellah),
            ("Solomorne", CompanionId.Solomorne),
        };

        private static readonly Dictionary<string, CompanionId> _companionCache
            = new Dictionary<string, CompanionId>();

        public static CompanionId IdentifyCompanion(BaseUnitEntity unit)
        {
            if (unit == null) return CompanionId.Unknown;

            string unitId = unit.UniqueId;
            if (_companionCache.TryGetValue(unitId, out var cached))
                return cached;

            string bpName = unit.Blueprint?.name ?? "";
            CompanionId result = CompanionId.Unknown;

            for (int i = 0; i < CompanionPatterns.Length; i++)
            {
                if (bpName.IndexOf(CompanionPatterns[i].pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result = CompanionPatterns[i].id;
                    break;
                }
            }

            if (result == CompanionId.Unknown)
                Log.Persistence.Debug($"[Speech] Unknown companion: CharName=\"{unit.CharacterName}\", Blueprint=\"{bpName}\"");
            else
                Log.Persistence.Debug($"[Speech] Identified: CharName=\"{unit.CharacterName}\", Blueprint=\"{bpName}\" → {result}");

            _companionCache[unitId] = result;
            return result;
        }

        #endregion

        #region Speech Category Determination

        public static SpeechCategory DetermineSpeechCategory(TurnPlan plan)
        {
            if (plan == null) return SpeechCategory.EndTurn;

            var priority = plan.Priority;
            var firstAction = plan.PeekNextAction();
            var firstType = firstAction?.Type ?? ActionType.EndTurn;

            switch (priority)
            {
                case TurnPriority.Emergency:
                    return SpeechCategory.Heal;
                case TurnPriority.Retreat:
                    return SpeechCategory.Retreat;
                case TurnPriority.Reload:
                    return SpeechCategory.Reload;
                case TurnPriority.EndTurn:
                    return SpeechCategory.EndTurn;
            }

            switch (firstType)
            {
                case ActionType.Heal:
                    return SpeechCategory.Heal;
                case ActionType.Buff:
                    if (firstAction?.Ability != null)
                    {
                        string abilityName = firstAction.Ability.Blueprint?.name ?? "";
                        if (abilityName.IndexOf("Taunt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            abilityName.IndexOf("Provoke", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return SpeechCategory.Taunt;
                        }
                    }
                    return SpeechCategory.Buff;
                case ActionType.Support:
                    return SpeechCategory.Support;
                case ActionType.EndTurn:
                    return SpeechCategory.EndTurn;
            }

            switch (priority)
            {
                case TurnPriority.Critical:
                    return SpeechCategory.Buff;
                case TurnPriority.BuffedAttack:
                    return SpeechCategory.Buff;
                case TurnPriority.MoveAndAttack:
                    return SpeechCategory.MoveAndAttack;
                case TurnPriority.DirectAttack:
                    return SpeechCategory.Attack;
                case TurnPriority.Support:
                    return SpeechCategory.Support;
            }

            return firstType == ActionType.Attack ? SpeechCategory.Attack : SpeechCategory.EndTurn;
        }

        #endregion

        #region Random Selection (No-Repeat)

        private static readonly Dictionary<(string, SpeechCategory), int> _lastUsedIndex
            = new Dictionary<(string, SpeechCategory), int>();

        private static readonly System.Random _rng = new System.Random();

        private static string SelectLine(string unitId, SpeechCategory category, string[] lines)
        {
            if (lines.Length == 1) return lines[0];

            var key = (unitId, category);
            _lastUsedIndex.TryGetValue(key, out int lastIdx);

            int idx;
            if (lines.Length == 2)
            {
                idx = (lastIdx == 0) ? 1 : 0;
            }
            else
            {
                do { idx = _rng.Next(lines.Length); } while (idx == lastIdx);
            }

            _lastUsedIndex[key] = idx;
            return lines[idx];
        }

        #endregion

        #region Placeholder Substitution

        private static string SubstitutePlaceholders(string line, TurnPlan plan, BaseUnitEntity speaker)
        {
            if (line.IndexOf("[target]", StringComparison.Ordinal) >= 0)
            {
                string targetName = FindTargetName(plan);
                line = line.Replace("[target]", targetName);
            }

            if (line.IndexOf("[ally]", StringComparison.Ordinal) >= 0)
            {
                string allyName = FindAllyName(plan, speaker);
                line = line.Replace("[ally]", allyName);
            }

            return line;
        }

        private static string FindTargetName(TurnPlan plan)
        {
            var allActions = plan.AllActions;
            for (int i = 0; i < allActions.Count; i++)
            {
                var action = allActions[i];
                if ((action.Type == ActionType.Attack || action.Type == ActionType.Debuff)
                    && action.Target?.Entity is BaseUnitEntity target)
                {
                    return target.CharacterName;
                }
            }
            return "the enemy";
        }

        private static string FindAllyName(TurnPlan plan, BaseUnitEntity speaker)
        {
            var allActions = plan.AllActions;
            for (int i = 0; i < allActions.Count; i++)
            {
                var action = allActions[i];
                if ((action.Type == ActionType.Heal || action.Type == ActionType.Support
                     || action.Type == ActionType.Buff)
                    && action.Target?.Entity is BaseUnitEntity ally
                    && ally.UniqueId != speaker.UniqueId)
                {
                    return ally.CharacterName;
                }
            }
            return "ally";
        }

        #endregion

        #region Spam Prevention

        private static readonly Dictionary<string, HashSet<SpeechCategory>> _spokenThisTurn
            = new Dictionary<string, HashSet<SpeechCategory>>();

        public static void ClearForUnit(string unitId)
        {
            _spokenThisTurn.Remove(unitId);
        }

        public static void ClearAll()
        {
            _spokenThisTurn.Clear();
            _companionCache.Clear();
            _lastUsedIndex.Clear();
        }

        #endregion

        #region Character Colors

        private static readonly Color AISpeechNameColor = new Color(0.5f, 0.9f, 1.0f);  // #80E5FF

        private static readonly Dictionary<CompanionId, string> CompanionTextColors
            = new Dictionary<CompanionId, string>
        {
            [CompanionId.Abelard]   = "#FFD700",
            [CompanionId.Heinrix]   = "#B0C4DE",
            [CompanionId.Argenta]   = "#FF8C42",
            [CompanionId.Pasqal]    = "#90EE90",
            [CompanionId.Idira]     = "#DDA0DD",
            [CompanionId.Cassia]    = "#FFB6C1",
            [CompanionId.Yrliet]    = "#E0FFFF",
            [CompanionId.Jae]       = "#FFEC8B",
            [CompanionId.Marazhai]  = "#FF6B6B",
            [CompanionId.Ulfar]     = "#87CEEB",
            [CompanionId.Kibellah]  = "#C9A0DC",
            [CompanionId.Solomorne] = "#C0C0C0",
            [CompanionId.Unknown]   = "#FFFFFF",
        };

        private static string ApplyCharacterColor(string text, CompanionId companion)
        {
            if (!CompanionTextColors.TryGetValue(companion, out string colorHex))
                colorHex = "#FFFFFF";

            if (colorHex == "#FFFFFF") return text;

            return $"<color={colorHex}>{text}</color>";
        }

        #endregion

        #region Main Entry Point

        /// <summary>
        /// Non-blocking, fire-and-forget via BarkPlayer.Bark()
        /// </summary>
        public static void AnnouncePlan(BaseUnitEntity unit, TurnPlan plan)
        {
            if (!ModSettings.Instance?.EnableAISpeech ?? false) return;
            if (unit == null || plan == null) return;

            var category = DetermineSpeechCategory(plan);
            if (category == SpeechCategory.EndTurn) return;

            string unitId = unit.UniqueId;
            if (!_spokenThisTurn.TryGetValue(unitId, out var spoken))
            {
                spoken = new HashSet<SpeechCategory>();
                _spokenThisTurn[unitId] = spoken;
            }
            if (spoken.Contains(category)) return;
            spoken.Add(category);

            var companion = IdentifyCompanion(unit);

            string[] lines = GetLines(companion, category);
            if (lines == null || lines.Length == 0) return;

            string line = SelectLine(unitId, category, lines);

            line = SubstitutePlaceholders(line, plan, unit);

            float duration = Mathf.Clamp(line.Length * 0.06f, 2.5f, 5f);

            string coloredLine = ApplyCharacterColor(line, companion);

            // 10. BarkPlayer.Bark()
            try
            {
                Kingmaker.Code.UI.MVVM.VM.Bark.BarkPlayer.Bark(
                    unit, coloredLine, duration,
                    voiceOver: null, interactUser: null, synced: true,
                    overrideName: null, overrideNameColor: AISpeechNameColor);
                Log.Persistence.Debug($"[Speech] {unit.CharacterName} ({companion}): \"{line}\" [{category}]");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[Speech] Bark failed for {unit.CharacterName}");
            }
        }

        private static string[] GetLines(CompanionId companion, SpeechCategory category)
        {
            var db = DialogueLocalization.GetDatabase(Localization.CurrentLanguage);

            if (db.TryGetValue(companion, out var categories))
            {
                if (categories.TryGetValue(category, out var lines))
                    return lines;
            }
            if (companion != CompanionId.Unknown && db.TryGetValue(CompanionId.Unknown, out var defaultCats))
            {
                if (defaultCats.TryGetValue(category, out var defaultLines))
                    return defaultLines;
            }
            if (Localization.CurrentLanguage != Language.English)
            {
                var enDb = DialogueLocalization.GetDatabase(Language.English);
                if (enDb.TryGetValue(companion, out var enCats))
                {
                    if (enCats.TryGetValue(category, out var enLines))
                        return enLines;
                }
                if (companion != CompanionId.Unknown && enDb.TryGetValue(CompanionId.Unknown, out var enDefault))
                {
                    if (enDefault.TryGetValue(category, out var enDefaultLines))
                        return enDefaultLines;
                }
            }
            return null;
        }

        #endregion

        #region Victory Bark (v3.9.80)

        public static void AnnounceVictory(List<BaseUnitEntity> consciousParty)
        {
            if (!(ModSettings.Instance?.EnableVictoryBark ?? false)) return;
            if (consciousParty == null || consciousParty.Count == 0) return;

            var speaker = SelectVictorySpeaker(consciousParty);
            if (speaker == null) return;

            var companion = IdentifyCompanion(speaker);
            string[] lines = GetLines(companion, SpeechCategory.Victory);
            if (lines == null || lines.Length == 0) return;

            string line = SelectLine(speaker.UniqueId, SpeechCategory.Victory, lines);
            float duration = Mathf.Clamp(line.Length * 0.06f, 3f, 5f);
            string coloredLine = ApplyCharacterColor(line, companion);

            try
            {
                Kingmaker.Code.UI.MVVM.VM.Bark.BarkPlayer.Bark(
                    speaker, coloredLine, duration,
                    voiceOver: null, interactUser: null, synced: true,
                    overrideName: null, overrideNameColor: AISpeechNameColor);
                Log.Persistence.Info($"[Speech] Victory bark: {speaker.CharacterName} ({companion}): \"{line}\"");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[Speech] Victory bark failed");
            }
        }

        private static BaseUnitEntity SelectVictorySpeaker(List<BaseUnitEntity> party)
        {
            var candidates = new List<BaseUnitEntity>();
            for (int i = 0; i < party.Count; i++)
            {
                if (party[i].IsPlayerFaction && !party[i].IsMainCharacter)
                    candidates.Add(party[i]);
            }
            if (candidates.Count == 0)
                candidates.AddRange(party);

            return candidates[_rng.Next(candidates.Count)];
        }

        #endregion

    }
}
