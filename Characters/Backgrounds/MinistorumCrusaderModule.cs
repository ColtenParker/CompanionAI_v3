using System.Collections.Generic;
using CompanionAI_v3.Data;
using static CompanionAI_v3.Data.AbilityDatabase;

namespace CompanionAI_v3.Characters.Backgrounds
{
    /// <summary>
    /// Ministorum Crusader origin (any player character who picks it): War Hymn. 0 AP, once per combat; adds momentum
    /// (10 + Zeal) and Zeal ranks (rank buff, max 100, every Crusader starts combat at rank 1). Argenta's Furious Recital
    /// works the same way and is listed with her (Roster).
    /// PreAttackBuff: the DPS free-buff phase (BasePlan PlanFreeAttackBuffs) casts 0-AP attack buffs as soon as an enemy is
    /// hittable, and the momentum moves the team toward its Heroic Act. AllyStateCache.HasBuff counts a free
    /// once-per-combat rank buff as present only at max rank, so the starting Zeal does not hide these.
    /// </summary>
    public sealed class MinistorumCrusaderModule : CharacterModule
    {
        public override string Name => "Ministorum Crusader";

        private static readonly Dictionary<string, AbilityInfo> Entries = new Dictionary<string, AbilityInfo>
        {
            { "c647c1c4a1a14c9cb31217ee439164ff", new AbilityInfo("c647c1c4a1a14c9cb31217ee439164ff", "MinistorumCrusaer_InnateAbility", AbilityTiming.PreAttackBuff) },
        };

        protected override ICollection<string> SignatureAbilities => Entries.Keys;

        public override IEnumerable<KeyValuePair<string, AbilityInfo>> AbilityEntries => Entries;
    }
}
