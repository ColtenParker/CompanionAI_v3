namespace CompanionAI_v3.Core
{
    /// <summary>
    ///
    ///
    /// </summary>
    public class AttackPhaseContext
    {
        public float BestAbilityRange = -1f;

        public bool RangeWasIssue;

        public bool HeightCheckFailed;

        public bool AllAbilitiesFiltered;

        public bool HittableMismatch;

        public bool HasPendingMove;

        public bool ShouldForceMove => (RangeWasIssue || HittableMismatch) && !HeightCheckFailed && !AllAbilitiesFiltered;

        public bool HasValidRange => BestAbilityRange > 0f;

        public override string ToString()
        {
            return $"AttackCtx[range={BestAbilityRange:F1}, rangeIssue={RangeWasIssue}, " +
                   $"heightFail={HeightCheckFailed}, allFiltered={AllAbilitiesFiltered}, " +
                   $"hittableMismatch={HittableMismatch}, pendingMove={HasPendingMove}, shouldMove={ShouldForceMove}]";
        }
    }
}
