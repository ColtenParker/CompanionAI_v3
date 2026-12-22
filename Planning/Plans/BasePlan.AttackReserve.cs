using System.Collections.Generic;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        /// <summary>
        /// Takes the AP of one attack out of <paramref name="remainingAP"/> so buff, marker and stratagem phases cannot
        /// spend it. The caller adds the returned amount back before its attack phases.
        /// With an enemy in reach that is the cheapest paid attack; otherwise <paramref name="postMoveReserve"/>
        /// (the attack after closing in). Returns 0 when the AP would not cover it anyway.
        /// </summary>
        protected float HideAttackAP(Situation situation, ref float remainingAP, float postMoveReserve)
        {
            float reserve = situation.HasHittableEnemies ? CheapestPaidAttack(situation.AvailableAttacks) : postMoveReserve;
            if (reserve <= 0f || reserve > remainingAP) return 0f;

            remainingAP -= reserve;
            Log.Planning.Info($"[{RoleName}] Holding back {reserve:F1} AP for an attack (buffs may use {remainingAP:F1})");
            return reserve;
        }

        private static float CheapestPaidAttack(List<AbilityData> attacks)
        {
            float cheapest = float.MaxValue;
            for (int i = 0; i < (attacks?.Count ?? 0); i++)
            {
                var attack = attacks[i];
                if (attack == null || AbilityDatabase.IsReload(attack) || AbilityDatabase.IsTurnEnding(attack)) continue;
                float cost = CombatAPI.GetAbilityAPCost(attack);
                if (cost > 0f && cost < cheapest) cheapest = cost;
            }
            return cheapest < float.MaxValue ? cheapest : 0f;
        }
    }
}
