using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;  // AbilityMultiTarget
using Kingmaker.UnitLogic.Parts;  // PartOverwatch
using Kingmaker.Pathfinding;
using Kingmaker.Utility;
using Kingmaker.View.Covers;  // LosCalculations
using UnityEngine;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public class SituationAnalyzer
    {
        private readonly Dictionary<string, Situation> _situationPool = new Dictionary<string, Situation>();

        private static readonly HashSet<string> _f9WarnedUnits = new HashSet<string>();

        private string _cachedMapUnitId;
        private int _cachedMapRound;
        private float _cachedAvgAllyDistToEnemy;
        private bool _cachedAvgValid;

        private PredictedEnemyMoves _cachedPredictedMoves;

        public void ClearPool()
        {
            _situationPool.Clear();
            _cachedMapUnitId = null;
            _cachedMapRound = -1;
            _cachedAvgAllyDistToEnemy = 0f;
            _cachedAvgValid = false;
            _cachedPredictedMoves = null;
            CompanionAI_v3.GameInterface.MovementAPI.SetPredictedMoves(null);
            CompanionAI_v3.GameInterface.EnemyMoveCache.Clear();
        }

        public Situation Analyze(BaseUnitEntity unit, TurnState turnState)
        {
            string unitId = unit.UniqueId;
            Situation situation;
            if (!_situationPool.TryGetValue(unitId, out situation))
            {
                situation = new Situation();
                _situationPool[unitId] = situation;
            }
            else
            {
                situation.Reset();
            }
            situation.Unit = unit;

            try
            {
                AnalyzeUnitState(situation, unit, turnState);

                LoadSettings(situation, unit);

                AnalyzeWeapons(situation, unit);

                AnalyzeBattlefield(situation, unit);

                AnalyzeAbilities(situation, unit);

                AnalyzeTargets(situation, unit);

                situation.TargetingMap = EnemyTargetingMap.Compute(situation.Enemies, situation.CombatantAllies);

                AnalyzePosition(situation, unit, turnState);

                CopyTurnState(situation, turnState);

                AnalyzeFamiliar(situation, unit);

                Log.Analysis.Debug($"[Analyzer] {situation}");
            }
            catch (Exception ex)
            {
                Log.Analysis.Error($"[Analyzer] Error analyzing situation: {ex.Message}");
                if (ex.InnerException != null)
                {
                    Log.Analysis.Error($"[Analyzer] Inner exception: {ex.InnerException.Message}");
                    Log.Analysis.Error($"[Analyzer] Inner stack: {ex.InnerException.StackTrace}");
                }
                Log.Analysis.Error($"[Analyzer] Stack: {ex.StackTrace}");
                return null;
            }

            return situation;
        }

        #region Analysis Methods

        private void AnalyzeUnitState(Situation situation, BaseUnitEntity unit, TurnState turnState)
        {
            situation.HPPercent = CombatCache.GetHPPercent(unit);
            situation.CurrentAP = CombatAPI.GetCurrentAP(unit);
            situation.CurrentMP = CombatAPI.GetCurrentMP(unit);
            situation.CanMove = situation.CurrentMP > 0 && CombatAPI.CanMove(unit)
                && !(turnState?.MovementBlockedThisTurn ?? false);
            situation.CanAct = CombatAPI.CanAct(unit);

            situation.IsExtraTurn = CombatAPI.IsExtraTurn(unit);

            if (Main.IsDebugEnabled && situation.IsExtraTurn)
            {
                Log.Analysis.Debug($"[Analyzer] {unit.CharacterName}: Extra turn CONFIRMED (InterruptingOrder>0) — AP={situation.CurrentAP:F1}, MP={situation.CurrentMP:F1}");
            }
        }

        private void LoadSettings(Situation situation, BaseUnitEntity unit)
        {
            var settings = ModSettings.Instance;
            var charSettings = settings?.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);

            situation.CharacterSettings = charSettings;
            situation.RangePreference = charSettings?.RangePreference ?? RangePreference.Adaptive;
        }

        private void AnalyzeWeapons(Situation situation, BaseUnitEntity unit)
        {
            situation.NeedsReload = CombatAPI.NeedsReloadAnyRanged(unit);
            situation.HasRangedWeapon = CombatAPI.HasRangedWeapon(unit);
            situation.HasMeleeWeapon = CombatAPI.HasMeleeWeapon(unit);
            situation.CurrentAmmo = CombatAPI.GetCurrentAmmo(unit);
            situation.MaxAmmo = CombatAPI.GetMaxAmmo(unit);

            situation.WeaponRange = CombatAPI.GetWeaponRangeProfile(unit);

            situation.MinSafeDistance = situation.WeaponRange.ClampedMinSafeDistance;

            if (Characters.CharacterLayer.UsesWeaponSets(unit) &&
                CombatAPI.HasMultipleWeaponSets(unit))
            {
                AnalyzeWeaponSets(situation, unit);
            }
        }

        /// <summary>
        ///
        /// </summary>
        private void AnalyzeWeaponSets(Situation situation, BaseUnitEntity unit)
        {
            try
            {
                situation.CurrentWeaponSetIndex = CombatAPI.GetCurrentWeaponSetIndex(unit);
                situation.WeaponSetData = WeaponSetAnalyzer.AnalyzeBothSets(unit);

                if (situation.WeaponSetData == null) return;

                situation.WeaponRotationAvailable =
                    WeaponSetAnalyzer.ShouldConsiderWeaponSwitch(unit, situation);

                if (situation.WeaponRotationAvailable)
                {
                    situation.HasWeaponSwitchBonus = CombatAPI.HasWeaponSwitchBonusAttack(unit);

                    var set0 = situation.WeaponSetData[0];
                    var set1 = situation.WeaponSetData[1];
                    Log.Analysis.Info($"[Analyzer] ★ {unit.CharacterName}: Weapon rotation available — " +
                        $"Set0={set0.PrimaryWeaponName ?? "?"} (R={set0.HasRangedWeapon},M={set0.HasMeleeWeapon}), " +
                        $"Set1={set1.PrimaryWeaponName ?? "?"} (R={set1.HasRangedWeapon},M={set1.HasMeleeWeapon}), " +
                        $"Active=Set{situation.CurrentWeaponSetIndex}" +
                        (situation.HasWeaponSwitchBonus ? ", SwitchBonus=YES" : ""));
                }
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[Analyzer] Weapon set analysis failed");
            }
        }

        private void AnalyzeBattlefield(Situation situation, BaseUnitEntity unit)
        {
            situation.Enemies = CombatAPI.GetEnemies(unit);
            // Before anything reads IsTargetOffLimits for this unit (NearestAllowedEnemy, hittable, planners).
            TargetScorer.RefreshFeedHoldBack(situation);

            situation.Allies = CombatAPI.GetAllies(unit);

            situation.CombatantAllies.Clear();
            for (int i = 0; i < situation.Allies.Count; i++)
            {
                if (!FamiliarAPI.IsFamiliar(situation.Allies[i]))
                    situation.CombatantAllies.Add(situation.Allies[i]);
            }

            // Nearest threat: a held-back feeder still counts here, so retreat and safety checks keep seeing it.
            // Code that wants something to attack or walk to uses NearestAllowedEnemy.
            situation.NearestEnemy = CollectionHelper.MinByWhere(situation.Enemies,
                e => !e.LifeState.IsDead && !CombatAPI.IsTargetImmuneToDamage(e, unit),
                e => CombatCache.GetDistance(unit, e));

            situation.NearestEnemyDistance = situation.NearestEnemy != null
                ? CombatCache.GetDistance(unit, situation.NearestEnemy)
                : float.MaxValue;

            situation.MostWoundedAlly = CollectionHelper.MinByWhere(situation.CombatantAllies,
                a => !a.LifeState.IsDead && a != unit,
                a => CombatCache.GetHPPercent(a));

            AnalyzeThreats(situation, unit);
        }

        private void AnalyzeThreats(Situation situation, BaseUnitEntity unit)
        {
            int alliesUnderThreat = 0;
            int enemiesTargetingAllies = 0;

            var threatenedAllies = new HashSet<BaseUnitEntity>();

            foreach (var ally in situation.Allies)
            {
                if (ally == null || ally == unit) continue;

                foreach (var enemy in situation.Enemies)
                {
                    if (enemy == null) continue;
                    if (CombatAPI.IsTargeting(enemy, ally))
                    {
                        enemiesTargetingAllies++;
                        threatenedAllies.Add(ally);
                    }
                }
            }

            alliesUnderThreat = threatenedAllies.Count;

            situation.AlliesUnderThreat = alliesUnderThreat;
            situation.EnemiesTargetingAllies = enemiesTargetingAllies;

            if (enemiesTargetingAllies > 0)
            {
                Log.Analysis.Debug($"[Analyzer] Threat: {enemiesTargetingAllies} enemies targeting {alliesUnderThreat} allies");
            }

            try
            {
                int overwatchCount = 0;
                foreach (var enemy in situation.Enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    var ow = enemy.GetOptional<PartOverwatch>();
                    if (ow != null && ow.Zone != null && !ow.Zone.IsEnded && ow.Contains(unit))
                    {
                        overwatchCount++;
                    }
                }
                situation.EnemyOverwatchCount = overwatchCount;
                situation.IsInEnemyOverwatchZone = overwatchCount > 0;
                if (overwatchCount > 0 && Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[Analyzer] {unit.CharacterName}: In {overwatchCount} enemy overwatch zone(s)");
            }
            catch { }
        }

        private void AnalyzeTargets(Situation situation, BaseUnitEntity unit)
        {
            situation.HittableEnemies.Clear();
            situation.MeleeHittableEnemies.Clear();

            var attacks = situation.AvailableAttacks;

            if (attacks == null || attacks.Count == 0)
            {
                Log.Analysis.Debug($"[Analyzer] No classified attacks, Hittable will be 0");
                attacks = new List<AbilityData>();
            }
            else
            {
                Log.Analysis.Debug($"[Analyzer] Checking hittable with {attacks.Count} available attacks");
            }

            bool isInThreatArea = CombatAPI.IsInThreateningArea(unit);

            int normalHittableCount = 0;

            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || enemy.LifeState.IsDead) continue;

                if (CombatAPI.IsTargetOffLimits(enemy, unit))
                {
                    Log.Analysis.Debug($"[Analyzer] {enemy.CharacterName} off limits (damage-immune or held back) — excluded from hittable");
                    continue;
                }

                var targetWrapper = new TargetWrapper(enemy);
                bool isHittable = false;
                bool isHittableByNormal = false;
                string hittableBy = null;

                foreach (var attack in attacks)
                {
                    if (attack == null) continue;
                    if (CombatHelpers.ShouldExcludeFromAttack(attack, isInThreatArea)) continue;
                    if (AbilityDatabase.IsGapCloser(attack)) continue;
                    if (AbilityDatabase.IsDOTIntensify(attack)) continue;
                    if (AbilityDatabase.IsChainEffect(attack)) continue;
                    bool isDangerousAoE = AbilityDatabase.IsDangerousAoE(attack);

                    if (CombatAPI.IsPointTargetAbility(attack))
                    {
                        var patternInfo = CombatAPI.GetPatternInfo(attack);
                        if (patternInfo == null || !patternInfo.IsValid) continue;

                        int castRange = CombatAPI.GetAbilityRangeInTiles(attack);
                        float patternRadius = patternInfo.Radius;
                        float effectiveRange;

                        bool canBeDirectionalPattern = patternInfo.CanBeDirectional;  // Ray/Cone/Sector

                        if (canBeDirectionalPattern)
                        {
                            effectiveRange = patternRadius;
                            Log.Analysis.Debug($"[Analyzer] {attack.Name}: Ray/Cone/Sector pattern, effective range={patternRadius:F0} tiles (not weapon range!)");
                        }
                        else if (castRange >= 1000)  // Unlimited range (Circle AOE)
                        {
                            effectiveRange = 10000f;
                            Log.Analysis.Debug($"[Analyzer] {attack.Name}: Unlimited range, AOE r={patternRadius:F0} tiles");
                        }
                        else
                        {
                            effectiveRange = castRange + patternRadius;
                        }

                        float dist = CombatCache.GetDistanceInTiles(unit, enemy);
                        if (dist > effectiveRange)
                        {
                            Log.Analysis.Debug($"[Analyzer] {attack.Name}: Too far ({dist:F1} > {effectiveRange:F1} tiles)");
                            continue;
                        }

                        if (!CombatHelpers.IsAttackSafeForTarget(attack, unit, enemy, situation.Allies))
                        {
                            Log.Analysis.Debug($"[Analyzer] Attack unsafe: {attack.Name} -> {enemy.CharacterName}");
                            continue;
                        }

                        if (!CombatAPI.IsAoEHeightInRange(attack, unit, enemy))
                        {
                            Log.Analysis.Debug($"[Analyzer] AOE height failed: {attack.Name} -> {enemy.CharacterName}");
                            continue;
                        }

                        if (isDangerousAoE && canBeDirectionalPattern
                            && attack.Blueprint != null && !attack.Blueprint.CanTargetEnemies
                            && castRange > 0)
                        {
                            var casterPos = unit.Position;
                            var toEnemy = enemy.Position - casterPos;
                            float distMeters = toEnemy.magnitude;
                            if (distMeters < 0.01f) continue;
                            var dirNorm = toEnemy / distMeters;

                            float clickRangeMeters = CombatAPI.TilesToMeters(castRange);
                            float targetDist = Math.Min(clickRangeMeters * 0.95f, distMeters);
                            var directionPoint = casterPos + dirNorm * targetDist;

                            string aoeReason;
                            if (!CombatAPI.CanUseAbilityOnPoint(attack, directionPoint, out aoeReason))
                            {
                                Log.Analysis.Debug($"[Analyzer] DangerousAoE direction failed: {attack.Name} -> {enemy.CharacterName} ({aoeReason})");
                                continue;
                            }
                        }
                        else
                        {
                            var pointTarget = new TargetWrapper(enemy.Position);
                            string aoeReason;
                            if (!CombatCache.CanUseAbilityOn(attack, pointTarget, out aoeReason))
                            {
                                Log.Analysis.Debug($"[Analyzer] AOE LOS failed: {attack.Name} -> {enemy.CharacterName} ({aoeReason})");
                                continue;
                            }
                        }

                        isHittable = true;
                        if (!isDangerousAoE) isHittableByNormal = true;
                        hittableBy = $"{attack.Name} (AOE r={patternInfo.Radius:F0})";
                        break;
                    }

                    string reason;
                    if (CombatCache.CanUseAbilityOn(attack, targetWrapper, out reason))
                    {
                        if (!CombatHelpers.IsAttackSafeForTarget(attack, unit, enemy, situation.Allies))
                        {
                            Log.Analysis.Debug($"[Analyzer] Attack unsafe: {attack.Name} -> {enemy.CharacterName}");
                            continue;
                        }
                        isHittable = true;
                        if (!isDangerousAoE) isHittableByNormal = true;
                        hittableBy = attack.Name;
                        break;
                    }
                    else
                    {
                        float distTiles = CombatCache.GetDistanceInTiles(unit, enemy);
                        float rangeTiles = CombatAPI.GetAbilityRangeInTiles(attack);
                        Log.Analysis.Debug($"[Analyzer] CanUse failed: {attack.Name} -> {enemy.CharacterName} ({reason}), dist={distTiles:F1} tiles, range={rangeTiles:F0} tiles");
                    }
                }

                if (isHittable)
                {
                    situation.HittableEnemies.Add(enemy);
                    if (isHittableByNormal) normalHittableCount++;
                    Log.Analysis.Debug($"[Analyzer] {enemy.CharacterName} hittable by {hittableBy}{(isHittableByNormal ? "" : " (DangerousAoE only)")}");
                }
            }

            if (situation.RangePreference == RangePreference.PreferMelee)
            {
                situation.MeleeHittableEnemies.Clear();
                for (int i = 0; i < situation.HittableEnemies.Count; i++)
                    situation.MeleeHittableEnemies.Add(situation.HittableEnemies[i]);
            }

            if (situation.HittableEnemies.Count == 0 && situation.Enemies?.Count > 0)
            {
                Log.Analysis.Debug($"[Analyzer] No hittable enemies! (total={situation.Enemies.Count}, attacks={attacks?.Count ?? 0})");

                var allAttacks = CombatAPI.GetAvailableAbilities(unit)
                    .Where(a => a.Blueprint?.CanTargetEnemies == true || a.Weapon != null)
                    .Where(a => !AbilityDatabase.IsReload(a))
                    .Where(a => !AbilityDatabase.IsTurnEnding(a))
                    .Where(a => !AbilityDatabase.IsHealing(a))
                    .Where(a => !AbilityDatabase.IsGapCloser(a))
                    .Where(a => !AbilityDatabase.IsMarker(a))
                    .Where(a => {
                        var timing = AbilityDatabase.GetTiming(a);
                        return timing != AbilityTiming.PreCombatBuff &&
                               timing != AbilityTiming.PreAttackBuff &&
                               timing != AbilityTiming.PositionalBuff &&
                               timing != AbilityTiming.Debuff;
                    })
                    .ToList();

                if (allAttacks.Count > attacks?.Count)
                {
                    Log.Analysis.Info($"[Analyzer] ★ RangeFilter fallback: trying {allAttacks.Count} unfiltered attacks");

                    foreach (var enemy in situation.Enemies)
                    {
                        if (enemy == null || enemy.LifeState.IsDead) continue;
                        if (situation.HittableEnemies.Contains(enemy)) continue;
                        if (CombatAPI.IsTargetOffLimits(enemy, unit)) continue;

                        var targetWrapper = new TargetWrapper(enemy);

                        foreach (var attack in allAttacks)
                        {
                            if (attack == null) continue;
                            if (CombatHelpers.ShouldExcludeFromAttack(attack, isInThreatArea)) continue;

                            string reason;
                            if (CombatCache.CanUseAbilityOn(attack, targetWrapper, out reason))
                            {
                                if (!CombatHelpers.IsAttackSafeForTarget(attack, unit, enemy, situation.Allies))
                                    continue;

                                if (CombatAPI.IsPointTargetAbility(attack) && !CombatAPI.IsAoEHeightInRange(attack, unit, enemy))
                                {
                                    Log.Analysis.Debug($"[Analyzer] Fallback AOE height failed: {attack.Name} -> {enemy.CharacterName}");
                                    continue;
                                }

                                situation.HittableEnemies.Add(enemy);
                                if (!AbilityDatabase.IsDangerousAoE(attack)) normalHittableCount++;
                                Log.Analysis.Debug($"[Analyzer] {enemy.CharacterName} hittable by {attack.Name} (fallback)");

                                if (!situation.AvailableAttacks.Contains(attack))
                                {
                                    situation.AvailableAttacks.Add(attack);
                                    Log.Analysis.Info($"[Analyzer] Added fallback attack: {attack.Name}");
                                }
                                break;
                            }
                        }
                    }

                    if (situation.HittableEnemies.Count > 0)
                    {
                        Log.Analysis.Info($"[Analyzer] Fallback success! Hittable: {situation.HittableEnemies.Count}/{situation.Enemies.Count}");
                    }
                }
            }
            else
            {
                Log.Analysis.Debug($"[Analyzer] Hittable: {situation.HittableEnemies.Count}/{situation.Enemies?.Count ?? 0}");
            }

            situation.NormalHittableCount = normalHittableCount;

            var role = situation.CharacterSettings?.Role ?? AIRole.Auto;
            var effectiveRole = role == AIRole.Auto ? AIRole.DPS : role;
            situation.BestTarget = situation.HittableEnemies.Count > 0
                ? TargetScorer.SelectBestEnemy(situation.HittableEnemies, situation, effectiveRole)
                : NearestAllowedEnemy(situation, unit);

            situation.PrimaryAttack = SelectPrimaryAttack(situation, unit);

            if (situation.BestTarget != null && situation.PrimaryAttack != null)
            {
                situation.CanKillBestTarget = CombatAPI.CanKillInOneHit(situation.PrimaryAttack, situation.BestTarget);
            }

            ComputeBypassGateScores(situation, effectiveRole);

            // Class and character rules (Characters/): e.g. the Zealot's Ardour and Unchained Punishment gates.
            Characters.CharacterLayer.OnSituation(situation);
        }

        /// <summary>Nearest living enemy this unit may attack or walk to (CombatAPI.IsTargetOffLimits); null if none.</summary>
        public static BaseUnitEntity NearestAllowedEnemy(Situation situation, BaseUnitEntity unit)
        {
            if (situation.NearestEnemy == null || !CombatAPI.IsTargetOffLimits(situation.NearestEnemy, unit))
                return situation.NearestEnemy;
            return CollectionHelper.MinByWhere(situation.Enemies,
                e => e != null && !e.LifeState.IsDead && !CombatAPI.IsTargetOffLimits(e, unit),
                e => CombatCache.GetDistance(unit, e));
        }

        private static void ComputeBypassGateScores(Situation situation, AIRole effectiveRole)
        {
            if (situation.Enemies == null || situation.HittableEnemies == null) return;
            if (situation.HittableEnemies.Count == 0) return;
            if (situation.Enemies.Count == situation.HittableEnemies.Count) return;

            float bestH = float.MinValue;
            foreach (var e in situation.HittableEnemies)
            {
                if (e == null || e.LifeState.IsDead) continue;
                float s = TargetScorer.ScoreEnemy(e, situation, effectiveRole);
                if (s > bestH) bestH = s;
            }

            float bestN = float.MinValue;
            BaseUnitEntity bestNu = null;
            foreach (var e in situation.Enemies)
            {
                if (e == null || e.LifeState.IsDead) continue;
                if (situation.HittableEnemies.Contains(e)) continue;
                float s = TargetScorer.ScoreEnemy(e, situation, effectiveRole);
                if (s > bestN) { bestN = s; bestNu = e; }
            }

            situation.BestHittableScore = bestH;
            situation.BestNonHittableScore = bestN;
            situation.BestNonHittableEnemy = bestNu;
        }

        private static float ComputeAvgAllyDistanceToNearestEnemy(
            System.Collections.Generic.List<BaseUnitEntity> allies,
            System.Collections.Generic.List<BaseUnitEntity> enemies,
            BaseUnitEntity self)
        {
            if (allies == null || allies.Count == 0 || enemies == null || enemies.Count == 0)
                return 0f;

            float sum = 0f;
            int count = 0;
            foreach (var ally in allies)
            {
                if (ally == null || ally == self || ally.LifeState.IsDead) continue;
                float minDist = float.MaxValue;
                foreach (var enemy in enemies)
                {
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    float d = CombatCache.GetDistance(ally, enemy);
                    if (d < minDist) minDist = d;
                }
                if (minDist < float.MaxValue)
                {
                    sum += minDist;
                    count++;
                }
            }

            return count > 0 ? sum / count : 0f;
        }

        private void AnalyzePosition(Situation situation, BaseUnitEntity unit, TurnState turnState)
        {
            string unitId = unit.UniqueId;
            int currentRound = turnState?.CombatRound ?? -1;
            bool isContinuation = turnState != null && turnState.ActionCount > 0
                                  && unitId == _cachedMapUnitId
                                  && currentRound == _cachedMapRound
                                  && _cachedAvgValid;

            if (isContinuation)
            {
                situation.AvgAllyDistanceToNearestEnemy = _cachedAvgAllyDistToEnemy;
                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[Analyzer] Continuation turn — reusing cached formation (avgAllyDist={_cachedAvgAllyDistToEnemy:F1}m)");
            }
            else
            {
                situation.AvgAllyDistanceToNearestEnemy = ComputeAvgAllyDistanceToNearestEnemy(situation.Allies, situation.Enemies, unit);

                _cachedMapUnitId = unitId;
                _cachedMapRound = currentRound;
                _cachedAvgAllyDistToEnemy = situation.AvgAllyDistanceToNearestEnemy;
                _cachedAvgValid = true;

                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[Analyzer] Formation: avgAllyDistToNearestEnemy={situation.AvgAllyDistanceToNearestEnemy:F1}m");
            }

            bool usePrediction = situation.CharacterSettings?.UsePredictiveMovement ?? true;
            if (!usePrediction)
            {
                situation.PredictedMoves = null;
                _cachedPredictedMoves = null;
            }
            else if (isContinuation && _cachedPredictedMoves != null)
            {
                situation.PredictedMoves = _cachedPredictedMoves;
            }
            else
            {
                situation.PredictedMoves = PredictedEnemyMoves.Compute(situation.Enemies);
                _cachedPredictedMoves = situation.PredictedMoves;
            }

            CompanionAI_v3.GameInterface.MovementAPI.SetPredictedMoves(situation.PredictedMoves);

            situation.IsInDanger = CombatAPI.ShouldRetreat(
                unit,
                situation.RangePreference,
                situation.NearestEnemyDistanceTiles,
                situation.MinSafeDistance);

            situation.IsInDamagingAoE = CombatAPI.IsUnitInDamagingAoE(unit);
            if (situation.IsInDamagingAoE)
            {
                Log.Analysis.Info($"[Analyzer] ★ {unit.CharacterName}: Standing in DAMAGING AoE! Evacuation needed.");
            }

            if (CombatAPI.HasPsychicAbilities(unit) && CombatAPI.IsUnitInPsychicNullZone(unit))
            {
                situation.IsInPsychicNullZone = true;
                Log.Analysis.Info($"[Analyzer] ★ {unit.CharacterName}: In PSYCHIC NULL ZONE! All psychic abilities blocked. Evacuation needed.");
            }

            situation.NeedsReposition = !situation.HasHittableEnemies && situation.HasLivingEnemies && situation.CurrentMP > 0;

            if (situation.NearestEnemy != null)
            {
                try
                {
                    var unitNode = unit.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                    var enemyNode = situation.NearestEnemy.Position.GetNearestNodeXZ() as CustomGridNodeBase;
                    if (unitNode != null && enemyNode != null)
                    {
                        var los = LosCalculations.GetWarhammerLos(
                            enemyNode, situation.NearestEnemy.SizeRect,
                            unitNode, unit.SizeRect);
                        situation.HasCover = los.CoverType != LosCalculations.CoverType.None;
                    }
                }
                catch { }
            }

        }

        private void AnalyzeAbilities(Situation situation, BaseUnitEntity unit)
        {
            var allAbilities = CombatAPI.GetAvailableAbilities(unit);

            Log.Analysis.Debug($"[Analyzer] {unit.CharacterName}: Analyzing {allAbilities.Count} abilities");

            foreach (var ability in allAbilities)
            {
                if (CombatAPI.IsPsychicAbility(ability) && !CombatAPI.IsPsychicSafeToUse(ability))
                {
                    Log.Analysis.Debug($"[Analyzer] Blocked psychic {CombatAPI.GetAbilityDisplayName(ability)}: Veil too high ({CombatAPI.GetVeilThickness()})");
                    continue;
                }

                if (CombatAPI.IsSelfDamageBlockedAtHP(ability, situation.HPPercent))
                {
                    Log.Analysis.Info($"[Analyzer] Blocked self-damage {CombatAPI.GetAbilityDisplayName(ability)}: HP {situation.HPPercent:F0}% < threshold {CombatAPI.GetSelfDamageHPThreshold(ability):F0}%");
                    continue;
                }

                var timing = AbilityDatabase.GetTiming(ability);

                var bp = ability.Blueprint;
                float aoERadius = CombatAPI.GetAoERadius(ability);
                string rangeInfo = bp?.Range.ToString() ?? "Unknown";
                if (aoERadius > 0)
                    rangeInfo += $" (AOE r={aoERadius:F0} tiles)";

                Data.BlueprintCache.CacheAbility(ability);
                string guid = bp?.AssetGuid?.ToString() ?? "null";
                Log.Analysis.Debug($"[Analyzer] Ability: {CombatAPI.GetAbilityDisplayName(ability)} [{guid}] -> Timing={timing}, " +
                    $"CanTargetSelf={bp?.CanTargetSelf}, CanTargetFriends={bp?.CanTargetFriends}, " +
                    $"CanTargetEnemies={bp?.CanTargetEnemies}, CanTargetPoint={bp?.CanTargetPoint}, " +
                    $"Range={rangeInfo}, Weapon={ability.Weapon != null}");

                switch (timing)
                {
                    case AbilityTiming.Reload:
                        if (situation.ReloadAbility == null)
                            situation.ReloadAbility = ability;
                        break;

                    case AbilityTiming.Healing:
                        situation.AvailableHeals.Add(ability);
                        break;

                    case AbilityTiming.SelfDamage:
                        {
                            float hpThreshold = AbilityDatabase.GetHPThreshold(ability);
                            if (hpThreshold > 0 && situation.HPPercent < hpThreshold)
                            {
                                Log.Analysis.Debug($"[Analyzer] Blocked SelfDamage {CombatAPI.GetAbilityDisplayName(ability)}: HP {situation.HPPercent:F0}% < threshold {hpThreshold}%");
                                break;
                            }
                            if (!AllyStateCache.HasBuff(unit, ability))
                            {
                                situation.AvailableBuffs.Add(ability);
                                Log.Analysis.Debug($"[Analyzer] SelfDamage available: {CombatAPI.GetAbilityDisplayName(ability)} (HP={situation.HPPercent:F0}% >= {hpThreshold}%)");
                            }
                        }
                        break;

                    case AbilityTiming.PreCombatBuff:
                    case AbilityTiming.PreAttackBuff:
                        {
                            float hpThreshold = AbilityDatabase.GetHPThreshold(ability);
                            if (hpThreshold > 0 && situation.HPPercent < hpThreshold)
                            {
                                Log.Analysis.Debug($"[Analyzer] Blocked {timing} {CombatAPI.GetAbilityDisplayName(ability)}: HP {situation.HPPercent:F0}% < threshold {hpThreshold}%");
                                break;
                            }
                            if (!AllyStateCache.HasBuff(unit, ability))
                            {
                                situation.AvailableBuffs.Add(ability);
                                if (timing == AbilityTiming.PreCombatBuff)
                                {
                                    bool isDef = AbilityDatabase.IsDefensiveBuff(ability);
                                    bool isOff = AbilityDatabase.IsOffensiveBuff(ability);
                                    string buffType = isDef && isOff ? "Mixed"
                                        : isDef ? "Defensive" : isOff ? "Offensive" : "Unclassified";
                                    Log.Analysis.Debug($"[Analyzer] BuffClassify: {CombatAPI.GetAbilityDisplayName(ability)} → {buffType}");
                                }
                            }
                        }
                        break;

                    case AbilityTiming.PostFirstAction:
                        situation.PostFirstActionAbilities.Add(ability);
                        if (AbilityDatabase.IsRunAndGun(ability) && situation.RunAndGunAbility == null)
                        {
                            situation.RunAndGunAbility = ability;
                        }
                        if (situation.MPBuffAbility == null && !AbilityDatabase.IsRunAndGun(ability))
                        {
                            float mpRec = CombatAPI.GetAbilityMPRecovery(ability);
                            if (mpRec > 0f)
                            {
                                situation.MPBuffAbility = ability;
                                situation.MPBuffExpectedRecovery = mpRec;
                            }
                        }
                        break;

                    case AbilityTiming.Debuff:
                        situation.AvailableDebuffs.Add(ability);
                        break;

                    case AbilityTiming.PositionalBuff:
                        if (Data.BlueprintCache.IsMultiTarget(ability))
                        {
                            Log.Analysis.Debug($"[Analyzer] Excluded MultiTarget from PositionalBuff: {CombatAPI.GetAbilityDisplayName(ability)}");
                            break;
                        }
                        situation.AvailablePositionalBuffs.Add(ability);
                        break;

                    case AbilityTiming.Stratagem:
                        situation.AvailableStratagems.Add(ability);
                        break;

                    case AbilityTiming.Marker:
                        {
                            float hpThreshold = AbilityDatabase.GetHPThreshold(ability);
                            if (hpThreshold > 0 && situation.HPPercent < hpThreshold)
                            {
                                Log.Analysis.Debug($"[Analyzer] Blocked Marker {CombatAPI.GetAbilityDisplayName(ability)}: HP {situation.HPPercent:F0}% < threshold {hpThreshold}%");
                                break;
                            }
                            situation.AvailableMarkers.Add(ability);
                            Log.Analysis.Debug($"[Analyzer] Marker available: {CombatAPI.GetAbilityDisplayName(ability)}");
                        }
                        break;

                    case AbilityTiming.DOTIntensify:
                    case AbilityTiming.ChainEffect:
                        situation.AvailableSpecialAbilities.Add(ability);
                        situation.AvailableAttacks.Add(ability);
                        Log.Analysis.Debug($"[Analyzer] Special attack added: {CombatAPI.GetAbilityDisplayName(ability)} (Timing={timing})");
                        break;

                    // HeroicAct, DesperateMeasure, Taunt, RighteousFury -> AvailableBuffs
                    case AbilityTiming.HeroicAct:
                    case AbilityTiming.DesperateMeasure:
                    case AbilityTiming.Taunt:
                    case AbilityTiming.RighteousFury:
                        situation.AvailableBuffs.Add(ability);
                        break;

                    case AbilityTiming.TurnEnding:
                        {
                            float hpThreshold = AbilityDatabase.GetHPThreshold(ability);
                            if (hpThreshold > 0 && situation.HPPercent < hpThreshold)
                            {
                                Log.Analysis.Debug($"[Analyzer] Blocked TurnEnding {CombatAPI.GetAbilityDisplayName(ability)}: HP {situation.HPPercent:F0}% < threshold {hpThreshold}%");
                                break;
                            }
                            situation.AvailableBuffs.Add(ability);
                        }
                        break;

                    // Finisher, GapCloser -> AvailableAttacks
                    case AbilityTiming.Finisher:
                        situation.AvailableAttacks.Add(ability);
                        break;

                    case AbilityTiming.GapCloser:
                        if (Data.BlueprintCache.IsMultiTarget(ability))
                        {
                            Log.Analysis.Debug($"[Analyzer] Excluded MultiTarget ability (component): {CombatAPI.GetAbilityDisplayName(ability)}");
                            break;
                        }
                        if (FamiliarAbilities.IsMultiTargetFamiliarAbility(ability))
                        {
                            Log.Analysis.Debug($"[Analyzer] Excluded MultiTarget familiar ability: {CombatAPI.GetAbilityDisplayName(ability)}");
                            break;
                        }
                        situation.AvailableAttacks.Add(ability);
                        break;

                    case AbilityTiming.FamiliarOnly:
                        Log.Analysis.Debug($"[Analyzer] FamiliarOnly ability skipped: {CombatAPI.GetAbilityDisplayName(ability)}");
                        break;

                    case AbilityTiming.ManualOnly:
                    case AbilityTiming.DrawbackGated:
                        break;

                    case AbilityTiming.DangerousAoE:
                        Log.Analysis.Debug($"[Analyzer] DangerousAoE: {CombatAPI.GetAbilityDisplayName(ability)} - added with caution");
                        situation.AvailableAttacks.Add(ability);
                        break;

                    case AbilityTiming.Emergency:
                        situation.AvailableHeals.Add(ability);
                        break;

                    case AbilityTiming.CrowdControl:
                        situation.AvailableDebuffs.Add(ability);
                        Log.Analysis.Debug($"[Analyzer] CrowdControl: {CombatAPI.GetAbilityDisplayName(ability)} -> Debuffs");
                        break;

                    case AbilityTiming.Grenade:
                        situation.AvailableAttacks.Add(ability);
                        Log.Analysis.Debug($"[Analyzer] Grenade: {CombatAPI.GetAbilityDisplayName(ability)} -> Attacks");
                        break;

                    default:
                        if (IsAttackAbility(ability, situation.RangePreference))
                        {
                            if (Data.BlueprintCache.IsMultiTarget(ability))
                            {
                                Log.Analysis.Debug($"[Analyzer] Excluded MultiTarget from default attacks: {CombatAPI.GetAbilityDisplayName(ability)}");
                                break;
                            }
                            situation.AvailableAttacks.Add(ability);
                        }
                        else
                        {
                            if (bp != null && bp.CanTargetFriends == true
                                && bp.EffectOnAlly == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityEffectOnUnit.Helpful)
                            {
                                situation.AvailableBuffs.Add(ability);
                                Log.Analysis.Debug($"[Analyzer] Default->Buff (ally-helpful): {CombatAPI.GetAbilityDisplayName(ability)}");
                            }
                            else if (bp != null && bp.CanTargetSelf == true && bp.CanTargetEnemies != true
                                     && bp.EffectOnAlly == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityEffectOnUnit.Helpful)
                            {
                                situation.AvailableBuffs.Add(ability);
                                Log.Analysis.Debug($"[Analyzer] Default->Buff (self-helpful): {CombatAPI.GetAbilityDisplayName(ability)}");
                            }
                            else
                            {
                                Log.Analysis.Debug($"[Analyzer] ★ UNCLASSIFIED DROPPED: {CombatAPI.GetAbilityDisplayName(ability)} [{guid}] " +
                                    $"Timing={timing}, TargetEnemy={bp?.CanTargetEnemies}, " +
                                    $"TargetFriend={bp?.CanTargetFriends}, TargetSelf={bp?.CanTargetSelf}, " +
                                    $"EffectOnAlly={bp?.EffectOnAlly}, EffectOnEnemy={bp?.EffectOnEnemy}");
                            }
                        }
                        break;
                }
            }

            var gapClosers = situation.AvailableAttacks
                .Where(a => AbilityDatabase.IsGapCloser(a))
                .ToList();

            situation.AvailableAttacks = CombatHelpers.FilterAbilitiesByRangePreference(
                situation.AvailableAttacks, situation.RangePreference);

            if (situation.RangePreference == RangePreference.PreferRanged
                && !situation.HasRangedWeapon
                && situation.AvailableAttacks.Count == 0
                && _f9WarnedUnits.Add(unit.UniqueId))
            {
                Log.Analysis.Warn($"[Analyzer] {unit.CharacterName}: RangePreference=PreferRanged but no ranged weapon, so no weapon attacks are planned (abilities still used). Set Adaptive/PreferMelee to allow melee weapon attacks.");
            }

            foreach (var gc in gapClosers)
            {
                if (!situation.AvailableAttacks.Contains(gc))
                {
                    situation.AvailableAttacks.Add(gc);
                    Log.Analysis.Debug($"[Analyzer] Restored GapCloser after filter: {gc.Name}");
                }
            }

            situation.BestBuff = SelectBestBuff(situation.AvailableBuffs, situation);

            foreach (var attack in situation.AvailableAttacks)
            {
                var category = CombatAPI.GetAttackCategory(attack);

                bool isAoE = false;
                switch (category)
                {
                    case Data.AttackCategory.AoE:      // Point AoE, Pattern, Self-AoE
                    case Data.AttackCategory.Burst:
                    case Data.AttackCategory.Scatter:
                        isAoE = true;
                        break;
                }

                if (!isAoE)
                {
                    if (CombatAPI.IsPointTargetAbility(attack))
                        isAoE = true;
                    else if (AbilityDatabase.IsAoE(attack))
                        isAoE = true;
                    else if (CombatAPI.IsSelfTargetedAoEAttack(attack))
                        isAoE = true;
                    else if (CombatAPI.IsMeleeAoEAbility(attack))
                        isAoE = true;
                }

                if (isAoE)
                {
                    situation.AvailableAoEAttacks.Add(attack);
                }
            }

            foreach (var attack in situation.AvailableAttacks)
            {
                if (AbilityDatabase.IsGapCloser(attack))
                    situation.HasGapCloser = true;
                if (CombatAPI.IsSelfTargetedAoEAttack(attack))
                    situation.HasSelfAoE = true;
            }
            foreach (var buff in situation.AvailableBuffs)
            {
                if (AbilityDatabase.GetTiming(buff) == AbilityTiming.TurnEnding)
                    situation.HasTurnEndingAbility = true;
            }

            var finalGapClosers = situation.AvailableAttacks.Where(a => AbilityDatabase.IsGapCloser(a)).ToList();
            Log.Analysis.Info($"[Analyzer] {unit.CharacterName} abilities: " +
                $"Buffs={situation.AvailableBuffs.Count}, " +
                $"Heals={situation.AvailableHeals.Count}, " +
                $"Debuffs={situation.AvailableDebuffs.Count}, " +
                $"Attacks={situation.AvailableAttacks.Count}, " +
                $"AoE={situation.AvailableAoEAttacks.Count}, " +
                $"GapClosers={finalGapClosers.Count}, " +
                $"PositionalBuffs={situation.AvailablePositionalBuffs.Count}, " +
                $"Stratagems={situation.AvailableStratagems.Count}, " +
                $"Markers={situation.AvailableMarkers.Count}");

            if (situation.AvailableAoEAttacks.Count > 0)
            {
                foreach (var aoe in situation.AvailableAoEAttacks)
                {
                    var cat = CombatAPI.GetAttackCategory(aoe);
                    Log.Analysis.Debug($"[Analyzer]   AoE: {aoe.Name} (Category={cat})");
                }
            }

            if (finalGapClosers.Count > 0)
            {
                Log.Analysis.Info($"[Analyzer] GapClosers: {string.Join(", ", finalGapClosers.Select(g => g.Name))}");
            }

            if (situation.AvailableBuffs.Count > 0)
            {
                var buffNames = string.Join(", ", situation.AvailableBuffs.Select(b => b.Name));
                Log.Analysis.Debug($"[Analyzer] Available buffs: {buffNames}");
            }

            ComputeBlendedAttackRange(situation, unit);
        }

        private void ComputeBlendedAttackRange(Situation situation, BaseUnitEntity unit)
        {
            float minFiniteRange = float.MaxValue;
            int finiteCount = 0;
            bool isRangedUnit = situation.PrefersRanged;
            string shortestAbilityName = null;

            foreach (var attack in situation.AvailableAttacks)
            {
                if (attack == null) continue;
                if (AbilityDatabase.IsGapCloser(attack)) continue;
                if (AbilityDatabase.GetTiming(attack) == Data.AbilityTiming.Grenade) continue;

                float abilityRange;

                if (attack.Weapon != null)
                {
                    if (AbilityDatabase.IsDangerousAoE(attack))
                    {
                        var patternInfo = CombatAPI.GetPatternInfo(attack);
                        if (patternInfo != null && patternInfo.IsValid && patternInfo.Radius > 0)
                        {
                            abilityRange = patternInfo.Radius;
                        }
                        else
                        {
                            abilityRange = situation.WeaponRange.EffectiveRange;
                        }
                    }
                    else
                    {
                        abilityRange = situation.WeaponRange.EffectiveRange;
                    }
                }
                else if (CombatAPI.IsPointTargetAbility(attack))
                {
                    int castRange = CombatAPI.GetAbilityRangeInTiles(attack);
                    if (castRange >= 1000) continue;

                    var patternInfo = CombatAPI.GetPatternInfo(attack);
                    if (patternInfo != null && patternInfo.IsValid && patternInfo.CanBeDirectional)
                    {
                        abilityRange = patternInfo.Radius;
                    }
                    else
                    {
                        abilityRange = castRange;
                    }
                }
                else
                {
                    int castRange = CombatAPI.GetAbilityRangeInTiles(attack);
                    if (castRange >= 1000) continue;
                    if (castRange <= 0) continue;
                    abilityRange = castRange;
                }

                if (isRangedUnit && abilityRange <= 2f) continue;

                finiteCount++;
                if (abilityRange > 0 && abilityRange < minFiniteRange)
                {
                    minFiniteRange = abilityRange;
                    shortestAbilityName = attack.Name;
                }
            }

            if (finiteCount > 0 && minFiniteRange < float.MaxValue)
            {
                situation.BlendedAttackRange = minFiniteRange;
                if (Math.Abs(minFiniteRange - situation.WeaponRange.EffectiveRange) > 0.5f)
                {
                    Log.Analysis.Info($"[Analyzer] {unit.CharacterName}: BlendedAttackRange={minFiniteRange:F1} " +
                        $"(shortest: {shortestAbilityName}, weapon={situation.WeaponRange.EffectiveRange:F1}, " +
                        $"{finiteCount} finite-range attacks)");
                }
            }
        }

        private void CopyTurnState(Situation situation, TurnState turnState)
        {
            if (turnState == null) return;

            situation.HasPerformedFirstAction = turnState.HasPerformedFirstAction;
            situation.HasBuffedThisTurn = turnState.HasBuffedThisTurn;
            situation.HasAttackedThisTurn = turnState.HasAttackedThisTurn;
            situation.HasHealedThisTurn = turnState.HasHealedThisTurn;
            situation.HasReloadedThisTurn = turnState.HasReloadedThisTurn;
            situation.HasMovedThisTurn = turnState.HasMovedThisTurn;
            situation.HasEvacuatedThisTurn = turnState.HasEvacuatedThisTurn;  // F3
            situation.MoveCount = turnState.MoveCount;

            situation.AllowPostAttackMove = turnState.AllowPostAttackMove && !situation.HasHittableEnemies;

            situation.AllowChaseMove = turnState.AllowChaseMove && !situation.HasHittableEnemies && situation.CurrentMP > 0;

            situation.LastMoveOrigin = turnState.LastMoveOrigin;

            //
            if (turnState.HasPerformedFirstAction && situation.PrefersRanged)
            {
                if (situation.IsInDanger)
                {
                    Log.Analysis.Debug($"[Analyzer] Ranged character in danger (dist={situation.NearestEnemyDistance:F1}m < {situation.MinSafeDistance}m) - allowing reposition for retreat");
                }
                else if (situation.HasHittableEnemies || turnState.HasMovedThisTurn || situation.CurrentMP <= 0)
                {
                    situation.NeedsReposition = false;
                    situation.AllowChaseMove = false;
                    Log.Analysis.Debug($"[Analyzer] Ranged character: hittable={situation.HasHittableEnemies}, moved={turnState.HasMovedThisTurn}, MP={situation.CurrentMP:F1} - no reposition needed");
                }
                else
                {
                    Log.Analysis.Debug($"[Analyzer] Ranged character acted but no hittable targets and hasn't moved - allow reposition (NeedsReposition={situation.NeedsReposition}, MP={situation.CurrentMP:F1})");
                }
            }
        }

        private void AnalyzeFamiliar(Situation situation, BaseUnitEntity unit)
        {
            try
            {
                situation.IsFamiliarUnit = FamiliarAPI.IsFamiliar(unit);
                if (situation.IsFamiliarUnit)
                {
                    var master = FamiliarAPI.GetMaster(unit);
                    Log.Analysis.Debug($"[Analyzer] {unit.CharacterName}: Is Familiar (Master={master?.CharacterName ?? "None"})");
                    return;
                }

                situation.HasFamiliar = FamiliarAPI.HasFamiliar(unit);
                if (!situation.HasFamiliar)
                {
                    return;
                }

                situation.Familiar = FamiliarAPI.GetFamiliar(unit);
                situation.FamiliarType = FamiliarAPI.GetFamiliarType(unit);
                situation.FamiliarPosition = FamiliarAPI.GetFamiliarPosition(unit);

                if (situation.Familiar == null || !situation.FamiliarType.HasValue)
                {
                    situation.HasFamiliar = false;
                    return;
                }

                if (!FamiliarAPI.IsFamiliarConscious(unit))
                {
                    Log.Analysis.Debug($"[Analyzer] {unit.CharacterName}: Familiar {FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType)} is unconscious");
                    situation.FamiliarAbilities = FamiliarAbilities.CollectFamiliarAbilities(unit, situation.FamiliarType.Value)
                        .Where(a => FamiliarAbilities.IsReactivateAbility(a))
                        .ToList();
                    return;
                }

                situation.FamiliarAbilities = FamiliarAbilities.CollectFamiliarAbilities(
                    unit, situation.FamiliarType.Value);

                float relocateRangeMeters = 0f;
                var relocateAbility = situation.FamiliarAbilities
                    .FirstOrDefault(a => FamiliarAbilities.IsRelocateAbility(a, situation.FamiliarType));
                if (relocateAbility != null)
                {
                    int rangeTiles = GameInterface.CombatAPI.GetAbilityRangeInTiles(relocateAbility);
                    relocateRangeMeters = rangeTiles * CombatAPI.GridCellSize;
                    Log.Analysis.Debug($"[Analyzer] Relocate range: {rangeTiles} tiles ({relocateRangeMeters:F1}m)");
                }

                if (situation.FamiliarType == PetType.Raven || situation.FamiliarType == PetType.ServoskullSwarm)
                {
                    AllyStateCache.Refresh(unit, situation.Allies);
                }

                float familiarEffectRadius = FamiliarPositioner.EFFECT_RADIUS_TILES;
                float minAoE = float.MaxValue;
                for (int i = 0; i < situation.FamiliarAbilities.Count; i++)
                {
                    var fa = situation.FamiliarAbilities[i];
                    if (FamiliarAbilities.IsRelocateAbility(fa)) continue;
                    float r = CombatAPI.GetAoERadius(fa);
                    if (r > 0 && r < minAoE) minAoE = r;
                }
                bool isRaven = situation.FamiliarType == PetType.Raven;
                bool isServo = situation.FamiliarType == PetType.ServoskullSwarm;
                if (isRaven || isServo)
                {
                    for (int i = 0; i < situation.AvailableBuffs.Count; i++)
                    {
                        var buff = situation.AvailableBuffs[i];
                        if (isRaven && !FamiliarAbilities.IsWarpRelayTarget(buff)) continue;
                        if (isServo && !FamiliarAbilities.IsExtrapolationTarget(buff)) continue;
                        float r = CombatAPI.GetAoERadius(buff);
                        if (r > 0 && r < minAoE) minAoE = r;
                    }
                    if (isRaven && situation.AvailableDebuffs != null)
                    {
                        for (int i = 0; i < situation.AvailableDebuffs.Count; i++)
                        {
                            if (!FamiliarAbilities.IsWarpRelayTarget(situation.AvailableDebuffs[i])) continue;
                            float r = CombatAPI.GetAoERadius(situation.AvailableDebuffs[i]);
                            if (r > 0 && r < minAoE) minAoE = r;
                        }
                    }
                    if (isRaven && situation.AvailableAttacks != null)
                    {
                        for (int i = 0; i < situation.AvailableAttacks.Count; i++)
                        {
                            var atk = situation.AvailableAttacks[i];
                            if (!FamiliarAbilities.IsWarpRelayTarget(atk)) continue;
                            if (atk.Blueprint?.CanTargetEnemies != true) continue;
                            float r = CombatAPI.GetAoERadius(atk);
                            if (r > 0 && r < minAoE) minAoE = r;
                        }
                    }
                }
                if (minAoE < float.MaxValue)
                {
                    familiarEffectRadius = Math.Max(minAoE, FamiliarPositioner.EFFECT_RADIUS_TILES);
                    Log.Analysis.Debug($"[Analyzer] Familiar effect radius: {familiarEffectRadius} tiles (min AoE={minAoE}, aura={FamiliarPositioner.EFFECT_RADIUS_TILES})");
                }
                situation.FamiliarEffectRadius = familiarEffectRadius;

                situation.OptimalFamiliarPosition = FamiliarPositioner.FindOptimalPosition(
                    unit,
                    situation.FamiliarType.Value,
                    situation.Allies,
                    situation.Enemies,
                    relocateRangeMeters,
                    familiarEffectRadius);

                var validAllies = situation.Allies?.Where(a => a != null && a.IsConscious && !FamiliarAPI.IsFamiliar(a)).ToList()
                    ?? new List<BaseUnitEntity>();
                var validEnemies = situation.Enemies?.Where(e => e != null && e.IsConscious).ToList()
                    ?? new List<BaseUnitEntity>();
                int currentAlliesInRange = FamiliarAPI.CountAlliesInRadius(
                    situation.FamiliarPosition, familiarEffectRadius, validAllies);
                int currentEnemiesInRange = FamiliarAPI.CountEnemiesInRadius(
                    situation.FamiliarPosition, familiarEffectRadius, validEnemies);

                float currentDist = Vector3.Distance(
                    situation.FamiliarPosition,
                    situation.OptimalFamiliarPosition.Position);
                situation.NeedsFamiliarRelocate = FamiliarPositioner.ShouldRelocate(
                    situation.Familiar,
                    situation.OptimalFamiliarPosition,
                    currentDist,
                    currentAlliesInRange,
                    currentEnemiesInRange);

                if (situation.NeedsFamiliarRelocate)
                {
                    if (relocateAbility == null)
                    {
                        situation.NeedsFamiliarRelocate = false;
                        Log.Analysis.Debug($"[Analyzer] NeedsFamiliarRelocate=false: No relocate ability found");
                    }
                    else
                    {
                        var unavailableReasons = relocateAbility.GetUnavailabilityReasons();
                        if (unavailableReasons != null && unavailableReasons.Any())
                        {
                            situation.NeedsFamiliarRelocate = false;
                            string reasons = string.Join(", ", unavailableReasons);
                            Log.Analysis.Debug($"[Analyzer] NeedsFamiliarRelocate=false: Relocate unavailable ({reasons})");
                        }
                    }
                }

                var typeName = FamiliarAPI.GetFamiliarTypeName(situation.FamiliarType);
                Log.Analysis.Info($"[Analyzer] {unit.CharacterName}: Has {typeName}, " +
                    $"Optimal=({situation.OptimalFamiliarPosition.AlliesInRange} allies, {situation.OptimalFamiliarPosition.EnemiesInRange} enemies), " +
                    $"NeedsRelocate={situation.NeedsFamiliarRelocate}, " +
                    $"FamiliarAbilities={situation.FamiliarAbilities.Count}");
            }
            catch (Exception ex)
            {
                Log.Analysis.Error(ex, $"[Analyzer] AnalyzeFamiliar error");
                situation.HasFamiliar = false;
            }
        }

        #endregion

        #region Helper Methods

        // private BaseUnitEntity SelectBestTarget(Situation situation, BaseUnitEntity unit) { ... }

        private bool IsAttackAbility(AbilityData ability, RangePreference preference)
        {
            if (ability == null) return false;

            if (AbilityDatabase.IsMarker(ability)) return false;

            if (AbilityDatabase.IsDebuff(ability)) return false;

            if (CombatAPI.IsPointTargetAbility(ability))
            {
                try
                {
                    var targetType = CombatAPI.GetAoETargetType(ability);
                    if (targetType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy ||
                        targetType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Any)
                    {
                        if (ability.Blueprint?.EffectOnEnemy == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityEffectOnUnit.Harmful)
                        {
                            Log.Analysis.Debug($"[Analyzer] Point AOE attack detected: {CombatAPI.GetAbilityDisplayName(ability)}");
                            return true;
                        }
                    }
                }
                catch (Exception ex) { Log.Analysis.Debug($"[Analyzer] {ex.Message}"); }
            }

            if (ability.Weapon != null)
            {
                if (AbilityDatabase.IsReload(ability)) return false;

                if (preference == RangePreference.PreferRanged)
                {
                    if (ability.IsMelee) return false;
                }
                else if (preference == RangePreference.PreferMelee)
                {
                    if (!ability.IsMelee) return false;
                }

                return true;
            }

            try
            {
                return ability.Blueprint?.CanTargetEnemies == true;
            }
            catch { return false; }
        }

        private AbilityData SelectPrimaryAttack(Situation situation, BaseUnitEntity unit)
        {
            var attacks = situation.AvailableAttacks;
            if (attacks == null || attacks.Count == 0) return null;

            var bestTarget = situation.BestTarget;

            return CollectionHelper.MinByWhere(attacks,
                a => a.Weapon != null,
                a => CombatHelpers.GetAttackPriority(a, unit, bestTarget, situation.Enemies, situation.Allies) * 1000f
                    + CombatAPI.GetAbilityAPCost(a));
        }

        private AbilityData SelectBestBuff(List<AbilityData> buffs, Situation situation)
        {
            if (buffs == null || buffs.Count == 0) return null;

            return UtilityScorer.SelectBestBuff(buffs, situation);
        }

        private float EstimateDamage(BaseUnitEntity unit)
        {
            int level = unit?.Progression?.CharacterLevel ?? 10;
            return level * 3f + 15f;
        }

        #endregion
    }
}
