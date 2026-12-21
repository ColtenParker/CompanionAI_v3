using System;
using System.Collections.Generic;
using Kingmaker.AI;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Parts;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class MovementAPI
    {
        #region Threat Detection

        public static float CalculateThreatScore(BaseUnitEntity unit, CustomGridNodeBase node)
        {
            if (unit == null || node == null) return 0f;

            float threatScore = 0f;

            try
            {
                var threats = AiBrainHelper.TryFindThreats(unit, node);
                if (threats == null) return 0f;

                if (threats.aooUnits != null && threats.aooUnits.Count > 0)
                {
                    threatScore += threats.aooUnits.Count * 20f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.aooUnits.Count} AoO threats");
                }

                try
                {
                    int overwatchCount = 0;
                    foreach (var enemyInfo in unit.CombatGroup.Memory.Enemies)
                    {
                        var ow = enemyInfo.Unit?.GetOptional<PartOverwatch>();
                        if (ow != null && ow.Zone != null && !ow.Zone.IsEnded)
                        {
                            foreach (var owNode in ow.OverwatchArea)
                            {
                                if (owNode == node) { overwatchCount++; break; }
                            }
                        }
                    }
                    if (overwatchCount > 0)
                    {
                        threatScore += overwatchCount * 25f;
                        if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {overwatchCount} Overwatch threats (direct check)");
                    }
                }
                catch { }

                if (threats.aes != null && threats.aes.Count > 0)
                {
                    threatScore += threats.aes.Count * 30f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.aes.Count} AoE threats");
                }

                if (threats.dmgOnMoveAes != null && threats.dmgOnMoveAes.Count > 0)
                {
                    threatScore += threats.dmgOnMoveAes.Count * 50f;
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] Node has {threats.dmgOnMoveAes.Count} damage-on-move AoE");
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] CalculateThreatScore error");
            }

            return threatScore;
        }

        /// <summary>
        ///
        /// </summary>
        public static float EvaluatePathRisk(
            BaseUnitEntity unit,
            Vector3 startPos,
            CustomGridNodeBase endNode,
            WarhammerPathPlayerCell pathCell)
        {
            var aiCell = new WarhammerPathAiCell(
                pathCell.Position,
                pathCell.DiagonalsCount,
                pathCell.Length,
                pathCell.Node,
                pathCell.ParentNode,
                pathCell.IsCanStand,
                0, 0, 0
            );
            return EvaluatePathRiskAi(unit, startPos, endNode, aiCell);
        }

        /// <summary>
        ///
        /// </summary>
        public static float EvaluatePathRiskAi(
            BaseUnitEntity unit,
            Vector3 startPos,
            CustomGridNodeBase endNode,
            WarhammerPathAiCell pathCell)
        {
            if (unit == null || endNode == null || pathCell.Node == null)
                return 0f;

            float totalRisk = 0f;

            try
            {
                float pathProvokedAttacks = pathCell.ProvokedAttacks;
                float pathEnteredAoE = pathCell.EnteredAoE;
                float pathDamagingAoESteps = pathCell.StepsInsideDamagingAoE;

                totalRisk += pathProvokedAttacks * 20f;
                totalRisk += pathEnteredAoE * 15f;
                totalRisk += pathDamagingAoESteps * 10f;

                if (totalRisk > 0)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[MovementAPI] PathRiskAi: AoO={pathProvokedAttacks}, AoE={pathEnteredAoE}, DmgAoE={pathDamagingAoESteps} -> Risk={totalRisk:F1}");
                }

            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] EvaluatePathRiskAi error");
                return 0f;
            }

            return totalRisk;
        }

        public static float EvaluatePathRiskSimple(
            BaseUnitEntity unit,
            Vector3 startPos,
            Vector3 endPos)
        {
            return 0f;
        }

        /// <summary>
        ///
        /// </summary>
        public static float CalculateHitChanceBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            float weaponRange,
            bool isScatter = false,
            bool isMelee = false,
            BaseUnitEntity attacker = null,
            AbilityData primaryAttack = null)
        {
            if (isScatter || isMelee)
                return 0f;

            if (enemies == null || enemies.Count == 0 || weaponRange <= 0)
                return 0f;

            try
            {
                if (attacker != null && primaryAttack != null)
                {
                    return CalculateActualHitChanceBonus(position, enemies, attacker, primaryAttack);
                }

                return CalculateDistanceBandBonus(position, enemies, weaponRange);
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[MovementAPI] CalculateHitChanceBonus error");
                return 0f;
            }
        }

        private static float CalculateActualHitChanceBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            BaseUnitEntity attacker,
            AbilityData primaryAttack)
        {
            float closestDist = float.MaxValue;
            float secondDist = float.MaxValue;
            BaseUnitEntity closest = null;
            BaseUnitEntity secondClosest = null;

            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                float dist = Vector3.Distance(position, enemy.Position);
                if (dist < closestDist)
                {
                    secondDist = closestDist;
                    secondClosest = closest;
                    closestDist = dist;
                    closest = enemy;
                }
                else if (dist < secondDist)
                {
                    secondDist = dist;
                    secondClosest = enemy;
                }
            }

            if (closest == null) return 0f;

            float bestBonus = HitChanceToBonus(CombatAPI.GetHitChanceFromPosition(primaryAttack, attacker, position, closest));

            if (secondClosest != null)
            {
                float secondBonus = HitChanceToBonus(CombatAPI.GetHitChanceFromPosition(primaryAttack, attacker, position, secondClosest));
                if (secondBonus > bestBonus) bestBonus = secondBonus;
            }

            return bestBonus;
        }

        /// <summary>
        ///
        ///   RuleCalculateHitChances — hitChance ≈ (BS + 30) × DistanceFactor - Recoil + modifiers
        ///
        ///
        /// </summary>
        private static float HitChanceToBonus(CombatAPI.HitChanceInfo hitInfo)
        {
            if (hitInfo == null) return 0f;
            return (hitInfo.DistanceFactor - 0.5f) * 40f;
        }

        private static float CalculateDistanceBandBonus(
            Vector3 position,
            List<BaseUnitEntity> enemies,
            float weaponRange)
        {
            float bestBonus = -10f;
            float optimalRange = weaponRange * 0.5f;

            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                float distTiles = CombatAPI.MetersToTiles(Vector3.Distance(position, enemy.Position));

                float bonus;
                if (distTiles <= optimalRange)
                {
                    bonus = 15f;
                }
                else if (distTiles <= weaponRange)
                {
                    float excess = (distTiles - optimalRange) / Math.Max(weaponRange - optimalRange, 1f);
                    bonus = 15f - (excess * excess) * 20f;  // 50%→15, 75%→10, 100%→-5
                }
                else
                {
                    bonus = -10f;
                }

                if (bonus > bestBonus)
                    bestBonus = bonus;
            }

            return bestBonus;
        }

        #endregion
    }
}
