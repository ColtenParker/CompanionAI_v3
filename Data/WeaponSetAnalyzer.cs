using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;  // ItemEntityWeapon
using Kingmaker.View.Mechadendrites;  // HasMechadendrites
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    /// <summary>
    ///
    ///
    /// </summary>
    public static class WeaponSetAnalyzer
    {
        public class WeaponSetAbilities
        {
            public int SetIndex { get; set; }
            public List<AbilityData> AttackAbilities { get; set; } = new List<AbilityData>();
            public List<AbilityData> AoEAbilities { get; set; } = new List<AbilityData>();
            public bool HasRangedWeapon { get; set; }
            public bool HasMeleeWeapon { get; set; }
            public string PrimaryWeaponName { get; set; }

            public float PrimaryWeaponRange { get; set; }

            public bool HasWeapons => HasRangedWeapon || HasMeleeWeapon;
        }

        private static readonly WeaponSetAbilities[] _cachedResults = new WeaponSetAbilities[2]
        {
            new WeaponSetAbilities(),
            new WeaponSetAbilities()
        };

        /// <summary>
        ///
        /// </summary>
        public static WeaponSetAbilities[] AnalyzeBothSets(BaseUnitEntity unit)
        {
            if (unit?.Body?.HandsEquipmentSets == null || unit.Body.HandsEquipmentSets.Count < 2)
                return null;

            int currentSet = unit.Body.CurrentHandEquipmentSetIndex;

            for (int i = 0; i < 2; i++)
            {
                _cachedResults[i].SetIndex = i;
                _cachedResults[i].AttackAbilities.Clear();
                _cachedResults[i].AoEAbilities.Clear();
                _cachedResults[i].HasRangedWeapon = false;
                _cachedResults[i].HasMeleeWeapon = false;
                _cachedResults[i].PrimaryWeaponName = null;
                _cachedResults[i].PrimaryWeaponRange = 0;
            }

            try
            {
                var sets = unit.Body.HandsEquipmentSets;

                for (int setIndex = 0; setIndex < 2; setIndex++)
                {
                    if (setIndex >= sets.Count) break;

                    var result = _cachedResults[setIndex];
                    var equipSet = sets[setIndex];
                    if (equipSet == null) continue;

                    var primaryWeapon = equipSet.PrimaryHand?.MaybeItem as ItemEntityWeapon;
                    var secondaryWeapon = equipSet.SecondaryHand?.MaybeItem as ItemEntityWeapon;

                    result.PrimaryWeaponName = primaryWeapon?.Name;

                    if (primaryWeapon != null)
                    {
                        result.PrimaryWeaponRange = primaryWeapon.AttackRange;
                        if (primaryWeapon.Blueprint.IsMelee)
                            result.HasMeleeWeapon = true;
                        else
                            result.HasRangedWeapon = true;
                    }
                    if (secondaryWeapon != null)
                    {
                        if (secondaryWeapon.Blueprint.IsMelee)
                            result.HasMeleeWeapon = true;
                        else
                            result.HasRangedWeapon = true;
                    }

                    if (Main.IsDebugEnabled)
                        Log.Persistence.Debug($"[WeaponSetAnalyzer] Set {setIndex} ({result.PrimaryWeaponName ?? "empty"}): " +
                            $"Ranged={result.HasRangedWeapon}, Melee={result.HasMeleeWeapon}, Range={result.PrimaryWeaponRange:F0}" +
                            (setIndex == currentSet ? " [ACTIVE]" : " [INACTIVE]"));
                }
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[WeaponSetAnalyzer] Error analyzing sets");
                return null;
            }

            return _cachedResults;
        }

        public static bool ShouldConsiderWeaponSwitch(BaseUnitEntity unit, Situation situation)
        {
            if (unit == null || situation == null) return false;

            var charSettings = situation.CharacterSettings;
            if (charSettings?.EnableWeaponSetRotation != true) return false;

            try { if (unit.HasMechadendrites()) return false; }
            catch { }

            if (!CombatAPI.HasMultipleWeaponSets(unit)) return false;

            if (CombatAPI.AreBothWeaponSetsSame(unit)) return false;

            var rotationConfig = AIConfig.GetWeaponRotationConfig();
            var turnState = Core.TurnOrchestrator.Instance?.GetCurrentTurnState();
            if (turnState != null && turnState.WeaponSwitchCount >= rotationConfig.MaxSwitchesPerTurn)
                return false;

            int alternateIndex = CombatAPI.GetCurrentWeaponSetIndex(unit) == 0 ? 1 : 0;
            if (situation.WeaponSetData == null || situation.WeaponSetData.Length <= alternateIndex)
                return false;

            var alternateSet = situation.WeaponSetData[alternateIndex];
            return alternateSet.HasWeapons;
        }
    }
}
