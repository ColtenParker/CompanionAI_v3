using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Mechanics.Damage;
using Newtonsoft.Json;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    /// <summary>What a briefing says a boss does, from the fixed tag list in the briefing format.</summary>
    public enum BriefingTag
    {
        DevoursAllies, ExtraTurnAtHp, PhaseChangeAtHp, SummonsAdds, HazardZones, AoeBurst, PunishesMelee,
        PunishesRanged, Regenerates, Revives, InvulnerablePhase, DamageReduction, ImmuneForceMove, ImmuneHardCc,
        MomentumDrain, BuffsAllies, DebuffsParty, Teleports, HighMobility, RangedThreat, MeleeThreat, Psyker
    }

    public enum BriefingTargetPriority { Unknown, AddsFirst, BossFirst, Split, Special }

    public enum BriefingPhaseTrigger { Other, HpBelowPct, Round, AllyDies, OnDeath, OnCombatStart }

    public sealed class BriefingPhase
    {
        [JsonProperty("trigger")] public string TriggerName { get; set; }
        [JsonProperty("value")] public float? Value { get; set; }
        [JsonProperty("effect")] public string Effect { get; set; }

        [JsonIgnore] public BriefingPhaseTrigger Trigger { get; internal set; }
    }

    public sealed class BriefingThreat
    {
        [JsonProperty("ability")] public string Ability { get; set; }
        [JsonProperty("what")] public string What { get; set; }
        [JsonProperty("answer")] public string Answer { get; set; }
    }

    public sealed class BriefingDamage
    {
        [JsonProperty("prefer")] public List<string> PreferNames { get; set; } = new List<string>();
        [JsonProperty("avoid")] public List<string> AvoidNames { get; set; } = new List<string>();
        [JsonProperty("note")] public string Note { get; set; }

        [JsonIgnore] public HashSet<DamageType> Prefer { get; } = new HashSet<DamageType>();
        [JsonIgnore] public HashSet<DamageType> Avoid { get; } = new HashSet<DamageType>();
    }

    public sealed class BriefingTargeting
    {
        [JsonProperty("priority")] public string PriorityName { get; set; }
        [JsonProperty("note")] public string Note { get; set; }

        [JsonIgnore] public BriefingTargetPriority Priority { get; internal set; }
    }

    /// <summary>
    /// A pre-written briefing for one boss or miniboss (one or more unit blueprints with the same mechanics).
    /// Written offline from the game's blueprints (zz-local/briefings, tools/enemy_facts.py) and shipped inside the
    /// DLL, so nothing is asked of any AI service during play. Field meanings: zz-local/briefings/PACKET_FORMAT.md.
    /// </summary>
    public sealed class EnemyBriefing
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("variant")] public string Variant { get; set; }
        [JsonProperty("unit_guids")] public List<string> UnitGuids { get; set; } = new List<string>();
        [JsonProperty("tier")] public string Tier { get; set; }
        [JsonProperty("hp")] public int? Hp { get; set; }
        [JsonProperty("summary")] public string Summary { get; set; }
        [JsonProperty("tags")] public List<string> TagNames { get; set; } = new List<string>();
        [JsonProperty("phases")] public List<BriefingPhase> Phases { get; set; } = new List<BriefingPhase>();
        [JsonProperty("threats")] public List<BriefingThreat> Threats { get; set; } = new List<BriefingThreat>();
        [JsonProperty("damage")] public BriefingDamage Damage { get; set; } = new BriefingDamage();
        [JsonProperty("targeting")] public BriefingTargeting Targeting { get; set; } = new BriefingTargeting();
        [JsonProperty("positioning")] public string Positioning { get; set; }
        [JsonProperty("do_not")] public List<string> DoNot { get; set; } = new List<string>();
        [JsonProperty("confidence")] public string Confidence { get; set; }
        [JsonProperty("unclear")] public List<string> Unclear { get; set; } = new List<string>();

        [JsonIgnore] public HashSet<BriefingTag> Tags { get; } = new HashSet<BriefingTag>();

        public bool Has(BriefingTag tag) => Tags.Contains(tag);

        /// <summary>HP percentages at which a phase with this trigger starts (e.g. the extra turn at 70%).</summary>
        public IEnumerable<float> HpThresholds()
        {
            foreach (var phase in Phases)
            {
                if (phase.Trigger == BriefingPhaseTrigger.HpBelowPct && phase.Value.HasValue)
                    yield return phase.Value.Value;
            }
        }

        public override string ToString() =>
            string.IsNullOrEmpty(Variant) ? Name : $"{Name} ({Variant})";
    }

    /// <summary>
    /// Lookup of shipped enemy briefings by unit blueprint GUID. Loaded once, on first use, from the embedded
    /// resource Data/EnemyBriefings.json. A missing or broken file leaves the lookup empty and is logged as an error;
    /// the AI then plays exactly as it would without briefings.
    /// </summary>
    public static class EnemyBriefings
    {
        private const string ResourceName = "CompanionAI_v3.EnemyBriefings.json";

        private sealed class BriefingFile
        {
            [JsonProperty("format")] public int Format { get; set; }
            [JsonProperty("packets")] public List<EnemyBriefing> Packets { get; set; } = new List<EnemyBriefing>();
        }

        private static Dictionary<string, EnemyBriefing> _byGuid;
        private static readonly object _lock = new object();

        public static int Count
        {
            get
            {
                EnsureLoaded();
                return _byGuid.Values.Distinct().Count();
            }
        }

        /// <summary>The briefing for this unit's blueprint, or null.</summary>
        public static EnemyBriefing For(BaseUnitEntity unit)
        {
            string guid = unit?.Blueprint?.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(guid)) return null;
            EnsureLoaded();
            return _byGuid.TryGetValue(guid, out var briefing) ? briefing : null;
        }

        public static bool TryGet(BaseUnitEntity unit, out EnemyBriefing briefing)
        {
            briefing = For(unit);
            return briefing != null;
        }

        public static bool Has(BaseUnitEntity unit, BriefingTag tag) => For(unit)?.Has(tag) ?? false;

        /// <summary>Logs, at combat start, which enemies in the fight have a briefing and what it says.</summary>
        public static void LogForCombat(IEnumerable<BaseUnitEntity> units)
        {
            try
            {
                var shown = new HashSet<EnemyBriefing>();
                foreach (var unit in units)
                {
                    if (unit == null || !unit.IsPlayerEnemy) continue;
                    var b = For(unit);
                    if (b == null || !shown.Add(b)) continue;
                    var line = new StringBuilder();
                    line.Append($"[Briefing] {unit.CharacterName} -> {b} [{b.Tier}, confidence {b.Confidence}]");
                    if (b.Tags.Count > 0) line.Append($" tags={string.Join(",", b.Tags)}");
                    if (b.Damage.Prefer.Count > 0) line.Append($" prefer={string.Join(",", b.Damage.Prefer)}");
                    if (b.Damage.Avoid.Count > 0) line.Append($" avoid={string.Join(",", b.Damage.Avoid)}");
                    line.Append($" targeting={b.Targeting.Priority}");
                    var thresholds = b.HpThresholds().ToList();
                    if (thresholds.Count > 0) line.Append($" hpPhases={string.Join("/", thresholds)}%");
                    Log.Persistence.Info(line.ToString());
                }
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, "[Briefing] logging combat briefings failed");
            }
        }

        private static void EnsureLoaded()
        {
            if (_byGuid != null) return;
            lock (_lock)
            {
                if (_byGuid != null) return;
                var map = new Dictionary<string, EnemyBriefing>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var file = ReadResource();
                    foreach (var b in file?.Packets ?? new List<EnemyBriefing>())
                    {
                        Resolve(b);
                        foreach (var guid in b.UnitGuids)
                        {
                            if (string.IsNullOrEmpty(guid)) continue;
                            if (map.ContainsKey(guid))
                                Log.Persistence.Warn($"[Briefing] GUID {guid} is in two briefings; keeping {map[guid]}");
                            else
                                map[guid] = b;
                        }
                    }
                    Log.Persistence.Info($"[Briefing] Loaded {file?.Packets?.Count ?? 0} enemy briefings covering {map.Count} unit blueprints");
                }
                catch (Exception ex)
                {
                    Log.Persistence.Error(ex, "[Briefing] loading the embedded enemy briefings failed; playing without them");
                }
                _byGuid = map;
            }
        }

        private static BriefingFile ReadResource()
        {
            var assembly = typeof(EnemyBriefings).Assembly;
            using (var stream = assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    Log.Persistence.Error($"[Briefing] embedded resource {ResourceName} not found");
                    return null;
                }
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return JsonConvert.DeserializeObject<BriefingFile>(reader.ReadToEnd());
            }
        }

        /// <summary>Turns the file's names into enums. Unknown names are logged and skipped, never guessed.</summary>
        private static void Resolve(EnemyBriefing b)
        {
            b.UnitGuids = b.UnitGuids ?? new List<string>();
            b.Damage = b.Damage ?? new BriefingDamage();
            b.Targeting = b.Targeting ?? new BriefingTargeting();
            b.Phases = b.Phases ?? new List<BriefingPhase>();

            foreach (var name in b.TagNames ?? new List<string>())
            {
                if (TryParseSnake(name, out BriefingTag tag)) b.Tags.Add(tag);
                else Log.Persistence.Warn($"[Briefing] {b}: unknown tag '{name}'");
            }
            AddDamageTypes(b, b.Damage.PreferNames, b.Damage.Prefer);
            AddDamageTypes(b, b.Damage.AvoidNames, b.Damage.Avoid);

            b.Targeting.Priority = TryParseSnake(b.Targeting.PriorityName, out BriefingTargetPriority priority)
                ? priority : BriefingTargetPriority.Unknown;

            foreach (var phase in b.Phases)
            {
                phase.Trigger = TryParseSnake(phase.TriggerName, out BriefingPhaseTrigger trigger)
                    ? trigger : BriefingPhaseTrigger.Other;
            }
        }

        private static void AddDamageTypes(EnemyBriefing b, List<string> names, HashSet<DamageType> into)
        {
            foreach (var name in names ?? new List<string>())
            {
                if (Enum.TryParse(name, false, out DamageType type) && type != DamageType.None) into.Add(type);
                else Log.Persistence.Warn($"[Briefing] {b}: unknown damage type '{name}'");
            }
        }

        /// <summary>"extra_turn_at_hp" -> ExtraTurnAtHp, "adds_first" -> AddsFirst.</summary>
        private static bool TryParseSnake<T>(string name, out T value) where T : struct
        {
            value = default;
            if (string.IsNullOrEmpty(name)) return false;
            var pascal = string.Concat(name.Split('_').Where(p => p.Length > 0)
                .Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
            return Enum.TryParse(pascal, false, out value);
        }
    }
}
