using System.Collections.Generic;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using static CompanionAI_v3.Data.AbilityDatabase;
using CompanionAI_v3.Settings;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// What one class (or background) brings to the character layer: the ability entries and mechanics its members need
    /// to play their build, and the decisions it makes for them. A module applies to every unit that owns one of its
    /// signature abilities, so a second Zealot uses the same module as Colten. Every hook defaults to "no opinion".
    /// </summary>
    public abstract class CharacterModule
    {
        public abstract string Name { get; }

        /// <summary>Ability GUIDs that mark a unit as a member (any one is enough).</summary>
        protected abstract ICollection<string> SignatureAbilities { get; }

        /// <summary>AbilityDatabase entries this module owns, registered at startup.</summary>
        public virtual IEnumerable<KeyValuePair<string, AbilityInfo>> AbilityEntries
        {
            get { yield break; }
        }

        public bool AppliesTo(BaseUnitEntity unit)
        {
            var facts = unit?.Abilities?.RawFacts;
            if (facts == null) return false;
            foreach (var fact in facts)
            {
                string guid = fact?.Blueprint?.AssetGuid?.ToString();
                if (guid != null && SignatureAbilities.Contains(guid)) return true;
            }
            return false;
        }

        /// <summary>After the situation is analyzed: trim or reorder what the planners may use this turn.</summary>
        public virtual void OnSituation(Situation situation, CharacterProfile profile) { }

        /// <summary>A role this module needs whatever the role scores say (null: no opinion).</summary>
        public virtual AIRole? RequiredRole(BaseUnitEntity unit, IEnumerable<Ability> abilities) => null;

        /// <summary>A turn opening that runs before the plan's buffs spend AP (null: none). stepInReserve > 0 means the
        /// opening starts with a move and holds that much AP for after it.</summary>
        public virtual List<PlannedAction> PlanOpening(Situation situation, TurnState turnState, ref float remainingAP,
            out float stepInReserve)
        {
            stepInReserve = 0f;
            return null;
        }

        /// <summary>True when this ability is only cast by the module's own planning, never by the generic planners.</summary>
        public virtual bool ReservesAbility(AbilityData ability) => false;
    }
}
