using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.EntitySystem.Stats.Base;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Data
{
    public static class AbilityDatabase
    {
        #region Data Structure

        public class AbilityInfo
        {
            public string Guid { get; }
            public string Name { get; }
            public AbilityTiming Timing { get; }
            public float HPThreshold { get; }
            public float TargetHPThreshold { get; }
            public AbilityFlags Flags { get; }

            /// <summary>
            /// Cells around the caster in which the ability hits or randomly targets creatures of either side
            /// (0 = none). Unusable while any ally is inside (CombatAPI.CanUseAbilityOn).
            /// </summary>
            public int AllyHitRadiusTiles { get; }

            public AbilityInfo(string guid, string name, AbilityTiming timing,
                float hpThreshold = 0f, float targetHP = 0f, AbilityFlags flags = AbilityFlags.None,
                int allyHitRadiusTiles = 0)
            {
                Guid = guid;
                Name = name;
                Timing = timing;
                HPThreshold = hpThreshold;
                TargetHPThreshold = targetHP;
                Flags = flags;
                AllyHitRadiusTiles = allyHitRadiusTiles;
            }

            public bool IsSingleUse => (Flags & AbilityFlags.SingleUse) != 0;
            public bool IsDangerous => (Flags & AbilityFlags.Dangerous) != 0;
        }

        #endregion

        #region GUID Database

        private static readonly Dictionary<string, AbilityInfo> Database = new()
        {
            // ========================================
            // ========================================

            // Run and Gun
            { "22a25a3e418246ccbe95f2cc81c17473", new AbilityInfo("22a25a3e418246ccbe95f2cc81c17473", "RunAndGun_HeavyBolter", AbilityTiming.PostFirstAction) },
            { "cfc7943b71f04a1c9be6465946fc9ee2", new AbilityInfo("cfc7943b71f04a1c9be6465946fc9ee2", "RunAndGun_Mob", AbilityTiming.PostFirstAction) },
            { "5e60764f84c94277ae6a78b63a1fd2aa", new AbilityInfo("5e60764f84c94277ae6a78b63a1fd2aa", "RunAndGun_Soldier", AbilityTiming.PostFirstAction) },
            { "4d36d2b6d17e41348a21dd4fc0f4f8fd", new AbilityInfo("4d36d2b6d17e41348a21dd4fc0f4f8fd", "RunAndGun", AbilityTiming.PostFirstAction, flags: AbilityFlags.SelfTargetOnly) },
            { "83de00a47cb74f518e127978d3049a6e", new AbilityInfo("83de00a47cb74f518e127978d3049a6e", "RunAndGun2", AbilityTiming.PostFirstAction, flags: AbilityFlags.SelfTargetOnly) },

            // Daring Breach
            { "51366be5481b4ca7b348d9ac69a79f46", new AbilityInfo("51366be5481b4ca7b348d9ac69a79f46", "DaringBreach", AbilityTiming.PostFirstAction, hpThreshold: 40f) },
            { "845a1ed417f2489489eab670b00b773a", new AbilityInfo("845a1ed417f2489489eab670b00b773a", "DaringBreach_Fighter", AbilityTiming.PostFirstAction, hpThreshold: 40f) },
            { "ed21642647a14ead9a09183cd5318d11", new AbilityInfo("ed21642647a14ead9a09183cd5318d11", "DaringBreach_Ultimate", AbilityTiming.PostFirstAction, hpThreshold: 40f) },

            // ========================================
            // ========================================

            { "cd42292391e74ba7809d0600ddb43a8d", new AbilityInfo("cd42292391e74ba7809d0600ddb43a8d", "DefensiveStance", AbilityTiming.PreCombatBuff, flags: AbilityFlags.IsDefensiveStance) },
            { "dfda4e8761d44549b0e70b10a71947fc", new AbilityInfo("dfda4e8761d44549b0e70b10a71947fc", "DefensiveStance_Recover", AbilityTiming.PreCombatBuff, flags: AbilityFlags.IsDefensiveStance) },
            { "39247f7f6f024676a693a7e04fcc631d", new AbilityInfo("39247f7f6f024676a693a7e04fcc631d", "DefensiveStance_Vanguard", AbilityTiming.PreCombatBuff, flags: AbilityFlags.IsDefensiveStance) },

            { "0b693a158fed42a387d5f61ff6f0ae4c", new AbilityInfo("0b693a158fed42a387d5f61ff6f0ae4c", "Bulwark", AbilityTiming.PreCombatBuff, flags: AbilityFlags.IsDefensiveStance) },
            { "b064fd994f804996afc43725ffb75f7c", new AbilityInfo("b064fd994f804996afc43725ffb75f7c", "Bulwark_Strategy", AbilityTiming.PreCombatBuff, flags: AbilityFlags.IsDefensiveStance) },

            // Other Buffs
            { "3e34d7ddd1dc4cc580dc8a578cc09beb", new AbilityInfo("3e34d7ddd1dc4cc580dc8a578cc09beb", "AuraOfFaith", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },
            { "4eda9e3c69b24a8f866a21ba0f935a09", new AbilityInfo("4eda9e3c69b24a8f866a21ba0f935a09", "FinestHour", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },
            { "93d58dfeb6c648858c130e0a902f6ed6", new AbilityInfo("93d58dfeb6c648858c130e0a902f6ed6", "ForcefulStrike", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },
            { "51fe0021d50d4e3b8ce96c4bd7fe6b56", new AbilityInfo("51fe0021d50d4e3b8ce96c4bd7fe6b56", "BlessedBullets", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "f6a60b4556214528b0ce295c4f69306e", new AbilityInfo("f6a60b4556214528b0ce295c4f69306e", "StalwartDefense", AbilityTiming.TurnEnding, flags: AbilityFlags.IsDefensiveStance) },
            { "a77c8eee6d684e9587f6be5b10f93bb7", new AbilityInfo("a77c8eee6d684e9587f6be5b10f93bb7", "Overwatch", AbilityTiming.TurnEnding, flags: AbilityFlags.PointTarget | AbilityFlags.IsDefensiveStance) },

            // ========================================
            // ========================================

            { "98f4a31b68e446ad9c63411c7b349146", new AbilityInfo("98f4a31b68e446ad9c63411c7b349146", "Reload", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },
            { "b1704fc05eeb406ba23158061e765cac", new AbilityInfo("b1704fc05eeb406ba23158061e765cac", "Reload_NoAoO", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },
            { "121068f8b70641458b24b3edc31f9132", new AbilityInfo("121068f8b70641458b24b3edc31f9132", "Reload_Plasma", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },
            { "1e3a9caa44f04f7696ad5bd4ec4056a3", new AbilityInfo("1e3a9caa44f04f7696ad5bd4ec4056a3", "Reload_Kellermoph", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },
            { "1cedb5f0cf104f57a88f91168e4c0df8", new AbilityInfo("1cedb5f0cf104f57a88f91168e4c0df8", "Reload_PostCombat", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },
            { "afb34784b5f742b980cb0a3d46c9abe3", new AbilityInfo("afb34784b5f742b980cb0a3d46c9abe3", "WeaponReload", AbilityTiming.Reload, flags: AbilityFlags.IsReloadAbility) },

            // ========================================
            // ========================================

            { "742ab23861c544b38f26e17175d17183", new AbilityInfo("742ab23861c544b38f26e17175d17183", "Taunt", AbilityTiming.Taunt, flags: AbilityFlags.IsTauntAbility) },
            { "46e7a840c3d04703b154660efb45538b", new AbilityInfo("46e7a840c3d04703b154660efb45538b", "Taunt_Vanguard", AbilityTiming.Taunt, flags: AbilityFlags.IsTauntAbility) },
            { "a8c7d8404d104d4dad2d460ec2b470ee", new AbilityInfo("a8c7d8404d104d4dad2d460ec2b470ee", "Taunt_Servoskull", AbilityTiming.Taunt, flags: AbilityFlags.IsTauntAbility) },
            { "13e41af1d54c458da81050336ce8e0fc", new AbilityInfo("13e41af1d54c458da81050336ce8e0fc", "MockingCry", AbilityTiming.Taunt, flags: AbilityFlags.PointTarget | AbilityFlags.IsTauntAbility) },
            { "383d89aaa52f4c3f8e19a02659ce19e7", new AbilityInfo("383d89aaa52f4c3f8e19a02659ce19e7", "ProvocatorHelm", AbilityTiming.Taunt, flags: AbilityFlags.IsTauntAbility) },
            { "beef5bd0b6724e5c8373fb9fbcd34084", new AbilityInfo("beef5bd0b6724e5c8373fb9fbcd34084", "TauntTargetAbility", AbilityTiming.Taunt, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsTauntAbility) },

            // ========================================
            // ========================================

            { "6a4c3b65dff840e0aab5966ffe8aa7ba", new AbilityInfo("6a4c3b65dff840e0aab5966ffe8aa7ba", "DeathSentence", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },
            { "5b8545bc7a90491d865410a585071efe", new AbilityInfo("5b8545bc7a90491d865410a585071efe", "MissionComplete", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },
            { "cf6c3356a9b44dd7badea16a625687be", new AbilityInfo("cf6c3356a9b44dd7badea16a625687be", "MissionComplete_Sub", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },
            { "ed10346264414140936abd17d6c5b445", new AbilityInfo("ed10346264414140936abd17d6c5b445", "TwilightDismantle", AbilityTiming.Finisher, targetHP: 25f, flags: AbilityFlags.IsFinisherAbility) },
            { "614fe492067d4b50b03695782af00f00", new AbilityInfo("614fe492067d4b50b03695782af00f00", "PowerMaulFinish", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },
            { "70b2fcb4c67544da847ea8e0792191d5", new AbilityInfo("70b2fcb4c67544da847ea8e0792191d5", "InstantExecution_Desperate", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },
            { "ed15e7b6f9cc4d2f9d0f3c6e3c3a4b1c", new AbilityInfo("ed15e7b6f9cc4d2f9d0f3c6e3c3a4b1c", "BringItDown_Execute", AbilityTiming.Finisher, targetHP: 30f, flags: AbilityFlags.IsFinisherAbility) },

            // ========================================
            // HeroicAct - Momentum 175+
            // ========================================

            { "635161f3087c4294bf39c5fefe3d01af", new AbilityInfo("635161f3087c4294bf39c5fefe3d01af", "ChainLightning", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "fda0e6fc865d4712a8dd48a63bce326e", new AbilityInfo("fda0e6fc865d4712a8dd48a63bce326e", "NurglesGift", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "234425ce980548588fc9bb0fbd08497b", new AbilityInfo("234425ce980548588fc9bb0fbd08497b", "DataBlessing", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.AllyTarget) },
            { "ac688f9b6e8443da8380431780785eb8", new AbilityInfo("ac688f9b6e8443da8380431780785eb8", "PrecisionTuning", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.AllyTarget) },
            { "1497623133f74bcabd797aecdab2bb05", new AbilityInfo("1497623133f74bcabd797aecdab2bb05", "InstantExecution_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "8dfbb8da5a3b4a5b83e45934661fdd82", new AbilityInfo("8dfbb8da5a3b4a5b83e45934661fdd82", "Cannibalize", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "bba2c59af522402f8a6c2690256b1f8e", new AbilityInfo("bba2c59af522402f8a6c2690256b1f8e", "EndlessSlaughter", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "1a0e3b0471da4d61be248f36eac5fdaa", new AbilityInfo("1a0e3b0471da4d61be248f36eac5fdaa", "Frenzy", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "7a05cb34622f47fb8e704cebbfab3df8", new AbilityInfo("7a05cb34622f47fb8e704cebbfab3df8", "IncendiaryRounds", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "189ed32cd3c746078d63bd98c58ef05f", new AbilityInfo("189ed32cd3c746078d63bd98c58ef05f", "PainRetribution", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "8f34b8e6b92e48e09d411e34de5e5462", new AbilityInfo("8f34b8e6b92e48e09d411e34de5e5462", "SwiftAttack", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "49977f6a6b414182bb6af1f130073981", new AbilityInfo("49977f6a6b414182bb6af1f130073981", "TzeentchTerror", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "741837887a4f429193ba44ad3948a71a", new AbilityInfo("741837887a4f429193ba44ad3948a71a", "Overdose", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "f8629a743eaf414eb8bf79edee9b02d0", new AbilityInfo("f8629a743eaf414eb8bf79edee9b02d0", "LifeDrain", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "14c15a3b56d54b30addcc1df8f4a6420", new AbilityInfo("14c15a3b56d54b30addcc1df8f4a6420", "LifeDrain_Sculptor", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "1598fb26e644442098e72562537ae660", new AbilityInfo("1598fb26e644442098e72562537ae660", "DeathSentence_Divination", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "84ddefd28f224d5fb3f5e176375c1f05", new AbilityInfo("84ddefd28f224d5fb3f5e176375c1f05", "Inferno", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "bdde427505b14cd68b20ab0d915d5fe3", new AbilityInfo("bdde427505b14cd68b20ab0d915d5fe3", "EmperorsWrath", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "9edd0e95bfea4532b764920a7b7f67bf", new AbilityInfo("9edd0e95bfea4532b764920a7b7f67bf", "Binding", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },
            { "5b19d80b3d694f77b84c2b38a04efe8f", new AbilityInfo("5b19d80b3d694f77b84c2b38a04efe8f", "DeathPhantom", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },

            // ========================================
            // ========================================

            { "374265cc61d5475898f17ac969795f7c", new AbilityInfo("374265cc61d5475898f17ac969795f7c", "Master_Reactivate_Ability_01", AbilityTiming.Healing) },

            { "083d5280759b4ed3a2d0b61254653273", new AbilityInfo("083d5280759b4ed3a2d0b61254653273", "Medikit", AbilityTiming.Healing) },
            { "b6e3c9398ea94c75afdbf61633ce2f85", new AbilityInfo("b6e3c9398ea94c75afdbf61633ce2f85", "Medikit_BattleMedic", AbilityTiming.Healing) },
            { "dd2e9a6170b448d4b2ec5a7fe0321e65", new AbilityInfo("dd2e9a6170b448d4b2ec5a7fe0321e65", "CombatStimMedikit", AbilityTiming.Healing) },
            { "ededbc48a7f24738a0fdb708fc48bb4c", new AbilityInfo("ededbc48a7f24738a0fdb708fc48bb4c", "MedicMedikit", AbilityTiming.Healing) },
            { "1359b77cf6714555895e2d3577f6f9b9", new AbilityInfo("1359b77cf6714555895e2d3577f6f9b9", "GladiatorHealKit", AbilityTiming.Healing) },
            { "48ac9afb9b6d4caf8d488ea85d3d60ac", new AbilityInfo("48ac9afb9b6d4caf8d488ea85d3d60ac", "SkinPatch", AbilityTiming.Healing) },
            { "2e9a23383b574408b4acdf6b62f6ed9b", new AbilityInfo("2e9a23383b574408b4acdf6b62f6ed9b", "LabourerMedikit", AbilityTiming.Healing) },
            { "2081944e0fd8481e84c30ec03cfdc04e", new AbilityInfo("2081944e0fd8481e84c30ec03cfdc04e", "ProperCare", AbilityTiming.Healing) },
            { "d722bfac662c40f9b2a47dc6ea70d00a", new AbilityInfo("d722bfac662c40f9b2a47dc6ea70d00a", "LargeMedikit", AbilityTiming.Healing) },
            { "0a88bfaa16ff41ea847ea14f58b384da", new AbilityInfo("0a88bfaa16ff41ea847ea14f58b384da", "TraumaCare", AbilityTiming.Healing) },
            { "6aa84dbf3a3d4ae4a50db8425dc9e62e", new AbilityInfo("6aa84dbf3a3d4ae4a50db8425dc9e62e", "BasicMedikit", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsConsumable) },
            { "12e98698daeb44748efed608fedc4645", new AbilityInfo("12e98698daeb44748efed608fedc4645", "ExtendedMedikit", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsConsumable) },
            { "c888846cba094af0a56f7036e3fc0854", new AbilityInfo("c888846cba094af0a56f7036e3fc0854", "BlastMedikit", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsConsumable) },
            { "7218ef4b24b04fe89ab460f960c0b769", new AbilityInfo("7218ef4b24b04fe89ab460f960c0b769", "Medikit_Argenta", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "590c990c1d684fd09ae883754d28a8ac", new AbilityInfo("590c990c1d684fd09ae883754d28a8ac", "BloodOath", AbilityTiming.Marker, hpThreshold: 70f, flags: AbilityFlags.EnemyTarget | AbilityFlags.SingleUse) },
            { "858e841542554025bc3ecdb6336b87ea", new AbilityInfo("858e841542554025bc3ecdb6336b87ea", "Ensanguinate", AbilityTiming.PreAttackBuff, hpThreshold: 40f, flags: AbilityFlags.SelfTargetOnly) },
            { "566b140329b3441aafa971d729124947", new AbilityInfo("566b140329b3441aafa971d729124947", "RecklessDecision", AbilityTiming.SelfDamage, hpThreshold: 80f) },
            { "29b7ab2d3e2640f3ad20a5c44c300346", new AbilityInfo("29b7ab2d3e2640f3ad20a5c44c300346", "HyperMetabolism", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SingleUse | AbilityFlags.AllyTarget) },

            // ========================================
            // ========================================

            { "1a508a8b705e427aa00dcae2bdba407e", new AbilityInfo("1a508a8b705e427aa00dcae2bdba407e", "LidlessGaze_Mob", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "b932b545f5d8460ab562b0003294e775", new AbilityInfo("b932b545f5d8460ab562b0003294e775", "LidlessGaze", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "b79546d74c044b2e936362536656ab6f", new AbilityInfo("b79546d74c044b2e936362536656ab6f", "BladeDance_Master", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "e955823f54d24088ae1fdefe88d3684d", new AbilityInfo("e955823f54d24088ae1fdefe88d3684d", "BladeDance_Reaper", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },

            // ========================================
            // ========================================

            { "197b8a8a12b0442db7ffee1067cf3d97", new AbilityInfo("197b8a8a12b0442db7ffee1067cf3d97", "ExposeWeakness", AbilityTiming.Debuff) },
            { "c8b1b420e52c46699781bf2789e9905c", new AbilityInfo("c8b1b420e52c46699781bf2789e9905c", "ExposeWeakness_Sub", AbilityTiming.Debuff) },
            { "91d40472299d48ffa675c249c4226d64", new AbilityInfo("91d40472299d48ffa675c249c4226d64", "AssignObjective", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },

            { "502b9195c84c42c5b180f3f63ed7955c", new AbilityInfo("502b9195c84c42c5b180f3f63ed7955c", "AnalyzeEnemies", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },
            { "18f968c992344aa08d873bab8ae6a7af", new AbilityInfo("18f968c992344aa08d873bab8ae6a7af", "AnalyzeEnemies_Mob", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },
            { "aa56d3dd1b744673ba16672a1ea1cfb1", new AbilityInfo("aa56d3dd1b744673ba16672a1ea1cfb1", "AnalyzeEnemies_OffbeatSight", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },
            { "50dd16833a7a4ffcaab972fe3fca3980", new AbilityInfo("50dd16833a7a4ffcaab972fe3fca3980", "AnalyzeEnemies_Starport", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            { "0b8058ef3f33406faebea94ee7967d66", new AbilityInfo("0b8058ef3f33406faebea94ee7967d66", "MachineSpiritBanishment", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "aedb4d2a2fd049db9c3f61b6737043a4", new AbilityInfo("aedb4d2a2fd049db9c3f61b6737043a4", "Intimidation", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "6f6d2e22b4e744dd9e777b769c1aa167", new AbilityInfo("6f6d2e22b4e744dd9e777b769c1aa167", "JointAnalysis", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "7b00b5ea0dc246e1a304619d5678ca5b", new AbilityInfo("7b00b5ea0dc246e1a304619d5678ca5b", "PreciseAttack", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "2a417cde46674ae0a5da8dcfd9ec621d", new AbilityInfo("2a417cde46674ae0a5da8dcfd9ec621d", "TacticalKnowledge", AbilityTiming.PreCombatBuff, flags: AbilityFlags.PointTarget) },

            // ========================================
            // ========================================

            { "c78506dd0e14f7c45a599990e4e65038", new AbilityInfo("c78506dd0e14f7c45a599990e4e65038", "Charge", AbilityTiming.GapCloser) },
            { "40800d54d3d64c7cb2d746cc2cce9a1b", new AbilityInfo("40800d54d3d64c7cb2d746cc2cce9a1b", "Charge_CSM", AbilityTiming.GapCloser) },
            { "67f785ba0562480697aa3735bdd9e0c2", new AbilityInfo("67f785ba0562480697aa3735bdd9e0c2", "Charge_Uralon", AbilityTiming.GapCloser) },
            { "4955b43454f6488f82892e166c76c995", new AbilityInfo("4955b43454f6488f82892e166c76c995", "Charge_Fighter", AbilityTiming.GapCloser) },
            { "d9f20b396eb64a4293c9e3bd3270e0dc", new AbilityInfo("d9f20b396eb64a4293c9e3bd3270e0dc", "UnstoppableOnslaught", AbilityTiming.GapCloser) },
            { "8fed5098066b48efa1e09a14f7b8f6c6", new AbilityInfo("8fed5098066b48efa1e09a14f7b8f6c6", "Ambush_Ambull", AbilityTiming.GapCloser) },
            { "c3e407372e02483e87b350235fc409f0", new AbilityInfo("c3e407372e02483e87b350235fc409f0", "AmbushTeleport_Ambull", AbilityTiming.GapCloser) },

            { "95c502e72a6743d1ad0cbadf13051225", new AbilityInfo("95c502e72a6743d1ad0cbadf13051225", "EaglePet_AerialRush_Ability", AbilityTiming.FamiliarOnly) },
            { "d830b9fd0e7240139d3f7381fa308ab7", new AbilityInfo("d830b9fd0e7240139d3f7381fa308ab7", "EaglePet_AerialRush_Ascended_Ability", AbilityTiming.FamiliarOnly) },


            // ── Coverage audit (ability_audit.tsv) ──
            // Never auto-cast (out of combat) / drawback abilities weighed only by DrawbackAbilityPlanner and NavigatorComboPlanner
            { "781913c543fe4a63ba54949f8c990ef5", new AbilityInfo("781913c543fe4a63ba54949f8c990ef5", "Common_Respec_Ability", AbilityTiming.ManualOnly) },
            { "84927ce321304848a1e3ce85cd69d803", new AbilityInfo("84927ce321304848a1e3ce85cd69d803", "Cassia_Insanity_Ability", AbilityTiming.DrawbackGated) },
            { "eee557ad43424730967029f9b661ef1e", new AbilityInfo("eee557ad43424730967029f9b661ef1e", "Jae_Insanity_Ability", AbilityTiming.DrawbackGated) },
            { "10c621946e0f42c28207cf2c3425a2c6", new AbilityInfo("10c621946e0f42c28207cf2c3425a2c6", "DarkestHour_Tortures_Insanity_Ability", AbilityTiming.DrawbackGated) },
            { "494d85f6ee314a5ba31077a3848ec7d0", new AbilityInfo("494d85f6ee314a5ba31077a3848ec7d0", "Idira_Insanity_Ability", AbilityTiming.DrawbackGated) },
            // Overseer commands to Psyber-Raven / Cyber-Eagle / Servo-skull / Cyber-Mastiff: planned only from
            // situation.FamiliarAbilities; otherwise they read as the master's own attacks and buffs
            { "7962a71f962946258a64df9cd4b7c36a", new AbilityInfo("7962a71f962946258a64df9cd4b7c36a", "RavenPet_Concentrate_Ability", AbilityTiming.FamiliarOnly) },
            { "5f6ef4bf13754f7285ac540bfd2ee80f", new AbilityInfo("5f6ef4bf13754f7285ac540bfd2ee80f", "RavenPet_Redirect_Ability", AbilityTiming.FamiliarOnly) },
            { "40bc0f9310894ee2ace0d60daafa3c19", new AbilityInfo("40bc0f9310894ee2ace0d60daafa3c19", "EaglePet_BlindingDive_Ability", AbilityTiming.FamiliarOnly) },
            { "9cea4a0c57c448f7a90c44998745bf96", new AbilityInfo("9cea4a0c57c448f7a90c44998745bf96", "EaglePet_ObstructVision_Ability", AbilityTiming.FamiliarOnly) },
            { "ce847cb6b6074a528eaf4cc4479d4db0", new AbilityInfo("ce847cb6b6074a528eaf4cc4479d4db0", "EaglePet_Screen_Ability", AbilityTiming.FamiliarOnly) },
            { "b1ad536a308a4cb49e0c1c4d31c3ee25", new AbilityInfo("b1ad536a308a4cb49e0c1c4d31c3ee25", "MastiffPet_Jump_New_Ability", AbilityTiming.FamiliarOnly) },
            { "1bdeaab7c66c44a09357141ff127f5ba", new AbilityInfo("1bdeaab7c66c44a09357141ff127f5ba", "MastiffPet_Growl_Ability", AbilityTiming.FamiliarOnly) },
            // Abilities that hit every creature in their area, allies included
            { "87be0b4299564f34802f8b339bba05fd", new AbilityInfo("87be0b4299564f34802f8b339bba05fd", "PsychicAssault", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "bf7ae08a8fdf4132ada27388339fcf89", new AbilityInfo("bf7ae08a8fdf4132ada27388339fcf89", "Zealot_ChainingSweep_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "1de6126f0cfc404691f49f43d19cc22f", new AbilityInfo("1de6126f0cfc404691f49f43d19cc22f", "Zealot_StrikingWave_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "e68ac4d106ab4202bcc9f518cbb3b4f2", new AbilityInfo("e68ac4d106ab4202bcc9f518cbb3b4f2", "Zealot_Keystone_ZealousThrow_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            // Shattering chains Thunderous Echo from creature to creature within 1 cell: an ally within 2 cells of the
            // Zealot (adjacent to a hit creature) can be caught. Unchained Punishment hits all adjacent creatures.
            { "0994bb2bd5a942de8df25e8476ecf73e", new AbilityInfo("0994bb2bd5a942de8df25e8476ecf73e", "Zealot_Shattering_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous | AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 2) },
            { "966fd5ecd9e7431095e94a4506aa73ed", new AbilityInfo("966fd5ecd9e7431095e94a4506aa73ed", "Zealot_Ultimate_Ability", AbilityTiming.HeroicAct, flags: AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 2) },
            { "81ab147960504518bc651860e3f731c5", new AbilityInfo("81ab147960504518bc651860e3f731c5", "Zealot_Ultimate_Ability_Desperate", AbilityTiming.DesperateMeasure, flags: AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 2) },
            // Zealot self-buffs (Ardour; Focused Throw readies the next Zealous Throw)
            { "bde9511b428c4cd9bae433520ee74848", new AbilityInfo("bde9511b428c4cd9bae433520ee74848", "Zealot_Keystone_Ardour_Ability", AbilityTiming.PreAttackBuff) },
            { "9fd4fbefb64d41e194245fd940cc13d9", new AbilityInfo("9fd4fbefb64d41e194245fd940cc13d9", "Zealot_FocusedThrow_Ability", AbilityTiming.PreAttackBuff) },
            // Zealot abilities the game casts on its own (from Zealous Throw, Shattering, Striking Wave, the Heroic Act),
            // never by a button press: the follow-up that hands AP back after a throw, the echo damage, Shattering's
            // chain and the Heroic Act's after-move strike.
            { "0990e9c78dc44568a0657909f68d0d38", new AbilityInfo("0990e9c78dc44568a0657909f68d0d38", "Zealot_Keystone_ZealousThrow_MP_Ability", AbilityTiming.ManualOnly) },
            { "10270e196aaf4e079e54bdeb91ec8b84", new AbilityInfo("10270e196aaf4e079e54bdeb91ec8b84", "Zealot_Keystone_ThunderousEcho_Damage_Ability", AbilityTiming.ManualOnly) },
            { "0a7e907732d54f76a9b2a4f7a02e3745", new AbilityInfo("0a7e907732d54f76a9b2a4f7a02e3745", "Zealot_Shattering_Echo_Damage_Ability", AbilityTiming.ManualOnly) },
            { "33da5f6ca967478eacd31236720fc268", new AbilityInfo("33da5f6ca967478eacd31236720fc268", "Zealot_Shattering_Support_Ability", AbilityTiming.ManualOnly) },
            { "966963c9a539400eabe7b24a7d6ec499", new AbilityInfo("966963c9a539400eabe7b24a7d6ec499", "Zealot_StrikingWave_Echo_Damage_Ability", AbilityTiming.ManualOnly) },
            { "b4c944d00e614529909f9ad37477fec7", new AbilityInfo("b4c944d00e614529909f9ad37477fec7", "Zealot_Ultimate_AfterMove_Ability", AbilityTiming.ManualOnly) },
            // Crowd control / taunt / marker
            { "37a95446c4e74c77bf46439923527646", new AbilityInfo("37a95446c4e74c77bf46439923527646", "LureAbility", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },
            { "83ba6c3c742242889a5e7e466f0fe5d5", new AbilityInfo("83ba6c3c742242889a5e7e466f0fe5d5", "Zealot_SacrificeThyself_Ability", AbilityTiming.Taunt, flags: AbilityFlags.SelfTargetOnly) },
            { "e2af8c0124f94ca5b9a8b3f91982908a", new AbilityInfo("e2af8c0124f94ca5b9a8b3f91982908a", "Assassin_Keystone_Ability", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },
            // Second-weapon variants of registered main-hand abilities
            { "fc2a9216b0d94e82a6e280175d47bc50", new AbilityInfo("fc2a9216b0d94e82a6e280175d47bc50", "KillingEdge_SecondHand", AbilityTiming.Finisher, targetHP: 50f, flags: AbilityFlags.EnemyTarget) },
            { "16de22d7b144415f8c80d8294bd6256c", new AbilityInfo("16de22d7b144415f8c80d8294bd6256c", "DeathWhisper_SecondHand", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            // Ulfar's Unbridled Ferocity: Go for the Throat on a random creature within 9 cells, ally or enemy, 5 times
            { "61ec1e422e7d44c19bdddc90be8c7e94", new AbilityInfo("61ec1e422e7d44c19bdddc90be8c7e94", "Ulfar_Insanity_Ability", AbilityTiming.PreAttackBuff,
                flags: AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 9) },

            // Cyber-Mastiff commands the master gives (the mastiff does the damage). Planned only by the familiar
            // phases (PlanFamiliarApprehend etc.); otherwise they read as the master's own attacks and replace his weapons.
            { "3311f1213a1e452c874ce2cde5c03f59", new AbilityInfo("3311f1213a1e452c874ce2cde5c03f59", "MastiffPet_Apprehend_Ability", AbilityTiming.FamiliarOnly) },
            { "05a10418b81049198fb5d792ca346f2f", new AbilityInfo("05a10418b81049198fb5d792ca346f2f", "MastiffPet_Fast_Ability", AbilityTiming.FamiliarOnly) },
            { "78e7771b7c974111887e762d5e999a11", new AbilityInfo("78e7771b7c974111887e762d5e999a11", "MastiffPet_Protect_Ability", AbilityTiming.FamiliarOnly) },
            { "b642b445adc04242ba616c3e98125972", new AbilityInfo("b642b445adc04242ba616c3e98125972", "MastiffPet_Roam_Ability", AbilityTiming.FamiliarOnly) },

            // ========================================
            // ========================================

            { "7720d74e51f94184bb43b97ce9c9e53f", new AbilityInfo("7720d74e51f94184bb43b97ce9c9e53f", "ShapeFlames", AbilityTiming.DOTIntensify) },
            { "24f1e49a2294434da2dc17edb6808517", new AbilityInfo("24f1e49a2294434da2dc17edb6808517", "FanTheFlames", AbilityTiming.DOTIntensify) },
            { "cb3a7a2b865d424183d290b4ff8d3f34", new AbilityInfo("cb3a7a2b865d424183d290b4ff8d3f34", "FanTheFlames_EnemiesOnly", AbilityTiming.DOTIntensify) },

            // ========================================
            // ========================================

            { "7b68b4aa3c024f348a20dce3ef172e40", new AbilityInfo("7b68b4aa3c024f348a20dce3ef172e40", "ChainLightning", AbilityTiming.ChainEffect, flags: AbilityFlags.SingleUse) },
            { "3c48374cbe244fc2bb8b6293230a6829", new AbilityInfo("3c48374cbe244fc2bb8b6293230a6829", "ChainLightning_Desperate", AbilityTiming.ChainEffect, flags: AbilityFlags.SingleUse) },

            // ========================================
            // ========================================

            { "b97c9e76f6ca46d3bb8ccd86baa9d7c9", new AbilityInfo("b97c9e76f6ca46d3bb8ccd86baa9d7c9", "HuntDownThePrey", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },
            { "56bd0b3c54784098ae7044ceae173c7c", new AbilityInfo("56bd0b3c54784098ae7044ceae173c7c", "PaveTheTrail", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },
            { "43ee13d74e824d07a0fa2a651c23df40", new AbilityInfo("43ee13d74e824d07a0fa2a651c23df40", "ChoosePrey_Noble", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },

            { "4696f02da13b4596b941bb950d945a05", new AbilityInfo("4696f02da13b4596b941bb950d945a05", "SwornEnemy", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },

            { "0fab919b33634efcbd04f8ff99b7958d", new AbilityInfo("0fab919b33634efcbd04f8ff99b7958d", "ExterminationMark", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },
            { "542f7f3cab6a41a6859da3ba9c984168", new AbilityInfo("542f7f3cab6a41a6859da3ba9c984168", "ExterminationMark_New", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "4d2f2a839d2340388d45cf4cf66c947b", new AbilityInfo("4d2f2a839d2340388d45cf4cf66c947b", "Endure", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsDefensiveStance) },

            { "54f73c2523524544a8d7ffc3807056f0", new AbilityInfo("54f73c2523524544a8d7ffc3807056f0", "BreakThrough", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "6f1b7cfb48a0450cb85ce8a8879502de", new AbilityInfo("6f1b7cfb48a0450cb85ce8a8879502de", "DeathFromAbove", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget | AbilityFlags.DamagesAdjacentOnLanding) },

            { "780c0fb08c2e4205a8f6df9b9fc2ed3b", new AbilityInfo("780c0fb08c2e4205a8f6df9b9fc2ed3b", "DeathFromAbove_Free", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget | AbilityFlags.DamagesAdjacentOnLanding) },
            { "bdb0bd56d86a45dc914226ea4704f5f6", new AbilityInfo("bdb0bd56d86a45dc914226ea4704f5f6", "DeathFromAbove_Spring", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget | AbilityFlags.DamagesAdjacentOnLanding) },
            { "2fe0f07d130c4af2ab23a9ce75efad5a", new AbilityInfo("2fe0f07d130c4af2ab23a9ce75efad5a", "DeathFromAbove_Targeted", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget | AbilityFlags.DamagesAdjacentOnLanding) },
            { "4c8e11fc01cc4923895e0246be178aea", new AbilityInfo("4c8e11fc01cc4923895e0246be178aea", "DeathFromAbove_Ultimate", AbilityTiming.GapCloser, flags: AbilityFlags.EnemyTarget) },

            { "d52b8f3b44434f2798cd3a01c97fd1ed", new AbilityInfo("d52b8f3b44434f2798cd3a01c97fd1ed", "DeathWaltz_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "e90bd23750dc4390a9bff3d8c3abab0b", new AbilityInfo("e90bd23750dc4390a9bff3d8c3abab0b", "DeathWaltz_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "3774147440ac412a876725b9b2b24682", new AbilityInfo("3774147440ac412a876725b9b2b24682", "OathOfVengeance", AbilityTiming.PreCombatBuff, hpThreshold: 70f, flags: AbilityFlags.AllyTarget) },

            { "ce30e102719a4671b660ffe5bff7c43d", new AbilityInfo("ce30e102719a4671b660ffe5bff7c43d", "CaptiveAudience", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "1798e1237504457db15655280481d549", new AbilityInfo("1798e1237504457db15655280481d549", "AcrobaticArtistry", AbilityTiming.TurnEnding, flags: AbilityFlags.SelfTargetOnly) },

            { "8b7bcaa093224422ac66c80ffcf69f6d", new AbilityInfo("8b7bcaa093224422ac66c80ffcf69f6d", "VeilOfBlades", AbilityTiming.TurnEnding, hpThreshold: 70f, flags: AbilityFlags.PointTarget) },

            // { "e955823f54d24088ae1fdefe88d3684d", new AbilityInfo("e955823f54d24088ae1fdefe88d3684d", "BladeDance", AbilityTiming.Normal, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsWeaponAttack) },

            // ========================================
            // ========================================

            { "c9dba0331212410dabe7dd2e19c52cd3", new AbilityInfo("c9dba0331212410dabe7dd2e19c52cd3", "KillingEdge", AbilityTiming.Finisher, targetHP: 50f, flags: AbilityFlags.EnemyTarget) },

            { "c62c629dde5843a99a511997646a95f3", new AbilityInfo("c62c629dde5843a99a511997646a95f3", "ElusiveShadow", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "e80e1c231c0e4d658ff9731d91dc2294", new AbilityInfo("e80e1c231c0e4d658ff9731d91dc2294", "FeintingAttack", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d8dd5aa174fb49a4b493ba266dece9af", new AbilityInfo("d8dd5aa174fb49a4b493ba266dece9af", "PoisedToStrike", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            { "33214b7215b442519f4303bcd4a8ab34", new AbilityInfo("33214b7215b442519f4303bcd4a8ab34", "DeathWhisper", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "af4b536f77d14e12907337ff0efb7f76", new AbilityInfo("af4b536f77d14e12907337ff0efb7f76", "DanseMacabre", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget) },

            // ========================================
            // ========================================

            { "4b247404899148edb98585496b072dde", new AbilityInfo("4b247404899148edb98585496b072dde", "CautiousApproach", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsCautiousApproach) },

            { "142b89c8df7f4b2795c45243fde0a169", new AbilityInfo("142b89c8df7f4b2795c45243fde0a169", "ConfidentApproach", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.IsConfidentApproach) },

            { "fe85384efebb4d38b71738594746e413", new AbilityInfo("fe85384efebb4d38b71738594746e413", "DevastatingAttack", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "abc65b0bb19641228b32bf007f1aaaa0", new AbilityInfo("abc65b0bb19641228b32bf007f1aaaa0", "Wildfire", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "f4dfd57e9b204e1e8d7eb2bb61a9ac11", new AbilityInfo("f4dfd57e9b204e1e8d7eb2bb61a9ac11", "HeroicSacrifice_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "ee309bc21c4a48b1ab8a825de8e447ff", new AbilityInfo("ee309bc21c4a48b1ab8a825de8e447ff", "SteadySuperiority_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "22d6c1b32a6d47f4899a370e28cf16f9", new AbilityInfo("22d6c1b32a6d47f4899a370e28cf16f9", "Kick", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "9c78e44bf8ff44a9afff8370c673c9ad", new AbilityInfo("9c78e44bf8ff44a9afff8370c673c9ad", "VoiceOfCommand", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "32c0e0539f8548b08780089f8006f54a", new AbilityInfo("32c0e0539f8548b08780089f8006f54a", "AirOfAuthority", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "3a4d9ccff9cf40bd88fa018e05ec550d", new AbilityInfo("3a4d9ccff9cf40bd88fa018e05ec550d", "TakeAim", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "b509a3ee5ab44253b4b859dd5f3dbffb", new AbilityInfo("b509a3ee5ab44253b4b859dd5f3dbffb", "BreakTheirRanks", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "cb64551ce0234a85880bd0d8da91637f", new AbilityInfo("cb64551ce0234a85880bd0d8da91637f", "MoveMoveMove", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "083057fc1a6b47f29ea0409337135030", new AbilityInfo("083057fc1a6b47f29ea0409337135030", "GetBackInTheFight", AbilityTiming.Healing, flags: AbilityFlags.AllyTarget) },

            { "33c8c9db91694ca6ad3eff26e36dd0af", new AbilityInfo("33c8c9db91694ca6ad3eff26e36dd0af", "FinestHour_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.AllyTarget) },

            { "3f78bec2aea340a780e47f0a2a8dfb5f", new AbilityInfo("3f78bec2aea340a780e47f0a2a8dfb5f", "FinestHour_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.AllyTarget) },

            { "f6998735d21d42f7b23afe1485735f73", new AbilityInfo("f6998735d21d42f7b23afe1485735f73", "BringItDown", AbilityTiming.PostFirstAction, flags: AbilityFlags.AllyTarget) },

            // ========================================
            // ========================================

            { "7cdf3a1dd3b5477096e008492e738587", new AbilityInfo("7cdf3a1dd3b5477096e008492e738587", "CombatTactics_Frontline", AbilityTiming.PositionalBuff, flags: AbilityFlags.PointTarget) },
            { "bc99e6ba256f45368bc6bc529e59effd", new AbilityInfo("bc99e6ba256f45368bc6bc529e59effd", "CombatTactics_Backline", AbilityTiming.PositionalBuff, flags: AbilityFlags.PointTarget) },
            { "b1e24d15bb6841d89b9873829f7b3ba5", new AbilityInfo("b1e24d15bb6841d89b9873829f7b3ba5", "CombatTactics_Rear", AbilityTiming.PositionalBuff, flags: AbilityFlags.PointTarget) },

            { "7005fbf810a64264893cd18fc0187b39", new AbilityInfo("7005fbf810a64264893cd18fc0187b39", "BlitzStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },
            { "b6fa6a9130a64255933ca0144f28dd03", new AbilityInfo("b6fa6a9130a64255933ca0144f28dd03", "CombatLocusStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },
            { "ab86bcee2036424c90dd12c2ad3fab39", new AbilityInfo("ab86bcee2036424c90dd12c2ad3fab39", "KillzoneStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },
            { "7a5637714948456686eeaafa37f51813", new AbilityInfo("7a5637714948456686eeaafa37f51813", "OverwhelmingStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },
            { "111f6e8111ae4d30a9d5d6d06027281d", new AbilityInfo("111f6e8111ae4d30a9d5d6d06027281d", "StrongholdStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },
            { "0e89f6eda1ae4960aeebfed0737289a3", new AbilityInfo("0e89f6eda1ae4960aeebfed0737289a3", "TrenchlineStratagem", AbilityTiming.Stratagem, flags: AbilityFlags.PointTarget) },

            // Take and Hold (Heroic/Desperate)
            { "7684e69f9b404160af35e83ffa349d66", new AbilityInfo("7684e69f9b404160af35e83ffa349d66", "TakeAndHold_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.PointTarget) },
            { "a17db52789a74e85b24600c5081eb2e3", new AbilityInfo("a17db52789a74e85b24600c5081eb2e3", "TakeAndHold_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.PointTarget) },

            // ========================================
            // ========================================

            { "305858b91e6e4d89bff75431fa6030e6", new AbilityInfo("305858b91e6e4d89bff75431fa6030e6", "Fervour", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "b34dd87c65af46c69c35502e3e1cfe93", new AbilityInfo("b34dd87c65af46c69c35502e3e1cfe93", "Inspire", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "ca8040427b6d4a3d859991b62609b318", new AbilityInfo("ca8040427b6d4a3d859991b62609b318", "Linchpin", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "60a2011e90b949f2a38fe4a6cefb5100", new AbilityInfo("60a2011e90b949f2a38fe4a6cefb5100", "PressTheAdvantage", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "70ab234e53764c85a6f3d19de7bb182d", new AbilityInfo("70ab234e53764c85a6f3d19de7bb182d", "Strongpoint", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "7a6c78a5bc854a2b95aa9b3cc3e2a094", new AbilityInfo("7a6c78a5bc854a2b95aa9b3cc3e2a094", "FinalSalvo_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "4d45e7405f2a40e8899c48c0c2634f66", new AbilityInfo("4d45e7405f2a40e8899c48c0c2634f66", "CommandingBarrage_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "650c67473864408e95c835e25f640c8d", new AbilityInfo("650c67473864408e95c835e25f640c8d", "CarnivalOfPain_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "3bd371f9808649088757dbf8f0f1f577", new AbilityInfo("3bd371f9808649088757dbf8f0f1f577", "CarnivalOfPain_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "fd305e7458de42b5a28fa8b80437cf03", new AbilityInfo("fd305e7458de42b5a28fa8b80437cf03", "Aggravate", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "914b9182e9634dd1a3139c16485d091f", new AbilityInfo("914b9182e9634dd1a3139c16485d091f", "DebilitatingShot", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "cfdb72a6653c49ffa792fa99abfed128", new AbilityInfo("cfdb72a6653c49ffa792fa99abfed128", "VitalStrike", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "401f97698d794e058adf5bee28aa2f1e", new AbilityInfo("401f97698d794e058adf5bee28aa2f1e", "GiftOfAgony", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d0c7cc80880242b1ba1ded8192c53ea4", new AbilityInfo("d0c7cc80880242b1ba1ded8192c53ea4", "TerrifyingStrike", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },


            // ========================================
            // ========================================

            { "3705e0ad78154ee0bd6436fc15dac784", new AbilityInfo("3705e0ad78154ee0bd6436fc15dac784", "WarpCurseUnleashed", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            { "8b97251d56204c40904d06c927930572", new AbilityInfo("8b97251d56204c40904d06c927930572", "RevealTheLight", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "fdce618ea795493cac808e02871b429a", new AbilityInfo("fdce618ea795493cac808e02871b429a", "MendReality", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "ec639338f11e49b1a75a7b9757a77076", new AbilityInfo("ec639338f11e49b1a75a7b9757a77076", "HeldInMyGaze", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            { "d2a3ffe8100b4e7983ca87b2b76a6cc0", new AbilityInfo("d2a3ffe8100b4e7983ca87b2b76a6cc0", "ZoneOfFear", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "17077e37decf427db1a049ea25bb2b66", new AbilityInfo("17077e37decf427db1a049ea25bb2b66", "NotchOfPurpose", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "b0d4e6b6b3534497bb21590826c34d13", new AbilityInfo("b0d4e6b6b3534497bb21590826c34d13", "PointOfCuriosity", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "9043cccc4e3a4aef82d86f4c46052dc6", new AbilityInfo("9043cccc4e3a4aef82d86f4c46052dc6", "ScourgeOfTheRedTide", AbilityTiming.Normal, flags: AbilityFlags.PointTarget) },

            { "8167e54cf7d44b9e8bb34d67bc55ff2a", new AbilityInfo("8167e54cf7d44b9e8bb34d67bc55ff2a", "SpotOfApathy", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "3db1b866b28e4256b359b89f45a6f38a", new AbilityInfo("3db1b866b28e4256b359b89f45a6f38a", "WakingNightmare", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "08767fbd714148ae88d5b1daf1dbc327", new AbilityInfo("08767fbd714148ae88d5b1daf1dbc327", "ImmolateTheSoul", AbilityTiming.Normal, flags: AbilityFlags.PointTarget) },

            // ========================================
            // ========================================

            { "b113924f2ec847e5ae0ccbc76809b704", new AbilityInfo("b113924f2ec847e5ae0ccbc76809b704", "OnTheGround", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d606790f85ec4a02867fcc3c8ef62236", new AbilityInfo("d606790f85ec4a02867fcc3c8ef62236", "ShieldOfTheLex", AbilityTiming.PreCombatBuff, flags: AbilityFlags.EnemyTarget) },

            { "4e6482c67f0548668107514fd187dadd", new AbilityInfo("4e6482c67f0548668107514fd187dadd", "DeathSentence_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse) },

            { "def7164545244af28d52cd38d0502525", new AbilityInfo("def7164545244af28d52cd38d0502525", "DoubleSlug", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "b6e6d67ba6cb4fae9bd717b1b05b15fa", new AbilityInfo("b6e6d67ba6cb4fae9bd717b1b05b15fa", "ThatsAnOrder", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            // ========================================
            // ========================================

            { "ea17b46c1c2b42518605df74849c2e5e", new AbilityInfo("ea17b46c1c2b42518605df74849c2e5e", "WildHunt_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "39809f7335f542c587678086db6ce338", new AbilityInfo("39809f7335f542c587678086db6ce338", "WildHunt_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "a78f3ecf5c024fac860fc2beaa63a8f9", new AbilityInfo("a78f3ecf5c024fac860fc2beaa63a8f9", "ClaimTheBounty", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "0d8923eff3f94a5faf71bfe36ca19d70", new AbilityInfo("0d8923eff3f94a5faf71bfe36ca19d70", "PiercingShot", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "f333222c78614e6fb8ca145dd8cafcf6", new AbilityInfo("f333222c78614e6fb8ca145dd8cafcf6", "CullTheBold", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "1394e5c9a6a347db841d961a87f375f4", new AbilityInfo("1394e5c9a6a347db841d961a87f375f4", "JoinThePack", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "9216a3659b1a4111a35d3eafe05f8921", new AbilityInfo("9216a3659b1a4111a35d3eafe05f8921", "SetTheTrap", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },


            // ========================================
            // ========================================

            { "f51d5d8fdc8e49c4828c0180868e0be9", new AbilityInfo("f51d5d8fdc8e49c4828c0180868e0be9", "Invigorate", AbilityTiming.Healing, flags: AbilityFlags.AllyTarget) },

            { "d4d5ca2a8f2d42ad82029a102ca0504a", new AbilityInfo("d4d5ca2a8f2d42ad82029a102ca0504a", "IronArm", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "1161a6715442449da47157aa60274a42", new AbilityInfo("1161a6715442449da47157aa60274a42", "Regeneration", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "b83829b067534eb0aaadab90b4d86452", new AbilityInfo("b83829b067534eb0aaadab90b4d86452", "WarpSpeed", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "0fd6606266b245d19127ff2bf44e0d52", new AbilityInfo("0fd6606266b245d19127ff2bf44e0d52", "Enfeeble", AbilityTiming.Debuff, flags: AbilityFlags.PointTarget) },

            { "fb5efed90c6442acb6f9c756905072eb", new AbilityInfo("fb5efed90c6442acb6f9c756905072eb", "SyphonLife", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "65791f6355c04864b890c9e964b9c372", new AbilityInfo("65791f6355c04864b890c9e964b9c372", "SyphonLife_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },


            // ========================================
            // ========================================

            { "109578dd4983405a8b1261db279f3ada", new AbilityInfo("109578dd4983405a8b1261db279f3ada", "MoltenMan", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "321a9274e3454d69ada142f4ce540b12", new AbilityInfo("321a9274e3454d69ada142f4ce540b12", "FireStorm", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "a2cca43669184eaa9f0da981f204e1c9", new AbilityInfo("a2cca43669184eaa9f0da981f204e1c9", "Ignite", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "8e54302d79784976a0fb95308d7f2fef", new AbilityInfo("8e54302d79784976a0fb95308d7f2fef", "Incinerate", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "f31807528a974b86aa0910e46b844e9b", new AbilityInfo("f31807528a974b86aa0910e46b844e9b", "MoltenBeam", AbilityTiming.Normal, flags: AbilityFlags.PointTarget) },

            { "8a759cdc2b754309b1fb75397798fbf1", new AbilityInfo("8a759cdc2b754309b1fb75397798fbf1", "Inferno", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "c4ea2ad9fe1e4509916cb5f1787b1530", new AbilityInfo("c4ea2ad9fe1e4509916cb5f1787b1530", "Inferno_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },


            // ========================================
            // ========================================

            { "4a7f14d3eed040fca5d96b51b4d070b1", new AbilityInfo("4a7f14d3eed040fca5d96b51b4d070b1", "Forewarning", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "133771a21537411d989c1954e1fd7b23", new AbilityInfo("133771a21537411d989c1954e1fd7b23", "PerfectTiming", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "8ebd436eedfe4f9fb8b705b043eeaf67", new AbilityInfo("8ebd436eedfe4f9fb8b705b043eeaf67", "Precognition", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "2a8341087cbb458b95bbe882a366642f", new AbilityInfo("2a8341087cbb458b95bbe882a366642f", "Prescience", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "03d350e9f0a048e393cb8665934a72ec", new AbilityInfo("03d350e9f0a048e393cb8665934a72ec", "PropheticIntervention", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "f03c1b80631e412490316e47528c211f", new AbilityInfo("f03c1b80631e412490316e47528c211f", "Foreboding", AbilityTiming.PositionalBuff, flags: AbilityFlags.PointTarget) },

            { "26787468defa42598581625e2164ffd8", new AbilityInfo("26787468defa42598581625e2164ffd8", "Consign", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "d1c22cdb445543a08b6dbc9867503572", new AbilityInfo("d1c22cdb445543a08b6dbc9867503572", "HammerOfTheEmperor", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "c096aedc367c4cfe8c8ed8507319ebab", new AbilityInfo("c096aedc367c4cfe8c8ed8507319ebab", "ShieldOfTheEmperor", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "20d5376f942f454daf37f2b81a81e7b1", new AbilityInfo("20d5376f942f454daf37f2b81a81e7b1", "SwordOfFaith", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "6285e5ba2a804e3d9df1dd5f7fa819f2", new AbilityInfo("6285e5ba2a804e3d9df1dd5f7fa819f2", "WordOfTheEmperor", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "e85dbed4375f441ea3749c122666ea0e", new AbilityInfo("e85dbed4375f441ea3749c122666ea0e", "InscribedSoul", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "050815b9d2e947acb13b81072f9b7210", new AbilityInfo("050815b9d2e947acb13b81072f9b7210", "LightOfTheEmperor", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "560aa7c658a441df8bb4b2f9f431064b", new AbilityInfo("560aa7c658a441df8bb4b2f9f431064b", "EmperorsWrath", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "7039f3b35fc5487e9b6c64909062ea04", new AbilityInfo("7039f3b35fc5487e9b6c64909062ea04", "EmperorsWrath_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "4b401c668e0d46a7a09dba9d5480cdaa", new AbilityInfo("4b401c668e0d46a7a09dba9d5480cdaa", "PurgeSoul", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "33ca35c54b144fc984850b48e8946aae", new AbilityInfo("33ca35c54b144fc984850b48e8946aae", "SwordOfFaith_Area", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "94010e117c664f7fbe431f0cf60ada4b", new AbilityInfo("94010e117c664f7fbe431f0cf60ada4b", "SwordOfFaith_Line", AbilityTiming.Normal, flags: AbilityFlags.PointTarget) },

            { "10e7e13789744f6096808eb93852057d", new AbilityInfo("10e7e13789744f6096808eb93852057d", "SwordOfFaith_Wide", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            // ========================================
            // ========================================

            { "5a328c19cc214780b878be2183550910", new AbilityInfo("5a328c19cc214780b878be2183550910", "VisionOfDeath", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "8986fa989c474068b160ab1af21d763c", new AbilityInfo("8986fa989c474068b160ab1af21d763c", "VisionOfDeath_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.EnemyTarget) },

            { "fa305ba4e2aa48f394608d1ccfc6d385", new AbilityInfo("fa305ba4e2aa48f394608d1ccfc6d385", "PsychicScream", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "3bc17e7685f343a39b6a800f7f95a623", new AbilityInfo("3bc17e7685f343a39b6a800f7f95a623", "MindBond", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "3180fee0775146bc905322a318e93600", new AbilityInfo("3180fee0775146bc905322a318e93600", "Dominate", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            { "8c86972daac142fea33bb3bc5c84396c", new AbilityInfo("8c86972daac142fea33bb3bc5c84396c", "SensoryDeprivation", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "c69d2b34dcb64d91bf12308930079e0c", new AbilityInfo("c69d2b34dcb64d91bf12308930079e0c", "ControlledShot", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d42db343de7e4b08a3ea0d7bc36af41f", new AbilityInfo("d42db343de7e4b08a3ea0d7bc36af41f", "RapidFire", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "530b6d2cefef42f180b90c7bdbb99f90", new AbilityInfo("530b6d2cefef42f180b90c7bdbb99f90", "RevelInSlaughter_Soldier", AbilityTiming.RighteousFury, flags: AbilityFlags.SelfTargetOnly) },

            { "1ac5c22b5f0c47b380b7205696e8409e", new AbilityInfo("1ac5c22b5f0c47b380b7205696e8409e", "Marksmanship_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "446277008fe14da194116dc74d804a13", new AbilityInfo("446277008fe14da194116dc74d804a13", "Marksmanship_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "60c599a47ab74425a6bfeb53828db0b0", new AbilityInfo("60c599a47ab74425a6bfeb53828db0b0", "ControlledBurst", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "81ccaba57178473da52e89e99a42392a", new AbilityInfo("81ccaba57178473da52e89e99a42392a", "ConcentratedFire", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "9b09708aa0c244a6bc4a8e46d69c5884", new AbilityInfo("9b09708aa0c244a6bc4a8e46d69c5884", "SoldierDash", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget | AbilityFlags.IsRetreatCapable) },

            // ========================================
            // ========================================

            { "dac2896f1b4249648300531819f4d31d", new AbilityInfo("dac2896f1b4249648300531819f4d31d", "FightMe", AbilityTiming.Taunt, flags: AbilityFlags.AllyTarget | AbilityFlags.IsTauntAbility) },

            { "6d2666949acd442bac7a4ab914af0b1f", new AbilityInfo("6d2666949acd442bac7a4ab914af0b1f", "FollowMyLead", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "7ae3192702484df78a4c60498c692972", new AbilityInfo("7ae3192702484df78a4c60498c692972", "UnyieldingGuardian_Desperate", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "a356b5f227ac466798f1970b6b841a67", new AbilityInfo("a356b5f227ac466798f1970b6b841a67", "UnyieldingGuardian_Heroic", AbilityTiming.HeroicAct, flags: AbilityFlags.SingleUse | AbilityFlags.SelfTargetOnly) },

            { "1743ffd4b1ea4410846d3dae710e7479", new AbilityInfo("1743ffd4b1ea4410846d3dae710e7479", "WallOfStone", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "a39d7daf9b884978a66ef00675b2766f", new AbilityInfo("a39d7daf9b884978a66ef00675b2766f", "FollowMyLead_Move", AbilityTiming.GapCloser, flags: AbilityFlags.AllyTarget) },

            // ========================================
            // ========================================

            { "f6d693dbff0d44eb9590684241e63ef3", new AbilityInfo("f6d693dbff0d44eb9590684241e63ef3", "Slice", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget | AbilityFlags.IsWeaponAttack) },

            { "ad2a77c5012c4ffd9a19204dcf794266", new AbilityInfo("ad2a77c5012c4ffd9a19204dcf794266", "RecklessStrike", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "801926b855d64391b465b6d75796a19a", new AbilityInfo("801926b855d64391b465b6d75796a19a", "RecklessRush", AbilityTiming.PostFirstAction, flags: AbilityFlags.SelfTargetOnly) },

            { "3f268aa2ef7e4e5d9ce59f3684720265", new AbilityInfo("3f268aa2ef7e4e5d9ce59f3684720265", "BattleFury", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "97169b556af54603aead9ae5c2987886", new AbilityInfo("97169b556af54603aead9ae5c2987886", "CombatRespite", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly) },

            { "ee90113ce57a49fa91e1e68b32038ecf", new AbilityInfo("ee90113ce57a49fa91e1e68b32038ecf", "DistractingShots", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "62a871b645a043c2ac382e3aacaa1bd1", new AbilityInfo("62a871b645a043c2ac382e3aacaa1bd1", "HitAndRun", AbilityTiming.PostFirstAction, flags: AbilityFlags.SelfTargetOnly) },

            { "4e735a40e44d44d38b2429e3398420f4", new AbilityInfo("4e735a40e44d44d38b2429e3398420f4", "VeteranOverwatch", AbilityTiming.TurnEnding, flags: AbilityFlags.SelfTargetOnly) },

            { "c4c290fbbffe4c308b6c83de1f5b0bc8", new AbilityInfo("c4c290fbbffe4c308b6c83de1f5b0bc8", "TrenchBuilding", AbilityTiming.TurnEnding, flags: AbilityFlags.SelfTargetOnly) },
            { "92683f12e42a4263b117ab12edb321bf", new AbilityInfo("92683f12e42a4263b117ab12edb321bf", "ReadyGo_Soldier", AbilityTiming.TurnEnding, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "b1cf4ee797fd4a468bf5ace36624a185", new AbilityInfo("b1cf4ee797fd4a468bf5ace36624a185", "CognitiveOptimisation", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "95c75fde7c314366b771bcd0b116feee", new AbilityInfo("95c75fde7c314366b771bcd0b116feee", "MechadendritePush", AbilityTiming.Normal, flags: AbilityFlags.EnemyTarget) },

            { "79102af99dfc48598e6f481da707e815", new AbilityInfo("79102af99dfc48598e6f481da707e815", "MachineRepair", AbilityTiming.Healing, flags: AbilityFlags.AllyTarget) },

            { "3a3b073676b24e7ead880363fef1bbaf", new AbilityInfo("3a3b073676b24e7ead880363fef1bbaf", "MechadendriteMedicae", AbilityTiming.Healing, flags: AbilityFlags.AllyTarget) },

            { "8d222d9e5e99413ba82137f943130d11", new AbilityInfo("8d222d9e5e99413ba82137f943130d11", "HumilityProtocol", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "dcf8b79fbea545df84696f07d5b8d354", new AbilityInfo("dcf8b79fbea545df84696f07d5b8d354", "MachineSpiritAbsolute", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "95cdd5f42ef5480d9fadd9e0acee641b", new AbilityInfo("95cdd5f42ef5480d9fadd9e0acee641b", "MachineSpiritCommunion", AbilityTiming.Debuff, flags: AbilityFlags.EnemyTarget) },

            // ========================================
            // ========================================

            { "bbb1398ebbbe41c6b6224e1057dcde46", new AbilityInfo("bbb1398ebbbe41c6b6224e1057dcde46", "AllCornered", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d68b6efac32b4db7afaf7de694eab819", new AbilityInfo("d68b6efac32b4db7afaf7de694eab819", "Expand", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "33aa1b047d084a9b8faf534767a3a534", new AbilityInfo("33aa1b047d084a9b8faf534767a3a534", "PrioritySignal", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "62eeb81743734fc5b8fac71b34b14683", new AbilityInfo("62eeb81743734fc5b8fac71b34b14683", "VitalitySignal", AbilityTiming.Healing, flags: AbilityFlags.SelfTargetOnly) },

            { "5376c2d18af1499db985fbde6d5fe1ce", new AbilityInfo("5376c2d18af1499db985fbde6d5fe1ce", "Redirect", AbilityTiming.GapCloser, flags: AbilityFlags.PointTarget) },


            { "131a915efeb5488fa080ec0c8d7b8dfb", new AbilityInfo("131a915efeb5488fa080ec0c8d7b8dfb", "AdvancedTracking_Servoskull", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "0aeb900a31c44a158215d8380fea50bf", new AbilityInfo("0aeb900a31c44a158215d8380fea50bf", "AdvancedTracking_Raven", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "d9580c9bca3d4b068905ba234623cf6a", new AbilityInfo("d9580c9bca3d4b068905ba234623cf6a", "RavenStabilize", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            { "319b06b3dbad4d47ae1dff5c1647f904", new AbilityInfo("319b06b3dbad4d47ae1dff5c1647f904", "RavenHex", AbilityTiming.Debuff, flags: AbilityFlags.SelfTargetOnly) },

            { "78e54abc64dc4935a4b481f9ca745c27", new AbilityInfo("78e54abc64dc4935a4b481f9ca745c27", "RavenCycle", AbilityTiming.FamiliarOnly, flags: AbilityFlags.SelfTargetOnly) },

            { "8e7ca949c71e4350a758336d13fd5d93", new AbilityInfo("8e7ca949c71e4350a758336d13fd5d93", "StrategicAdaptation", AbilityTiming.PreCombatBuff, flags: AbilityFlags.SelfTargetOnly) },

            // ========================================
            // ========================================

            { "cce96eda109f4431941cb5c240040657", new AbilityInfo("cce96eda109f4431941cb5c240040657", "AtAllCosts", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget | AbilityFlags.SingleUse) },

            { "c5f67e2e411d441292360a24e64c609d", new AbilityInfo("c5f67e2e411d441292360a24e64c609d", "ShowThePath", AbilityTiming.PreCombatBuff, flags: AbilityFlags.AllyTarget) },

            { "033f85024e87491e9aad22b1b4d25c44", new AbilityInfo("033f85024e87491e9aad22b1b4d25c44", "VigilBeyondTime", AbilityTiming.Marker, flags: AbilityFlags.EnemyTarget) },

            // Consolidation (Overseer): dashes the master to the familiar's position. A Cyber-Mastiff is usually
            // biting an enemy, so as a leftover-AP "buff" it dropped the master into melee. Normal movement already
            // keeps the master within familiar range, so the AI never casts it.
            { "f9bdfe87ada64747aa0165adb7d48cef", new AbilityInfo("f9bdfe87ada64747aa0165adb7d48cef", "Consolidation", AbilityTiming.FamiliarOnly, flags: AbilityFlags.SelfTargetOnly) },
        };

        #endregion

        #region Core Methods

        public static string GetGuid(AbilityData ability)
        {
            try
            {
                return ability?.Blueprint?.AssetGuid?.ToString();
            }
            catch
            {
                return null;
            }
        }

        public static AbilityInfo GetInfo(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            return Database.TryGetValue(guid, out var info) ? info : null;
        }

        public static AbilityInfo GetInfo(AbilityData ability)
        {
            string guid = GetGuid(ability);
            return GetInfo(guid);
        }

        public static System.Collections.Generic.IEnumerable<AbilityInfo> GetAllInfos()
        {
            return Database.Values;
        }

        public static AbilityTiming GetTiming(AbilityData ability)
        {
            var info = GetInfo(ability);
            if (info != null) return info.Timing;

            var auto = AutoDetectTiming(ability);
            if (Main.IsDebugEnabled && ability != null)
            {
                try
                {
                    var guid = ability.Blueprint?.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid) && _dbMissLoggedGuids.Add(guid))
                        Logging.Log.Analysis.Debug($"[GetTiming] DB miss: {ability.Name} ({guid}) → AutoDetect={auto}");
                }
                catch { }
            }
            return auto;
        }

        private static readonly System.Collections.Generic.HashSet<string> _dbMissLoggedGuids = new System.Collections.Generic.HashSet<string>();

        private static AbilityTiming AutoDetectTiming(AbilityData ability)
        {
            try
            {
                var bp = ability?.Blueprint;
                if (bp == null) return AbilityTiming.Normal;

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════
                var classData = CombatAPI.GetClassificationData(ability);

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════
                bool isHeroicAct = classData.IsHeroicAct;
                bool isDesperateMeasure = classData.IsDesperateMeasure;
                bool isCharge = classData.IsCharge;
                bool isMoveUnit = classData.IsMoveUnit;
                bool isStratagem = classData.IsStratagem;
                bool isAoE = classData.IsAoE;
                bool isAoEDamage = classData.IsAoE && classData.EffectOnEnemy == AbilityEffectOnUnit.Harmful;
                bool isBurst = classData.IsBurst;
                bool isGrenade = classData.IsGrenade;
                bool isPsyker = classData.IsPsychic;
                bool isWeaponAbility = classData.IsWeaponAbility;
                bool notOffensive = classData.NotOffensive;
                bool canTargetSelf = classData.CanTargetSelf;
                bool canTargetEnemies = classData.CanTargetEnemies;
                bool canTargetFriends = classData.CanTargetFriends;
                bool canTargetPoint = classData.CanTargetPoint;
                bool canTargetDead = classData.CanTargetDead;

                var effectOnAlly = classData.EffectOnAlly;
                var effectOnEnemy = classData.EffectOnEnemy;
                var aoETargets = classData.AoETargets;
                var range = classData.Range;
                int aoERadius = classData.AoERadius;

                bool hasHardCC = classData.HasHardCC;   // Stun, Paralysis, Sleep, Petrified
                bool hasSoftCC = classData.HasCC && !hasHardCC; // Fear, Confusion, etc.
                bool hasDebuff = classData.HasDebuff;   // Sickened, Curse, etc.
                bool hasDOT = classData.HasDOT;         // Fire, Acid, Poison, Bleed
                bool hasDangerous = classData.HasDangerousEffect; // PsychicPhenomena, Death

                bool hasWeapon = ability.Weapon != null;
                bool hasMultiTarget = BlueprintCache.IsMultiTarget(ability);

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (isHeroicAct)
                    return AbilityTiming.HeroicAct;

                if (isDesperateMeasure)
                    return AbilityTiming.DesperateMeasure;

                if (isStratagem)
                    return AbilityTiming.Stratagem;

                if (isCharge || isMoveUnit)
                    return AbilityTiming.GapCloser;

                if (isGrenade)
                    return AbilityTiming.Grenade;

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (hasHardCC && canTargetEnemies && effectOnEnemy == AbilityEffectOnUnit.Harmful)
                    return AbilityTiming.CrowdControl;

                if (hasDangerous && effectOnAlly == AbilityEffectOnUnit.Harmful)
                    return AbilityTiming.DangerousAoE;

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (hasMultiTarget)
                    return AbilityTiming.FamiliarOnly;

                var runAction = BlueprintCache.GetCachedRunAction(bp);
                if (runAction?.Actions?.Actions != null)
                {
                    var actions = runAction.Actions.Actions;

                    if (HasActionOfType<ContextActionAddBonusAbilityUsage>(actions))
                        return AbilityTiming.PostFirstAction;

                    if (HasActionOfType<WarhammerContextActionRestoreActionPoints>(actions))
                        return AbilityTiming.PostFirstAction;

                    if (HasActionOfType<ContextActionHealTarget>(actions))
                        return AbilityTiming.Healing;

                    if (canTargetDead && effectOnAlly == AbilityEffectOnUnit.Helpful)
                        return AbilityTiming.Healing;
                }

                if (canTargetSelf && !canTargetEnemies)
                {
                    float mpRecovery = CombatAPI.GetAbilityMPRecovery(ability);
                    if (mpRecovery > 0)
                        return AbilityTiming.PostFirstAction;
                }

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (isAoE || isAoEDamage || aoERadius > 0)
                {
                    if (effectOnAlly == AbilityEffectOnUnit.Harmful)
                        return AbilityTiming.DangerousAoE;

                    if (aoETargets == TargetType.Any && canTargetEnemies)
                    {
                        if (effectOnAlly != AbilityEffectOnUnit.None)
                            return AbilityTiming.DangerousAoE;
                    }

                    if (aoETargets == TargetType.Ally && effectOnAlly == AbilityEffectOnUnit.Helpful)
                        return AbilityTiming.PreCombatBuff;

                }

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (effectOnEnemy == AbilityEffectOnUnit.Harmful &&
                    effectOnAlly == AbilityEffectOnUnit.Harmful &&
                    !hasWeapon)
                    return AbilityTiming.DangerousAoE;

                if (notOffensive && canTargetEnemies && effectOnEnemy == AbilityEffectOnUnit.Harmful)
                    return AbilityTiming.Debuff;

                if ((hasSoftCC || hasDebuff) && canTargetEnemies && effectOnEnemy == AbilityEffectOnUnit.Harmful)
                    return AbilityTiming.Debuff;

                if (effectOnAlly == AbilityEffectOnUnit.Helpful && !canTargetEnemies && !hasWeapon)
                {
                    if (canTargetSelf && !canTargetFriends)
                        return AbilityTiming.PreAttackBuff;

                    if (canTargetFriends)
                        return AbilityTiming.PreCombatBuff;
                }

                if (isPsyker)
                {
                    if (effectOnAlly == AbilityEffectOnUnit.Harmful)
                        return AbilityTiming.DangerousAoE;

                    if (notOffensive && effectOnEnemy == AbilityEffectOnUnit.Harmful)
                        return AbilityTiming.Debuff;
                }

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                if (canTargetPoint && !canTargetEnemies && !canTargetFriends && !hasWeapon)
                {
                    if (range == AbilityRange.Unlimited)
                        return AbilityTiming.PositionalBuff;

                    if (range == AbilityRange.Custom && classData.CustomRange > 10)
                        return AbilityTiming.PositionalBuff;

                    if (effectOnAlly == AbilityEffectOnUnit.Helpful)
                        return AbilityTiming.PositionalBuff;
                }

                if (range == AbilityRange.Personal && canTargetSelf && !canTargetEnemies && !hasWeapon)
                {
                    return AbilityTiming.PreAttackBuff;
                }

                if (canTargetFriends && !canTargetEnemies && !hasWeapon)
                {
                    return AbilityTiming.PreCombatBuff;
                }

                // ═══════════════════════════════════════════════════════════════
                // ═══════════════════════════════════════════════════════════════

                return AbilityTiming.Normal;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[AbilityDatabase] AutoDetectTiming error");
                return AbilityTiming.Normal;
            }
        }

        private static bool HasActionOfType<T>(GameAction[] actions) where T : GameAction
        {
            if (actions == null) return false;
            return actions.Any(a => a is T);
        }

        #endregion

        #region Category Check Methods

        public static bool IsRunAndGun(AbilityData ability)
        {
            var info = GetInfo(ability);
            if (info == null) return false;

            if (info.Timing != AbilityTiming.PostFirstAction) return false;
            if (info.HPThreshold != 0f) return false;

            float mpRecovery = CombatAPI.GetAbilityMPRecovery(ability);
            return mpRecovery > 0;
        }

        public static bool IsPostFirstAction(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.PostFirstAction;
        }

        public static bool IsReload(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Reload;
        }

        public static bool IsTaunt(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Taunt;
        }

        public static bool IsFinisher(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Finisher;
        }

        public static bool IsHeroicAct(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.HeroicAct;
        }

        public static bool IsHealing(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Healing;
        }

        public static bool IsSelfDamage(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.SelfDamage;
        }

        public static bool IsDangerousAoE(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.DangerousAoE;
        }

        public static bool IsDebuff(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Debuff;
        }

        public static bool IsGapCloser(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.GapCloser;
        }

        private const string BRING_IT_DOWN_GUID = "f6998735d21d42f7b23afe1485735f73";
        private const string EXPOSE_WEAKNESS_GUID = "197b8a8a12b0442db7ffee1067cf3d97";

        public static bool IsBringItDown(AbilityData ability)
            => ability?.Blueprint?.AssetGuid?.ToString() == BRING_IT_DOWN_GUID;

        public static bool IsExposeWeakness(AbilityData ability)
            => ability?.Blueprint?.AssetGuid?.ToString() == EXPOSE_WEAKNESS_GUID;

        public static bool IsRetreatCapable(AbilityData ability)
        {
            if (ability == null) return false;

            var info = GetInfo(ability);
            if (info != null && (info.Flags & AbilityFlags.IsRetreatCapable) != 0)
                return true;

            return false;
        }

        public static bool IsTurnEnding(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.TurnEnding;
        }

        public static bool IsTurnGrantAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                var bp = ability.Blueprint;
                if (bp == null) return false;

                var runAction = BlueprintCache.GetCachedRunAction(bp);
                if (runAction?.Actions?.Actions == null) return false;

                foreach (var action in runAction.Actions.Actions)
                {
                    if (action is ContextActionStartAdditionalTurn)
                    {
                        Log.Persistence.Debug($"[AbilityDB] IsTurnGrantAbility: {ability.Name} has ContextActionStartAdditionalTurn");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, $"[AbilityDB] IsTurnGrantAbility error for {ability.Name}");
            }

            return false;
        }

        public static bool IsDefensiveStance(AbilityData ability)
        {
            if (ability == null) return false;

            var info = GetInfo(ability);
            if (info != null && (info.Flags & AbilityFlags.IsDefensiveStance) != 0)
                return true;

            if (GetTiming(ability) == AbilityTiming.TurnEnding)
            {
                var bp = ability.Blueprint;
                if (bp != null)
                {
                    try
                    {
                        var contextActions = BlueprintCache.GetCachedRunAction(bp);
                        if (contextActions?.Actions?.Actions != null)
                        {
                            foreach (var action in contextActions.Actions.Actions)
                            {
                                if (action is ContextActionApplyBuff applyBuff)
                                {
                                    return true;
                                }
                            }
                        }
                    }
                    catch (Exception ex) { Log.Persistence.Debug($"[AbilityDB] {ex.Message}"); }
                }
            }

            return false;
        }

        public static bool IsCautiousApproach(AbilityData ability)
        {
            if (ability == null) return false;
            var info = GetInfo(ability);
            return info != null && (info.Flags & AbilityFlags.IsCautiousApproach) != 0;
        }

        public static bool IsConfidentApproach(AbilityData ability)
        {
            if (ability == null) return false;
            var info = GetInfo(ability);
            return info != null && (info.Flags & AbilityFlags.IsConfidentApproach) != 0;
        }

        #region Buff Effect Classification ()

        private static readonly Dictionary<string, (bool isDefensive, bool isOffensive)> _buffEffectCache
            = new Dictionary<string, (bool, bool)>();

        public static bool IsDefensiveBuff(AbilityData ability)
        {
            if (ability == null) return false;

            var info = GetInfo(ability);
            if (info != null)
            {
                if ((info.Flags & AbilityFlags.IsDefensiveBuff) != 0) return true;
                if ((info.Flags & AbilityFlags.IsDefensiveStance) != 0) return true;
                if ((info.Flags & AbilityFlags.IsOffensiveBuff) != 0) return false;
            }

            var (isDef, _) = AnalyzeBuffEffect(ability);
            return isDef;
        }

        public static bool IsOffensiveBuff(AbilityData ability)
        {
            if (ability == null) return false;

            var info = GetInfo(ability);
            if (info != null)
            {
                if ((info.Flags & AbilityFlags.IsOffensiveBuff) != 0) return true;
                if ((info.Flags & AbilityFlags.IsDefensiveBuff) != 0) return false;
                if ((info.Flags & AbilityFlags.IsDefensiveStance) != 0) return false;
            }

            var (_, isOff) = AnalyzeBuffEffect(ability);
            return isOff;
        }

        /// <summary>
        /// BlueprintAbility → AbilityEffectRunAction → ContextActionApplyBuff
        ///   → BlueprintBuff → AddGenericStatBonus/AddContextStatBonus/TemporaryHitPoints
        /// </summary>
        private static (bool isDefensive, bool isOffensive) AnalyzeBuffEffect(AbilityData ability)
        {
            try
            {
                var bp = ability?.Blueprint;
                if (bp == null) return (false, false);

                string guid = bp.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(guid) && _buffEffectCache.TryGetValue(guid, out var cached))
                    return cached;

                bool foundDefensive = false;
                bool foundOffensive = false;

                var runAction = BlueprintCache.GetCachedRunAction(bp);
                if (runAction?.Actions?.Actions == null)
                {
                    var result0 = (false, false);
                    if (!string.IsNullOrEmpty(guid)) _buffEffectCache[guid] = result0;
                    return result0;
                }

                foreach (var action in runAction.Actions.Actions)
                {
                    if (!(action is ContextActionApplyBuff applyBuff)) continue;
                    var buffBp = applyBuff.Buff;
                    if (buffBp?.ComponentsArray == null) continue;

                    foreach (var component in buffBp.ComponentsArray)
                    {
                        if (component is AddGenericStatBonus statBonus)
                        {
                            if (IsDefensiveStat(statBonus.Stat)) foundDefensive = true;
                            else if (IsOffensiveStat(statBonus.Stat)) foundOffensive = true;
                        }
                        else if (component is AddContextStatBonus ctxBonus)
                        {
                            if (IsDefensiveStat(ctxBonus.Stat)) foundDefensive = true;
                            else if (IsOffensiveStat(ctxBonus.Stat)) foundOffensive = true;
                        }
                        else if (component is TemporaryHitPoints)
                        {
                            foundDefensive = true;
                        }
                    }
                }

                var result = (foundDefensive, foundOffensive);
                if (!string.IsNullOrEmpty(guid))
                {
                    _buffEffectCache[guid] = result;
                    if (Main.IsDebugEnabled)
                    {
                        string classification = foundDefensive && foundOffensive ? "Mixed"
                            : foundDefensive ? "Defensive"
                            : foundOffensive ? "Offensive"
                            : "NoStatBonus";
                        Log.Persistence.Debug($"[AbilityDB] BuffEffect: {ability.Name} → {classification}");
                    }
                }
                return result;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Persistence.Error(ex, $"[AbilityDB] AnalyzeBuffEffect error");
                return (false, false);
            }
        }

        private static bool IsDefensiveStat(StatType stat)
        {
            switch (stat)
            {
                case StatType.WarhammerToughness:
                case StatType.WarhammerWillpower:
                case StatType.WarhammerAgility:
                case StatType.DamageDeflection:
                case StatType.DamageAbsorption:
                case StatType.Evasion:
                case StatType.SaveFortitude:
                case StatType.SaveWill:
                case StatType.SaveReflex:
                case StatType.HitPoints:
                case StatType.TemporaryHitPoints:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsOffensiveStat(StatType stat)
        {
            switch (stat)
            {
                case StatType.WarhammerBallisticSkill:
                case StatType.WarhammerWeaponSkill:
                case StatType.WarhammerStrength:
                case StatType.WarhammerPerception:
                case StatType.WarhammerInitialAPBlue:
                case StatType.WarhammerInitialAPYellow:
                    return true;
                default:
                    return false;
            }
        }

        public static void ClearBuffEffectCache()
        {
            _buffEffectCache.Clear();
            if (Main.IsDebugEnabled) Log.Persistence.Debug("[AbilityDB] Buff effect cache cleared");
        }

        #endregion

        public static bool IsSpringAttackAbility(AbilityData ability)
        {
            if (ability == null) return false;

            try
            {
                string guid = ability?.Blueprint?.AssetGuid?.ToString() ?? "";
                if (guid == "1798e1237504457db15655280481d549")  // AcrobaticArtistry
                    return true;

                var component = ability.Blueprint?.GetComponent<Kingmaker.UnitLogic.Abilities.Components.CustomSpringAttackQueue>();
                return component != null;
            }
            catch { return false; }
        }

        public static bool IsRighteousFury(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.RighteousFury;
        }

        public static bool IsDOTIntensify(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.DOTIntensify;
        }

        public static bool IsChainEffect(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.ChainEffect;
        }

        public static bool IsMarker(AbilityData ability)
        {
            return GetTiming(ability) == AbilityTiming.Marker;
        }

        private static readonly HashSet<string> MedikitGUIDs = new HashSet<string>
        {
            "083d5280759b4ed3a2d0b61254653273", // Medikit
            "b6e3c9398ea94c75afdbf61633ce2f85", // Medikit_BattleMedic
            "dd2e9a6170b448d4b2ec5a7fe0321e65", // CombatStimMedikit
            "ededbc48a7f24738a0fdb708fc48bb4c", // MedicMedikit
            "1359b77cf6714555895e2d3577f6f9b9", // GladiatorHealKit
            "48ac9afb9b6d4caf8d488ea85d3d60ac", // SkinPatch
            "2e9a23383b574408b4acdf6b62f6ed9b", // LabourerMedikit
            "2081944e0fd8481e84c30ec03cfdc04e", // ProperCare
            "d722bfac662c40f9b2a47dc6ea70d00a", // LargeMedikit
            "0a88bfaa16ff41ea847ea14f58b384da", // TraumaCare
            "6aa84dbf3a3d4ae4a50db8425dc9e62e", // BasicMedikit
            "12e98698daeb44748efed608fedc4645", // ExtendedMedikit
            "c888846cba094af0a56f7036e3fc0854", // BlastMedikit
            "7218ef4b24b04fe89ab460f960c0b769", // Medikit_Argenta
        };

        public static bool IsMedikit(AbilityData ability)
        {
            string guid = GetGuid(ability);
            return !string.IsNullOrEmpty(guid) && MedikitGUIDs.Contains(guid);
        }

        public static float GetHPThreshold(AbilityData ability)
        {
            return GetInfo(ability)?.HPThreshold ?? 0f;
        }

        public static float GetTargetHPThreshold(AbilityData ability)
        {
            return GetInfo(ability)?.TargetHPThreshold ?? 30f;
        }

        public static bool IsSingleUse(AbilityData ability)
        {
            return GetInfo(ability)?.IsSingleUse ?? false;
        }

        public static bool IsAoE(AbilityData ability)
        {
            var info = GetInfo(ability);
            if (info != null && (info.Flags & AbilityFlags.IsAoE) != 0)
                return true;

            if (GetTiming(ability) == AbilityTiming.DangerousAoE)
                return true;

            try
            {
                var blueprint = ability?.Blueprint;
                if (blueprint == null) return false;

                float radius = blueprint.AoERadius;
                if (radius > 0) return true;
            }
            catch (Exception ex) { Log.Persistence.Debug($"[AbilityDB] {ex.Message}"); }

            return false;
        }

        public static bool IsPsychic(AbilityData ability)
        {
            var info = GetInfo(ability);
            if (info != null && (info.Flags & AbilityFlags.IsPsychic) != 0)
                return true;

            try
            {
                if (ability?.Blueprint?.AbilityParamsSource == WarhammerAbilityParamsSource.PsychicPower)
                    return true;
            }
            catch (Exception ex) { Log.Persistence.Debug($"[AbilityDB] {ex.Message}"); }

            return false;
        }

        public static bool IsBurstAttack(AbilityData ability)
            => GameInterface.CombatAPI.IsBurstAttack(ability);

        public static bool BuffRequiresAttackCategory(
            AbilityData buff,
            out AttackCategory requiredCategory)
        {
            requiredCategory = AttackCategory.Normal;

            var info = GetInfo(buff);
            if (info == null) return false;

            if ((info.Flags & AbilityFlags.RequiresBurstAttack) != 0)
            {
                requiredCategory = AttackCategory.Burst;
                return true;
            }

            return false;
        }

        public static bool CanHitWithCategory(
            Situation situation,
            AttackCategory category,
            out AbilityData attack,
            out BaseUnitEntity target)
        {
            attack = null;
            target = null;

            if (situation?.AvailableAttacks == null) return false;

            foreach (var a in situation.AvailableAttacks)
            {
                if (GameInterface.CombatAPI.GetAttackCategory(a) != category) continue;

                foreach (var enemy in situation.Enemies)
                {
                    if (enemy == null || !enemy.IsConscious) continue;
                    if (GameInterface.CombatAPI.CanUseAbilityOn(a, new TargetWrapper(enemy), out _))
                    {
                        attack = a;
                        target = enemy;
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool IsMPRecovery(AbilityData ability)
        {
            return GameInterface.CombatAPI.GetAbilityMPRecovery(ability) > 0;
        }

        public static float GetExpectedMPRecovery(AbilityData ability)
        {
            return GameInterface.CombatAPI.GetAbilityMPRecovery(ability);
        }

        public static bool IsAPRecovery(AbilityData ability)
        {
            return GameInterface.CombatAPI.GetAbilityAPRecovery(ability) > 0;
        }

        public static float GetExpectedAPRecovery(AbilityData ability)
        {
            return GameInterface.CombatAPI.GetAbilityAPRecovery(ability);
        }

        #endregion

        #region Registration

        public static void RegisterAbility(AbilityInfo info)
        {
            if (string.IsNullOrEmpty(info?.Guid)) return;
            Database[info.Guid] = info;
            Log.Persistence.Debug($"[AbilityDB] Registered: {info.Name} ({info.Guid}) -> {info.Timing}");
        }

        public static int Count => Database.Count;

        #endregion
    }
}
