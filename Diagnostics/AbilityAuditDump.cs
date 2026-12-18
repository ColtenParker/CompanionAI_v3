using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Levelup.Selections;
using Kingmaker.UnitLogic.Progression.Features;
using Kingmaker.UnitLogic.Progression.Paths;
using UnityEngine;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;
using CompanionAI_v3.MachineSpirit;
using CompanionAI_v3.MachineSpirit.Knowledge;

namespace CompanionAI_v3.Diagnostics
{
    /// <summary>
    /// One-time audit dump, written at the first combat of a session to {ModPath}/ability_audit.tsv:
    /// every ability each career path can grant (rank features, talent pools, and the facts they add),
    /// plus every ability the current party has. Each row says whether AbilityDatabase has a GUID entry,
    /// so abilities the AI only classifies by guesswork can be found and registered.
    /// </summary>
    public static class AbilityAuditDump
    {
        private const string FileName = "ability_audit.tsv";
        private const int MaxFeatureDepth = 5;
        private const int GuidsPerFrame = 3000;

        private static bool _started;

        public static void StartOnce()
        {
            if (_started) return;
            _started = true;
            CoroutineRunner.Start(Run());
        }

        private static IEnumerator Run()
        {
            var rows = new List<string>();
            var seen = new HashSet<string>();

            try { DumpParty(rows, seen); }
            catch (Exception ex) { Log.Diagnostics.Error(ex, "[AbilityAudit] Party dump failed"); }

            var guids = KnowledgeIndex.CollectAllGuids();
            Log.Diagnostics.Info($"[AbilityAudit] Scanning {guids.Count} blueprints for career paths...");
            int careers = 0;
            for (int i = 0; i < guids.Count; i++)
            {
                if (i > 0 && i % GuidsPerFrame == 0) yield return null;
                try
                {
                    if (!(ResourcesLibrary.TryGetBlueprint(guids[i]) is BlueprintCareerPath career)) continue;
                    careers++;
                    DumpCareer(career, rows, seen);
                }
                catch (Exception ex) { Log.Diagnostics.Error(ex, $"[AbilityAudit] Blueprint {guids[i]} failed"); }
            }

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("source\tguid\tname\tdisplay\tdb_timing\tap\tenemies\tfriends\tself\tpoint\teffect_enemy\teffect_ally\trange\tdescription");
                foreach (var r in rows) sb.AppendLine(r);
                string path = Path.Combine(Main.ModPath, FileName);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                Log.Diagnostics.Info($"[AbilityAudit] Wrote {rows.Count} rows ({careers} career paths) to {path}");
            }
            catch (Exception ex) { Log.Diagnostics.Error(ex, "[AbilityAudit] Write failed"); }
        }

        private static void DumpParty(List<string> rows, HashSet<string> seen)
        {
            var party = Game.Instance?.Player?.PartyAndPets;
            if (party == null) return;
            foreach (var unit in party)
            {
                var raw = unit?.Abilities?.RawFacts;
                if (raw == null) continue;
                foreach (var fact in raw)
                {
                    if (fact?.Blueprint is BlueprintAbility ability)
                        AddRow($"unit:{unit.CharacterName}", ability, rows, seen);
                }
            }
        }

        private static void DumpCareer(BlueprintCareerPath career, List<string> rows, HashSet<string> seen)
        {
            string source = $"career:{career.name}";
            var visited = new HashSet<BlueprintScriptableObject>();
            VisitComponents(career, source, 0, rows, seen, visited);
            if (career.RankEntries == null) return;
            foreach (var rank in career.RankEntries)
            {
                if (rank == null) continue;
                foreach (var feature in rank.Features)
                    VisitFact(feature, source, 1, rows, seen, visited);
            }
        }

        private static void VisitFact(BlueprintUnitFact fact, string source, int depth,
            List<string> rows, HashSet<string> seen, HashSet<BlueprintScriptableObject> visited)
        {
            if (fact == null || depth > MaxFeatureDepth || !visited.Add(fact)) return;
            if (fact is BlueprintAbility ability)
            {
                AddRow(source, ability, rows, seen);
                return;
            }
            VisitComponents(fact, source, depth, rows, seen, visited);
        }

        /// <summary>Follows AddFacts (granted facts) and AddFeaturesToLevelUp (talent pools).</summary>
        private static void VisitComponents(BlueprintScriptableObject bp, string source, int depth,
            List<string> rows, HashSet<string> seen, HashSet<BlueprintScriptableObject> visited)
        {
            var components = bp?.ComponentsArray;
            if (components == null) return;
            foreach (var c in components)
            {
                if (c is AddFacts addFacts)
                {
                    foreach (var f in addFacts.Facts) VisitFact(f, source, depth + 1, rows, seen, visited);
                }
                else if (c is AddFeaturesToLevelUp pool)
                {
                    foreach (var f in pool.Features) VisitFact(f, source, depth + 1, rows, seen, visited);
                }
            }
        }

        private static void AddRow(string source, BlueprintAbility ability, List<string> rows, HashSet<string> seen)
        {
            string guid = ability.AssetGuid?.ToString() ?? "";
            if (!seen.Add(source + "|" + guid)) return;

            string timing = AbilityDatabase.GetInfo(guid)?.Timing.ToString() ?? "MISSING";
            string display = "", description = "";
            try { display = ability.Name ?? ""; } catch (Exception) { /* localization can be missing for test blueprints */ }
            try { description = ability.Description ?? ""; } catch (Exception) { /* same */ }

            rows.Add(string.Join("\t",
                source, guid, ability.name, Clean(display), timing,
                ability.ActionPointCost.ToString(),
                ability.CanTargetEnemies ? "1" : "0",
                ability.CanTargetFriends ? "1" : "0",
                ability.CanTargetSelf ? "1" : "0",
                ability.CanTargetPoint ? "1" : "0",
                ability.EffectOnEnemy.ToString(),
                ability.EffectOnAlly.ToString(),
                ability.Range.ToString(),
                Clean(description)));
        }

        private static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = Regex.Replace(text, "<[^>]+>", "");
            return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }
    }
}
