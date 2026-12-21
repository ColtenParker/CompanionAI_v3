using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;      // AbilityDatabase.IsHeroicAct
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;  // AIRole, SC
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    /// <summary>
    ///
    /// </summary>
    public class TeamBlackboard
    {
        #region Singleton

        private static TeamBlackboard _instance;
        public static TeamBlackboard Instance => _instance ??= new TeamBlackboard();

        private TeamBlackboard() { }

        #endregion

        #region Fields

        private readonly Dictionary<string, Situation> _unitSituations = new Dictionary<string, Situation>();

        private readonly Dictionary<string, TurnPlan> _unitPlans = new Dictionary<string, TurnPlan>();

        private int _currentRound = -1;

        #endregion

        #region Kill/Damage Tracking

        private int _roundKillCount = 0;

        private float _roundDamageDealt = 0f;

        private float _roundDamageTaken = 0f;

        private int _combatKillCount = 0;

        private float _combatDamageDealt = 0f;

        public float KillMomentum { get; private set; } = 0f;

        public float DamageRatio { get; private set; } = 0.5f;

        #endregion

        #region Action Reservation System

        private readonly HashSet<string> _reservedTauntTargets = new HashSet<string>();

        private readonly HashSet<string> _reservedHealTargets = new HashSet<string>();

        #endregion

        #region Position Reservation System

        private readonly List<UnityEngine.Vector3> _reservedMovePositions = new List<UnityEngine.Vector3>(6);

        #endregion

        #region Round Action Tracking

        private readonly HashSet<string> _actedThisRound = new HashSet<string>();

        #endregion

        #region Target Inertia

        private readonly Dictionary<string, BaseUnitEntity> _previousTargets = new Dictionary<string, BaseUnitEntity>();

        #endregion

        #region

        private readonly Dictionary<string, string> _mastiffApprehendTargets = new Dictionary<string, string>();

        public void SetMastiffApprehendTarget(string masterId, string targetId)
        {
            if (string.IsNullOrEmpty(masterId) || string.IsNullOrEmpty(targetId)) return;
            _mastiffApprehendTargets[masterId] = targetId;
            Log.Engine.Debug($"[TeamBlackboard] Mastiff Apprehend target set: {targetId}");
        }

        public string GetMastiffApprehendTarget(string masterId)
        {
            if (string.IsNullOrEmpty(masterId)) return null;
            return _mastiffApprehendTargets.TryGetValue(masterId, out var targetId) ? targetId : null;
        }

        public void ClearMastiffApprehendTarget(string masterId)
        {
            if (string.IsNullOrEmpty(masterId)) return;
            if (_mastiffApprehendTargets.Remove(masterId))
                Log.Engine.Debug($"[TeamBlackboard] Mastiff Apprehend target cleared for {masterId}");
        }

        #endregion

        #region Team Tactical State

        public BaseUnitEntity SharedTarget { get; private set; }

        public float AverageAllyHP { get; private set; }

        public int LowHPAlliesCount { get; private set; }

        public int CriticalHPAlliesCount { get; private set; }

        public TacticalSignal CurrentTactic { get; private set; } = TacticalSignal.Attack;

        public float TeamConfidence { get; private set; } = 0.5f;

        public ConfidenceState GetConfidenceState()
        {
            if (TeamConfidence > 0.8f) return ConfidenceState.Heroic;
            if (TeamConfidence > 0.6f) return ConfidenceState.Confident;
            if (TeamConfidence > 0.4f) return ConfidenceState.Neutral;
            if (TeamConfidence > 0.2f) return ConfidenceState.Worried;
            return ConfidenceState.Panicked;
        }

        public bool IsCombatActive { get; private set; }

        public Planning.LLM.CommanderDirective CommanderDirective { get; set; }

        private int _lastCommanderRound = -1;

        private int _cmdSnapshotEnemyCount;
        private int _cmdSnapshotFocusTargetAlive; // 1=alive, 0=dead/none
        private bool _cmdSnapshotAllyCritical;

        public string TacticalMemoryContext { get; set; }

        public bool NeedsCommanderUpdate(int currentRound, Analysis.Situation situation)
        {
            if (_lastCommanderRound < currentRound) return true;

            if (CommanderDirective == null) return true;

            if (situation == null) return false;

            if (CommanderDirective.FocusTarget >= 0 && _cmdSnapshotFocusTargetAlive == 1)
            {
                if (situation.Enemies != null
                    && CommanderDirective.FocusTarget < situation.Enemies.Count)
                {
                    var focusEnemy = situation.Enemies[CommanderDirective.FocusTarget];
                    if (focusEnemy == null || focusEnemy.LifeState.IsDead)
                        return true;
                }
            }

            if (!_cmdSnapshotAllyCritical && CriticalHPAlliesCount > 0) return true;

            return false;
        }

        public void SetCommanderDirective(Planning.LLM.CommanderDirective directive, int round, Analysis.Situation situation)
        {
            CommanderDirective = directive;
            _lastCommanderRound = round;

            _cmdSnapshotAllyCritical = CriticalHPAlliesCount > 0;
            _cmdSnapshotEnemyCount = 0;
            _cmdSnapshotFocusTargetAlive = 0;

            if (situation?.Enemies != null)
            {
                for (int i = 0; i < situation.Enemies.Count; i++)
                {
                    if (situation.Enemies[i] != null && !situation.Enemies[i].LifeState.IsDead)
                        _cmdSnapshotEnemyCount++;
                }

                if (directive != null && directive.FocusTarget >= 0
                    && directive.FocusTarget < situation.Enemies.Count)
                {
                    var ft = situation.Enemies[directive.FocusTarget];
                    if (ft != null && !ft.LifeState.IsDead)
                        _cmdSnapshotFocusTargetAlive = 1;
                }
            }
        }

        #endregion

        #region Combat Lifecycle

        public void InitializeCombat()
        {
            Clear();
            IsCombatActive = true;
            _currentRound = 1;
            Log.Engine.Info("[TeamBlackboard] Combat initialized");
        }

        public void Clear()
        {
            _unitSituations.Clear();
            _planMomentum.Clear();
            _unitPlans.Clear();
            SharedTarget = null;
            AverageAllyHP = 100f;
            LowHPAlliesCount = 0;
            CriticalHPAlliesCount = 0;
            CurrentTactic = TacticalSignal.Attack;
            TeamConfidence = 0.5f;
            IsCombatActive = false;
            _currentRound = -1;

            _roundKillCount = 0;
            _roundDamageDealt = 0f;
            _roundDamageTaken = 0f;
            _combatKillCount = 0;
            _combatDamageDealt = 0f;
            KillMomentum = 0f;
            DamageRatio = 0.5f;

            ClearReservations();

            _actedThisRound.Clear();

            _previousTargets.Clear();

            _mastiffApprehendTargets.Clear();

            CommanderDirective = null;
            _lastCommanderRound = -1;
            _cmdSnapshotEnemyCount = 0;
            _cmdSnapshotFocusTargetAlive = 0;
            _cmdSnapshotAllyCritical = false;
            TacticalMemoryContext = null;

            Log.Engine.Debug("[TeamBlackboard] Cleared");
        }

        public void OnRoundStart(int roundNumber)
        {
            if (_currentRound > 0)
            {
                KillMomentum = Math.Min(1f, _roundKillCount * 0.25f);
                Log.Engine.Debug($"[TeamBlackboard] Round {_currentRound} end: Kills={_roundKillCount}, Momentum={KillMomentum:F2}");
            }

            float totalDamage = _combatDamageDealt + _roundDamageTaken + 1f; // +1 to avoid div/0
            DamageRatio = _combatDamageDealt / totalDamage;

            _currentRound = roundNumber;
            _roundKillCount = 0;
            _roundDamageDealt = 0f;
            _roundDamageTaken = 0f;

            ClearReservations();

            ClearActedThisRound();

            Log.Engine.Info($"[TeamBlackboard] Round {roundNumber} started. Combat kills={_combatKillCount}, DmgRatio={DamageRatio:F2}");
        }

        public void RecordKill(BaseUnitEntity enemy)
        {
            if (enemy == null) return;

            _roundKillCount++;
            _combatKillCount++;

            KillMomentum = Math.Min(1f, KillMomentum + 0.15f);

            Log.Engine.Info($"[TeamBlackboard] Kill recorded: {enemy.CharacterName}. Round kills={_roundKillCount}, Momentum={KillMomentum:F2}");

            UpdateTeamAssessment();
        }

        public void RecordDamageDealt(float damage)
        {
            if (damage <= 0) return;

            _roundDamageDealt += damage;
            _combatDamageDealt += damage;

            Log.Engine.Debug($"[TeamBlackboard] Damage dealt: {damage:F0}. Round total={_roundDamageDealt:F0}");
        }

        public void RecordDamageTaken(float damage)
        {
            if (damage <= 0) return;

            _roundDamageTaken += damage;

            Log.Engine.Debug($"[TeamBlackboard] Damage taken: {damage:F0}. Round total={_roundDamageTaken:F0}");
        }

        #endregion

        #region Registration Methods

        public void RegisterUnitSituation(string unitId, Situation situation)
        {
            if (string.IsNullOrEmpty(unitId) || situation == null) return;

            _unitSituations[unitId] = situation;
            Log.Engine.Debug($"[TeamBlackboard] Registered situation for {situation.Unit?.CharacterName}");
        }

        public void RegisterUnitPlan(string unitId, TurnPlan plan)
        {
            if (string.IsNullOrEmpty(unitId) || plan == null) return;

            _unitPlans[unitId] = plan;

            UpdateTeamAssessment();

            Log.Engine.Debug($"[TeamBlackboard] Registered plan for {unitId}, Tactic={CurrentTactic}");
        }

        #endregion

        #region Team Assessment

        public void UpdateTeamAssessment()
        {
            if (_unitSituations.Count == 0) return;

            CalculateTeamHP();

            DetermineSharedTarget();

            DetermineTacticalSignal();

            CalculateConfidence();

            Log.Engine.Debug($"[TeamBlackboard] Team: AvgHP={AverageAllyHP:F0}%, " +
                $"LowHP={LowHPAlliesCount}, Critical={CriticalHPAlliesCount}, " +
                $"Tactic={CurrentTactic}, Confidence={TeamConfidence:F2} ({GetConfidenceState()}), Target={SharedTarget?.CharacterName ?? "None"}");
        }

        private void CalculateTeamHP()
        {
            float totalHP = 0f;
            int allyCount = 0;
            int lowHPCount = 0;
            int criticalCount = 0;

            foreach (var kvp in _unitSituations)
            {
                var situation = kvp.Value;
                // Snapshots date from each unit's own last turn: read HP live, leave the fallen out
                if (situation?.Unit == null || !situation.Unit.IsConscious) continue;

                float hp = CombatAPI.GetHPPercent(situation.Unit);
                totalHP += hp;
                allyCount++;

                if (hp < 50f) lowHPCount++;
                if (hp < 30f) criticalCount++;
            }

            AverageAllyHP = allyCount > 0 ? totalHP / allyCount : 100f;
            LowHPAlliesCount = lowHPCount;
            CriticalHPAlliesCount = criticalCount;
        }

        private void DetermineSharedTarget()
        {
            var targetCounts = new Dictionary<BaseUnitEntity, int>();

            foreach (var kvp in _unitSituations)
            {
                var target = kvp.Value?.BestTarget;
                if (target == null || target.LifeState.IsDead) continue;

                if (!targetCounts.ContainsKey(target))
                    targetCounts[target] = 0;
                targetCounts[target]++;
            }

            if (targetCounts.Count == 0)
            {
                SharedTarget = null;
                return;
            }

            SharedTarget = targetCounts
                .OrderByDescending(kvp => kvp.Value)
                .ThenBy(kvp => CombatCache.GetHPPercent(kvp.Key))
                .First().Key;
        }

        private void DetermineTacticalSignal()
        {

            if (AverageAllyHP >= 60f && LowHPAlliesCount <= 1)
            {
                CurrentTactic = TacticalSignal.Attack;
            }
            else if (AverageAllyHP >= 40f && CriticalHPAlliesCount <= 1)
            {
                CurrentTactic = TacticalSignal.Defend;
            }
            else
            {
                CurrentTactic = TacticalSignal.Retreat;
            }
        }

        /// <summary>
        /// Confidence = AllyHP(30%) + EnemyDamage(25%) + NumberAdvantage(20%) + KillMomentum(15%) + DamageRatio(10%)
        /// </summary>
        private void CalculateConfidence()
        {
            if (_unitSituations.Count == 0)
            {
                TeamConfidence = 0.5f;
                return;
            }

            float allyHPFactor = AverageAllyHP / 100f;

            float avgEnemyHP = GetAverageEnemyHP();
            float enemyDamageFactor = (100f - avgEnemyHP) / 100f;

            int allyCount = _unitSituations.Count;
            int enemyCount = GetTotalEnemyCount();
            float numberFactor = Math.Min(1f, Math.Max(0f, (float)allyCount / (enemyCount + 0.1f) * 0.5f));

            float momentumFactor = KillMomentum;

            float damageRatioFactor = DamageRatio;

            TeamConfidence = Math.Min(1f, Math.Max(0f,
                allyHPFactor * 0.30f +
                enemyDamageFactor * 0.25f +
                numberFactor * 0.20f +
                momentumFactor * 0.15f +
                damageRatioFactor * 0.10f
            ));

            Log.Engine.Debug($"[TeamBlackboard] Confidence={TeamConfidence:F2} ({GetConfidenceState()}) " +
                $"(AllyHP={allyHPFactor:F2}, EnemyDmg={enemyDamageFactor:F2}, Numbers={numberFactor:F2}, " +
                $"Momentum={momentumFactor:F2}, DmgRatio={damageRatioFactor:F2})");
        }

        private float GetAverageEnemyHP()
        {
            var enemies = _unitSituations.Values
                .Where(s => s?.Enemies != null && s.Enemies.Count > 0)
                .SelectMany(s => s.Enemies)
                .Where(e => e != null && !e.LifeState.IsDead)
                .Distinct()
                .ToList();

            if (enemies.Count == 0) return 50f;
            return enemies.Average(e => CombatCache.GetHPPercent(e));
        }

        private int GetTotalEnemyCount()
        {
            return _unitSituations.Values
                .Where(s => s?.Enemies != null && s.Enemies.Count > 0)
                .SelectMany(s => s.Enemies)
                .Where(e => e != null && !e.LifeState.IsDead)
                .Distinct()
                .Count();
        }

        #endregion

        #region Query Methods

        public Situation GetUnitSituation(string unitId)
        {
            return _unitSituations.TryGetValue(unitId, out var situation) ? situation : null;
        }

        public TurnPlan GetUnitPlan(string unitId)
        {
            return _unitPlans.TryGetValue(unitId, out var plan) ? plan : null;
        }

        public bool HasActiveHealer()
        {
            foreach (var kvp in _unitSituations)
            {
                var situation = kvp.Value;
                if (situation?.AvailableHeals?.Count > 0 && situation.HPPercent > 30f)
                    return true;
            }
            return false;
        }

        public BaseUnitEntity GetMostWoundedAlly()
        {
            BaseUnitEntity mostWounded = null;
            float lowestHP = float.MaxValue;

            foreach (var kvp in _unitSituations)
            {
                var situation = kvp.Value;
                if (situation?.Unit == null || !situation.Unit.IsConscious) continue;

                float hp = CombatAPI.GetHPPercent(situation.Unit);
                if (hp < lowestHP)
                {
                    lowestHP = hp;
                    mostWounded = situation.Unit;
                }
            }

            return mostWounded;
        }

        public int CountAlliesTargeting(BaseUnitEntity enemy)
        {
            if (enemy == null) return 0;

            int count = 0;
            foreach (var kvp in _unitSituations)
            {
                if (kvp.Value?.BestTarget == enemy)
                    count++;
            }
            return count;
        }

        public void SetSharedTarget(BaseUnitEntity target)
        {
            if (target == null || target.LifeState.IsDead) return;
            SharedTarget = target;
            Log.Engine.Info($"[TeamBlackboard] Shared target set: {target.CharacterName}");
        }

        #endregion

        #region Round Action Tracking API

        public void RecordUnitActed(BaseUnitEntity unit)
        {
            if (unit == null) return;

            string id = unit.UniqueId ?? unit.CharacterName ?? "unknown";
            if (_actedThisRound.Add(id))
            {
                Log.Engine.Info($"[Blackboard] ★ Unit acted this round: {unit.CharacterName}");
            }
        }

        public bool HasActedThisRound(BaseUnitEntity unit)
        {
            if (unit == null) return false;

            try
            {
                bool acted = unit.Initiative?.ActedThisRound ?? false;

                if (acted)
                {
                    Log.Engine.Debug($"[Blackboard] Unit already acted this round (Game API): {unit.CharacterName}");
                }

                return acted;
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[Blackboard] Initiative API failed, using fallback");
                string id = unit.UniqueId ?? unit.CharacterName ?? "unknown";
                return _actedThisRound.Contains(id);
            }
        }

        private void ClearActedThisRound()
        {
            int count = _actedThisRound.Count;
            _actedThisRound.Clear();

            if (count > 0)
            {
                Log.Engine.Debug($"[Blackboard] Cleared {count} acted units for new round");
            }
        }

        #endregion

        #region Target Inertia API

        public void SetPreviousTarget(string unitId, BaseUnitEntity target)
        {
            if (string.IsNullOrEmpty(unitId) || target == null) return;
            _previousTargets[unitId] = target;
            Log.Engine.Debug($"[Blackboard] Previous target set: {unitId} -> {target.CharacterName}");
        }

        public BaseUnitEntity GetPreviousTarget(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return null;
            if (!_previousTargets.TryGetValue(unitId, out var target)) return null;

            try
            {
                if (target.LifeState?.IsDead == true)
                {
                    _previousTargets.Remove(unitId);
                    return null;
                }
            }
            catch
            {
                _previousTargets.Remove(unitId);
                return null;
            }

            return target;
        }

        #endregion

        #region Action Reservation API

        public bool ReserveTaunt(BaseUnitEntity target)
        {
            if (target == null) return false;

            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            if (_reservedTauntTargets.Contains(id))
            {
                Log.Engine.Debug($"[Blackboard] Taunt already reserved: {target.CharacterName}");
                return false;
            }

            _reservedTauntTargets.Add(id);
            Log.Engine.Info($"[Blackboard] Taunt reserved: {target.CharacterName}");
            return true;
        }

        public bool ReserveHeal(BaseUnitEntity target)
        {
            if (target == null) return false;

            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            if (_reservedHealTargets.Contains(id))
            {
                Log.Engine.Debug($"[Blackboard] Heal already reserved: {target.CharacterName}");
                return false;
            }

            _reservedHealTargets.Add(id);
            Log.Engine.Info($"[Blackboard] Heal reserved: {target.CharacterName}");
            return true;
        }

        public bool IsTauntReserved(BaseUnitEntity target)
        {
            if (target == null) return false;
            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            return _reservedTauntTargets.Contains(id);
        }

        public bool IsHealReserved(BaseUnitEntity target)
        {
            if (target == null) return false;
            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            return _reservedHealTargets.Contains(id);
        }

        public void ReleaseTaunt(BaseUnitEntity target)
        {
            if (target == null) return;
            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            if (_reservedTauntTargets.Remove(id))
                Log.Engine.Info($"[Blackboard] Taunt released: {target.CharacterName}");
        }

        public void ReleaseHeal(BaseUnitEntity target)
        {
            if (target == null) return;
            string id = target.UniqueId ?? target.CharacterName ?? "unknown";
            if (_reservedHealTargets.Remove(id))
                Log.Engine.Info($"[Blackboard] Heal released: {target.CharacterName}");
        }

        public void ClearReservations()
        {
            int tauntCount = _reservedTauntTargets.Count;
            int healCount = _reservedHealTargets.Count;
            int posCount = _reservedMovePositions.Count;

            _reservedTauntTargets.Clear();
            _reservedHealTargets.Clear();
            _reservedMovePositions.Clear();

            if (tauntCount > 0 || healCount > 0 || posCount > 0)
            {
                Log.Engine.Debug($"[Blackboard] Reservations cleared: {tauntCount} taunts, {healCount} heals, {posCount} positions");
            }
        }

        #endregion

        #region Position Reservation API

        public void ReserveMovePosition(UnityEngine.Vector3 position)
        {
            _reservedMovePositions.Add(position);
            Log.Engine.Debug($"[Blackboard] Position reserved: ({position.x:F1}, {position.z:F1}). Total={_reservedMovePositions.Count}");
        }

        public List<UnityEngine.Vector3> GetReservedMovePositions()
        {
            return _reservedMovePositions;
        }

        #endregion

        #region HeroicAct

        private string _heroicActPriorityUnitId;

        public string HeroicActPriorityUnitId
        {
            get
            {
                // Recomputed on each read: a carry that spends its act mid-round must hand priority on at once.
                ComputeHeroicActPriority();
                return _heroicActPriorityUnitId;
            }
        }

        /// <summary>
        /// True when another unit holds Heroic Act priority and can still take it. A tank or support (whose Heroic
        /// Act does least) keeps holding across rounds while the carry is standing and has not spent its own, since
        /// Momentum usually crosses 175 late in a round and the carry acts early in the next. Anyone else stops
        /// holding once the carry has acted this round, so the window passes on instead of going unused.
        /// </summary>
        public bool IsHeroicActReservedForOther(BaseUnitEntity unit)
        {
            string priorityId = HeroicActPriorityUnitId;
            if (priorityId == null || unit == null || unit.UniqueId == priorityId) return false;
            if (!_unitSituations.TryGetValue(priorityId, out var carrySit)) return false;

            var carry = carrySit?.Unit;
            if (carry == null || carry.LifeState.IsDead || !carry.LifeState.IsConscious) return false;

            // A tank or support holds across rounds for a damage-dealing carry, until the carry has had a turn at
            // Heroic Act Momentum and still not used it (it cannot or will not, so holding longer only wastes it).
            bool crossRoundHold = IsLowValueHeroicRole(unit) && !IsLowValueHeroicRole(carry)
                && GetPlanMomentum(carry) < CombatAPI.GetHeroicActThreshold();
            if (!crossRoundHold && HasActedThisRound(carry)) return false;

            return !CombatAPI.HasSpentHeroicAct(carry);
        }

        private static bool IsLowValueHeroicRole(BaseUnitEntity unit)
        {
            var role = RoleTuning.GetEffectiveRole(unit);
            return role == AIRole.Tank || role == AIRole.Support;
        }

        /// <summary>Party Momentum when each unit last planned a turn, so a carry that passed on its window can be detected.</summary>
        private readonly Dictionary<string, int> _planMomentum = new Dictionary<string, int>();

        public void RecordPlanMomentum(BaseUnitEntity unit, int momentum)
        {
            if (unit?.UniqueId == null || momentum < 0) return;
            _planMomentum[unit.UniqueId] = momentum;
        }

        private int GetPlanMomentum(BaseUnitEntity unit)
        {
            return unit?.UniqueId != null && _planMomentum.TryGetValue(unit.UniqueId, out int m) ? m : -1;
        }

        private static bool OwnsHeroicAct(BaseUnitEntity unit)
        {
            var facts = unit.Abilities?.RawFacts;
            if (facts == null) return false;
            foreach (var fact in facts)
            {
                if (CombatAPI.IsHeroicActAbility(fact?.Data)) return true;
            }
            return false;
        }

        private void ComputeHeroicActPriority()
        {
            _heroicActPriorityUnitId = null;

            string bestId = null;
            float bestScore = 0f;

            foreach (var kvp in _unitSituations)
            {
                var sit = kvp.Value;
                if (sit?.Unit == null || sit.Unit.LifeState.IsDead || !sit.Unit.LifeState.IsConscious) continue;

                // Owns a Heroic Act it has not spent yet. Ownership, not current availability: the act only unlocks at
                // 175 Momentum, so judging by what is usable at round start would never name a carry.
                if (CombatAPI.HasSpentHeroicAct(sit.Unit) || !OwnsHeroicAct(sit.Unit)) continue;

                float score = 0f;
                var role = RoleTuning.GetEffectiveRole(sit.Unit);
                if (role == AIRole.DPS) score += 30f;
                else if (role == AIRole.Overseer) score += 20f;
                else if (role == AIRole.Tank) score += 5f;

                float hpPercent = CombatAPI.GetHPPercent(sit.Unit);
                if (hpPercent < 30f) score -= 20f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = kvp.Key;
                }
            }

            _heroicActPriorityUnitId = bestId;
            if (bestId != null && Main.IsDebugEnabled)
                Log.Engine.Debug($"[TeamBlackboard] HeroicAct priority: {bestId} (score={bestScore:F0})");
        }

        #endregion

        #region Debug

        public override string ToString()
        {
            return $"[TeamBlackboard] Units={_unitSituations.Count}, " +
                   $"AvgHP={AverageAllyHP:F0}%, Tactic={CurrentTactic}, " +
                   $"Target={SharedTarget?.CharacterName ?? "None"}";
        }

        #endregion
    }

    public enum TacticalSignal
    {
        Attack,

        Defend,

        Retreat
    }

    public enum ConfidenceState
    {
        Heroic,

        Confident,

        Neutral,

        Worried,

        Panicked
    }
}
