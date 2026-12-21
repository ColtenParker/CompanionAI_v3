using System;
using Kingmaker.Blueprints;                      // GetComponent<T> extension on BlueprintAbility
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using Pathfinding;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Unit Conversion - (v3.5.98)

        public const float GridCellSize = 1.35f;

        public static float MetersToTiles(float meters) => meters / GridCellSize;

        public static float TilesToMeters(float tiles) => tiles * GridCellSize;

        public static float GetDistanceInTiles(BaseUnitEntity a, BaseUnitEntity b)
        {
            if (a == null || b == null) return float.MaxValue;
            try
            {
                return (float)a.DistanceToInCells(b);
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetDistanceInTiles(unit,unit) failed: {ex.Message}");
                return float.MaxValue;
            }
        }

        public static float GetDistanceInTiles(Vector3 position, BaseUnitEntity unit)
        {
            if (unit == null) return float.MaxValue;
            try
            {
                return (float)WarhammerGeometryUtils.DistanceToInCells(
                    position, new IntRect(0, 0, 0, 0),
                    unit.Position, unit.SizeRect);
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetDistanceInTiles(pos,unit) failed: {ex.Message}");
                return float.MaxValue;
            }
        }

        public static float GetDistanceInTiles(Vector3 a, Vector3 b)
        {
            float meters = Vector3.Distance(a, b);
            return meters / GridCellSize;
        }

        public static int GetAbilityRangeInTiles(AbilityData ability)
        {
            if (ability == null) return 0;
            try
            {
                return ability.RangeCells;
            }
            catch
            {
                return 15;
            }
        }

        /// <summary>
        ///
        /// </summary>
        public static int GetMultiTargetPoint1RangeInTiles(AbilityData rootAbility)
        {
            if (rootAbility == null) return 30;

            try
            {
                var multiTarget = rootAbility.Blueprint?.GetComponent<Kingmaker.UnitLogic.Abilities.Components.Base.IAbilityMultiTarget>();
                if (multiTarget == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint1Range: No IAbilityMultiTarget component");
                    return rootAbility.RangeCells;
                }

                AbilityData point1Ability;
                if (!multiTarget.TryGetNextTargetAbility(rootAbility, 0, out point1Ability))
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint1Range: TryGetNextTarget failed for index 0");
                    return 30;
                }

                if (point1Ability == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint1Range: Point1 ability is null");
                    return 30;
                }

                int point1Range = point1Ability.RangeCells;

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint1Range: Point1 ability={point1Ability.Blueprint?.name}, Range={point1Range} tiles");
                return point1Range;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetMultiTargetPoint1Range error: {ex.Message}");
                return 30;
            }
        }

        /// <summary>
        ///
        ///
        /// </summary>
        public static int GetMultiTargetPoint2RangeInTiles(AbilityData rootAbility)
        {
            if (rootAbility == null) return 15;

            try
            {
                var multiTarget = rootAbility.Blueprint?.GetComponent<Kingmaker.UnitLogic.Abilities.Components.Base.IAbilityMultiTarget>();
                if (multiTarget == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint2Range: No IAbilityMultiTarget component");
                    return 15;
                }

                // v3.117.63: TryGetNextTargetAbilityAndCaster → TryGetNextTargetAbility (out AbilityData).
                AbilityData point2Ability;
                if (!multiTarget.TryGetNextTargetAbility(rootAbility, 1, out point2Ability))
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint2Range: TryGetNextTarget failed for index 1");
                    return 15;
                }

                if (point2Ability == null)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint2Range: Point2 ability is null");
                    return 15;
                }

                int point2Range = point2Ability.RangeCells;

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetMultiTargetPoint2Range: Point2 ability={point2Ability.Blueprint?.name}, " +
                    $"Caster={(point2Ability.Caster as BaseUnitEntity)?.CharacterName ?? "unknown"}, Range={point2Range} tiles");
                return point2Range;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetMultiTargetPoint2Range error: {ex.Message}");
                return 15;
            }
        }

        #endregion
    }
}
