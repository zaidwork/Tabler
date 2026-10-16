using System;
using System.IO;

namespace DoubleShoter.Helpers
{
    public static class AppPaths
    {
        public static string AppDataFolder { get; }
        public static string DbPath { get; }
        public static string SettingsPath { get; }
        public static string ImagesPath { get; }
        public static string LogPath { get; }
        public static string OldLogPath { get; }

        public static string AutoBackupsPath { get; }

        static AppPaths()
        {
            // Set AppDataFolder to %localappdata%\DoubleShoter
            AppDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DoubleShoter");
            
            // Define subpaths
            DbPath = Path.Combine(AppDataFolder, "double_shoter.db");
            SettingsPath = Path.Combine(AppDataFolder, "app_settings.json");
            ImagesPath = Path.Combine(AppDataFolder, "Images");
            AutoBackupsPath = Path.Combine(AppDataFolder, "AutoBackups");
            LogPath = Path.Combine(AppDataFolder, "crash.log");
            OldLogPath = Path.Combine(AppDataFolder, "crash.old.log");
        }

        public static void EnsureDirectoriesCreated()
        {
            try
            {
                if (!Directory.Exists(AppDataFolder))
                {
                    Directory.CreateDirectory(AppDataFolder);
                }
                if (!Directory.Exists(ImagesPath))
                {
                    Directory.CreateDirectory(ImagesPath);
                }
                if (!Directory.Exists(AutoBackupsPath))
                {
                    Directory.CreateDirectory(AutoBackupsPath);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to ensure directories: {ex.Message}");
            }
        }

        public static void MigrateIfNeeded()
        {
            try
            {
                EnsureDirectoriesCreated();

                string oldBaseDir = AppDomain.CurrentDomain.BaseDirectory;
                string oldDbPath = Path.Combine(oldBaseDir, "double_shoter.db");
                string oldSettingsPath = Path.Combine(oldBaseDir, "app_settings.json");
                string oldImagesPath = Path.Combine(oldBaseDir, "Images");

                // 1. Migrate Database (if not present in AppData)
                if (File.Exists(oldDbPath) && !File.Exists(DbPath))
                {
                    try
                    {
                        File.Copy(oldDbPath, DbPath, false);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to migrate database: {ex.Message}");
                    }
                }

                // 2. Migrate Settings (if not present in AppData)
                if (File.Exists(oldSettingsPath) && !File.Exists(SettingsPath))
                {
                    try
                    {
                        File.Copy(oldSettingsPath, SettingsPath, false);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to migrate settings: {ex.Message}");
                    }
                }

                // 3. Migrate Images from BaseDirectory\Images to AppData\Images
                if (Directory.Exists(oldImagesPath))
                {
                    try
                    {
                        foreach (string file in Directory.GetFiles(oldImagesPath, "*.*", SearchOption.AllDirectories))
                        {
                            string fileName = Path.GetFileName(file);
                            if (string.IsNullOrEmpty(fileName)) continue;

                            string destFile = Path.Combine(ImagesPath, fileName);
                            if (!File.Exists(destFile))
                            {
                                File.Copy(file, destFile, false);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to migrate images: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error during migration: {ex.Message}");
            }
        }
    }
}
