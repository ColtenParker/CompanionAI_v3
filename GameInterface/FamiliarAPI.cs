using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Parts;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static class FamiliarAPI
    {
        #region Familiar Detection

        public static bool HasFamiliar(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                return unit.IsMaster;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] HasFamiliar error");
                return false;
            }
        }

        public static BaseUnitEntity GetFamiliar(BaseUnitEntity unit)
        {
            if (unit == null) return null;

            try
            {
                var petOwner = unit.GetOptional<UnitPartPetOwner>();
                return petOwner?.PetUnit;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] GetFamiliar error");
                return null;
            }
        }

        public static PetType? GetFamiliarType(BaseUnitEntity unit)
        {
            if (unit == null) return null;

            try
            {
                var petOwner = unit.GetOptional<UnitPartPetOwner>();
                if (petOwner == null || petOwner.PetUnit == null)
                    return null;

                return petOwner.PetType;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] GetFamiliarType error");
                return null;
            }
        }

        public static bool IsFamiliar(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                return unit.IsPet;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] IsFamiliar error");
                return false;
            }
        }

        public static BaseUnitEntity GetMaster(BaseUnitEntity familiar)
        {
            if (familiar == null) return null;

            try
            {
                return familiar.Master;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] GetMaster error");
                return null;
            }
        }

        public static Vector3 GetFamiliarPosition(BaseUnitEntity master)
        {
            var familiar = GetFamiliar(master);
            if (familiar == null)
                return master?.Position ?? Vector3.zero;

            return familiar.Position;
        }

        public static bool IsFamiliarConscious(BaseUnitEntity master)
        {
            var familiar = GetFamiliar(master);
            if (familiar == null) return false;

            try
            {
                return familiar.IsConscious;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Radius Calculations (4-Tile Rule)

        public const float FAMILIAR_EFFECT_RADIUS_TILES = 4f;
        public static readonly float FAMILIAR_EFFECT_RADIUS_METERS = 4f * CombatAPI.GridCellSize;

        public static int CountAlliesInRadius(Vector3 position, float radiusTiles, List<BaseUnitEntity> allies)
        {
            if (allies == null) return 0;

            float radiusMeters = radiusTiles * CombatAPI.GridCellSize;
            int count = 0;

            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;
                if (IsFamiliar(ally)) continue;

                float distance = Vector3.Distance(position, ally.Position);
                if (distance <= radiusMeters)
                    count++;
            }

            return count;
        }

        public static int CountEnemiesInRadius(Vector3 position, float radiusTiles, List<BaseUnitEntity> enemies)
        {
            if (enemies == null) return 0;

            float radiusMeters = radiusTiles * CombatAPI.GridCellSize;
            int count = 0;

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;

                float distance = Vector3.Distance(position, enemy.Position);
                if (distance <= radiusMeters)
                    count++;
            }

            return count;
        }

        public static List<BaseUnitEntity> GetAlliesInRadius(Vector3 position, float radiusTiles, List<BaseUnitEntity> allies)
        {
            var result = new List<BaseUnitEntity>();
            if (allies == null) return result;

            float radiusMeters = radiusTiles * CombatAPI.GridCellSize;

            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;
                if (IsFamiliar(ally)) continue;

                float distance = Vector3.Distance(position, ally.Position);
                if (distance <= radiusMeters)
                    result.Add(ally);
            }

            return result;
        }

        public static List<BaseUnitEntity> GetEnemiesInRadius(Vector3 position, float radiusTiles, List<BaseUnitEntity> enemies)
        {
            var result = new List<BaseUnitEntity>();
            if (enemies == null) return result;

            float radiusMeters = radiusTiles * CombatAPI.GridCellSize;

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;

                float distance = Vector3.Distance(position, enemy.Position);
                if (distance <= radiusMeters)
                    result.Add(enemy);
            }

            return result;
        }

        #endregion

        #region Familiar Type Helpers

        public static bool IsBuffSpreadFamiliar(PetType? type)
        {
            return type == PetType.ServoskullSwarm || type == PetType.Raven;
        }

        public static bool IsEnemyControlFamiliar(PetType? type)
        {
            return type == PetType.Mastiff || type == PetType.Eagle;
        }

        public static string GetFamiliarTypeName(PetType? type)
        {
            if (!type.HasValue) return "None";

            return type.Value switch
            {
                PetType.ServoskullSwarm => "Servo-Skull Swarm",
                PetType.Raven => "Psyber-Raven",
                PetType.Mastiff => "Cyber-Mastiff",
                PetType.Eagle => "Cyber-Eagle",
                PetType.Servitor => "Servitor",
                _ => type.Value.ToString()
            };
        }

        #endregion

        #region Overcharge (HeroicAct) Detection

        public static bool IsRavenOverchargeActive(BaseUnitEntity master)
        {
            if (master == null) return false;

            try
            {
                bool hasOvercharge = CombatAPI.HasSpentHeroicAct(master);

                if (hasOvercharge)
                {
                    Log.Engine.Debug($"[FamiliarAPI] {master.CharacterName}: Overcharge (HeroicAct) ACTIVE - attack abilities safe");
                }

                return hasOvercharge;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] IsRavenOverchargeActive error");
                return false;
            }
        }

        public static bool CanRavenUseAttackAbilities(BaseUnitEntity master)
        {
            if (master == null) return false;

            var familiarType = GetFamiliarType(master);
            if (familiarType != PetType.Raven) return false;

            return IsRavenOverchargeActive(master);
        }

        #endregion

        #region Diagnostics

        public static void LogFamiliarStatus(BaseUnitEntity unit)
        {
            if (unit == null) return;

            if (IsFamiliar(unit))
            {
                var master = GetMaster(unit);
                Log.Engine.Debug($"[FamiliarAPI] {unit.CharacterName}: Is Familiar, Master={master?.CharacterName ?? "None"}");
            }
            else if (HasFamiliar(unit))
            {
                var familiar = GetFamiliar(unit);
                var type = GetFamiliarType(unit);
                var conscious = IsFamiliarConscious(unit);
                Log.Engine.Debug($"[FamiliarAPI] {unit.CharacterName}: Has Familiar={GetFamiliarTypeName(type)}, " +
                    $"Conscious={conscious}, Position={familiar?.Position}");
            }
            else
            {
                Log.Engine.Debug($"[FamiliarAPI] {unit.CharacterName}: No Familiar");
            }
        }

        #endregion

        #region Raven Support Ability Range

        private static int _cachedRavenSupportRange = -1;
        private const int DEFAULT_RAVEN_SUPPORT_RANGE = 13;
        private const string RAVEN_SUPPORT_ABILITY_GUID = "1300cf8d118b4910a4f93770ffa1b827";

        public static int GetRavenSupportRange(BaseUnitEntity familiar)
        {
            if (_cachedRavenSupportRange > 0) return _cachedRavenSupportRange;
            if (familiar == null) return DEFAULT_RAVEN_SUPPORT_RANGE;

            try
            {
                var ravenAbilities = familiar.Abilities?.RawFacts;
                if (ravenAbilities != null)
                {
                    foreach (var fact in ravenAbilities)
                    {
                        var guid = fact.Blueprint?.AssetGuid?.ToString();
                        if (guid == RAVEN_SUPPORT_ABILITY_GUID)
                        {
                            int range = CombatAPI.GetAbilityRangeInTiles(fact.Data);
                            if (range > 0 && range < 100)
                            {
                                int safeRange = range - 1;
                                _cachedRavenSupportRange = safeRange;
                                Log.Engine.Info($"[FamiliarAPI] ★ Raven support ability range: {range} tiles → safe {safeRange} tiles ({CombatAPI.TilesToMeters(safeRange):F1}m)");
                                return safeRange;
                            }
                            else
                            {
                                Log.Engine.Debug($"[FamiliarAPI] Raven support ability range unexpected: {range} tiles, using default");
                            }
                        }
                    }
                }

                Log.Engine.Debug($"[FamiliarAPI] Raven support ability not found on familiar, using default {DEFAULT_RAVEN_SUPPORT_RANGE} tiles");
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] GetRavenSupportRange error");
            }

            return DEFAULT_RAVEN_SUPPORT_RANGE;
        }

        public static float GetRavenSupportRangeMeters(BaseUnitEntity familiar)
        {
            return CombatAPI.TilesToMeters(GetRavenSupportRange(familiar));
        }

        public static void ClearRangeCache()
        {
            _cachedRavenSupportRange = -1;
        }

        #endregion

        #region Familiar Ability Range

        public static float GetMaxFamiliarAbilityRange(BaseUnitEntity master)
        {
            const float DEFAULT_RANGE = 15f;
            const float MAX_RANGE_CAP = 20f;
            const int UNLIMITED_THRESHOLD_TILES = 50;

            if (master == null) return DEFAULT_RANGE;

            try
            {
                var familiar = GetFamiliar(master);
                if (familiar == null) return DEFAULT_RANGE;

                var familiarType = GetFamiliarType(master);
                if (familiarType == null) return DEFAULT_RANGE;

                float maxRange = 0f;
                int validAbilityCount = 0;

                var abilities = master.Abilities?.RawFacts;
                if (abilities == null || abilities.Count == 0) return DEFAULT_RANGE;

                foreach (var fact in abilities)
                {
                    var ability = fact?.Data;
                    if (ability?.Blueprint == null) continue;

                    if (!Data.FamiliarAbilities.IsFamiliarAbility(ability) &&
                        !IsPetAbilityByName(ability.Blueprint.name))
                        continue;

                    int rangeTiles = CombatAPI.GetAbilityRangeInTiles(ability);

                    if (rangeTiles >= UNLIMITED_THRESHOLD_TILES || rangeTiles <= 0)
                    {
                        Log.Engine.Debug($"[FamiliarAPI] Skipping unlimited range ability: {ability.Name} ({rangeTiles} tiles)");
                        continue;
                    }

                    float rangeMeters = CombatAPI.TilesToMeters(rangeTiles);

                    if (rangeMeters > maxRange)
                    {
                        maxRange = rangeMeters;
                        validAbilityCount++;
                        Log.Engine.Debug($"[FamiliarAPI] Familiar ability range: {ability.Name} = {rangeMeters:F1}m ({rangeTiles} tiles)");
                    }
                }

                if (validAbilityCount == 0 || maxRange < 5f)
                {
                    Log.Engine.Debug($"[FamiliarAPI] No valid range abilities found, using default {DEFAULT_RANGE}m");
                    return DEFAULT_RANGE;
                }

                if (maxRange > MAX_RANGE_CAP)
                {
                    Log.Engine.Debug($"[FamiliarAPI] Capping range from {maxRange:F1}m to {MAX_RANGE_CAP}m");
                    maxRange = MAX_RANGE_CAP;
                }

                Log.Engine.Debug($"[FamiliarAPI] GetMaxFamiliarAbilityRange: {maxRange:F1}m for {master.CharacterName}");
                return maxRange;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FamiliarAPI] GetMaxFamiliarAbilityRange error");
                return DEFAULT_RANGE;
            }
        }

        private static bool IsPetAbilityByName(string blueprintName)
        {
            if (string.IsNullOrEmpty(blueprintName)) return false;

            return blueprintName.StartsWith("MastiffPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("EaglePet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("RavenPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("ServoskullPet_", StringComparison.OrdinalIgnoreCase) ||
                   blueprintName.StartsWith("Pet_", StringComparison.OrdinalIgnoreCase);
        }

        #endregion
    }
}
