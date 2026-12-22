using System.Collections.Generic;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Settings;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_v3.Characters.Navigator
{
    /// <summary>
    /// Navigator powers (Cassia). Mechanics: Lidless Stare and Immolate the Soul as cones and areas, Point of Curiosity and
    /// Zone of Fear moving enemies into them, Waking Nightmare, and her insanity's AP discount. Decisions: the turn opening
    /// (NavigatorComboPlanner) and when a pull or fear pays off (NavigatorSetupPlanner).
    /// </summary>
    public sealed class NavigatorModule : CharacterModule
    {
        public override string Name => "Navigator";

        private static readonly HashSet<string> Powers = new HashSet<string>
        {
            NavigatorComboPlanner.LidlessStareGuid,
            NavigatorComboPlanner.ImmolateTheSoulGuid,
            NavigatorComboPlanner.WakingNightmareGuid,
            NavigatorSetupPlanner.PointOfCuriosityGuid,
            NavigatorSetupPlanner.ZoneOfFearGuid,
        };

        protected override ICollection<string> SignatureAbilities => Powers;

        /// <summary>Her damage combo runs in the Support plan, and her DPS and Support scores are only points apart: a small
        /// build difference must not switch the combo off.</summary>
        public override AIRole? RequiredRole(BaseUnitEntity unit, IEnumerable<Ability> abilities) =>
            NavigatorComboPlanner.HasDamagePower(abilities) ? AIRole.Support : (AIRole?)null;

        public override List<PlannedAction> PlanOpening(Situation situation, TurnState turnState, ref float remainingAP,
            out float stepInReserve) =>
            NavigatorComboPlanner.PlanOpening(situation, turnState, ref remainingAP, out stepInReserve);

        /// <summary>Pull and fear only set up a Navigator cast; NavigatorSetupPlanner uses them when they pay off.</summary>
        public override bool ReservesAbility(AbilityData ability) => NavigatorSetupPlanner.IsDisplacement(ability);
    }
}
