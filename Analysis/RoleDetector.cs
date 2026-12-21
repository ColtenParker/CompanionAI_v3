using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class RoleDetector
    {
        private struct RoleScores
        {
            public int Tank;
            public int DPS;
            public int Support;
            public int Overseer;

            public AIRole GetBestRole()
            {
                if (Overseer >= 10)
                    return AIRole.Overseer;

                if (DPS >= Tank && DPS >= Support)
                    return AIRole.DPS;
                if (Tank >= Support)
                    return AIRole.Tank;
                return AIRole.Support;
            }

            public override string ToString()
                => $"Tank={Tank}, DPS={DPS}, Support={Support}, Overseer={Overseer}";
        }

        public static AIRole DetectOptimalRole(BaseUnitEntity unit)
        {
            if (unit == null) return AIRole.DPS;

            var scores = new RoleScores();
            var abilities = unit.Abilities?.Visible?.ToList();

            if (abilities == null || abilities.Count == 0)
            {
                return DetectRoleFromWeapons(unit);
            }

            if (FamiliarAPI.HasFamiliar(unit))
            {
                var familiarType = FamiliarAPI.GetFamiliarType(unit);
                if (familiarType.HasValue)
                {
                    scores.Overseer += 15;
                    Log.Analysis.Debug($"[RoleDetector] {unit.CharacterName}: Has familiar ({familiarType}) → Overseer +15");
                }
            }

            foreach (var ability in abilities)
            {
                AnalyzeAbility(ability.Data, ref scores);
            }

            AnalyzeWeapons(unit, ref scores);

            AnalyzeStats(unit, ref scores);

            var detectedRole = scores.GetBestRole();

            // Cassia's damage combo (NavigatorComboPlanner) runs in the Support plan, and her DPS and Support scores are
            // only points apart: a small build difference must not switch the combo off.
            if (Planning.Planners.NavigatorComboPlanner.HasDamagePower(abilities))
                detectedRole = AIRole.Support;

            Log.Analysis.Info($"[RoleDetector] {unit.CharacterName}: {scores} → {detectedRole}");

            return detectedRole;
        }

        private static void AnalyzeAbility(AbilityData abilityData, ref RoleScores scores)
        {
            if (abilityData == null) return;

            var timing = AbilityDatabase.GetTiming(abilityData);
            var bp = abilityData.Blueprint;

            if (AbilityDatabase.IsTaunt(abilityData))
            {
                scores.Tank += 5;
            }
            if (timing == AbilityTiming.PreCombatBuff && bp?.CanTargetSelf == true && bp?.CanTargetFriends != true)
            {
                scores.Tank += 2;
                scores.DPS += 1;
            }
            if (AbilityDatabase.IsGapCloser(abilityData))
            {
                scores.Tank += 2;
                scores.DPS += 1;
            }

            if (AbilityDatabase.IsFinisher(abilityData))
            {
                scores.DPS += 5;
            }
            if (AbilityDatabase.IsHeroicAct(abilityData))
            {
                scores.DPS += 4;
            }
            if (timing == AbilityTiming.RighteousFury)
            {
                scores.DPS += 3;
            }
            if (AbilityDatabase.IsDOTIntensify(abilityData) || AbilityDatabase.IsChainEffect(abilityData))
            {
                scores.DPS += 2;
            }

            if (timing == AbilityTiming.Healing)
            {
                if (bp?.CanTargetFriends == true)
                    scores.Support += 5;
                else
                    scores.Support += 2;
            }
            if (timing == AbilityTiming.PreCombatBuff && bp?.CanTargetFriends == true)
            {
                scores.Support += 4;
            }
            if (timing == AbilityTiming.Debuff)
            {
                scores.Support += 2;
                scores.DPS += 1;
            }

            if (abilityData.IsMelee)
            {
                scores.Tank += 1;
                scores.DPS += 1;
            }
            else if (bp?.IsWeaponAbility == true)
            {
                scores.DPS += 1;
                scores.Support += 1;
            }
        }

        private static void AnalyzeWeapons(BaseUnitEntity unit, ref RoleScores scores)
        {
            bool hasMelee = false;
            bool hasRanged = false;

            var body = unit.Body;
            if (body != null)
            {
                var primaryWeapon = body.PrimaryHand?.MaybeWeapon;
                if (primaryWeapon != null)
                {
                    if (primaryWeapon.Blueprint?.IsMelee == true)
                        hasMelee = true;
                    if (primaryWeapon.Blueprint?.IsRanged == true)
                        hasRanged = true;
                }

                var secondaryWeapon = body.SecondaryHand?.MaybeWeapon;
                if (secondaryWeapon != null)
                {
                    if (secondaryWeapon.Blueprint?.IsMelee == true)
                        hasMelee = true;
                    if (secondaryWeapon.Blueprint?.IsRanged == true)
                        hasRanged = true;
                }
            }

            if (hasMelee && !hasRanged)
            {
                scores.Tank += 2;
                scores.DPS += 1;
            }
            else if (hasRanged && !hasMelee)
            {
                scores.DPS += 1;
                scores.Support += 1;
            }
            else if (hasMelee && hasRanged)
            {
                scores.DPS += 2;
            }
        }

        private static void AnalyzeStats(BaseUnitEntity unit, ref RoleScores scores)
        {
            int maxHP = CombatAPI.GetActualMaxHP(unit);

            if (maxHP >= 100)
            {
                scores.Tank += 2;
            }
            else if (maxHP <= 50)
            {
                scores.Support += 1;
            }

        }

        private static AIRole DetectRoleFromWeapons(BaseUnitEntity unit)
        {
            var body = unit.Body;
            if (body == null) return AIRole.DPS;

            var primaryWeapon = body.PrimaryHand?.MaybeWeapon;
            if (primaryWeapon == null) return AIRole.DPS;

            if (primaryWeapon.Blueprint?.IsMelee == true)
                return AIRole.Tank;

            return AIRole.DPS;
        }

        public static string GetDetectionSummary(BaseUnitEntity unit)
        {
            if (unit == null) return "Unknown";

            var role = DetectOptimalRole(unit);
            var abilities = unit.Abilities?.Visible?.ToList() ?? new List<Ability>();

            var keyAbilities = new List<string>();

            foreach (var ability in abilities.Take(10))
            {
                var abilityData = ability.Data;
                var timing = AbilityDatabase.GetTiming(abilityData);

                if (AbilityDatabase.IsTaunt(abilityData))
                    keyAbilities.Add($"Taunt: {ability.Name}");
                else if (AbilityDatabase.IsFinisher(abilityData))
                    keyAbilities.Add($"Finisher: {ability.Name}");
                else if (AbilityDatabase.IsHeroicAct(abilityData))
                    keyAbilities.Add($"Heroic: {ability.Name}");
                else if (timing == AbilityTiming.Healing && ability.Blueprint?.CanTargetFriends == true)
                    keyAbilities.Add($"Heal: {ability.Name}");
            }

            string keyAbilityStr = keyAbilities.Count > 0
                ? $"\nKey: {string.Join(", ", keyAbilities.Take(3))}"
                : "";

            return $"Detected: {role}{keyAbilityStr}";
        }
    }
}
