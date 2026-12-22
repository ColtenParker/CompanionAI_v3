using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.Blueprints;                    // GetComponent extension
using Kingmaker.Blueprints.Root;              // ProgressionRoot (Archetype)
using Kingmaker.Controllers.TurnBased;        // Initiative (IsExtraTurn)
using Kingmaker.EntitySystem;                  // EntityHelper.DistanceToInCells (GetDistance)
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats.Base;      // StatType
using Kingmaker.RuleSystem;                   // Rulebook
using Kingmaker.RuleSystem.Rules;             // RuleCalculateDodgeChance, RuleCalculateParryChance
using Kingmaker.UnitLogic.Abilities;          // AbilityData
using Kingmaker.UnitLogic.Abilities.Components;  // AbilityDeliverChain, TargetType
using Kingmaker.UnitLogic.Mechanics.Actions;     // ContextActionCastSpell
using Kingmaker.UnitLogic.Progression.Paths;  // BlueprintCareerPath (Archetype)
using Kingmaker.UnitLogic.Squads;             // PartSquadExtension.GetSquadOptional (IsExtraTurn)
using Kingmaker.View.Covers;                  // LosCalculations.CoverType
using Pathfinding;                             // GraphNode (EnemyMoveCache)
using Kingmaker.Pathfinding;                   // CustomGridNodeBase (Vector3Position)
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Unit State

        public static float GetHPPercent(BaseUnitEntity unit)
        {
            if (unit == null) return 0f;
            try
            {
                int current = GetActualHP(unit);
                int max = GetActualMaxHP(unit);
                if (max <= 0) return 100f;
                return (float)current / max * 100f;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetHPPercent failed for {unit?.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        public static float GetCurrentAP(BaseUnitEntity unit)
        {
            if (unit == null) return 0f;
            try
            {
                return unit.CombatState?.ActionPointsYellow ?? 0f;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetCurrentAP failed for {unit?.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        public static float GetCurrentMP(BaseUnitEntity unit)
        {
            if (unit == null) return 0f;
            try
            {
                return unit.CombatState?.ActionPointsBlue ?? 0f;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetCurrentMP failed for {unit?.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        public static float GetNextTurnMP(BaseUnitEntity unit)
        {
            if (unit == null) return 0f;
            try
            {
                var initialAP = unit.CombatState?.WarhammerInitialAPBlue;
                if (initialAP != null) return (float)initialAP.ModifiedValue;
                if (unit.Blueprint != null) return (float)unit.Blueprint.WarhammerInitialAPBlue;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetNextTurnMP failed for {unit?.CharacterName}: {ex.Message}");
            }
            return GetCurrentMP(unit);
        }

        private static readonly Dictionary<BaseUnitEntity, int> _enemyThreatRangeCache
            = new Dictionary<BaseUnitEntity, int>();

        public static void ClearEnemyThreatRangeCache() => _enemyThreatRangeCache.Clear();

        public static int GetEnemyThreatRangeInTiles(BaseUnitEntity enemy)
        {
            if (enemy == null) return 0;

            if (_enemyThreatRangeCache.TryGetValue(enemy, out int cached))
                return cached;

            int learnedRange = 0;
            try
            {
                var dataStorage = Kingmaker.Game.Instance?.Player?.AiCollectedDataStorage;
                if (dataStorage != null)
                {
                    var unitData = dataStorage[enemy];
                    if (unitData != null && unitData.AttackDataCollection != null)
                        learnedRange = unitData.AttackDataCollection.GetThreatRange();
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Warn($"[CombatAPI] GetEnemyThreatRange learned failed for {enemy?.CharacterName}: {ex.Message}");
            }

            int weaponRange = 0;
            try
            {
                var weapon = enemy.GetFirstWeapon();
                if (weapon != null && weapon.Blueprint != null)
                    weaponRange = weapon.Blueprint.AttackRange;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Warn($"[CombatAPI] GetEnemyThreatRange weapon failed for {enemy?.CharacterName}: {ex.Message}");
            }

            int result = System.Math.Max(learnedRange, weaponRange);
            _enemyThreatRangeCache[enemy] = result;
            return result;
        }

        /// <summary>
        /// How surely the enemy can attack targetPos on its next turn: 1 when it can from where it stands or from a cell
        /// it reaches with little movement, 0.5 when only its full movement brings targetPos into its threat range, else 0.
        /// EnemyMoveCache holds the game's AiConsideredMoveVariants: cells the enemy reaches with 2 movement points only
        /// (AsyncTaskNodeInitializeDecisionContext.AsyncUpdateEnemyMoveVariants, thinned beyond 2), not its whole reach.
        /// So a miss there falls through to the movement-point estimate instead of meaning "out of reach".
        /// </summary>
        public static float GetEnemyTurnThreatScore(BaseUnitEntity enemy, UnityEngine.Vector3 targetPos)
        {
            if (enemy == null) return 0f;
            int threatRange = GetEnemyThreatRangeInTiles(enemy);

            var moveVariants = EnemyMoveCache.Get(enemy);
            if (moveVariants != null && moveVariants.Count > 0)
            {
                foreach (var node in moveVariants)
                {
                    if (node == null) continue;
                    UnityEngine.Vector3 nodePos;
                    if (node is Kingmaker.Pathfinding.CustomGridNodeBase custom)
                        nodePos = custom.Vector3Position;
                    else
                        nodePos = (UnityEngine.Vector3)node.position;

                    float dist = GetDistanceInTiles(targetPos, nodePos);
                    if (dist <= threatRange) return 1.0f;
                }
            }

            float maxMP = GetNextTurnMP(enemy);
            float costPerCell = 1f;
            try
            {
                if (enemy.Blueprint != null)
                    costPerCell = enemy.Blueprint.WarhammerMovementApPerCell;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] GetEnemyTurnThreatScore stat read failed for {enemy?.CharacterName}");
            }

            int reachTiles = (int)(maxMP / UnityEngine.Mathf.Max(1f, costPerCell));
            int distCells = (int)System.Math.Ceiling(GetDistanceInTiles(targetPos, enemy));
            if (distCells <= threatRange) return 1.0f;
            if (distCells <= threatRange + reachTiles) return 0.5f;
            return 0f;
        }

        private static System.Reflection.FieldInfo _priorityTargetsField;
        private static bool _priorityTargetsFieldLookupAttempted;

        /// <summary>
        ///
        /// </summary>
        public static bool IsPriorityTargetFor(BaseUnitEntity target, BaseUnitEntity attacker)
        {
            if (target == null || attacker == null) return false;

            try
            {
                var priorityPart = attacker.GetOptional<Kingmaker.UnitLogic.Parts.UnitPartPriorityTarget>();
                if (priorityPart == null) return false;

                if (!_priorityTargetsFieldLookupAttempted)
                {
                    _priorityTargetsFieldLookupAttempted = true;
                    _priorityTargetsField = typeof(Kingmaker.UnitLogic.Parts.UnitPartPriorityTarget)
                        .GetField("m_PriorityTargets",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (_priorityTargetsField == null)
                    {
                        Log.Engine.Warn("[CombatAPI] IsPriorityTargetFor: m_PriorityTargets field not found via reflection. Priority target detection disabled.");
                    }
                }

                if (_priorityTargetsField == null) return false;

                var typedList = _priorityTargetsField.GetValue(priorityPart)
                    as System.Collections.Generic.List<Kingmaker.EntitySystem.EntityFactRef<Kingmaker.UnitLogic.Buffs.Buff>>;
                if (typedList == null) return false;

                foreach (var entityFactRef in typedList)
                {
                    var buff = entityFactRef.Fact;
                    if (buff?.Owner == target) return true;
                }
            }
            catch (System.Exception ex)
            {
                if (Main.IsDebugEnabled)
                    Log.Engine.Warn($"[CombatAPI] IsPriorityTargetFor reflection failed: {ex.Message}");
            }

            return false;
        }

        public static bool CanMove(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try { return unit.State.CanMove; }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanMove failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static bool CanAct(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try { return unit.State.CanActInTurnBased; }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] CanAct failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static string GetAbilityDisplayName(AbilityData ability)
        {
            if (ability == null) return "null";
            try
            {
                var name = ability.Name;
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch { }

            try
            {
                var bp = ability.Blueprint;
                return bp?.name ?? "Unknown";
            }
            catch
            {
                return "Unknown";
            }
        }

        public static bool IsExtraTurn(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                if (unit.Initiative == null) return false;

                if (unit.IsInSquad)
                {
                    var squadPart = unit.GetSquadOptional();
                    var squad = squadPart?.Squad;
                    return squad?.Initiative != null && squad.Initiative.InterruptingOrder > 0;
                }

                return unit.Initiative.InterruptingOrder > 0;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsExtraTurn failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static bool IsCommandQueueEmpty(BaseUnitEntity unit)
        {
            if (unit == null) return true;
            try
            {
                return unit.Commands.Empty;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsCommandQueueEmpty failed for {unit?.CharacterName}");
                return true;
            }
        }

        /// <summary>
        /// Commands.Empty && CanActInTurnBased
        /// </summary>
        public static bool IsReadyForNextAction(BaseUnitEntity unit)
        {
            if (unit == null) return false;
            try
            {
                return unit.Commands.Empty && unit.State.CanActInTurnBased;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsReadyForNextAction failed for {unit?.CharacterName}");
                return false;
            }
        }

        public static float GetDistance(BaseUnitEntity from, BaseUnitEntity to)
        {
            if (from == null || to == null) return float.MaxValue;
            try
            {
                return (float)from.DistanceToInCells(to) * GridCellSize;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetDistance failed");
                return float.MaxValue;
            }
        }

        #endregion

        #region Unit Lists

        public static List<BaseUnitEntity> GetEnemies(BaseUnitEntity unit)
        {
            var enemies = new List<BaseUnitEntity>();
            if (unit == null) return enemies;

            try
            {
                var allUnits = Game.Instance?.State?.AllBaseAwakeUnits;
                if (allUnits == null) return enemies;

                bool inTurnBasedCombat = Game.Instance?.TurnController?.TurnBasedModeActive == true;
                int skippedNonCombat = 0;

                foreach (var other in allUnits)
                {
                    if (other == null || other == unit) continue;
                    if (other.LifeState.IsDead) continue;

                    if (inTurnBasedCombat && !other.IsInCombat)
                    {
                        skippedNonCombat++;
                        continue;
                    }

                    bool isEnemy = (unit.IsPlayerFaction && other.IsPlayerEnemy) ||
                                   (!unit.IsPlayerFaction && !other.IsPlayerEnemy);

                    if (isEnemy)
                    {
                        enemies.Add(other);
                    }
                }

                if (Main.IsDebugEnabled) Log.Engine.Debug($"[CombatAPI] GetEnemies: {enemies.Count} enemies (filtered {skippedNonCombat} non-combat units)");
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetEnemies error");
            }

            return enemies;
        }

        public static List<BaseUnitEntity> GetAllies(BaseUnitEntity unit)
        {
            var allies = new List<BaseUnitEntity>();
            if (unit == null) return allies;

            try
            {
                var allUnits = Game.Instance?.State?.AllBaseAwakeUnits;
                if (allUnits == null) return allies;

                foreach (var other in allUnits)
                {
                    if (other == null || other == unit) continue;
                    if (other.LifeState.IsDead) continue;

                    bool isAlly = unit.IsPlayerFaction == other.IsPlayerFaction;

                    if (isAlly)
                    {
                        allies.Add(other);
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] GetAllies error");
            }

            return allies;
        }

        #endregion

        #region Unit Stat Query API (v3.26.0)


        public static int GetStatValue(BaseUnitEntity unit, StatType stat)
        {
            try
            {
                return unit?.GetStatOptional(stat)?.ModifiedValue ?? 0;
            }
            catch { return 0; }
        }

        /// <summary>
        /// The unit's armor absorption as the game computes it (worn armor plus every armor bonus from features,
        /// buffs and army traits such as natural armor or Warp Creature), via the same rule the game's tooltip uses.
        /// </summary>
        public static int GetArmorAbsorption(BaseUnitEntity unit) => CalculateArmor(unit)?.ResultAbsorption ?? 0;

        /// <summary>The unit's armor deflection as the game computes it; see <see cref="GetArmorAbsorption"/>.</summary>
        public static int GetDeflection(BaseUnitEntity unit) => CalculateArmor(unit)?.ResultDeflection ?? 0;

        private static RuleCalculateStatsArmor CalculateArmor(BaseUnitEntity unit)
        {
            if (unit == null) return null;
            try
            {
                return Rulebook.Trigger(new RuleCalculateStatsArmor(unit));
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] Armor calculation failed for {unit.CharacterName}");
                return null;
            }
        }

        public static float EstimateCCResistance(BaseUnitEntity target)
        {
            try
            {
                int tgh = GetStatValue(target, StatType.WarhammerToughness);
                int wp = GetStatValue(target, StatType.WarhammerWillpower);
                int dominantStat = Math.Max(tgh, wp);
                float resistance = Math.Min(95f, 30f + dominantStat);
                return resistance;
            }
            catch { return 50f; }
        }

        #endregion

        #region Dodge/Parry Estimation (v3.26.0)


        public static int EstimateDodgeChance(BaseUnitEntity target, BaseUnitEntity attacker, AbilityData ability)
        {
            try
            {
                var targetUnit = target as UnitEntity;
                if (targetUnit == null) return 0;

                var dodgeRule = new RuleCalculateDodgeChance(
                    targetUnit,
                    attacker,
                    ability,
                    LosCalculations.CoverType.None,
                    0            // burstIndex
                );
                Rulebook.Trigger(dodgeRule);
                return dodgeRule.Result;
            }
            catch
            {
                return EstimateDodgeFromStats(target, attacker);
            }
        }

        private static int EstimateDodgeFromStats(BaseUnitEntity target, BaseUnitEntity attacker)
        {
            int targetAgi = GetStatValue(target, StatType.WarhammerAgility);
            int attackerPer = attacker != null ? GetStatValue(attacker, StatType.WarhammerPerception) : 0;
            int dodge = 30 + targetAgi - attackerPer / 2;
            return Math.Max(0, Math.Min(95, dodge));
        }

        public static int EstimateParryChance(BaseUnitEntity target, BaseUnitEntity attacker, AbilityData ability)
        {
            try
            {
                if (ability == null || !ability.IsMelee) return 0;

                var targetUnit = target as UnitEntity;
                if (targetUnit == null) return 0;

                var parryRule = new RuleCalculateParryChance(
                    targetUnit,
                    attacker,    // MechanicEntity
                    ability,
                    0,           // resultSuperiorityNumber
                    false,       // isRangedParry
                    0            // attackerWeaponSkillOverride
                );
                Rulebook.Trigger(parryRule);
                return parryRule.Result;  // 0-95
            }
            catch
            {
                return EstimateParryFromStats(target, attacker, ability);
            }
        }

        private static int EstimateParryFromStats(BaseUnitEntity target, BaseUnitEntity attacker, AbilityData ability)
        {
            if (ability == null || !ability.IsMelee) return 0;
            int targetWS = GetStatValue(target, StatType.WarhammerWeaponSkill);
            int attackerWS = attacker != null ? GetStatValue(attacker, StatType.WarhammerWeaponSkill) : 0;
            int parry = 20 + targetWS - attackerWS;
            return Math.Max(0, Math.Min(95, parry));
        }

        private static int CalculateEffectiveHitChance(int rawHitChance, int dodgeChance, int parryChance)
        {
            float effective = rawHitChance / 100f;
            effective *= (1f - dodgeChance / 100f);
            effective *= (1f - parryChance / 100f);
            return Math.Max(1, Math.Min(95, (int)(effective * 100f)));
        }

        #endregion

        #region Archetype Detection API (v3.28.0)


        public enum UnitArchetype
        {
            Unknown, Officer, Operative, ArchMilitant,
            Soldier, Assassin, Psyker, Navigator
        }

        private static readonly Dictionary<string, UnitArchetype> _archetypeCache = new Dictionary<string, UnitArchetype>();

        public static void ClearArchetypeCache() => _archetypeCache.Clear();

        public static UnitArchetype DetectArchetype(BaseUnitEntity unit)
        {
            if (unit == null) return UnitArchetype.Unknown;

            string unitId = unit.UniqueId;
            if (_archetypeCache.TryGetValue(unitId, out var cached))
                return cached;

            try
            {
                var progression = ProgressionRoot.Instance;
                if (progression == null)
                {
                    _archetypeCache[unitId] = UnitArchetype.Unknown;
                    return UnitArchetype.Unknown;
                }

                BlueprintCareerPath bestPath = null;
                int maxRank = 0;

                foreach (var cp in progression.CareerPaths)
                {
                    if (cp == null) continue;
                    int rank = unit.Progression.GetPathRank(cp);
                    if (rank > maxRank)
                    {
                        maxRank = rank;
                        bestPath = cp;
                    }
                }

                UnitArchetype result = UnitArchetype.Unknown;
                if (bestPath != null)
                {
                    string pathName = bestPath.name?.ToLowerInvariant() ?? "";
                    if (pathName.Contains("officer")) result = UnitArchetype.Officer;
                    else if (pathName.Contains("operative")) result = UnitArchetype.Operative;
                    else if (pathName.Contains("militant")) result = UnitArchetype.ArchMilitant;
                    else if (pathName.Contains("soldier")) result = UnitArchetype.Soldier;
                    else if (pathName.Contains("assassin")) result = UnitArchetype.Assassin;
                    else if (pathName.Contains("psyker")) result = UnitArchetype.Psyker;
                    else if (pathName.Contains("navigator")) result = UnitArchetype.Navigator;

                    if (Main.IsDebugEnabled && result != UnitArchetype.Unknown)
                        Log.Engine.Debug($"[CombatAPI] DetectArchetype({unit.CharacterName}): {result} (path={bestPath.name}, rank={maxRank})");
                }

                _archetypeCache[unitId] = result;
                return result;
            }
            catch
            {
                _archetypeCache[unitId] = UnitArchetype.Unknown;
                return UnitArchetype.Unknown;
            }
        }

        #endregion

        #region Chain-Trigger Weapon Detection (v3.117.30)

        /// <summary>
        ///
        ///   AbilityData.AdditionalEffects (yields BlueprintAbilityAdditionalEffect — weapon.OnHitActions + weaponAbility.OnHitActions)
        ///   → BlueprintAbilityAdditionalEffect.OnHitActions.Actions (ActionList)
        ///   → BlueprintAbility.GetComponent&lt;AbilityDeliverChain&gt;() — chain delivery
        ///
        ///
        /// </summary>
        private static readonly HashSet<string> _loggedChainAbilities = new HashSet<string>();
        private static readonly HashSet<string> _loggedNonChainSpells = new HashSet<string>();

        public static bool TryGetWeaponOnHitChain(
            AbilityData ability,
            out int radius, out TargetType targetType, out int maxChain)
        {
            radius = 0;
            targetType = TargetType.Enemy;
            maxChain = 0;

            if (ability == null) return false;

            try
            {
                foreach (var addEffect in ability.AdditionalEffects)
                {
                    if (addEffect?.OnHitActions?.Actions == null) continue;

                    foreach (var action in addEffect.OnHitActions.Actions)
                    {
                        var castSpell = action as ContextActionCastSpell;
                        if (castSpell?.Spell == null) continue;

                        var chain = castSpell.Spell.GetComponent<AbilityDeliverChain>();
                        if (chain != null)
                        {
                            radius = chain.Radius;
                            targetType = chain.TargetType;
                            try
                            {
                                int countVal = chain.TargetsCount?.Value ?? 0;
                                maxChain = countVal > 0 ? countVal : 4;
                            }
                            catch { maxChain = 4; }

                            if (Main.IsDebugEnabled)
                            {
                                string key = ability.Blueprint?.AssetGuid?.ToString() ?? ability.Name;
                                if (_loggedChainAbilities.Add(key))
                                    Log.Engine.Debug($"[ChainDetect] DeliverChain: {ability.Name} → {castSpell.Spell.name} (radius={radius}, type={targetType}, max={maxChain})");
                            }
                            return true;
                        }

                        var trail = castSpell.Spell.GetComponent<AbilityTargetsInPatternTrail>();
                        if (trail != null)
                        {
                            int trailRadius = 0;
                            try { trailRadius = trail.Pattern?.Radius ?? 0; } catch { }
                            radius = trailRadius > 0 ? trailRadius : 5;
                            targetType = trail.Targets;
                            maxChain = 99;

                            if (Main.IsDebugEnabled)
                            {
                                string key = ability.Blueprint?.AssetGuid?.ToString() ?? ability.Name;
                                if (_loggedChainAbilities.Add(key))
                                    Log.Engine.Debug($"[ChainDetect] PatternTrail: {ability.Name} → {castSpell.Spell.name} (radius={radius}, type={targetType})");
                            }
                            return true;
                        }

                        if (Main.IsDebugEnabled)
                        {
                            string spellKey = castSpell.Spell.AssetGuid?.ToString() ?? castSpell.Spell.name;
                            if (_loggedNonChainSpells.Add(spellKey))
                            {
                                var spellComps = castSpell.Spell.ComponentsArray;
                                string compNames = spellComps == null ? "(null)" : string.Join(",", spellComps.Select(c => c?.GetType().Name ?? "null"));
                                Log.Engine.Debug($"[ChainDetect] non-chain spell '{castSpell.Spell.name}' components: [{compNames}]");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Warn($"[CombatAPI] TryGetWeaponOnHitChain failed for {ability?.Name}: {ex.Message}");
            }

            return false;
        }

        public static TargetType? GetRelayRedirectTargetType(AbilityData ability)
        {
            try
            {
                var redirect = ability?.Blueprint?.GetComponent<AbilityRedirect>();
                return redirect != null ? redirect.RedirectTargetType : (TargetType?)null;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[CombatAPI] GetRelayRedirectTargetType failed for {ability?.Name}");
                return null;
            }
        }

        public static bool IsRelayRedirectEnemyOnly(AbilityData ability)
            => GetRelayRedirectTargetType(ability) == TargetType.Enemy;

        public static string GetRelayRedirectTypeName(AbilityData ability)
            => GetRelayRedirectTargetType(ability)?.ToString() ?? "none/point-AoE";

        /// <summary>
        ///
        ///   FeatureCountableFlag → bool implicit cast (count > 0 = active)
        ///
        /// </summary>
        public static bool IsImmuneToFriendlyFire(BaseUnitEntity unit)
        {
            if (unit?.Features == null) return false;
            try
            {
                if ((bool)unit.Features.AutoDodgeFriendlyFire) return true;
                if ((bool)unit.Features.AutoDodge) return true;
                return false;
            }
            catch { return false; }
        }

        private static readonly HashSet<string> _arcInsulationBuffGuids = new HashSet<string>
        {
            "b8b7d40d3471498dbe991ee1003894ec",  // LiturgyOfInsulation_Buff (Adept passive)
        };

        /// <summary>
        ///
        /// </summary>
        public static bool HasArcInsulationBuff(BaseUnitEntity caster)
        {
            if (caster?.Buffs == null) return false;
            try
            {
                foreach (var buff in caster.Buffs)
                {
                    string guid = buff?.Blueprint?.AssetGuid?.ToString();
                    if (guid != null && _arcInsulationBuffGuids.Contains(guid))
                        return true;
                }
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Warn($"[CombatAPI] HasArcInsulationBuff failed for {caster?.CharacterName}: {ex.Message}");
            }
            return false;
        }

        #endregion
    }
}
