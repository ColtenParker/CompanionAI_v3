using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    public static class BlueprintCache
    {
        // ========================================
        // ========================================

        public enum AbilityCategory
        {
            Unknown,
            Attack,
            AoEAttack,
            Burst,
            Movement,
            Heal,
            Buff,
            Debuff,
            SelfBuff,
            HeroicAct,
            DesperateMeasure,
            Psychic,
            Grenade,
            Utility,
            MultiTarget,
        }

        public class AbilityBlueprintInfo
        {
            public string GUID { get; set; }
            public string BlueprintName { get; set; }
            public string DisplayName { get; set; }

            // ========================================
            // ========================================
            public bool IsAoE { get; set; }
            public bool IsAoEDamage { get; set; }
            public bool IsBurst { get; set; }
            public bool IsMoveUnit { get; set; }
            public bool IsCharge { get; set; }
            public bool IsHeroicAct { get; set; }
            public bool IsDesperateMeasure { get; set; }
            public bool IsMomentum { get; set; }
            public bool IsPsykerAbility { get; set; }
            public bool IsWeaponAbility { get; set; }
            public bool IsSpell { get; set; }
            public bool IsGrenade { get; set; }
            public bool NotOffensive { get; set; }
            public bool HasMultiTarget { get; set; }

            public bool IsMelee { get; set; }
            public bool IsScatter { get; set; }

            public bool ClearMPAfterUse { get; set; }

            public bool ControlledScatter { get; set; }

            public bool CanTargetPoint { get; set; }
            public bool CanTargetSelf { get; set; }
            public bool CanTargetFriends { get; set; }
            public bool CanTargetEnemies { get; set; }

            public string EffectOnAlly { get; set; }    // Helpful, Harmful, None
            public string EffectOnEnemy { get; set; }   // Helpful, Harmful, None
            public string AoETargets { get; set; }      // Enemy, Ally, Any

            public string Range { get; set; }
            public int AoERadius { get; set; }
            public int ActionPointCost { get; set; }
            public int CooldownRounds { get; set; }

            // ========================================
            // ========================================
            public AbilityCategory Category { get; set; }
        }

        // GUID -> Info
        private static Dictionary<string, AbilityBlueprintInfo> _guidCache
            = new Dictionary<string, AbilityBlueprintInfo>(StringComparer.OrdinalIgnoreCase);

        // BlueprintName -> GUID
        private static Dictionary<string, string> _nameToGuidCache
            = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly object _lock = new object();

        private static readonly Dictionary<string, AbilityEffectRunAction> _runActionCache
            = new Dictionary<string, AbilityEffectRunAction>();

        // ========================================
        // ========================================

        public static AbilityBlueprintInfo CacheAbility(AbilityData ability)
        {
            if (ability?.Blueprint == null) return null;

            try
            {
                var bp = ability.Blueprint;
                string guid = bp.AssetGuid?.ToString();

                if (string.IsNullOrEmpty(guid)) return null;

                lock (_lock)
                {
                    if (_guidCache.TryGetValue(guid, out var existing))
                        return existing;
                }

                string displayName;
                try
                {
                    displayName = ability.Name;
                    if (string.IsNullOrEmpty(displayName))
                        displayName = bp.Name ?? bp.name ?? "Unknown";
                }
                catch
                {
                    displayName = bp.name ?? "Unknown";
                }

                var info = new AbilityBlueprintInfo
                {
                    GUID = guid,
                    BlueprintName = bp.name ?? "Unknown",
                    DisplayName = displayName,

                    IsAoE = bp.IsAoE,
                    IsAoEDamage = bp.IsAoEDamage,
                    IsBurst = bp.IsBurst,
                    IsMoveUnit = bp.IsMoveUnit,
                    IsCharge = bp.IsCharge,
                    IsHeroicAct = bp.IsHeroicAct,
                    IsDesperateMeasure = bp.IsDesperateMeasure,
                    IsMomentum = bp.IsMomentum,
                    IsPsykerAbility = bp.IsPsykerAbility,
                    IsWeaponAbility = bp.IsWeaponAbility,
                    IsSpell = bp.IsSpell,
                    IsGrenade = bp.IsGrenade,
                    NotOffensive = bp.NotOffensive,
                    HasMultiTarget = bp.GetComponent<AbilityMultiTarget>() != null,

                    IsMelee = ability.IsMelee,
                    IsScatter = ability.IsScatter,

                    ClearMPAfterUse = ability.ClearMPAfterUse,

                    ControlledScatter = bp.GetComponent<WarhammerAbilityAttackDelivery>()?.ControlledScatter ?? false,

                    CanTargetPoint = bp.CanTargetPoint,
                    CanTargetSelf = bp.CanTargetSelf,
                    CanTargetFriends = bp.CanTargetFriends,
                    CanTargetEnemies = bp.CanTargetEnemies,

                    EffectOnAlly = bp.EffectOnAlly.ToString(),
                    EffectOnEnemy = bp.EffectOnEnemy.ToString(),
                    AoETargets = bp.AoETargets.ToString(),

                    Range = bp.Range.ToString(),
                    AoERadius = bp.AoERadius,
                    ActionPointCost = bp.ActionPointCost,
                    CooldownRounds = bp.CooldownRounds,
                };

                info.Category = DetermineCategory(info);

                lock (_lock)
                {
                    _guidCache[info.GUID] = info;
                    if (!string.IsNullOrEmpty(info.BlueprintName))
                        _nameToGuidCache[info.BlueprintName] = info.GUID;
                }

                return info;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[BlueprintCache] Error caching ability");
                return null;
            }
        }

        private static AbilityCategory DetermineCategory(AbilityBlueprintInfo info)
        {

            if (info.HasMultiTarget)
                return AbilityCategory.MultiTarget;

            if (info.IsHeroicAct)
                return AbilityCategory.HeroicAct;
            if (info.IsDesperateMeasure)
                return AbilityCategory.DesperateMeasure;

            if (info.IsMoveUnit || info.IsCharge)
                return AbilityCategory.Movement;

            if (info.IsGrenade)
                return AbilityCategory.Grenade;

            if (info.IsPsykerAbility)
                return AbilityCategory.Psychic;

            if (info.NotOffensive)
            {
                if (info.EffectOnAlly == "Helpful")
                {
                    if (info.CanTargetFriends && !info.CanTargetSelf)
                        return AbilityCategory.Buff;
                    if (info.CanTargetSelf)
                        return AbilityCategory.SelfBuff;
                }
                return AbilityCategory.Utility;
            }

            if (info.IsAoE || info.IsAoEDamage)
                return AbilityCategory.AoEAttack;

            if (info.IsBurst)
                return AbilityCategory.Burst;

            if (info.EffectOnEnemy == "Harmful" && !info.IsWeaponAbility)
            {
                if (!info.CanTargetFriends)
                    return AbilityCategory.Debuff;
            }

            if (info.EffectOnAlly == "Helpful")
            {
                if (info.CanTargetFriends)
                    return AbilityCategory.Buff;
                if (info.CanTargetSelf && !info.CanTargetEnemies)
                    return AbilityCategory.SelfBuff;
            }

            if (info.CanTargetEnemies && info.EffectOnEnemy == "Harmful")
                return AbilityCategory.Attack;

            return AbilityCategory.Unknown;
        }

        // ========================================
        // ========================================

        public static AbilityBlueprintInfo GetByGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            lock (_lock)
            {
                return _guidCache.TryGetValue(guid, out var info) ? info : null;
            }
        }

        public static AbilityBlueprintInfo GetByName(string blueprintName)
        {
            if (string.IsNullOrEmpty(blueprintName)) return null;
            lock (_lock)
            {
                if (_nameToGuidCache.TryGetValue(blueprintName, out var guid))
                    return GetByGuid(guid);
            }
            return null;
        }

        public static string GetGuidByName(string blueprintName)
        {
            if (string.IsNullOrEmpty(blueprintName)) return null;
            lock (_lock)
            {
                return _nameToGuidCache.TryGetValue(blueprintName, out var guid) ? guid : null;
            }
        }

        public static AbilityBlueprintInfo GetOrCache(AbilityData ability)
        {
            if (ability?.Blueprint == null) return null;
            string guid = ability.Blueprint.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(guid)) return null;

            var info = GetByGuid(guid);
            if (info != null) return info;

            return CacheAbility(ability);
        }

        public static bool IsMultiTarget(string guidOrName)
        {
            var info = GetByGuid(guidOrName) ?? GetByName(guidOrName);
            return info?.HasMultiTarget == true;
        }

        public static bool IsMultiTarget(AbilityData ability)
        {
            if (ability?.Blueprint == null) return false;
            string guid = ability.Blueprint.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(guid)) return false;

            var info = GetByGuid(guid);
            if (info != null) return info.HasMultiTarget;

            info = CacheAbility(ability);
            return info?.HasMultiTarget == true;
        }

        public static AbilityEffectRunAction GetCachedRunAction(BlueprintAbility bp)
        {
            if (bp == null) return null;
            string guid = bp.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(guid)) return null;

            lock (_lock)
            {
                if (_runActionCache.TryGetValue(guid, out var cached))
                    return cached;
            }

            var runAction = bp.GetComponent<AbilityEffectRunAction>();
            lock (_lock)
            {
                _runActionCache[guid] = runAction;
            }
            return runAction;
        }

        public static List<AbilityBlueprintInfo> GetByCategory(AbilityCategory category)
        {
            lock (_lock)
            {
                return _guidCache.Values.Where(i => i.Category == category).ToList();
            }
        }

        public static List<AbilityBlueprintInfo> Search(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return new List<AbilityBlueprintInfo>();
            lock (_lock)
            {
                return _guidCache.Values
                    .Where(info =>
                        (info.BlueprintName?.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (info.DisplayName?.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0))
                    .ToList();
            }
        }

        // ========================================
        // ========================================

        public static void DumpToFile(string filename = null)
        {
            try
            {
                if (string.IsNullOrEmpty(filename))
                {
                    string logFolder = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "Low",
                        "Owlcat Games", "Warhammer 40000 Rogue Trader", "UnityModManager", "CompanionAI_v3");

                    Directory.CreateDirectory(logFolder);
                    filename = Path.Combine(logFolder, "AbilityBlueprints.txt");
                }

                List<AbilityBlueprintInfo> snapshot;
                lock (_lock)
                {
                    snapshot = _guidCache.Values.ToList();
                }

                var sb = new StringBuilder();
                sb.AppendLine($"=== CompanionAI v3 Ability Blueprint Cache ===");
                sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Total Cached: {snapshot.Count}");
                sb.AppendLine();

                sb.AppendLine("=== Category Statistics ===");
                foreach (AbilityCategory cat in Enum.GetValues(typeof(AbilityCategory)))
                {
                    int count = snapshot.Count(i => i.Category == cat);
                    if (count > 0)
                        sb.AppendLine($"  {cat}: {count}");
                }
                sb.AppendLine();

                var multiTargets = snapshot.Where(i => i.HasMultiTarget).OrderBy(i => i.BlueprintName).ToList();
                sb.AppendLine($"=== MultiTarget Abilities ({multiTargets.Count}) ===");
                foreach (var info in multiTargets)
                {
                    WriteAbilityInfo(sb, info);
                }

                foreach (AbilityCategory cat in Enum.GetValues(typeof(AbilityCategory)))
                {
                    if (cat == AbilityCategory.MultiTarget) continue;

                    var abilities = snapshot.Where(i => i.Category == cat && !i.HasMultiTarget)
                        .OrderBy(i => i.BlueprintName).ToList();
                    if (abilities.Count == 0) continue;

                    sb.AppendLine();
                    sb.AppendLine($"=== {cat} ({abilities.Count}) ===");
                    foreach (var info in abilities)
                    {
                        WriteAbilityInfo(sb, info);
                    }
                }

                File.WriteAllText(filename, sb.ToString());
                Log.Persistence.Info($"[BlueprintCache] Dumped {snapshot.Count} abilities to: {filename}");
            }
            catch (Exception ex)
            {
                Log.Persistence.Info($"[BlueprintCache] ERROR dumping to file: {ex.Message}");
            }
        }

        private static void WriteAbilityInfo(StringBuilder sb, AbilityBlueprintInfo info)
        {
            sb.AppendLine($"[{info.GUID}] {info.BlueprintName}");
            sb.AppendLine($"  DisplayName: {info.DisplayName}");
            sb.AppendLine($"  Category: {info.Category}");
            sb.AppendLine($"  Target: Point={info.CanTargetPoint}, Self={info.CanTargetSelf}, " +
                $"Friends={info.CanTargetFriends}, Enemies={info.CanTargetEnemies}");
            sb.AppendLine($"  Effects: OnAlly={info.EffectOnAlly}, OnEnemy={info.EffectOnEnemy}, AoETargets={info.AoETargets}");
            sb.AppendLine($"  Flags: AoE={info.IsAoE}, Burst={info.IsBurst}, Melee={info.IsMelee}, Scatter={info.IsScatter}, " +
                $"Move={info.IsMoveUnit}, Charge={info.IsCharge}, Heroic={info.IsHeroicAct}, Offensive={!info.NotOffensive}");
            sb.AppendLine($"  Stats: Range={info.Range}, AoERadius={info.AoERadius}, AP={info.ActionPointCost}, CD={info.CooldownRounds}");
            sb.AppendLine();
        }

        // ========================================
        // ========================================

        public static int CacheCount
        {
            get { lock (_lock) { return _guidCache.Count; } }
        }

        public static void Clear()
        {
            lock (_lock)
            {
                _guidCache.Clear();
                _nameToGuidCache.Clear();
                _runActionCache.Clear();
            }
        }
    }
}
