using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace BatteryHub
{
    public sealed class BatterySnapshot
    {
        public List<BatteryDevice> VisibleDevices;
        public List<BatteryDevice> AllDetectedDevices;
        public List<string> Diagnostics;
        public DateTime LastScanUtc;

        public BatterySnapshot()
        {
            VisibleDevices = new List<BatteryDevice>();
            AllDetectedDevices = new List<BatteryDevice>();
            Diagnostics = new List<string>();
            LastScanUtc = DateTime.MinValue;
        }
    }

    public sealed class LowBatteryAlertEventArgs : EventArgs
    {
        public BatteryDevice Device;
    }

    public sealed class BatteryManager : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        private readonly BatteryConfig _config;
        private readonly List<IBatteryProvider> _providers;
        private readonly object _dataLock = new object();
        private readonly object _configLock = new object();
        private readonly AutoResetEvent _wakeEvent = new AutoResetEvent(false);
        private readonly HashSet<string> _alertedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private List<BatteryDevice> _visibleDevices = new List<BatteryDevice>();
        private List<BatteryDevice> _allDevices = new List<BatteryDevice>();
        private List<string> _diagnostics = new List<string>();
        private DateTime _lastScanUtc = DateTime.MinValue;

        private Thread _worker;
        private volatile bool _stopRequested;
        private volatile bool _forceRefresh;
        private volatile bool _anySleeping;
        private uint _lastInputTime;
        private long _lastInputRefreshTick;
        private bool _disposed;

        public event EventHandler SnapshotUpdated;
        public event EventHandler<LowBatteryAlertEventArgs> LowBatteryAlertTriggered;

        public BatteryManager(BatteryConfig config)
        {
            _config = config;
            _providers = new List<IBatteryProvider>();
            _providers.Add(new MchoseBatteryProvider());
            _providers.Add(new BluetoothBatteryProvider());
            _providers.Add(new GamepadBatteryProvider());
            _providers.Add(new LogitechHidppProvider());
            _providers.Add(new StandardHidBatteryProvider());
        }

        public void Start()
        {
            if (_worker != null) return;
            _lastInputTime = QueryLastInputTick();
            _forceRefresh = true;
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Priority = ThreadPriority.BelowNormal;
            _worker.Name = "BatteryHubScanner";
            _worker.Start();
        }

        public void RequestRefresh()
        {
            _forceRefresh = true;
            _wakeEvent.Set();
        }

        public void ReapplyOverridesAndNotify()
        {
            lock (_dataLock)
            {
                ApplyOverridesAndThresholds(_allDevices, _visibleDevices);
            }
            RaiseSnapshotUpdated();
        }

        public BatterySnapshot GetSnapshot()
        {
            BatterySnapshot snap = new BatterySnapshot();
            lock (_dataLock)
            {
                for (int i = 0; i < _visibleDevices.Count; i++)
                {
                    snap.VisibleDevices.Add(_visibleDevices[i].Clone());
                }
                for (int i = 0; i < _allDevices.Count; i++)
                {
                    snap.AllDetectedDevices.Add(_allDevices[i].Clone());
                }
                for (int i = 0; i < _diagnostics.Count; i++)
                {
                    snap.Diagnostics.Add(_diagnostics[i]);
                }
                snap.LastScanUtc = _lastScanUtc;
            }
            return snap;
        }

        public BatterySnapshot RunSingleScanSync()
        {
            ExecuteScan(false);
            return GetSnapshot();
        }

        private void WorkerLoop()
        {
            long lastFullScanTick = 0;

            while (!_stopRequested)
            {
                int intervalMs;
                lock (_configLock)
                {
                    intervalMs = Math.Max(10, _config.PollIntervalSec) * 1000;
                }

                long now = Environment.TickCount;
                long sinceLast = unchecked((uint)((int)now - (int)lastFullScanTick));
                bool due = _forceRefresh || lastFullScanTick == 0 || sinceLast >= intervalMs;

                if (!due && _anySleeping)
                {
                    uint curInput = QueryLastInputTick();
                    if (curInput != _lastInputTime)
                    {
                        _lastInputTime = curInput;
                        long sinceWake = unchecked((uint)((int)now - (int)_lastInputRefreshTick));
                        if (_lastInputRefreshTick == 0 || sinceWake >= 3500)
                        {
                            _lastInputRefreshTick = now;
                            due = true;
                        }
                    }
                }

                if (due)
                {
                    _forceRefresh = false;
                    lastFullScanTick = Environment.TickCount;
                    ExecuteScan(true);
                }

                int waitMs = _anySleeping ? 2000 : Math.Min(5000, intervalMs);
                _wakeEvent.WaitOne(waitMs);
            }
        }

        private void ExecuteScan(bool raiseAlerts)
        {
            List<BatteryDevice> raw = new List<BatteryDevice>();
            List<string> diag = new List<string>();
            diag.Add("扫描时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            List<HidDeviceInfo> hids = new List<HidDeviceInfo>();
            try
            {
                hids = HidHelper.EnumerateHidDevices();
                diag.Add("已枚举 HID 接口数: " + hids.Count.ToString());
            }
            catch (Exception ex)
            {
                diag.Add("HID 枚举失败: " + ex.Message);
            }

            for (int i = 0; i < _providers.Count; i++)
            {
                try
                {
                    _providers[i].Collect(hids, raw, diag);
                }
                catch (Exception ex)
                {
                    diag.Add(string.Format("[{0}] 扫描异常: {1}", _providers[i].Name, ex.Message));
                }
            }

            bool cacheChanged = MergeWithCache(raw);
            List<BatteryDevice> visible = new List<BatteryDevice>();
            ApplyOverridesAndThresholds(raw, visible);

            bool anySleep = false;
            for (int i = 0; i < raw.Count; i++)
            {
                if (raw[i].State == BatteryState.Sleeping)
                {
                    anySleep = true;
                    break;
                }
            }
            _anySleeping = anySleep;

            lock (_dataLock)
            {
                _allDevices = raw;
                _visibleDevices = visible;
                _diagnostics = diag;
                _lastScanUtc = DateTime.UtcNow;
            }

            if (cacheChanged)
            {
                lock (_configLock)
                {
                    ConfigStore.Save(_config);
                }
            }

            if (raiseAlerts)
            {
                CheckLowBatteryAlerts(visible);
            }

            RaiseSnapshotUpdated();
        }

        private bool MergeWithCache(List<BatteryDevice> devices)
        {
            bool dirty = false;
            lock (_configLock)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    BatteryDevice d = devices[i];
                    CachedDeviceBattery cached = FindCacheLocked(d.Id);

                    if (d.HasBattery && d.Percent >= 0 && d.Percent <= 100)
                    {
                        if (cached == null)
                        {
                            cached = new CachedDeviceBattery();
                            cached.Id = d.Id;
                            _config.BatteryCache.Add(cached);
                            dirty = true;
                        }

                        if (cached.LastPercent != d.Percent ||
                            !string.Equals(cached.RawName, d.RawName, StringComparison.Ordinal))
                        {
                            cached.RawName = d.RawName;
                            cached.Kind = d.Kind.ToString();
                            cached.Connection = d.Connection.ToString();
                            cached.LastPercent = d.Percent;
                            cached.LastSeenUtcIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                            dirty = true;
                        }
                    }
                    else if (d.State == BatteryState.Sleeping && cached != null && cached.LastPercent >= 0 && cached.LastPercent <= 100)
                    {
                        d.Percent = cached.LastPercent;
                        d.IsFromCache = true;
                        DateTime dt;
                        if (DateTime.TryParse(cached.LastSeenUtcIso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
                        {
                            d.LastUpdatedUtc = dt;
                        }
                    }
                }
            }
            return dirty;
        }

        private void ApplyOverridesAndThresholds(List<BatteryDevice> source, List<BatteryDevice> visibleOut)
        {
            visibleOut.Clear();
            lock (_configLock)
            {
                int threshold = _config.LowBatteryThresholdPct;
                bool showSleeping = _config.ShowSleepingDevices;

                for (int i = 0; i < source.Count; i++)
                {
                    BatteryDevice d = source[i];
                    DeviceOverride ov = FindOverrideLocked(d.Id);
                    bool hidden = (ov != null && ov.Hidden);

                    if (ov != null)
                    {
                        d.DisplayName = !string.IsNullOrEmpty(ov.CustomName) ? ov.CustomName : d.RawName;
                        DeviceKind ok = ConfigStore.ParseDeviceKind(ov.CustomKind);
                        if (ok != DeviceKind.Unknown) d.Kind = ok;
                    }
                    else
                    {
                        d.DisplayName = d.RawName;
                    }

                    d.IsLowBattery = (d.Percent >= 0 &&
                                      d.Percent <= threshold &&
                                      d.State != BatteryState.Charging &&
                                      d.State != BatteryState.Full &&
                                      !d.IsFromCache);

                    if (!hidden)
                    {
                        if (d.State == BatteryState.Sleeping && !showSleeping) continue;
                        visibleOut.Add(d);
                    }
                }
            }

            visibleOut.Sort(delegate(BatteryDevice a, BatteryDevice b)
            {
                int scoreA = SortScore(a);
                int scoreB = SortScore(b);
                if (scoreA != scoreB) return scoreA.CompareTo(scoreB);
                int pctA = a.Percent >= 0 ? a.Percent : 999;
                int pctB = b.Percent >= 0 ? b.Percent : 999;
                if (pctA != pctB) return pctA.CompareTo(pctB);
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static int SortScore(BatteryDevice d)
        {
            if (d.State == BatteryState.Sleeping) return 2;
            if (!d.HasBattery && d.Percent < 0) return 3;
            return 0;
        }

        private void CheckLowBatteryAlerts(List<BatteryDevice> visible)
        {
            bool enabled;
            int threshold;
            lock (_configLock)
            {
                enabled = _config.LowBatteryAlertEnabled;
                threshold = _config.LowBatteryThresholdPct;
            }
            if (!enabled) return;

            for (int i = 0; i < visible.Count; i++)
            {
                BatteryDevice d = visible[i];
                if (!d.HasBattery || d.IsFromCache || d.Percent < 0) continue;

                if (d.State == BatteryState.Charging || d.State == BatteryState.Full || d.Percent >= threshold + 5)
                {
                    _alertedIds.Remove(d.Id);
                    continue;
                }

                if (d.Percent <= threshold && !_alertedIds.Contains(d.Id))
                {
                    _alertedIds.Add(d.Id);
                    EventHandler<LowBatteryAlertEventArgs> handler = LowBatteryAlertTriggered;
                    if (handler != null)
                    {
                        LowBatteryAlertEventArgs args = new LowBatteryAlertEventArgs();
                        args.Device = d.Clone();
                        handler(this, args);
                    }
                }
            }
        }

        private CachedDeviceBattery FindCacheLocked(string id)
        {
            for (int i = 0; i < _config.BatteryCache.Count; i++)
            {
                if (string.Equals(_config.BatteryCache[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return _config.BatteryCache[i];
                }
            }
            return null;
        }

        private DeviceOverride FindOverrideLocked(string id)
        {
            for (int i = 0; i < _config.Overrides.Count; i++)
            {
                if (string.Equals(_config.Overrides[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return _config.Overrides[i];
                }
            }
            return null;
        }

        private void RaiseSnapshotUpdated()
        {
            EventHandler handler = SnapshotUpdated;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private static uint QueryLastInputTick()
        {
            LASTINPUTINFO lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (GetLastInputInfo(ref lii)) return lii.dwTime;
            return 0;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;
            _wakeEvent.Set();
            if (_worker != null && _worker.IsAlive)
            {
                try { _worker.Join(1200); } catch { }
            }
            _wakeEvent.Dispose();
        }
    }
}
