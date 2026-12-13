using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PowerModeSwitcher
{
    public class GamingEngine : IDisposable
    {
        private const string GameBarRegPath = @"Software\Microsoft\GameBar";
        private const string ProfileUnrestricted = "Microsoft.QuietHoursProfile.Unrestricted";
        private const string ProfilePriorityOnly = "Microsoft.QuietHoursProfile.PriorityOnly";

        private static readonly Guid CLSID_QuietHoursSettings = new Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF");

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DM_DISPLAYFREQUENCY = 0x400000;
        private const int CDS_UPDATEREGISTRY = 0x01;

        [ComImport]
        [Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IQuietHoursSettings
        {
            string UserSelectedProfile
            {
                [return: MarshalAs(UnmanagedType.LPWStr)]
                get;
                [param: MarshalAs(UnmanagedType.LPWStr)]
                set;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettings(ref DEVMODE lpDevMode, int dwFlags);

        private readonly ImeController _imeController;
        private bool _boostActive;
        private bool _timerActive;
        private bool _dndManagedByUs;
        private bool _monitorFpsActive;
        private string _savedDndProfile = ProfileUnrestricted;

        public bool IsBoostActive { get { return _boostActive; } }
        public bool IsMonitorFpsActive { get { return _monitorFpsActive; } }
        public bool IsEnglishImeLocked { get { return _imeController.IsEnglishLocked; } }
        public int CurrentRefreshRateHz { get; private set; }

        public GamingEngine()
        {
            _imeController = new ImeController();
            CurrentRefreshRateHz = ReadCurrentRefreshRate();
        }

        public void SetBoostActive(bool enable)
        {
            if (enable)
            {
                if (!_timerActive)
                {
                    if (timeBeginPeriod(1) == 0)
                    {
                        _timerActive = true;
                    }
                }
                EnableDoNotDisturb();
                EnsureWindowsGameMode();
                EnsureMaxRefreshRate();
                _boostActive = true;
            }
            else
            {
                if (_timerActive)
                {
                    timeEndPeriod(1);
                    _timerActive = false;
                }
                if (_boostActive || _dndManagedByUs)
                {
                    RestoreDoNotDisturb();
                }
                CurrentRefreshRateHz = ReadCurrentRefreshRate();
                _boostActive = false;
            }
        }

        public static string GetSystemDndProfile()
        {
            object raw = null;
            try
            {
                Type t = Type.GetTypeFromCLSID(CLSID_QuietHoursSettings);
                if (t == null) return null;
                raw = Activator.CreateInstance(t);
                IQuietHoursSettings qh = raw as IQuietHoursSettings;
                if (qh != null)
                {
                    return qh.UserSelectedProfile;
                }
            }
            catch { }
            finally
            {
                if (raw != null && Marshal.IsComObject(raw))
                {
                    try { Marshal.ReleaseComObject(raw); } catch { }
                }
            }
            return null;
        }

        public static bool SetSystemDndProfile(string profileId)
        {
            object raw = null;
            try
            {
                Type t = Type.GetTypeFromCLSID(CLSID_QuietHoursSettings);
                if (t == null) return false;
                raw = Activator.CreateInstance(t);
                IQuietHoursSettings qh = raw as IQuietHoursSettings;
                if (qh != null)
                {
                    qh.UserSelectedProfile = profileId;
                    return true;
                }
            }
            catch { }
            finally
            {
                if (raw != null && Marshal.IsComObject(raw))
                {
                    try { Marshal.ReleaseComObject(raw); } catch { }
                }
            }
            return false;
        }

        public static void ApplyDndForMode(bool enableDnd)
        {
            SetSystemDndProfile(enableDnd ? ProfilePriorityOnly : ProfileUnrestricted);
        }

        private void EnableDoNotDisturb()
        {
            if (!_dndManagedByUs)
            {
                string current = GetSystemDndProfile();
                // Default restore target to Unrestricted unless explicitly set otherwise
                _savedDndProfile = string.IsNullOrEmpty(current) ? ProfileUnrestricted : current;
                // If already PriorityOnly from a previous game session, still restore to Unrestricted when leaving
                if (string.Equals(_savedDndProfile, ProfilePriorityOnly, StringComparison.OrdinalIgnoreCase))
                {
                    _savedDndProfile = ProfileUnrestricted;
                }
            }
            if (SetSystemDndProfile(ProfilePriorityOnly))
            {
                _dndManagedByUs = true;
            }
        }

        private void RestoreDoNotDisturb()
        {
            string target = string.IsNullOrEmpty(_savedDndProfile) ? ProfileUnrestricted : _savedDndProfile;
            SetSystemDndProfile(target);
            _dndManagedByUs = false;
        }

        public int ReadCurrentRefreshRate()
        {
            try
            {
                DEVMODE dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm))
                {
                    return dm.dmDisplayFrequency;
                }
            }
            catch { }
            return 0;
        }

        private void EnsureMaxRefreshRate()
        {
            try
            {
                DEVMODE cur = new DEVMODE();
                cur.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref cur)) return;

                CurrentRefreshRateHz = cur.dmDisplayFrequency;
                int maxHz = cur.dmDisplayFrequency;

                DEVMODE probe = new DEVMODE();
                probe.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                int i = 0;
                while (EnumDisplaySettings(null, i, ref probe))
                {
                    if (probe.dmPelsWidth == cur.dmPelsWidth &&
                        probe.dmPelsHeight == cur.dmPelsHeight &&
                        probe.dmBitsPerPel == cur.dmBitsPerPel &&
                        probe.dmDisplayFrequency > maxHz)
                    {
                        maxHz = probe.dmDisplayFrequency;
                    }
                    i++;
                }

                if (maxHz > cur.dmDisplayFrequency && maxHz <= 540)
                {
                    cur.dmDisplayFrequency = maxHz;
                    cur.dmFields = DM_DISPLAYFREQUENCY;
                    if (ChangeDisplaySettings(ref cur, CDS_UPDATEREGISTRY) == 0)
                    {
                        CurrentRefreshRateHz = maxHz;
                    }
                }
            }
            catch { }
        }

        private void EnsureWindowsGameMode()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(GameBarRegPath))
                {
                    if (key != null)
                    {
                        key.SetValue("AutoGameModeEnabled", 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch { }
        }

        public void SetMonitorFpsActive(bool enable, bool synchronous)
        {
            if (enable)
            {
                _monitorFpsActive = true;
                uint fpsPreset = MonitorControl.ActivePresetFps;
                if (synchronous)
                    MonitorControl.SetDisplayPresetSync(fpsPreset);
                else
                    MonitorControl.SetDisplayPresetAsync(fpsPreset);
            }
            else if (_monitorFpsActive)
            {
                _monitorFpsActive = false;
                uint offPreset = MonitorControl.ActivePresetOff;
                if (synchronous)
                    MonitorControl.SetDisplayPresetSync(offPreset);
                else
                    MonitorControl.SetDisplayPresetAsync(offPreset);
            }
            else if (!synchronous)
            {
                // Even if our in-memory flag was cleared (e.g. after restart), recover if monitor is stuck in FPS preset
                MonitorControl.RestoreFromFpsIfStuckAsync();
            }
        }

        public void SetEnglishImeLock(bool enable)
        {
            _imeController.SetEnglishLock(enable);
        }

        public void Dispose()
        {
            SetBoostActive(false);
            SetMonitorFpsActive(false, true);
            _imeController.Dispose();
        }
    }
}
