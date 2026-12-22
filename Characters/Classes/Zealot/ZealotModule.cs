using System.Collections.Generic;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using static CompanionAI_v3.Data.AbilityDatabase;

namespace CompanionAI_v3.Characters.Zealot
{
    /// <summary>
    /// Zealot career (Colten in the prologue; Stella, and the Fist of the Emperor and Saint's Bulwark player builds).
    /// Mechanics: Thunderous Echo on melee hits, throws and Shockwave (ContourEchoPredictor reads who it catches), Zealous
    /// Throw stopping at the first creature in its path, Ardour drawing fire, Unchained Punishment's step attacks.
    /// Decisions: ArdourRule (cast Ardour only when the Zealot can take the hits it draws) and StepAttackGate (Unchained
    /// Punishment only on turns with a group to hit or an enemy to walk around).
    /// </summary>
    public sealed class ZealotModule : CharacterModule
    {
        public override string Name => "Zealot";

        private static readonly Dictionary<string, AbilityInfo> Entries = new Dictionary<string, AbilityInfo>
        {
            // Chaining Sweep, Striking Wave and Shattering hit every creature in their area, allies included. Shattering
            // chains Thunderous Echo from creature to creature within 1 cell: an ally within 2 cells of the Zealot
            // (adjacent to a hit creature) can be caught. Unchained Punishment hits all adjacent creatures.
            // Zealous Throw: one weapon attack on the first creature in its path (any side), then Thunderous Echo around
            // it; refunds +1 MP per creature hit. Not an area attack: ContourEchoPredictor reads the path and the Echo.
            // Ardour: a buff on the Zealot that taunts each enemy the Zealot damages while it lasts, with damage reduction
            // per taunted enemy. Cast before the attacks; ArdourRule keeps it for turns where the Zealot can take the hits
            // it draws. Not Taunt timing: that would plan it before knowing the target and push RoleDetector towards Tank.
            // Focused Throw readies the next Zealous Throw (more damage, passes through the first creature).
            // The ManualOnly entries are cast by the game itself (throw MP refund, echo damage, Shattering's chain, the
            // Heroic Act's after-move strike), never by a button press.
            { "bf7ae08a8fdf4132ada27388339fcf89", new AbilityInfo("bf7ae08a8fdf4132ada27388339fcf89", "Zealot_ChainingSweep_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "1de6126f0cfc404691f49f43d19cc22f", new AbilityInfo("1de6126f0cfc404691f49f43d19cc22f", "Zealot_StrikingWave_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous) },
            { "0994bb2bd5a942de8df25e8476ecf73e", new AbilityInfo("0994bb2bd5a942de8df25e8476ecf73e", "Zealot_Shattering_Ability", AbilityTiming.DangerousAoE, flags: AbilityFlags.Dangerous | AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 2) },
            { "966fd5ecd9e7431095e94a4506aa73ed", new AbilityInfo("966fd5ecd9e7431095e94a4506aa73ed", "Zealot_Ultimate_Ability", AbilityTiming.HeroicAct, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.AttacksOnStepNextToEnemy, allyHitRadiusTiles: 2) },
            { "81ab147960504518bc651860e3f731c5", new AbilityInfo("81ab147960504518bc651860e3f731c5", "Zealot_Ultimate_Ability_Desperate", AbilityTiming.DesperateMeasure, flags: AbilityFlags.SelfTargetOnly | AbilityFlags.AttacksOnStepNextToEnemy, allyHitRadiusTiles: 2) },
            { "e68ac4d106ab4202bcc9f518cbb3b4f2", new AbilityInfo("e68ac4d106ab4202bcc9f518cbb3b4f2", "Zealot_Keystone_ZealousThrow_Ability", AbilityTiming.Normal) },
            { "bde9511b428c4cd9bae433520ee74848", new AbilityInfo("bde9511b428c4cd9bae433520ee74848", "Zealot_Keystone_Ardour_Ability", AbilityTiming.PreAttackBuff, flags: AbilityFlags.DrawsFireOnDamage) },
            { "9fd4fbefb64d41e194245fd940cc13d9", new AbilityInfo("9fd4fbefb64d41e194245fd940cc13d9", "Zealot_FocusedThrow_Ability", AbilityTiming.PreAttackBuff) },
            { "0990e9c78dc44568a0657909f68d0d38", new AbilityInfo("0990e9c78dc44568a0657909f68d0d38", "Zealot_Keystone_ZealousThrow_MP_Ability", AbilityTiming.ManualOnly) },
            { "10270e196aaf4e079e54bdeb91ec8b84", new AbilityInfo("10270e196aaf4e079e54bdeb91ec8b84", "Zealot_Keystone_ThunderousEcho_Damage_Ability", AbilityTiming.ManualOnly) },
            { "0a7e907732d54f76a9b2a4f7a02e3745", new AbilityInfo("0a7e907732d54f76a9b2a4f7a02e3745", "Zealot_Shattering_Echo_Damage_Ability", AbilityTiming.ManualOnly) },
            { "33da5f6ca967478eacd31236720fc268", new AbilityInfo("33da5f6ca967478eacd31236720fc268", "Zealot_Shattering_Support_Ability", AbilityTiming.ManualOnly) },
            { "966963c9a539400eabe7b24a7d6ec499", new AbilityInfo("966963c9a539400eabe7b24a7d6ec499", "Zealot_StrikingWave_Echo_Damage_Ability", AbilityTiming.ManualOnly) },
            { "b4c944d00e614529909f9ad37477fec7", new AbilityInfo("b4c944d00e614529909f9ad37477fec7", "Zealot_Ultimate_AfterMove_Ability", AbilityTiming.ManualOnly) },
            { "83ba6c3c742242889a5e7e466f0fe5d5", new AbilityInfo("83ba6c3c742242889a5e7e466f0fe5d5", "Zealot_SacrificeThyself_Ability", AbilityTiming.Taunt, flags: AbilityFlags.SelfTargetOnly) },
        };

        protected override ICollection<string> SignatureAbilities => Entries.Keys;

        public override IEnumerable<KeyValuePair<string, AbilityInfo>> AbilityEntries => Entries;

        public override void OnSituation(Situation situation, CharacterProfile profile)
        {
            ArdourRule.Apply(situation, profile);
            StepAttackGate.Apply(situation, profile);
        }
    }
}
