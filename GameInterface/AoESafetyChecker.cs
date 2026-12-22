using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;                              // Game.Instance (Arc chain simulation)
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem;                 // EntityHelper.DistanceToInCells
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.Patterns;
using UnityEngine;
using CompanionAI_v3.Data;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static class AoESafetyChecker
    {
        public class AoEScore
        {
            public Vector3 Position { get; set; }
            public float Score { get; set; }
            public int EnemiesHit { get; set; }
            public int AlliesHit { get; set; }
            public bool IsSafe { get; set; }
            public List<BaseUnitEntity> AffectedUnits { get; set; } = new List<BaseUnitEntity>();
            /// <summary>Unit the pattern was aimed at when it was evaluated. A directional pattern must be cast at this
            /// unit: aiming at any other affected unit turns the pattern and changes who it hits.</summary>
            public BaseUnitEntity PrimaryTarget { get; set; }
        }

        public static AoEScore EvaluateAoEPosition(
            AbilityData ability,
            BaseUnitEntity caster,
            Vector3 targetPosition,
            List<BaseUnitEntity> allUnits,
            int minEnemiesRequired = 0,
            Vector3? casterPosition = null)
        {
            var score = new AoEScore { Position = targetPosition, IsSafe = true };

            float aoERadius = CombatAPI.GetAoERadius(ability);
            if (aoERadius <= 0) aoERadius = 3f;

            if (caster != null)
            {
                Vector3 casterPos = casterPosition ?? caster.Position;
                float casterDist = CombatAPI.MetersToTiles(Vector3.Distance(targetPosition, casterPos));
                if (casterDist <= aoERadius)
                {
                    score.IsSafe = false;
                    score.Score = float.MinValue;
                    Log.Engine.Debug($"[AoESafety] Position rejected: caster within own AoE ({casterDist:F1} tiles, radius {aoERadius:F1})");
                    return score;
                }
            }

            var aoeConfig = AIConfig.GetAoEConfig();
            float HIT_SCORE = SC.AoEEnemyHitScore;

            float totalScore = 0f;
            int playerPartyAlliesHit = 0;

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, targetPosition, casterPosition ?? caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] EvalAoE precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var unit in allUnits)
            {
                if (unit == null || !unit.IsConscious) continue;
                // Cast after a move: the caster will not be standing here (its own blast is checked above)
                if (casterPosition.HasValue && unit == caster) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in unit.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, targetPosition, unit, aoERadius);
                }
                if (!inRange) continue;

                float dist = CombatAPI.MetersToTiles(Vector3.Distance(targetPosition, unit.Position));

                score.AffectedUnits.Add(unit);
                float distanceBonus = HIT_SCORE - dist * dist;

                try
                {
                    if (caster.CombatGroup.IsEnemy(unit))
                    {
                        score.EnemiesHit++;
                        totalScore += distanceBonus;
                    }
                    else if (caster.CombatGroup.IsAlly(unit))
                    {
                        score.AlliesHit++;

                        if (!caster.IsPlayerEnemy && unit.IsInPlayerParty)
                        {
                            playerPartyAlliesHit++;

                            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                            {
                                score.IsSafe = false;
                                score.Score = float.MinValue;
                                Log.Engine.Debug($"[AOE] Too many player allies ({playerPartyAlliesHit} > {aoeConfig.MaxPlayerAlliesHit}) - rejected");
                                return score;
                            }

                            totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                            Log.Engine.Debug($"[AOE] Player party ally in range: {unit.CharacterName} - penalty {SC.AoEPlayerAllyPenaltyMult}x applied");
                            continue;
                        }

                        totalScore -= SC.AoENpcAllyPenaltyMult * HIT_SCORE;
                    }
                    else if (unit == caster)
                    {
                        totalScore -= SC.AoECasterSelfPenaltyMult * HIT_SCORE;
                        score.AlliesHit++;
                    }
                }
                catch (Exception ex)
                {
                    Log.Engine.Info($"[AoESafetyChecker] ★ Classification FAILED: {unit?.CharacterName}: {ex.Message}");
                    score.AlliesHit++;
                    // Fix 4: Classification failure also counts toward MaxPlayerAlliesHit hard reject
                    playerPartyAlliesHit++;
                    if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                    {
                        score.IsSafe = false;
                        score.Score = float.MinValue;
                        Log.Engine.Debug($"[AOE] Classification-failed unit counted as ally, too many ({playerPartyAlliesHit} > {aoeConfig.MaxPlayerAlliesHit}) - rejected");
                        return score;
                    }
                    totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                }
            }

            // Fix 4: Final hard reject if MaxPlayerAlliesHit exceeded (belt-and-suspenders check)
            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
            {
                score.IsSafe = false;
                score.Score = float.MinValue;
                Log.Engine.Debug($"[AOE] Final check: too many player allies ({playerPartyAlliesHit} > {aoeConfig.MaxPlayerAlliesHit}) - rejected");
                return score;
            }

            score.Score = totalScore;

            int effectiveMinEnemies = minEnemiesRequired > 0 ? minEnemiesRequired : 2;
            score.IsSafe = score.IsSafe && totalScore > 0 && score.EnemiesHit >= effectiveMinEnemies;

            return score;
        }

        public static AoEScore FindBestAoEPosition(
            AbilityData ability,
            BaseUnitEntity caster,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies,
            int minEnemiesRequired = 2)
        {
            if (enemies == null || enemies.Count < minEnemiesRequired)
                return null;

            var allUnits = new List<BaseUnitEntity>();
            allUnits.AddRange(enemies.Where(e => e != null));
            if (allies != null) allUnits.AddRange(allies.Where(a => a != null));
            allUnits.Add(caster);

            float aoERadius = CombatAPI.GetAoERadius(ability);
            float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);

            var candidates = new List<AoEScore>();

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;

                float distToCaster = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, enemy.Position));
                if (distToCaster > abilityRange) continue;

                var score = EvaluateAoEPosition(ability, caster, enemy.Position, allUnits);
                if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                    candidates.Add(score);
            }

            for (int i = 0; i < enemies.Count; i++)
            {
                for (int j = i + 1; j < enemies.Count; j++)
                {
                    var e1 = enemies[i];
                    var e2 = enemies[j];
                    if (e1 == null || e2 == null || !e1.IsConscious || !e2.IsConscious) continue;

                    Vector3 center = (e1.Position + e2.Position) / 2f;
                    float distToCaster = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, center));
                    if (distToCaster > abilityRange) continue;

                    if (Analysis.BattlefieldGrid.Instance.IsValid && !Analysis.BattlefieldGrid.Instance.IsWalkable(center))
                        continue;

                    var score = EvaluateAoEPosition(ability, caster, center, allUnits);
                    if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                        candidates.Add(score);
                }
            }

            return candidates
                .OrderByDescending(c => c.Score)
                .FirstOrDefault();
        }

        public static AoEScore FindBestAoEPositionFromPosition(
            AbilityData ability,
            BaseUnitEntity caster,
            Vector3 fromPosition,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies,
            int minEnemiesRequired = 2)
        {
            if (enemies == null || enemies.Count < minEnemiesRequired)
                return null;

            var allUnits = new List<BaseUnitEntity>();
            allUnits.AddRange(enemies.Where(e => e != null));
            if (allies != null) allUnits.AddRange(allies.Where(a => a != null));
            allUnits.Add(caster);

            float aoERadius = CombatAPI.GetAoERadius(ability);
            float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);

            var candidates = new List<AoEScore>();

            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;

                float distFromPos = CombatAPI.MetersToTiles(Vector3.Distance(fromPosition, enemy.Position));
                if (distFromPos > abilityRange) continue;

                var score = EvaluateAoEPosition(ability, caster, enemy.Position, allUnits, casterPosition: fromPosition);
                if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                    candidates.Add(score);
            }

            for (int i = 0; i < enemies.Count; i++)
            {
                for (int j = i + 1; j < enemies.Count; j++)
                {
                    var e1 = enemies[i];
                    var e2 = enemies[j];
                    if (e1 == null || e2 == null || !e1.IsConscious || !e2.IsConscious) continue;

                    Vector3 center = (e1.Position + e2.Position) / 2f;
                    float distFromPos = CombatAPI.MetersToTiles(Vector3.Distance(fromPosition, center));
                    if (distFromPos > abilityRange) continue;

                    if (Analysis.BattlefieldGrid.Instance.IsValid && !Analysis.BattlefieldGrid.Instance.IsWalkable(center))
                        continue;

                    var score = EvaluateAoEPosition(ability, caster, center, allUnits, casterPosition: fromPosition);
                    if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                        candidates.Add(score);
                }
            }

            return candidates
                .OrderByDescending(c => c.Score)
                .FirstOrDefault();
        }

        public static bool IsAoESafe(
            AbilityData ability,
            BaseUnitEntity caster,
            Vector3 targetPosition,
            List<BaseUnitEntity> allies)
        {
            if (!AvoidsFriendlyFire(caster)) return true;

            float aoERadius = CombatAPI.GetAoERadius(ability);
            if (aoERadius <= 0 && ScatterShotPredictor.AppliesTo(ability))
            {
                // Burst and scatter shots at a point: judge by the game's own scatter lines.
                var forecast = ScatterShotPredictor.ForPoint(ability, caster, caster.Position, targetPosition);
                if (forecast.Valid)
                {
                    if (!forecast.IsSafe && Main.IsDebugEnabled)
                        Log.Engine.Debug($"[AOE] Scatter point unsafe: {ability.Name} at ({targetPosition.x:F1},{targetPosition.z:F1}) {forecast}");
                    return forecast.IsSafe;
                }
            }
            if (aoERadius <= 0) return true;

            if (allies == null) return true;

            var aoeConfig = AIConfig.GetAoEConfig();
            int playerPartyAlliesInRange = 0;

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, targetPosition, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] IsAoESafe precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in ally.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, targetPosition, ally, aoERadius);
                }
                if (!inRange) continue;

                try
                {
                    if (!caster.IsPlayerEnemy && ally.IsInPlayerParty)
                    {
                        playerPartyAlliesInRange++;

                        if (playerPartyAlliesInRange > aoeConfig.MaxPlayerAlliesHit)
                            return false;
                    }
                }
                catch (Exception ex) { Log.Engine.Debug($"[AoESafety] {ex.Message}"); }
            }

            return true;
        }

        /// <summary>The caster's "avoid friendly fire" setting (on when it cannot be read).</summary>
        public static bool AvoidsFriendlyFire(BaseUnitEntity caster)
        {
            if (caster == null) return true;
            try
            {
                var settings = ModSettings.Instance?.GetOrCreateSettings(caster.UniqueId);
                return settings == null || settings.AvoidFriendlyFire;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, "[AoESafety] reading AvoidFriendlyFire");
                return true;
            }
        }

        /// <summary>
        /// For a burst or scatter shot aimed at a unit from where the caster stands: when aiming straight at the
        /// unit would hit allies but a nearby aim point would not, gives that point so the shot can be cast at
        /// it instead. False when no change is needed or none is safe.
        /// </summary>
        public static bool TryGetScatterAimPoint(AbilityData ability, BaseUnitEntity caster, BaseUnitEntity target,
            out Vector3 aimPoint)
        {
            aimPoint = default;
            if (caster == null || target == null || !ScatterShotPredictor.AppliesTo(ability)) return false;
            if (!AvoidsFriendlyFire(caster)) return false;
            if (CombatAPI.GetAoERadius(ability) > 0) return false;

            var direct = ScatterShotPredictor.ForUnitTarget(ability, caster, caster.Position, target);
            if (!direct.Valid || direct.IsSafe) return false;
            if (!ScatterShotPredictor.TryFindSafeAimPoint(ability, caster, caster.Position, target, out var best))
                return false;
            aimPoint = best.AimPoint;
            return true;
        }

        /// <summary>
        /// Allies caught by a line or a contour effect are accepted when each loses at most the caster's AllyHitHpShare
        /// (character profile) of their current HP: a Zealot's Echo grazing the tank beside the boss is worth the hit on
        /// the boss, the same Echo on a wounded ally is not.
        /// </summary>
        private static bool AllyHitsAcceptable(ContourEchoPredictor.Prediction echo, BaseUnitEntity caster)
        {
            float share = Characters.CharacterLayer.ProfileOf(caster).AllyHitHpShare;
            foreach (var ally in echo.Allies)
            {
                // No figure is not "no damage": refuse rather than guess. A figure of 0 is harmless (armour absorbs the
                // whole echo) only when the cast's own prediction worked; a failed prediction also reads 0.
                if (!echo.AllyDamage.TryGetValue(ally, out int damage)) return false;
                if (damage <= 0)
                {
                    if (echo.CastDamage > 0) continue;
                    return false;
                }
                int hp = CombatAPI.GetActualHP(ally);
                if (damage > hp * share) return false;
            }
            return true;
        }

        public static bool IsAoESafeForUnitTarget(
            AbilityData ability,
            BaseUnitEntity caster,
            BaseUnitEntity target,
            List<BaseUnitEntity> allies)
        {
            return IsAoESafeForUnitTargetFromPosition(ability, caster.Position, caster, target, allies);
        }

        public static bool IsAoESafeForUnitTargetFromPosition(
            AbilityData ability,
            Vector3 fromPosition,
            BaseUnitEntity casterEntity,
            BaseUnitEntity target,
            List<BaseUnitEntity> allies)
        {
            // Who the game would really hit: a line that stops at the first creature in its path, and contour effects
            // such as Thunderous Echo around the hit. Both are read from the game, for every ability.
            var echo = ContourEchoPredictor.Predict(ability, fromPosition, casterEntity, target);
            if (echo.Valid && echo.TargetBlocked)
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Debug($"[AOE] Unit-target safety: {ability.Name} -> {target?.CharacterName} blocked: something else is first in its path ({echo})");
                return false;
            }

            if (!AvoidsFriendlyFire(casterEntity)) return true;

            if (echo.Valid && echo.Allies.Count > 0 && !AllyHitsAcceptable(echo, casterEntity))
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Debug($"[AOE] Unit-target safety: {ability.Name} -> {target?.CharacterName} blocked: hits allies too hard ({echo})");
                return false;
            }

            float aoERadius = CombatAPI.GetAoERadius(ability);
            if (aoERadius <= 0)
            {
                var patternInfo = CombatAPI.GetPatternInfo(ability);
                if (patternInfo != null && patternInfo.IsValid)
                    aoERadius = patternInfo.Radius;
            }

            if (aoERadius <= 0 && ScatterShotPredictor.AppliesTo(ability) && target != null)
            {
                // Burst and scatter shots: judge by the game's own scatter lines instead of a corridor guess.
                var forecast = ScatterShotPredictor.ForUnitTarget(ability, casterEntity, fromPosition, target);
                if (forecast.Valid)
                {
                    if (forecast.IsSafe) return true;
                    // Aimed straight at the unit it would hit allies. From where the caster stands now, a nearby
                    // aim point may spare them; the executor then casts at that point (TryGetScatterAimPoint).
                    // Other positions are only judged by the straight aim, to keep position scoring cheap.
                    bool atCaster = (fromPosition - casterEntity.Position).sqrMagnitude < 0.01f;
                    if (atCaster && ScatterShotPredictor.TryFindSafeAimPoint(ability, casterEntity, fromPosition, target, out _))
                        return true;
                    if (Main.IsDebugEnabled)
                        Log.Engine.Debug($"[AOE] Unit-target safety: {ability.Name} -> {target.CharacterName} blocked (scatter forecast {forecast})");
                    return false;
                }
            }

            var bpInfo = BlueprintCache.GetOrCache(ability);
            bool hasScatterDanger = bpInfo?.IsScatter ?? ability?.IsScatter ?? false;
            if (hasScatterDanger && (bpInfo?.ControlledScatter ?? false))
                hasScatterDanger = false;

            bool isBurstForGate = CombatAPI.IsBurstAttack(ability);
            if (aoERadius <= 0 && !hasScatterDanger && !isBurstForGate)
            {
                return IsChainAbilitySafeForTarget(ability, target, casterEntity, allies);
            }

            int scatterRange = hasScatterDanger ? CombatAPI.GetAbilityRangeInTiles(ability) : 0;
            if (allies == null) return true;

            bool isPureScatter = hasScatterDanger && !isBurstForGate;
            if (isPureScatter)
            {
                Vector3 fireDir = target.Position - fromPosition;
                float fireDist = fireDir.magnitude;
                if (fireDist > 0.1f)
                {
                    Vector3 fireDirNorm = fireDir / fireDist;
                    float halfWidthMeters = CombatAPI.TilesToMeters(1.5f);
                    foreach (var ally in allies)
                    {
                        if (ally == null || !ally.IsConscious) continue;
                        if (ally == target) continue;
                        if (ally == casterEntity) continue;
                        Vector3 toAlly = ally.Position - fromPosition;
                        float projection = Vector3.Dot(toAlly, fireDirNorm);
                        if (projection < 0 || projection > fireDist) continue;
                        float perpDist = Vector3.Cross(fireDirNorm, toAlly).magnitude;
                        if (perpDist < halfWidthMeters)
                        {
                            if (Main.IsDebugEnabled)
                                Log.Engine.Debug($"[AoESafety][Scatter] Line-of-fire unsafe: {ability.Name} {casterEntity.CharacterName}→{target.CharacterName}, ally {ally.CharacterName} perpDist={CombatAPI.MetersToTiles(perpDist):F1}t");
                            return false;
                        }
                    }
                }
            }

            var aoeConfig = AIConfig.GetAoEConfig();
            int playerPartyAlliesInRange = 0;

            bool isBurst = CombatAPI.IsBurstAttack(ability);
            bool tryNativePattern = aoERadius > 0 || isBurst || hasScatterDanger;
            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && target != null && tryNativePattern)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, target.Position, fromPosition);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] SafeFromPos precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;
                if (ally == target) continue;
                if (ally == casterEntity) continue;

                bool isInDanger = false;

                if (nativePatternReady)
                {
                    foreach (var occ in ally.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { isInDanger = true; break; }
                    }
                }
                else if (aoERadius > 0)
                {
                    var patternInfo = CombatAPI.GetPatternInfo(ability);
                    if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                    {
                        Vector3 direction = (target.Position - fromPosition).normalized;
                        if (CombatAPI.IsUnitInDirectionalAoERange(
                            fromPosition, direction, ally, aoERadius,
                            patternInfo.Angle > 0 ? patternInfo.Angle : 90f,
                            patternInfo.Type ?? Kingmaker.Blueprints.PatternType.Cone))
                            isInDanger = true;
                    }
                    else
                    {
                        if (CombatAPI.IsUnitInAoERange(ability, target.Position, ally, aoERadius))
                            isInDanger = true;
                    }
                }
                else if (hasScatterDanger)
                {
                    Vector3 casterToTarget = target.Position - fromPosition;
                    Vector3 casterToAlly = ally.Position - fromPosition;
                    float casterToTargetMag = casterToTarget.magnitude;

                    if (casterToTargetMag > 0.1f)
                    {
                        Vector3 dirNorm = casterToTarget / casterToTargetMag;

                        float projection = Vector3.Dot(casterToAlly, dirNorm);
                        if (projection > 0)
                        {
                            float projectionTiles = CombatAPI.MetersToTiles(projection);
                            if (projectionTiles > scatterRange) continue;

                            float perpDistMeters = Vector3.Cross(dirNorm, casterToAlly).magnitude;
                            float perpDistTiles = CombatAPI.MetersToTiles(perpDistMeters);

                            if (perpDistTiles <= 2f)
                            {
                                isInDanger = true;
                            }
                        }
                    }
                }

                if (!isInDanger) continue;

                try
                {
                    if (!casterEntity.IsPlayerEnemy && ally.IsInPlayerParty)
                    {
                        playerPartyAlliesInRange++;

                        int effectiveMaxAllies = (aoERadius <= 0 && hasScatterDanger) ? 0 : aoeConfig.MaxPlayerAlliesHit;
                        if (playerPartyAlliesInRange > effectiveMaxAllies)
                        {
                            string checkType = aoERadius > 0 ? $"radius={aoERadius:F1}" : "scatter";
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[AOE] Unit-target safety: {ability.Name} -> {target.CharacterName} blocked ({checkType}, allies={playerPartyAlliesInRange} > max={effectiveMaxAllies})");
                            return false;
                        }
                    }
                }
                catch (Exception ex) { Log.Engine.Debug($"[AoESafety] {ex.Message}"); }
            }

            if (Main.IsDebugEnabled && playerPartyAlliesInRange > 0)
            {
                int effectiveMaxAllies = (aoERadius <= 0 && hasScatterDanger) ? 0 : aoeConfig.MaxPlayerAlliesHit;
                Log.Engine.Debug($"[AOE] Safety ALLOWED: {ability.Name} -> {target.CharacterName} " +
                    $"(allies_in_range={playerPartyAlliesInRange}, max={effectiveMaxAllies})");
            }

            return true;
        }

        #region Chain Ability Safety (v3.9.24)

        private static bool IsChainAbilitySafeForTarget(
            AbilityData ability, BaseUnitEntity target, BaseUnitEntity caster, List<BaseUnitEntity> allies)
        {
            if (ability == null || target == null) return true;

            try
            {
                var deliverChain = ability.Blueprint?.GetComponent<AbilityDeliverChain>();
                if (deliverChain == null)
                {
                    //   AbilityData.AdditionalEffects → ContextActionCastSpell.Spell → AbilityDeliverChain
                    if (CombatAPI.TryGetWeaponOnHitChain(ability, out int weaponChainRadius, out TargetType weaponChainTargetType, out int weaponChainMax))
                    {
                        if (weaponChainTargetType == TargetType.Enemy) return true;

                        if (CombatAPI.HasArcInsulationBuff(caster))
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug($"[AOE] WeaponChain skip (caster has Arc insulation): {ability.Name} -> {target.CharacterName}");
                            return true;
                        }

                        int weaponAlliesHit = SimulateWeaponChainAllyHits(target, caster, weaponChainRadius, weaponChainMax);
                        var weaponAoeConfig = AIConfig.GetAoEConfig();
                        int weaponMaxAlliesAllowed = weaponAoeConfig?.MaxPlayerAlliesHit ?? 1;
                        if (weaponAlliesHit > weaponMaxAlliesAllowed)
                        {
                            if (Main.IsDebugEnabled) Log.Engine.Debug(
                                $"[AOE] WeaponChain safety: {ability.Name} -> {target.CharacterName} blocked " +
                                $"(radius={weaponChainRadius}, max={weaponChainMax}, type={weaponChainTargetType}, alliesHit={weaponAlliesHit} > max={weaponMaxAlliesAllowed})");
                            return false;
                        }
                    }
                    return true;
                }

                if (deliverChain.TargetType == TargetType.Enemy) return true;

                var chainTargets = SpecialAbilityHandler.PredictChainTargets(ability, target);

                int alliesHit = 0;
                if (!caster.IsPlayerEnemy)
                {
                    foreach (var chainTarget in chainTargets)
                    {
                        // The caster counts: the game's chain can hop back onto it (no self exclusion in
                        // AbilityDeliverChain or IsValidTargetForAttack).
                        if (chainTarget == target) continue;
                        if (!chainTarget.IsInPlayerParty) continue;
                        if (CombatAPI.IsImmuneToFriendlyFire(chainTarget)) continue;
                        alliesHit++;
                    }
                }

                var aoeConfig = AIConfig.GetAoEConfig();
                int maxAlliesAllowed = aoeConfig?.MaxPlayerAlliesHit ?? 1;

                if (alliesHit > maxAlliesAllowed)
                {
                    if (Main.IsDebugEnabled) Log.Engine.Debug(
                        $"[AOE] Chain safety: {ability.Name} -> {target.CharacterName} blocked " +
                        $"(chainTargets={chainTargets.Count}, alliesHit={alliesHit} > max={maxAlliesAllowed})");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[AoESafety] Chain check error");
                return false;  // unknown chain: do not risk allies
            }
        }

        /// <summary>
        ///
        ///
        /// </summary>
        private static int SimulateWeaponChainAllyHits(
            BaseUnitEntity initialTarget, BaseUnitEntity caster,
            int radiusCells, int maxChain)
        {
            if (initialTarget == null || caster == null || radiusCells <= 0)
                return 0;

            int alliesHit = 0;

            try
            {
                // Pattern trail mode: dual-radius (caster + target)
                if (maxChain >= 50)
                {
                    foreach (var unit in Game.Instance.State.AllBaseUnits)
                    {
                        if (unit == null || unit == caster || unit == initialTarget) continue;
                        if (unit.LifeState.IsDead || !unit.IsInCombat) continue;
                        if (!unit.IsInPlayerParty) continue;
                        if (CombatAPI.IsImmuneToFriendlyFire(unit)) continue;

                        float distFromTarget = (float)unit.DistanceToInCells(initialTarget.Position);
                        float distFromCaster = (float)unit.DistanceToInCells(caster.Position);
                        if (distFromTarget <= radiusCells || distFromCaster <= radiusCells)
                            alliesHit++;
                    }
                    return alliesHit;
                }

                // Sequential chain mode
                if (maxChain <= 1) return 0;
                var usedTargets = new HashSet<BaseUnitEntity> { initialTarget };
                Vector3 currentPoint = initialTarget.Position;

                for (int i = 1; i < maxChain; i++)
                {
                    BaseUnitEntity nextTarget = null;
                    float minDist = float.MaxValue;

                    foreach (var unit in Game.Instance.State.AllBaseUnits)
                    {
                        if (unit == null) continue;
                        if (unit.LifeState.IsDead) continue;
                        if (!unit.IsInCombat) continue;
                        if (usedTargets.Contains(unit)) continue;

                        float dist = (float)unit.DistanceToInCells(currentPoint);
                        if (dist <= radiusCells && dist < minDist)
                        {
                            minDist = dist;
                            nextTarget = unit;
                        }
                    }

                    if (nextTarget == null) break;

                    if (!caster.IsPlayerEnemy && nextTarget.IsInPlayerParty && nextTarget != caster)
                    {
                        if (!CombatAPI.IsImmuneToFriendlyFire(nextTarget))
                            alliesHit++;
                    }

                    usedTargets.Add(nextTarget);
                    currentPoint = nextTarget.Position;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Warn($"[AoESafety] WeaponChain simulation failed: {ex.Message}");
            }

            return alliesHit;
        }


        #endregion

        #region Ally-Targeting AOE (v3.1.17)

        public static AoEScore EvaluateAllyAoEPosition(
            AbilityData ability,
            BaseUnitEntity caster,
            Vector3 targetPosition,
            List<BaseUnitEntity> allies,
            bool requiresWounded = false)
        {
            var score = new AoEScore { Position = targetPosition, IsSafe = true };

            float aoERadius = CombatAPI.GetAoERadius(ability);
            if (aoERadius <= 0) aoERadius = 3f;

            const float HIT_SCORE = 10000f;
            float totalScore = 0f;

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, targetPosition, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] EvalAlly precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var unit in allies)
            {
                if (unit == null || !unit.IsConscious) continue;

                if (requiresWounded)
                {
                    float hpPercent = CombatCache.GetHPPercent(unit);
                    if (hpPercent >= 90f) continue;
                }

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in unit.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInAoERange(ability, targetPosition, unit, aoERadius);
                }
                if (!inRange) continue;

                float dist = CombatAPI.MetersToTiles(Vector3.Distance(targetPosition, unit.Position));

                score.AffectedUnits.Add(unit);
                score.AlliesHit++;

                float distanceBonus = HIT_SCORE - dist * dist;

                if (requiresWounded)
                {
                    float hpPercent = CombatCache.GetHPPercent(unit);
                    float hpBonus = (100f - hpPercent) * 100f;  // HP 50% = +5000
                    distanceBonus += hpBonus;
                }

                totalScore += distanceBonus;
            }

            score.Score = totalScore;
            score.IsSafe = score.AlliesHit >= 2;

            return score;
        }

        public static AoEScore FindBestAllyAoEPosition(
            AbilityData ability,
            BaseUnitEntity caster,
            List<BaseUnitEntity> allies,
            int minAlliesRequired = 2,
            bool requiresWounded = false)
        {
            if (allies == null || allies.Count < minAlliesRequired)
                return null;

            float aoERadius = CombatAPI.GetAoERadius(ability);
            float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);

            var candidates = new List<AoEScore>();

            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;

                if (requiresWounded)
                {
                    float hpPercent = CombatCache.GetHPPercent(ally);
                    if (hpPercent >= 90f) continue;
                }

                float distToCaster = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, ally.Position));
                if (distToCaster > abilityRange) continue;

                var evalScore = EvaluateAllyAoEPosition(ability, caster, ally.Position, allies, requiresWounded);
                if (evalScore.IsSafe && evalScore.AlliesHit >= minAlliesRequired)
                    candidates.Add(evalScore);
            }

            for (int i = 0; i < allies.Count; i++)
            {
                for (int j = i + 1; j < allies.Count; j++)
                {
                    var a1 = allies[i];
                    var a2 = allies[j];
                    if (a1 == null || a2 == null || !a1.IsConscious || !a2.IsConscious) continue;

                    Vector3 center = (a1.Position + a2.Position) / 2f;
                    float distToCaster = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, center));
                    if (distToCaster > abilityRange) continue;

                    if (Analysis.BattlefieldGrid.Instance.IsValid && !Analysis.BattlefieldGrid.Instance.IsWalkable(center))
                        continue;

                    var evalScore = EvaluateAllyAoEPosition(ability, caster, center, allies, requiresWounded);
                    if (evalScore.IsSafe && evalScore.AlliesHit >= minAlliesRequired)
                        candidates.Add(evalScore);
                }
            }

            return candidates
                .OrderByDescending(c => c.Score)
                .FirstOrDefault();
        }

        #endregion

        #region Directional Pattern AOE (v3.1.18)

        public static AoEScore FindBestDirectionalAoETarget(
            Kingmaker.UnitLogic.Abilities.AbilityData ability,
            BaseUnitEntity caster,
            System.Collections.Generic.List<BaseUnitEntity> enemies,
            System.Collections.Generic.List<BaseUnitEntity> allies,
            int minEnemiesRequired = 2)
        {
            if (enemies == null || enemies.Count < minEnemiesRequired)
                return null;

            var patternType = CombatAPI.GetPatternType(ability);
            if (!patternType.HasValue) return null;

            float radius = CombatAPI.GetAoERadius(ability);
            float abilityRange = CombatAPI.GetAbilityRangeInTiles(ability);
            float angle = CombatAPI.GetPatternAngle(ability);

            float effectiveRange = radius;

            var candidates = new System.Collections.Generic.List<AoEScore>();

            foreach (var primaryTarget in enemies)
            {
                if (primaryTarget == null || !primaryTarget.IsConscious) continue;
                if (CombatAPI.IsTargetOffLimits(primaryTarget, caster)) continue;

                float distToCaster = CombatAPI.MetersToTiles(Vector3.Distance(caster.Position, primaryTarget.Position));
                if (distToCaster > effectiveRange) continue;

                Vector3 direction = (primaryTarget.Position - caster.Position).normalized;

                var score = EvaluateDirectionalAoE(
                    ability, caster, direction, primaryTarget,
                    enemies, allies, patternType.Value, radius, angle);

                if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                    candidates.Add(score);
            }

            return candidates.OrderByDescending(c => c.Score).FirstOrDefault();
        }

        public static AoEScore FindBestDirectionalAoETargetFromPosition(
            Kingmaker.UnitLogic.Abilities.AbilityData ability,
            BaseUnitEntity caster,
            Vector3 fromPosition,
            System.Collections.Generic.List<BaseUnitEntity> enemies,
            System.Collections.Generic.List<BaseUnitEntity> allies,
            int minEnemiesRequired = 2)
        {
            if (enemies == null || enemies.Count < minEnemiesRequired)
                return null;

            var patternType = CombatAPI.GetPatternType(ability);
            if (!patternType.HasValue) return null;

            float radius = CombatAPI.GetAoERadius(ability);
            float angle = CombatAPI.GetPatternAngle(ability);

            float effectiveRange = radius;

            var candidates = new System.Collections.Generic.List<AoEScore>();

            foreach (var primaryTarget in enemies)
            {
                if (primaryTarget == null || !primaryTarget.IsConscious) continue;

                float distFromPos = CombatAPI.MetersToTiles(Vector3.Distance(fromPosition, primaryTarget.Position));
                if (distFromPos > effectiveRange) continue;

                Vector3 direction = (primaryTarget.Position - fromPosition).normalized;

                var score = EvaluateDirectionalAoEFromPosition(
                    ability, caster, fromPosition, direction, primaryTarget,
                    enemies, allies, patternType.Value, radius, angle);

                if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                    candidates.Add(score);
            }

            return candidates.OrderByDescending(c => c.Score).FirstOrDefault();
        }

        public static AoEScore EvaluateDirectionalAoE(
            Kingmaker.UnitLogic.Abilities.AbilityData ability,
            BaseUnitEntity caster,
            Vector3 direction,
            BaseUnitEntity primaryTarget,
            System.Collections.Generic.List<BaseUnitEntity> enemies,
            System.Collections.Generic.List<BaseUnitEntity> allies,
            Kingmaker.Blueprints.PatternType patternType,
            float radius,
            float angle,
            int minEnemiesRequired = 0)
        {
            var score = new AoEScore
            {
                Position = primaryTarget.Position,
                PrimaryTarget = primaryTarget,
                IsSafe = true
            };

            var aoeConfig = AIConfig.GetAoEConfig();
            float HIT_SCORE = SC.AoEEnemyHitScore;
            float totalScore = 0f;
            int playerPartyAlliesHit = 0;

            var allUnits = new System.Collections.Generic.List<BaseUnitEntity>();
            allUnits.AddRange(enemies.Where(e => e != null));
            if (allies != null) allUnits.AddRange(allies.Where(a => a != null));

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && primaryTarget != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, primaryTarget.Position, caster.Position);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] pattern precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var unit in allUnits)
            {
                if (unit == null || !unit.IsConscious) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in unit.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ))
                        {
                            inRange = true;
                            break;
                        }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInDirectionalAoERange(caster.Position, direction, unit, radius, angle, patternType);
                }

                if (!inRange) continue;

                Vector3 toUnit = unit.Position - caster.Position;
                float dist = CombatAPI.MetersToTiles(toUnit.magnitude);

                score.AffectedUnits.Add(unit);
                float distanceBonus = HIT_SCORE - dist * dist;

                try
                {
                    if (caster.CombatGroup.IsEnemy(unit))
                    {
                        score.EnemiesHit++;
                        totalScore += distanceBonus;
                    }
                    else if (caster.CombatGroup.IsAlly(unit))
                    {
                        score.AlliesHit++;

                        if (!caster.IsPlayerEnemy && unit.IsInPlayerParty)
                        {
                            playerPartyAlliesHit++;

                            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                            {
                                score.IsSafe = false;
                                score.Score = float.MinValue;
                                return score;
                            }

                            totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                            Log.Engine.Debug($"[AOE] Player party ally in directional pattern: {unit.CharacterName} - penalty {SC.AoEPlayerAllyPenaltyMult}x applied");
                            continue;
                        }

                        totalScore -= SC.AoENpcAllyPenaltyMult * HIT_SCORE;
                    }
                }
                catch (Exception ex)
                {
                    Log.Engine.Info($"[AoESafetyChecker] ★ DirectionalAoE classification FAILED: {unit?.CharacterName}: {ex.Message}");
                    score.AlliesHit++;
                    // Fix 4: Classification failure also counts toward MaxPlayerAlliesHit hard reject
                    playerPartyAlliesHit++;
                    if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                    {
                        score.IsSafe = false;
                        score.Score = float.MinValue;
                        return score;
                    }
                    totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                }
            }


            // Fix 4: Final hard reject if MaxPlayerAlliesHit exceeded
            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
            {
                score.IsSafe = false;
                score.Score = float.MinValue;
                return score;
            }

            score.Score = totalScore;
            int effectiveMinEnemies = minEnemiesRequired > 0 ? minEnemiesRequired : 2;
            score.IsSafe = score.IsSafe && totalScore > 0 && score.EnemiesHit >= effectiveMinEnemies;

            return score;
        }

        public static AoEScore EvaluateDirectionalAoEFromPosition(
            Kingmaker.UnitLogic.Abilities.AbilityData ability,
            BaseUnitEntity caster,
            Vector3 fromPosition,
            Vector3 direction,
            BaseUnitEntity primaryTarget,
            System.Collections.Generic.List<BaseUnitEntity> enemies,
            System.Collections.Generic.List<BaseUnitEntity> allies,
            Kingmaker.Blueprints.PatternType patternType,
            float radius,
            float angle,
            int minEnemiesRequired = 0)
        {
            var score = new AoEScore
            {
                Position = primaryTarget.Position,
                PrimaryTarget = primaryTarget,
                IsSafe = true
            };

            var aoeConfig = AIConfig.GetAoEConfig();
            float HIT_SCORE = SC.AoEEnemyHitScore;
            float totalScore = 0f;
            int playerPartyAlliesHit = 0;

            var allUnits = new System.Collections.Generic.List<BaseUnitEntity>();
            allUnits.AddRange(enemies.Where(e => e != null));
            if (allies != null) allUnits.AddRange(allies.Where(a => a != null));

            OrientedPatternData nativePattern = default;
            bool nativePatternReady = false;
            if (SC.UseNativePattern && ability != null && primaryTarget != null)
            {
                try
                {
                    nativePattern = CombatAPI.GetAffectedNodes(ability, primaryTarget.Position, fromPosition);
                    nativePatternReady = !nativePattern.IsEmpty;
                }
                catch (Exception ex)
                {
                    Log.Engine.Warn($"[AoESafety][Native] EvalDirFromPos precompute failed for {ability.Name}: {ex.Message}");
                }
            }

            foreach (var unit in allUnits)
            {
                if (unit == null || !unit.IsConscious) continue;

                bool inRange;
                if (nativePatternReady)
                {
                    inRange = false;
                    foreach (var occ in unit.GetOccupiedNodes())
                    {
                        if (occ != null && nativePattern.Contains(occ)) { inRange = true; break; }
                    }
                }
                else
                {
                    inRange = CombatAPI.IsUnitInDirectionalAoERange(fromPosition, direction, unit, radius, angle, patternType);
                }
                if (!inRange) continue;

                Vector3 toUnit = unit.Position - fromPosition;
                float dist = CombatAPI.MetersToTiles(toUnit.magnitude);

                score.AffectedUnits.Add(unit);
                float distanceBonus = HIT_SCORE - dist * dist;

                try
                {
                    if (caster.CombatGroup.IsEnemy(unit))
                    {
                        score.EnemiesHit++;
                        totalScore += distanceBonus;
                    }
                    else if (caster.CombatGroup.IsAlly(unit))
                    {
                        score.AlliesHit++;

                        if (!caster.IsPlayerEnemy && unit.IsInPlayerParty)
                        {
                            playerPartyAlliesHit++;

                            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                            {
                                score.IsSafe = false;
                                score.Score = float.MinValue;
                                return score;
                            }

                            totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                            continue;
                        }

                        totalScore -= SC.AoENpcAllyPenaltyMult * HIT_SCORE;
                    }
                }
                catch (Exception ex)
                {
                    Log.Engine.Info($"[AoESafetyChecker] ★ DirectionalAoE(Pos) classification FAILED: {unit?.CharacterName}: {ex.Message}");
                    score.AlliesHit++;
                    // Fix 4: Classification failure also counts toward MaxPlayerAlliesHit hard reject
                    playerPartyAlliesHit++;
                    if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
                    {
                        score.IsSafe = false;
                        score.Score = float.MinValue;
                        return score;
                    }
                    totalScore -= SC.AoEPlayerAllyPenaltyMult * HIT_SCORE;
                }
            }

            // Fix 4: Final hard reject if MaxPlayerAlliesHit exceeded
            if (playerPartyAlliesHit > aoeConfig.MaxPlayerAlliesHit)
            {
                score.IsSafe = false;
                score.Score = float.MinValue;
                return score;
            }

            score.Score = totalScore;
            int effectiveMinEnemies = minEnemiesRequired > 0 ? minEnemiesRequired : 2;
            score.IsSafe = score.IsSafe && totalScore > 0 && score.EnemiesHit >= effectiveMinEnemies;

            return score;
        }


        #endregion

        #region Cluster-Based AOE (v3.3.00)

        public static AoEScore FindBestAoEPositionWithClusters(
            AbilityData ability,
            BaseUnitEntity caster,
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies,
            int minEnemiesRequired = 2)
        {
            if (enemies == null || enemies.Count < minEnemiesRequired)
                return null;

            try
            {
                var bestCluster = Analysis.ClusterDetector.FindBestClusterForAbility(
                    ability, caster, enemies, allies, minEnemiesRequired);

                if (bestCluster != null && bestCluster.IsValid)
                {
                    float aoERadius = CombatAPI.GetAoERadius(ability);
                    if (aoERadius <= 0) aoERadius = 3f;

                    Vector3? optimalPos = Analysis.ClusterDetector.FindOptimalAoEPosition(
                        bestCluster, ability, caster, allies, aoERadius);

                    if (optimalPos.HasValue)
                    {
                        var allUnits = new List<BaseUnitEntity>();
                        allUnits.AddRange(enemies.Where(e => e != null));
                        if (allies != null) allUnits.AddRange(allies.Where(a => a != null));
                        allUnits.Add(caster);

                        var score = EvaluateAoEPosition(ability, caster, optimalPos.Value, allUnits);

                        if (score.IsSafe && score.EnemiesHit >= minEnemiesRequired)
                        {
                            score.Score += bestCluster.Density * 5000f;

                            Log.Engine.Info($"[AOE] Cluster-based position: " +
                                $"{score.EnemiesHit} hits, density bonus={bestCluster.Density * 5000f:F0}, " +
                                $"total={score.Score:F0}");

                            return score;
                        }
                    }
                }

                Log.Engine.Debug("[AOE] No valid cluster found, falling back to legacy method");
                return FindBestAoEPosition(ability, caster, enemies, allies, minEnemiesRequired);
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[AOE] Cluster-based search failed, using legacy");
                return FindBestAoEPosition(ability, caster, enemies, allies, minEnemiesRequired);
            }
        }

        #endregion
    }
}
