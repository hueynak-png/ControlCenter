using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using LittleTools.Shared;

namespace MiniScreen
{
    [DataContract]
    public class ScreenConfig
    {
        [DataMember]
        public int SchemaVersion { get; set; }

        [DataMember]
        public string ComPort { get; set; }

        // "landscape" (480x320), "landscape_flipped" (480x320 180deg), "portrait" (320x480)
        [DataMember]
        public string Orientation { get; set; }

        [DataMember]
        public int Brightness { get; set; }

        // "apple_dark", "cs2_gaming", "minimal_clock"
        [DataMember]
        public string ThemeId { get; set; }

        [DataMember]
        public bool AutoGameTheme { get; set; }

        [DataMember]
        public bool AutoClockOnIdle { get; set; }

        [DataMember]
        public bool FollowDisplaySleep { get; set; }

        [DataMember]
        public int RefreshIntervalMs { get; set; }

        // "auto", "light", "dark"
        [DataMember]
        public string TrayThemePreference { get; set; }

        [DataMember]
        public string PingHost { get; set; }

        [DataMember]
        public string PowerModeConfigPath { get; set; }

        [DataMember]
        public bool AnomalyLogEnabled { get; set; }

        [DataMember]
        public int PingSpikeThresholdMs { get; set; }

        [DataMember]
        public int PingSpikeDeltaMs { get; set; }

        [DataMember]
        public double FpsDropRatio { get; set; }

        [DataMember]
        public int FpsDropMinBaseline { get; set; }

        [DataMember]
        public int FpsDropMinDelta { get; set; }

        [DataMember]
        public int FpsDropMaxTriggerFps { get; set; }

        [DataMember]
        public List<string> ExtraIgnoredDesktopProcesses { get; set; }

        [DataMember]
        public bool ShowPeripheralBattery { get; set; }

        [DataMember]
        public int FpsLogRetentionDays { get; set; }

        [DataMember]
        public int FpsLogMaxEntries { get; set; }

        public ScreenConfig()
        {
            SchemaVersion = 7;
            ComPort = "AUTO";
            Orientation = "landscape";
            Brightness = 75;
            ThemeId = "apple_dark";
            AutoGameTheme = true;
            AutoClockOnIdle = true;
            FollowDisplaySleep = false;
            RefreshIntervalMs = 1000;
            TrayThemePreference = "auto";
            PingHost = "119.29.29.29";
            PowerModeConfigPath = @"..\PowerModeSwitcher\modes.json";
            AnomalyLogEnabled = true;
            PingSpikeThresholdMs = 60;
            PingSpikeDeltaMs = 25;
            FpsDropRatio = 0.60;
            FpsDropMinBaseline = 60;
            FpsDropMinDelta = 35;
            FpsDropMaxTriggerFps = 160;
            ExtraIgnoredDesktopProcesses = new List<string>();
            ShowPeripheralBattery = true;
            FpsLogRetentionDays = 7;
            FpsLogMaxEntries = 30;
        }
    }

    [DataContract]
    internal class ExternalPowerMode
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string Name { get; set; }

        [DataMember]
        public string ColorHex { get; set; }

        [DataMember]
        public string IconKey { get; set; }

        [DataMember]
        public bool GameBoost { get; set; }
    }

    [DataContract]
    internal class ExternalPowerConfig
    {
        [DataMember]
        public string LastAppliedModeId { get; set; }

        [DataMember]
        public bool AutoGameSwitchEnabled { get; set; }

        [DataMember]
        public List<string> WatchedGameProcesses { get; set; }

        [DataMember]
        public List<ExternalPowerMode> Modes { get; set; }
    }

    public class PowerModeChoice
    {
        public string Id;
        public string Name;
        public string ColorHex;
        public string IconKey;
        public bool GameBoost;
    }

    public class HardwareSnapshot
    {
        public DateTime Timestamp;

        // CPU (AMD Ryzen)
        public bool CpuAvailable;
        public string CpuName;
        public float CpuTempC;
        public float CpuLoadPct;
        public float CpuPowerW;
        public float CpuClockGHz;

        // GPU (NVIDIA NVML)
        public bool GpuAvailable;
        public string GpuName;
        public float GpuTempC;
        public float GpuLoadPct;
        public float GpuPowerW;
        public float GpuFanPct;
        public float GpuClockMHz;
        public float GpuVramUsedGB;
        public float GpuVramTotalGB;

        // System RAM
        public float RamUsedGB;
        public float RamTotalGB;
        public float RamPct;

        // Network & Ping
        public double NetDownBytesPerSec;
        public double NetUpBytesPerSec;
        public bool HasPing;
        public int PingMs;
        public int PingSeq;
        public uint PingStatus;
        public string PingHost;
        public int PingConsecutiveFailures;

        // RTSS / ETW FPS
        public bool RtssRunning;
        public bool EtwActive;
        public uint EtwErrorCode;
        public bool HasFps;
        public float Fps;
        public float FrameTimeMs;
        public float Fps1PctLow;
        public float MaxFrameTimeMs;
        public string FpsAppName;
        public string CpuSensorNotice;

        // PowerModeSwitcher Linkage
        public string ActivePowerModeId;
        public string ActivePowerModeName;
        public string ActivePowerModeColorHex;
        public bool IsGameModeActive;
        public bool PmsLiveConnected;
        public bool PmsImeEnglishLocked;
        public bool PmsWinKeyGuarded;
        public bool PmsMonitorFpsActive;

        // BatteryHub Linkage
        public bool BatteryLiveConnected;
        public int BatteryDeviceCount;
        public int BatteryLowestPct;
        public bool BatteryAnyLowAlert;
        public bool BatteryAnyCharging;
        public bool BatteryAnySleeping;
        public string BatteryLowestDeviceName;

        public HardwareSnapshot()
        {
            CpuName = "CPU";
            GpuName = "GPU";
            PingHost = "";
            FpsAppName = "";
            CpuSensorNotice = "";
            ActivePowerModeId = "";
            ActivePowerModeName = "默认";
            ActivePowerModeColorHex = "#30D158";
            BatteryLowestPct = -1;
            BatteryLowestDeviceName = "";
        }
    }

    public static class ConfigStore
    {
        private const string StartupAppName = "MiniScreen";

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(BaseDir, "miniscreen.json"); }
        }

        public static string ExecutablePath
        {
            get { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
        }

        public static bool IsSystemDarkMode()
        {
            return PlatformUtil.IsSystemDarkMode();
        }

        public static bool ResolveIsDark(string pref)
        {
            return PlatformUtil.ResolveIsDark(pref);
        }

        public static ScreenConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    byte[] bytes = File.ReadAllBytes(ConfigPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(ScreenConfig));
                        ScreenConfig cfg = serializer.ReadObject(ms) as ScreenConfig;
                        if (cfg != null)
                        {
                            bool dirty = false;
                            if (cfg.SchemaVersion < 2)
                            {
                                cfg.AutoClockOnIdle = true;
                                if (string.IsNullOrEmpty(cfg.PingHost)) cfg.PingHost = "119.29.29.29";
                                cfg.SchemaVersion = 2;
                                dirty = true;
                            }
                            if (cfg.SchemaVersion < 3)
                            {
                                cfg.AnomalyLogEnabled = true;
                                if (cfg.PingSpikeThresholdMs <= 0) cfg.PingSpikeThresholdMs = 60;
                                if (cfg.PingSpikeDeltaMs <= 0) cfg.PingSpikeDeltaMs = 25;
                                if (cfg.FpsDropRatio <= 0.0) cfg.FpsDropRatio = 0.60;
                                if (cfg.FpsDropMinBaseline <= 0) cfg.FpsDropMinBaseline = 60;
                                if (cfg.FpsDropMinDelta <= 0) cfg.FpsDropMinDelta = 35;
                                cfg.SchemaVersion = 3;
                                dirty = true;
                            }
                            if (cfg.SchemaVersion < 4)
                            {
                                if (cfg.FpsDropMaxTriggerFps <= 0) cfg.FpsDropMaxTriggerFps = 160;
                                cfg.SchemaVersion = 4;
                                dirty = true;
                            }
                            if (cfg.SchemaVersion < 5)
                            {
                                if (cfg.ExtraIgnoredDesktopProcesses == null) cfg.ExtraIgnoredDesktopProcesses = new List<string>();
                                cfg.SchemaVersion = 5;
                                dirty = true;
                            }
                            if (cfg.SchemaVersion < 6)
                            {
                                cfg.ShowPeripheralBattery = true;
                                cfg.SchemaVersion = 6;
                                dirty = true;
                            }
                            if (cfg.SchemaVersion < 7)
                            {
                                if (cfg.FpsLogRetentionDays <= 0) cfg.FpsLogRetentionDays = 7;
                                if (cfg.FpsLogMaxEntries <= 0) cfg.FpsLogMaxEntries = 30;
                                cfg.SchemaVersion = 7;
                                dirty = true;
                            }
                            if (cfg.FpsLogRetentionDays < 1 || cfg.FpsLogRetentionDays > 90) { cfg.FpsLogRetentionDays = 7; dirty = true; }
                            if (cfg.FpsLogMaxEntries < 5 || cfg.FpsLogMaxEntries > 200) { cfg.FpsLogMaxEntries = 30; dirty = true; }
                            if (cfg.ExtraIgnoredDesktopProcesses == null)
                            {
                                cfg.ExtraIgnoredDesktopProcesses = new List<string>();
                                dirty = true;
                            }
                            if (cfg.PingSpikeThresholdMs < 20 || cfg.PingSpikeThresholdMs > 2000) { cfg.PingSpikeThresholdMs = 60; dirty = true; }
                            if (cfg.PingSpikeDeltaMs < 5 || cfg.PingSpikeDeltaMs > 1000) { cfg.PingSpikeDeltaMs = 25; dirty = true; }
                            if (cfg.FpsDropRatio < 0.2 || cfg.FpsDropRatio > 0.9) { cfg.FpsDropRatio = 0.60; dirty = true; }
                            if (cfg.FpsDropMinBaseline < 30 || cfg.FpsDropMinBaseline > 500) { cfg.FpsDropMinBaseline = 60; dirty = true; }
                            if (cfg.FpsDropMinDelta < 10 || cfg.FpsDropMinDelta > 300) { cfg.FpsDropMinDelta = 35; dirty = true; }
                            if (cfg.FpsDropMaxTriggerFps < 30 || cfg.FpsDropMaxTriggerFps > 500) { cfg.FpsDropMaxTriggerFps = 160; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.ComPort)) { cfg.ComPort = "AUTO"; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.Orientation)) { cfg.Orientation = "landscape"; dirty = true; }
                            if (cfg.Brightness < 0 || cfg.Brightness > 100) { cfg.Brightness = 75; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.ThemeId)) { cfg.ThemeId = "apple_dark"; dirty = true; }
                            if (cfg.RefreshIntervalMs != 500 && cfg.RefreshIntervalMs != 1000) { cfg.RefreshIntervalMs = 1000; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.TrayThemePreference)) { cfg.TrayThemePreference = "auto"; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.PingHost)) { cfg.PingHost = "119.29.29.29"; dirty = true; }
                            if (string.IsNullOrEmpty(cfg.PowerModeConfigPath))
                            {
                                cfg.PowerModeConfigPath = @"..\PowerModeSwitcher\modes.json";
                                dirty = true;
                            }
                            else if (string.Equals(cfg.PowerModeConfigPath, @"..\modes.json", StringComparison.OrdinalIgnoreCase))
                            {
                                string oldAbs = Path.GetFullPath(Path.Combine(BaseDir, cfg.PowerModeConfigPath));
                                string newAbs = Path.GetFullPath(Path.Combine(BaseDir, @"..\PowerModeSwitcher\modes.json"));
                                if (!File.Exists(oldAbs) && File.Exists(newAbs))
                                {
                                    cfg.PowerModeConfigPath = @"..\PowerModeSwitcher\modes.json";
                                    dirty = true;
                                }
                            }
                            if (dirty) Save(cfg);
                            return cfg;
                        }
                    }
                }
            }
            catch { }

            ScreenConfig def = new ScreenConfig();
            Save(def);
            return def;
        }

        public static void Save(ScreenConfig config)
        {
            if (config == null) return;
            try
            {
                using (MemoryStream ms = new MemoryStream())
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(ScreenConfig));
                    serializer.WriteObject(ms, config);
                    string rawJson = Encoding.UTF8.GetString(ms.ToArray());
                    string formatted = PlatformUtil.FormatJson(rawJson);
                    PlatformUtil.WriteTextAtomic(ConfigPath, formatted);
                }
            }
            catch { }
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
    }
}
