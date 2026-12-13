using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;
using LittleTools.Shared;

namespace BatteryHub
{
    public sealed class TrayController : IDisposable
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVNODES_CHANGED = 0x0007;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr handle);

        private sealed class DeviceChangeWatcher : NativeWindow, IDisposable
        {
            private readonly TrayController _owner;
            private long _lastNotifyTick;

            public DeviceChangeWatcher(TrayController owner)
            {
                _owner = owner;
                CreateParams cp = new CreateParams();
                cp.Caption = "BatteryHubDeviceWatcher";
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_DEVICECHANGE)
                {
                    int wp = m.WParam.ToInt32();
                    if (wp == DBT_DEVNODES_CHANGED || wp == DBT_DEVICEARRIVAL || wp == DBT_DEVICEREMOVECOMPLETE)
                    {
                        long now = Environment.TickCount;
                        long elapsed = unchecked((uint)((int)now - (int)_lastNotifyTick));
                        if (_lastNotifyTick == 0 || elapsed >= 1200)
                        {
                            _lastNotifyTick = now;
                            _owner.ScheduleDelayedRefresh();
                        }
                    }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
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
        private readonly BatteryManager _manager;
        private readonly BatteryLivePublisher _publisher;
        private readonly JsonSnapshotPublisher<BatteryHubSnapshotDto> _snapshotPublisher;
        private readonly IpcCommandServer _ipcServer;
        private readonly DispatcherTimer _ccWatchdogTimer;
        private readonly DeviceChangeWatcher _deviceWatcher;
        private PopoverWindow _popover;

        private Icon _currentIcon;
        private IntPtr _currentHIcon;
        private volatile bool _stopRequested;
        private volatile bool _trayVisible;
        private volatile bool _sawControlCenterAlive;
        private readonly DateTime _startedUtc = DateTime.UtcNow;
        private bool _disposed;

        private string _lastVisualSignature = "";

        public BatteryConfig Config { get; private set; }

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

            _manager = new BatteryManager(Config);
            _publisher = new BatteryLivePublisher();
            _snapshotPublisher = new JsonSnapshotPublisher<BatteryHubSnapshotDto>(
                IpcConstants.BatteryHubSnapshotMap, IpcConstants.BatteryHubSnapshotMagic);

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
            _deviceWatcher = new DeviceChangeWatcher(this);

            _manager.SnapshotUpdated += Manager_SnapshotUpdated;
            _manager.LowBatteryAlertTriggered += Manager_LowBatteryAlertTriggered;

            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

            UpdateTrayVisualAndIpc(new BatterySnapshot());
            _manager.Start();
            StartShowSignalWatcher();
            _ipcServer = new IpcCommandServer(IpcConstants.BatteryHubPipe, HandleIpcCommand);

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
            _lastVisualSignature = "";
            UpdateTrayVisualAndIpc(_manager.GetSnapshot());
        }

        private string HandleIpcCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "ERR:empty";
            string cmd = raw.Trim();
            if (string.Equals(cmd, "ping", StringComparison.OrdinalIgnoreCase))
            {
                return "PONG";
            }
            if (string.Equals(cmd, "refresh", StringComparison.OrdinalIgnoreCase))
            {
                RequestRefresh();
                return "OK";
            }
            if (string.Equals(cmd, "show_popover", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (!_disposed) EnsurePopover().ShowPopover();
                }));
                return "OK";
            }
            if (cmd.StartsWith("set_tray ", StringComparison.OrdinalIgnoreCase))
            {
                string arg = cmd.Substring("set_tray ".Length).Trim();
                bool vis = (arg == "1" || string.Equals(arg, "true", StringComparison.OrdinalIgnoreCase));
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (!_disposed) SetTrayVisible(vis);
                }));
                return "OK";
            }
            if (string.Equals(cmd, "shutdown", StringComparison.OrdinalIgnoreCase))
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    Dispose();
                    System.Windows.Application app = System.Windows.Application.Current;
                    if (app != null) app.Shutdown();
                }));
                return "OK";
            }
            return "ERR:unknown";
        }

        public BatterySnapshot GetSnapshot()
        {
            return _manager.GetSnapshot();
        }

        public void RequestRefresh()
        {
            _manager.RequestRefresh();
        }

        public void ScheduleDelayedRefresh()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                Thread.Sleep(700);
                if (!_stopRequested) _manager.RequestRefresh();
            });
        }

        public void SaveOverride(string deviceId, string customName, DeviceKind customKind, bool hidden)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            DeviceOverride ov = FindOrCreateOverride(deviceId);
            ov.CustomName = (customName ?? "").Trim();
            ov.CustomKind = customKind == DeviceKind.Unknown ? "" : customKind.ToString();
            ov.Hidden = hidden;
            ConfigStore.Save(Config);
            _manager.ReapplyOverridesAndNotify();
        }

        public int HiddenDeviceCount()
        {
            int count = 0;
            for (int i = 0; i < Config.Overrides.Count; i++)
            {
                if (Config.Overrides[i].Hidden) count++;
            }
            return count;
        }

        public void RestoreAllHiddenDevices()
        {
            bool changed = false;
            for (int i = 0; i < Config.Overrides.Count; i++)
            {
                if (Config.Overrides[i].Hidden)
                {
                    Config.Overrides[i].Hidden = false;
                    changed = true;
                }
            }
            if (changed)
            {
                ConfigStore.Save(Config);
                _manager.ReapplyOverridesAndNotify();
            }
        }

        public void SetTrayTheme(string pref)
        {
            Config.TrayThemePreference = pref;
            ConfigStore.Save(Config);
            _lastVisualSignature = "";
            UpdateTrayVisualAndIpc(_manager.GetSnapshot());
        }

        public void SetTrayIconMode(string mode)
        {
            Config.TrayIconMode = mode;
            ConfigStore.Save(Config);
            _lastVisualSignature = "";
            UpdateTrayVisualAndIpc(_manager.GetSnapshot());
        }

        public void SetPollIntervalSec(int sec)
        {
            Config.PollIntervalSec = sec;
            ConfigStore.Save(Config);
            _manager.RequestRefresh();
        }

        public void SetLowBatteryAlertEnabled(bool enabled)
        {
            Config.LowBatteryAlertEnabled = enabled;
            ConfigStore.Save(Config);
        }

        public void SetLowBatteryThresholdPct(int pct)
        {
            Config.LowBatteryThresholdPct = pct;
            ConfigStore.Save(Config);
            _manager.ReapplyOverridesAndNotify();
        }

        public void SetShowSleepingDevices(bool show)
        {
            Config.ShowSleepingDevices = show;
            ConfigStore.Save(Config);
            _manager.ReapplyOverridesAndNotify();
        }

        private DeviceOverride FindOrCreateOverride(string id)
        {
            for (int i = 0; i < Config.Overrides.Count; i++)
            {
                if (string.Equals(Config.Overrides[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return Config.Overrides[i];
                }
            }
            DeviceOverride ov = new DeviceOverride();
            ov.Id = id;
            Config.Overrides.Add(ov);
            return ov;
        }

        private void Manager_SnapshotUpdated(object sender, EventArgs e)
        {
            BatterySnapshot snap = _manager.GetSnapshot();
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    UpdateTrayVisualAndIpc(snap);
                    if (_popover != null && _popover.IsVisible)
                    {
                        _popover.OnSnapshotUpdated(snap);
                    }
                }));
            }
            catch { }
        }

        private void Manager_LowBatteryAlertTriggered(object sender, LowBatteryAlertEventArgs e)
        {
            if (e == null || e.Device == null) return;
            BatteryDevice dev = e.Device;
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    string title = dev.DisplayName + " 电量偏低";
                    string msg = string.Format("当前剩余电量 {0}%，建议及时充电。", dev.Percent);
                    if (_trayVisible)
                    {
                        _trayIcon.ShowBalloonTip(4500, title, msg, ToolTipIcon.Warning);
                    }
                    else
                    {
                        ControlCenterBridgeUtil.RelayNotification("BatteryHub", "warning", title, msg);
                    }
                }));
            }
            catch { }
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                ScheduleDelayedRefresh();
            }
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            try
            {
                _dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_disposed) return;
                    _lastVisualSignature = "";
                    UpdateTrayVisualAndIpc(_manager.GetSnapshot());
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
                                if (!_disposed) EnsurePopover().ShowPopover();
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

        private void UpdateTrayVisualAndIpc(BatterySnapshot snap)
        {
            List<BatteryDevice> list = snap.VisibleDevices ?? new List<BatteryDevice>();
            int lowestPct = -1;
            BatteryDevice lowestDev = null;
            bool anyLow = false;
            bool anyCharging = false;
            bool anySleeping = false;

            for (int i = 0; i < list.Count; i++)
            {
                BatteryDevice d = list[i];
                if (d.IsLowBattery) anyLow = true;
                if (d.State == BatteryState.Charging) anyCharging = true;
                if (d.State == BatteryState.Sleeping) anySleeping = true;

                if (d.Percent >= 0 && (lowestPct < 0 || d.Percent < lowestPct))
                {
                    lowestPct = d.Percent;
                    lowestDev = d;
                }
            }

            _publisher.Publish(
                list.Count,
                lowestPct,
                anyLow,
                anyCharging,
                anySleeping,
                lowestDev != null ? lowestDev.DisplayName : "");

            if (_snapshotPublisher != null)
            {
                BatteryHubSnapshotDto dto = new BatteryHubSnapshotDto();
                dto.DeviceCount = list.Count;
                dto.LowestPercent = lowestPct;
                dto.AnyLowAlert = anyLow;
                dto.AnyCharging = anyCharging;
                dto.AnySleeping = anySleeping;
                dto.LowestDeviceName = lowestDev != null ? (lowestDev.DisplayName ?? "") : "";
                dto.TrayVisible = _trayVisible;
                for (int i = 0; i < list.Count; i++)
                {
                    BatteryDevice d = list[i];
                    dto.Devices.Add(new BatteryDeviceDto
                    {
                        Id = d.Id ?? "",
                        DisplayName = d.DisplayName ?? "",
                        Kind = d.Kind.ToString(),
                        Connection = d.Connection.ToString(),
                        State = d.State.ToString(),
                        Percent = d.Percent,
                        IsFromCache = d.IsFromCache,
                        IsLowBattery = d.IsLowBattery,
                        DetailNote = d.DetailNote ?? ""
                    });
                }
                _snapshotPublisher.Publish(dto);
            }

            string tooltip = BuildTooltipText(list, lowestDev);
            _trayIcon.Text = tooltip;

            bool isDark = ConfigStore.ResolveIsDark(Config.TrayThemePreference);
            string sig = string.Format("{0}|{1}|{2}|{3}|{4}",
                Config.TrayIconMode,
                isDark ? 1 : 0,
                lowestPct,
                anyCharging ? 1 : 0,
                (lowestDev != null && lowestDev.State == BatteryState.Sleeping && lowestDev.IsFromCache) ? 1 : 0);

            if (string.Equals(_lastVisualSignature, sig, StringComparison.Ordinal)) return;
            _lastVisualSignature = sig;

            bool chargingIcon = lowestDev != null && lowestDev.State == BatteryState.Charging;
            bool dimmedIcon = lowestDev != null && lowestDev.State == BatteryState.Sleeping;

            Icon newIcon;
            IntPtr hIcon = CreateTrayIconHandle(
                Config.TrayIconMode,
                lowestPct,
                chargingIcon,
                dimmedIcon,
                Config.LowBatteryThresholdPct,
                isDark,
                out newIcon);

            Icon oldIcon = _currentIcon;
            IntPtr oldHIcon = _currentHIcon;
            _currentIcon = newIcon;
            _currentHIcon = hIcon;
            _trayIcon.Icon = newIcon;

            if (oldIcon != null) oldIcon.Dispose();
            if (oldHIcon != IntPtr.Zero) DestroyIcon(oldHIcon);
        }

        private static string BuildTooltipText(List<BatteryDevice> list, BatteryDevice lowestDev)
        {
            string text;
            if (list.Count == 0)
            {
                text = "外设电量 · 未检测到无线外设";
            }
            else if (list.Count == 1)
            {
                BatteryDevice d = list[0];
                if (d.Percent >= 0)
                {
                    string st = d.State == BatteryState.Charging
                        ? " 充电中"
                        : (d.State == BatteryState.Sleeping ? " 休眠(缓存)" : "");
                    text = string.Format("{0}: {1}%{2}", d.DisplayName, d.Percent, st);
                }
                else
                {
                    text = d.DisplayName + ": 休眠中";
                }
            }
            else if (lowestDev != null && lowestDev.Percent >= 0)
            {
                text = string.Format("外设电量 ({0} 台) · 最低 {1} {2}%", list.Count, lowestDev.DisplayName, lowestDev.Percent);
            }
            else
            {
                text = string.Format("外设电量 · {0} 台外设休眠中", list.Count);
            }

            if (text.Length > 63) text = text.Substring(0, 62) + "…";
            return text;
        }

        private static Color ResolveBatteryColor(int pct, bool charging, bool dimmed, int lowThreshold)
        {
            if (charging) return Color.FromArgb(48, 209, 88);
            if (pct < 0) return Color.FromArgb(142, 142, 147);
            if (dimmed) return Color.FromArgb(142, 142, 147);
            if (pct <= lowThreshold) return Color.FromArgb(255, 69, 58);
            if (pct <= lowThreshold + 15) return Color.FromArgb(255, 159, 10);
            return Color.FromArgb(48, 209, 88);
        }

        private static IntPtr CreateTrayIconHandle(
            string mode,
            int pct,
            bool charging,
            bool dimmed,
            int lowThreshold,
            bool isDark,
            out Icon icon)
        {
            Color accent = ResolveBatteryColor(pct, charging, dimmed, lowThreshold);

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                if (string.Equals(mode, "percent", StringComparison.OrdinalIgnoreCase))
                {
                    string label = pct >= 0 ? pct.ToString() : "--";
                    Color bgCol = isDark ? Color.FromArgb(32, 34, 40) : Color.FromArgb(242, 242, 247);
                    Color borderCol = pct >= 0 ? accent : Color.FromArgb(142, 142, 147);
                    Color textCol = isDark ? Color.White : Color.FromArgb(24, 24, 28);
                    if (pct >= 0 && pct <= lowThreshold && !charging) textCol = Color.FromArgb(255, 69, 58);

                    using (GraphicsPath gp = CreateRoundedRect(1.5f, 4.5f, 29f, 23f, 6.5f))
                    using (SolidBrush bg = new SolidBrush(bgCol))
                    using (Pen border = new Pen(borderCol, 2.0f))
                    {
                        g.FillPath(bg, gp);
                        g.DrawPath(border, gp);
                    }

                    float fontSize = label.Length >= 3 ? 10.5f : 13.0f;
                    using (Font f = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point))
                    using (SolidBrush tb = new SolidBrush(textCol))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(label, f, tb, new RectangleF(1f, 5f, 30f, 23f), sf);
                    }
                }
                else
                {
                    Color frameColor = isDark ? Color.FromArgb(232, 236, 244) : Color.FromArgb(52, 54, 62);
                    Color innerBg = isDark ? Color.FromArgb(24, 26, 32) : Color.FromArgb(248, 248, 252);

                    using (GraphicsPath body = CreateRoundedRect(2f, 7f, 24f, 18f, 4.5f))
                    using (SolidBrush bg = new SolidBrush(innerBg))
                    using (Pen border = new Pen(frameColor, 2.2f))
                    {
                        g.FillPath(bg, body);
                        g.DrawPath(border, body);
                    }

                    // Positive terminal nub
                    using (SolidBrush cap = new SolidBrush(frameColor))
                    {
                        g.FillRectangle(cap, 27.5f, 12.5f, 2.6f, 7f);
                    }

                    // Level fill
                    if (pct > 0)
                    {
                        float maxW = 18.0f;
                        float fillW = Math.Max(2.5f, maxW * Math.Min(100, pct) / 100.0f);
                        using (GraphicsPath fill = CreateRoundedRect(5f, 10f, fillW, 12f, 2.0f))
                        using (SolidBrush fb = new SolidBrush(accent))
                        {
                            g.FillPath(fb, fill);
                        }
                    }

                    // Lightning indicator when charging
                    if (charging)
                    {
                        PointF[] bolt = new PointF[]
                        {
                            new PointF(15f, 9f),
                            new PointF(10.5f, 16.5f),
                            new PointF(14.5f, 16.5f),
                            new PointF(13f, 23f),
                            new PointF(18.5f, 15f),
                            new PointF(14.5f, 15f)
                        };
                        using (SolidBrush wb = new SolidBrush(Color.White))
                        {
                            g.FillPolygon(wb, bolt);
                        }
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

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开电量中心");
            openItem.Font = new Font(_menu.Font, FontStyle.Bold);
            openItem.ForeColor = _menu.ForeColor;
            openItem.Click += delegate(object s, EventArgs e) { EnsurePopover().ShowPopover(); };
            _menu.Items.Add(openItem);
            _menu.Items.Add(new ToolStripSeparator());

            BatterySnapshot snap = _manager.GetSnapshot();
            if (snap.VisibleDevices.Count == 0)
            {
                ToolStripMenuItem emptyItem = new ToolStripMenuItem("未检测到无线外设");
                emptyItem.Enabled = false;
                _menu.Items.Add(emptyItem);
            }
            else
            {
                for (int i = 0; i < snap.VisibleDevices.Count; i++)
                {
                    BatteryDevice d = snap.VisibleDevices[i];
                    string pctTxt = d.Percent >= 0 ? (d.Percent.ToString() + "%") : "--";
                    string suffix = d.State == BatteryState.Charging
                        ? " (充电中)"
                        : (d.State == BatteryState.Sleeping ? " (休眠)" : "");
                    ToolStripMenuItem devItem = new ToolStripMenuItem(string.Format("{0} · {1}{2}", d.DisplayName, pctTxt, suffix));
                    devItem.ForeColor = _menu.ForeColor;
                    devItem.Click += delegate(object s, EventArgs e) { EnsurePopover().ShowPopover(); };
                    _menu.Items.Add(devItem);
                }
            }

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem refreshItem = new ToolStripMenuItem("立即刷新");
            refreshItem.ForeColor = _menu.ForeColor;
            refreshItem.Click += delegate(object s, EventArgs e) { RequestRefresh(); };
            _menu.Items.Add(refreshItem);

            bool autoStart = ConfigStore.IsAutoStartEnabled();
            ToolStripMenuItem autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.Checked = autoStart;
            autoItem.ForeColor = _menu.ForeColor;
            autoItem.Click += delegate(object s, EventArgs e) { ConfigStore.SetAutoStart(!autoStart); };
            _menu.Items.Add(autoItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 BatteryHub");
            exitItem.ForeColor = isDark ? Color.FromArgb(255, 69, 58) : Color.FromArgb(255, 59, 48);
            exitItem.Click += delegate(object s, EventArgs e)
            {
                Dispose();
                System.Windows.Application app = System.Windows.Application.Current;
                if (app != null) app.Shutdown();
            };
            _menu.Items.Add(exitItem);
        }

        public void OnSystemShutdown()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;

            try { SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged; } catch { }
            try { SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged; } catch { }

            try { if (_ccWatchdogTimer != null) _ccWatchdogTimer.Stop(); } catch { }
            try { if (_ipcServer != null) _ipcServer.Dispose(); } catch { }
            try { if (_snapshotPublisher != null) _snapshotPublisher.Dispose(); } catch { }
            try { _manager.Dispose(); } catch { }
            try { _publisher.Dispose(); } catch { }
            try { _deviceWatcher.Dispose(); } catch { }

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
