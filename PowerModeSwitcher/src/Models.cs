using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    [DataContract]
    public class PowerMode
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string Name { get; set; }

        [DataMember]
        public string Description { get; set; }

        [DataMember]
        public string IconKey { get; set; }

        [DataMember]
        public string ColorHex { get; set; }

        [DataMember]
        public int AcDisplayMinutes { get; set; }

        [DataMember]
        public int DcDisplayMinutes { get; set; }

        [DataMember]
        public int AcSleepMinutes { get; set; }

        [DataMember]
        public int DcSleepMinutes { get; set; }

        // "balanced", "high", "ultimate", or "" (keep current)
        [DataMember]
        public string PowerPlanPreference { get; set; }

        // Enables 1ms timer, Do Not Disturb, Game Mode, 240Hz/max-Hz check, PCIe/USB anti-stutter
        [DataMember]
        public bool GameBoost { get; set; }

        // Switches DDC/CI monitor preset (configurable VCP code and preset values)
        [DataMember]
        public bool MonitorFpsPreset { get; set; }

        // Locks input method to US English while active, restores Chinese IME when leaving
        [DataMember]
        public bool LockEnglishIme { get; set; }

        public PowerMode Clone()
        {
            return new PowerMode
            {
                Id = this.Id,
                Name = this.Name,
                Description = this.Description,
                IconKey = this.IconKey,
                ColorHex = this.ColorHex,
                AcDisplayMinutes = this.AcDisplayMinutes,
                DcDisplayMinutes = this.DcDisplayMinutes,
                AcSleepMinutes = this.AcSleepMinutes,
                DcSleepMinutes = this.DcSleepMinutes,
                PowerPlanPreference = this.PowerPlanPreference,
                GameBoost = this.GameBoost,
                MonitorFpsPreset = this.MonitorFpsPreset,
                LockEnglishIme = this.LockEnglishIme
            };
        }

        public Color GetDrawingColor()
        {
            try
            {
                if (!string.IsNullOrEmpty(ColorHex))
                {
                    return ColorTranslator.FromHtml(ColorHex);
                }
            }
            catch { }
            return Color.FromArgb(10, 132, 255);
        }

        public System.Windows.Media.Color GetMediaColor()
        {
            Color c = GetDrawingColor();
            return System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        public string GetEffectiveIconKey()
        {
            if (!string.IsNullOrEmpty(IconKey)) return IconKey;
            if (Id == "home") return "home";
            if (Id == "office") return "office";
            if (Id == "always-on") return "sun";
            if (Id == "gaming") return "gamepad";
            return "spark";
        }

        public string GetEffectivePlan()
        {
            if (!string.IsNullOrEmpty(PowerPlanPreference)) return PowerPlanPreference;
            return "balanced";
        }

        public bool Matches(PowerStateSnapshot snap)
        {
            bool timeoutsMatch = snap.AcDisplayMinutes == AcDisplayMinutes
                && snap.AcSleepMinutes == AcSleepMinutes
                && (!snap.HasBattery || (snap.DcDisplayMinutes == DcDisplayMinutes && snap.DcSleepMinutes == DcSleepMinutes));
            if (!timeoutsMatch) return false;

            string pref = PowerPlanPreference;
            if (!string.IsNullOrEmpty(pref) && !string.IsNullOrEmpty(snap.SchemeKind))
            {
                if (!string.Equals(pref, snap.SchemeKind, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        public string GetCompactSubtitle(bool hasBattery)
        {
            string acDisp = AcDisplayMinutes <= 0 ? "永不熄屏" : (PowerManager.FormatMinutes(AcDisplayMinutes) + "熄屏");
            string acSleep = AcSleepMinutes <= 0 ? "不睡眠" : (PowerManager.FormatMinutes(AcSleepMinutes) + "睡眠");

            if (GameBoost)
            {
                string planLabel = PowerManager.FormatPlanKind(GetEffectivePlan());
                return MonitorFpsPreset
                    ? (planLabel + " · FPS 预设 · 免打扰")
                    : (planLabel + " · " + acDisp + " · 免打扰");
            }

            string planPrefix = "";
            string p = GetEffectivePlan();
            if (p == "high" || p == "ultimate")
            {
                planPrefix = PowerManager.FormatPlanKind(p) + " · ";
            }

            string ac = planPrefix + acDisp + " · " + acSleep;
            if (!hasBattery) return ac;

            string dcDisp = DcDisplayMinutes <= 0 ? "永不熄屏" : (PowerManager.FormatMinutes(DcDisplayMinutes) + "熄屏");
            return "插电 " + ac + "  |  电池 " + dcDisp;
        }
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember]
        public bool ShowNotifications { get; set; }

        [DataMember]
        public string ThemePreference { get; set; }

        [DataMember]
        public string LastAppliedModeId { get; set; }

        [DataMember]
        public bool AutoGameSwitchEnabled { get; set; }

        [DataMember]
        public List<string> WatchedGameProcesses { get; set; }

        [DataMember]
        public bool HasAddedDefaultGamingMode { get; set; }

        [DataMember]
        public bool HasEnabledDefaultMonitorFps { get; set; }

        [DataMember]
        public bool HasEnabledDefaultImeLock { get; set; }

        // "off", "game", "always"
        [DataMember]
        public string WinKeyGuardMode { get; set; }

        [DataMember]
        public bool HasInitializedWinKeyGuard { get; set; }

        [DataMember]
        public bool GlobalHotkeysEnabled { get; set; }

        [DataMember]
        public int MonitorVcpCode { get; set; }

        [DataMember]
        public int MonitorFpsPresetValue { get; set; }

        [DataMember]
        public int MonitorNormalPresetValue { get; set; }

        [DataMember]
        public List<PowerMode> Modes { get; set; }

        public AppConfig()
        {
            ShowNotifications = true;
            ThemePreference = "auto";
            AutoGameSwitchEnabled = true;
            WinKeyGuardMode = "always";
            GlobalHotkeysEnabled = false;
            MonitorVcpCode = MonitorControl.VcpDisplayMode;
            MonitorFpsPresetValue = (int)MonitorControl.PresetFps;
            MonitorNormalPresetValue = (int)MonitorControl.PresetOff;
            WatchedGameProcesses = new List<string>();
            Modes = new List<PowerMode>();
        }
    }

    public static class ConfigStore
    {
        private const string StartupAppName = "PowerModeSwitcher";

        public static string ConfigPath
        {
            get
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(dir, "modes.json");
            }
        }

        public static string ExecutablePath
        {
            get { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
        }

        public static bool IsSystemDarkMode()
        {
            return PlatformUtil.IsSystemDarkMode();
        }

        public static bool ResolveIsDark(string themePreference)
        {
            return PlatformUtil.ResolveIsDark(themePreference);
        }

        public static PowerMode CreateDefaultGamingMode()
        {
            return new PowerMode
            {
                Id = "gaming",
                Name = "游戏模式",
                Description = "卓越性能、1ms 高精度计时与免打扰",
                IconKey = "gamepad",
                ColorHex = "#FF375F",
                AcDisplayMinutes = 0,
                DcDisplayMinutes = 0,
                AcSleepMinutes = 0,
                DcSleepMinutes = 0,
                PowerPlanPreference = "ultimate",
                GameBoost = true,
                MonitorFpsPreset = true,
                LockEnglishIme = true
            };
        }

        public static List<PowerMode> CreateDefaultModes()
        {
            return new List<PowerMode>
            {
                new PowerMode
                {
                    Id = "home",
                    Name = "在家模式",
                    Description = "延长熄屏，插电不待机",
                    IconKey = "home",
                    ColorHex = "#30D158",
                    AcDisplayMinutes = 30,
                    DcDisplayMinutes = 15,
                    AcSleepMinutes = 0,
                    DcSleepMinutes = 30,
                    PowerPlanPreference = "balanced",
                    GameBoost = false
                },
                new PowerMode
                {
                    Id = "office",
                    Name = "办公外出",
                    Description = "快速熄屏，省电护隐私",
                    IconKey = "office",
                    ColorHex = "#0A84FF",
                    AcDisplayMinutes = 5,
                    DcDisplayMinutes = 3,
                    AcSleepMinutes = 15,
                    DcSleepMinutes = 10,
                    PowerPlanPreference = "balanced",
                    GameBoost = false
                },
                CreateDefaultGamingMode()
            };
        }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    byte[] bytes = File.ReadAllBytes(ConfigPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                        AppConfig cfg = serializer.ReadObject(ms) as AppConfig;
                        if (cfg != null && cfg.Modes != null && cfg.Modes.Count > 0)
                        {
                            bool dirty = false;
                            if (string.IsNullOrEmpty(cfg.ThemePreference))
                            {
                                cfg.ThemePreference = "auto";
                                dirty = true;
                            }
                            if (cfg.WatchedGameProcesses == null)
                            {
                                cfg.WatchedGameProcesses = new List<string>();
                                dirty = true;
                            }

                            bool hasGaming = false;
                            foreach (PowerMode m in cfg.Modes)
                            {
                                if (string.IsNullOrEmpty(m.Id)) { m.Id = Guid.NewGuid().ToString("N"); dirty = true; }
                                if (string.IsNullOrEmpty(m.IconKey)) { m.IconKey = m.GetEffectiveIconKey(); dirty = true; }
                                if (string.IsNullOrEmpty(m.PowerPlanPreference)) { m.PowerPlanPreference = "balanced"; dirty = true; }
                                if (m.Id == "gaming" || m.GameBoost) hasGaming = true;
                            }

                            // Smooth one-time upgrade for existing users: append Gaming Mode preset
                            if (!cfg.HasAddedDefaultGamingMode)
                            {
                                if (!hasGaming)
                                {
                                    cfg.Modes.Add(CreateDefaultGamingMode());
                                }
                                cfg.HasAddedDefaultGamingMode = true;
                                cfg.AutoGameSwitchEnabled = true;
                                dirty = true;
                            }

                            if (!cfg.HasEnabledDefaultMonitorFps)
                            {
                                foreach (PowerMode m in cfg.Modes)
                                {
                                    if (m.Id == "gaming" || m.GameBoost)
                                    {
                                        m.MonitorFpsPreset = true;
                                    }
                                }
                                cfg.HasEnabledDefaultMonitorFps = true;
                                dirty = true;
                            }

                            if (!cfg.HasEnabledDefaultImeLock)
                            {
                                foreach (PowerMode m in cfg.Modes)
                                {
                                    if (m.Id == "gaming" || m.GameBoost)
                                    {
                                        m.LockEnglishIme = true;
                                    }
                                }
                                cfg.HasEnabledDefaultImeLock = true;
                                dirty = true;
                            }

                            if (!cfg.HasInitializedWinKeyGuard)
                            {
                                if (string.IsNullOrEmpty(cfg.WinKeyGuardMode))
                                {
                                    cfg.WinKeyGuardMode = "always";
                                }
                                cfg.HasInitializedWinKeyGuard = true;
                                dirty = true;
                            }

                            if (cfg.MonitorVcpCode <= 0 || cfg.MonitorVcpCode > 255)
                            {
                                cfg.MonitorVcpCode = MonitorControl.VcpDisplayMode;
                                cfg.MonitorFpsPresetValue = (int)MonitorControl.PresetFps;
                                cfg.MonitorNormalPresetValue = (int)MonitorControl.PresetOff;
                                dirty = true;
                            }
                            else
                            {
                                if (cfg.MonitorFpsPresetValue <= 0 || cfg.MonitorFpsPresetValue > 65535)
                                {
                                    cfg.MonitorFpsPresetValue = (int)MonitorControl.PresetFps;
                                    dirty = true;
                                }
                                if (cfg.MonitorNormalPresetValue < 0 || cfg.MonitorNormalPresetValue > 65535)
                                {
                                    cfg.MonitorNormalPresetValue = (int)MonitorControl.PresetOff;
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

            AppConfig def = new AppConfig();
            def.HasAddedDefaultGamingMode = true;
            def.HasEnabledDefaultMonitorFps = true;
            def.HasEnabledDefaultImeLock = true;
            def.HasInitializedWinKeyGuard = true;
            def.WinKeyGuardMode = "always";
            def.Modes = CreateDefaultModes();
            Save(def);
            return def;
        }

        public static void Save(AppConfig config)
        {
            if (config == null) return;
            using (MemoryStream ms = new MemoryStream())
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                serializer.WriteObject(ms, config);
                string rawJson = Encoding.UTF8.GetString(ms.ToArray());
                string formatted = PlatformUtil.FormatJson(rawJson);
                PlatformUtil.WriteTextAtomic(ConfigPath, formatted);
            }
        }

        public static bool IsAutoStartEnabled()
        {
            return PlatformUtil.IsAutoStartEnabled(StartupAppName, ExecutablePath);
        }

        public static void SetAutoStart(bool enable)
        {
            PlatformUtil.SetAutoStart(StartupAppName, ExecutablePath, enable);
        }

        public static string NormalizeProcessName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim();
        }
    }
}
