using System;
using System.IO;
using System.Linq;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Settings
{
    public static class PersistenceUtils
    {
        public static void BackupCorruptedFile(string filePath, string logPrefix, string reason)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

                if (HasCorruptedBackup(filePath))
                {
                    Log.Persistence.Debug($"{logPrefix} Backup skipped — existing .corrupted-* already present (reason: {reason})");
                    return;
                }

                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var backupPath = $"{filePath}.corrupted-{stamp}";

                File.Copy(filePath, backupPath, overwrite: false);
                Log.Persistence.Warn($"{logPrefix} Corrupted file backed up: {Path.GetFileName(backupPath)} (reason: {reason})");
            }
            catch (Exception ex)
            {
                Log.Persistence.Error($"{logPrefix} Backup failed for {filePath}: {ex.Message} ({ex.GetType().Name})");
            }
        }

        public static bool HasCorruptedBackup(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath)) return false;
                var dir = Path.GetDirectoryName(filePath);
                var pattern = Path.GetFileName(filePath) + ".corrupted-*";
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                return Directory.EnumerateFiles(dir, pattern).Any();
            }
            catch
            {
                return false;
            }
        }
    }
}
