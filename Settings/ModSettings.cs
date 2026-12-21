using System;
using System.Collections.Generic;
using System.IO;
using CompanionAI_v3.MachineSpirit;
using Newtonsoft.Json;
using UnityModManagerNet;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Settings
{
    /// <summary>
    /// Language option
    /// </summary>
    public enum Language
    {
        // Numbers are what settings.json stores; 1 (formerly Korean) is retired and loads as English.
        English = 0,
        Russian = 2,
        Japanese = 3,
        Chinese = 4
    }

    /// <summary>
    /// Role-based AI behavior profiles
    /// </summary>
    public enum AIRole
    {
        Auto,       // Automatically detect optimal role based on abilities
        Tank,       // Prioritize defense, draw enemy attention
        DPS,        // Prioritize damage output
        Support,    // Prioritize buffs and debuffs
        Overseer    // Familiar-centric combat (pet as primary damage source)
    }

    /// <summary>
    /// Range preference for combat
    /// </summary>
    public enum RangePreference
    {
        Adaptive,       // Use whatever is equipped
        PreferMelee,    // Stay close to enemies
        PreferRanged    // Keep distance from enemies
    }

    /// <summary>
    /// Settings for individual character
    /// </summary>
    public class CharacterSettings
    {
        public string CharacterId { get; set; } = "";
        public string CharacterName { get; set; } = "";
        public bool EnableCustomAI { get; set; } = false;
        public AIRole Role { get; set; } = AIRole.Auto;
        public RangePreference RangePreference { get; set; } = RangePreference.Adaptive;

        // Combat behavior
        public bool UseBuffsBeforeAttack { get; set; } = true;
        public bool FinishLowHPEnemies { get; set; } = true;
        public bool AvoidFriendlyFire { get; set; } = true;


        // Movement behavior
        public bool AllowRetreat { get; set; } = true;
        public bool SeekCover { get; set; } = true;


        // Resource management
        public bool ConserveAmmo { get; set; } = false;
        public int HealAtHPPercent { get; set; } = 40;

        public bool UseKillSimulator { get; set; } = true;

        public bool UseAoEOptimization { get; set; } = true;

        public bool UsePredictiveMovement { get; set; } = true;

        public bool EnableWeaponSetRotation { get; set; } = false;

        public bool EnableLLMJudge { get; set; } = false;
    }

    public class PerSaveSettings
    {
        private static PerSaveSettings _cached = null;
        private static string _currentGameId = null;
        private static string _modPath = null;

        private static readonly HashSet<string> _failedGameIds = new HashSet<string>();

        [JsonProperty]
        public Dictionary<string, CharacterSettings> CharacterSettings { get; set; }
            = new Dictionary<string, CharacterSettings>();

        public static PerSaveSettings Instance
        {
            get
            {
                var gameId = GetCurrentGameId();
                if (_cached != null && _currentGameId == gameId)
                    return _cached;

                Load();
                return _cached ?? (_cached = new PerSaveSettings());
            }
        }

        public static void SetModPath(string path) => _modPath = path;

        public static void ClearCache()
        {
            _cached = null;
            _currentGameId = null;
        }

        private static string GetCurrentGameId()
        {
            try
            {
                return Kingmaker.Game.Instance?.Player?.GameId;
            }
            catch
            {
                return null;
            }
        }

        private static string GetSettingsFilePath(string gameId)
        {
            if (string.IsNullOrEmpty(_modPath) || string.IsNullOrEmpty(gameId))
                return null;
            return Path.Combine(_modPath, $"settings_{gameId}.json");
        }

        public static void Load()
        {
            try
            {
                var gameId = GetCurrentGameId();
                if (string.IsNullOrEmpty(gameId))
                {
                    Log.Persistence.Debug("[PerSaveSettings] GameId not available yet");
                    return;
                }

                _currentGameId = gameId;
                var filePath = GetSettingsFilePath(gameId);

                if (string.IsNullOrEmpty(filePath))
                {
                    Log.Persistence.Debug("[PerSaveSettings] Mod path not set");
                    _cached = new PerSaveSettings();
                    return;
                }

                if (File.Exists(filePath))
                {
                    var json = File.ReadAllText(filePath);
                    _cached = JsonConvert.DeserializeObject<PerSaveSettings>(json);
                    if (_cached == null)
                    {
                        PersistenceUtils.BackupCorruptedFile(filePath, "[PerSaveSettings]", "deserialize returned null");
                        _failedGameIds.Add(gameId);
                        _cached = new PerSaveSettings();
                    }
                    else
                    {
                        if (_cached.CharacterSettings == null)
                            _cached.CharacterSettings = new Dictionary<string, CharacterSettings>();
                        _failedGameIds.Remove(gameId);
                        int prunedOnLoad = PruneUninformativeEntries(_cached.CharacterSettings);
                        Log.Persistence.Info($"[PerSaveSettings] Loaded {_cached.CharacterSettings?.Count ?? 0} settings from {Path.GetFileName(filePath)} (GameId={gameId})" +
                            (prunedOnLoad > 0 ? $" — {prunedOnLoad} empty entries removed (written to file on next save)" : ""));
                    }
                }
                else
                {
                    _failedGameIds.Remove(gameId);
                    Log.Persistence.Info($"[PerSaveSettings] No settings file for GameId={gameId}, creating new");
                    _cached = new PerSaveSettings();
                }
            }
            catch (Exception ex)
            {
                PersistenceUtils.BackupCorruptedFile(GetSettingsFilePath(_currentGameId), "[PerSaveSettings]", ex.Message);
                if (!string.IsNullOrEmpty(_currentGameId))
                    _failedGameIds.Add(_currentGameId);
                Log.Persistence.Error($"[PerSaveSettings] Load error (GameId={_currentGameId}): {ex.Message}. Saving blocked — damaged file backed up as .corrupted-*.");
                _cached = new PerSaveSettings();
            }
        }

        private static HashSet<string> GetRosterIds()
        {
            try
            {
                var all = Kingmaker.Game.Instance?.Player?.AllCharacters;
                if (all == null || all.Count == 0) return null;

                var set = new HashSet<string>();
                for (int i = 0; i < all.Count; i++)
                {
                    var id = all[i]?.UniqueId;
                    if (!string.IsNullOrEmpty(id)) set.Add(id);
                }
                return set.Count > 0 ? set : null;
            }
            catch (Exception ex)
            {
                Log.Persistence.Error(ex, "[PerSaveSettings] Roster lookup failed");
                return null;
            }
        }

        /// <summary>
        ///
        ///
        /// </summary>
        private static int PruneUninformativeEntries(Dictionary<string, CharacterSettings> dict)
        {
            if (dict == null || dict.Count == 0) return 0;

            var roster = GetRosterIds();
            List<string> doomed = null;

            foreach (var kvp in dict)
            {
                if (!string.IsNullOrEmpty(kvp.Value?.CharacterName)) continue;
                if (roster != null && roster.Contains(kvp.Key)) continue;
                (doomed ?? (doomed = new List<string>())).Add(kvp.Key);
            }

            if (doomed == null) return 0;
            for (int i = 0; i < doomed.Count; i++) dict.Remove(doomed[i]);
            return doomed.Count;
        }

        public static void Save()
        {
            try
            {
                var gameId = GetCurrentGameId();
                if (string.IsNullOrEmpty(gameId))
                {
                    Log.Persistence.Debug("[PerSaveSettings] Cannot save - GameId not available");
                    return;
                }

                if (_failedGameIds.Contains(gameId))
                {
                    Log.Persistence.Warn($"[PerSaveSettings] Save blocked for GameId={gameId} — unresolved after a failed load. Check the .corrupted-* backup.");
                    return;
                }

                var filePath = GetSettingsFilePath(gameId);
                if (string.IsNullOrEmpty(filePath))
                {
                    Log.Persistence.Debug("[PerSaveSettings] Cannot save - mod path not set");
                    return;
                }

                if (PersistenceUtils.HasCorruptedBackup(filePath))
                {
                    Log.Persistence.Warn($"[PerSaveSettings] Save blocked — {Path.GetFileName(filePath)}.corrupted-* backup exists. Saving resumes once the backup is deleted after recovery.");
                    return;
                }

                if (_cached == null) return;

                int pruned = PruneUninformativeEntries(_cached.CharacterSettings);
                if (pruned > 0)
                    Log.Persistence.Info($"[PerSaveSettings] Pruned {pruned} uninformative entries — {_cached.CharacterSettings.Count} remain");

                if (File.Exists(filePath))
                {
                    var attrs = File.GetAttributes(filePath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        Log.Persistence.Error($"[PerSaveSettings] {Path.GetFileName(filePath)} is read-only. " +
                            "Check OneDrive, antivirus, backup tools or a manual attribute change. Setting changes will not be saved.");
                        return;
                    }
                }

                var json = JsonConvert.SerializeObject(_cached, Formatting.Indented);
                File.WriteAllText(filePath, json);
                Log.Persistence.Debug($"[PerSaveSettings] Saved {_cached.CharacterSettings.Count} settings to {Path.GetFileName(filePath)}");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error($"[PerSaveSettings] Save error: {ex.Message} ({ex.GetType().Name})");
            }
        }
    }

    /// <summary>
    /// Global mod settings
    /// </summary>
    public class ModSettings
    {
        public static ModSettings Instance { get; private set; }
        private static UnityModManager.ModEntry _modEntry;

        private static bool _loadFailed = false;

        public bool EnableDebugLogging { get; set; } = false;
        public bool ShowAIThoughts { get; set; } = false;

        public bool EnableAISpeech { get; set; } = true;

        public bool EnableVictoryBark { get; set; } = true;

        public bool EnableCombatReport { get; set; } = true;

        public bool EnableAlliedNPCAI { get; set; } = false;

        public bool EnableShipCombatAI { get; set; } = false;

        public bool EnableDecisionOverlay { get; set; } = false;

        public float DecisionOverlayScale { get; set; } = 1.0f;

        public bool EnableLLMVisualOverlay { get; set; } = false;

        public bool EnableLLMCombatAI { get; set; } = false;

        public bool EnableTrainingDataCollection { get; set; } = false;

        public bool EnableLLMCommander { get; set; } = true;

        public bool EnableTacticalMemory { get; set; } = true;

        public bool ShowLLMOverlay { get; set; } = true;

        public string LLMJudgeModel { get; set; } = "";

        public int MaxCombatReports { get; set; } = 10;

        private Language _uiLanguage = Language.English;

        /// <summary>Saved UI language; a value no longer offered (the retired Korean option) falls back to English.</summary>
        public Language UILanguage
        {
            get => _uiLanguage;
            set => _uiLanguage = System.Enum.IsDefined(typeof(Language), value) ? value : Language.English;
        }

        public float UIScale { get; set; } = 1.5f;

        public bool ShowAdvancedTabs { get; set; } = false;

        /// <summary>Machine Spirit (LLM-powered voidship AI companion) settings</summary>
        public MachineSpiritConfig MachineSpirit { get; set; } = new MachineSpiritConfig();

        public bool ControlMainCharacter { get; set; } = true;

        #region Performance Settings (Global)

        public int MaxEnemiesToAnalyze { get; set; } = 8;

        public int MaxPositionsToEvaluate { get; set; } = 25;

        public int MaxClusters { get; set; } = 5;

        public int MaxTilesPerEnemy { get; set; } = 100;

        #endregion

        public CharacterSettings DefaultSettings { get; set; } = new CharacterSettings();

        public CharacterSettings GetOrCreateSettings(string characterId, string characterName = null)
        {
            if (string.IsNullOrEmpty(characterId))
                return DefaultSettings;

            var perSave = PerSaveSettings.Instance;
            if (!perSave.CharacterSettings.TryGetValue(characterId, out var settings))
            {
                settings = new CharacterSettings
                {
                    CharacterId = characterId,
                    CharacterName = characterName ?? characterId,
                    EnableCustomAI = DefaultSettings.EnableCustomAI,
                    Role = DefaultSettings.Role,
                    RangePreference = DefaultSettings.RangePreference,
                    UseBuffsBeforeAttack = DefaultSettings.UseBuffsBeforeAttack,
                    FinishLowHPEnemies = DefaultSettings.FinishLowHPEnemies,
                    AvoidFriendlyFire = DefaultSettings.AvoidFriendlyFire,
                    AllowRetreat = DefaultSettings.AllowRetreat,
                    SeekCover = DefaultSettings.SeekCover,
                    ConserveAmmo = DefaultSettings.ConserveAmmo,
                    HealAtHPPercent = DefaultSettings.HealAtHPPercent,
                    UseKillSimulator = DefaultSettings.UseKillSimulator,
                    UseAoEOptimization = DefaultSettings.UseAoEOptimization,
                    UsePredictiveMovement = DefaultSettings.UsePredictiveMovement,
                    EnableWeaponSetRotation = DefaultSettings.EnableWeaponSetRotation,
                    EnableLLMJudge = DefaultSettings.EnableLLMJudge
                };
                perSave.CharacterSettings[characterId] = settings;
            }

            if (!string.IsNullOrEmpty(characterName))
                settings.CharacterName = characterName;

            return settings;
        }

        public void SaveCharacterSettings()
        {
            PerSaveSettings.Save();
        }

        #region Save/Load

        private static string GetSettingsPath()
        {
            return Path.Combine(_modEntry.Path, "settings.json");
        }

        public static void Load(UnityModManager.ModEntry modEntry)
        {
            _modEntry = modEntry;
            try
            {
                string path = GetSettingsPath();

                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var settings = JsonConvert.DeserializeObject<ModSettings>(json);
                    if (settings != null)
                    {
                        Instance = settings;
                        if (Instance.MachineSpirit == null)
                            Instance.MachineSpirit = new MachineSpiritConfig();
                        if (Instance.DefaultSettings == null)
                            Instance.DefaultSettings = new CharacterSettings();
                        _loadFailed = false;
                        Log.Persistence.Info("Settings loaded successfully");
                    }
                    else
                    {
                        PersistenceUtils.BackupCorruptedFile(path, "[ModSettings]", "deserialize returned null");
                        _loadFailed = true;
                        Log.Persistence.Warn("settings.json deserialize returned null → using empty settings, saving blocked. Check the .corrupted-* backup.");
                        Instance = new ModSettings();
                    }
                }
                else
                {
                    Log.Persistence.Info("Settings file not found, creating default settings.json");
                    Instance = new ModSettings();
                    Save();
                }
            }
            catch (Exception ex)
            {
                PersistenceUtils.BackupCorruptedFile(GetSettingsPath(), "[ModSettings]", ex.Message);
                _loadFailed = true;
                Log.Persistence.Error($"Failed to load settings: {ex.Message}. Saving blocked — check the .corrupted-* backup.");
                Instance = new ModSettings();
            }

            if (Instance.MachineSpirit.MaxTokens < 500)
            {
                Instance.MachineSpirit.MaxTokens = 500;
                Save();
            }

            AIConfig.Load(modEntry.Path);
        }

        public static void Save()
        {
            if (Instance == null || _modEntry == null) return;

            if (_loadFailed || PersistenceUtils.HasCorruptedBackup(GetSettingsPath()))
            {
                Log.Persistence.Warn("settings.json Save blocked — unresolved corruption. Saving resumes once the settings.json.corrupted-* backup is deleted after recovery.");
                return;
            }

            try
            {
                string path = GetSettingsPath();

                if (File.Exists(path))
                {
                    var attrs = File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        Log.Persistence.Error($"settings.json is read-only. " +
                            "Check OneDrive, antivirus, backup tools or a manual attribute change. Setting changes will not be saved.");
                        return;
                    }
                }

                string json = JsonConvert.SerializeObject(Instance, Formatting.Indented);
                File.WriteAllText(path, json);
                Log.Persistence.Debug("Settings saved");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error($"Failed to save settings: {ex.Message} ({ex.GetType().Name})");
            }
        }

        #endregion
    }
}
