// Planning/LLM/CompactBattlefieldEncoder.cs
using System.Collections.Generic;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.MachineSpirit.Knowledge;

namespace CompanionAI_v3.Planning.LLM
{
    /// <summary>
    ///
    /// U:Argenta,DPS,HP85,AP4,MP10,Wpn:Bolter/12
    /// A:Abelard,Tank,HP93,d5|Heinrix,Sup,HP25!,d3
    /// E:0:Psyker,HP40,d5,HI|1:Cult,HP100,d8|2:Cult,HP100,d8,CL|3:Heavy,HP90,d15
    /// K:0 finishable|1,2 clustered|Heinrix critical
    ///
    /// </summary>
    public static class CompactBattlefieldEncoder
    {
        private static readonly StringBuilder _sb = new StringBuilder(512);

        private static readonly List<BaseUnitEntity> _tempEnemyList = new List<BaseUnitEntity>(16);

        private static readonly bool[] _clusteredFlags = new bool[16];

        private static readonly int[] _displayToOriginalIdx = new int[16];
        private static int _displayedCount = 0;

        private const int MAX_ALLIES = 5;

        private const int MAX_ENEMIES = 8;

        public static string Encode(BaseUnitEntity unit, Situation situation, string roleName)
        {
            if (unit == null || situation == null) return "(no data)";

            _sb.Clear();

            AppendUnitLine(unit, situation, roleName);
            AppendAlliesLine(unit, situation);
            AppendEnemiesLine(unit, situation);
            AppendKeyFactorsLine(situation);
            AppendSkillsLine(situation);
            AppendKnowledgeContext(unit, situation);
            AppendCommanderLine();
            AppendMemoryLine();

            return _sb.ToString();
        }

        // ════════════════════════════════════════════════════════════
        // U:Argenta,DPS,HP85,AP4,MP10,Wpn:Bolter/12,ThisTurn:Atk1,Buf0,Mov0
        // ════════════════════════════════════════════════════════════

        private static void AppendUnitLine(BaseUnitEntity unit, Situation situation, string roleName)
        {
            string name = unit.CharacterName ?? "Unit";
            string roleAbbr = AbbreviateRole(roleName);

            _sb.Append("U:").Append(name)
               .Append(',').Append(roleAbbr)
               .Append(",HP").Append((int)situation.HPPercent)
               .Append(",AP").Append((int)situation.CurrentAP)
               .Append(",MP").Append((int)situation.CurrentMP);

            var wp = situation.WeaponRange;
            string weaponName = CombatAPI.GetWeaponSetPrimaryName(unit, situation.CurrentWeaponSetIndex);
            if (!string.IsNullOrEmpty(weaponName))
            {
                _sb.Append(",Wpn:").Append(ShortenName(weaponName));
                if (!wp.IsMelee)
                    _sb.Append('/').Append((int)wp.EffectiveRange);
            }
            else
            {
                _sb.Append(wp.IsMelee ? ",Wpn:Melee" : ",Wpn:Ranged");
                if (!wp.IsMelee)
                    _sb.Append('/').Append((int)wp.EffectiveRange);
            }

            if (situation.NeedsReload) _sb.Append(",RELOAD");

            _sb.Append(",ThisTurn:Atk").Append(situation.HasAttackedThisTurn ? '1' : '0')
               .Append(",Buf").Append(situation.HasBuffedThisTurn ? '1' : '0')
               .Append(",Mov").Append(situation.HasMovedThisTurn ? '1' : '0');

            _sb.Append('\n');
        }

        // ════════════════════════════════════════════════════════════
        // A:Abelard,Tank,HP93,d5|Heinrix,Sup,HP25!,d3
        // ════════════════════════════════════════════════════════════

        private static void AppendAlliesLine(BaseUnitEntity unit, Situation situation)
        {
            var allies = situation.CombatantAllies;
            if (allies == null || allies.Count == 0)
            {
                _sb.Append("A:none\n");
                return;
            }

            _sb.Append("A:");
            bool first = true;
            int count = 0;

            for (int i = 0; i < allies.Count && count < MAX_ALLIES; i++)
            {
                var ally = allies[i];
                if (ally == null || !ally.IsConscious) continue;
                if (ally == unit) continue;

                if (!first) _sb.Append('|');
                first = false;

                string aName = ShortenName(ally.CharacterName ?? "Ally");
                float aHP = CombatAPI.GetHPPercent(ally);
                float aDist = CombatAPI.GetDistanceInTiles(unit, ally);
                AIRole aRole = RoleDetector.DetectOptimalRole(ally);

                _sb.Append(aName)
                   .Append(',').Append(AbbreviateRole(aRole))
                   .Append(",HP").Append((int)aHP);

                if (aHP < 30f) _sb.Append('!');

                _sb.Append(",d").Append((int)aDist);

                count++;
            }

            if (first) _sb.Append("none");
            _sb.Append('\n');
        }

        // ════════════════════════════════════════════════════════════
        // E:0:Psyker,HP40,d5,HI,T1,melee|1:Cult,HP100,d8,T2,melee|2:Cult,HP100,d8,CL,T+R,melee|3:Heavy,HP90,d15,T3,ranged
        //
        // ════════════════════════════════════════════════════════════

        private static void AppendEnemiesLine(BaseUnitEntity unit, Situation situation)
        {
            var enemies = situation.Enemies;
            _displayedCount = 0;

            if (enemies == null || enemies.Count == 0)
            {
                _sb.Append("E:none\n");
                return;
            }

            _tempEnemyList.Clear();
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] != null && enemies[i].IsConscious)
                    _tempEnemyList.Add(enemies[i]);
            }

            _tempEnemyList.Sort((a, b) =>
            {
                float sA = ComputeThreatScore(a, situation, unit);
                float sB = ComputeThreatScore(b, situation, unit);
                int cmp = sB.CompareTo(sA);  // desc
                if (cmp != 0) return cmp;
                return FindEnemyIndex(a, enemies).CompareTo(FindEnemyIndex(b, enemies));
            });

            int liveCount = _tempEnemyList.Count;

            int mapLimit = liveCount < _displayToOriginalIdx.Length ? liveCount : _displayToOriginalIdx.Length;
            if (mapLimit > MAX_ENEMIES) mapLimit = MAX_ENEMIES;
            for (int d = 0; d < mapLimit; d++)
            {
                _displayToOriginalIdx[d] = FindEnemyIndex(_tempEnemyList[d], enemies);
            }

            for (int i = 0; i < _clusteredFlags.Length; i++)
                _clusteredFlags[i] = false;

            for (int i = 0; i < liveCount && i < _clusteredFlags.Length; i++)
            {
                int nearCount = 0;
                for (int j = 0; j < liveCount; j++)
                {
                    if (i == j) continue;
                    float d = CombatAPI.GetDistanceInTiles(_tempEnemyList[i], _tempEnemyList[j]);
                    if (d <= 3f) nearCount++;
                }
                if (nearCount >= 2) _clusteredFlags[i] = true;
            }

            var initMap = InitiativeTracker.GetEnemiesBeforeNextTurn(unit);

            _sb.Append("E:");
            int displayed = 0;

            for (int d = 0; d < liveCount && displayed < MAX_ENEMIES; d++)
            {
                var e = _tempEnemyList[d];

                if (displayed > 0) _sb.Append('|');

                string eName = ShortenName(e.CharacterName ?? "Enemy");
                float eHP = CombatAPI.GetHPPercent(e);
                float eDist = CombatAPI.GetDistanceInTiles(unit, e);

                _sb.Append(d).Append(':').Append(eName)  // display index as label
                   .Append(",HP").Append((int)eHP)
                   .Append(",d").Append((int)eDist);

                bool isBestTarget = situation.BestTarget != null
                    && e.UniqueId == situation.BestTarget.UniqueId;
                if (isBestTarget) _sb.Append(",HI");

                if (d < _clusteredFlags.Length && _clusteredFlags[d])
                    _sb.Append(",CL");

                if (eHP < 20f) _sb.Append(",FIN");

                if (initMap.TryGetValue(e, out int tNum))
                    _sb.Append(",T").Append(tNum);
                else
                    _sb.Append(",T+R");

                if (CombatAPI.HasMeleeWeapon(e))
                    _sb.Append(",melee");
                else if (CombatAPI.HasRangedWeapon(e))
                    _sb.Append(",ranged");

                displayed++;
            }

            _displayedCount = displayed;

            if (displayed == 0) _sb.Append("none");
            _sb.Append('\n');
        }

        private static float ComputeThreatScore(BaseUnitEntity enemy, Situation situation, BaseUnitEntity unit)
        {
            if (enemy == null) return 0f;
            float score = 0f;
            float hp = CombatAPI.GetHPPercent(enemy);
            float dist = CombatAPI.GetDistanceInTiles(unit, enemy);

            if (situation.BestTarget != null && enemy.UniqueId == situation.BestTarget.UniqueId)
                score += 1000f;

            if (hp < 20f) score += 500f;
            else score += (100f - hp);

            if (dist < 20f) score += (20f - dist) * 2f;

            return score;
        }

        public static int[] GetDisplayToOriginalMap()
        {
            int len = _displayedCount;
            if (len <= 0) return new int[0];
            int[] result = new int[len];
            System.Array.Copy(_displayToOriginalIdx, result, len);
            return result;
        }

        // ════════════════════════════════════════════════════════════
        // K:0 finishable|1,2 clustered|Heinrix critical
        // ════════════════════════════════════════════════════════════

        private static void AppendKeyFactorsLine(Situation situation)
        {
            _sb.Append("K:");
            bool first = true;

            if (situation.CanKillBestTarget && situation.BestTarget != null)
            {
                int idx = FindDisplayIndex(situation.BestTarget);
                if (idx >= 0)
                {
                    AppendKeyFactor(ref first);
                    _sb.Append(idx).Append(" finishable");
                }
            }

            int liveCount = _tempEnemyList.Count;
            bool hasCluster = false;
            for (int i = 0; i < liveCount && i < _clusteredFlags.Length; i++)
            {
                if (_clusteredFlags[i]) { hasCluster = true; break; }
            }

            if (hasCluster)
            {
                AppendKeyFactor(ref first);
                bool firstCluster = true;
                for (int i = 0; i < liveCount && i < _clusteredFlags.Length && i < MAX_ENEMIES; i++)
                {
                    if (!_clusteredFlags[i]) continue;
                    if (!firstCluster) _sb.Append(',');
                    _sb.Append(i);  // display index
                    firstCluster = false;
                }
                _sb.Append(" clustered");
            }

            if (situation.MostWoundedAlly != null)
            {
                float mwHP = CombatAPI.GetHPPercent(situation.MostWoundedAlly);
                if (mwHP < 30f)
                {
                    string mwName = ShortenName(situation.MostWoundedAlly.CharacterName ?? "ally");
                    AppendKeyFactor(ref first);
                    _sb.Append(mwName).Append(" critical");
                }
            }

            if (situation.NeedsReload)
            {
                AppendKeyFactor(ref first);
                _sb.Append("reload needed");
            }

            if (situation.IsHPCritical)
            {
                AppendKeyFactor(ref first);
                _sb.Append("self critical");
            }

            if (!situation.HasHittableEnemies && situation.HasLivingEnemies)
            {
                AppendKeyFactor(ref first);
                _sb.Append("no targets in range");
            }

            if (situation.NeedsAoEEvacuation)
            {
                AppendKeyFactor(ref first);
                _sb.Append("in hazard zone");
            }

            if (first) _sb.Append("none");
            _sb.Append('\n');
        }

        // ════════════════════════════════════════════════════════════
        // SK:
        // Atk:
        // Buff:
        // ════════════════════════════════════════════════════════════

        private static void AppendSkillsLine(Situation situation)
        {
            _sb.Append("SK:\n");

            AppendSkillCategory(situation.AvailableAttacks, "Atk", 3);
            AppendSkillCategory(situation.AvailableAoEAttacks, "AoE", 2);
            AppendSkillCategory(situation.AvailableBuffs, "Buff", 3);
            AppendSkillCategory(situation.AvailableHeals, "Heal", 2);
            AppendSkillCategory(situation.AvailableDebuffs, "Dbf", 2);
        }

        /// <summary>
        ///   Atk:
        /// </summary>
        private static void AppendSkillCategory(
            List<AbilityData> abilities, string label, int maxItems)
        {
            if (abilities == null || abilities.Count == 0) return;

            _sb.Append(label).Append(":\n");

            int count = System.Math.Min(abilities.Count, maxItems);
            for (int i = 0; i < count; i++)
            {
                var ab = abilities[i];
                if (ab == null) continue;

                _sb.Append("- ");
                _sb.Append(ab.Name ?? "?");

                float apCost = CombatAPI.GetEffectiveAPCost(ab);
                float mpCost = CombatAPI.GetAbilityMPCost(ab);
                string guid = AbilityDatabase.GetGuid(ab);
                string effectLabel = AbilityEffectCache.GetLabel(guid);

                bool hasAny = apCost > 0f || mpCost > 0f || !string.IsNullOrEmpty(effectLabel);
                if (hasAny)
                {
                    _sb.Append(" [");
                    bool first = true;
                    if (apCost > 0f)
                    {
                        _sb.Append(apCost.ToString("0.#")).Append("AP");
                        first = false;
                    }
                    if (mpCost > 0f)
                    {
                        if (!first) _sb.Append(", ");
                        _sb.Append(mpCost.ToString("0.#")).Append("MP");
                        first = false;
                    }
                    if (!string.IsNullOrEmpty(effectLabel))
                    {
                        if (!first) _sb.Append(", ");
                        _sb.Append(effectLabel);
                    }
                    _sb.Append(']');
                }

                _sb.Append('\n');
            }
        }

        // ════════════════════════════════════════════════════════════
        // KB:Psyker:Warp-powered enemy, uses psychic...|MyAoE:Deals damage in a radius...
        // ════════════════════════════════════════════════════════════

        private static void AppendKnowledgeContext(BaseUnitEntity unit, Situation situation)
        {
            if (!KnowledgeIndex.IsReady) return;

            bool hasContent = false;

            // 1. Enemy threat info — search for each unique enemy name (max 5)
            var enemies = situation.Enemies;
            if (enemies != null)
            {
                _seenNames.Clear();
                for (int i = 0; i < enemies.Count && i < 5; i++)
                {
                    var enemy = enemies[i];
                    if (enemy == null || !enemy.IsConscious) continue;
                    string name = enemy.CharacterName;
                    if (string.IsNullOrEmpty(name) || _seenNames.Contains(name)) continue;
                    _seenNames.Add(name);

                    var results = KnowledgeIndex.Search(name, 1);
                    if (results == null || results.Count == 0 || results[0].Score < 0.3f) continue;

                    string desc = StripHtml(results[0].Entry.Text);
                    if (string.IsNullOrEmpty(desc)) continue;
                    if (desc.Length > 50) desc = desc.Substring(0, 50);

                    if (!hasContent) _sb.Append("KB:");
                    else _sb.Append('|');
                    _sb.Append(ShortenName(name)).Append(':').Append(desc);
                    hasContent = true;
                }
            }

            // 2. Unit's notable AoE ability — search for first AoE name
            if (situation.AvailableAoEAttacks?.Count > 0)
            {
                var aoe = situation.AvailableAoEAttacks[0];
                string aName = aoe?.Name;
                if (!string.IsNullOrEmpty(aName))
                {
                    var results = KnowledgeIndex.Search(aName, 1);
                    if (results?.Count > 0 && results[0].Score > 0.3f)
                    {
                        string desc = StripHtml(results[0].Entry.Text);
                        if (!string.IsNullOrEmpty(desc))
                        {
                            if (desc.Length > 50) desc = desc.Substring(0, 50);
                            if (!hasContent) _sb.Append("KB:");
                            else _sb.Append('|');
                            _sb.Append("MyAoE:").Append(desc);
                            hasContent = true;
                        }
                    }
                }
            }

            if (hasContent) _sb.Append('\n');
        }

        private static readonly HashSet<string> _seenNames = new HashSet<string>();

        private static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            var sb = new StringBuilder(html.Length);
            bool inTag = false;
            for (int i = 0; i < html.Length; i++)
            {
                char c = html[i];
                if (c == '<') inTag = true;
                else if (c == '>') inTag = false;
                else if (!inTag) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        // ════════════════════════════════════════════════════════════
        // ════════════════════════════════════════════════════════════

        private static void AppendKeyFactor(ref bool first)
        {
            if (!first) _sb.Append('|');
            first = false;
        }

        private static string AbbreviateRole(AIRole role)
        {
            switch (role)
            {
                case AIRole.DPS: return "DPS";
                case AIRole.Tank: return "Tank";
                case AIRole.Support: return "Sup";
                case AIRole.Overseer: return "Ovr";
                default: return "DPS";
            }
        }

        private static string AbbreviateRole(string roleName)
        {
            if (string.IsNullOrEmpty(roleName)) return "DPS";
            switch (roleName)
            {
                case "DPS": return "DPS";
                case "Tank": return "Tank";
                case "Support": return "Sup";
                case "Overseer": return "Ovr";
                default: return roleName.Length > 4 ? roleName.Substring(0, 3) : roleName;
            }
        }

        /// <summary>
        /// "Chaos Cultist" → "Chaos", "Argenta" → "Argenta"
        /// </summary>
        private static string ShortenName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";

            int spaceIdx = name.IndexOf(' ');
            string word = spaceIdx > 0 ? name.Substring(0, spaceIdx) : name;

            return word.Length > 12 ? word.Substring(0, 12) : word;
        }

        private static int FindEnemyIndex(BaseUnitEntity target, List<BaseUnitEntity> enemies)
        {
            if (target == null || enemies == null) return -1;
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] != null && enemies[i].UniqueId == target.UniqueId)
                    return i;
            }
            return -1;
        }

        private static int FindDisplayIndex(BaseUnitEntity target)
        {
            if (target == null) return -1;
            for (int i = 0; i < _tempEnemyList.Count && i < MAX_ENEMIES; i++)
            {
                if (_tempEnemyList[i] != null && _tempEnemyList[i].UniqueId == target.UniqueId)
                    return i;
            }
            return -1;
        }

        // ════════════════════════════════════════════════════════════
        // CMD:enc=boss,focus=0,form=aggressive,syn=tank_first
        // ════════════════════════════════════════════════════════════

        private static void AppendCommanderLine()
        {
            var cmd = Core.TeamBlackboard.Instance?.CommanderDirective;
            if (cmd == null || cmd.IsDefault) return;

            _sb.Append("CMD:");
            bool needComma = false;

            if (!string.IsNullOrEmpty(cmd.EncounterType) && cmd.EncounterType != "normal")
            {
                _sb.Append("enc=").Append(cmd.EncounterType);
                needComma = true;
            }

            if (cmd.FocusTarget >= 0)
            {
                if (needComma) _sb.Append(',');
                _sb.Append("focus=").Append(cmd.FocusTarget);
                needComma = true;
            }

            if (!string.IsNullOrEmpty(cmd.Formation) && cmd.Formation != "balanced")
            {
                if (needComma) _sb.Append(',');
                _sb.Append("form=").Append(cmd.Formation);
                needComma = true;
            }

            if (!string.IsNullOrEmpty(cmd.Synergy))
            {
                if (needComma) _sb.Append(',');
                _sb.Append("syn=").Append(cmd.Synergy);
            }

            _sb.Append('\n');
        }

        // ════════════════════════════════════════════════════════════
        // PAST: vs 2xCultist,1xPsyker, focus_fire=2.0 effective (3 rounds)
        // ════════════════════════════════════════════════════════════

        private static void AppendMemoryLine()
        {
            var memory = Core.TeamBlackboard.Instance?.TacticalMemoryContext;
            if (string.IsNullOrEmpty(memory)) return;
            _sb.Append(memory).Append('\n');
        }
    }
}
