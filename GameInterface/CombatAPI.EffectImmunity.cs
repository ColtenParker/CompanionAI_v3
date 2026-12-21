using System;
using Kingmaker.Designers.Mechanics.Facts;            // BuffSubstitutionOnApply
using Kingmaker.EntitySystem.Entities;                // BaseUnitEntity
using Kingmaker.UnitLogic.Abilities;                  // AbilityData
using Kingmaker.UnitLogic.Abilities.Blueprints;       // BlueprintAbility
using Kingmaker.UnitLogic.Abilities.Components;       // AbilityTargetsInPattern, AbilityRedirect, AbilityExecuteActionOnCast
using Kingmaker.UnitLogic.Abilities.Components.Base;  // AbilityDeliverEffect
using Kingmaker.UnitLogic.Buffs.Blueprints;           // BlueprintBuff
using Kingmaker.UnitLogic.FactLogic;                  // SpecificBuffImmunity, BuffDescriptorImmunity
using Kingmaker.UnitLogic.Levelup.Obsolete.Blueprints.Spells; // SpellDescriptor
using Kingmaker.UnitLogic.Mechanics.Actions;          // ContextActionApplyBuff
using CompanionAI_v3.Data;                            // BlueprintCache
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        /// <summary>
        /// True when casting the ability on the target does nothing: the ability is a plain "apply buffs to the
        /// clicked target" with no other part, and the target is immune to every one of those buffs.
        /// Errs towards false: anything it can't prove pointless (a weapon attack, an area pattern, a redirect, a
        /// cast-time action, actions run on immunity, a buff the target would swap for another) counts as useful.
        /// Mirrors the game's RuleCalculateCanApplyBuff handlers without triggering the rule, because
        /// SpecificBuffImmunity and BuffSubstitutionOnApply act when the rule fires.
        /// </summary>
        public static bool IsImmuneToAllAppliedEffects(AbilityData ability, BaseUnitEntity target)
        {
            var bp = ability?.Blueprint;
            if (bp == null || target == null || ability.Weapon != null || HasEffectOutsideRunAction(bp)) return false;

            var actions = BlueprintCache.GetCachedRunAction(bp)?.Actions?.Actions;
            if (actions == null || actions.Length == 0) return false;

            try
            {
                var caster = ability.Caster as BaseUnitEntity;
                SpellDescriptor descriptor = bp.SpellDescriptor;
                foreach (var action in actions)
                {
                    if (!(action is ContextActionApplyBuff applyBuff) || applyBuff.ToCaster || applyBuff.Buff == null)
                        return false;
                    if (applyBuff.ActionsOnImmune?.HasActions == true)
                        return false;
                    if (!IsImmuneToBuff(target, applyBuff.Buff, descriptor, caster))
                        return false;
                }
                if (Main.IsDebugEnabled)
                    Log.Engine.Debug($"[CombatAPI] {target.CharacterName} is immune to every effect of {ability.Name}");
                return true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] IsImmuneToAllAppliedEffects failed for {ability.Name} -> {target.CharacterName}");
                return false;
            }
        }

        /// <summary>
        /// Components that make an ability do something besides its run action on the clicked target: a delivery
        /// (weapon attacks deal damage here), an area pattern, a redirect to another unit, or a cast-time action.
        /// </summary>
        private static bool HasEffectOutsideRunAction(BlueprintAbility bp)
        {
            foreach (var component in bp.ComponentsArray)
            {
                if (component is AbilityDeliverEffect || component is AbilityTargetsInPattern
                    || component is AbilityRedirect || component is AbilityExecuteActionOnCast)
                    return true;
            }
            return false;
        }

        private static bool IsImmuneToBuff(BaseUnitEntity target, BlueprintBuff buff, SpellDescriptor descriptor,
            BaseUnitEntity caster)
        {
            bool immune = false;
            foreach (var fact in target.Facts.List)
            {
                // An inactive fact's handlers aren't subscribed, so its immunity doesn't apply
                if (fact == null || !fact.IsActive) continue;

                // Bosses swap some debuffs for a milder one (Stunned -> Staggered); that swap ignores immunity
                foreach (var substitution in fact.SelectComponents<BuffSubstitutionOnApply>())
                {
                    if (substitution.GainedFact == buff) return false;
                }

                if (immune) continue;
                foreach (var specific in fact.SelectComponents<SpecificBuffImmunity>())
                {
                    if (specific.Buff == buff) immune = true;
                }

                if (immune || descriptor == SpellDescriptor.None) continue;
                foreach (var byDescriptor in fact.SelectComponents<BuffDescriptorImmunity>())
                {
                    if (IsDescriptorImmune(byDescriptor, descriptor, caster)) immune = true;
                }
            }
            return immune;
        }

        /// <summary>Same test as BuffDescriptorImmunity.IsImmune, with the ability's caster.</summary>
        private static bool IsDescriptorImmune(BuffDescriptorImmunity component, SpellDescriptor descriptor,
            BaseUnitEntity caster)
        {
            if (!component.Descriptor.HasAnyFlag(descriptor)) return false;
            bool noCaster = caster == null;
            bool notIgnored = component.IgnoreFeature == null || noCaster || !caster.Facts.Contains(component.IgnoreFeature);
            bool factMet = !component.CheckFact || (!noCaster && caster.Facts.Contains(component.FactToCheck));
            return notIgnored && factMet;
        }
    }
}
