using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    public class TrayController : IDisposable
    {
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly EventWaitHandle _showSignal;
        private readonly EventWaitHandle _applySignal;
        private readonly Dispatcher _dispatcher;
        private readonly GamingEngine _gamingEngine;
        private readonly GameWatcher _gameWatcher;
        private readonly WinKeyGuard _winKeyGuard;
        private readonly LiveStatePublisher _livePublisher;
        private readonly JsonSnapshotPublisher<PowerModeSnapshotDto> _snapshotPublisher;
        private readonly IpcCommandServer _ipcServer;
        private readonly HotkeyManager _hotkeyManager;
        private readonly DispatcherTimer _ccWatchdogTimer;
        private readonly object _configLock = new object();
        private PopoverWindow _popover;
        private Icon _currentIcon;
        private string _lastNonGamingModeId;
        private volatile bool _stopWatcher;
        private volatile bool _trayVisible;
        private volatile bool _sawControlCenterAlive;
        private readonly DateTime _startedUtc = DateTime.UtcNow;

        public AppConfig Config { get; private set; }
        public GamingEngine Gaming { get { return _gamingEngine; } }
        public GameWatcher Watcher { get { return _gameWatcher; } }
        public PopoverWindow Popover { get { return EnsurePopover(); } }

        private PopoverWindow EnsurePopover()
        {
            if (_popover == null)
            {
                _popover = new PopoverWindow(this);
            }
            return _popover;
        }

        public TrayController(EventWaitHandle showSignal, bool openOnStart)
            : this(showSignal, null, openOnStart, false)
        {
        }

        public TrayController(EventWaitHandle showSignal, EventWaitHandle applySignal, bool openOnStart)
            : this(showSignal, applySignal, openOnStart, false)
        {
        }

        public TrayController(EventWaitHandle showSignal, EventWaitHandle applySignal, bool openOnStart, bool headless)
        {
            _showSignal = showSignal;
            _applySignal = applySignal;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _trayVisible = !headless;
            Config = ConfigStore.Load();
            MonitorControl.ConfigureVcp(
                (byte)Config.MonitorVcpCode,
                (uint)Config.MonitorFpsPresetValue,
                (uint)Config.MonitorNormalPresetValue);
            _gamingEngine = new GamingEngine();
            _winKeyGuard = new WinKeyGuard();
            _livePublisher = new LiveStatePublisher();
            _snapshotPublisher = new JsonSnapshotPublisher<PowerModeSnapshotDto>(
                IpcConstants.PowerModeSnapshotMap, IpcConstants.PowerModeSnapshotMagic);
            _hotkeyManager = new HotkeyManager(ToggleGamingModeQuick, TurnOffScreenWithDelay);

            _menu = new ContextMenuStrip();
            _menu.Font = new Font("Microsoft YaHei UI", 9.5f);
            _menu.ShowImageMargin = true;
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
            _gameWatcher = new GameWatcher(this);

            // Sync gaming boost & monitor preset if Windows is already in a gaming mode on startup
            PowerStateSnapshot initSnap = PowerManager.ReadCurrentState();
            PowerMode initActive = FindMatchingMode(initSnap);
            if (initActive != null)
            {
                if (initActive.GameBoost)
                {
                    _gamingEngine.SetBoostActive(true);
                }
                if (initActive.MonitorFpsPreset)
                {
                    _gamingEngine.SetMonitorFpsActive(true, false);
                }
                if (initActive.LockEnglishIme)
                {
                    _gamingEngine.SetEnglishImeLock(true);
                }
                if (!initActive.GameBoost)
                {
                    _lastNonGamingModeId = initActive.Id;
                }
            }

            UpdateWinKeyGuard();
            UpdateHotkeys();
            PublishLiveState();
            RefreshTrayVisual();
            StartShowSignalWatcher();

            _ipcServer = new IpcCommandServer(IpcConstants.PowerModePipe, HandleIpcCommand);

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
            PublishLiveState();
        }

        private string HandleIpcCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "ERR:empty";
            string cmd = raw.Trim();
            if (string.Equals(cmd, "ping", StringComparison.OrdinalIgnoreCase))
            {
                return "PONG";
            }
            if (cmd.StartsWith("apply_mode ", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Substring("apply_mode ".Length).Trim();
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    PowerMode found = FindModeByNameOrId(target);
                    if (found != null)
                    {
                        SwitchToMode(found, true);
                    }
                }));
                return "OK";
            }
            if (string.Equals(cmd, "toggle_gaming", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate() { ToggleGamingModeQuick(); }));
                return "OK";
            }
            if (string.Equals(cmd, "screen_off", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate() { TurnOffScreenWithDelay(); }));
                return "OK";
            }
            if (cmd.StartsWith("set_winkey ", StringComparison.OrdinalIgnoreCase))
            {
                string mode = cmd.Substring("set_winkey ".Length).Trim();
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    Config.WinKeyGuardMode = mode;
                    SaveConfigThreadSafe();
                    UpdateWinKeyGuard();
                }));
                return "OK";
            }
            if (string.Equals(cmd, "show_popover", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    RefreshTrayVisual();
                    EnsurePopover().ShowPopover();
                }));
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
                _dispatcher.BeginInvoke(new Action(delegate() { ExitApplication(); }));
                return "OK";
            }
            return "ERR:unknown";
        }

        private void StartShowSignalWatcher()
        {
            if (_showSignal == null && _applySignal == null) return;
            Thread watcher = new Thread(delegate()
            {
                WaitHandle[] handles = (_showSignal != null && _applySignal != null)
                    ? new WaitHandle[] { _showSignal, _applySignal }
                    : new WaitHandle[] { _showSignal ?? _applySignal };

                while (!_stopWatcher)
                {
                    int idx = WaitHandle.WaitAny(handles, 350);
                    if (_stopWatcher) break;
                    if (idx == WaitHandle.WaitTimeout) continue;

                    WaitHandle fired = handles[idx];
                    if (fired == _showSignal)
                    {
                        _dispatcher.BeginInvoke(new Action(delegate()
                        {
                            RefreshTrayVisual();
                            EnsurePopover().ShowPopover();
                        }));
                    }
                    else if (fired == _applySignal)
                    {
                        string target = null;
                        try
                        {
                            if (File.Exists(Program.CliApplySignalPath))
                            {
                                target = File.ReadAllText(Program.CliApplySignalPath, Encoding.UTF8).Trim();
                            }
                        }
                        catch { }

                        if (!string.IsNullOrEmpty(target))
                        {
                            string captured = target;
                            _dispatcher.BeginInvoke(new Action(delegate()
                            {
                                PowerMode found = FindModeByNameOrId(captured);
                                if (found != null)
                                {
                                    SwitchToMode(found, true);
                                }
                            }));
                        }
                    }
                }
            });
            watcher.IsBackground = true;
            watcher.Start();
        }

        private PowerMode FindModeByNameOrId(string nameOrId)
        {
            if (Config == null || Config.Modes == null || string.IsNullOrEmpty(nameOrId)) return null;
            for (int i = 0; i < Config.Modes.Count; i++)
            {
                PowerMode m = Config.Modes[i];
                if (string.Equals(m.Name, nameOrId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Id, nameOrId, StringComparison.OrdinalIgnoreCase))
                {
                    return m;
                }
            }
            return null;
        }

        public void GetWatchedGamesSnapshot(out bool enabled, out string[] processes)
        {
            lock (_configLock)
            {
                if (Config == null)
                {
                    enabled = false;
                    processes = new string[0];
                    return;
                }
                enabled = Config.AutoGameSwitchEnabled;
                processes = Config.WatchedGameProcesses != null
                    ? Config.WatchedGameProcesses.ToArray()
                    : new string[0];
            }
        }

        public void SaveConfigThreadSafe()
        {
            lock (_configLock)
            {
                ConfigStore.Save(Config);
            }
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

        public PowerMode FindGamingMode()
        {
            if (Config == null || Config.Modes == null) return null;
            for (int i = 0; i < Config.Modes.Count; i++)
            {
                if (Config.Modes[i].Id == "gaming") return Config.Modes[i];
            }
            for (int i = 0; i < Config.Modes.Count; i++)
            {
                if (Config.Modes[i].GameBoost) return Config.Modes[i];
            }
            return null;
        }

        public PowerMode FindMatchingMode(PowerStateSnapshot snap)
        {
            if (Config == null || Config.Modes == null) return null;

            if (!string.IsNullOrEmpty(Config.LastAppliedModeId))
            {
                for (int i = 0; i < Config.Modes.Count; i++)
                {
                    if (Config.Modes[i].Id == Config.LastAppliedModeId && Config.Modes[i].Matches(snap))
                    {
                        return Config.Modes[i];
                    }
                }
            }

            for (int i = 0; i < Config.Modes.Count; i++)
            {
                if (Config.Modes[i].Matches(snap))
                {
                    return Config.Modes[i];
                }
            }
            return null;
        }

        public void SwitchToMode(PowerMode mode, bool notify)
        {
            SwitchToModeInternal(mode, notify, false);
        }

        public void SwitchToModeInternal(PowerMode mode, bool notify, bool fromAutoWatcher)
        {
            try
            {
                if (!fromAutoWatcher && _gameWatcher != null)
                {
                    _gameWatcher.NotifyManualModeSwitch(mode);
                }

                // If enabling GameBoost, show subtle notification right before Do Not Disturb activates
                bool willMute = mode.GameBoost;
                if (notify && Config.ShowNotifications && willMute)
                {
                    ShowSwitchBalloon(mode, fromAutoWatcher);
                }

                PowerManager.ApplyMode(mode);
                _gamingEngine.SetBoostActive(mode.GameBoost);
                _gamingEngine.SetMonitorFpsActive(mode.MonitorFpsPreset, false);
                _gamingEngine.SetEnglishImeLock(mode.LockEnglishIme);
                UpdateWinKeyGuard();

                if (!string.IsNullOrEmpty(mode.Id))
                {
                    if (!mode.GameBoost)
                    {
                        _lastNonGamingModeId = mode.Id;
                    }
                    Config.LastAppliedModeId = mode.Id;
                    ConfigStore.Save(Config);
                }
                PublishLiveState();
                RefreshTrayVisual();

                if (_popover != null && _popover.IsVisible)
                {
                    _popover.RenderCurrentView();
                }

                if (notify && Config.ShowNotifications && !willMute)
                {
                    ShowSwitchBalloon(mode, fromAutoWatcher);
                }
            }
            catch (Exception ex)
            {
                if (!fromAutoWatcher)
                {
                    MessageBox.Show("切换模式失败：" + ex.Message, "显示与待机", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ShowSwitchBalloon(PowerMode mode, bool fromAutoWatcher)
        {
            string prefix = fromAutoWatcher ? "自动切换至" : "已切换至";
            string title = prefix + "「" + mode.Name + "」";
            string body = mode.GetCompactSubtitle(PowerManager.ReadCurrentState().HasBattery);
            if (fromAutoWatcher && mode.GameBoost && _gameWatcher != null && !string.IsNullOrEmpty(_gameWatcher.DetectedGameProcess))
            {
                body = "检测到 " + _gameWatcher.DetectedGameProcess + " · " + body;
            }
            if (_trayVisible)
            {
                _trayIcon.BalloonTipTitle = title;
                _trayIcon.BalloonTipText = body;
                _trayIcon.BalloonTipIcon = ToolTipIcon.None;
                _trayIcon.ShowBalloonTip(2000);
            }
            else
            {
                ControlCenterBridgeUtil.RelayNotification("PowerModeSwitcher", "info", title, body);
            }
        }

        public void UpdateWinKeyGuard()
        {
            if (_winKeyGuard == null || Config == null) return;
            string mode = Config.WinKeyGuardMode ?? "off";
            if (string.Equals(mode, "always", StringComparison.OrdinalIgnoreCase))
            {
                _winKeyGuard.SetEnabled(true);
            }
            else if (string.Equals(mode, "game", StringComparison.OrdinalIgnoreCase))
            {
                _winKeyGuard.SetEnabled(_gamingEngine.IsBoostActive);
            }
            else
            {
                _winKeyGuard.SetEnabled(false);
            }
            PublishLiveState();
        }

        public void UpdateHotkeys()
        {
            if (_hotkeyManager == null || Config == null) return;
            _hotkeyManager.SetEnabled(Config.GlobalHotkeysEnabled);
        }

        public void PublishLiveState()
        {
            if (_livePublisher == null || _gamingEngine == null || _winKeyGuard == null) return;
            _livePublisher.Publish(
                _gamingEngine.IsBoostActive,
                _gamingEngine.IsEnglishImeLocked,
                _winKeyGuard.IsActive,
                _gamingEngine.IsMonitorFpsActive,
                _gamingEngine.CurrentRefreshRateHz);

            if (_snapshotPublisher == null) return;
            try
            {
                PowerStateSnapshot snap = PowerManager.ReadCurrentState();
                PowerMode active = FindMatchingMode(snap);

                PowerModeSnapshotDto dto = new PowerModeSnapshotDto();
                dto.ActiveModeId = active != null ? (active.Id ?? "") : "";
                dto.ActiveModeName = active != null ? (active.Name ?? "") : (snap.SchemeName ?? "自定义");
                dto.ActiveModeColorHex = active != null && !string.IsNullOrEmpty(active.ColorHex) ? active.ColorHex : "#8E8E93";
                dto.SchemeName = snap.SchemeName ?? "";
                dto.HasBattery = snap.HasBattery;
                dto.AcDisplayMinutes = snap.AcDisplayMinutes;
                dto.AcSleepMinutes = snap.AcSleepMinutes;
                dto.BoostActive = _gamingEngine.IsBoostActive;
                dto.ImeEnglishLocked = _gamingEngine.IsEnglishImeLocked;
                dto.WinKeyGuarded = _winKeyGuard.IsActive;
                dto.WinKeyGuardMode = Config != null ? (Config.WinKeyGuardMode ?? "off") : "off";
                dto.MonitorFpsActive = _gamingEngine.IsMonitorFpsActive;
                dto.RefreshRateHz = _gamingEngine.CurrentRefreshRateHz;
                dto.AutoGameSwitchEnabled = Config != null && Config.AutoGameSwitchEnabled;
                dto.DetectedGameProcess = _gameWatcher != null ? (_gameWatcher.DetectedGameProcess ?? "") : "";
                dto.TrayVisible = _trayVisible;

                if (Config != null && Config.Modes != null)
                {
                    for (int i = 0; i < Config.Modes.Count; i++)
                    {
                        PowerMode m = Config.Modes[i];
                        dto.Modes.Add(new PowerModeSummaryItem
                        {
                            Id = m.Id ?? "",
                            Name = m.Name ?? "",
                            IconKey = m.GetEffectiveIconKey(),
                            ColorHex = !string.IsNullOrEmpty(m.ColorHex) ? m.ColorHex : "#0A84FF",
                            GameBoost = m.GameBoost,
                            Subtitle = m.GetCompactSubtitle(snap.HasBattery)
                        });
                    }
                }

                _snapshotPublisher.Publish(dto);
            }
            catch { }
        }

        public void ToggleGamingModeQuick()
        {
            if (Config == null || Config.Modes == null || Config.Modes.Count == 0) return;
            if (_gamingEngine.IsBoostActive)
            {
                PowerMode target = null;
                if (!string.IsNullOrEmpty(_lastNonGamingModeId))
                {
                    target = FindModeByNameOrId(_lastNonGamingModeId);
                }
                if (target == null)
                {
                    target = FindModeByNameOrId("home");
                }
                if (target == null)
                {
                    for (int i = 0; i < Config.Modes.Count; i++)
                    {
                        if (!Config.Modes[i].GameBoost)
                        {
                            target = Config.Modes[i];
                            break;
                        }
                    }
                }
                if (target != null)
                {
                    SwitchToMode(target, true);
                }
            }
            else
            {
                PowerMode gaming = FindGamingMode();
                if (gaming != null)
                {
                    SwitchToMode(gaming, true);
                }
            }
        }

        public void SaveAndRefreshTray()
        {
            SaveConfigThreadSafe();
            PublishLiveState();
            RefreshTrayVisual();
        }

        public void RefreshTrayVisual()
        {
            PowerStateSnapshot snap = PowerManager.ReadCurrentState();
            PowerMode active = FindMatchingMode(snap);

            Color accent = active != null ? active.GetDrawingColor() : Color.FromArgb(142, 142, 147);
            Icon newIcon = IconHelper.CreateTrayIcon(accent);
            Icon oldIcon = _currentIcon;
            _currentIcon = newIcon;
            _trayIcon.Icon = newIcon;

            if (oldIcon != null)
            {
                oldIcon.Dispose();
            }

            string modeLabel = active != null ? active.Name : snap.SchemeName;
            string line2 = _gamingEngine.IsBoostActive
                ? string.Format("{0} · {1}Hz · 1ms", snap.SchemeName, _gamingEngine.CurrentRefreshRateHz > 0 ? _gamingEngine.CurrentRefreshRateHz : 60)
                : string.Format("熄屏 {0} / 睡眠 {1}",
                    PowerManager.FormatMinutes(snap.AcDisplayMinutes),
                    PowerManager.FormatMinutes(snap.AcSleepMinutes));

            string tip = "显示与待机 · " + modeLabel + "\n" + line2;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;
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

            bool isDark = ConfigStore.ResolveIsDark(Config.ThemePreference);
            _menu.Renderer = new AppleMenuRenderer(isDark);
            _menu.BackColor = isDark ? Color.FromArgb(36, 36, 38) : Color.FromArgb(248, 248, 250);
            _menu.ForeColor = isDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);

            PowerStateSnapshot snap = PowerManager.ReadCurrentState();
            PowerMode active = FindMatchingMode(snap);

            for (int i = 0; i < Config.Modes.Count; i++)
            {
                PowerMode mode = Config.Modes[i];
                bool isActive = (active != null && active.Id == mode.Id);

                ToolStripMenuItem item = new ToolStripMenuItem(mode.Name);
                item.Checked = isActive;
                item.Image = IconHelper.CreateColorDotBitmap(mode.GetDrawingColor(), 14);
                item.ForeColor = _menu.ForeColor;
                if (isActive)
                {
                    item.Font = new Font(_menu.Font, FontStyle.Bold);
                }
                item.Click += delegate(object s, EventArgs e)
                {
                    SwitchToMode(mode, true);
                };
                _menu.Items.Add(item);
            }

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem sleepItem = new ToolStripMenuItem("立即熄屏");
            sleepItem.ForeColor = _menu.ForeColor;
            sleepItem.Click += delegate(object s, EventArgs e) { TurnOffScreenWithDelay(); };
            _menu.Items.Add(sleepItem);

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开面板...");
            openItem.ForeColor = _menu.ForeColor;
            openItem.Click += delegate(object s, EventArgs e) { EnsurePopover().ShowPopover(); };
            _menu.Items.Add(openItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.ForeColor = isDark ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 59, 48);
            exitItem.Click += delegate(object s, EventArgs e) { ExitApplication(); };
            _menu.Items.Add(exitItem);
        }

        public void TurnOffScreenWithDelay()
        {
            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(450);
            timer.Tick += delegate(object s, EventArgs e)
            {
                timer.Stop();
                PowerManager.TurnOffMonitorNow();
            };
            timer.Start();
        }

        public void ExitApplication()
        {
            Dispose();
            System.Windows.Application app = System.Windows.Application.Current;
            if (app != null)
            {
                app.Shutdown();
            }
        }

        public void Dispose()
        {
            _stopWatcher = true;
            if (_ccWatchdogTimer != null)
            {
                try { _ccWatchdogTimer.Stop(); } catch { }
            }
            if (_ipcServer != null)
            {
                _ipcServer.Dispose();
            }
            if (_snapshotPublisher != null)
            {
                _snapshotPublisher.Dispose();
            }
            if (_hotkeyManager != null)
            {
                _hotkeyManager.Dispose();
            }
            if (_winKeyGuard != null)
            {
                _winKeyGuard.Dispose();
            }
            if (_gameWatcher != null)
            {
                _gameWatcher.Dispose();
            }
            if (_gamingEngine != null)
            {
                _gamingEngine.Dispose();
            }
            if (_livePublisher != null)
            {
                _livePublisher.Dispose();
            }
            if (_popover != null)
            {
                _popover.Close();
                _popover = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_currentIcon != null)
            {
                _currentIcon.Dispose();
                _currentIcon = null;
            }
        }
    }
}
