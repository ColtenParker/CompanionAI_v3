using System;
using System.Collections.Generic;
using Kingmaker.Blueprints.Items.Components;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.Utility;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// What a weapon set is worth to the character holding it, beyond its plain weapon attack: the passive bonuses its
    /// items give the wielder (a psychic staff's psy rating, say), and the most damage the abilities its items grant can
    /// deal this turn (a staff's chain lightning against several enemies versus one pistol shot). Read from the game's own
    /// item and ability data, so nothing is listed per character.
    /// </summary>
    public static class WeaponSetValue
    {
        /// <summary>Last damage figure measured for each unit's set while it was in hand; the other set's is only known
        /// from when it was last held.</summary>
        private static readonly Dictionary<(string Unit, int Set), float> _knownDamage = new Dictionary<(string, int), float>();

        public static void Clear() => _knownDamage.Clear();

        /// <summary>Names of the passive effects (not abilities) the set's items give their wielder.</summary>
        public static List<string> WielderBonuses(BaseUnitEntity unit, int setIndex)
        {
            var names = new List<string>();
            foreach (var item in ItemsOf(unit, setIndex))
            {
                if (!(item.Blueprint is BlueprintItemEquipment equipment)) continue;
                var components = equipment.ComponentsArray;
                if (components == null) continue;
                foreach (var entry in components)
                {
                    if (!(entry is AddFactToEquipmentWielder component)) continue;
                    var fact = component.Fact;
                    if (fact == null || fact is BlueprintAbility || fact is BlueprintActivatableAbility) continue;
                    names.Add(fact.name);
                }
            }
            return names;
        }

        /// <summary>The set's items have a passive bonus that the other set's items lack.</summary>
        public static bool HasOwnBonus(BaseUnitEntity unit, int setIndex, int otherIndex)
        {
            var own = WielderBonuses(unit, setIndex);
            if (own.Count == 0) return false;
            var other = new HashSet<string>(WielderBonuses(unit, otherIndex));
            foreach (var name in own) if (!other.Contains(name)) return true;
            return false;
        }

        /// <summary>
        /// The most total damage one ability granted by the items of the set in hand can deal from where the unit stands
        /// (all enemies a chain jumps to counted), and remembers it for that set.
        /// </summary>
        public static float MeasureHeldSet(BaseUnitEntity unit, int heldIndex, IList<BaseUnitEntity> enemies)
        {
            var items = new HashSet<ItemEntity>(ItemsOf(unit, heldIndex));
            // A melee weapon's own swings are left out: whether to walk up and swing is the reach and safety rules' call.
            float best = items.Count == 0 ? 0f : BestDamageNow(unit, enemies,
                data => data.SourceItem != null && items.Contains(data.SourceItem) && !(data.Weapon != null && data.Weapon.Blueprint.IsMelee),
                stopAtFirst: false);
            _knownDamage[(unit.UniqueId, heldIndex)] = best;
            return best;
        }

        /// <summary>The set's damage when last held this combat, or -1 when it has not been held yet.</summary>
        public static float KnownDamage(BaseUnitEntity unit, int setIndex) =>
            _knownDamage.TryGetValue((unit.UniqueId, setIndex), out float dmg) ? dmg : -1f;

        /// <summary>
        /// The unit still has one of its own abilities to use this turn (not granted by any item and not a weapon attack:
        /// psychic powers, buffs, debuffs), off cooldown and affordable. While it does, a set held for its bonus stays in
        /// hand, since the bonus may well be what those abilities run on (a psyker's focus).
        /// </summary>
        public static bool OwnAbilitiesLeft(BaseUnitEntity unit)
        {
            try
            {
                var abilities = unit?.Abilities?.Enumerable;
                if (abilities == null) return false;
                foreach (var ability in abilities)
                {
                    var data = ability?.Data;
                    if (data == null || data.SourceItem != null || data.Weapon != null) continue;
                    if (CombatAPI.IsAbilityAvailable(data)) return true;
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[WeaponSetValue] own-ability check failed for {unit?.CharacterName}");
            }
            return false;
        }

        private static float BestDamageNow(BaseUnitEntity unit, IList<BaseUnitEntity> enemies, Func<AbilityData, bool> include,
            bool stopAtFirst)
        {
            float best = 0f;
            try
            {
                var abilities = unit?.Abilities?.Enumerable;
                if (abilities == null || enemies == null) return 0f;
                foreach (var ability in abilities)
                {
                    var data = ability?.Data;
                    if (data == null || !include(data) || !CombatAPI.IsAbilityAvailable(data)) continue;
                    foreach (var enemy in enemies)
                    {
                        if (enemy == null || !enemy.IsConscious) continue;
                        if (!CombatCache.CanUseAbilityOn(data, new TargetWrapper(enemy), out _)) continue;
                        float total = TotalDamage(data, unit, enemy);
                        if (total > best) best = total;
                        if (stopAtFirst && best > 0f) return best;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[WeaponSetValue] damage measure failed for {unit?.CharacterName}");
            }
            return best;
        }

        /// <summary>Damage on the target plus every enemy a chain would jump to from it (allies hit add nothing).</summary>
        private static float TotalDamage(AbilityData ability, BaseUnitEntity caster, BaseUnitEntity target)
        {
            float total = 0f;
            foreach (var hit in SpecialAbilityHandler.PredictChainTargets(ability, target))
                if (hit != null && hit.IsConscious && hit.IsEnemy(caster)) total += CombatAPI.EstimateDamage(ability, hit);
            return total;
        }

        private static IEnumerable<ItemEntity> ItemsOf(BaseUnitEntity unit, int setIndex)
        {
            var sets = unit?.Body?.HandsEquipmentSets;
            if (sets == null || setIndex < 0 || setIndex >= sets.Count || sets[setIndex] == null) yield break;
            var primary = sets[setIndex].PrimaryHand?.MaybeItem;
            var secondary = sets[setIndex].SecondaryHand?.MaybeItem;
            if (primary != null) yield return primary;
            if (secondary != null && secondary != primary) yield return secondary;
        }
    }
}
