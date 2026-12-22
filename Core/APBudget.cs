namespace CompanionAI_v3.Core
{
    /// <summary>
    ///
    ///   var budget = APBudget.Create(situation, strategy, masterMinAttackAP);
    ///   float spendable = budget.SpendableForActions;
    ///   if (budget.CanAfford(cost)) { ... }
    ///
    /// </summary>
    public struct APBudget
    {
        public float TotalAP;

        public float PostMoveReserved;

        public float TurnEndingReserved;

        public float StrategyPostActionReserved;

        public float MasterMinAttackReserved;

        public float SpendableForActions => TotalAP - TurnEndingReserved - StrategyPostActionReserved;

        public float SpendableForAllyBuffs => TotalAP - MasterMinAttackReserved - TurnEndingReserved;

        public float AttackLoopFloor => StrategyPostActionReserved;

        public float EffectiveReserved => PostMoveReserved + TurnEndingReserved + StrategyPostActionReserved;

        public float TotalReserved => PostMoveReserved + TurnEndingReserved + StrategyPostActionReserved + MasterMinAttackReserved;

        public bool CanAfford(float cost, float currentRemainingAP)
        {
            return currentRemainingAP - cost >= TurnEndingReserved + StrategyPostActionReserved;
        }

        public bool CanAffordBuff(float cost, float currentRemainingAP)
        {
            return currentRemainingAP - cost >= MasterMinAttackReserved + TurnEndingReserved;
        }

        public override string ToString()
        {
            return $"APBudget(total={TotalAP:F1}, postMove={PostMoveReserved:F1}, " +
                $"turnEnd={TurnEndingReserved:F1}, strategyR&G={StrategyPostActionReserved:F1}, " +
                $"masterAtk={MasterMinAttackReserved:F1})";
        }
    }
}
