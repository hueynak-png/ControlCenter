using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;
using LittleTools.Shared;

namespace ControlCenter
{
    public sealed class TrayController : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr handle);

        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly EventWaitHandle _showSignal;
        private readonly Dispatcher _dispatcher;
        private readonly AudioController _audio;
        private readonly DisplayBrightnessController _display;
        private readonly ServiceBridge _bridge;
        private readonly DispatcherTimer _traySyncTimer;
        private readonly DispatcherTimer _selfHealTimer;
        private readonly PopoverWindow _popover;

        private Icon _currentIcon;
        private IntPtr _currentHIcon;
        private string _lastTrayIconSig = "";
        private volatile bool _stopRequested;
        private bool _disposed;

        public ControlCenterConfig Config { get; private set; }
        public AudioController Audio { get { return _audio; } }
        public DisplayBrightnessController Display { get { return _display; } }
        public ServiceBridge Bridge { get { return _bridge; } }
        public PopoverWindow Popover { get { return _popover; } }

        public TrayController(EventWaitHandle showSignal, bool openOnStart)
        {
            _showSignal = showSignal;
            _dispatcher = Dispatcher.CurrentDispatcher;
            Config = ConfigStore.Load();

            _audio = new AudioController(Config.MuteAllMicrophones);
            _display = new DisplayBrightnessController();
            _bridge = new ServiceBridge(Config);

            _menu = new ContextMenuStrip();
            _menu.Font = new Font("Microsoft YaHei UI", 9.5f);
            _menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                RebuildTrayMenu();
            };

            _trayIcon = new NotifyIcon();
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = true;
            _trayIcon.MouseUp += TrayIcon_MouseUp;

            _popover = new PopoverWindow(this);

            _audio.AudioStateChanged += Audio_AudioStateChanged;
            _display.MonitorsUpdated += Display_MonitorsUpdated;
            _bridge.NotificationRelayed += Bridge_NotificationRelayed;
            _bridge.ShowPopoverRequested += Bridge_ShowPopoverRequested;

            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

            UpdateTrayVisual();

            _traySyncTimer = new DispatcherTimer();
            _traySyncTimer.Interval = TimeSpan.FromSeconds(4);
            _traySyncTimer.Tick += delegate(object s, EventArgs e)
            {
                UpdateTrayVisual();
            };
            _traySyncTimer.Start();

            _selfHealTimer = new DispatcherTimer();
            _selfHealTimer.Interval = TimeSpan.FromSeconds(30);
            _selfHealTimer.Tick += delegate(object s, EventArgs e)
            {
                _bridge.RunSelfHealCheckAsync();
            };
            _selfHealTimer.Start();

            StartShowSignalWatcher();

            // Launch/take over managed background workers without blocking UI startup
            _bridge.EnsureManagedServicesRunningAsync();
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                Thread.Sleep(2500);
                if (!_stopRequested)
                {
                    _bridge.TakeoverRunningTrayIconsAsync();
                }
            });

            if (openOnStart)
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    _popover.ShowPopover();
                }), DispatcherPriority.ApplicationIdle);
            }
        }

        private void Audio_AudioStateChanged(object sender, EventArgs e)
        {
            if (_disposed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    UpdateTrayVisual();
                    if (_popover != null && _popover.IsVisible)
                    {
                        _popover.OnExternalAudioUpdated();
                    }
                }));
            }
            catch { }
        }

        private void Display_MonitorsUpdated(object sender, EventArgs e)
        {
            if (_disposed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    if (_popover != null && _popover.IsVisible)
                    {
                        _popover.OnExternalDisplayUpdated();
                    }
                }));
            }
            catch { }
        }

        private void Bridge_NotificationRelayed(NotificationRelayDto dto)
        {
            if (_disposed || dto == null || !Config.RelayNotifications) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    ToolTipIcon icon = ToolTipIcon.None;
                    if (string.Equals(dto.Level, "warning", StringComparison.OrdinalIgnoreCase)) icon = ToolTipIcon.Warning;
                    else if (string.Equals(dto.Level, "error", StringComparison.OrdinalIgnoreCase)) icon = ToolTipIcon.Error;

                    string title = string.IsNullOrEmpty(dto.Title) ? UiLocalizer.T("控制中心", "ControlCenter") : dto.Title;
                    string msg = dto.Message ?? "";
                    _trayIcon.ShowBalloonTip(3500, title, msg, icon);
                }));
            }
            catch { }
        }

        private void Bridge_ShowPopoverRequested()
        {
            if (_disposed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (!_disposed && _popover != null)
                    {
                        _popover.ShowPopover();
                    }
                }));
            }
            catch { }
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _display.RequestRefreshAsync();
                _bridge.EnsureManagedServicesRunningAsync();
            }
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_disposed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    _lastTrayIconSig = "";
                    UpdateTrayVisual();
                    if (_popover != null && _popover.IsVisible)
                    {
                        _popover.RebuildUI();
                    }
                }));
            }
            catch { }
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
                        try
                        {
                            _dispatcher.BeginInvoke(new Action(delegate()
                            {
                                if (!_disposed && _popover != null)
                                {
                                    _popover.ShowPopover();
                                }
                            }));
                        }
                        catch { }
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
                if (_popover.IsVisible)
                {
                    _popover.HidePopover();
                }
                else if (!_popover.WasHiddenVeryRecently)
                {
                    _popover.ShowPopover();
                }
            }
        }

        // ==================== Actions invoked by UI / Menu ====================
        public void SaveConfig()
        {
            _audio.MuteAllMicrophones = Config.MuteAllMicrophones;
            ConfigStore.Save(Config);
            _lastTrayIconSig = "";
            UpdateTrayVisual();
        }

        public void SetThemePreference(string pref)
        {
            Config.ThemePreference = pref;
            SaveConfig();
        }

        public void ConsolidateAutoStart()
        {
            ConfigStore.ConsolidateAutoStartToControlCenter();
        }

        public void ReloadConfigAfterRestore()
        {
            ControlCenterConfig fresh = ConfigStore.Load();
            Config.ThemePreference = fresh.ThemePreference;
            Config.ManagePowerModeSwitcher = fresh.ManagePowerModeSwitcher;
            Config.ManageMiniScreen = fresh.ManageMiniScreen;
            Config.ManageBatteryHub = fresh.ManageBatteryHub;
            Config.AutoTakeoverTrayIcons = fresh.AutoTakeoverTrayIcons;
            Config.RestoreWorkerTraysOnExit = fresh.RestoreWorkerTraysOnExit;
            Config.MuteAllMicrophones = fresh.MuteAllMicrophones;
            Config.ShowMainMonitorSlider = fresh.ShowMainMonitorSlider;
            Config.ShowMiniScreenSlider = fresh.ShowMiniScreenSlider;
            Config.ShowVolumeSlider = fresh.ShowVolumeSlider;
            Config.SlidersCollapsed = fresh.SlidersCollapsed;
            Config.EnableAcrylicBackdrop = fresh.EnableAcrylicBackdrop;
            Config.SelfHealingEnabled = fresh.SelfHealingEnabled;
            Config.RelayNotifications = fresh.RelayNotifications;
            _audio.MuteAllMicrophones = Config.MuteAllMicrophones;
            _lastTrayIconSig = "";
            UpdateTrayVisual();
            _bridge.RestartAllManagedWorkersAsync();
        }

        public void ExitControlCenterOnly()
        {
            if (Config.RestoreWorkerTraysOnExit)
            {
                _bridge.RestoreWorkerTrayIconsSync();
            }
            Dispose();
            System.Windows.Application app = System.Windows.Application.Current;
            if (app != null) app.Shutdown();
        }

        public void ExitAllTools()
        {
            _bridge.ShutdownAllWorkersSync();
            Dispose();
            System.Windows.Application app = System.Windows.Application.Current;
            if (app != null) app.Shutdown();
        }

        public void OnSystemShutdown()
        {
            _bridge.ShutdownAllWorkersSync();
            Dispose();
        }

        // ==================== Tray Visuals & Context Menu ====================
        public void UpdateTrayVisual()
        {
            if (_disposed) return;

            AudioSnapshot audio = _audio.GetSnapshot();
            AggregatedTelemetry tel = _bridge.ReadTelemetry();

            bool isDark = PlatformUtil.IsSystemDarkMode();
            bool micMuted = audio.MicMuted && audio.ActiveMicCount > 0;
            bool lowBat = tel.BatteryConnected && tel.Battery != null && tel.Battery.AnyLowAlert;
            bool gameActive = tel.PowerConnected && tel.Power != null && tel.Power.BoostActive;

            string modeName = (tel.PowerConnected && tel.Power != null && !string.IsNullOrEmpty(tel.Power.ActiveModeName))
                ? UiLocalizer.TranslateModeName(tel.Power.ActiveModeName, tel.Power.ActiveModeId)
                : UiLocalizer.T("就绪", "Ready");

            string micLabel = micMuted
                ? UiLocalizer.T("已闭麦", "Mic Muted")
                : (audio.ActiveMicCount > 0 ? UiLocalizer.T("麦开", "Mic On") : UiLocalizer.T("无麦", "No Mic"));
            string volLabel = audio.MasterMuted
                ? UiLocalizer.T("静音", "Muted")
                : (UiLocalizer.T("音量 ", "Vol ") + audio.MasterVolumePct.ToString() + "%");

            string line2;
            if (tel.BatteryConnected && tel.Battery != null && tel.Battery.LowestPercent >= 0)
            {
                line2 = string.Format(UiLocalizer.T("外设最低 {0}% · {1}", "Battery {0}% · {1}"), tel.Battery.LowestPercent, volLabel);
            }
            else if (tel.MiniScreenConnected && tel.MiniScreen != null)
            {
                line2 = string.Format(
                    UiLocalizer.T("副屏 {0} · {1}", "LCD {0} · {1}"),
                    tel.MiniScreen.LcdConnected ? UiLocalizer.T("已连接", "On") : UiLocalizer.T("未连", "Off"),
                    volLabel);
            }
            else
            {
                line2 = volLabel;
            }

            string tip = string.Format(UiLocalizer.T("控制中心 · {0} · {1}\n{2}", "ControlCenter · {0} · {1}\n{2}"), modeName, micLabel, line2);
            if (tip.Length > 63) tip = tip.Substring(0, 62) + "…";
            _trayIcon.Text = tip;

            string sig = string.Format("{0}|{1}|{2}|{3}",
                isDark ? 1 : 0,
                micMuted ? 1 : 0,
                lowBat ? 1 : 0,
                gameActive ? 1 : 0);

            if (string.Equals(_lastTrayIconSig, sig, StringComparison.Ordinal)) return;
            _lastTrayIconSig = sig;

            Icon newIcon;
            IntPtr hIcon = CreateTrayIconHandle(isDark, micMuted, lowBat, gameActive, out newIcon);
            Icon oldIcon = _currentIcon;
            IntPtr oldHIcon = _currentHIcon;

            _currentIcon = newIcon;
            _currentHIcon = hIcon;
            _trayIcon.Icon = newIcon;

            if (oldIcon != null) oldIcon.Dispose();
            if (oldHIcon != IntPtr.Zero) DestroyIcon(oldHIcon);
        }

        private static IntPtr CreateTrayIconHandle(bool isDark, bool micMuted, bool lowBat, bool gameActive, out Icon icon)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color fg = isDark ? Color.FromArgb(245, 245, 248) : Color.FromArgb(32, 34, 40);
                Color topPillFill = gameActive ? Color.FromArgb(255, 55, 95) : fg;
                Color botPillStroke = fg;

                // Top macOS toggle pill (filled, knob on right)
                using (GraphicsPath topPill = CreateRoundedRect(2.5f, 4.5f, 27f, 10.5f, 5.25f))
                using (SolidBrush b = new SolidBrush(topPillFill))
                {
                    g.FillPath(b, topPill);
                }
                using (SolidBrush knob = new SolidBrush(isDark ? Color.FromArgb(28, 28, 32) : Color.White))
                {
                    g.FillEllipse(knob, 20.5f, 6.2f, 7.1f, 7.1f);
                }

                // Bottom macOS toggle pill (outlined, knob on left)
                using (GraphicsPath botPill = CreateRoundedRect(3.2f, 17.5f, 25.6f, 10.2f, 5.1f))
                using (Pen p = new Pen(botPillStroke, 2.2f))
                {
                    g.DrawPath(p, botPill);
                }
                using (SolidBrush knob2 = new SolidBrush(fg))
                {
                    g.FillEllipse(knob2, 5.5f, 19.6f, 6.2f, 6.2f);
                }

                // Corner live status badge: Red for Mic Muted, Amber for Low Battery
                if (micMuted || lowBat)
                {
                    Color badgeCol = micMuted ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 159, 10);
                    using (SolidBrush halo = new SolidBrush(isDark ? Color.FromArgb(24, 24, 28) : Color.White))
                    using (SolidBrush dot = new SolidBrush(badgeCol))
                    {
                        g.FillEllipse(halo, 19.5f, 18.5f, 12.5f, 12.5f);
                        g.FillEllipse(dot, 21.5f, 20.5f, 8.5f, 8.5f);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                icon = Icon.FromHandle(hIcon);
                return hIcon;
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath gp = new GraphicsPath();
            float d = r * 2f;
            if (d > w) d = w;
            if (d > h) d = h;
            gp.AddArc(x, y, d, d, 180, 90);
            gp.AddArc(x + w - d, y, d, d, 270, 90);
            gp.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            gp.AddArc(x, y + h - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        private void RebuildTrayMenu()
        {
            _menu.Items.Clear();

            bool isDark = ConfigStore.ResolveIsDark(Config.ThemePreference);
            _menu.Renderer = new AppleMenuRenderer(isDark);
            _menu.BackColor = isDark ? Color.FromArgb(36, 36, 40) : Color.FromArgb(248, 248, 250);
            _menu.ForeColor = isDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);
            _menu.ShowImageMargin = false;

            ToolStripMenuItem openItem = new ToolStripMenuItem(UiLocalizer.T("打开控制中心", "Open ControlCenter"));
            openItem.Font = new Font(_menu.Font, FontStyle.Bold);
            openItem.ForeColor = _menu.ForeColor;
            openItem.Click += delegate(object s, EventArgs e) { _popover.ShowPopover(); };
            _menu.Items.Add(openItem);
            _menu.Items.Add(new ToolStripSeparator());

            AggregatedTelemetry tel = _bridge.ReadTelemetry();
            if (tel.PowerConnected && tel.Power != null && tel.Power.Modes != null && tel.Power.Modes.Count > 0)
            {
                for (int i = 0; i < tel.Power.Modes.Count; i++)
                {
                    PowerModeSummaryItem m = tel.Power.Modes[i];
                    string modeId = m.Id;
                    bool isActive = string.Equals(m.Id, tel.Power.ActiveModeId, StringComparison.OrdinalIgnoreCase);
                    ToolStripMenuItem mi = new ToolStripMenuItem(UiLocalizer.T("电源 · ", "Power · ") + UiLocalizer.TranslateModeName(m.Name, m.Id));
                    mi.Checked = isActive;
                    mi.ForeColor = _menu.ForeColor;
                    if (isActive) mi.Font = new Font(_menu.Font, FontStyle.Bold);
                    mi.Click += delegate(object s, EventArgs e) { _bridge.ApplyPowerMode(modeId); };
                    _menu.Items.Add(mi);
                }
                _menu.Items.Add(new ToolStripSeparator());
            }

            AudioSnapshot audio = _audio.GetSnapshot();
            ToolStripMenuItem micItem = new ToolStripMenuItem(audio.MicMuted
                ? UiLocalizer.T("取消闭麦（恢复全部麦克风）", "Unmute Microphones")
                : UiLocalizer.T("一键闭麦（静音全部麦克风）", "Mute All Microphones"));
            micItem.Checked = audio.MicMuted;
            micItem.ForeColor = audio.MicMuted
                ? (isDark ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 59, 48))
                : _menu.ForeColor;
            micItem.Click += delegate(object s, EventArgs e) { _audio.ToggleMicrophoneMute(); };
            _menu.Items.Add(micItem);

            ToolStripMenuItem sleepItem = new ToolStripMenuItem(UiLocalizer.T("立即熄屏", "Turn Off Display"));
            sleepItem.ForeColor = _menu.ForeColor;
            sleepItem.Click += delegate(object s, EventArgs e) { _bridge.TurnOffScreen(); };
            _menu.Items.Add(sleepItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openPms = new ToolStripMenuItem(UiLocalizer.T("打开 电源模式 原面板...", "Open PowerModeSwitcher..."));
            openPms.ForeColor = _menu.ForeColor;
            openPms.Click += delegate(object s, EventArgs e) { _bridge.OpenServicePopover("PowerModeSwitcher"); };
            _menu.Items.Add(openPms);

            ToolStripMenuItem openMini = new ToolStripMenuItem(UiLocalizer.T("打开 桌面副屏 原面板...", "Open MiniScreen..."));
            openMini.ForeColor = _menu.ForeColor;
            openMini.Click += delegate(object s, EventArgs e) { _bridge.OpenServicePopover("MiniScreen"); };
            _menu.Items.Add(openMini);

            ToolStripMenuItem openBat = new ToolStripMenuItem(UiLocalizer.T("打开 外设电量 原面板...", "Open BatteryHub..."));
            openBat.ForeColor = _menu.ForeColor;
            openBat.Click += delegate(object s, EventArgs e) { _bridge.OpenServicePopover("BatteryHub"); };
            _menu.Items.Add(openBat);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitOnly = new ToolStripMenuItem(UiLocalizer.T("仅退出控制中心（恢复子工具托盘）", "Exit ControlCenter (Restore Worker Trays)"));
            exitOnly.ForeColor = _menu.ForeColor;
            exitOnly.Click += delegate(object s, EventArgs e) { ExitControlCenterOnly(); };
            _menu.Items.Add(exitOnly);

            ToolStripMenuItem exitAll = new ToolStripMenuItem(UiLocalizer.T("退出全部桌面工具", "Exit All Tools"));
            exitAll.ForeColor = isDark ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 59, 48);
            exitAll.Click += delegate(object s, EventArgs e) { ExitAllTools(); };
            _menu.Items.Add(exitAll);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;

            try { if (_traySyncTimer != null) _traySyncTimer.Stop(); } catch { }
            try { if (_selfHealTimer != null) _selfHealTimer.Stop(); } catch { }
            try { SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged; } catch { }
            try { SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged; } catch { }

            try { _audio.Dispose(); } catch { }
            try { _display.Dispose(); } catch { }
            try { _bridge.Dispose(); } catch { }

            if (_popover != null)
            {
                try { _popover.Close(); } catch { }
            }

            try
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            catch { }
            try { _menu.Dispose(); } catch { }

            if (_currentIcon != null)
            {
                _currentIcon.Dispose();
                _currentIcon = null;
            }
            if (_currentHIcon != IntPtr.Zero)
            {
                DestroyIcon(_currentHIcon);
                _currentHIcon = IntPtr.Zero;
            }
        }
    }
}
