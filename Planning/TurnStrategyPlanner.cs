using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning
{
    /// <summary>
    ///
    ///   0 PureAttack       — Attack×N
    ///   1 BuffedAttack      — Buff → Attack×(N-1)
    ///   2 RnGChain          — Attack×K → R&amp;G → Attack×1
    ///   3 BuffedRnGChain    — Buff → Attack×K → R&amp;G → Attack×1
    ///   5 BuffedAoE         — Buff → AoE×N
    ///   6 AoERnGChain       — AoE×K → R&amp;G → Attack×1
    ///   8 DebuffedAttack    — Debuff → Attack×(N-1)
    ///   9 BuffedRnGAoE      — Buff → AoE×K → R&amp;G → Attack×1
    ///
    ///   Score = TotalDamage + KillBonus + UtilityBonus
    ///
    /// </summary>
    public static class TurnStrategyPlanner
    {
        private static readonly List<CandidateScore> _candidates = new List<CandidateScore>(12);

        private const float MAX_KILL_BONUS = 15f;

        private const float KILL_CONFIRM_BONUS = 40f;

        private const float DEBUFF_UTILITY = 8f;

        private const float NON_DPS_COMPLEX_SEED_WEIGHT = 0.85f;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        private struct CandidateScore
        {
            public SequenceType Type;
            public float TotalDamage;
            public float KillBonus;
            public float UtilityBonus;
            public AbilityData Buff;
            public float RnGCost;
            public AbilityData RecommendedAoE;
            public AbilityData Debuff;
            public bool UsesAoE;
            public bool UsesKillSeq;
            public int ExpectedKills;
            public string Description;

            public float Score => TotalDamage + KillBonus + UtilityBonus;
        }

        private struct AttackProfile
        {
            public float DmgPerUseTotal;
            public float DmgPerUsePrimary;
            public float Cost;
            public int TargetsHit;
            public string Description;

            public bool IsValid => Cost > 0 && DmgPerUseTotal > 0;
        }

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public static TurnStrategy Evaluate(Situation situation, Settings.AIRole role = Settings.AIRole.DPS)
        {
            try
            {
                return EvaluateInternal(situation, role);
            }
            catch (Exception ex)
            {
                Log.Planning.Info($"[Strategy] Error in Evaluate: {ex.Message}");
                return null;
            }
        }

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        private static TurnStrategy EvaluateInternal(Situation situation, Settings.AIRole role)
        {
            _candidates.Clear();

            var unit = situation.Unit;
            float ap = situation.CurrentAP;
            var target = situation.BestTarget;

            if (target == null || !situation.HasHittableEnemies)
                return null;

            float targetHP = target.Health.HitPointsLeft;
            if (targetHP <= 0) return null;

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════

            var singleProfile = FindSingleProfile(situation, target);
            AbilityData bestAoEAbility;
            var aoeProfile = FindAoEProfile(situation, target, ap, out bestAoEAbility);

            float singleDPA = singleProfile.IsValid ? singleProfile.DmgPerUseTotal / singleProfile.Cost : 0f;
            float aoeDPA = aoeProfile.IsValid ? aoeProfile.DmgPerUseTotal / aoeProfile.Cost : 0f;
            bool aoeWinsOverall = aoeProfile.IsValid && aoeDPA > singleDPA && aoeProfile.TargetsHit >= 2;
            var profile = aoeWinsOverall ? aoeProfile : singleProfile;

            if (!profile.IsValid) return null;

            if (aoeWinsOverall && Main.IsDebugEnabled)
            {
                Log.Planning.Debug($"[Strategy] Profile: AoE({aoeProfile.Description}) wins \u2014 " +
                    $"{aoeProfile.DmgPerUsePrimary:F0}\u00d7{aoeProfile.TargetsHit}t/{aoeProfile.Cost:F1}AP = {aoeDPA:F1} DPA > " +
                    $"Single {singleProfile.DmgPerUsePrimary:F0}/{singleProfile.Cost:F1}AP = {singleDPA:F1} DPA");
            }

            bool hasAoEProfile = aoeProfile.IsValid && aoeProfile.TargetsHit >= 2;

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════

            // ── R&G ──
            var rng = situation.RunAndGunAbility;
            float rngCost = rng != null ? CombatAPI.GetAbilityAPCost(rng) : 0f;
            bool hasRnG = rng != null && rngCost <= ap;

            AbilityData bestBuff = null;
            float bestBuffMultiplier = 1f;
            float bestBuffCost = 0f;

            if (situation.AvailableBuffs != null)
            {
                foreach (var buff in situation.AvailableBuffs)
                {
                    if (AbilityDatabase.GetTiming(buff) != AbilityTiming.PreAttackBuff) continue;
                    if (AbilityDatabase.IsRunAndGun(buff)) continue;
                    if (AbilityDatabase.IsPostFirstAction(buff)) continue;

                    float cost = CombatAPI.GetAbilityAPCost(buff);
                    if (cost > ap) continue;

                    float mult = KillSimulator.EstimateBuffMultiplier(buff);
                    if (mult > bestBuffMultiplier)
                    {
                        bestBuffMultiplier = mult;
                        bestBuff = buff;
                        bestBuffCost = cost;
                    }
                }
            }
            bool hasBuff = bestBuff != null && bestBuffMultiplier > 1f;

            AbilityData bestDebuff = FindBestDebuff(situation, ap);
            float bestDebuffCost = bestDebuff != null ? CombatAPI.GetAbilityAPCost(bestDebuff) : 0f;
            bool hasDebuff = bestDebuff != null && bestDebuffCost < ap;

            KillSimulator.KillSequence killSeq = null;
            try { killSeq = KillSimulator.FindKillSequence(situation, target); }
            catch { }
            bool hasKillSeq = killSeq != null && killSeq.IsConfirmedKill && killSeq.APCost <= ap;

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════

            {
                int attacks = (int)(ap / profile.Cost);
                if (attacks > 0)
                {
                    float totalDmg = attacks * profile.DmgPerUseTotal;
                    float primaryDmg = attacks * profile.DmgPerUsePrimary;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.Standard,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        Description = $"{profile.Description}\u00d7{attacks} = {totalDmg:F0}dmg"
                    });
                }
            }


            if (hasBuff)
            {
                float apAfterBuff = ap - bestBuffCost;
                int attacks = (int)(apAfterBuff / profile.Cost);
                if (attacks > 0)
                {
                    float totalDmg = attacks * profile.DmgPerUseTotal * bestBuffMultiplier;
                    float primaryDmg = attacks * profile.DmgPerUsePrimary * bestBuffMultiplier;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.BuffedAttack,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        Buff = bestBuff,
                        Description = $"Buff({bestBuff.Name}) \u2192 {profile.Description}\u00d7{attacks} = {totalDmg:F0}dmg (\u00d7{bestBuffMultiplier:F2})"
                    });
                }
            }

            if (hasRnG)
            {
                float apForPreAttack = ap - rngCost;
                int preAttacks = Math.Max(1, (int)(apForPreAttack / profile.Cost));
                int postAttacks = 1;

                float totalDmg = (preAttacks + postAttacks) * profile.DmgPerUseTotal;
                float primaryDmg = (preAttacks + postAttacks) * profile.DmgPerUsePrimary;

                _candidates.Add(new CandidateScore
                {
                    Type = SequenceType.RnGChain,
                    TotalDamage = totalDmg,
                    KillBonus = CalcKillBonus(primaryDmg, targetHP),
                    RnGCost = rngCost,
                    Description = $"{profile.Description}\u00d7{preAttacks} \u2192 R&G \u2192 {profile.Description}\u00d7{postAttacks} = {totalDmg:F0}dmg"
                });
            }

            if (hasBuff && hasRnG)
            {
                float apAfterBuff = ap - bestBuffCost;
                float apForPreAttack = apAfterBuff - rngCost;
                int preAttacks = Math.Max(0, (int)(apForPreAttack / profile.Cost));
                int postAttacks = (preAttacks > 0) ? 1 : 0;

                if (preAttacks > 0)
                {
                    float totalDmg = (preAttacks + postAttacks) * profile.DmgPerUseTotal * bestBuffMultiplier;
                    float primaryDmg = (preAttacks + postAttacks) * profile.DmgPerUsePrimary * bestBuffMultiplier;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.BuffedRnGChain,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        Buff = bestBuff,
                        RnGCost = rngCost,
                        Description = $"Buff({bestBuff.Name}) \u2192 {profile.Description}\u00d7{preAttacks} \u2192 R&G \u2192 {profile.Description}\u00d7{postAttacks} = {totalDmg:F0}dmg (\u00d7{bestBuffMultiplier:F2})"
                    });
                }
            }

            if (hasAoEProfile)
            {
                int aoeUses = (int)(ap / aoeProfile.Cost);
                if (aoeUses > 0)
                {
                    float totalDmg = aoeUses * aoeProfile.DmgPerUseTotal;
                    float primaryDmg = aoeUses * aoeProfile.DmgPerUsePrimary;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.AoEFocus,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        RecommendedAoE = bestAoEAbility,
                        UsesAoE = true,
                        Description = $"{aoeProfile.Description}\u00d7{aoeUses} = {totalDmg:F0}dmg ({aoeProfile.TargetsHit}enemies)"
                    });
                }
            }

            if (hasBuff && hasAoEProfile)
            {
                float apAfterBuff = ap - bestBuffCost;
                int aoeUses = (int)(apAfterBuff / aoeProfile.Cost);
                if (aoeUses > 0)
                {
                    float totalDmg = aoeUses * aoeProfile.DmgPerUseTotal * bestBuffMultiplier;
                    float primaryDmg = aoeUses * aoeProfile.DmgPerUsePrimary * bestBuffMultiplier;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.BuffedAoE,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        Buff = bestBuff,
                        RecommendedAoE = bestAoEAbility,
                        UsesAoE = true,
                        Description = $"Buff({bestBuff.Name}) \u2192 {aoeProfile.Description}\u00d7{aoeUses} = {totalDmg:F0}dmg (\u00d7{bestBuffMultiplier:F2})"
                    });
                }
            }

            if (hasAoEProfile && hasRnG && singleProfile.IsValid)
            {
                float apForAoE = ap - rngCost;
                int aoeUses = Math.Max(1, (int)(apForAoE / aoeProfile.Cost));
                int bonusAttacks = 1;

                float aoeDmg = aoeUses * aoeProfile.DmgPerUseTotal;
                float bonusDmg = bonusAttacks * singleProfile.DmgPerUseTotal;
                float primaryDmg = aoeUses * aoeProfile.DmgPerUsePrimary + bonusAttacks * singleProfile.DmgPerUsePrimary;

                _candidates.Add(new CandidateScore
                {
                    Type = SequenceType.AoERnGChain,
                    TotalDamage = aoeDmg + bonusDmg,
                    KillBonus = CalcKillBonus(primaryDmg, targetHP),
                    RnGCost = rngCost,
                    RecommendedAoE = bestAoEAbility,
                    UsesAoE = true,
                    Description = $"{aoeProfile.Description}\u00d7{aoeUses} \u2192 R&G \u2192 Single\u00d7{bonusAttacks} = {aoeDmg + bonusDmg:F0}dmg"
                });
            }

            if (hasKillSeq)
            {
                float killDmg = killSeq.TotalDamage;
                float killBonus = KILL_CONFIRM_BONUS + CalcKillBonus(killDmg, targetHP);

                float remainAP = ap - killSeq.APCost;
                int extraAttacks = profile.IsValid ? (int)(remainAP / profile.Cost) : 0;
                float extraDmg = extraAttacks * profile.DmgPerUseTotal;

                _candidates.Add(new CandidateScore
                {
                    Type = SequenceType.KillSequence,
                    TotalDamage = killDmg + extraDmg,
                    KillBonus = killBonus,
                    UsesKillSeq = true,
                    ExpectedKills = 1,
                    Description = $"KillSeq({killSeq.Abilities.Count}ab, {killSeq.APCost:F1}AP) on {target.CharacterName} = {killDmg:F0}dmg+{extraAttacks}extra (kill={killBonus:F0})"
                });
            }

            if (hasDebuff && singleProfile.IsValid)
            {
                float apAfterDebuff = ap - bestDebuffCost;
                int attacks = (int)(apAfterDebuff / singleProfile.Cost);
                if (attacks > 0)
                {
                    float totalDmg = attacks * singleProfile.DmgPerUseTotal;
                    float primaryDmg = attacks * singleProfile.DmgPerUsePrimary;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.DebuffedAttack,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        UtilityBonus = DEBUFF_UTILITY,
                        Debuff = bestDebuff,
                        Description = $"Debuff({bestDebuff.Name}) \u2192 Single\u00d7{attacks} = {totalDmg:F0}dmg +{DEBUFF_UTILITY:F0}util"
                    });
                }
            }

            if (hasBuff && hasAoEProfile && hasRnG && singleProfile.IsValid)
            {
                float apRemain = ap - bestBuffCost;
                int aoeUses = Math.Max(0, (int)((apRemain - rngCost) / aoeProfile.Cost));

                if (aoeUses > 0)
                {
                    int bonusAttacks = 1;
                    float aoeDmg = aoeUses * aoeProfile.DmgPerUseTotal * bestBuffMultiplier;
                    float bonusDmg = bonusAttacks * singleProfile.DmgPerUseTotal * bestBuffMultiplier;
                    float totalDmg = aoeDmg + bonusDmg;
                    float primaryDmg = (aoeUses * aoeProfile.DmgPerUsePrimary +
                                        bonusAttacks * singleProfile.DmgPerUsePrimary) * bestBuffMultiplier;

                    _candidates.Add(new CandidateScore
                    {
                        Type = SequenceType.BuffedRnGAoE,
                        TotalDamage = totalDmg,
                        KillBonus = CalcKillBonus(primaryDmg, targetHP),
                        Buff = bestBuff,
                        RnGCost = rngCost,
                        RecommendedAoE = bestAoEAbility,
                        UsesAoE = true,
                        Description = $"Buff({bestBuff.Name}) \u2192 {aoeProfile.Description}\u00d7{aoeUses} \u2192 R&G \u2192 Single\u00d7{bonusAttacks} = {totalDmg:F0}dmg (\u00d7{bestBuffMultiplier:F2})"
                    });
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════

            if (_candidates.Count == 0) return null;

            bool isPrimaryDPS = role == Settings.AIRole.DPS || role == Settings.AIRole.Auto;

            string encounterType = Core.TeamBlackboard.Instance?.CommanderDirective?.EncounterType ?? "normal";

            CandidateScore best = _candidates[0];
            float bestScore = GetWeightedScore(_candidates[0], isPrimaryDPS) * GetEncounterBias(_candidates[0].Type, encounterType);
            for (int i = 1; i < _candidates.Count; i++)
            {
                float score = GetWeightedScore(_candidates[i], isPrimaryDPS) * GetEncounterBias(_candidates[i].Type, encounterType);
                if (score > bestScore)
                {
                    best = _candidates[i];
                    bestScore = score;
                }
            }

            Log.Planning.Info($"[Strategy] {unit.CharacterName} ({role}): Selected {best.Type} \u2014 {best.Description}" +
                $" (score={best.Score:F0}{(isPrimaryDPS ? "" : $", weighted={bestScore:F0}")}, candidates={_candidates.Count})");

            if (Main.IsDebugEnabled)
            {
                for (int i = 0; i < _candidates.Count; i++)
                {
                    var c = _candidates[i];
                    float ws = GetWeightedScore(c, isPrimaryDPS);
                    Log.Planning.Debug($"[Strategy]   #{i} {c.Type}: dmg={c.TotalDamage:F0} + kill={c.KillBonus:F1} + util={c.UtilityBonus:F1} = {c.Score:F0}{(isPrimaryDPS ? "" : $" (w={ws:F0})")} \u2014 {c.Description}");
                }
            }

            // ══════════════════════════════════════════════════════════════
            // ══════════════════════════════════════════════════════════════

            bool plansPostAction = best.Type == SequenceType.RnGChain ||
                                   best.Type == SequenceType.BuffedRnGChain ||
                                   best.Type == SequenceType.AoERnGChain ||
                                   best.Type == SequenceType.BuffedRnGAoE;

            return new TurnStrategy
            {
                Sequence = best.Type,
                ShouldBuffBeforeAttack = best.Buff != null,
                RecommendedBuff = best.Buff,
                ReservedAPForPostAction = best.RnGCost,
                PlansPostAction = plansPostAction,
                ExpectedTotalDamage = best.TotalDamage,
                Reason = best.Description,
                ShouldPrioritizeAoE = best.UsesAoE,
                RecommendedAoE = best.RecommendedAoE,
                PrioritizesKillSequence = best.UsesKillSeq,
                ShouldDebuffBeforeAttack = best.Debuff != null,
                ExpectedKills = best.ExpectedKills
            };
        }

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        private static AttackProfile FindSingleProfile(Situation situation, BaseUnitEntity target)
        {
            var primaryAttack = situation.PrimaryAttack;
            if (primaryAttack == null)
                return default;

            float cost = CombatAPI.GetAbilityAPCost(primaryAttack);
            if (cost <= 0) cost = 1f;

            // Expected damage from the game's per-target preview: hit chance, every bullet of a burst,
            // overkill capped at the target's HP. Falls back to the raw per-hit prediction.
            var est = AoEDamageEstimator.Estimate(primaryAttack, target, situation.Unit.Position);
            float avg;
            if (est.Valid && est.EnemiesHit > 0)
            {
                avg = est.EnemyDamage - est.AllyDamage;
            }
            else
            {
                var (pMin, pMax, _) = CombatAPI.GetDamagePrediction(primaryAttack, target);
                avg = (pMin + pMax) / 2f;
            }

            return new AttackProfile
            {
                DmgPerUseTotal = avg,
                DmgPerUsePrimary = avg,
                Cost = cost,
                TargetsHit = 1,
                Description = "Single"
            };
        }

        private static AttackProfile FindAoEProfile(Situation situation, BaseUnitEntity target, float ap, out AbilityData bestAoEAbility)
        {
            bestAoEAbility = null;

            if (situation.AvailableAoEAttacks == null || situation.AvailableAoEAttacks.Count == 0)
                return default;

            var unit = situation.Unit;
            int maxAlliesHit = Settings.AIConfig.GetAoEConfig().MaxPlayerAlliesHit;

            float bestDPA = 0f;
            AttackProfile bestProfile = default;

            foreach (var aoe in situation.AvailableAoEAttacks)
            {
                float cost = CombatAPI.GetAbilityAPCost(aoe);
                if (cost <= 0) cost = 1f;
                if (cost > ap) continue;

                // Sum of each hit creature's own expected damage (armour, falloff, hit chance, overkill cap),
                // minus damage to allies. Falls back to primary-target damage × count when the preview is empty.
                var est = CombatAPI.IsPointTargetAbility(aoe)
                    ? AoEDamageEstimator.Estimate(aoe, target.Position, unit.Position)
                    : AoEDamageEstimator.Estimate(aoe, target, unit.Position);

                int enemyHits, allyHits;
                float totalPerUse, avg;
                if (est.Valid)
                {
                    enemyHits = est.EnemiesHit;
                    allyHits = est.AlliesHit;
                    totalPerUse = est.EnemyDamage - est.AllyDamage;
                    avg = enemyHits > 0 ? est.EnemyDamage / enemyHits : 0f;
                }
                else
                {
                    var (aMin, aMax, _) = CombatAPI.GetDamagePrediction(aoe, target);
                    avg = (aMin + aMax) / 2f;
                    CombatAPI.CountUnitsInPattern(aoe, target.Position, unit.Position,
                        unit, situation.Enemies, situation.Allies, out enemyHits, out allyHits);
                    totalPerUse = avg * enemyHits;
                }
                if (avg <= 0 || totalPerUse <= 0) continue;

                if (enemyHits < 2) continue;
                if (allyHits > maxAlliesHit)
                {
                    if (Main.IsDebugEnabled)
                        Log.Planning.Debug($"[Strategy] AoE({aoe.Name}) skipped: {allyHits} allies hit > max {maxAlliesHit}");
                    continue;
                }

                float dpa = totalPerUse / cost;

                if (dpa > bestDPA)
                {
                    bestDPA = dpa;
                    bestAoEAbility = aoe;
                    bestProfile = new AttackProfile
                    {
                        DmgPerUseTotal = totalPerUse,
                        DmgPerUsePrimary = avg,
                        Cost = cost,
                        TargetsHit = enemyHits,
                        Description = $"AoE({aoe.Name},{enemyHits}t)"
                    };
                }
            }

            return bestProfile;
        }

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        private static AbilityData FindBestDebuff(Situation situation, float ap)
        {
            if (situation.AvailableDebuffs == null || situation.AvailableDebuffs.Count == 0)
                return null;

            AbilityData best = null;
            float bestCost = float.MaxValue;

            foreach (var debuff in situation.AvailableDebuffs)
            {
                float cost = CombatAPI.GetAbilityAPCost(debuff);
                if (cost <= 0 || cost >= ap) continue;

                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = debuff;
                }
            }

            return best;
        }

        private static float CalcKillBonus(float dmgOnPrimary, float targetHP)
        {
            if (targetHP <= 0) return 0f;
            float killProgress = Math.Min(1f, dmgOnPrimary / targetHP);
            return killProgress * MAX_KILL_BONUS;
        }

        private static float GetWeightedScore(CandidateScore c, bool isPrimaryDPS)
        {
            if (isPrimaryDPS) return c.Score;

            switch (c.Type)
            {
                case SequenceType.BuffedAttack:
                case SequenceType.BuffedRnGChain:
                case SequenceType.BuffedAoE:
                case SequenceType.BuffedRnGAoE:
                case SequenceType.KillSequence:
                case SequenceType.DebuffedAttack:
                    return c.Score * NON_DPS_COMPLEX_SEED_WEIGHT;
                default:
                    return c.Score;
            }
        }

        private static float GetEncounterBias(SequenceType seqType, string encounterType)
        {
            switch (encounterType)
            {
                case "cleanup":
                case "horde":
                    switch (seqType)
                    {
                        case SequenceType.AoEFocus:
                        case SequenceType.BuffedAoE:
                        case SequenceType.AoERnGChain:
                        case SequenceType.BuffedRnGAoE: return 1.15f;
                        case SequenceType.KillSequence: return 0.90f;
                        default: return 1.0f;
                    }

                case "elite":
                    switch (seqType)
                    {
                        case SequenceType.BuffedAttack:
                        case SequenceType.KillSequence:
                        case SequenceType.DebuffedAttack: return 1.15f;
                        case SequenceType.AoEFocus: return 0.95f;
                        default: return 1.0f;
                    }

                case "boss":
                    switch (seqType)
                    {
                        case SequenceType.KillSequence:
                        case SequenceType.DebuffedAttack:
                        case SequenceType.BuffedRnGChain:
                        case SequenceType.BuffedAttack: return 1.15f;
                        case SequenceType.AoEFocus:
                        case SequenceType.BuffedAoE:
                        case SequenceType.AoERnGChain: return 0.90f;
                        default: return 1.0f;
                    }

                case "ambush":
                    switch (seqType)
                    {
                        case SequenceType.RnGChain:
                        case SequenceType.BuffedRnGChain:
                        case SequenceType.AoERnGChain: return 1.15f;
                        default: return 1.0f;
                    }

                case "normal":
                default:
                    return 1.0f;
            }
        }

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public static List<TurnStrategy> EvaluateTopN(Situation situation, Settings.AIRole role, int count = 3)
        {
            var results = new List<TurnStrategy>(count);

            try
            {
                EvaluateInternal(situation, role);

                if (_candidates.Count == 0)
                    return results;

                bool isPrimaryDPS = role == Settings.AIRole.DPS || role == Settings.AIRole.Auto;

                int candidateCount = _candidates.Count;
                int resultCount = candidateCount < count ? candidateCount : count;

                var used = new bool[candidateCount];
                for (int picked = 0; picked < resultCount; picked++)
                {
                    int bestIdx = -1;
                    float bestScore = float.MinValue;

                    for (int i = 0; i < candidateCount; i++)
                    {
                        if (used[i]) continue;
                        float score = GetWeightedScore(_candidates[i], isPrimaryDPS);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestIdx = i;
                        }
                    }

                    if (bestIdx < 0) break;
                    used[bestIdx] = true;
                    results.Add(BuildStrategyFromCandidate(_candidates[bestIdx]));
                }

                if (Main.IsDebugEnabled)
                {
                    Log.Planning.Debug($"[Strategy] EvaluateTopN: Returning {results.Count}/{candidateCount} strategies for {situation.Unit?.CharacterName}");
                    for (int i = 0; i < results.Count; i++)
                        Log.Planning.Debug($"[Strategy]   TopN #{i}: {results[i].Sequence} — {results[i].Reason}");
                }
            }
            catch (Exception ex)
            {
                Log.Planning.Info($"[Strategy] Error in EvaluateTopN: {ex.Message}");
            }

            return results;
        }

        private static TurnStrategy BuildStrategyFromCandidate(CandidateScore candidate)
        {
            bool plansPostAction = candidate.Type == SequenceType.RnGChain ||
                                   candidate.Type == SequenceType.BuffedRnGChain ||
                                   candidate.Type == SequenceType.AoERnGChain ||
                                   candidate.Type == SequenceType.BuffedRnGAoE;

            return new TurnStrategy
            {
                Sequence = candidate.Type,
                ShouldBuffBeforeAttack = candidate.Buff != null,
                RecommendedBuff = candidate.Buff,
                ReservedAPForPostAction = candidate.RnGCost,
                PlansPostAction = plansPostAction,
                ExpectedTotalDamage = candidate.TotalDamage,
                Reason = candidate.Description,
                ShouldPrioritizeAoE = candidate.UsesAoE,
                RecommendedAoE = candidate.RecommendedAoE,
                PrioritizesKillSequence = candidate.UsesKillSeq,
                ShouldDebuffBeforeAttack = candidate.Debuff != null,
                ExpectedKills = candidate.ExpectedKills
            };
        }

    }
}
