using System;
using System.Collections.Generic;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;
using Kingmaker;
using Kingmaker.Blueprints.Classes.Experience;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.View.Covers;
using UnityEngine;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Position Scoring

        public class PositionScore
        {
            public CustomGridNodeBase Node { get; set; }
            public Vector3 Position => Node?.Vector3Position ?? Vector3.zero;

            public float CoverScore { get; set; }
            public float DistanceScore { get; set; }
            public float ThreatScore { get; set; }
            public float AttackScore { get; set; }
            public float APCost { get; set; }


            public float SharedTargetBonus { get; set; }

            public float TacticalAdjustment { get; set; }

            public float PathRiskScore { get; set; }

            public float HitChanceBonus { get; set; }

            public int HittableEnemyCount { get; set; }

            public float MeleeAoESplashBonus { get; set; }

            public float AoeHitCountBonus { get; set; }

            public float AllyClusterPenalty { get; set; }

            public float FlankingScore { get; set; }

            public float OscillationPenalty { get; set; }

            public float ExposureScore { get; set; }

            public float EnemyTurnThreatSum { get; set; }

            /// <summary>
            /// Penalty for a non-Tank standing closer to a dangerous melee enemy than every other party member
            /// (FRONTLINE_EXPOSURE_PENALTY per such enemy), so the boss reaches the Tank first.
            /// </summary>
            public float FrontlineExposurePenalty { get; set; }

            public float StayingAwayScore { get; set; }

            /// <summary>
            /// Phase 4: StayingAwayScore × goal-based weight.
            /// </summary>
            public float StayingAwayBonus { get; set; }

            public float HideFullComplete { get; set; }
            public float HideAnyComplete { get; set; }
            public float HideAnyRatio { get; set; }
            public float HideFullRatio { get; set; }
            public float HideValue { get; set; }

            public float HideScore =>
                HideFullComplete * 50f +
                HideAnyComplete * 20f +
                HideFullRatio * 15f +
                HideAnyRatio * 15f +
                HideValue * 10f;

            public void ApplyHideComponents(TileScorerPort.HideScoreComponents c)
            {
                HideFullComplete = c.FullCoverComplete;
                HideAnyComplete  = c.AnyCoverComplete;
                HideAnyRatio     = c.AnyCoverRatio;
                HideFullRatio    = c.FullCoverRatio;
                HideValue        = c.HideValue;
            }

            public float TotalScore => CoverScore + DistanceScore - ThreatScore + AttackScore
                                       + SharedTargetBonus + TacticalAdjustment
                                       - PathRiskScore + HitChanceBonus + MeleeAoESplashBonus
                                       - AllyClusterPenalty + FlankingScore
                                       - OscillationPenalty
                                       - ExposureScore
                                       + HideScore  // Phase 1a
                                       - (EnemyTurnThreatSum * 8f)  // Phase 2
                                       - FrontlineExposurePenalty
                                       + StayingAwayBonus  // Phase 4
                                       + AoeHitCountBonus
                                       + PriorityTargetBonus  // Path C
                                       + LowHPTargetBonus     // Path C
                                       + BodyGuardBonus       // Path C
                                       + AllyProtectionBonus; // Phase 4-full

            public bool CanStand { get; set; }
            public bool HasLosToEnemy { get; set; }
            public int ProvokedAttacks { get; set; }
            public LosCalculations.CoverType BestCover { get; set; }

            public Kingmaker.UnitLogic.Abilities.AbilityData BestAoeAbility { get; set; }
            public int BestAoeSplash { get; set; }
            public int AoeUnsafeBlockedCount { get; set; }

            public float PriorityTargetBonus { get; set; }

            public float LowHPTargetBonus { get; set; }

            public float BodyGuardBonus { get; set; }

            public float AllyProtectionBonus { get; set; }

            public override string ToString() =>
                $"Pos({Position.x:F1},{Position.z:F1}) Score={TotalScore:F1}" +
                (SharedTargetBonus > 0 ? $" [ST:{SharedTargetBonus:F1}]" : "") +
                (TacticalAdjustment != 0 ? $" [Tac:{TacticalAdjustment:F1}]" : "") +
                (PathRiskScore > 0 ? $" [Path:{PathRiskScore:F1}]" : "") +
                (HitChanceBonus != 0 ? $" [Hit:{HitChanceBonus:F1}]" : "") +
                (MeleeAoESplashBonus > 0 ? $" [Splash:{MeleeAoESplashBonus:F1}]" : "") +
                (AoeHitCountBonus > 0 ? $" [AoeCov:+{AoeHitCountBonus:F1}]" : "") +
                (PriorityTargetBonus > 0 ? $" [Prio:+{PriorityTargetBonus:F1}]" : "") +
                (LowHPTargetBonus > 0 ? $" [LowHP:+{LowHPTargetBonus:F1}]" : "") +
                (BodyGuardBonus > 0 ? $" [BG:+{BodyGuardBonus:F1}]" : "") +
                (AllyProtectionBonus > 0 ? $" [Protect:+{AllyProtectionBonus:F1}]" : "") +
                (AllyClusterPenalty > 0 ? $" [AllyCluster:-{AllyClusterPenalty:F1}]" : "") +
                (FlankingScore > 0 ? $" [Flank:+{FlankingScore:F1}]" : "") +
                (ExposureScore > 0 ? $" [Expo:-{ExposureScore:F1}]" : "") +
                (HideScore > 0 ? $" [Hide:+{HideScore:F1}]" : "") +
                (EnemyTurnThreatSum > 0 ? $" [TurnThreat:-{EnemyTurnThreatSum:F1}]" : "") +
                (FrontlineExposurePenalty > 0 ? $" [Frontline:-{FrontlineExposurePenalty:F1}]" : "") +
                (StayingAwayBonus > 0 ? $" [StayAway:+{StayingAwayBonus:F1}]" : "");

            public PositionScore Clone() => (PositionScore)MemberwiseClone();
        }

        public enum MovementGoal
        {
            FindCover,
            MaintainDistance,
            ApproachEnemy,
            AttackPosition,
            Retreat,
            RangedAttackPosition
        }

        /// <summary>Penalty per dangerous melee enemy that would reach this non-Tank first, ahead of every other party member.</summary>
        public const float FRONTLINE_EXPOSURE_PENALTY = 30f;

        /// <summary>
        /// Per evaluation pass: the dangerous melee enemies and, for each, the distance (tiles) of the party member
        /// nearest to it. Built once per pass so scoring a tile is only a distance and a threat lookup.
        /// Per-pass instance rather than a static list: incremental passes of different units interleave across frames.
        /// </summary>
        public sealed class FrontlineExposureContext
        {
            /// <summary>Nothing to penalize: Tank, no dangerous melee enemy, or nobody else in the party.</summary>
            public static readonly FrontlineExposureContext None = new FrontlineExposureContext();

            public readonly List<BaseUnitEntity> Bosses = new List<BaseUnitEntity>();
            public readonly List<float> PartyNearestTiles = new List<float>();
        }

        public static FrontlineExposureContext BuildFrontlineExposure(BaseUnitEntity unit, List<BaseUnitEntity> enemies)
        {
            if (unit == null || enemies == null) return FrontlineExposureContext.None;
            try
            {
                var context = new FrontlineExposureContext();
                foreach (var enemy in enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    var difficulty = CombatAPI.GetDifficultyType(enemy);
                    if (difficulty != UnitDifficultyType.MiniBoss && difficulty != UnitDifficultyType.Boss
                        && difficulty != UnitDifficultyType.ChapterBoss) continue;
                    if (!CombatAPI.GetWeaponRangeProfile(enemy).IsMelee) continue;
                    context.Bosses.Add(enemy);
                }
                if (context.Bosses.Count == 0) return FrontlineExposureContext.None;

                // The role lookup can run the role detector, so it comes after the cheap checks above.
                if (CompanionAI_v3.Analysis.RoleTuning.GetEffectiveRole(unit) == AIRole.Tank) return FrontlineExposureContext.None;

                var party = new List<BaseUnitEntity>();
                foreach (var ally in CombatAPI.GetAllies(unit))
                {
                    if (ally == null || ally.LifeState.IsDead || !ally.IsConscious || FamiliarAPI.IsFamiliar(ally)) continue;
                    party.Add(ally);
                }
                if (party.Count == 0) return FrontlineExposureContext.None;

                foreach (var boss in context.Bosses)
                {
                    float nearest = float.MaxValue;
                    foreach (var member in party)
                    {
                        float d = CombatAPI.GetDistanceInTiles(member.Position, boss);
                        if (d < nearest) nearest = d;
                    }
                    context.PartyNearestTiles.Add(nearest);
                }
                return context;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[MovementAPI] BuildFrontlineExposure failed for {unit.CharacterName}");
                return FrontlineExposureContext.None;
            }
        }

        /// <summary>
        /// FRONTLINE_EXPOSURE_PENALTY per dangerous melee enemy that can reach the position next turn while the
        /// position is closer to it than every other party member. Allocation-free.
        /// </summary>
        public static float GetFrontlineExposurePenalty(FrontlineExposureContext context, Vector3 position)
        {
            if (context == null || context.Bosses.Count == 0) return 0f;

            float penalty = 0f;
            for (int i = 0; i < context.Bosses.Count; i++)
            {
                var boss = context.Bosses[i];
                if (CombatAPI.GetDistanceInTiles(position, boss) >= context.PartyNearestTiles[i]) continue;
                if (CombatAPI.GetEnemyTurnThreatScore(boss, position) < 0.5f) continue;
                penalty += FRONTLINE_EXPOSURE_PENALTY;
            }
            return penalty;
        }

        public static float GetAllyClusterPenalty(Vector3 position, BaseUnitEntity self)
        {
            return CalculateAllyClusterPenalty(position, self);
        }

        /// <summary>
        ///
        ///
        /// </summary>
        private static float CalculateAllyClusterPenalty(Vector3 position, BaseUnitEntity self)
        {
            const float NEAR_RADIUS_TILES = 1.0f;
            const float WIDE_RADIUS_ALLY = 2.5f;
            const float WIDE_RADIUS_RESERVED = 2.0f;

            const float NEAR_WEIGHT_ALLY = 60f;
            const float WIDE_WEIGHT_ALLY = 8f;
            const float NEAR_WEIGHT_RESERVED = 80f;
            const float WIDE_WEIGHT_RESERVED = 10f;

            float penalty = 0f;
            try
            {
                var allUnits = Game.Instance?.TurnController?.AllUnits;
                if (allUnits != null)
                {
                    foreach (var entity in allUnits)
                    {
                        var ally = entity as BaseUnitEntity;
                        if (ally == null || ally == self) continue;
                        if (!ally.IsPlayerFaction || ally.LifeState.IsDead) continue;

                        float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(position, ally.Position));
                        if (distTiles < NEAR_RADIUS_TILES)
                        {
                            penalty += (NEAR_RADIUS_TILES - distTiles) * NEAR_WEIGHT_ALLY;
                        }
                        else if (distTiles < WIDE_RADIUS_ALLY)
                        {
                            penalty += (WIDE_RADIUS_ALLY - distTiles) * WIDE_WEIGHT_ALLY;
                        }
                    }
                }

                var reservedPositions = Core.TeamBlackboard.Instance?.GetReservedMovePositions();
                if (reservedPositions != null)
                {
                    for (int i = 0; i < reservedPositions.Count; i++)
                    {
                        float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(position, reservedPositions[i]));
                        if (distTiles < NEAR_RADIUS_TILES)
                        {
                            penalty += (NEAR_RADIUS_TILES - distTiles) * NEAR_WEIGHT_RESERVED;
                        }
                        else if (distTiles < WIDE_RADIUS_RESERVED)
                        {
                            penalty += (WIDE_RADIUS_RESERVED - distTiles) * WIDE_WEIGHT_RESERVED;
                        }
                    }
                }
            }
            catch (Exception) { }

            return penalty;
        }

        #endregion
    }
}
