using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Designers.Mechanics.Facts.Damage;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public static class KillSimulator
    {
        public class KillSequence
        {
            public BaseUnitEntity Target { get; set; }
            public List<AbilityData> Abilities { get; set; } = new List<AbilityData>();
            public float TotalDamage { get; set; }
            public float TargetHP { get; set; }
            public bool IsConfirmedKill => TotalDamage >= TargetHP;
            public float APCost { get; set; }
            public float Efficiency => APCost > 0 && IsConfirmedKill ? (TotalDamage / APCost) : 0f;

            public float KillProbability { get; set; } = 1f;
            public float ExpectedEfficiency => APCost > 0 ? (KillProbability * TotalDamage / APCost) : 0f;
            public bool IsHighProbabilityKill => KillProbability >= 0.85f;
        }

        public static KillSequence FindKillSequence(
            Situation situation,
            BaseUnitEntity target,
            int maxAbilities = 3)
        {
            if (situation == null || target == null)
                return null;

            try
            {
                if (situation.AvailableAttacks == null || situation.AvailableAttacks.Count == 0)
                    return null;

                // GetHP → GetActualHP
                float targetHP = CombatAPI.GetActualHP(target);
                if (targetHP <= 0)
                    return null;

                var attacks = situation.AvailableAttacks
                    .Where(a => {
                        if (CombatAPI.IsPointTargetAbility(a))
                        {
                            if (!CombatAPI.IsAoEHeightInRange(a, situation.Unit, target))
                            {
                                Log.Analysis.Debug($"[KillSimulator] AOE height failed: {a.Name} -> {target.CharacterName}");
                                return false;
                            }
                        }
                        return CombatAPI.CanUseAbilityOn(a, new TargetWrapper(target), out _);
                    })
                    .ToList();

                if (attacks.Count == 0)
                    return null;

                var singleKillSequence = TrySingleAbilityKill(situation, attacks, target, targetHP);
                if (singleKillSequence != null && singleKillSequence.IsConfirmedKill && singleKillSequence.APCost <= situation.CurrentAP)
                    return singleKillSequence;

                var buffSequence = SimulateWithBuffs(situation, target, attacks, targetHP);
                if (buffSequence != null && buffSequence.IsConfirmedKill)
                    return buffSequence;

                var multiAttackSequence = SimulateMultiAttack(situation, target, attacks, targetHP, maxAbilities);
                return multiAttackSequence ?? singleKillSequence;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[KillSimulator] Error");
                return null;
            }
        }

        private static KillSequence TrySingleAbilityKill(
            Situation situation,
            List<AbilityData> attacks,
            BaseUnitEntity target,
            float targetHP)
        {
            KillSequence bestSequence = null;
            float bestScore = float.MinValue;

            foreach (var attack in attacks)
            {
                var (minPerShot, maxPerShot, _) = CombatAPI.GetDamagePrediction(attack, target);
                if (maxPerShot <= 0) continue;
                // Per-bullet prediction: scale a burst by the bullets expected to reach the target.
                float shots = ScatterShotPredictor.ShotsWorth(attack, target);
                float minDamage = minPerShot * shots;
                float maxDamage = maxPerShot * shots;

                float pKillIfHit;
                if (minDamage >= targetHP) pKillIfHit = 1f;
                else if (maxDamage >= targetHP)
                {
                    float range = Math.Max(1f, maxDamage - minDamage);
                    pKillIfHit = (maxDamage - targetHP) / range;
                }
                else continue;

                float hitChance = GetHitChance01(situation?.Unit, target, attack);
                float killProb = hitChance * pKillIfHit;

                float avgDamage = (minDamage + maxDamage) / 2f;
                float apCost = CombatAPI.GetAbilityAPCost(attack);
                float efficiency = (killProb * avgDamage) / Math.Max(apCost, 0.1f);

                float aoeBonus = 0f;
                if (situation != null)
                {
                    int aoeEnemyCount = CombatAPI.CountEnemiesInPattern(
                        attack,
                        target.Position,
                        situation.Unit.Position,
                        situation.Enemies);

                    int additionalEnemies = Math.Max(0, aoeEnemyCount - 1);
                    aoeBonus = additionalEnemies * 15f;

                    if (additionalEnemies > 0)
                    {
                        Log.Analysis.Debug($"[KillSimulator] Single-kill AOE: {attack.Name} " +
                            $"hits {aoeEnemyCount} enemies → +{aoeBonus:F0} bonus");
                    }
                }

                float totalScore = efficiency + aoeBonus;

                if (totalScore > bestScore)
                {
                    bestScore = totalScore;
                    bestSequence = new KillSequence
                    {
                        Target = target,
                        Abilities = new List<AbilityData> { attack },
                        TotalDamage = avgDamage,
                        TargetHP = targetHP,
                        APCost = apCost,
                        KillProbability = killProb
                    };
                }
            }

            return bestSequence;
        }

        private static float GetHitChance01(BaseUnitEntity caster, BaseUnitEntity target, AbilityData ability)
        {
            if (caster == null || target == null || ability == null) return 1f;
            try
            {
                var info = CombatAPI.GetHitChance(ability, caster, target);
                if (info == null) return 1f;
                return Math.Max(0f, Math.Min(1f, info.HitChance / 100f));
            }
            catch
            {
                return 1f;
            }
        }

        private static KillSequence SimulateWithBuffs(
            Situation situation,
            BaseUnitEntity target,
            List<AbilityData> attacks,
            float targetHP)
        {
            // AvailableAbilities → AvailableBuffs
            var attackBuffs = situation.AvailableBuffs
                .Where(a => AbilityDatabase.GetTiming(a) == AbilityTiming.PreAttackBuff)
                .ToList();

            if (attackBuffs.Count == 0)
                return null;

            KillSequence bestSequence = null;
            float bestScore = float.MinValue;

            foreach (var buff in attackBuffs)
            {
                float buffMultiplier = EstimateBuffMultiplier(buff);
                float buffAPCost = CombatAPI.GetAbilityAPCost(buff);

                foreach (var attack in attacks)
                {
                    var (minDamage, maxDamage, _) = CombatAPI.GetDamagePrediction(attack, target);
                    float avgDamage = (minDamage + maxDamage) / 2f * ScatterShotPredictor.ShotsWorth(attack, target);
                    float buffedDamage = avgDamage * buffMultiplier;

                    if (buffedDamage >= targetHP)
                    {
                        float attackAPCost = CombatAPI.GetAbilityAPCost(attack);
                        float totalAPCost = buffAPCost + attackAPCost;

                        if (situation.CurrentAP >= totalAPCost)
                        {
                            float hitChance = GetHitChance01(situation.Unit, target, attack);
                            float killProb = hitChance;

                            float efficiency = (killProb * buffedDamage) / Math.Max(totalAPCost, 0.1f);

                            float aoeBonus = 0f;
                            int aoeEnemyCount = CombatAPI.CountEnemiesInPattern(
                                attack,
                                target.Position,
                                situation.Unit.Position,
                                situation.Enemies);

                            int additionalEnemies = Math.Max(0, aoeEnemyCount - 1);
                            aoeBonus = additionalEnemies * 15f;

                            float totalScore = efficiency + aoeBonus;

                            if (totalScore > bestScore)
                            {
                                bestScore = totalScore;
                                bestSequence = new KillSequence
                                {
                                    Target = target,
                                    Abilities = new List<AbilityData> { buff, attack },
                                    TotalDamage = buffedDamage,
                                    TargetHP = targetHP,
                                    APCost = totalAPCost,
                                    KillProbability = killProb
                                };

                                if (additionalEnemies > 0)
                                {
                                    Log.Analysis.Debug($"[KillSimulator] Buff+Attack AOE: {buff.Name} + {attack.Name} " +
                                        $"hits {aoeEnemyCount} enemies → +{aoeBonus:F0} bonus");
                                }
                            }
                        }
                    }
                }
            }

            if (bestSequence != null)
            {
                Log.Analysis.Debug($"[KillSimulator] Buff+Attack kill: {bestSequence.Abilities[0].Name} + {bestSequence.Abilities[1].Name} " +
                    $"= {bestSequence.TotalDamage:F0} dmg >= {targetHP:F0} HP (score={bestScore:F0})");
            }

            return bestSequence;
        }

        private static KillSequence SimulateMultiAttack(
            Situation situation,
            BaseUnitEntity target,
            List<AbilityData> attacks,
            float targetHP,
            int maxAbilities)
        {
            var sortedAttacks = attacks
                .Select(a => {
                    var (min, max, _) = CombatAPI.GetDamagePrediction(a, target);
                    float damage = (min + max) / 2f * ScatterShotPredictor.ShotsWorth(a, target);
                    float apCost = CombatAPI.GetAbilityAPCost(a);

                    int aoeEnemyCount = CombatAPI.CountEnemiesInPattern(
                        a,
                        target.Position,
                        situation.Unit.Position,
                        situation.Enemies);

                    int additionalEnemies = Math.Max(0, aoeEnemyCount - 1);

                    float aoeBonus = additionalEnemies * 15f;

                    if (additionalEnemies > 0)
                    {
                        Log.Analysis.Debug($"[KillSimulator] AOE bonus: {a.Name} hits {aoeEnemyCount} enemies (+{additionalEnemies} additional) → +{aoeBonus:F0} efficiency");
                    }

                    return new {
                        Attack = a,
                        Damage = damage,
                        APCost = apCost,
                        AoEBonus = aoeBonus,
                        AdditionalEnemies = additionalEnemies
                    };
                })
                .Where(x => x.Damage > 0)
                .OrderByDescending(x => (x.Damage / Math.Max(x.APCost, 0.1f)) + x.AoEBonus)
                .ToList();

            if (sortedAttacks.Count == 0)
                return null;

            var sequence = new KillSequence { Target = target, TargetHP = targetHP };
            float remainingAP = situation.CurrentAP;
            float totalDamage = 0f;
            float chainKillProb = 1f;
            var usedAbilities = new HashSet<string>();
            // Abilities in one cooldown group cannot follow each other in a turn: using one puts the whole group
            // on cooldown (PartAbilityCooldowns.StartCooldown). All weapon attacks share such a group, which is
            // why Single Shot then Burst Fire is not a real sequence.
            var usedGroups = new HashSet<object>();

            foreach (var item in sortedAttacks)
            {
                if (sequence.Abilities.Count >= maxAbilities)
                    break;

                if (remainingAP < item.APCost)
                    continue;

                string abilityId = item.Attack.Blueprint?.AssetGuid?.ToString() ?? item.Attack.Name;
                if (usedAbilities.Contains(abilityId))
                    continue;

                // Only groups with a real cooldown lock their members (StartGroupCooldown skips 0 rounds).
                var groups = item.Attack.AbilityGroups;
                bool groupTaken = false;
                foreach (var group in groups)
                {
                    if (group != null && group.CooldownInRounds > 0 && usedGroups.Contains(group)) { groupTaken = true; break; }
                }
                if (groupTaken)
                    continue;
                foreach (var group in groups)
                {
                    if (group != null && group.CooldownInRounds > 0) usedGroups.Add(group);
                }

                float thisHit = GetHitChance01(situation.Unit, target, item.Attack);
                chainKillProb *= thisHit;

                usedAbilities.Add(abilityId);
                sequence.Abilities.Add(item.Attack);
                sequence.APCost += item.APCost;
                totalDamage += item.Damage;
                remainingAP -= item.APCost;

                if (totalDamage >= targetHP)
                {
                    sequence.TotalDamage = totalDamage;
                    sequence.KillProbability = chainKillProb;
                    Log.Analysis.Debug($"[KillSimulator] Multi-attack kill: {sequence.Abilities.Count} abilities = {totalDamage:F0} dmg >= {targetHP:F0} HP, P(kill)={chainKillProb:F2}");
                    return sequence;
                }
            }

            sequence.TotalDamage = totalDamage;
            sequence.KillProbability = chainKillProb * (totalDamage / Math.Max(1f, targetHP));
            return sequence;
        }

        internal static float EstimateBuffMultiplier(AbilityData buff)
        {
            if (buff?.Blueprint == null)
                return 1.25f;

            try
            {
                var components = buff.Blueprint.ComponentsArray;
                if (components == null) return 1.2f;

                //   PercentDamageModifier (+%) → 1 + sum(percent/100)
                //   UnmodifiablePercentDamageModifier → 1 + sum(percent/100)
                float multiplier = 1f;
                bool foundAny = false;

                foreach (var component in components)
                {
                    if (component == null) continue;

#pragma warning disable 0612
                    if (component is WarhammerDamageModifier dmgMod)
                    {
                        float pct = ReadSimpleContextValue(dmgMod.PercentDamageModifier);
                        float pctUnmod = ReadSimpleContextValue(dmgMod.UnmodifiablePercentDamageModifier);
                        if (pct != 0f || pctUnmod != 0f)
                        {
                            multiplier *= 1f + (pct + pctUnmod) / 100f;
                            foundAny = true;
                            Log.Analysis.Debug($"[KillSimulator] {component.GetType().Name}: pct={pct}+{pctUnmod} → ×{1f + (pct + pctUnmod) / 100f:F2}");
                        }
                        else
                        {
                            multiplier *= 1.15f;
                            foundAny = true;
                            Log.Analysis.Debug($"[KillSimulator] {component.GetType().Name}: complex ContextValue → fallback ×1.15");
                        }
                    }
                    else if (component is WarhammerDamageBonusAgainstSize ||
                             component is WarhammerModifyOutgoingAttackDamage)
                    {
                        multiplier *= 1.15f;
                        foundAny = true;
                        Log.Analysis.Debug($"[KillSimulator] {component.GetType().Name}: legacy → fallback ×1.15");
                    }
                    else if (component is WarhammerCriticalDamageModifier)
                    {
                        multiplier *= 1.1f;
                        foundAny = true;
                        Log.Analysis.Debug($"[KillSimulator] {component.GetType().Name}: critical → ×1.1");
                    }
#pragma warning restore 0612
                }

                if (foundAny) return multiplier;
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[KillSimulator] EstimateBuffMultiplier component analysis error");
            }

            return 1f;
        }

        private static float ReadSimpleContextValue(Kingmaker.UnitLogic.Mechanics.ContextValueModifier mod)
        {
            if (mod == null || !mod.Enabled) return 0f;
            try
            {
                if (mod.IsValueSimple) return mod.Value;
                return 0f;
            }
            catch
            {
                return 0f;
            }
        }

        public static bool CanConfirmKill(Situation situation, BaseUnitEntity target)
        {
            var sequence = FindKillSequence(situation, target);
            return sequence != null && sequence.IsConfirmedKill;
        }
    }
}
