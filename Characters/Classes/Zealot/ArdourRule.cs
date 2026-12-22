using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Characters.Zealot
{
    /// <summary>
    /// Self buffs that make every enemy the caster damages while they last attack the caster (AbilityFlags.DrawsFireOnDamage,
    /// e.g. the Zealot's Ardour: its buff applies a taunt to each enemy the Zealot then damages). Cast before the attacks.
    /// Worth it when the caster can take the hits it draws: a fragile character taunting a boss goes down, the same
    /// character taunting two weak adds protects the team. So it is judged per turn from the enemies this turn's attack
    /// would damage (the best target and whoever else the attack hits, e.g. Thunderous Echo), not banned by class.
    /// A buff that costs AP or has a cooldown is also skipped when the attack is expected to kill everything it would
    /// taunt. Applied once in SituationAnalyzer, so every planner path that casts pre-attack buffs sees the same answer.
    /// </summary>
    public static class ArdourRule
    {
        public static bool DrawsFire(AbilityData ability)
        {
            var info = AbilityDatabase.GetInfo(ability);
            return info != null && (info.Flags & AbilityFlags.DrawsFireOnDamage) != 0;
        }

        /// <summary>Removes draw-fire buffs from situation.AvailableBuffs when the caster could not take the hits.</summary>
        /// <param name="profile">DrawFireHpShare: share of current HP the drawn enemies' strongest single attacks may add up to.</param>
        public static void Apply(Situation situation, CharacterProfile profile)
        {
            var buffs = situation?.AvailableBuffs;
            if (buffs == null || buffs.Count == 0) return;
            if (!buffs.Exists(DrawsFire)) return;

            var unit = situation.Unit;
            var drawn = EnemiesDamagedThisTurn(situation);
            float incoming = 0f;
            foreach (var enemy in drawn) incoming += CombatAPI.StrongestAttackOn(enemy, unit);
            int hp = CombatAPI.GetActualHP(unit);
            bool ok = drawn.Count > 0 && incoming <= hp * profile.DrawFireHpShare;

            // A taunt only matters on enemies that live through the attack. When the attack is expected to kill its
            // target and hits nobody else, nobody is left to taunt.
            bool targetDies = BestTargetDiesInOneHit(situation);
            bool anySurvivor = false;
            foreach (var enemy in drawn)
                if (!(enemy == situation.BestTarget && targetDies)) { anySurvivor = true; break; }

            string verdict;
            if (!ok)
            {
                buffs.RemoveAll(DrawsFire);
                verdict = "held";
            }
            else if (!anySurvivor)
            {
                int removed = buffs.RemoveAll(b => DrawsFire(b) && HasCost(b));
                verdict = removed > 0 ? "held (all expected to die)" : "allowed (all expected to die, but free to cast)";
            }
            else verdict = "allowed";

            string names = string.Join(", ", drawn.ConvertAll(e => e.CharacterName));
            Log.Analysis.Info($"[DrawFire] {unit.CharacterName}: would draw [{names}] for ~{incoming:F0} damage vs {hp} HP -> {verdict}");
        }

        /// <summary>The best target dies to one hit of the primary attack, or of any other attack usable on it now
        /// (the planner's kill sequence may pick e.g. Zealous Throw over the primary Strike).</summary>
        private static bool BestTargetDiesInOneHit(Situation situation)
        {
            if (situation.CanKillBestTarget) return true;
            var target = situation.BestTarget;
            if (target == null || situation.AvailableAttacks == null) return false;
            var wrapper = new TargetWrapper(target);
            foreach (var attack in situation.AvailableAttacks)
            {
                if (CombatAPI.CanKillInOneHit(attack, target) && CombatAPI.CanUseAbilityOn(attack, wrapper, out _))
                    return true;
            }
            return false;
        }

        /// <summary>Costs something to cast: AP now, or a cooldown that keeps it from a later turn where it matters.
        /// A free buff with no cooldown is cast anyway: even with nobody to taunt it loses nothing.</summary>
        private static bool HasCost(AbilityData ability)
        {
            if (CombatAPI.GetAbilityAPCost(ability) > 0f) return true;
            return (BlueprintCache.GetOrCache(ability)?.CooldownRounds ?? 0) > 0;
        }

        private static List<BaseUnitEntity> EnemiesDamagedThisTurn(Situation situation)
        {
            var result = new List<BaseUnitEntity>();
            var target = situation.BestTarget;
            if (target == null || situation.HittableEnemies == null || !situation.HittableEnemies.Contains(target))
                return result;
            result.Add(target);
            if (situation.PrimaryAttack == null) return result;

            var hit = ContourEchoPredictor.Predict(situation.PrimaryAttack, situation.Unit.Position, situation.Unit, target);
            if (hit.Valid)
            {
                foreach (var e in hit.ExtraEnemies)
                    if (!result.Contains(e)) result.Add(e);
            }
            return result;
        }
    }
}
