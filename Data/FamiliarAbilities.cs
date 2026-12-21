using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Mechanics.Actions;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    public static class FamiliarAbilities
    {
        #region Known GUIDs

        // ========================================
        // ========================================
        private static readonly HashSet<string> ServoSkullAbilityGuids = new()
        {
            "33aa1b047d084a9b8faf534767a3a534",  // ServoskullPet_PrioritySignal_Ability
            "5376c2d18af1499db985fbde6d5fe1ce",  // ServoskullPet_Redirect_Ability
            "62eeb81743734fc5b8fac71b34b14683",  // ServoskullPet_VitalitySignal_Ability
            "517b1451079843a2b88df9e52ea66a96",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> PsyberRavenAbilityGuids = new()
        {
            "7962a71f962946258a64df9cd4b7c36a",  // RavenPet_Concentrate_Ability (Warp Relay)
            "5f6ef4bf13754f7285ac540bfd2ee80f",  // RavenPet_Redirect_Ability
            "1300cf8d118b4910a4f93770ffa1b827",
            "319b06b3dbad4d47ae1dff5c1647f904",  // RavenPet_Hex_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> CyberMastiffAbilityGuids = new()
        {
            "3311f1213a1e452c874ce2cde5c03f59",  // MastiffPet_Apprehend_Ability
            "05a10418b81049198fb5d792ca346f2f",  // MastiffPet_Fast_Ability
            "78e7771b7c974111887e762d5e999a11",  // MastiffPet_Protect_Ability
            "b642b445adc04242ba616c3e98125972",  // MastiffPet_Roam_Ability
            "5e3d39466761499389e5e4cbadb3d26c",  // Master_ArbitesCyberMastiff_ApprehendBite_Ability
            "baaf91661f904a1d821996d1c8704d87",  // Master_ArbitesCyberMastiff_Claws_Ability
            "7e363d7d17164736a6c4de8167ef9238",  // Master_ArbitesCyberMastiff_JumpClaws_Ability
            "0d91a5167a914e33a09ec1ec359dfa4e",  // Master_ArbitesCyberMastiff_ProtectClaws_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> CyberEagleAbilityGuids = new()
        {
            "95c502e72a6743d1ad0cbadf13051225",  // EaglePet_AerialRush_Ability
            "40bc0f9310894ee2ace0d60daafa3c19",  // EaglePet_BlindingDive_Ability
            "9cea4a0c57c448f7a90c44998745bf96",  // EaglePet_ObstructVision_Ability
            "ce847cb6b6074a528eaf4cc4479d4db0",  // EaglePet_Screen_Ability
            "92e3e63c740e4bcfac0f392246766acb",  // EaglePet_Ascend_Support_Ability
            "0836ac67f4084babbab15bc42f20a016",  // Master_CyberEagle_Claws_Ability
        };

        #endregion

        #region Known BlueprintNames

        // ========================================
        // ========================================
        private static readonly HashSet<string> RelocateBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "ServoskullPet_Redirect_Ability",
            "ServoskullPet_Redirect_SupportAbility",
            "RavenPet_Redirect_Ability",
            "RavenPet_Redirect_Support_Ability",
            "EaglePet_Ascend_Support_Ability",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> RelocateGuids = new()
        {
            "5376c2d18af1499db985fbde6d5fe1ce",  // ServoskullPet_Redirect_Ability
            "517b1451079843a2b88df9e52ea66a96",  // ServoskullPet_Redirect_SupportAbility
            "5f6ef4bf13754f7285ac540bfd2ee80f",  // RavenPet_Redirect_Ability
            "1300cf8d118b4910a4f93770ffa1b827",  // RavenPet_Redirect_Support_Ability
            "92e3e63c740e4bcfac0f392246766acb",  // EaglePet_Ascend_Support_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> NonDamagingDebuffGuids = new()
        {
            "8c86972daac142fea33bb3bc5c84396c",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> DamageDealingAbilityGuids = new()
        {
            "a2cca43669184eaa9f0da981f204e1c9",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> MedicaeBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "ServoskullPet_VitalitySignal_Ability",
            "ServoskullPet_VitalitySignal_BuffAlly",
            "VitalitySignal",
        };

        private static readonly HashSet<string> MedicaeGuids = new()
        {
            "62eeb81743734fc5b8fac71b34b14683",  // VitalitySignal
            "b535edd9eba84b3bbb38bcc399d48718",  // ServoskullPet_VitalitySignal_BuffAlly
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ExtrapolationBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "ServoskullPet_Expand_Ability",
            "Expand",
        };

        private static readonly HashSet<string> ExtrapolationGuids = new()
        {
            "d68b6efac32b4db7afaf7de694eab819",  // Expand (Extrapolation)
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> WarpRelayBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "RavenPet_Concentrate_Ability",
            "RavenPet_Concentrate_Support_Ability",
        };

        private static readonly HashSet<string> WarpRelayGuids = new()
        {
            "7962a71f962946258a64df9cd4b7c36a",  // RavenPet_Concentrate_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> CycleBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "RavenPet_Cycle_Ability",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ApprehendBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "MastiffPet_Apprehend_Ability",
            "MastiffPet_Apprehend",
        };

        private static readonly HashSet<string> ApprehendGuids = new()
        {
            "3311f1213a1e452c874ce2cde5c03f59",  // MastiffPet_Apprehend_Ability
            "5e3d39466761499389e5e4cbadb3d26c",  // Master_ArbitesCyberMastiff_ApprehendBite_Ability (Pet)
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> FastBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "MastiffPet_Fast_Ability",
        };

        private static readonly HashSet<string> FastGuids = new()
        {
            "05a10418b81049198fb5d792ca346f2f",  // MastiffPet_Fast_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> RoamBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "MastiffPet_Roam_Ability",
        };

        private static readonly HashSet<string> RoamGuids = new()
        {
            "b642b445adc04242ba616c3e98125972",  // MastiffPet_Roam_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ProtectBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "MastiffPet_Protect_Ability",
            "MastiffPet_Protect",
            "Master_ArbitesCyberMastiff_ProtectClaws_Ability",
        };

        private static readonly HashSet<string> ProtectGuids = new()
        {
            "78e7771b7c974111887e762d5e999a11",  // MastiffPet_Protect_Ability
            "0d91a5167a914e33a09ec1ec359dfa4e",  // Master_ArbitesCyberMastiff_ProtectClaws_Ability (Pet)
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ObstructVisionBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_ObstructVision_Ability",
            "EaglePet_Obstruct_Ability",
        };

        private static readonly HashSet<string> ObstructVisionGuids = new()
        {
            "9cea4a0c57c448f7a90c44998745bf96",  // EaglePet_ObstructVision_Ability
            "e985b758fa94464abfd506c773409571",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> AerialRushBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_AerialRush_Ability",
            "EaglePet_AerialRush_Ascended_Ability",
        };

        private static readonly HashSet<string> AerialRushGuids = new()
        {
            "95c502e72a6743d1ad0cbadf13051225",  // EaglePet_AerialRush_Ability
            "d830b9fd0e7240139d3f7381fa308ab7",  // EaglePet_AerialRush_Ascended_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> AerialRushSupportBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_AerialRush_Support_Ability",
            "EaglePet_AerialRush_Support_Ascended_Ability",
        };

        private static readonly HashSet<string> AerialRushSupportGuids = new()
        {
            "31e321c9332449c6a8531cb652b7290b",
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> BlindingDiveBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_BlindingDive_Ability",
        };

        private static readonly HashSet<string> BlindingDiveGuids = new()
        {
            "40bc0f9310894ee2ace0d60daafa3c19",  // EaglePet_BlindingDive_Ability
        };

        // Alias for backwards compatibility
        private static readonly HashSet<string> BlindingStrikeBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_BlindingDive_Ability",
            "EaglePet_BlindingStrike_Ability",
            "EaglePet_Blinding_Ability",
        };

        private static readonly HashSet<string> BlindingStrikeGuids = new()
        {
            "40bc0f9310894ee2ace0d60daafa3c19",  // EaglePet_BlindingDive_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ScreenBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "EaglePet_Screen_Ability",
        };

        private static readonly HashSet<string> ScreenGuids = new()
        {
            "ce847cb6b6074a528eaf4cc4479d4db0",  // EaglePet_Screen_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> JumpClawsBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Master_ArbitesCyberMastiff_JumpClaws_Ability",
        };

        private static readonly HashSet<string> JumpClawsGuids = new()
        {
            "7e363d7d17164736a6c4de8167ef9238",  // Master_ArbitesCyberMastiff_JumpClaws_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> MastiffClawsBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Master_ArbitesCyberMastiff_Claws_Ability",
        };

        private static readonly HashSet<string> MastiffClawsGuids = new()
        {
            "baaf91661f904a1d821996d1c8704d87",  // Master_ArbitesCyberMastiff_Claws_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> EagleClawsBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Master_CyberEagle_Claws_Ability",
        };

        private static readonly HashSet<string> EagleClawsGuids = new()
        {
            "0836ac67f4084babbab15bc42f20a016",  // Master_CyberEagle_Claws_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> ConcentrateBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "RavenPet_Concentrate_Ability",
        };

        private static readonly HashSet<string> ConcentrateGuids = new()
        {
            "7962a71f962946258a64df9cd4b7c36a",  // RavenPet_Concentrate_Ability
        };

        // ========================================
        // ========================================
        private static readonly HashSet<string> HexBlueprintNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "RavenPet_Hex_Ability",
        };

        private static readonly HashSet<string> HexGuids = new()
        {
            "319b06b3dbad4d47ae1dff5c1647f904",  // RavenPet_Hex_Ability
        };

        #endregion

        #region Common Abilities

        public static bool IsRelocateAbility(AbilityData ability)
        {
            return IsRelocateAbility(ability, null);
        }

        public static bool IsRelocateAbility(AbilityData ability, PetType? familiarType)
        {
            if (ability == null) return false;

            if (familiarType == PetType.Mastiff)
                return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && RelocateGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && RelocateBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        private const string ReactivateGuid = "374265cc61d5475898f17ac969795f7c";
        public static bool IsReactivateAbility(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                return ability.Blueprint?.AssetGuid?.ToString() == ReactivateGuid;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Servo-Skull Swarm Abilities

        public static bool IsExtrapolationTarget(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;

                if (IsAttackAbility(ability)) return false;

                if (IsPsychicAbility(ability)) return false;

                if (blueprint.CanTargetSelf && !blueprint.CanTargetFriends && !blueprint.CanTargetEnemies)
                    return false;

                if (blueprint.CanTargetPoint && !blueprint.CanTargetFriends && !blueprint.CanTargetEnemies)
                    return false;

                if (!blueprint.CanTargetFriends && !blueprint.CanTargetEnemies)
                    return false;

                if (IsExtraTurnAbility(ability)) return false;

                Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Valid Extrapolation target");
                return true;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[FamiliarAbilities] IsExtrapolationTarget error");
                return false;
            }
        }

        public static bool IsMedicaeSignal(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && MedicaeGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && MedicaeBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Psyber-Raven Abilities

        public static bool IsWarpRelayTarget(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;

                if (!IsPsychicAbility(ability)) return false;

                if (IsDamageDealingAbility(ability)) return false;

                if (blueprint.CanTargetSelf && !blueprint.CanTargetFriends && !blueprint.CanTargetEnemies)
                    return false;

                if (!blueprint.CanTargetFriends && !blueprint.CanTargetEnemies)
                    return false;

                if (IsExtraTurnAbility(ability)) return false;

                if (blueprint.CanTargetPoint && !blueprint.CanTargetEnemies)
                {
                    Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Point AOE - not Warp Relay target");
                    return false;
                }

                Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Valid Warp Relay target (Enemy={blueprint.CanTargetEnemies}, Friend={blueprint.CanTargetFriends})");
                return true;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[FamiliarAbilities] IsWarpRelayTarget error");
                return false;
            }
        }

        private static string _purificationDischargeGuid;
        public static bool IsPurificationDischarge(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);

                if (!string.IsNullOrEmpty(_purificationDischargeGuid) && guid == _purificationDischargeGuid)
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (string.IsNullOrEmpty(blueprintName)) return false;

                if (blueprintName.Equals("RavenPet_PurificationDischarge_Ability", StringComparison.OrdinalIgnoreCase) ||
                    blueprintName.Equals("PurificationDischarge", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(guid) && _purificationDischargeGuid == null)
                    {
                        _purificationDischargeGuid = guid;
                        Log.Persistence.Debug($"[FamiliarAbilities] PurificationDischarge GUID registered: {guid}");
                    }
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Cyber-Mastiff Abilities

        public static bool IsApprehendAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ApprehendGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && ApprehendBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsProtectAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ProtectGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && ProtectBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsFastAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && FastGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && FastBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsRoamAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && RoamGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && RoamBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Cyber-Eagle Abilities

        public static bool IsObstructVisionAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ObstructVisionGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && ObstructVisionBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsBlindingStrikeAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && BlindingDiveGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && BlindingStrikeBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAerialRushAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && AerialRushGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && AerialRushBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAerialRushSupportAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && AerialRushSupportGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && AerialRushSupportBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsMultiTargetFamiliarAbility(AbilityData ability)
        {
            if (ability == null) return false;

            if (IsAerialRushAbility(ability)) return true;

            if (IsAerialRushSupportAbility(ability)) return true;

            string guid = AbilityDatabase.GetGuid(ability);
            if (guid == "e985b758fa94464abfd506c773409571")
                return true;

            return false;
        }

        public static bool IsScreenAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ScreenGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && ScreenBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsBlindingDiveAbility(AbilityData ability)
        {
            return IsBlindingStrikeAbility(ability);
        }

        public static bool IsJumpClawsAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && JumpClawsGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && JumpClawsBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsMastiffClawsAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && MastiffClawsGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && MastiffClawsBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsEagleClawsAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && EagleClawsGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && EagleClawsBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsClawsAbility(AbilityData ability, PetType? familiarType = null)
        {
            if (ability == null) return false;

            if (familiarType.HasValue)
            {
                return familiarType.Value switch
                {
                    PetType.Mastiff => IsMastiffClawsAbility(ability),
                    PetType.Eagle => IsEagleClawsAbility(ability),
                    _ => false
                };
            }

            return IsMastiffClawsAbility(ability) || IsEagleClawsAbility(ability);
        }

        #endregion

        #region Servo-Skull Signal Abilities

        public static bool IsPrioritySignal(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                return guid == "33aa1b047d084a9b8faf534767a3a534";
            }
            catch
            {
                return false;
            }
        }

        public static bool IsVitalitySignal(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                return guid == "62eeb81743734fc5b8fac71b34b14683";
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Psyber-Raven Abilities

        public static bool IsConcentrateAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ConcentrateGuids.Contains(guid))
                    return true;

                string bpName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(bpName) && ConcentrateBlueprintNames.Contains(bpName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsHexAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && HexGuids.Contains(guid))
                    return true;

                string bpName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(bpName) && HexBlueprintNames.Contains(bpName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsCycleAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string bpName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(bpName) && CycleBlueprintNames.Contains(bpName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsRavenAttackAbility(AbilityData ability)
        {
            if (ability == null) return false;

            if (IsPurificationDischarge(ability)) return true;


            return false;
        }

        #endregion

        #region Keystone Detection

        public static bool IsKeystoneAbility(AbilityData ability, PetType type)
        {
            if (ability == null) return false;

            return type switch
            {
                PetType.ServoskullSwarm => IsExtrapolationKeystone(ability),
                PetType.Raven => IsWarpRelayKeystone(ability),
                PetType.Mastiff => IsApprehendAbility(ability),
                PetType.Eagle => IsObstructVisionAbility(ability),
                _ => false
            };
        }

        private static bool IsExtrapolationKeystone(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (!string.IsNullOrEmpty(guid) && ExtrapolationGuids.Contains(guid))
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && ExtrapolationBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsWarpRelayKeystone(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string blueprintName = ability.Blueprint?.name;
                if (!string.IsNullOrEmpty(blueprintName) && WarpRelayBlueprintNames.Contains(blueprintName))
                    return true;

                return false;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Helper Methods

        private static bool IsAttackAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;

                if (ability.Weapon != null) return true;

                if (blueprint.CanTargetEnemies && !blueprint.CanTargetFriends &&
                    blueprint.EffectOnEnemy == AbilityEffectOnUnit.Harmful)
                {
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsDamageDealingAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;

                string guid = blueprint.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(guid))
                {
                    if (DamageDealingAbilityGuids.Contains(guid))
                    {
                        Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Known damage-dealing (whitelisted GUID)");
                        return true;
                    }

                    if (NonDamagingDebuffGuids.Contains(guid))
                    {
                        Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Known non-damaging debuff (whitelisted GUID)");
                        return false;
                    }
                }

                if (ability.Weapon != null) return true;

                if (blueprint.IsAoEDamage) return true;

                // AttackAbilityType: Melee, Scatter, Pattern, SingleShot
                if (blueprint.AttackType.HasValue)
                {
                    Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Detected as damage-dealing (AttackType={blueprint.AttackType.Value})");
                    return true;
                }

                var runAction = BlueprintCache.GetCachedRunAction(blueprint);
                if (runAction?.Actions?.Actions != null)
                {
                    if (ContainsDamageAction(runAction.Actions.Actions))
                    {
                        Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Detected as damage-dealing (ContextActionDealDamage found in Actions)");
                        return true;
                    }
                }

                if (blueprint.CanTargetPoint && blueprint.CanTargetEnemies &&
                    !blueprint.CanTargetFriends && blueprint.EffectOnEnemy == AbilityEffectOnUnit.Harmful)
                {
                    Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Detected as damage-dealing (Point AOE enemy-only harmful)");
                    return true;
                }

                Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: No damage components found → non-damaging");
                return false;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[FamiliarAbilities] IsDamageDealingAbility error for {ability?.Name}");
                return false;
            }
        }

        private static bool ContainsDamageAction(Kingmaker.ElementsSystem.GameAction[] actions)
        {
            if (actions == null) return false;

            foreach (var action in actions)
            {
                if (action == null) continue;

                if (action is ContextActionDealDamage ||
                    action is ContextActionApplyDOT)
                {
                    return true;
                }

                try
                {
                    var actionType = action.GetType();

                    // ContextActionSavingThrow.Actions
                    var actionsField = actionType.GetField("Actions");
                    if (actionsField != null)
                    {
                        var nestedActionList = actionsField.GetValue(action);
                        if (nestedActionList != null)
                        {
                            var nestedActionsField = nestedActionList.GetType().GetField("Actions");
                            if (nestedActionsField != null)
                            {
                                var nestedActions = nestedActionsField.GetValue(nestedActionList) as Kingmaker.ElementsSystem.GameAction[];
                                if (nestedActions != null && ContainsDamageAction(nestedActions))
                                    return true;
                            }
                        }
                    }

                    // ContextActionConditionalSaved.Succeed/Failed
                    var succeedField = actionType.GetField("Succeed");
                    var failedField = actionType.GetField("Failed");

                    if (succeedField != null)
                    {
                        var succeedActionList = succeedField.GetValue(action);
                        if (succeedActionList != null)
                        {
                            var succeedActionsField = succeedActionList.GetType().GetField("Actions");
                            if (succeedActionsField != null)
                            {
                                var succeedActions = succeedActionsField.GetValue(succeedActionList) as Kingmaker.ElementsSystem.GameAction[];
                                if (succeedActions != null && ContainsDamageAction(succeedActions))
                                    return true;
                            }
                        }
                    }

                    if (failedField != null)
                    {
                        var failedActionList = failedField.GetValue(action);
                        if (failedActionList != null)
                        {
                            var failedActionsField = failedActionList.GetType().GetField("Actions");
                            if (failedActionsField != null)
                            {
                                var failedActions = failedActionsField.GetValue(failedActionList) as Kingmaker.ElementsSystem.GameAction[];
                                if (failedActions != null && ContainsDamageAction(failedActions))
                                    return true;
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        public static bool IsPsychicAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;

                return blueprint.IsPsykerAbility;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDamagingPsychicAttack(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                if (!IsPsychicAbility(ability)) return false;

                if (!IsDamageDealingAbility(ability)) return false;

                var blueprint = ability.Blueprint;
                if (blueprint == null) return false;
                if (!blueprint.CanTargetEnemies) return false;

                if (IsExtraTurnAbility(ability)) return false;

                Log.Persistence.Debug($"[FamiliarAbilities] {ability.Name}: Valid damaging psychic attack for Warp Relay");
                return true;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[FamiliarAbilities] IsDamagingPsychicAttack error");
                return false;
            }
        }

        private static string _extraTurnGuid;
        private static bool IsExtraTurnAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);

                if (!string.IsNullOrEmpty(_extraTurnGuid) && guid == _extraTurnGuid)
                    return true;

                string blueprintName = ability.Blueprint?.name;
                if (string.IsNullOrEmpty(blueprintName)) return false;

                if (blueprintName.Equals("BringItDown_ExtraTurn_Ability", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(guid) && _extraTurnGuid == null)
                    {
                        _extraTurnGuid = guid;
                        Log.Persistence.Debug($"[FamiliarAbilities] ExtraTurn GUID registered: {guid}");
                    }
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Orders the master gives the Cyber-Mastiff (Apprehend, Protect, Fast, Roam). They are planned by the familiar
        /// phases from situation.FamiliarAbilities, never as the master's own attacks.
        /// </summary>
        public static bool IsMastiffCommand(AbilityData ability)
            => IsApprehendAbility(ability) || IsProtectAbility(ability) || IsFastAbility(ability) || IsRoamAbility(ability);

        public static bool IsFamiliarAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = AbilityDatabase.GetGuid(ability);
                if (string.IsNullOrEmpty(guid)) return false;

                return ServoSkullAbilityGuids.Contains(guid) ||
                       PsyberRavenAbilityGuids.Contains(guid) ||
                       CyberMastiffAbilityGuids.Contains(guid) ||
                       CyberEagleAbilityGuids.Contains(guid);
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Ability Collection

        public static List<AbilityData> CollectFamiliarAbilities(
            Kingmaker.EntitySystem.Entities.BaseUnitEntity master,
            PetType familiarType)
        {
            var result = new List<AbilityData>();
            if (master == null) return result;

            try
            {
                var rawAbilities = master?.Abilities?.RawFacts;
                if (rawAbilities == null || rawAbilities.Count == 0)
                {
                    Log.Persistence.Debug($"[FamiliarAbilities] {master.CharacterName}: No abilities in RawFacts");
                    return result;
                }

                foreach (var fact in rawAbilities)
                {
                    var ability = fact?.Data;
                    if (ability?.Blueprint == null) continue;

                    if (IsReactivateAbility(ability))
                    {
                        Log.Persistence.Debug($"[FamiliarAbilities] Reactivate ability collected (always-collect bypass)");
                        result.Add(ability);
                        continue;
                    }
                    if (IsRelocateAbility(ability))
                    {
                        List<string> commonUnavailableReasons;
                        if (!GameInterface.CombatAPI.IsAbilityAvailable(ability, out commonUnavailableReasons))
                        {
                            Log.Persistence.Debug($"[FamiliarAbilities] Filtered out {ability.Name}: {string.Join(", ", commonUnavailableReasons)}");
                            continue;
                        }
                        result.Add(ability);
                        continue;
                    }

                    string bpName = ability.Blueprint.name ?? "";
                    if (!IsPetAbilityByName(bpName))
                        continue;

                    List<string> unavailableReasons;
                    if (!GameInterface.CombatAPI.IsAbilityAvailable(ability, out unavailableReasons))
                    {
                        Log.Persistence.Debug($"[FamiliarAbilities] Filtered out {ability.Name}: {string.Join(", ", unavailableReasons)}");
                        continue;
                    }

                    switch (familiarType)
                    {
                        case PetType.ServoskullSwarm:
                            if (IsMedicaeSignal(ability) || IsExtrapolationKeystone(ability) ||
                                IsPrioritySignal(ability) || IsVitalitySignal(ability))
                                result.Add(ability);
                            break;

                        case PetType.Raven:
                            if (IsRavenAttackAbility(ability))
                            {
                                if (GameInterface.FamiliarAPI.IsRavenOverchargeActive(master))
                                {
                                    Log.Persistence.Debug($"[FamiliarAbilities] Raven attack {ability.Name} collected (Overcharge active)");
                                    result.Add(ability);
                                }
                                else
                                {
                                    Log.Persistence.Debug($"[FamiliarAbilities] Raven attack {ability.Name} SKIPPED - Overcharge NOT active (self-damage risk!)");
                                }
                            }
                            else if (IsWarpRelayKeystone(ability) || IsConcentrateAbility(ability) ||
                                     IsHexAbility(ability) || IsCycleAbility(ability))
                            {
                                result.Add(ability);
                            }
                            break;

                        case PetType.Mastiff:
                            if (IsApprehendAbility(ability) || IsProtectAbility(ability) ||
                                IsFastAbility(ability) || IsRoamAbility(ability) ||
                                IsJumpClawsAbility(ability) || IsMastiffClawsAbility(ability))
                                result.Add(ability);
                            break;

                        case PetType.Eagle:
                            bool isMultiTarget = ability.Blueprint?.GetComponent<AbilityMultiTarget>() != null;
                            if (IsObstructVisionAbility(ability) || IsBlindingStrikeAbility(ability) ||
                                IsAerialRushAbility(ability) || IsScreenAbility(ability) ||
                                IsEagleClawsAbility(ability) || IsAerialRushSupportAbility(ability) ||
                                isMultiTarget)
                            {
                                if (isMultiTarget)
                                    Log.Persistence.Debug($"[FamiliarAbilities] Auto-collected MultiTarget: {ability.Name}");
                                result.Add(ability);
                            }
                            break;
                    }
                }

                Log.Persistence.Debug($"[FamiliarAbilities] Collected {result.Count} familiar abilities for {master.CharacterName} ({familiarType})");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[FamiliarAbilities] CollectFamiliarAbilities error");
            }

            return result;
        }

        private static bool IsPetAbilityByName(string blueprintName)
        {
            if (string.IsNullOrEmpty(blueprintName)) return false;

            return blueprintName.StartsWith("MastiffPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("EaglePet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("RavenPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("ServoskullPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("Pet_", StringComparison.OrdinalIgnoreCase);
        }

        public static List<AbilityData> FilterAbilitiesForFamiliarSpread(
            List<AbilityData> abilities,
            PetType familiarType)
        {
            var result = new List<AbilityData>();
            if (abilities == null) return result;

            foreach (var ability in abilities)
            {
                switch (familiarType)
                {
                    case PetType.ServoskullSwarm:
                        if (IsExtrapolationTarget(ability))
                            result.Add(ability);
                        break;

                    case PetType.Raven:
                        if (IsWarpRelayTarget(ability))
                            result.Add(ability);
                        break;

                }
            }

            return result;
        }

        #endregion
    }
}
