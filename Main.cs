using System;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Data;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;
using CompanionAI_v3.UI;
using CompanionAI_v3.GameInterface;
using MSController = CompanionAI_v3.MachineSpirit.MachineSpirit;

namespace CompanionAI_v3
{
    /// <summary>
    ///
    /// </summary>
    public static class Main
    {
        public static bool Enabled { get; private set; }
        public static UnityModManager.ModEntry ModEntry { get; private set; }
        public static ModSettings Settings => ModSettings.Instance;
        public static string ModPath => ModEntry?.Path ?? "";
        private static Harmony _harmony;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            ModEntry = modEntry;
            modEntry.OnToggle = OnToggle;
            modEntry.OnGUI = OnGUI;
            modEntry.OnSaveGUI = OnSaveGUI;

            ModSettings.Load(modEntry);

            Localization.CurrentLanguage = ModSettings.Instance.UILanguage;

            PerSaveSettings.SetModPath(modEntry.Path);

            CurvePresets.Initialize();

            DialogueLocalization.LoadFromJson(modEntry.Path);

            Diagnostics.TacticalDialogueDB.LoadFromJson(modEntry.Path);

            DirectiveOverlayUI.Initialize();

            Planning.LLM.TacticalMemory.Initialize(modEntry.Path);

            MachineSpirit.CoroutineRunner.Start(
                Planning.LLM.AbilityEffectCache.Initialize(modEntry.Path));

            MSController.Initialize();

            UnityEngine.Application.quitting += OnGameQuitting;

            Log.Engine.Info("CompanionAI v4.0 loaded successfully");
            return true;
        }

        private static void OnGameQuitting()
        {
            try
            {
                Log.Engine.Info("[Application.quitting] Shutting down Machine Spirit + unloading Ollama models");
                MSController.Shutdown();
            }
            catch (Exception ex)
            {
                Log.Engine.Error($"OnGameQuitting failed: {ex.Message}");
            }
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool value)
        {
            Enabled = value;

            if (value)
            {
                try
                {
                    _harmony = new Harmony(modEntry.Info.Id);
                    _harmony.PatchAll(Assembly.GetExecutingAssembly());

                    SaveLoadPatch.ApplyManualPatches(_harmony);

                    Log.Engine.Info("Harmony patches applied");

                    TurnEventHandler.Instance.Subscribe();
                    Diagnostics.FriendlyFireDetector.Instance.Subscribe();
                    Diagnostics.DamageAccuracyTracker.Instance.Subscribe();
                }
                catch (Exception ex)
                {
                    Log.Engine.Error($"Failed to apply patches: {ex.Message}");
                    return false;
                }
            }
            else
            {
                try
                {
                    TurnEventHandler.Instance.Unsubscribe();
                    Diagnostics.FriendlyFireDetector.Instance.Unsubscribe();
                    Diagnostics.DamageAccuracyTracker.Instance.Unsubscribe();

                    DirectiveOverlayUI.Destroy();

                    MSController.Shutdown();

                    _harmony?.UnpatchAll(modEntry.Info.Id);
                    Log.Engine.Info("Harmony patches removed");
                }
                catch (Exception ex)
                {
                    Log.Engine.Error($"Failed to remove patches: {ex.Message}");
                }
            }

            return true;
        }

        private static void OnGUI(UnityModManager.ModEntry modEntry)
        {
            MainUI.OnGUI();
        }

        private static void OnSaveGUI(UnityModManager.ModEntry modEntry)
        {
            ModSettings.Save();
        }

        #region Logging

        public static bool IsDebugEnabled =>
            ModSettings.Instance?.EnableDebugLogging ?? false;


        #endregion
    }
}
