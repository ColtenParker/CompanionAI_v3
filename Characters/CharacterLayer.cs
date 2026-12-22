using System;
using System.Collections.Generic;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Characters.Backgrounds;
using CompanionAI_v3.Characters.Navigator;
using CompanionAI_v3.Characters.Zealot;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using static CompanionAI_v3.Data.AbilityDatabase;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// The character layer: who each party member is and what their class and build need from the AI. Shared code (game
    /// rules such as attacks of opportunity, role plans, planners) asks here instead of naming a character or class.
    /// <list type="bullet">
    /// <item>Profile: companions by unit blueprint (Roster), from turn one; anyone else gets the generic profile named
    /// after the unit. Profile settings replace fixed risk numbers in shared code.</item>
    /// <item>Modules: one per class or background, applied to every unit owning one of its signature abilities, so the
    /// player character is recognized by class (a Zealot gets the Zealot module) and nothing is copied per character.</item>
    /// </list>
    /// Generic role AI stays the fallback: a unit with no module and the default profile plays exactly as before.
    /// </summary>
    public static class CharacterLayer
    {
        private static readonly CharacterModule[] Modules =
        {
            new ZealotModule(),
            new NavigatorModule(),
            new MinistorumCrusaderModule(),
        };

        private static readonly Dictionary<string, CharacterProfile> _profiles = new Dictionary<string, CharacterProfile>();
        private static readonly Dictionary<string, List<CharacterModule>> _modules = new Dictionary<string, List<CharacterModule>>();
        private static readonly List<CharacterModule> NoModules = new List<CharacterModule>();
        private static readonly Dictionary<string, (BaseUnitEntity Unit, int Set)> _mainWeaponSet = new Dictionary<string, (BaseUnitEntity, int)>();

        /// <summary>Every ability entry the layer owns, for AbilityDatabase's table.</summary>
        public static IEnumerable<KeyValuePair<string, AbilityInfo>> AbilityEntries()
        {
            foreach (var module in Modules)
                foreach (var entry in module.AbilityEntries) yield return entry;
            foreach (var profile in Roster.All)
                foreach (var entry in profile.AbilityEntries) yield return entry;
        }

        public static CharacterProfile ProfileOf(BaseUnitEntity unit)
        {
            if (unit == null) return CharacterProfile.Generic("?");
            if (_profiles.TryGetValue(unit.UniqueId, out var profile)) return profile;

            string blueprint = null;
            try { blueprint = unit.Blueprint?.AssetGuid?.ToString(); }
            catch (Exception ex) { Log.Analysis.Error(ex, $"[CharacterLayer] blueprint read failed for {unit.CharacterName}"); }

            profile = Roster.ForBlueprint(blueprint) ?? CharacterProfile.Generic(unit.CharacterName);
            _profiles[unit.UniqueId] = profile;
            if (unit.IsPlayerFaction)
                Log.Analysis.Info($"[CharacterLayer] {unit.CharacterName}: {profile}, modules=[{string.Join(", ", ModuleNames(unit))}], weapons={WeaponSets(unit)}");
            return profile;
        }

        /// <summary>The class and background modules that apply to this unit. Read once per combat: abilities do not
        /// change mid-fight.</summary>
        public static List<CharacterModule> ModulesOf(BaseUnitEntity unit)
        {
            if (unit == null) return NoModules;
            if (_modules.TryGetValue(unit.UniqueId, out var list)) return list;

            list = new List<CharacterModule>();
            foreach (var module in Modules)
            {
                try
                {
                    if (module.AppliesTo(unit)) list.Add(module);
                }
                catch (Exception ex)
                {
                    Log.Analysis.Error(ex, $"[CharacterLayer] {module.Name} check failed for {unit.CharacterName}");
                }
            }
            _modules[unit.UniqueId] = list;
            return list;
        }

        /// <summary>After SituationAnalyzer has built the situation: each module may trim what the planners use.</summary>
        public static void OnSituation(Situation situation)
        {
            var unit = situation?.Unit;
            if (unit == null) return;
            var profile = ProfileOf(unit);
            foreach (var module in ModulesOf(unit)) module.OnSituation(situation, profile);
        }

        public static AIRole? RequiredRole(BaseUnitEntity unit, IEnumerable<Ability> abilities)
        {
            foreach (var module in ModulesOf(unit))
            {
                var role = module.RequiredRole(unit, abilities);
                if (role.HasValue) return role;
            }
            return null;
        }

        /// <summary>The first module opening that applies this turn (null: none).</summary>
        public static List<PlannedAction> PlanOpening(Situation situation, TurnState turnState, ref float remainingAP,
            out float stepInReserve)
        {
            stepInReserve = 0f;
            foreach (var module in ModulesOf(situation?.Unit))
            {
                var opening = module.PlanOpening(situation, turnState, ref remainingAP, out stepInReserve);
                if (opening != null) return opening;
            }
            return null;
        }

        /// <summary>True when one of the unit's modules casts this ability itself, so the generic planners leave it.</summary>
        public static bool ReservesAbility(BaseUnitEntity unit, AbilityData ability)
        {
            foreach (var module in ModulesOf(unit))
                if (module.ReservesAbility(ability)) return true;
            return false;
        }

        /// <summary>
        /// May stand as a dangerous boss's closest target: the profile says so, or (left open) the unit plays Tank. Runs the
        /// role detector when the profile leaves it open.
        /// </summary>
        public static bool HoldsFrontline(BaseUnitEntity unit) =>
            ProfileOf(unit).MayBeBossTarget ?? Analysis.RoleTuning.GetEffectiveRole(unit) == Settings.AIRole.Tank;

        /// <summary>Plays both weapon sets (the character profile decides; there is no menu switch).</summary>
        public static bool UsesWeaponSets(BaseUnitEntity unit) => ProfileOf(unit).UsesWeaponSets;

        /// <summary>
        /// The weapon set the character fights with: the one it held when the combat started (the build's own choice). The
        /// other set is the backup, taken only while the main one can do nothing this turn.
        /// </summary>
        public static int MainWeaponSet(BaseUnitEntity unit)
        {
            if (unit == null) return 0;
            if (_mainWeaponSet.TryGetValue(unit.UniqueId, out var known)) return known.Set;
            int set = unit.Body?.CurrentHandEquipmentSetIndex ?? 0;
            _mainWeaponSet[unit.UniqueId] = (unit, set);
            return set;
        }

        /// <summary>
        /// At the end of a combat, hands every character back its main set, so the next combat starts on the build's own
        /// weapon and not on whatever backup the last turn left in hand.
        /// </summary>
        public static void RestoreMainWeaponSets()
        {
            foreach (var entry in _mainWeaponSet.Values)
            {
                try
                {
                    if (entry.Unit == null || !entry.Unit.IsConscious) continue;
                    if (entry.Unit.Body?.CurrentHandEquipmentSetIndex == entry.Set) continue;
                    CombatAPI.SwitchWeaponSet(entry.Unit, entry.Set);
                    Log.Analysis.Info($"[CharacterLayer] {entry.Unit.CharacterName}: back to main weapon set {entry.Set + 1} after combat");
                }
                catch (Exception ex)
                {
                    Log.Analysis.Error(ex, $"[CharacterLayer] weapon set restore failed for {entry.Unit?.CharacterName}");
                }
            }
        }

        public static void OnCombatEnd()
        {
            _profiles.Clear();
            _modules.Clear();
            _mainWeaponSet.Clear();
            WeaponSetValue.Clear();
        }

        /// <summary>"set 1: a / b | set 2: c / d", the active set marked with *.</summary>
        private static string WeaponSets(BaseUnitEntity unit)
        {
            try
            {
                var sets = unit.Body?.HandsEquipmentSets;
                if (sets == null || sets.Count == 0) return "none";
                int active = unit.Body.CurrentHandEquipmentSetIndex;
                var parts = new List<string>();
                for (int i = 0; i < sets.Count; i++)
                {
                    string primary = sets[i]?.PrimaryHand?.MaybeItem?.Name ?? "-";
                    string secondary = sets[i]?.SecondaryHand?.MaybeItem?.Name ?? "-";
                    var bonuses = WeaponSetValue.WielderBonuses(unit, i);
                    parts.Add($"{(i == active ? "*" : "")}set {i + 1}: {primary} / {secondary}" +
                        (bonuses.Count > 0 ? $" (gives {string.Join(", ", bonuses)})" : ""));
                }
                return string.Join(" | ", parts);
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[CharacterLayer] weapon sets unreadable for {unit.CharacterName}");
                return "?";
            }
        }

        private static IEnumerable<string> ModuleNames(BaseUnitEntity unit)
        {
            foreach (var module in ModulesOf(unit)) yield return module.Name;
        }
    }
}
