using System;
using System.IO;
using Newtonsoft.Json;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Settings
{
    /// <summary>
    ///
    /// </summary>
    [Serializable]
    public class AoEConfig
    {
        [JsonProperty("maxPlayerAlliesHit")]
        public int MaxPlayerAlliesHit { get; set; } = 0;

        [JsonProperty("minClusterSize")]
        public int MinClusterSize { get; set; } = 2;

        [JsonProperty("selfAoeMinAdjacentEnemies")]
        public int SelfAoeMinAdjacentEnemies { get; set; } = 1;
    }

    /// <summary>
    ///
    /// </summary>
    [Serializable]
    public class WeaponRotationConfig
    {
        [JsonProperty("maxSwitchesPerTurn")]
        public int MaxSwitchesPerTurn { get; set; } = 2;
    }

    /// <summary>
    ///
    /// </summary>
    [Serializable]
    public class AIConfig
    {
        [JsonProperty("aoe")]
        public AoEConfig AoE { get; set; } = new AoEConfig();

        [JsonProperty("weaponRotation")]
        public WeaponRotationConfig WeaponRotation { get; set; } = new WeaponRotationConfig();

        public static AIConfig Instance { get; private set; }

        private static string _modPath;

        private static bool _loadFailed = false;

        public static AIConfig CreateDefault()
        {
            return new AIConfig
            {
                AoE = new AoEConfig(),
                WeaponRotation = new WeaponRotationConfig()
            };
        }

        public static void Load(string modPath)
        {
            _modPath = modPath;
            string configPath = Path.Combine(modPath, "aiconfig.json");
            bool fileExisted = File.Exists(configPath);

            try
            {
                if (fileExisted)
                {
                    string json = File.ReadAllText(configPath);
                    var config = JsonConvert.DeserializeObject<AIConfig>(json);

                    if (config != null)
                    {
                        Instance = config;
                        _loadFailed = false;

                        if (Instance.AoE == null) Instance.AoE = new AoEConfig();
                        if (Instance.WeaponRotation == null) Instance.WeaponRotation = new WeaponRotationConfig();

                        Log.Persistence.Info($"[AIConfig] Loaded from {configPath}");
                        return;
                    }
                    PersistenceUtils.BackupCorruptedFile(configPath, "[AIConfig]", "deserialize returned null");
                    _loadFailed = true;
                    Log.Persistence.Warn("[AIConfig] aiconfig.json deserialize returned null → using empty config, saving blocked.");
                    Instance = CreateDefault();
                    return;
                }
            }
            catch (Exception ex)
            {
                PersistenceUtils.BackupCorruptedFile(configPath, "[AIConfig]", ex.Message);
                _loadFailed = true;
                Log.Persistence.Error($"[AIConfig] Failed to load: {ex.Message}. Saving blocked — check the .corrupted-* backup.");
                Instance = CreateDefault();
                return;
            }

            Instance = CreateDefault();
            Save();
            Log.Persistence.Info("[AIConfig] Created default aiconfig.json");
        }

        public static void Save()
        {
            if (string.IsNullOrEmpty(_modPath))
            {
                Log.Persistence.Error("[AIConfig] Cannot save - modPath not set");
                return;
            }

            string configPath = Path.Combine(_modPath, "aiconfig.json");

            if (_loadFailed || PersistenceUtils.HasCorruptedBackup(configPath))
            {
                Log.Persistence.Warn("[AIConfig] Save blocked — unresolved corruption. Saving resumes once the aiconfig.json.corrupted-* backup is deleted after recovery.");
                return;
            }

            try
            {
                if (Instance == null) Instance = CreateDefault();

                if (File.Exists(configPath))
                {
                    var attrs = File.GetAttributes(configPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        Log.Persistence.Error($"[AIConfig] aiconfig.json is read-only. " +
                            "Check OneDrive, antivirus, backup tools or a manual attribute change. Setting changes will not be saved.");
                        return;
                    }
                }

                string json = JsonConvert.SerializeObject(Instance, Formatting.Indented);
                File.WriteAllText(configPath, json);
                Log.Persistence.Debug("[AIConfig] Settings saved to aiconfig.json");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error($"[AIConfig] Failed to save: {ex.Message} ({ex.GetType().Name})");
            }
        }

        public static AoEConfig GetAoEConfig()
        {
            return Instance?.AoE ?? new AoEConfig();
        }

        public static WeaponRotationConfig GetWeaponRotationConfig()
        {
            return Instance?.WeaponRotation ?? new WeaponRotationConfig();
        }
    }
}
