using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_v3.Core
{
    public class TurnStrategy
    {
        public SequenceType Sequence { get; set; }

        public bool ShouldBuffBeforeAttack { get; set; }

        public AbilityData RecommendedBuff { get; set; }

        public float ReservedAPForPostAction { get; set; }

        public bool PlansPostAction { get; set; }

        public float ExpectedTotalDamage { get; set; }

        public string Reason { get; set; }


        public bool ShouldPrioritizeAoE { get; set; }

        public AbilityData RecommendedAoE { get; set; }

        public bool PrioritizesKillSequence { get; set; }

        public bool ShouldDebuffBeforeAttack { get; set; }

        public int ExpectedKills { get; set; }
    }

    public enum SequenceType
    {
        Standard,

        BuffedAttack,

        RnGChain,

        BuffedRnGChain,


        AoEFocus,

        BuffedAoE,

        AoERnGChain,

        KillSequence,

        DebuffedAttack,

        BuffedRnGAoE
    }
}
