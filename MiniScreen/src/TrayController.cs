using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;
using LittleTools.Shared;

namespace MiniScreen
{
    public sealed class TrayController : IDisposable
    {
        private const int WM_POWERBROADCAST = 0x0218;
        private const int PBT_POWERSETTINGCHANGE = 0x8013;
        private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");

        [StructLayout(LayoutKind.Sequential)]
        private struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public uint DataLength;
            public byte Data;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, uint Flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterPowerSettingNotification(IntPtr Handle);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr handle);

        private sealed class PowerMessageWindow : NativeWindow, IDisposable
        {
            private readonly TrayController _owner;
            private IntPtr _notifyHandle;

            public PowerMessageWindow(TrayController owner)
            {
                _owner = owner;
                CreateParams cp = new CreateParams();
                cp.Caption = "MiniScreenPowerWatcher";
                CreateHandle(cp);

                Guid g = GUID_CONSOLE_DISPLAY_STATE;
                _notifyHandle = RegisterPowerSettingNotification(this.Handle, ref g, 0);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_POWERBROADCAST && m.WParam.ToInt32() == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
                {
                    try
                    {
                        POWERBROADCAST_SETTING s = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(POWERBROADCAST_SETTING));
                        if (s.PowerSetting == GUID_CONSOLE_DISPLAY_STATE)
                        {
                            // 0 = Off, 1 = On, 2 = Dimmed
                            _owner.OnMainDisplayStateChanged(s.Data != 0);
                        }
                    }
                    catch { }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (_notifyHandle != IntPtr.Zero)
                {
                    UnregisterPowerSettingNotification(_notifyHandle);
                    _notifyHandle = IntPtr.Zero;
                }
                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }
            }
        }

        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly EventWaitHandle _showSignal;
        private readonly Dispatcher _dispatcher;
        private readonly SystemSensorHub _sensors;
        private readonly AnomalyLogger _anomalyLogger;
        private readonly FpsSessionTracker _fpsTracker;
        private readonly TuringLcdClient _lcd;
        private readonly ScreenRenderer _renderer;
        private readonly PowerMessageWindow _powerWindow;
        private readonly JsonSnapshotPublisher<MiniScreenSnapshotDto> _snapshotPublisher;
        private readonly IpcCommandServer _ipcServer;
        private readonly DispatcherTimer _ccWatchdogTimer;

        private readonly HardwareSnapshot _liveSnap = new HardwareSnapshot();
        private readonly HardwareSnapshot _uiSnap = new HardwareSnapshot();
        private readonly object _snapLock = new object();
        private readonly object _renderLock = new object();
        private readonly object _cmdLock = new object();

        private readonly AutoResetEvent _wakeWorker = new AutoResetEvent(false);
        private readonly Thread _workerThread;
        private volatile bool _stopRequested;
        private volatile bool _forceFullNextFrame = true;
        private volatile bool _resolvedIsDark;
        private volatile bool _isDisplayOff;
        private volatile bool _isSessionLocked;
        private volatile bool _isSuspended;
        private volatile bool _desiredScreenOn = true;
        private volatile bool _lastIconStateInit;
        private volatile bool _lastIconConnected;
        private volatile bool _lastIconScreenOn;
        private volatile bool _trayVisible;
        private volatile bool _sawControlCenterAlive;
        private readonly DateTime _startedUtc = DateTime.UtcNow;
        private long _lastBrightnessSendTick;

        private bool _pendingReconnect;
        private bool _hasPendingPower;
        private bool _pendingPowerOn;
        private bool _hasPendingBrightness;
        private int _pendingBrightness;
        private bool _hasPendingOrientation;
        private string _pendingOrientation;

        private PopoverWindow _popover;
        private Icon _currentIcon;
        private IntPtr _currentHIcon;

        public ScreenConfig Config { get; private set; }
        public bool IsLcdConnected { get { return _lcd.IsConnected; } }
        public bool IsLcdScreenOn { get { return _desiredScreenOn; } }
        public string ActiveLcdPort { get { return _lcd.ActivePortName; } }

        private PopoverWindow EnsurePopover()
        {
            if (_popover == null)
            {
                _popover = new PopoverWindow(this);
            }
            return _popover;
        }

        public TrayController(EventWaitHandle showSignal, bool openOnStart)
            : this(showSignal, openOnStart, false)
        {
        }

        public TrayController(EventWaitHandle showSignal, bool openOnStart, bool headless)
        {
            _showSignal = showSignal;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _trayVisible = !headless;
            Config = ConfigStore.Load();
            _resolvedIsDark = ConfigStore.ResolveIsDark(Config.TrayThemePreference);

            _sensors = new SystemSensorHub(Config.PowerModeConfigPath, Config.PingHost, Config.ExtraIgnoredDesktopProcesses);
            _anomalyLogger = new AnomalyLogger();
            _fpsTracker = new FpsSessionTracker(Config.FpsLogRetentionDays, Config.FpsLogMaxEntries);
            _sensors.SetFrameDeltaCallback(_fpsTracker.RecordRawFrameDelta);
            _lcd = new TuringLcdClient();
            _renderer = new ScreenRenderer();
            _snapshotPublisher = new JsonSnapshotPublisher<MiniScreenSnapshotDto>(
                IpcConstants.MiniScreenSnapshotMap, IpcConstants.MiniScreenSnapshotMagic);

            _menu = new ContextMenuStrip();
            _menu.Font = new Font("Microsoft YaHei UI", 9.5f);
            _menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                RebuildTrayMenu();
            };

            _trayIcon = new NotifyIcon();
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = _trayVisible;
            _trayIcon.MouseUp += TrayIcon_MouseUp;

            if (!headless)
            {
                _popover = new PopoverWindow(this);
            }
            _powerWindow = new PowerMessageWindow(this);

            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

            UpdateTrayVisual(false, true);
            PublishSnapshot(GetSnapshotCopy());

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Priority = ThreadPriority.BelowNormal;
            _workerThread.Name = "MiniScreenWorker";
            _workerThread.Start();

            StartShowSignalWatcher();
            _ipcServer = new IpcCommandServer(IpcConstants.MiniScreenPipe, HandleIpcCommand);

            _ccWatchdogTimer = new DispatcherTimer();
            _ccWatchdogTimer.Interval = TimeSpan.FromSeconds(6);
            _ccWatchdogTimer.Tick += delegate(object s, EventArgs e)
            {
                CheckControlCenterLiveness();
            };
            _ccWatchdogTimer.Start();

            if (openOnStart && !headless)
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    _popover.ShowPopover();
                }), DispatcherPriority.ApplicationIdle);
            }
        }

        private void CheckControlCenterLiveness()
        {
            if (_trayVisible) return;
            bool alive = ControlCenterBridgeUtil.IsControlCenterAlive();
            if (alive)
            {
                _sawControlCenterAlive = true;
                return;
            }
            if (_sawControlCenterAlive || (DateTime.UtcNow - _startedUtc).TotalSeconds > 20)
            {
                SetTrayVisible(true);
            }
        }

        public void SetTrayVisible(bool visible)
        {
            if (_trayVisible == visible) return;
            _trayVisible = visible;
            if (!visible)
            {
                _sawControlCenterAlive = ControlCenterBridgeUtil.IsControlCenterAlive();
            }
            try
            {
                _trayIcon.Visible = visible;
            }
            catch { }
            PublishSnapshot(GetSnapshotCopy());
        }

        private void PublishSnapshot(HardwareSnapshot snap)
        {
            if (_snapshotPublisher == null || snap == null) return;
            try
            {
                MiniScreenSnapshotDto dto = new MiniScreenSnapshotDto();
                dto.LcdConnected = _lcd.IsConnected;
                dto.ActivePort = _lcd.ActivePortName ?? "";
                dto.ScreenOn = _desiredScreenOn;
                dto.Brightness = Config != null ? Config.Brightness : 75;
                dto.ThemeId = Config != null ? (Config.ThemeId ?? "apple_dark") : "apple_dark";
                dto.Orientation = Config != null ? (Config.Orientation ?? "landscape") : "landscape";
                dto.TrayVisible = _trayVisible;

                dto.CpuAvailable = snap.CpuAvailable;
                dto.CpuName = snap.CpuName ?? "CPU";
                dto.CpuTempC = snap.CpuTempC;
                dto.CpuLoadPct = snap.CpuLoadPct;
                dto.CpuPowerW = snap.CpuPowerW;
                dto.CpuClockGHz = snap.CpuClockGHz;

                dto.GpuAvailable = snap.GpuAvailable;
                dto.GpuName = snap.GpuName ?? "GPU";
                dto.GpuTempC = snap.GpuTempC;
                dto.GpuLoadPct = snap.GpuLoadPct;
                dto.GpuPowerW = snap.GpuPowerW;
                dto.GpuFanPct = snap.GpuFanPct;
                dto.GpuClockMHz = snap.GpuClockMHz;
                dto.GpuVramUsedGB = snap.GpuVramUsedGB;
                dto.GpuVramTotalGB = snap.GpuVramTotalGB;

                dto.RamUsedGB = snap.RamUsedGB;
                dto.RamTotalGB = snap.RamTotalGB;
                dto.RamPct = snap.RamPct;

                dto.NetDownBytesPerSec = snap.NetDownBytesPerSec;
                dto.NetUpBytesPerSec = snap.NetUpBytesPerSec;

                dto.HasPing = snap.HasPing;
                dto.PingMs = snap.PingMs;
                dto.PingHost = snap.PingHost ?? "";
                dto.PingConsecutiveFailures = snap.PingConsecutiveFailures;

                dto.EtwActive = snap.EtwActive;
                dto.RtssRunning = snap.RtssRunning;
                dto.HasFps = snap.HasFps;
                dto.Fps = snap.Fps;
                dto.FrameTimeMs = snap.FrameTimeMs;
                dto.Fps1PctLow = snap.Fps1PctLow;
                dto.FpsAppName = snap.FpsAppName ?? "";
                dto.AnomalySessionCount = _anomalyLogger != null ? _anomalyLogger.SessionEventCount : 0;

                if (_fpsTracker != null)
                {
                    FpsSessionSummary liveSess;
                    FpsSessionSummary lastSess;
                    _fpsTracker.GetSummaries(out liveSess, out lastSess);
                    if (liveSess != null)
                    {
                        dto.HasLiveSession = true;
                        dto.LiveSessionApp = liveSess.AppName ?? "";
                        dto.LiveSessionDurationSec = liveSess.DurationSec;
                        dto.LiveSessionAvgFps = liveSess.AvgFps;
                        dto.LiveSession1PctLow = liveSess.OnePctLowFps;
                        dto.LiveSessionAvg1PctLow = liveSess.AvgOnePctLowFps;
                    }
                    if (lastSess != null)
                    {
                        dto.HasLastSession = true;
                        dto.LastSessionApp = lastSess.AppName ?? "";
                        dto.LastSessionEndedLocal = lastSess.EndedLocal != DateTime.MinValue
                            ? lastSess.EndedLocal.ToString("HH:mm")
                            : "";
                        dto.LastSessionDurationSec = lastSess.DurationSec;
                        dto.LastSessionAvgFps = lastSess.AvgFps;
                        dto.LastSession1PctLow = lastSess.OnePctLowFps;
                        dto.LastSessionAvg1PctLow = lastSess.AvgOnePctLowFps;
                    }
                }

                _snapshotPublisher.Publish(dto);
            }
            catch { }
        }

        private string HandleIpcCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "ERR:empty";
            string cmd = raw.Trim();
            if (string.Equals(cmd, "ping", StringComparison.OrdinalIgnoreCase))
            {
                return "PONG";
            }
            if (cmd.StartsWith("preview_brightness ", StringComparison.OrdinalIgnoreCase))
            {
                int val;
                if (int.TryParse(cmd.Substring("preview_brightness ".Length).Trim(), out val))
                {
                    val = Math.Max(0, Math.Min(100, val));
                    PreviewBrightness(val);
                    return "OK";
                }
                return "ERR:arg";
            }
            if (cmd.StartsWith("commit_brightness ", StringComparison.OrdinalIgnoreCase))
            {
                int val;
                if (int.TryParse(cmd.Substring("commit_brightness ".Length).Trim(), out val))
                {
                    val = Math.Max(0, Math.Min(100, val));
                    _dispatcher.BeginInvoke(new Action(delegate()
                    {
                        CommitBrightness(val);
                        PublishSnapshot(GetSnapshotCopy());
                    }));
                    return "OK";
                }
                return "ERR:arg";
            }
            if (string.Equals(cmd, "toggle_power", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    ToggleScreenPower();
                    PublishSnapshot(GetSnapshotCopy());
                }));
                return "OK";
            }
            if (cmd.StartsWith("set_power ", StringComparison.OrdinalIgnoreCase))
            {
                string arg = cmd.Substring("set_power ".Length).Trim();
                bool on = (arg == "1" || string.Equals(arg, "true", StringComparison.OrdinalIgnoreCase));
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_desiredScreenOn != on)
                    {
                        ToggleScreenPower();
                    }
                    PublishSnapshot(GetSnapshotCopy());
                }));
                return "OK";
            }
            if (cmd.StartsWith("set_theme ", StringComparison.OrdinalIgnoreCase))
            {
                string themeId = cmd.Substring("set_theme ".Length).Trim();
                if (!string.IsNullOrEmpty(themeId))
                {
                    _dispatcher.BeginInvoke(new Action(delegate()
                    {
                        SetTheme(themeId);
                        PublishSnapshot(GetSnapshotCopy());
                    }));
                    return "OK";
                }
                return "ERR:arg";
            }
            if (string.Equals(cmd, "reconnect", StringComparison.OrdinalIgnoreCase))
            {
                ReconnectScreen();
                return "OK";
            }
            if (string.Equals(cmd, "open_anomaly_log", StringComparison.OrdinalIgnoreCase))
            {
                OpenAnomalyLog();
                return "OK";
            }
            if (string.Equals(cmd, "open_fps_log", StringComparison.OrdinalIgnoreCase))
            {
                OpenFpsSessionLog();
                return "OK";
            }
            if (string.Equals(cmd, "clear_fps_log", StringComparison.OrdinalIgnoreCase))
            {
                if (_fpsTracker != null) _fpsTracker.ClearHistory();
                PublishSnapshot(GetSnapshotCopy());
                return "OK";
            }
            if (string.Equals(cmd, "show_popover", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate() { EnsurePopover().ShowPopover(); }));
                return "OK";
            }
            if (cmd.StartsWith("set_tray ", StringComparison.OrdinalIgnoreCase))
            {
                string arg = cmd.Substring("set_tray ".Length).Trim();
                bool vis = (arg == "1" || string.Equals(arg, "true", StringComparison.OrdinalIgnoreCase));
                _dispatcher.BeginInvoke(new Action(delegate() { SetTrayVisible(vis); }));
                return "OK";
            }
            if (string.Equals(cmd, "shutdown", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    OnSystemShutdown();
                    System.Windows.Application app = System.Windows.Application.Current;
                    if (app != null) app.Shutdown();
                }));
                return "OK";
            }
            return "ERR:unknown";
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
            {
                _isSuspended = true;
                try { _lcd.SetScreenPower(false, 0); } catch { }
                _lcd.CloseOnSuspend();
            }
            else if (e.Mode == PowerModes.Resume)
            {
                _isSuspended = false;
                _isDisplayOff = false;
                lock (_cmdLock)
                {
                    _hasPendingPower = true;
                    _pendingPowerOn = _desiredScreenOn;
                }
                _lcd.InvalidateFrameCache();
                _forceFullNextFrame = true;
                _wakeWorker.Set();
            }
        }

        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
            {
                _isSessionLocked = true;
                if (Config.AutoClockOnIdle)
                {
                    _forceFullNextFrame = true;
                    _wakeWorker.Set();
                }
            }
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
            {
                _isSessionLocked = false;
                _isDisplayOff = false;
                if (Config.AutoClockOnIdle)
                {
                    _forceFullNextFrame = true;
                    _wakeWorker.Set();
                }
            }
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            bool nextDark = ConfigStore.ResolveIsDark(Config.TrayThemePreference);
            if (nextDark != _resolvedIsDark)
            {
                _resolvedIsDark = nextDark;
                _forceFullNextFrame = true;
                _wakeWorker.Set();
                try
                {
                    _dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_popover != null && _popover.IsVisible)
                        {
                            _popover.RebuildUI();
                        }
                    }));
                }
                catch { }
            }
        }

        internal void OnMainDisplayStateChanged(bool mainDisplayOn)
        {
            _isDisplayOff = !mainDisplayOn;
            if (Config.FollowDisplaySleep)
            {
                _desiredScreenOn = mainDisplayOn;
                lock (_cmdLock)
                {
                    _hasPendingPower = true;
                    _pendingPowerOn = mainDisplayOn;
                }
                if (mainDisplayOn)
                {
                    _forceFullNextFrame = true;
                }
                _wakeWorker.Set();
                UpdateTrayVisualAsync();
            }
            else if (Config.AutoClockOnIdle)
            {
                _forceFullNextFrame = true;
                _wakeWorker.Set();
            }
        }

        private void StartShowSignalWatcher()
        {
            if (_showSignal == null) return;
            Thread watcher = new Thread(delegate()
            {
                while (!_stopRequested)
                {
                    if (_showSignal.WaitOne(350))
                    {
                        if (_stopRequested) break;
                        _dispatcher.BeginInvoke(new Action(delegate()
                        {
                            EnsurePopover().ShowPopover();
                        }));
                    }
                }
            });
            watcher.IsBackground = true;
            watcher.Start();
        }

        private void TrayIcon_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                PopoverWindow pop = EnsurePopover();
                if (pop.IsVisible)
                {
                    pop.HidePopover();
                }
                else if (!pop.WasHiddenVeryRecently)
                {
                    pop.ShowPopover();
                }
            }
        }

        private void ProcessPendingLcdCommands()
        {
            bool doReconnect = false;
            bool hasPower = false;
            bool powerOn = true;
            bool hasOrientation = false;
            string orientation = null;
            bool hasBrightness = false;
            int brightness = 0;

            lock (_cmdLock)
            {
                doReconnect = _pendingReconnect;
                _pendingReconnect = false;

                if (_hasPendingPower)
                {
                    hasPower = true;
                    powerOn = _pendingPowerOn;
                    _hasPendingPower = false;
                }
                if (_hasPendingOrientation)
                {
                    hasOrientation = true;
                    orientation = _pendingOrientation;
                    _hasPendingOrientation = false;
                }
                if (_hasPendingBrightness)
                {
                    hasBrightness = true;
                    brightness = _pendingBrightness;
                    _hasPendingBrightness = false;
                }
            }

            if (doReconnect)
            {
                _lcd.Reconnect(Config.ComPort, Config.Orientation, Config.Brightness);
                _forceFullNextFrame = true;
            }
            if (hasPower)
            {
                _lcd.SetScreenPower(powerOn, Config.Brightness);
                if (powerOn) _forceFullNextFrame = true;
            }
            if (hasOrientation && !string.IsNullOrEmpty(orientation))
            {
                _lcd.SetOrientation(orientation);
                _forceFullNextFrame = true;
            }
            if (hasBrightness)
            {
                _lcd.SetBrightness(brightness);
            }
        }

        private void WorkerLoop()
        {
            Stopwatch sw = new Stopwatch();
            bool firstConnect = true;

            while (!_stopRequested)
            {
                sw.Restart();

                ProcessPendingLcdCommands();
                bool connected = _lcd.EnsureConnected(Config.ComPort, Config.Orientation, Config.Brightness, firstConnect);
                firstConnect = false;
                if (connected)
                {
                    ProcessPendingLcdCommands();
                }

                _sensors.Sample(_liveSnap);
                CopySnap(_liveSnap, _uiSnap);
                bool isIdle = _isDisplayOff || _isSessionLocked || _isSuspended;
                _anomalyLogger.Observe(_liveSnap, Config, isIdle);
                if (_fpsTracker != null)
                {
                    _fpsTracker.Observe(_liveSnap, _sensors.EtwTargetPid, isIdle);
                }
                PublishSnapshot(_liveSnap);

                bool forceIdleClock = Config.AutoClockOnIdle && isIdle;
                bool isClockMode = forceIdleClock || string.Equals(Config.ThemeId, "minimal_clock", StringComparison.OrdinalIgnoreCase);

                if (connected && _lcd.IsScreenOn)
                {
                    bool forceFull = _forceFullNextFrame;
                    _forceFullNextFrame = false;

                    lock (_renderLock)
                    {
                        Bitmap frame = _renderer.Render(_liveSnap, Config.ThemeId, Config.Orientation, Config.AutoGameTheme, _resolvedIsDark, forceIdleClock, Config.ShowPeripheralBattery);
                        _lcd.PushFrame(frame, forceFull);
                    }
                }

                UpdateTrayVisualIfChanged(_lcd.IsConnected, _lcd.IsScreenOn);

                sw.Stop();
                int targetMs = (isClockMode || !_lcd.IsScreenOn) ? Math.Max(1000, Config.RefreshIntervalMs) : Config.RefreshIntervalMs;
                int waitMs = targetMs - (int)sw.ElapsedMilliseconds;
                if (waitMs < 80) waitMs = 80;
                _wakeWorker.WaitOne(waitMs);
            }
        }

        private void CopySnap(HardwareSnapshot src, HardwareSnapshot dst)
        {
            lock (_snapLock)
            {
                dst.Timestamp = src.Timestamp;
                dst.CpuAvailable = src.CpuAvailable;
                dst.CpuName = src.CpuName;
                dst.CpuTempC = src.CpuTempC;
                dst.CpuLoadPct = src.CpuLoadPct;
                dst.CpuPowerW = src.CpuPowerW;
                dst.CpuClockGHz = src.CpuClockGHz;
                dst.GpuAvailable = src.GpuAvailable;
                dst.GpuName = src.GpuName;
                dst.GpuTempC = src.GpuTempC;
                dst.GpuLoadPct = src.GpuLoadPct;
                dst.GpuPowerW = src.GpuPowerW;
                dst.GpuFanPct = src.GpuFanPct;
                dst.GpuClockMHz = src.GpuClockMHz;
                dst.GpuVramUsedGB = src.GpuVramUsedGB;
                dst.GpuVramTotalGB = src.GpuVramTotalGB;
                dst.RamUsedGB = src.RamUsedGB;
                dst.RamTotalGB = src.RamTotalGB;
                dst.RamPct = src.RamPct;
                dst.NetDownBytesPerSec = src.NetDownBytesPerSec;
                dst.NetUpBytesPerSec = src.NetUpBytesPerSec;
                dst.HasPing = src.HasPing;
                dst.PingMs = src.PingMs;
                dst.PingSeq = src.PingSeq;
                dst.PingStatus = src.PingStatus;
                dst.PingHost = src.PingHost;
                dst.PingConsecutiveFailures = src.PingConsecutiveFailures;
                dst.RtssRunning = src.RtssRunning;
                dst.EtwActive = src.EtwActive;
                dst.EtwErrorCode = src.EtwErrorCode;
                dst.HasFps = src.HasFps;
                dst.Fps = src.Fps;
                dst.FrameTimeMs = src.FrameTimeMs;
                dst.Fps1PctLow = src.Fps1PctLow;
                dst.MaxFrameTimeMs = src.MaxFrameTimeMs;
                dst.FpsAppName = src.FpsAppName;
                dst.CpuSensorNotice = src.CpuSensorNotice;
                dst.ActivePowerModeId = src.ActivePowerModeId;
                dst.ActivePowerModeName = src.ActivePowerModeName;
                dst.ActivePowerModeColorHex = src.ActivePowerModeColorHex;
                dst.IsGameModeActive = src.IsGameModeActive;
                dst.PmsLiveConnected = src.PmsLiveConnected;
                dst.PmsImeEnglishLocked = src.PmsImeEnglishLocked;
                dst.PmsWinKeyGuarded = src.PmsWinKeyGuarded;
                dst.PmsMonitorFpsActive = src.PmsMonitorFpsActive;
                dst.BatteryLiveConnected = src.BatteryLiveConnected;
                dst.BatteryDeviceCount = src.BatteryDeviceCount;
                dst.BatteryLowestPct = src.BatteryLowestPct;
                dst.BatteryAnyLowAlert = src.BatteryAnyLowAlert;
                dst.BatteryAnyCharging = src.BatteryAnyCharging;
                dst.BatteryAnySleeping = src.BatteryAnySleeping;
                dst.BatteryLowestDeviceName = src.BatteryLowestDeviceName;
            }
        }

        public HardwareSnapshot GetSnapshotCopy()
        {
            HardwareSnapshot copy = new HardwareSnapshot();
            CopySnap(_uiSnap, copy);
            return copy;
        }

        public int AnomalySessionEventCount { get { return _anomalyLogger.SessionEventCount; } }

        public void OpenAnomalyLog()
        {
            _anomalyLogger.OpenLogFile();
        }

        public void OpenFpsSessionLog()
        {
            if (_fpsTracker != null) _fpsTracker.OpenLogFile();
        }

        public void SetAnomalyLogEnabled(bool enabled)
        {
            Config.AnomalyLogEnabled = enabled;
            ConfigStore.Save(Config);
        }

        public void SetPingHost(string host)
        {
            string clean = string.IsNullOrEmpty(host) ? "119.29.29.29" : host.Trim();
            if (clean.Length == 0) clean = "119.29.29.29";
            Config.PingHost = clean;
            ConfigStore.Save(Config);
            _sensors.UpdatePingHost(clean);
            _wakeWorker.Set();
        }

        public List<PowerModeChoice> GetPowerModeChoices()
        {
            return _sensors.GetPowerModeChoices();
        }

        public void SwitchPowerMode(string modeId)
        {
            if (string.IsNullOrEmpty(modeId)) return;
            string capturedId = modeId;
            string cfgPath = Config.PowerModeConfigPath;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                if (PowerModeLiveClient.TrySwitchPowerMode(capturedId, cfgPath))
                {
                    _forceFullNextFrame = true;
                    _wakeWorker.Set();
                }
            });
        }

        public void SetTheme(string themeId)
        {
            Config.ThemeId = themeId;
            ConfigStore.Save(Config);
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void PreviewBrightness(int pct)
        {
            Config.Brightness = pct;
            long now = Environment.TickCount;
            if (unchecked((uint)((int)now - (int)_lastBrightnessSendTick)) >= 60)
            {
                _lastBrightnessSendTick = now;
                lock (_cmdLock)
                {
                    _hasPendingBrightness = true;
                    _pendingBrightness = pct;
                }
                _wakeWorker.Set();
            }
        }

        public void CommitBrightness(int pct)
        {
            Config.Brightness = pct;
            ConfigStore.Save(Config);
            lock (_cmdLock)
            {
                _hasPendingBrightness = true;
                _pendingBrightness = pct;
            }
            _wakeWorker.Set();
        }

        public void SetOrientation(string orientation)
        {
            Config.Orientation = orientation;
            ConfigStore.Save(Config);
            lock (_cmdLock)
            {
                _hasPendingOrientation = true;
                _pendingOrientation = orientation;
            }
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void SetRefreshInterval(int ms)
        {
            Config.RefreshIntervalMs = ms;
            ConfigStore.Save(Config);
            _wakeWorker.Set();
        }

        public void SetAutoGameTheme(bool enabled)
        {
            Config.AutoGameTheme = enabled;
            ConfigStore.Save(Config);
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void SetFollowDisplaySleep(bool enabled)
        {
            Config.FollowDisplaySleep = enabled;
            ConfigStore.Save(Config);
        }

        public void SetAutoClockOnIdle(bool enabled)
        {
            Config.AutoClockOnIdle = enabled;
            ConfigStore.Save(Config);
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void SetShowPeripheralBattery(bool enabled)
        {
            Config.ShowPeripheralBattery = enabled;
            ConfigStore.Save(Config);
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void OpenBatteryHub()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                BatteryLiveClient.TryOpenBatteryHub();
            });
        }

        public void SetTrayTheme(string pref)
        {
            Config.TrayThemePreference = pref;
            ConfigStore.Save(Config);
            _resolvedIsDark = ConfigStore.ResolveIsDark(pref);
            _forceFullNextFrame = true;
            _wakeWorker.Set();
        }

        public void ToggleScreenPower()
        {
            bool next = !_desiredScreenOn;
            _desiredScreenOn = next;
            lock (_cmdLock)
            {
                _hasPendingPower = true;
                _pendingPowerOn = next;
            }
            if (next)
            {
                _forceFullNextFrame = true;
            }
            _wakeWorker.Set();
            UpdateTrayVisual(IsLcdConnected, next);
        }

        public void ReconnectScreen()
        {
            lock (_cmdLock)
            {
                _pendingReconnect = true;
            }
            _wakeWorker.Set();
        }

        public void OnSystemShutdown()
        {
            try { _lcd.SetScreenPower(false, 0); } catch { }
            Dispose();
        }

        private void UpdateTrayVisualIfChanged(bool connected, bool screenOn)
        {
            if (_lastIconStateInit && _lastIconConnected == connected && _lastIconScreenOn == screenOn) return;
            _lastIconStateInit = true;
            _lastIconConnected = connected;
            _lastIconScreenOn = screenOn;
            UpdateTrayVisualAsync();
        }

        private void UpdateTrayVisualAsync()
        {
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    UpdateTrayVisual(_lcd.IsConnected, _lcd.IsScreenOn);
                }));
            }
            catch { }
        }

        private void UpdateTrayVisual(bool connected, bool screenOn)
        {
            Color dotColor = !connected
                ? Color.FromArgb(255, 69, 58)
                : (screenOn ? Color.FromArgb(56, 210, 255) : Color.FromArgb(142, 142, 147));

            Icon newIcon;
            IntPtr hIcon = CreateTrayIconHandle(dotColor, out newIcon);

            Icon oldIcon = _currentIcon;
            IntPtr oldHIcon = _currentHIcon;

            _currentIcon = newIcon;
            _currentHIcon = hIcon;
            _trayIcon.Icon = newIcon;
            _trayIcon.Text = !connected
                ? "桌面副屏 · 未连接"
                : (screenOn ? ("桌面副屏 · " + ActiveLcdPort + " 已连接") : ("桌面副屏 · " + ActiveLcdPort + " 已熄屏"));

            if (oldIcon != null) oldIcon.Dispose();
            if (oldHIcon != IntPtr.Zero) DestroyIcon(oldHIcon);
        }

        private static IntPtr CreateTrayIconHandle(Color accent, out Icon icon)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddArc(2, 4, 8, 8, 180, 90);
                    gp.AddArc(22, 4, 8, 8, 270, 90);
                    gp.AddArc(22, 18, 8, 8, 0, 90);
                    gp.AddArc(2, 18, 8, 8, 90, 90);
                    gp.CloseFigure();

                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(28, 32, 42)))
                    using (Pen border = new Pen(Color.FromArgb(220, 230, 242), 2.2f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(border, gp);
                    }
                }

                // Stand base
                using (Pen stand = new Pen(Color.FromArgb(210, 220, 232), 2.2f))
                {
                    stand.StartCap = LineCap.Round;
                    stand.EndCap = LineCap.Round;
                    g.DrawLine(stand, 11, 29, 21, 29);
                }

                // Accent telemetry indicator dot
                using (SolidBrush dot = new SolidBrush(accent))
                {
                    g.FillEllipse(dot, 11, 10, 10, 10);
                }

                IntPtr hIcon = bmp.GetHicon();
                icon = Icon.FromHandle(hIcon);
                return hIcon;
            }
        }

        private void RebuildTrayMenu()
        {
            for (int i = 0; i < _menu.Items.Count; i++)
            {
                Image img = _menu.Items[i].Image;
                if (img != null)
                {
                    _menu.Items[i].Image = null;
                    img.Dispose();
                }
            }
            _menu.Items.Clear();

            bool isDark = ConfigStore.ResolveIsDark(Config.TrayThemePreference);
            _menu.Renderer = new AppleMenuRenderer(isDark);
            _menu.BackColor = isDark ? Color.FromArgb(36, 36, 40) : Color.FromArgb(248, 248, 250);
            _menu.ForeColor = isDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);
            _menu.ShowImageMargin = false;

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开控制面板");
            openItem.Font = new Font(_menu.Font, FontStyle.Bold);
            openItem.ForeColor = _menu.ForeColor;
            openItem.Click += delegate(object s, EventArgs e) { EnsurePopover().ShowPopover(); };
            _menu.Items.Add(openItem);
            _menu.Items.Add(new ToolStripSeparator());

            AddThemeMenuItem("极简仪表", "apple_dark");
            AddThemeMenuItem("游戏硬核", "cs2_gaming");
            AddThemeMenuItem("极简时钟", "minimal_clock");

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem pwrItem = new ToolStripMenuItem(_desiredScreenOn ? "关闭副屏背光" : "开启副屏背光");
            pwrItem.ForeColor = _menu.ForeColor;
            pwrItem.Click += delegate(object s, EventArgs e) { ToggleScreenPower(); };
            _menu.Items.Add(pwrItem);

            ToolStripMenuItem reconnItem = new ToolStripMenuItem("重连副屏");
            reconnItem.ForeColor = _menu.ForeColor;
            reconnItem.Click += delegate(object s, EventArgs e) { ReconnectScreen(); };
            _menu.Items.Add(reconnItem);

            int evtCount = _anomalyLogger.SessionEventCount;
            string logLabel = evtCount > 0
                ? string.Format("查看异常日志 (本次 {0} 条)", evtCount)
                : "查看异常日志";
            ToolStripMenuItem logItem = new ToolStripMenuItem(logLabel);
            logItem.ForeColor = _menu.ForeColor;
            logItem.Click += delegate(object s, EventArgs e) { _anomalyLogger.OpenLogFile(); };
            _menu.Items.Add(logItem);

            ToolStripMenuItem fpsLogItem = new ToolStripMenuItem("查看帧率会话记录");
            fpsLogItem.ForeColor = _menu.ForeColor;
            fpsLogItem.Click += delegate(object s, EventArgs e) { OpenFpsSessionLog(); };
            _menu.Items.Add(fpsLogItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 MiniScreen");
            exitItem.ForeColor = isDark ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 59, 48);
            exitItem.Click += delegate(object s, EventArgs e)
            {
                Dispose();
                System.Windows.Application app = System.Windows.Application.Current;
                if (app != null) app.Shutdown();
            };
            _menu.Items.Add(exitItem);
        }

        private void AddThemeMenuItem(string label, string id)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Checked = string.Equals(Config.ThemeId, id, StringComparison.OrdinalIgnoreCase);
            item.ForeColor = _menu.ForeColor;
            item.Click += delegate(object s, EventArgs e) { SetTheme(id); };
            _menu.Items.Add(item);
        }

        public void Dispose()
        {
            if (_stopRequested) return;
            _stopRequested = true;
            _wakeWorker.Set();

            if (_ccWatchdogTimer != null)
            {
                try { _ccWatchdogTimer.Stop(); } catch { }
            }
            if (_ipcServer != null) _ipcServer.Dispose();
            if (_snapshotPublisher != null) _snapshotPublisher.Dispose();

            try { SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged; } catch { }
            try { SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch; } catch { }
            try { SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged; } catch { }

            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(1200);
            }

            if (_popover != null)
            {
                try { _popover.Close(); } catch { }
                _popover = null;
            }

            if (_powerWindow != null) _powerWindow.Dispose();

            _lcd.Dispose();
            _renderer.Dispose();
            _sensors.Dispose();
            if (_fpsTracker != null) _fpsTracker.Dispose();
            _anomalyLogger.Dispose();
            _wakeWorker.Dispose();

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_menu != null) _menu.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
            if (_currentHIcon != IntPtr.Zero)
            {
                DestroyIcon(_currentHIcon);
                _currentHIcon = IntPtr.Zero;
            }
        }
    }
}
