using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using UnityEngine;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using Kingmaker.View.Covers;

namespace CompanionAI_v3.Planning.Planners
{
    /// <summary>
    /// End-of-turn cover for ranged characters. Runs once a turn's actions are done (see TurnOrchestrator),
    /// from where the character actually stands, with the movement it has left. A character moves only when its
    /// current spot is threatened (an enemy can move and attack it next turn) and a reachable spot is clearly
    /// better for the coming enemy turn and its own next turn:
    ///  - cover from the enemies (does not stop melee, so melee enemies that can reach the spot weigh more),
    ///  - few enemies able to attack it next turn,
    ///  - enemies it can still shoot next turn without moving (in weapon range with line of sight),
    ///  - within weapon range of the nearest enemy, or no farther than it already is (a hard limit).
    /// Distance moved only breaks ties between otherwise equal spots.
    /// </summary>
    public static class EndTurnCoverPlanner
    {
        /// <summary>Points a spot must beat the current one by: one more ranged enemy unable to attack (8) plus a little cover, or a real cover gain.</summary>
        private const float MinImprovement = 10f;

        /// <summary>Per ranged enemy that can move and attack the spot next turn; same weight as position scoring (TotalScore).</summary>
        private const float RangedThreatWeight = 8f;

        /// <summary>Per melee enemy that can reach the spot next turn: cover does nothing against it.</summary>
        private const float MeleeThreatWeight = 20f;

        /// <summary>Per enemy the character can shoot next turn from the spot without moving, up to ShootableCap.</summary>
        private const float ShootableWeight = 6f;
        private const int ShootableCap = 3;

        /// <summary>Per tile moved: a tie-breaker only.</summary>
        private const float MovePenaltyPerTile = 0.1f;

        /// <summary>Fights with a ranged weapon (the same test the orchestrator uses to request the check).</summary>
        public static bool IsRangedUnit(BaseUnitEntity unit)
        {
            return unit != null && !CombatAPI.GetWeaponRangeProfile(unit).IsMelee;
        }

        public static PlannedAction PlanCoverMove(Situation situation)
        {
            if (situation?.Unit == null) return null;
            var unit = situation.Unit;
            string skip = !IsRangedUnit(unit) ? "melee weapon"
                : situation.IsExtraTurn ? "extra turn"
                : situation.CurrentMP <= 0f ? "no movement left"
                : !situation.HasLivingEnemies ? "no enemies" : null;
            if (skip != null)
            {
                Log.Planning.Info($"[EndTurnCover] {unit.CharacterName}: skipped ({skip})");
                return null;
            }

            var enemies = LivingEnemies(situation.Enemies);
            if (enemies.Count == 0) return null;

            var currentNode = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
            if (currentNode == null) return null;

            var enemyIsMelee = new bool[enemies.Count];
            for (int i = 0; i < enemies.Count; i++)
                enemyIsMelee[i] = CombatAPI.GetWeaponRangeProfile(enemies[i]).IsMelee;
            float weaponRange = situation.WeaponRange.EffectiveRange;
            var frontline = MovementAPI.BuildFrontlineExposure(unit, enemies);

            int currentThreats = CountTurnThreats(enemies, unit.Position, enemyIsMelee, out int currentMelee);
            if (currentThreats == 0)
            {
                Log.Planning.Info($"[EndTurnCover] {unit.CharacterName}: no enemy can attack this spot next turn - staying");
                return null;
            }

            float currentNearest = NearestEnemyTiles(enemies, unit.Position);
            float currentScore = Score(unit, currentNode, enemies, currentThreats, currentMelee, weaponRange, 0f, frontline, out int currentShootable);

            // Stay where the character can attack next turn without moving (weapon range), unless it is already
            // farther out, and do not step closer than the safe distance. Allowing weapon range + next turn's
            // movement let fast characters (Cassia, 20 MP) run ~25 tiles out of the fight for cover.
            float maxNearest = Mathf.Max(currentNearest, weaponRange);
            float minNearest = Mathf.Min(currentNearest, situation.MinSafeDistance);

            Vector3? familiarPos = null;
            float maxFamiliarDist = 0f;
            if (situation.HasFamiliar && situation.Familiar != null &&
                (situation.FamiliarType == Kingmaker.Enums.PetType.ServoskullSwarm ||
                 situation.FamiliarType == Kingmaker.Enums.PetType.Raven))
            {
                familiarPos = situation.FamiliarPosition;
                maxFamiliarDist = FamiliarAPI.GetMaxFamiliarAbilityRange(unit);
            }

            var tiles = MovementAPI.FindAllReachableTilesWithThreatsSync(unit);
            if (tiles == null || tiles.Count == 0) return null;

            bool avoidHazardZones = !CombatAPI.IsUnitInHazardZone(unit);
            CustomGridNodeBase bestNode = null;
            float bestScore = currentScore;
            int bestThreats = currentThreats;
            int bestMelee = currentMelee;
            int bestShootable = currentShootable;

            foreach (var kvp in tiles)
            {
                var cell = kvp.Value;
                var node = cell.Node as CustomGridNodeBase;
                if (node == null || node == currentNode || !cell.IsCanStand) continue;
                // A move that provokes attacks or crosses a hazard is not "getting safe"
                if (cell.ProvokedAttacks > 0 || cell.EnteredAoE > 0 || cell.StepsInsideDamagingAoE > 0) continue;
                if (!BattlefieldGrid.Instance.ValidateNode(unit, node)) continue;

                var pos = node.Vector3Position;
                if (avoidHazardZones && CombatAPI.IsPositionInHazardZone(pos, unit)) continue;
                if (familiarPos.HasValue && maxFamiliarDist > 0f
                    && Vector3.Distance(pos, familiarPos.Value) > maxFamiliarDist) continue;

                float nearest = NearestEnemyTiles(enemies, pos);
                if (nearest < minNearest || nearest > maxNearest) continue;

                int threats = CountTurnThreats(enemies, pos, enemyIsMelee, out int melee);
                float moveTiles = CombatAPI.MetersToTiles(Vector3.Distance(unit.Position, pos));
                float score = Score(unit, node, enemies, threats, melee, weaponRange, moveTiles, frontline, out int shootable);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestNode = node;
                    bestThreats = threats;
                    bestMelee = melee;
                    bestShootable = shootable;
                }
            }

            if (bestNode == null || bestScore < currentScore + MinImprovement)
            {
                Log.Planning.Info($"[EndTurnCover] {unit.CharacterName}: threatened by {currentThreats}, no clearly safer spot " +
                    $"(current={currentScore:F1}, best={bestScore:F1}) - staying");
                return null;
            }

            var dest = bestNode.Vector3Position;
            Log.Planning.Info($"[EndTurnCover] {unit.CharacterName}: moving to cover ({dest.x:F1},{dest.z:F1}), " +
                $"threats {currentThreats}->{bestThreats} (melee {currentMelee}->{bestMelee}), " +
                $"shootable next turn {currentShootable}->{bestShootable}, score {currentScore:F1}->{bestScore:F1}");
            TeamBlackboard.Instance?.ReserveMovePosition(dest);
            return PlannedAction.Move(dest, $"End-of-turn cover (threats {currentThreats}->{bestThreats})");
        }

        /// <summary>
        /// Cover from every living enemy (same weights as position scoring), minus enemies able to attack the spot
        /// next turn (melee heavier), plus enemies the character can shoot from it next turn, minus distance moved,
        /// minus the frontline exposure penalty (a non-Tank nearest to a dangerous melee enemy).
        /// </summary>
        private static float Score(BaseUnitEntity unit, CustomGridNodeBase node, List<BaseUnitEntity> enemies,
            int turnThreats, int meleeThreats, float weaponRange, float moveTiles,
            MovementAPI.FrontlineExposureContext frontline, out int shootable)
        {
            var hide = new MovementAPI.PositionScore();
            hide.ApplyHideComponents(TileScorerPort.GetHideScoreComponents(node, unit.SizeRect, enemies));
            shootable = CountShootable(unit, node, enemies, weaponRange);
            int rangedThreats = turnThreats - meleeThreats;
            return hide.HideScore
                - rangedThreats * RangedThreatWeight
                - meleeThreats * MeleeThreatWeight
                + Mathf.Min(shootable, ShootableCap) * ShootableWeight
                - moveTiles * MovePenaltyPerTile
                - MovementAPI.GetFrontlineExposurePenalty(frontline, node.Vector3Position);
        }

        /// <summary>Enemies that can move and attack the position on their next turn (ranged in range, or melee able to reach).</summary>
        private static int CountTurnThreats(List<BaseUnitEntity> enemies, Vector3 pos, bool[] enemyIsMelee, out int melee)
        {
            int count = 0;
            melee = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                // 1.0 = can attack the spot (counting movement when the game's move data is cached);
                // 0.5 = the fallback's "can reach it after moving", which is still an attack next turn.
                if (CombatAPI.GetEnemyTurnThreatScore(enemies[i], pos) < 0.5f) continue;
                count++;
                if (enemyIsMelee[i]) melee++;
            }
            return count;
        }

        /// <summary>Enemies within weapon range of the spot that it has line of sight to (any cover short of invisible).</summary>
        private static int CountShootable(BaseUnitEntity unit, CustomGridNodeBase node, List<BaseUnitEntity> enemies, float weaponRange)
        {
            int count = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (CombatAPI.MetersToTiles(Vector3.Distance(node.Vector3Position, enemy.Position)) > weaponRange) continue;
                if (!(enemy.Position.GetNearestNodeXZ() is CustomGridNodeBase enemyNode)) continue;
                var los = LosCalculations.GetWarhammerLos(enemyNode, enemy.SizeRect, node, unit.SizeRect);
                if (los.CoverType != LosCalculations.CoverType.Invisible) count++;
            }
            return count;
        }

        private static float NearestEnemyTiles(List<BaseUnitEntity> enemies, Vector3 pos)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < enemies.Count; i++)
            {
                float d = CombatAPI.MetersToTiles(Vector3.Distance(pos, enemies[i].Position));
                if (d < nearest) nearest = d;
            }
            return nearest;
        }

        private static List<BaseUnitEntity> LivingEnemies(List<BaseUnitEntity> enemies)
        {
            var result = new List<BaseUnitEntity>();
            if (enemies == null) return result;
            foreach (var e in enemies)
            {
                if (e != null && !e.LifeState.IsDead) result.Add(e);
            }
            return result;
        }
    }
}
