using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;
using LittleTools.Shared;

namespace ControlCenter
{
    [DataContract]
    public class ControlCenterConfig
    {
        [DataMember]
        public int SchemaVersion { get; set; }

        // "auto", "light", "dark"
        [DataMember]
        public string ThemePreference { get; set; }

        // "auto", "zh", "en"
        [DataMember]
        public string LanguagePreference { get; set; }

        [DataMember]
        public bool ManagePowerModeSwitcher { get; set; }

        [DataMember]
        public bool ManageMiniScreen { get; set; }

        [DataMember]
        public bool ManageBatteryHub { get; set; }

        [DataMember]
        public bool AutoTakeoverTrayIcons { get; set; }

        [DataMember]
        public bool RestoreWorkerTraysOnExit { get; set; }

        [DataMember]
        public bool MuteAllMicrophones { get; set; }

        [DataMember]
        public bool ShowMainMonitorSlider { get; set; }

        [DataMember]
        public bool ShowMiniScreenSlider { get; set; }

        [DataMember]
        public bool ShowVolumeSlider { get; set; }

        [DataMember]
        public bool SlidersCollapsed { get; set; }

        [DataMember]
        public bool EnableAcrylicBackdrop { get; set; }

        [DataMember]
        public bool SelfHealingEnabled { get; set; }

        [DataMember]
        public bool RelayNotifications { get; set; }

        [DataMember]
        public string PowerModeExePath { get; set; }

        [DataMember]
        public string MiniScreenExePath { get; set; }

        [DataMember]
        public string BatteryHubExePath { get; set; }

        public ControlCenterConfig()
        {
            SchemaVersion = 2;
            ThemePreference = "auto";
            LanguagePreference = "auto";
            ManagePowerModeSwitcher = true;
            ManageMiniScreen = true;
            ManageBatteryHub = true;
            AutoTakeoverTrayIcons = true;
            RestoreWorkerTraysOnExit = true;
            MuteAllMicrophones = true;
            ShowMainMonitorSlider = true;
            ShowMiniScreenSlider = true;
            ShowVolumeSlider = true;
            EnableAcrylicBackdrop = true;
            SelfHealingEnabled = true;
            RelayNotifications = true;
            PowerModeExePath = @"..\PowerModeSwitcher\PowerModeSwitcher.exe";
            MiniScreenExePath = @"..\MiniScreen\MiniScreen.exe";
            BatteryHubExePath = @"..\BatteryHub\BatteryHub.exe";
        }
    }

    public static class ConfigStore
    {
        private const string StartupAppName = "ControlCenter";
        private const string StartupRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly string[] LegacyAutoStartNames = new string[]
        {
            "PowerModeSwitcher",
            "MiniScreen",
            "BatteryHub"
        };

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(BaseDir, "controlcenter.json"); }
        }

        public static string ExecutablePath
        {
            get { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
        }

        public static string ResolveExePath(string configuredPath, string fallbackRelative)
        {
            string raw = string.IsNullOrEmpty(configuredPath) ? fallbackRelative : configuredPath;
            try
            {
                return Path.IsPathRooted(raw) ? raw : Path.GetFullPath(Path.Combine(BaseDir, raw));
            }
            catch
            {
                return raw;
            }
        }

        public static bool ResolveIsDark(string pref)
        {
            return PlatformUtil.ResolveIsDark(pref);
        }

        public static ControlCenterConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    byte[] bytes = File.ReadAllBytes(ConfigPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(ControlCenterConfig));
                        ControlCenterConfig cfg = ser.ReadObject(ms) as ControlCenterConfig;
                        if (cfg != null)
                        {
                            Normalize(cfg);
                            return cfg;
                        }
                    }
                }
            }
            catch { }

            ControlCenterConfig def = new ControlCenterConfig();
            Save(def);
            return def;
        }

        public static void Save(ControlCenterConfig cfg)
        {
            if (cfg == null) return;
            Normalize(cfg);
            try
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(ControlCenterConfig));
                using (MemoryStream ms = new MemoryStream())
                {
                    ser.WriteObject(ms, cfg);
                    string raw = Encoding.UTF8.GetString(ms.ToArray());
                    string formatted = PlatformUtil.FormatJson(raw);
                    PlatformUtil.WriteTextAtomic(ConfigPath, formatted);
                }
            }
            catch { }
        }

        private static void Normalize(ControlCenterConfig cfg)
        {
            if (cfg.SchemaVersion < 2)
            {
                cfg.EnableAcrylicBackdrop = true;
                cfg.SelfHealingEnabled = true;
                cfg.SchemaVersion = 2;
            }
            if (string.IsNullOrEmpty(cfg.ThemePreference)) cfg.ThemePreference = "auto";
            cfg.LanguagePreference = UiLocalizer.NormalizePreference(cfg.LanguagePreference);
            UiLocalizer.SetPreference(cfg.LanguagePreference);
            if (string.IsNullOrEmpty(cfg.PowerModeExePath)) cfg.PowerModeExePath = @"..\PowerModeSwitcher\PowerModeSwitcher.exe";
            if (string.IsNullOrEmpty(cfg.MiniScreenExePath)) cfg.MiniScreenExePath = @"..\MiniScreen\MiniScreen.exe";
            if (string.IsNullOrEmpty(cfg.BatteryHubExePath)) cfg.BatteryHubExePath = @"..\BatteryHub\BatteryHub.exe";
        }

        public static string ResolveToolConfigPath(string configuredExePath, string fallbackRelExe, string configFileName)
        {
            string exeFull = ResolveExePath(configuredExePath, fallbackRelExe);
            string dir = Path.GetDirectoryName(exeFull);
            return string.IsNullOrEmpty(dir) ? configFileName : Path.Combine(dir, configFileName);
        }

        public static bool IsAutoStartEnabled()
        {
            return PlatformUtil.IsAutoStartEnabled(StartupAppName, ExecutablePath);
        }

        public static void SetAutoStart(bool enable)
        {
            try
            {
                PlatformUtil.SetAutoStart(StartupAppName, ExecutablePath, enable);
            }
            catch { }
        }

        public static int CountLegacyAutoStartEntries()
        {
            int count = 0;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegPath, false))
                {
                    if (key == null) return 0;
                    for (int i = 0; i < LegacyAutoStartNames.Length; i++)
                    {
                        if (key.GetValue(LegacyAutoStartNames[i]) != null)
                        {
                            count++;
                        }
                    }
                }
            }
            catch { }
            return count;
        }

        public static void ConsolidateAutoStartToControlCenter()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegPath, true))
                {
                    if (key != null)
                    {
                        for (int i = 0; i < LegacyAutoStartNames.Length; i++)
                        {
                            if (key.GetValue(LegacyAutoStartNames[i]) != null)
                            {
                                key.DeleteValue(LegacyAutoStartNames[i], false);
                            }
                        }
                    }
                }
            }
            catch { }

            SetAutoStart(true);
        }
    }

    [DataContract]
    public class UnifiedConfigBackupDto
    {
        [DataMember]
        public int FormatVersion { get; set; }

        [DataMember]
        public string ExportedAt { get; set; }

        [DataMember]
        public string ControlCenterJson { get; set; }

        [DataMember]
        public string PowerModeJson { get; set; }

        [DataMember]
        public string MiniScreenJson { get; set; }

        [DataMember]
        public string BatteryHubJson { get; set; }
    }

    public static class ConfigBackupManager
    {
        public static bool ExportAll(ControlCenterConfig cfg, string targetPath, out int exportedCount, out string error)
        {
            exportedCount = 0;
            error = "";
            try
            {
                ConfigStore.Save(cfg);

                UnifiedConfigBackupDto bundle = new UnifiedConfigBackupDto();
                bundle.FormatVersion = 1;
                bundle.ExportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

                bundle.ControlCenterJson = ReadFileIfExists(ConfigStore.ConfigPath, ref exportedCount);
                bundle.PowerModeJson = ReadFileIfExists(
                    ConfigStore.ResolveToolConfigPath(cfg.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe", "modes.json"),
                    ref exportedCount);
                bundle.MiniScreenJson = ReadFileIfExists(
                    ConfigStore.ResolveToolConfigPath(cfg.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe", "miniscreen.json"),
                    ref exportedCount);
                bundle.BatteryHubJson = ReadFileIfExists(
                    ConfigStore.ResolveToolConfigPath(cfg.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe", "batteryhub.json"),
                    ref exportedCount);

                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(UnifiedConfigBackupDto));
                using (MemoryStream ms = new MemoryStream())
                {
                    ser.WriteObject(ms, bundle);
                    string raw = Encoding.UTF8.GetString(ms.ToArray());
                    PlatformUtil.WriteTextAtomic(targetPath, PlatformUtil.FormatJson(raw));
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool ImportAll(ControlCenterConfig currentCfg, string sourcePath, out int restoredCount, out string error)
        {
            restoredCount = 0;
            error = "";
            try
            {
                if (!File.Exists(sourcePath))
                {
                    error = "未找到备份文件";
                    return false;
                }

                byte[] bytes = File.ReadAllBytes(sourcePath);
                UnifiedConfigBackupDto bundle;
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(UnifiedConfigBackupDto));
                    bundle = ser.ReadObject(ms) as UnifiedConfigBackupDto;
                }

                if (bundle == null || bundle.FormatVersion <= 0)
                {
                    error = "备份文件格式无效";
                    return false;
                }

                if (!string.IsNullOrEmpty(bundle.ControlCenterJson))
                {
                    PlatformUtil.WriteTextAtomic(ConfigStore.ConfigPath, bundle.ControlCenterJson);
                    restoredCount++;
                }

                ControlCenterConfig nextCfg = ConfigStore.Load();
                if (!string.IsNullOrEmpty(bundle.PowerModeJson))
                {
                    string p = ConfigStore.ResolveToolConfigPath(nextCfg.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe", "modes.json");
                    WriteConfigFileSafe(p, bundle.PowerModeJson, ref restoredCount);
                }
                if (!string.IsNullOrEmpty(bundle.MiniScreenJson))
                {
                    string p = ConfigStore.ResolveToolConfigPath(nextCfg.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe", "miniscreen.json");
                    WriteConfigFileSafe(p, bundle.MiniScreenJson, ref restoredCount);
                }
                if (!string.IsNullOrEmpty(bundle.BatteryHubJson))
                {
                    string p = ConfigStore.ResolveToolConfigPath(nextCfg.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe", "batteryhub.json");
                    WriteConfigFileSafe(p, bundle.BatteryHubJson, ref restoredCount);
                }

                return restoredCount > 0;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string ReadFileIfExists(string path, ref int count)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    count++;
                    return File.ReadAllText(path, Encoding.UTF8);
                }
            }
            catch { }
            return "";
        }

        private static void WriteConfigFileSafe(string path, string content, ref int count)
        {
            if (string.IsNullOrEmpty(path)) return;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                PlatformUtil.WriteTextAtomic(path, content);
                count++;
            }
        }
    }
}
