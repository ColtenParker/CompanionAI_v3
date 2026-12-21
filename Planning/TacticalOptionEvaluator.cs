using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.View.Covers;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning
{
    public enum TacticalStrategy
    {
        AttackFromCurrent,

        MoveToAttack,

        AttackThenRetreat,

        MoveOnly
    }

    public struct TacticalOption
    {
        public TacticalStrategy Strategy;
        public float Score;
        public bool IsViable;
        public int HittableEnemyCount;
        public CustomGridNodeBase DestinationNode;
        public Vector3 DestinationPosition;
        public string Reason;

        public override string ToString()
        {
            return $"{Strategy}(score={Score:F0}, hittable={HittableEnemyCount}, viable={IsViable}, {Reason})";
        }
    }

    public class TacticalEvaluation
    {
        public TacticalStrategy ChosenStrategy;
        public TacticalOption BestOption;
        public TacticalOption[] AllOptions;

        public bool ShouldMoveFirst => ChosenStrategy == TacticalStrategy.MoveToAttack;

        public Vector3? MoveDestination =>
            BestOption.DestinationNode != null ? (Vector3?)BestOption.DestinationPosition : null;

        public int ExpectedHittableCount => BestOption.HittableEnemyCount;

        public bool WasEvaluated;

        public override string ToString()
        {
            if (!WasEvaluated) return "[TacticalEval] Not evaluated";
            return $"Chosen={ChosenStrategy}, Score={BestOption.Score:F0}, " +
                   $"Hittable={ExpectedHittableCount}, MoveFirst={ShouldMoveFirst}";
        }
    }

    /// <summary>
    ///
    ///
    ///
    /// </summary>
    public static class TacticalOptionEvaluator
    {
        #region Score Weights

        private const float W_HITTABLE = 40f;
        private const float W_HITTABLE_IMPROVEMENT = 25f;
        private const float W_MOVE_COST = 5f;
        // Margin a same-hittable move must clear over attacking from the current tile.
        private const float W_STAY_MARGIN = 30f;
        // Hit chance (percent) that counts as a good shot for the two rules above.
        private const float GOOD_SHOT_HIT_CHANCE = 50f;
        private const float W_ATTACK_BASE = 30f;
        private const float W_POSITION_QUALITY = 0.5f;

        #endregion

        public static bool ShouldEvaluate(Situation situation)
        {
            if (!situation.HasLivingEnemies) return false;
            if (situation.AvailableAttacks == null || situation.AvailableAttacks.Count == 0) return false;
            if (situation.IsHPCritical) return false;
            return CanAffordAttack(situation, situation.CurrentAP);
        }

        /// <summary>Any available attack (free ones included) payable with <paramref name="ap"/>.</summary>
        public static bool CanAffordAttack(Situation situation, float ap)
        {
            var attacks = situation.AvailableAttacks;
            for (int i = 0; i < (attacks?.Count ?? 0); i++)
            {
                if (attacks[i] != null && CombatAPI.GetEffectiveAPCost(attacks[i]) <= ap) return true;
            }
            return false;
        }

        public static TacticalEvaluation Evaluate(
            Situation situation,
            bool needsRetreat,
            string roleName)
        {
            var result = new TacticalEvaluation
            {
                AllOptions = new TacticalOption[4],
                WasEvaluated = true
            };

            int currentHittable = situation.NormalHittableCount;

            result.AllOptions[0] = EvaluateAttackFromCurrent(situation, currentHittable, needsRetreat);
            result.AllOptions[1] = EvaluateMoveToAttack(situation, currentHittable);
            result.AllOptions[2] = EvaluateAttackThenRetreat(situation, currentHittable, needsRetreat);
            result.AllOptions[3] = EvaluateMoveOnly(situation);

            float bestScore = float.MinValue;
            int bestIdx = 3;
            for (int i = 0; i < 4; i++)
            {
                if (result.AllOptions[i].IsViable && result.AllOptions[i].Score > bestScore)
                {
                    bestScore = result.AllOptions[i].Score;
                    bestIdx = i;
                }
            }

            result.BestOption = result.AllOptions[bestIdx];
            result.ChosenStrategy = result.BestOption.Strategy;

            Log.Planning.Info($"[{roleName}] ★ TacticalEval: {result}");
            for (int i = 0; i < 4; i++)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{roleName}]   Option {i}: {result.AllOptions[i]}");
            }

            return result;
        }

        #region Option A: AttackFromCurrent

        /// <summary>
        /// Viable: HittableEnemies > 0
        /// </summary>
        private static TacticalOption EvaluateAttackFromCurrent(
            Situation situation, int currentHittable, bool needsRetreat)
        {
            var option = new TacticalOption
            {
                Strategy = TacticalStrategy.AttackFromCurrent,
                HittableEnemyCount = currentHittable
            };

            if (currentHittable == 0)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "No hittable from current";
                return option;
            }

            option.IsViable = true;

            var unit = situation.Unit;
            float weaponRange = situation.BlendedAttackRange > 0
                ? situation.BlendedAttackRange
                : situation.WeaponRange.EffectiveRange;
            if (weaponRange <= 0f) weaponRange = Settings.SC.FallbackWeaponRange;
            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;

            var currentPosition = MovementAPI.EvaluateCurrentPosition(
                unit,
                situation.Enemies,
                weaponRange,
                situation.MinSafeDistance,
                role);

            float currentPositionQuality = currentPosition != null ? currentPosition.TotalScore * 0.8f : 0f;

            float score = currentHittable * W_HITTABLE + W_ATTACK_BASE;

            // avgHitChance 100% → factor 1.0, 80% → 0.72, 60% → 0.46
            // avgHitChance 52% → 0.37, 40% → 0.25, 20% → 0.09, 0% → 0.00
            float hitQualityFactor = 1.0f;
            if (situation.PrimaryAttack != null && situation.HittableEnemies != null
                && situation.HittableEnemies.Count > 0)
            {
                float totalHitChance = 0f;
                int hitChecked = 0;
                foreach (var enemy in situation.HittableEnemies)
                {
                    var hitInfo = CombatCache.GetHitChance(
                        situation.PrimaryAttack, situation.Unit, enemy);
                    if (hitInfo != null)
                    {
                        totalHitChance += hitInfo.HitChance;
                        hitChecked++;
                    }
                }
                if (hitChecked > 0)
                {
                    float avgHitChance = totalHitChance / hitChecked;
                    float normalized = avgHitChance / 100f;
                    hitQualityFactor = normalized * (float)Math.Sqrt(normalized);
                    score *= hitQualityFactor;
                }
            }

            if (needsRetreat && situation.PrefersRanged)
            {
                score -= 20f;
            }

            score += currentPositionQuality;

            option.Score = score;
            option.Reason = $"hittable={currentHittable}, hitQ={hitQualityFactor:F2}, posScore={(currentPosition?.TotalScore ?? 0):F0}";
            return option;
        }

        #endregion

        #region Option B: MoveToAttack

        private static TacticalOption EvaluateMoveToAttack(
            Situation situation, int currentHittable)
        {
            var option = new TacticalOption
            {
                Strategy = TacticalStrategy.MoveToAttack
            };

            float extendedMP = situation.CurrentMP + situation.MPBuffExpectedRecovery;
            if (!situation.CanMove || (situation.CurrentMP <= 0 && extendedMP <= 0))
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "Cannot move";
                return option;
            }

            if (!situation.HasLivingEnemies)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "No enemies";
                return option;
            }

            var unit = situation.Unit;
            AIRole role = situation.CharacterSettings?.Role ?? AIRole.Auto;
            MovementAPI.PositionScore bestPosition = null;

            if (!situation.PrefersRanged && situation.NearestEnemy != null
                && !CombatAPI.IsTargetImmuneToDamage(situation.NearestEnemy, unit))
            {
                float meleeRange = GetMeleeRange(unit);

                float meleeExtraMP = situation.MPBuffExpectedRecovery > 0 ? situation.MPBuffExpectedRecovery : 0f;
                bestPosition = MovementAPI.FindMeleeAttackPositionSync(
                    unit,
                    situation.NearestEnemy,
                    meleeRange,
                    meleeExtraMP,
                    role,
                    null,  // meleeAoEAbility
                    situation.Enemies,
                    situation.LastMoveOrigin
                );

                if (bestPosition != null && bestPosition.HittableEnemyCount == 0)
                {
                    bestPosition.HittableEnemyCount = 1;
                }

                if (Main.IsDebugEnabled)
                    Log.Planning.Debug($"[TacticalEval] Melee MoveToAttack: " +
                        $"target={situation.NearestEnemy.CharacterName}, meleeRange={meleeRange:F1}, " +
                        $"result={(bestPosition != null ? $"pos=({bestPosition.Position.x:F1},{bestPosition.Position.z:F1})" : "null")}");
            }
            else
            {
                float weaponRange = situation.BlendedAttackRange > 0
                    ? situation.BlendedAttackRange
                    : situation.WeaponRange.EffectiveRange;
                if (weaponRange <= 0f) weaponRange = Settings.SC.FallbackWeaponRange;

                if (situation.WeaponRotationAvailable && situation.HasWeaponSwitchBonus && situation.WeaponSetData != null
                    && !situation.HasAttackedThisTurn)
                {
                    int currentIdx = situation.CurrentWeaponSetIndex;
                    int altIdx = currentIdx == 0 ? 1 : 0;
                    if (altIdx < situation.WeaponSetData.Length && currentIdx < situation.WeaponSetData.Length)
                    {
                        var currentSet = situation.WeaponSetData[currentIdx];
                        var altSet = situation.WeaponSetData[altIdx];
                        float altRange = altSet.PrimaryWeaponRange;

                        bool bothRanged = currentSet.HasRangedWeapon && altSet.HasRangedWeapon;
                        bool bothMelee = currentSet.HasMeleeWeapon && altSet.HasMeleeWeapon;
                        if ((bothRanged || bothMelee) && altRange > 0 && altRange < weaponRange)
                        {
                            if (Main.IsDebugEnabled) Log.Planning.Debug($"[TacticalEval] MoveToAttack range: {weaponRange:F1} → {altRange:F0} (same-type rotation: shorter weapon)");
                            weaponRange = altRange;
                        }
                    }
                }

                float rangedExtraMP = situation.MPBuffExpectedRecovery > 0 ? situation.MPBuffExpectedRecovery : 0f;
                bestPosition = MovementAPI.FindRangedAttackPositionSync(
                    unit,
                    situation.Enemies,
                    weaponRange,
                    situation.MinSafeDistance,
                    rangedExtraMP,
                    role,
                    situation.LastMoveOrigin,
                    situation
                );
            }

            if (bestPosition == null || bestPosition.HittableEnemyCount == 0)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "No hittable position found";
                return option;
            }

            // "Moving" to the tile the unit is on gains nothing over attacking from it
            if (CombatAPI.MetersToTiles(UnityEngine.Vector3.Distance(bestPosition.Position, unit.Position)) < 0.5f)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "Already on the best tile";
                return option;
            }

            option.DestinationNode = bestPosition.Node;
            option.DestinationPosition = bestPosition.Position;
            option.HittableEnemyCount = bestPosition.HittableEnemyCount;
            option.IsViable = true;

            float hittableScore = bestPosition.HittableEnemyCount * W_HITTABLE;
            float improvementBonus = (bestPosition.HittableEnemyCount - currentHittable) * W_HITTABLE_IMPROVEMENT;
            float positionQuality = bestPosition.TotalScore * 0.8f;
            float moveCost = -W_MOVE_COST;

            if (bestPosition.HittableEnemyCount < currentHittable)
            {
                improvementBonus = -10f;
            }
            else if (bestPosition.HittableEnemyCount == currentHittable)
            {
                improvementBonus = 0f;
            }

            // Once the unit has moved this turn (a retreat, an evacuation), moving again when the current tile already
            // has a good shot at the chosen target, and the new tile reaches no more enemies, only undoes that move:
            // Idira retreating before Psychic Shriek, then stepping back in.
            bool goodShotHere = HasGoodShotAtBestTarget(situation);
            if (situation.HasMovedThisTurn && goodShotHere && bestPosition.HittableEnemyCount <= currentHittable)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = $"already moved this turn; good shot at {situation.BestTarget?.CharacterName} from here";
                return option;
            }

            option.Score = hittableScore + W_ATTACK_BASE + improvementBonus + positionQuality + moveCost;

            // As many enemies from a new tile, with a good shot at the chosen target already: the new tile must be
            // clearly better, or the unit shuffles a tile or two every turn between near-equal spots.
            if (goodShotHere && bestPosition.HittableEnemyCount == currentHittable)
                option.Score -= W_STAY_MARGIN;

            if (situation.IsInEnemyOverwatchZone && situation.EnemyOverwatchCount > 0)
            {
                float owPenalty = situation.EnemyOverwatchCount * SC.OverwatchMovePenalty;
                option.Score -= owPenalty;
                if (Main.IsDebugEnabled)
                    Log.Planning.Debug($"[TacticalEval] MoveToAttack: -{owPenalty:F0} overwatch ({situation.EnemyOverwatchCount} overwatchers)");
            }

            option.Reason = $"dest={bestPosition.HittableEnemyCount}, current={currentHittable}, posScore={bestPosition.TotalScore:F0}";
            return option;
        }

        #endregion

        /// <summary>
        /// The chosen target is hittable from the current tile with at least GOOD_SHOT_HIT_CHANCE. Powers with no
        /// weapon (psychic) never roll to hit, so reaching the target is enough for them.
        /// </summary>
        private static bool HasGoodShotAtBestTarget(Situation situation)
        {
            var target = situation.BestTarget;
            if (target == null || situation.HittableEnemies == null || !situation.HittableEnemies.Contains(target))
                return false;

            var attack = situation.PrimaryAttack;
            if (attack == null || attack.Weapon == null) return true;

            var hitInfo = CombatCache.GetHitChance(attack, situation.Unit, target);
            return hitInfo == null || hitInfo.HitChance >= GOOD_SHOT_HIT_CHANCE;
        }

        #region Option C: AttackThenRetreat

        private static TacticalOption EvaluateAttackThenRetreat(
            Situation situation, int currentHittable, bool needsRetreat)
        {
            var option = new TacticalOption
            {
                Strategy = TacticalStrategy.AttackThenRetreat,
                HittableEnemyCount = currentHittable
            };

            if (currentHittable == 0)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "No hittable from current";
                return option;
            }

            bool wantsPostAttackMove = needsRetreat ||
                (situation.PrefersRanged && situation.IsInDanger);

            if (!wantsPostAttackMove)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "No retreat need";
                return option;
            }

            bool hasPostActionMPRecovery = false;
            float mpRecoveryBonus = 0f;
            if (situation.AvailableBuffs != null)
            {
                for (int i = 0; i < situation.AvailableBuffs.Count; i++)
                {
                    var buff = situation.AvailableBuffs[i];
                    if (AbilityDatabase.GetTiming(buff) == AbilityTiming.PostFirstAction &&
                        AbilityDatabase.GetExpectedMPRecovery(buff) > 0)
                    {
                        hasPostActionMPRecovery = true;
                        mpRecoveryBonus = 30f;
                        break;
                    }
                }
            }

            if (!situation.CanMove && situation.CurrentMP <= 0 && !hasPostActionMPRecovery)
            {
                option.IsViable = false;
                option.Score = -1000f;
                option.Reason = "Cannot move after attack (no MP recovery)";
                return option;
            }

            option.IsViable = true;

            float attackScore = currentHittable * W_HITTABLE + W_ATTACK_BASE;

            option.Score = attackScore + mpRecoveryBonus;

            if (situation.IsInEnemyOverwatchZone && situation.EnemyOverwatchCount > 0)
            {
                float owPenalty = situation.EnemyOverwatchCount * SC.OverwatchMovePenalty;
                option.Score -= owPenalty;
                if (Main.IsDebugEnabled)
                    Log.Planning.Debug($"[TacticalEval] AttackThenRetreat: -{owPenalty:F0} overwatch ({situation.EnemyOverwatchCount} overwatchers)");
            }

            option.Reason = $"hittable={currentHittable}, mpRecov={hasPostActionMPRecovery}";
            return option;
        }

        #endregion

        #region Option D: MoveOnly

        private static TacticalOption EvaluateMoveOnly(Situation situation)
        {
            var option = new TacticalOption
            {
                Strategy = TacticalStrategy.MoveOnly,
                HittableEnemyCount = 0
            };

            if ((!situation.CanMove && situation.CurrentMP <= 0) || !situation.HasLivingEnemies)
            {
                option.IsViable = false;
                option.Score = -2000f;
                option.Reason = "Cannot move or no enemies";
                return option;
            }

            option.IsViable = true;

            float distanceFactor = Mathf.Clamp01(situation.NearestEnemyDistance / 30f) * 10f;
            option.Score = -50f + distanceFactor;
            option.Reason = "Positioning only";
            return option;
        }

        #endregion

        #region Helpers


        private static float GetMeleeRange(BaseUnitEntity unit)
        {
            try
            {
                var primaryHand = unit.Body?.PrimaryHand;
                if (primaryHand?.HasWeapon == true && primaryHand.Weapon.Blueprint.IsMelee)
                {
                    int attackRange = primaryHand.Weapon.AttackRange;
                    if (attackRange > 0 && attackRange < 100)
                        return attackRange;
                }
            }
            catch { }
            return 2f;
        }

        private static float EvaluateCoverQualityAtPosition(Situation situation)
        {
            var unit = situation.Unit;
            var enemies = situation.Enemies;
            if (enemies == null || enemies.Count == 0) return 0f;

            var unitNode = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
            if (unitNode == null) return 0f;

            float maxCoverScore = 0f;
            float totalCoverScore = 0f;
            int validCount = 0;

            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                var enemyNode = enemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                if (enemyNode == null) continue;

                try
                {
                    var los = LosCalculations.GetWarhammerLos(enemyNode, enemy.SizeRect, unitNode, unit.SizeRect);
                    float coverVal;
                    switch (los.CoverType)
                    {
                        case LosCalculations.CoverType.Invisible:
                            coverVal = 40f;
                            break;
                        case LosCalculations.CoverType.Full:
                            coverVal = 30f;
                            break;
                        case LosCalculations.CoverType.Half:
                            coverVal = 15f;
                            break;
                        default: // None
                            coverVal = 0f;
                            break;
                    }

                    if (coverVal > maxCoverScore) maxCoverScore = coverVal;
                    totalCoverScore += coverVal;
                    validCount++;
                }
                catch { }
            }

            if (validCount == 0) return 0f;

            float avgCover = totalCoverScore / validCount;
            float weightedCover = maxCoverScore * 0.6f + avgCover * 0.4f;

            return weightedCover - 15f;
        }

        #endregion
    }
}
