using System.Linq;
using Kingmaker;
using Kingmaker.Controllers.TurnBased;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Interfaces;
using Kingmaker.PubSubSystem;
using Kingmaker.PubSubSystem.Core;
using Kingmaker.PubSubSystem.Core.Interfaces;
using CompanionAI_v3.Core;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public class TurnEventHandler : ITurnStartHandler, ITurnEndHandler, ITurnBasedModeHandler,
        IInterruptTurnStartHandler, IInterruptTurnEndHandler
    {
        private static TurnEventHandler _instance;
        private bool _isSubscribed = false;

        public static TurnEventHandler Instance => _instance ??= new TurnEventHandler();

        public void Subscribe()
        {
            if (_isSubscribed) return;

            EventBus.Subscribe(this);
            _isSubscribed = true;
            Log.Engine.Info("[TurnEventHandler] Subscribed to turn events");
        }

        public void Unsubscribe()
        {
            if (!_isSubscribed) return;

            EventBus.Unsubscribe(this);
            _isSubscribed = false;
            Log.Engine.Info("[TurnEventHandler] Unsubscribed from turn events");
        }

        public void HandleUnitStartTurn(bool isTurnBased)
        {
            if (!isTurnBased) return;
            if (!Main.Enabled) return;

            var unit = EventInvokerExtensions.MechanicEntity as BaseUnitEntity;
            if (unit == null) return;

            if (TurnOrchestrator.IsShipAIDelegated(unit))
            {
                TurnOrchestrator.ApplyShipForceAI(unit);
                return;
            }

            if (!TurnOrchestrator.Instance.ShouldControl(unit))
            {
                try { Planning.LLM.LLMPreCompute.TryStartPreCompute(); }
                catch (System.Exception ex) { Log.Engine.Error(ex, $"[TurnEventHandler] PreCompute failed"); }
                return;
            }

            BeginControlledTurn(unit);
        }

        private static void BeginControlledTurn(BaseUnitEntity unit)
        {
            Log.Engine.Debug($"[TurnEventHandler] Turn started for {unit.CharacterName}");

            TurnOrchestrator.Instance.OnTurnStart(unit);

            CustomBehaviourTreePatch.RecordTurnStart(unit.UniqueId);

            CustomBehaviourTreePatch.ClearDecisionNodeTracking(unit.UniqueId);
        }

        /// <summary>Extra turns raise their own events instead of the regular turn start/end.</summary>
        public void HandleUnitStartInterruptTurn(InterruptionData interruptionData)
        {
            if (!Main.Enabled) return;
            if (EventInvokerExtensions.MechanicEntity is BaseUnitEntity unit && TurnOrchestrator.Instance.ShouldControl(unit)
                && !TurnOrchestrator.IsShipAIDelegated(unit))
                BeginControlledTurn(unit);
        }

        public void HandleUnitEndInterruptTurn()
        {
            if (!Main.Enabled) return;
            if (!(EventInvokerExtensions.MechanicEntity is BaseUnitEntity unit)) return;

            Diagnostics.DamageAccuracyTracker.Instance.Flush(unit);
            TurnOrchestrator.Instance.OnInterruptTurnEnd(unit);
            CustomBehaviourTreePatch.ClearTurnStart(unit.UniqueId);
        }

        public void HandleUnitEndTurn(bool isTurnBased)
        {
            if (!isTurnBased) return;
            if (!Main.Enabled) return;

            var unit = EventInvokerExtensions.MechanicEntity as BaseUnitEntity;
            if (unit == null) return;

            Log.Engine.Debug($"[TurnEventHandler] Turn ended for {unit.CharacterName}");

            TurnOrchestrator.RemoveShipForceAI(unit);

            if (TurnOrchestrator.Instance.ShouldControl(unit) &&
                !CustomBehaviourTreePatch.WasDecisionNodeReached(unit.UniqueId))
            {
                Log.Engine.Warn($"[TurnEventHandler] ★ TURN SKIPPED: {unit.CharacterName} — " +
                    $"CompanionAIDecisionNode was NEVER reached this turn! " +
                    $"Possible cause: CanActInTurnBased=false, stun, or tree failure. " +
                    $"CanAct={unit.State?.CanActInTurnBased}, Commands.Empty={unit.Commands?.Empty}");
            }

            Diagnostics.DamageAccuracyTracker.Instance.Flush(unit);

            TurnOrchestrator.Instance.OnTurnEnd(unit);

            Diagnostics.TacticalNarrator.OnTurnEnd();

            UI.LLMCombatPanel.Hide();

            UI.LLMVisualOverlay.Clear();

            CustomBehaviourTreePatch.ClearTurnStart(unit.UniqueId);
        }

        public void HandleTurnBasedModeSwitched(bool isTurnBased)
        {
            if (!Main.Enabled) return;

            if (!isTurnBased)
            {
                Log.Engine.Info("[TurnEventHandler] Combat ended");

                try
                {
                    var party = Game.Instance?.Player?.PartyAndPets;
                    if (party != null)
                    {
                        var conscious = new System.Collections.Generic.List<BaseUnitEntity>();
                        foreach (var u in party)
                            if (u?.LifeState?.IsConscious == true) conscious.Add(u);

                        if (conscious.Count > 0)
                            CompanionDialogue.AnnounceVictory(conscious);
                    }
                }
                catch (System.Exception ex)
                {
                    Log.Engine.Error(ex, $"[TurnEventHandler] Victory bark error");
                }

                TurnOrchestrator.Instance.OnCombatEnd();

                Diagnostics.TacticalNarrator.OnCombatEnd();

                UI.LLMCombatPanel.Reset();

                CombatAPI.ClearPatternCache();

                BattlefieldGrid.Instance.Clear();

                MovementAPI.ClearApproachPathCache();

                Characters.CharacterLayer.RestoreMainWeaponSets();
                Characters.CharacterLayer.OnCombatEnd();

                Planning.LLM.LLMScorer.Reset();
            }
            else
            {
                Log.Engine.Info("[TurnEventHandler] Combat started");

                EnemyMoveCache.Clear();

                // Also here: a save loaded mid-combat never reports the old combat's end.
                Characters.CharacterLayer.OnCombatEnd();

                Planning.LLM.LLMScorerCache.Clear();
                Planning.LLM.LLMPreCompute.Clear();

                TeamBlackboard.Instance.InitializeCombat();

                try
                {
                    var allUnits = Game.Instance?.TurnController?.AllUnits?
                        .OfType<BaseUnitEntity>()
                        .ToList() ?? new System.Collections.Generic.List<BaseUnitEntity>();
                    BattlefieldGrid.Instance.InitializeFromCombat(allUnits);
                    Data.EnemyBriefings.LogForCombat(allUnits);
                }
                catch (System.Exception ex)
                {
                    Log.Engine.Error(ex, "[TurnEventHandler] BattlefieldGrid init failed");
                }
            }
        }

    }
}
