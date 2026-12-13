using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using LittleTools.Shared;

namespace BatteryHub
{
    public enum DeviceKind
    {
        Unknown = 0,
        Mouse = 1,
        Keyboard = 2,
        Headset = 3,
        Gamepad = 4,
        Speaker = 5,
        Other = 6
    }

    public enum ConnectionKind
    {
        Unknown = 0,
        Wireless24G = 1,
        Bluetooth = 2,
        Wired = 3,
        XboxWireless = 4
    }

    public enum BatteryState
    {
        Normal = 0,
        Charging = 1,
        Full = 2,
        Sleeping = 3,
        Offline = 4
    }

    public sealed class BatteryDevice
    {
        public string Id;
        public string RawName;
        public string DisplayName;
        public string ProviderName;
        public DeviceKind Kind;
        public ConnectionKind Connection;
        public BatteryState State;
        public bool HasBattery;
        public int Percent;
        public bool IsFromCache;
        public DateTime LastUpdatedUtc;
        public string FirmwareVersion;
        public string DetailNote;
        public bool IsLowBattery;

        public BatteryDevice()
        {
            Id = "";
            RawName = "";
            DisplayName = "";
            ProviderName = "";
            Percent = -1;
            FirmwareVersion = "";
            DetailNote = "";
            LastUpdatedUtc = DateTime.UtcNow;
        }

        public BatteryDevice Clone()
        {
            BatteryDevice copy = new BatteryDevice();
            copy.Id = Id;
            copy.RawName = RawName;
            copy.DisplayName = DisplayName;
            copy.ProviderName = ProviderName;
            copy.Kind = Kind;
            copy.Connection = Connection;
            copy.State = State;
            copy.HasBattery = HasBattery;
            copy.Percent = Percent;
            copy.IsFromCache = IsFromCache;
            copy.LastUpdatedUtc = LastUpdatedUtc;
            copy.FirmwareVersion = FirmwareVersion;
            copy.DetailNote = DetailNote;
            copy.IsLowBattery = IsLowBattery;
            return copy;
        }
    }

    [DataContract]
    public class DeviceOverride
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string CustomName { get; set; }

        [DataMember]
        public string CustomKind { get; set; }

        [DataMember]
        public bool Hidden { get; set; }

        public DeviceOverride()
        {
            Id = "";
            CustomName = "";
            CustomKind = "";
        }
    }

    [DataContract]
    public class CachedDeviceBattery
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string RawName { get; set; }

        [DataMember]
        public string Kind { get; set; }

        [DataMember]
        public string Connection { get; set; }

        [DataMember]
        public int LastPercent { get; set; }

        [DataMember]
        public string LastSeenUtcIso { get; set; }

        public CachedDeviceBattery()
        {
            Id = "";
            RawName = "";
            Kind = "Unknown";
            Connection = "Unknown";
            LastPercent = -1;
            LastSeenUtcIso = "";
        }
    }

    [DataContract]
    public class BatteryConfig
    {
        [DataMember]
        public int SchemaVersion { get; set; }

        // "auto", "light", "dark"
        [DataMember]
        public string TrayThemePreference { get; set; }

        // "battery", "percent"
        [DataMember]
        public string TrayIconMode { get; set; }

        [DataMember]
        public int PollIntervalSec { get; set; }

        [DataMember]
        public bool LowBatteryAlertEnabled { get; set; }

        [DataMember]
        public int LowBatteryThresholdPct { get; set; }

        [DataMember]
        public bool ShowSleepingDevices { get; set; }

        [DataMember]
        public List<DeviceOverride> Overrides { get; set; }

        [DataMember]
        public List<CachedDeviceBattery> BatteryCache { get; set; }

        public BatteryConfig()
        {
            SchemaVersion = 1;
            TrayThemePreference = "auto";
            TrayIconMode = "battery";
            PollIntervalSec = 30;
            LowBatteryAlertEnabled = true;
            LowBatteryThresholdPct = 20;
            ShowSleepingDevices = true;
            Overrides = new List<DeviceOverride>();
            BatteryCache = new List<CachedDeviceBattery>();
        }
    }

    public static class ConfigStore
    {
        private const string StartupAppName = "BatteryHub";

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(BaseDir, "batteryhub.json"); }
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

        public static BatteryConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    byte[] bytes = File.ReadAllBytes(ConfigPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(BatteryConfig));
                        BatteryConfig cfg = serializer.ReadObject(ms) as BatteryConfig;
                        if (cfg != null)
                        {
                            Normalize(cfg);
                            return cfg;
                        }
                    }
                }
            }
            catch { }

            BatteryConfig def = new BatteryConfig();
            Save(def);
            return def;
        }

        public static void Save(BatteryConfig cfg)
        {
            if (cfg == null) return;
            Normalize(cfg);
            try
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(BatteryConfig));
                using (MemoryStream ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, cfg);
                    string raw = Encoding.UTF8.GetString(ms.ToArray());
                    string formatted = PlatformUtil.FormatJson(raw);
                    PlatformUtil.WriteTextAtomic(ConfigPath, formatted);
                }
            }
            catch { }
        }

        private static void Normalize(BatteryConfig cfg)
        {
            if (cfg.SchemaVersion <= 0) cfg.SchemaVersion = 1;
            if (string.IsNullOrEmpty(cfg.TrayThemePreference)) cfg.TrayThemePreference = "auto";
            if (!string.Equals(cfg.TrayIconMode, "percent", StringComparison.OrdinalIgnoreCase))
            {
                cfg.TrayIconMode = "battery";
            }
            else
            {
                cfg.TrayIconMode = "percent";
            }

            if (cfg.PollIntervalSec < 10) cfg.PollIntervalSec = 15;
            if (cfg.PollIntervalSec > 300) cfg.PollIntervalSec = 60;

            if (cfg.LowBatteryThresholdPct < 5) cfg.LowBatteryThresholdPct = 15;
            if (cfg.LowBatteryThresholdPct > 50) cfg.LowBatteryThresholdPct = 30;

            if (cfg.Overrides == null) cfg.Overrides = new List<DeviceOverride>();
            if (cfg.BatteryCache == null) cfg.BatteryCache = new List<CachedDeviceBattery>();
        }

        public static bool IsAutoStartEnabled()
        {
            return PlatformUtil.IsAutoStartEnabled(StartupAppName, ExecutablePath);
        }

        public static void SetAutoStart(bool enable)
        {
            PlatformUtil.SetAutoStart(StartupAppName, ExecutablePath, enable);
        }

        public static DeviceKind ParseDeviceKind(string value)
        {
            if (string.IsNullOrEmpty(value)) return DeviceKind.Unknown;
            try
            {
                return (DeviceKind)Enum.Parse(typeof(DeviceKind), value, true);
            }
            catch
            {
                return DeviceKind.Unknown;
            }
        }

        public static ConnectionKind ParseConnectionKind(string value)
        {
            if (string.IsNullOrEmpty(value)) return ConnectionKind.Unknown;
            try
            {
                return (ConnectionKind)Enum.Parse(typeof(ConnectionKind), value, true);
            }
            catch
            {
                return ConnectionKind.Unknown;
            }
        }

        public static string KindIconKey(DeviceKind kind)
        {
            switch (kind)
            {
                case DeviceKind.Mouse: return "mouse";
                case DeviceKind.Keyboard: return "keyboard";
                case DeviceKind.Headset: return "headset";
                case DeviceKind.Gamepad: return "gamepad";
                case DeviceKind.Speaker: return "headset";
                default: return "battery";
            }
        }

        public static string ConnectionLabel(ConnectionKind conn)
        {
            switch (conn)
            {
                case ConnectionKind.Wireless24G: return "2.4G";
                case ConnectionKind.Bluetooth: return "蓝牙";
                case ConnectionKind.Wired: return "有线";
                case ConnectionKind.XboxWireless: return "Xbox 无线";
                default: return "无线";
            }
        }
    }
}
