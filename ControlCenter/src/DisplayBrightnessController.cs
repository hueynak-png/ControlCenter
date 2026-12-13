using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using LittleTools.Shared;

namespace ControlCenter
{
    public sealed class DisplayBrightnessItem
    {
        public string Id;
        public string Name;
        public bool IsPrimary;
        public bool IsWmiLaptop;
        public bool SupportsControl;
        public int CurrentPct;
        public uint RawMax;

        public DisplayBrightnessItem Clone()
        {
            return new DisplayBrightnessItem
            {
                Id = this.Id,
                Name = this.Name,
                IsPrimary = this.IsPrimary,
                IsWmiLaptop = this.IsWmiLaptop,
                SupportsControl = this.SupportsControl,
                CurrentPct = this.CurrentPct,
                RawMax = this.RawMax
            };
        }
    }

    public sealed class DisplayBrightnessController : IDisposable
    {
        private const byte VcpLuminance = 0x10;
        private const uint MONITORINFOF_PRIMARY = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out int pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        private readonly object _stateLock = new object();
        private readonly object _queueLock = new object();
        private readonly AutoResetEvent _wakeWorker = new AutoResetEvent(false);
        private readonly Thread _worker;

        private List<DisplayBrightnessItem> _monitors = new List<DisplayBrightnessItem>();
        private readonly Dictionary<string, int> _pendingWrites = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private bool _pendingRefresh = true;
        private volatile bool _stopRequested;
        private bool _disposed;
        private long _lastWriteTick;

        public event EventHandler MonitorsUpdated;

        public DisplayBrightnessController()
        {
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Name = "DisplayBrightnessWorker";
            _worker.Start();
        }

        public List<DisplayBrightnessItem> GetMonitorsSnapshot()
        {
            lock (_stateLock)
            {
                List<DisplayBrightnessItem> copy = new List<DisplayBrightnessItem>(_monitors.Count);
                for (int i = 0; i < _monitors.Count; i++)
                {
                    copy.Add(_monitors[i].Clone());
                }
                return copy;
            }
        }

        public bool HasControllableMonitor()
        {
            lock (_stateLock)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (_monitors[i].SupportsControl) return true;
                }
                return false;
            }
        }

        public int GetPrimaryBrightnessPct()
        {
            lock (_stateLock)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (_monitors[i].SupportsControl && _monitors[i].IsPrimary)
                    {
                        return _monitors[i].CurrentPct;
                    }
                }
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (_monitors[i].SupportsControl)
                    {
                        return _monitors[i].CurrentPct;
                    }
                }
                return -1;
            }
        }

        public void RequestRefreshAsync()
        {
            if (_disposed) return;
            lock (_queueLock)
            {
                _pendingRefresh = true;
            }
            _wakeWorker.Set();
        }

        public void SetAllBrightnessAsync(int pct)
        {
            int clamped = Math.Max(0, Math.Min(100, pct));
            lock (_stateLock)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (_monitors[i].SupportsControl)
                    {
                        _monitors[i].CurrentPct = clamped;
                    }
                }
            }
            lock (_queueLock)
            {
                _pendingWrites["*"] = clamped;
            }
            _wakeWorker.Set();
        }

        public void SetMonitorBrightnessAsync(string monitorId, int pct)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            int clamped = Math.Max(0, Math.Min(100, pct));
            lock (_stateLock)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (string.Equals(_monitors[i].Id, monitorId, StringComparison.OrdinalIgnoreCase))
                    {
                        _monitors[i].CurrentPct = clamped;
                        break;
                    }
                }
            }
            lock (_queueLock)
            {
                _pendingWrites[monitorId] = clamped;
            }
            _wakeWorker.Set();
        }

        private void WorkerLoop()
        {
            while (!_stopRequested)
            {
                bool doRefresh = false;
                List<KeyValuePair<string, int>> writes = null;

                lock (_queueLock)
                {
                    if (_pendingRefresh)
                    {
                        doRefresh = true;
                        _pendingRefresh = false;
                    }
                    if (_pendingWrites.Count > 0)
                    {
                        writes = new List<KeyValuePair<string, int>>(_pendingWrites);
                        _pendingWrites.Clear();
                    }
                }

                if (writes != null && writes.Count > 0)
                {
                    // Coalesce rapid drags to ~60ms minimum spacing on I2C bus
                    long now = Environment.TickCount;
                    long elapsed = unchecked((uint)((int)now - (int)_lastWriteTick));
                    if (_lastWriteTick != 0 && elapsed < 60)
                    {
                        Thread.Sleep((int)(60 - elapsed));
                        // Re-drain newer values that arrived during brief sleep
                        lock (_queueLock)
                        {
                            if (_pendingWrites.Count > 0)
                            {
                                foreach (KeyValuePair<string, int> kv in _pendingWrites)
                                {
                                    bool replaced = false;
                                    for (int i = 0; i < writes.Count; i++)
                                    {
                                        if (string.Equals(writes[i].Key, kv.Key, StringComparison.OrdinalIgnoreCase))
                                        {
                                            writes[i] = kv;
                                            replaced = true;
                                            break;
                                        }
                                    }
                                    if (!replaced) writes.Add(kv);
                                }
                                _pendingWrites.Clear();
                            }
                        }
                    }

                    ApplyWritesSync(writes);
                    _lastWriteTick = Environment.TickCount;
                }

                if (doRefresh)
                {
                    List<DisplayBrightnessItem> scanned = ScanMonitorsSync();
                    lock (_stateLock)
                    {
                        _monitors = scanned;
                    }
                    RaiseUpdated();
                }

                bool hasMore;
                lock (_queueLock)
                {
                    hasMore = _pendingRefresh || _pendingWrites.Count > 0;
                }
                if (!hasMore)
                {
                    _wakeWorker.WaitOne(1500);
                }
            }
        }

        private void RaiseUpdated()
        {
            EventHandler h = MonitorsUpdated;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }

        private List<DisplayBrightnessItem> ScanMonitorsSync()
        {
            List<DisplayBrightnessItem> result = new List<DisplayBrightnessItem>();
            bool anyDdc = false;

            DdcCiBus.RunExclusive(delegate()
            {
                try
                {
                    int displayIdx = 0;
                    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d)
                    {
                        MONITORINFOEX mi = new MONITORINFOEX();
                        mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                        bool hasInfo = GetMonitorInfoW(hMon, ref mi);
                        bool isPrimary = hasInfo && ((mi.dwFlags & MONITORINFOF_PRIMARY) != 0);
                        string gdiDevice = hasInfo ? (mi.szDevice ?? "") : ("DISPLAY" + displayIdx.ToString());
                        string friendlyFromDevice = ResolveMonitorFriendlyName(gdiDevice);

                        uint count = 0;
                        if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) && count > 0)
                        {
                            PHYSICAL_MONITOR[] pms = new PHYSICAL_MONITOR[count];
                            if (GetPhysicalMonitorsFromHMONITOR(hMon, count, pms))
                            {
                                try
                                {
                                    for (int i = 0; i < pms.Length; i++)
                                    {
                                        string physDesc = (pms[i].szPhysicalMonitorDescription ?? "").Trim();
                                        string id = gdiDevice + "#" + i.ToString();
                                        string name = ChooseDisplayName(friendlyFromDevice, physDesc, displayIdx + 1, isPrimary);

                                        DisplayBrightnessItem item = new DisplayBrightnessItem();
                                        item.Id = id;
                                        item.Name = name;
                                        item.IsPrimary = isPrimary;
                                        item.IsWmiLaptop = false;

                                        int vct;
                                        uint cur, max;
                                        if (GetVCPFeatureAndVCPFeatureReply(pms[i].hPhysicalMonitor, VcpLuminance, out vct, out cur, out max) && max > 0)
                                        {
                                            item.SupportsControl = true;
                                            item.RawMax = max;
                                            item.CurrentPct = Math.Max(0, Math.Min(100, (int)Math.Round(cur * 100.0 / max)));
                                            anyDdc = true;
                                        }
                                        else
                                        {
                                            item.SupportsControl = false;
                                            item.RawMax = 100;
                                            item.CurrentPct = -1;
                                        }

                                        result.Add(item);
                                    }
                                }
                                finally
                                {
                                    DestroyPhysicalMonitors(count, pms);
                                }
                            }
                        }

                        displayIdx++;
                        return true;
                    }, IntPtr.Zero);
                }
                catch { }
            }, 2500);

            if (!anyDdc)
            {
                int wmiPct;
                if (TryReadWmiBrightness(out wmiPct))
                {
                    result.Clear();
                    result.Add(new DisplayBrightnessItem
                    {
                        Id = "WMI_BUILTIN",
                        Name = "内置显示器",
                        IsPrimary = true,
                        IsWmiLaptop = true,
                        SupportsControl = true,
                        CurrentPct = wmiPct,
                        RawMax = 100
                    });
                }
            }

            result.Sort(delegate(DisplayBrightnessItem a, DisplayBrightnessItem b)
            {
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });

            return result;
        }

        private void ApplyWritesSync(List<KeyValuePair<string, int>> writes)
        {
            List<DisplayBrightnessItem> snapshot = GetMonitorsSnapshot();
            bool hasWmi = false;
            int wmiTarget = -1;
            Dictionary<string, int> ddcTargets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int w = 0; w < writes.Count; w++)
            {
                string key = writes[w].Key;
                int pct = Math.Max(0, Math.Min(100, writes[w].Value));
                if (key == "*")
                {
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        if (!snapshot[i].SupportsControl) continue;
                        if (snapshot[i].IsWmiLaptop)
                        {
                            hasWmi = true;
                            wmiTarget = pct;
                        }
                        else
                        {
                            ddcTargets[snapshot[i].Id] = pct;
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        if (!string.Equals(snapshot[i].Id, key, StringComparison.OrdinalIgnoreCase)) continue;
                        if (snapshot[i].IsWmiLaptop)
                        {
                            hasWmi = true;
                            wmiTarget = pct;
                        }
                        else
                        {
                            ddcTargets[snapshot[i].Id] = pct;
                        }
                        break;
                    }
                }
            }

            if (hasWmi && wmiTarget >= 0)
            {
                TrySetWmiBrightness(wmiTarget);
            }

            if (ddcTargets.Count == 0) return;

            Dictionary<string, uint> maxById = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < snapshot.Count; i++)
            {
                maxById[snapshot[i].Id] = snapshot[i].RawMax > 0 ? snapshot[i].RawMax : 100u;
            }

            DdcCiBus.RunExclusive(delegate()
            {
                try
                {
                    int displayIdx = 0;
                    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d)
                    {
                        MONITORINFOEX mi = new MONITORINFOEX();
                        mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                        bool hasInfo = GetMonitorInfoW(hMon, ref mi);
                        string gdiDevice = hasInfo ? (mi.szDevice ?? "") : ("DISPLAY" + displayIdx.ToString());

                        uint count = 0;
                        if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) && count > 0)
                        {
                            PHYSICAL_MONITOR[] pms = new PHYSICAL_MONITOR[count];
                            if (GetPhysicalMonitorsFromHMONITOR(hMon, count, pms))
                            {
                                try
                                {
                                    for (int i = 0; i < pms.Length; i++)
                                    {
                                        string id = gdiDevice + "#" + i.ToString();
                                        int targetPct;
                                        if (ddcTargets.TryGetValue(id, out targetPct))
                                        {
                                            uint rawMax;
                                            if (!maxById.TryGetValue(id, out rawMax) || rawMax == 0) rawMax = 100;
                                            uint rawVal = (uint)Math.Round(targetPct * rawMax / 100.0);
                                            if (rawVal > rawMax) rawVal = rawMax;
                                            SetVCPFeature(pms[i].hPhysicalMonitor, VcpLuminance, rawVal);
                                        }
                                    }
                                }
                                finally
                                {
                                    DestroyPhysicalMonitors(count, pms);
                                }
                            }
                        }

                        displayIdx++;
                        return true;
                    }, IntPtr.Zero);
                }
                catch { }
            }, 2500);
        }

        private static string ResolveMonitorFriendlyName(string gdiDevice)
        {
            if (string.IsNullOrEmpty(gdiDevice)) return "";
            try
            {
                DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (EnumDisplayDevicesW(gdiDevice, 0, ref dd, 0))
                {
                    string s = (dd.DeviceString ?? "").Trim();
                    if (!string.IsNullOrEmpty(s) &&
                        !s.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase) &&
                        !s.Equals("通用即插即用监视器", StringComparison.OrdinalIgnoreCase))
                    {
                        return s;
                    }
                }
            }
            catch { }
            return "";
        }

        private static string ChooseDisplayName(string friendly, string physDesc, int index, bool isPrimary)
        {
            if (!string.IsNullOrEmpty(friendly)) return friendly;
            if (!string.IsNullOrEmpty(physDesc) &&
                !physDesc.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase) &&
                !physDesc.Equals("通用即插即用监视器", StringComparison.OrdinalIgnoreCase))
            {
                return physDesc;
            }
            return isPrimary ? "主显示器" : ("显示器 " + index.ToString());
        }

        private static bool TryReadWmiBrightness(out int pct)
        {
            pct = -1;
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\WMI");
                ObjectQuery query = new ObjectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness");
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
                        {
                            object v = obj["CurrentBrightness"];
                            if (v != null)
                            {
                                pct = Math.Max(0, Math.Min(100, Convert.ToInt32(v)));
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TrySetWmiBrightness(int pct)
        {
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\WMI");
                ObjectQuery query = new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods");
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
                        {
                            obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)pct });
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;
            _wakeWorker.Set();
            if (_worker != null && _worker.IsAlive)
            {
                _worker.Join(800);
            }
            _wakeWorker.Dispose();
        }
    }
}
