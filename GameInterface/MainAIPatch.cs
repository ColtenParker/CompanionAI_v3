using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker;
using Kingmaker.AI;
using Kingmaker.AI.BehaviourTrees;
using Kingmaker.AI.BehaviourTrees.Nodes;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Pathfinding;
using CompanionAI_v3.Core;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    ///
    ///
    /// </summary>
    [HarmonyPatch]
    public static class MainAIPatch
    {

        #region Turn Controller Patches

        [HarmonyPatch(typeof(Kingmaker.Controllers.TurnBased.TurnController), "IsAiTurn", MethodType.Getter)]
        [HarmonyPostfix]
        public static void IsAiTurn_Postfix(ref bool __result)
        {
            if (!Main.Enabled) return;

            var currentUnit = Game.Instance?.TurnController?.CurrentUnit as BaseUnitEntity;
            if (currentUnit == null) return;

            if (TurnOrchestrator.Instance.ShouldControl(currentUnit))
            {
                __result = true;
            }
            else if (TurnOrchestrator.IsShipAIDelegated(currentUnit))
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(Kingmaker.Controllers.TurnBased.TurnController), "IsPlayerTurn", MethodType.Getter)]
        [HarmonyPostfix]
        public static void IsPlayerTurn_Postfix(ref bool __result)
        {
            if (!Main.Enabled) return;

            var currentUnit = Game.Instance?.TurnController?.CurrentUnit as BaseUnitEntity;
            if (currentUnit == null) return;

            if (TurnOrchestrator.Instance.ShouldControl(currentUnit))
            {
                __result = false;
            }
            else if (TurnOrchestrator.IsShipAIDelegated(currentUnit))
            {
                __result = false;
            }
        }

        #endregion

        #region Brain Patches

        [HarmonyPatch(typeof(Kingmaker.UnitLogic.PartUnitBrain), "IsAIEnabled", MethodType.Getter)]
        [HarmonyPostfix]
        public static void IsAIEnabled_Postfix(Kingmaker.UnitLogic.PartUnitBrain __instance, ref bool __result)
        {
            if (!Main.Enabled) return;

            var unit = __instance.Owner as BaseUnitEntity;
            if (unit == null) return;

            if (TurnOrchestrator.Instance.ShouldControl(unit))
            {
                __result = true;
            }
            else if (TurnOrchestrator.IsShipAIDelegated(unit))
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(Kingmaker.UnitLogic.PartUnitBrain), "IsUsualMeleeUnit", MethodType.Getter)]
        [HarmonyPostfix]
        public static void IsUsualMeleeUnit_Postfix(Kingmaker.UnitLogic.PartUnitBrain __instance, ref bool __result)
        {
            if (!Main.Enabled) return;
            if (!__result) return;

            var unit = __instance.Owner as BaseUnitEntity;
            if (unit == null) return;

            if (!TurnOrchestrator.Instance.ShouldControl(unit)) return;

            var settings = Main.Settings?.GetOrCreateSettings(unit.UniqueId, unit.CharacterName);
            if (settings == null) return;

            if (settings.RangePreference == RangePreference.PreferRanged)
            {
                __result = false;
                Log.Engine.Debug($"[MainAIPatch] {unit.CharacterName}: IsUsualMeleeUnit = false (PreferRanged)");
            }
        }

        #endregion
    }

    [HarmonyPatch]
    public static class SaveLoadPatch
    {
        public static void ApplyManualPatches(Harmony harmony)
        {
        }

        [HarmonyPatch(typeof(Kingmaker.EntitySystem.Persistence.SaveManager), nameof(Kingmaker.EntitySystem.Persistence.SaveManager.SaveRoutine))]
        [HarmonyPrefix]
        public static void SaveRoutine_Prefix()
        {
            try
            {
                Settings.PerSaveSettings.Save();
                Log.Engine.Debug("[SaveLoadPatch] Settings saved before game save");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[SaveLoadPatch] SaveRoutine error: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(Kingmaker.EntitySystem.Persistence.SaveManager), nameof(Kingmaker.EntitySystem.Persistence.SaveManager.LoadRoutine))]
        [HarmonyPostfix]
        public static void LoadRoutine_Postfix()
        {
            try
            {
                Settings.PerSaveSettings.ClearCache();

                // Clear stale event/dialogue buffers to prevent context pollution
                MachineSpirit.GameEventCollector.ClearDialogueBuffer();
                MachineSpirit.GameEventCollector.ClearEvents();

                Log.Engine.Info("[SaveLoadPatch] Cache cleared after load - settings will reload on next access");
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"[SaveLoadPatch] LoadRoutine error: {ex.Message}");
            }
        }
    }
}
