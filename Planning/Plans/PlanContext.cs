using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Planning.Plans
{
    public class PlanContext
    {
        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════
        public Situation Situation;
        public TurnState TurnState;
        public BaseUnitEntity Unit;
        public string RoleName;       // "DPS", "Tank", "Support", "Overseer"
        public AIRole Role;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════
        public float RemainingAP;
        public float RemainingMP;
        public APBudget Budget;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════
        public TurnStrategy Strategy;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════
        public List<PlannedAction> Actions;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public bool DidPlanAttack;

        public bool HasMoveInPlan;

        public int AttacksPlanned;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public TacticalEvaluation TacticalEval;

        public AttackPhaseContext AttackContext;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public HashSet<string> PlannedTargetIds;

        public HashSet<string> PlannedAbilityGuids;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public HashSet<string> UsedKeystoneAbilityGuids;

        public bool UsedWarpRelay;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public HashSet<string> UsedPositionalBuffs;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public bool ComboAlreadyApplied;

        public string ComboTargetId;

        public bool ShouldPrioritizeRetreat;

        public bool BonusWeaponSwitch;

        public bool DeferRetreat;

        public bool IsRetreatMode;

        public bool DidPlanKillSequence;

        public KillSimulator.KillSequence PendingKillSequence;

        public BaseUnitEntity KillSequenceTarget;

        public AbilityData ComboPrereqAbility;

        public AbilityData ComboFollowUpAbility;

        public bool UsedComboPrereq;

        public BaseUnitEntity MarkedTarget;

        public float LastEnemyAttackReserve;

        public bool WeaponSwitchPlanned;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public float DefenseNeed;

        public bool TankNeedsMovement;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public float HealThreshold;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public bool HeroicActPlanned;

        public bool IsRavenBuffPhase;

        public bool DidAggressiveRelocate;

        public bool PreRelocateKeystoneDone;

        public bool DidPlanGapCloserPhase49;

        public bool DidPlanAoE;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public HashSet<string> KeystoneOnlyGuids;

        public HashSet<string> PlannedTurnGrantTargets;

        public HashSet<string> PlannedBuffTargetPairs;

        public Dictionary<string, int> PlannedAbilityUseCounts;

        // ══════════════════════════════════════════════════════════════
        // ══════════════════════════════════════════════════════════════

        public static PlanContext Create(
            Situation situation, TurnState turnState,
            string roleName, AIRole role)
        {
            return new PlanContext
            {
                Situation = situation,
                TurnState = turnState,
                Unit = situation.Unit,
                RoleName = roleName,
                Role = role,

                // AP/MP
                RemainingAP = situation.CurrentAP,
                RemainingMP = situation.CurrentMP,

                Actions = new List<PlannedAction>(),

                DidPlanAttack = false,
                HasMoveInPlan = false,
                AttacksPlanned = 0,
                AttackContext = new AttackPhaseContext(),

                PlannedTargetIds = new HashSet<string>(),
                PlannedAbilityGuids = new HashSet<string>(),

                // Familiar
                UsedKeystoneAbilityGuids = new HashSet<string>(),
                UsedWarpRelay = false,

                UsedPositionalBuffs = new HashSet<string>(),

                // DPS
                ComboAlreadyApplied = false,
                ComboTargetId = null,
                ShouldPrioritizeRetreat = false,
                BonusWeaponSwitch = false,
                DeferRetreat = false,
                IsRetreatMode = false,
                DidPlanKillSequence = false,
                PendingKillSequence = null,
                KillSequenceTarget = null,
                ComboPrereqAbility = null,
                ComboFollowUpAbility = null,
                UsedComboPrereq = false,
                MarkedTarget = null,
                LastEnemyAttackReserve = 0f,
                WeaponSwitchPlanned = false,

                // Overseer
                HeroicActPlanned = false,
                IsRavenBuffPhase = true,
                DidAggressiveRelocate = false,
                PreRelocateKeystoneDone = false,
                DidPlanGapCloserPhase49 = false,
                DidPlanAoE = false,

                KeystoneOnlyGuids = null,
                PlannedTurnGrantTargets = null,
                PlannedBuffTargetPairs = null,
                PlannedAbilityUseCounts = null,
            };
        }
    }
}
