using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Utility;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    public class TurnPlan
    {
        private const string REASON_NULL_TARGET = "NullTarget";

        #region Properties

        private readonly Queue<PlannedAction> _actionQueue;

        public IReadOnlyList<PlannedAction> AllActions { get; }

        public TurnPriority Priority { get; }

        public string Reasoning { get; }

        public int RemainingActionCount => _actionQueue.Count;

        /// <summary>
        /// A Move from this plan has been handed out: distance changes since the plan was made are (at least
        /// partly) the plan's own doing, e.g. stepping into range of a cone it is about to cast.
        /// </summary>
        public bool HasDispatchedMove { get; private set; }

        public bool IsComplete => _actionQueue.Count == 0;

        public float InitialHP { get; private set; }

        public float InitialNearestEnemyDistance { get; private set; }

        public int InitialHittableCount { get; private set; }

        public float InitialAP { get; private set; }

        public float InitialMP { get; private set; }

        public int InitialZeroAPAttackCount { get; private set; }

        public bool HasAttackActions { get; private set; }

        public bool HasMoveActions { get; private set; }

        private HashSet<string> _failedGroups;

        #endregion

        #region Constructor

        public TurnPlan(List<PlannedAction> actions, TurnPriority priority, string reasoning,
            float initialHP = 100f, float initialNearestEnemyDist = float.MaxValue, int initialHittable = 0,
            float initialAP = 0f, float initialMP = 0f, int initialZeroAPAttacks = 0)
        {
            AllActions = actions.AsReadOnly();
            Priority = priority;
            Reasoning = reasoning;
            InitialHP = initialHP;
            InitialNearestEnemyDistance = initialNearestEnemyDist;
            InitialHittableCount = initialHittable;
            InitialAP = initialAP;
            InitialMP = initialMP;
            InitialZeroAPAttackCount = initialZeroAPAttacks;

            _actionQueue = new Queue<PlannedAction>();
            foreach (var action in actions)
            {
                _actionQueue.Enqueue(action);
            }

            HasAttackActions = actions.Any(a => a.Type == ActionType.Attack);

            HasMoveActions = actions.Any(a => a.Type == ActionType.Move);

            Log.Engine.Info($"[TurnPlan] Created: Priority={priority}, Actions={actions.Count}, Reason={reasoning}");
            foreach (var action in actions)
            {
                Log.Engine.Debug($"[TurnPlan]   - {action}");
            }
        }

        #endregion

        #region Methods

        public PlannedAction GetNextAction()
        {
            if (_actionQueue.Count == 0)
                return null;

            var next = _actionQueue.Dequeue();
            if (next.Type == ActionType.Move) HasDispatchedMove = true;
            return next;
        }

        public PlannedAction PeekNextAction()
        {
            if (_actionQueue.Count == 0)
                return null;

            return _actionQueue.Peek();
        }

        /// <summary>
        ///
        /// </summary>
        public bool NeedsReplan(Analysis.Situation currentSituation)
        {
            if (currentSituation == null) return false;
            if (_actionQueue.Count == 0) return false;

            var nextAction = _actionQueue.Peek();
            if (nextAction == null) return false;

            // ═══════════════════════════════════════════════════════════
            // ═══════════════════════════════════════════════════════════

            if (nextAction.Ability != null && nextAction.Type != ActionType.EndTurn)
            {
                List<string> unavailableReasons;
                if (!CombatAPI.IsAbilityAvailable(nextAction.Ability, out unavailableReasons))
                {
                    if (nextAction.IsFamiliarTarget)
                    {
                        var nonTargetReasons = unavailableReasons.Where(r => r != REASON_NULL_TARGET).ToList();
                        if (nonTargetReasons.Count > 0)
                        {
                            string reasons = string.Join(", ", nonTargetReasons);
                            Log.Engine.Info($"[TurnPlan] Replan needed: Ability {nextAction.Ability.Name} no longer available ({reasons})");
                            return true;
                        }
                        Log.Engine.Debug($"[TurnPlan] Familiar target action - ignoring NullTarget, will re-resolve at execution");
                    }
                    else
                    {
                        string reasons = string.Join(", ", unavailableReasons);
                        Log.Engine.Info($"[TurnPlan] Replan needed: Ability {nextAction.Ability.Name} no longer available ({reasons})");
                        return true;
                    }
                }

                if ((nextAction.Type == ActionType.Attack || nextAction.Type == ActionType.Debuff)
                    && nextAction.Target != null
                    && !nextAction.IsFamiliarTarget
                    && (nextAction.AllTargets == null || nextAction.AllTargets.Count == 0))
                {
                    string cantUseReason;
                    if (!CombatAPI.CanUseAbilityOn(nextAction.Ability, nextAction.Target, out cantUseReason))
                    {
                        var targetUnit = nextAction.Target.Entity as BaseUnitEntity;
                        string targetName = targetUnit?.CharacterName ?? "target";
                        Log.Engine.Info($"[TurnPlan] Replan needed: Cannot use {nextAction.Ability.Name} on {targetName} ({cantUseReason})");
                        return true;
                    }
                }
            }

            if (nextAction.Type == ActionType.Attack)
            {
                var target = nextAction.Target?.Entity as BaseUnitEntity;
                if (target != null && target.LifeState.IsDead)
                {
                    Log.Engine.Info($"[TurnPlan] Replan needed: Target {target.CharacterName} is dead");
                    return true;
                }
            }

            if (nextAction.Type == ActionType.Attack
                && nextAction.Ability != null
                && nextAction.Target != null
                && nextAction.Target.Entity == null
                && !nextAction.IsFamiliarTarget
                && nextAction.RequiresEnemyOccupancy
                && (nextAction.AllTargets == null || nextAction.AllTargets.Count == 0))
            {
                var point = nextAction.Target.Point;
                var caster = currentSituation.Unit;
                var liveEnemies = currentSituation.Enemies?.FindAll(e => e != null && e.IsConscious);
                if (point.sqrMagnitude > 0.001f && caster != null && liveEnemies != null
                    && CombatAPI.TryCountUnitsInPattern(nextAction.Ability, point, caster.Position, caster,
                        liveEnemies, null, out int enemiesInPattern, out _)
                    && enemiesInPattern == 0)
                {
                    Log.Engine.Info($"[TurnPlan] Replan needed: point AoE {nextAction.Ability.Name} at ({point.x:F1}, {point.z:F1}) no longer hits any enemy");
                    return true;
                }
            }

            if (nextAction.Type == ActionType.Attack
                && nextAction.RequiresEnemyOccupancy
                && PointTargetingHelper.ChargeLineHitsAnyEnemy(nextAction.AllTargets, currentSituation.Enemies) == false)
            {
                Log.Engine.Info($"[TurnPlan] Replan needed: charge line {nextAction.Ability?.Name} P1→P2 no longer hits any enemy");
                return true;
            }

            if (!currentSituation.HasLivingEnemies && Priority != TurnPriority.EndTurn)
            {
                Log.Engine.Info("[TurnPlan] Replan needed: All enemies dead");
                return true;
            }

            if (Priority == TurnPriority.Critical)
                return false;

            // ═══════════════════════════════════════════════════════════
            // ═══════════════════════════════════════════════════════════

            if (Priority != TurnPriority.Emergency && currentSituation.IsHPCritical)
            {
                float hpDrop = InitialHP - currentSituation.HPPercent;
                if (hpDrop >= GameConstants.HP_CRITICAL_DROP_THRESHOLD)
                {
                    Log.Engine.Info($"[TurnPlan] Replan needed: HP dropped {hpDrop:F0}% (was {InitialHP:F0}%, now {currentSituation.HPPercent:F0}%)");
                    return true;
                }
            }

            // Skipped after the plan's own move: it chose to close the distance (e.g. into cone range) and
            // replanning here throws away the attack it moved for.
            if (currentSituation.PrefersRanged && Priority != TurnPriority.Retreat && !HasDispatchedMove)
            {
                if (CombatAPI.MetersToTiles(InitialNearestEnemyDistance) > currentSituation.MinSafeDistance &&
                    currentSituation.NearestEnemyDistanceTiles <= currentSituation.MinSafeDistance)
                {
                    Log.Engine.Info($"[TurnPlan] Replan needed: Enemy closed in (was {CombatAPI.MetersToTiles(InitialNearestEnemyDistance):F1}t, now {currentSituation.NearestEnemyDistanceTiles:F1}t)");
                    return true;
                }
            }

            // ═══════════════════════════════════════════════════════════
            // ═══════════════════════════════════════════════════════════

            if (currentSituation.CurrentMP > InitialMP && !HasMoveActions)
            {
                Log.Engine.Info($"[TurnPlan] Replan needed: MP increased ({InitialMP:F1} -> {currentSituation.CurrentMP:F1}) - movement opportunity");
                return true;
            }

            if (currentSituation.CurrentAP > InitialAP + GameConstants.AP_RECOVERY_EPSILON)
            {
                Log.Engine.Info($"[TurnPlan] Replan needed: AP increased ({InitialAP:F1} -> {currentSituation.CurrentAP:F1}) - additional action opportunity");
                return true;
            }

            if (!HasAttackActions && InitialHittableCount == 0 && currentSituation.NormalHittableCount > 0)
            {
                Log.Engine.Info($"[TurnPlan] Replan needed: New attack opportunity ({currentSituation.NormalHittableCount} normal targets now available)");
                return true;
            }

            if (currentSituation.Unit != null)
            {
                var zeroAPAttacks = GameInterface.CombatAPI.GetZeroAPAttacks(currentSituation.Unit);
                if (zeroAPAttacks.Count > InitialZeroAPAttackCount)
                {
                    string attackNames = string.Join(", ", zeroAPAttacks.Select(a => a.Name));
                    Log.Engine.Info($"[TurnPlan] Replan needed: New 0 AP attack available ({zeroAPAttacks.Count} > {InitialZeroAPAttackCount}): {attackNames}");
                    return true;
                }
            }

            if (InitialHittableCount > 0)
            {
                int currentHittable = currentSituation.NormalHittableCount;
                if (currentHittable >= InitialHittableCount + GameConstants.MIN_ADDITIONAL_HITTABLE_TARGETS)
                {
                    Log.Engine.Info($"[TurnPlan] Replan needed: More targets in range (was {InitialHittableCount}, now {currentHittable})");
                    return true;
                }
            }

            return false;
        }

        public void FailGroup(string groupTag)
        {
            if (string.IsNullOrEmpty(groupTag)) return;
            if (_failedGroups == null) _failedGroups = new HashSet<string>();
            _failedGroups.Add(groupTag);

            int removedCount = 0;
            int queueSize = _actionQueue.Count;
            for (int i = 0; i < queueSize; i++)
            {
                var action = _actionQueue.Dequeue();
                if (action.GroupTag == groupTag)
                {
                    removedCount++;
                    Log.Engine.Debug($"[TurnPlan] Purged: {action} (group '{groupTag}' failed)");
                }
                else
                {
                    _actionQueue.Enqueue(action);
                }
            }
            Log.Engine.Info($"[TurnPlan] Group '{groupTag}' failed — {removedCount} actions purged from queue");
        }

        public void Cancel(string reason)
        {
            foreach (var action in _actionQueue)
            {
                if (action.Type == ActionType.Heal)
                {
                    var target = action.Target?.Entity as BaseUnitEntity;
                    if (target != null)
                        TeamBlackboard.Instance.ReleaseHeal(target);
                }
                else if (action.ReservedTarget != null)
                {
                    TeamBlackboard.Instance.ReleaseTaunt(action.ReservedTarget);
                }
            }

            Log.Engine.Info($"[TurnPlan] Cancelled: {reason}");
            _actionQueue.Clear();
        }

        public override string ToString()
        {
            return $"[TurnPlan] Priority={Priority}, Remaining={RemainingActionCount}, {Reasoning}";
        }

        #endregion
    }

    public enum TurnPriority
    {
        Critical = -10,

        Emergency = 0,

        Retreat = 10,

        Reload = 20,

        BuffedAttack = 30,

        DirectAttack = 40,

        MoveAndAttack = 50,

        Support = 60,

        EndTurn = 100
    }
}
