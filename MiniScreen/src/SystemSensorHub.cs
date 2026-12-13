using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace MiniScreen
{
    public sealed unsafe class SystemSensorHub : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIfTable2(out IntPtr Table);

        [DllImport("iphlpapi.dll")]
        private static extern void FreeMibTable(IntPtr Memory);

        // Verified x64 MIB_IF_ROW2 offsets
        private const int MIB_ROW_SIZE = 1352;
        private const int OFF_TYPE = 1128;
        private const int OFF_FLAGS = 1152;
        private const int OFF_OPER = 1156;
        private const int OFF_IN_OCTETS = 1208;
        private const int OFF_OUT_OCTETS = 1280;

        private readonly AmdRyzenSensor _amd;
        private readonly NvidiaNvmlSensor _nvml;
        private readonly AmdAdlGpuSensor _amdGpu;
        private readonly GenericHardwareSensor _generic;
        private readonly RtssFpsSensor _rtss;
        private readonly EtwFpsSensor _etw;
        private readonly PingSensor _ping;
        private readonly PowerModeLiveClient _pmsLive;
        private readonly BatteryLiveClient _batteryLive;
        private readonly object _modeListLock = new object();
        private readonly string _powerConfigPath;

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuTimePrev;

        private ulong _prevNetRx;
        private ulong _prevNetTx;
        private long _prevNetTick;
        private bool _hasNetPrev;

        private DateTime _lastModeFileWriteUtc;
        private ExternalPowerConfig _cachedPowerConfig;
        private long _lastProcessScanTick;
        private bool _cachedWatchedGameRunning;
        private int _fpsEnterStreak;
        private int _fpsExitStreak;
        private bool _fpsGameActive;

        public bool CpuSensorAvailable { get { return _amd.IsAvailable || _generic != null; } }
        public bool GpuSensorAvailable { get { return _nvml.IsAvailable || _amdGpu.IsAvailable || _generic.HasGenericGpuInfo; } }
        public uint EtwTargetPid { get { return _etw.CurrentTargetPid; } }

        public void SetFrameDeltaCallback(Action<uint, double> callback)
        {
            _etw.SetFrameDeltaCallback(callback);
        }

        public SystemSensorHub(string powerModeConfigPath, string pingHost)
            : this(powerModeConfigPath, pingHost, null)
        {
        }

        public SystemSensorHub(string powerModeConfigPath, string pingHost, List<string> extraIgnored)
        {
            _amd = new AmdRyzenSensor();
            _nvml = new NvidiaNvmlSensor();
            _amdGpu = new AmdAdlGpuSensor();
            _generic = new GenericHardwareSensor();
            _rtss = new RtssFpsSensor();
            _etw = new EtwFpsSensor();
            if (extraIgnored != null)
            {
                _etw.UpdateExtraIgnoredProcesses(extraIgnored);
            }
            _ping = new PingSensor(pingHost);
            _pmsLive = new PowerModeLiveClient();
            _batteryLive = new BatteryLiveClient();
            _powerConfigPath = ResolvePowerConfigPath(powerModeConfigPath);
        }

        public void UpdatePingHost(string host)
        {
            _ping.UpdateHost(host);
        }

        public void UpdateExtraIgnoredProcesses(List<string> extra)
        {
            _etw.UpdateExtraIgnoredProcesses(extra);
        }

        public List<PowerModeChoice> GetPowerModeChoices()
        {
            List<PowerModeChoice> result = new List<PowerModeChoice>();
            lock (_modeListLock)
            {
                if (_cachedPowerConfig != null && _cachedPowerConfig.Modes != null)
                {
                    for (int i = 0; i < _cachedPowerConfig.Modes.Count; i++)
                    {
                        ExternalPowerMode m = _cachedPowerConfig.Modes[i];
                        if (m == null) continue;
                        string iconKey = m.IconKey;
                        if (string.IsNullOrEmpty(iconKey))
                        {
                            if (string.Equals(m.Id, "home", StringComparison.OrdinalIgnoreCase)) iconKey = "home";
                            else if (string.Equals(m.Id, "office", StringComparison.OrdinalIgnoreCase)) iconKey = "office";
                            else if (string.Equals(m.Id, "always-on", StringComparison.OrdinalIgnoreCase)) iconKey = "sun";
                            else if (string.Equals(m.Id, "gaming", StringComparison.OrdinalIgnoreCase) || m.GameBoost) iconKey = "gamepad";
                            else iconKey = "spark";
                        }
                        result.Add(new PowerModeChoice
                        {
                            Id = m.Id ?? "",
                            Name = string.IsNullOrEmpty(m.Name) ? (m.Id ?? "模式") : m.Name,
                            ColorHex = string.IsNullOrEmpty(m.ColorHex) ? "#30D158" : m.ColorHex,
                            IconKey = iconKey,
                            GameBoost = m.GameBoost
                        });
                    }
                }
            }
            return result;
        }

        private static string ResolvePowerConfigPath(string configured)
        {
            if (string.IsNullOrEmpty(configured)) return Path.GetFullPath(Path.Combine(ConfigStore.BaseDir, @"..\PowerModeSwitcher\modes.json"));
            if (Path.IsPathRooted(configured)) return configured;
            return Path.GetFullPath(Path.Combine(ConfigStore.BaseDir, configured));
        }

        private static ulong ToUInt64(FILETIME ft)
        {
            return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
        }

        public void Sample(HardwareSnapshot snap)
        {
            snap.Timestamp = DateTime.Now;

            snap.CpuSensorNotice = _amd.StatusMessage ?? "";
            SampleCpuLoad(snap);
            if (_amd.IsAvailable)
            {
                float temp = snap.CpuTempC;
                float power = snap.CpuPowerW;
                float clock = snap.CpuClockGHz;
                if (_amd.Sample(ref temp, ref power, ref clock))
                {
                    snap.CpuAvailable = true;
                    snap.CpuName = _amd.CpuName;
                    snap.CpuTempC = temp;
                    snap.CpuPowerW = power;
                    snap.CpuClockGHz = clock;
                }
            }
            else
            {
                _generic.SampleCpuFallback(snap);
            }

            if (!_nvml.Sample(snap))
            {
                if (!_amdGpu.Sample(snap))
                {
                    _generic.SampleGpuFallback(snap);
                }
            }
            SampleMemory(snap);
            SampleNetwork(snap);
            _ping.Sample(snap);
            snap.RtssRunning = false;
            snap.HasFps = false;
            snap.Fps = 0f;
            snap.FrameTimeMs = 0f;
            snap.Fps1PctLow = 0f;
            snap.MaxFrameTimeMs = 0f;
            snap.FpsAppName = "";

            // Prefer zero-injection ETW DXGI FPS; fall back to RTSS only if ETW yields no active game FPS
            _etw.Sample(snap);
            if (!snap.HasFps)
            {
                _rtss.Sample(snap);
            }
            snap.EtwActive = _etw.IsRunning;
            snap.EtwErrorCode = _etw.LastStartError;

            if (snap.HasFps && snap.Fps >= 15.0f)
            {
                _fpsExitStreak = 0;
                _fpsEnterStreak++;
                if (_fpsEnterStreak >= 2) _fpsGameActive = true;
            }
            else
            {
                _fpsEnterStreak = 0;
                if (_fpsGameActive)
                {
                    _fpsExitStreak++;
                    if (_fpsExitStreak >= 3) _fpsGameActive = false;
                }
            }

            SamplePowerModeLinkage(snap);
            _pmsLive.Sample(snap);
            _batteryLive.Sample(snap);
        }

        private void SampleCpuLoad(HardwareSnapshot snap)
        {
            FILETIME idleFt, kernelFt, userFt;
            if (!GetSystemTimes(out idleFt, out kernelFt, out userFt)) return;

            ulong idle = ToUInt64(idleFt);
            ulong kernel = ToUInt64(kernelFt);
            ulong user = ToUInt64(userFt);

            if (_hasCpuTimePrev)
            {
                ulong dIdle = idle - _prevIdle;
                ulong dKernel = kernel - _prevKernel;
                ulong dUser = user - _prevUser;
                ulong total = dKernel + dUser;
                if (total > 0)
                {
                    double busy = (double)(total - dIdle) * 100.0 / total;
                    if (busy < 0.0) busy = 0.0;
                    if (busy > 100.0) busy = 100.0;
                    snap.CpuLoadPct = (float)busy;
                }
            }

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuTimePrev = true;
        }

        private void SampleMemory(HardwareSnapshot snap)
        {
            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0) return;

            double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
            snap.RamTotalGB = (float)totalGb;
            snap.RamUsedGB = (float)usedGb;
            snap.RamPct = (float)(usedGb * 100.0 / totalGb);
        }

        private void SampleNetwork(HardwareSnapshot snap)
        {
            IntPtr tbl;
            if (GetIfTable2(out tbl) != 0 || tbl == IntPtr.Zero) return;

            ulong rxSum = 0;
            ulong txSum = 0;
            try
            {
                uint num = *(uint*)tbl.ToPointer();
                byte* rows = (byte*)tbl.ToPointer() + 8;
                for (int i = 0; i < (int)num; i++)
                {
                    byte* r = rows + i * MIB_ROW_SIZE;
                    byte flags = *(r + OFF_FLAGS);
                    uint ifType = *(uint*)(r + OFF_TYPE);
                    uint oper = *(uint*)(r + OFF_OPER);
                    // HardwareInterface (bit 0) & not loopback (24) & IfOperStatusUp (1)
                    if ((flags & 1) != 0 && ifType != 24 && oper == 1)
                    {
                        rxSum += *(ulong*)(r + OFF_IN_OCTETS);
                        txSum += *(ulong*)(r + OFF_OUT_OCTETS);
                    }
                }
            }
            finally
            {
                FreeMibTable(tbl);
            }

            long nowTick = Environment.TickCount;
            if (_hasNetPrev)
            {
                uint elapsedMs = unchecked((uint)((int)nowTick - (int)_prevNetTick));
                if (elapsedMs >= 200)
                {
                    double sec = elapsedMs / 1000.0;
                    double dRx = rxSum >= _prevNetRx ? (rxSum - _prevNetRx) / sec : 0.0;
                    double dTx = txSum >= _prevNetTx ? (txSum - _prevNetTx) / sec : 0.0;
                    snap.NetDownBytesPerSec = dRx;
                    snap.NetUpBytesPerSec = dTx;
                    _prevNetRx = rxSum;
                    _prevNetTx = txSum;
                    _prevNetTick = nowTick;
                }
            }
            else
            {
                _prevNetRx = rxSum;
                _prevNetTx = txSum;
                _prevNetTick = nowTick;
                _hasNetPrev = true;
            }
        }

        private void SamplePowerModeLinkage(HardwareSnapshot snap)
        {
            try
            {
                if (!File.Exists(_powerConfigPath))
                {
                    snap.ActivePowerModeId = "";
                    snap.ActivePowerModeName = "独立模式";
                    snap.ActivePowerModeColorHex = "#0A84FF";
                    snap.IsGameModeActive = snap.HasFps;
                    return;
                }

                DateTime mtime = File.GetLastWriteTimeUtc(_powerConfigPath);
                if (_cachedPowerConfig == null || mtime != _lastModeFileWriteUtc)
                {
                    byte[] bytes = File.ReadAllBytes(_powerConfigPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(ExternalPowerConfig));
                        ExternalPowerConfig parsed = ser.ReadObject(ms) as ExternalPowerConfig;
                        if (parsed != null)
                        {
                            lock (_modeListLock)
                            {
                                _cachedPowerConfig = parsed;
                            }
                            _lastModeFileWriteUtc = mtime;
                        }
                    }
                }

                if (_cachedPowerConfig != null && _cachedPowerConfig.Modes != null)
                {
                    ExternalPowerMode active = null;
                    for (int i = 0; i < _cachedPowerConfig.Modes.Count; i++)
                    {
                        if (_cachedPowerConfig.Modes[i].Id == _cachedPowerConfig.LastAppliedModeId)
                        {
                            active = _cachedPowerConfig.Modes[i];
                            break;
                        }
                    }

                    if (active != null)
                    {
                        snap.ActivePowerModeId = active.Id ?? "";
                        snap.ActivePowerModeName = string.IsNullOrEmpty(active.Name) ? "默认" : active.Name;
                        snap.ActivePowerModeColorHex = string.IsNullOrEmpty(active.ColorHex) ? "#30D158" : active.ColorHex;
                        snap.IsGameModeActive = active.GameBoost || string.Equals(active.Id, "gaming", StringComparison.OrdinalIgnoreCase) || _fpsGameActive;
                    }
                    else
                    {
                        // Fallback: check watched processes every 4s if modes.json wasn't switched yet
                        long now = Environment.TickCount;
                        if (!_fpsGameActive &&
                            _cachedPowerConfig.AutoGameSwitchEnabled &&
                            _cachedPowerConfig.WatchedGameProcesses != null &&
                            _cachedPowerConfig.WatchedGameProcesses.Count > 0 &&
                            unchecked((uint)((int)now - (int)_lastProcessScanTick)) > 4000)
                        {
                            _lastProcessScanTick = now;
                            _cachedWatchedGameRunning = IsAnyWatchedProcessRunning(_cachedPowerConfig);
                        }
                        snap.IsGameModeActive = _cachedWatchedGameRunning || _fpsGameActive;
                    }
                }
            }
            catch { }
        }

        private static bool IsAnyWatchedProcessRunning(ExternalPowerConfig cfg)
        {
            Process[] procs = Process.GetProcesses();
            try
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    string pname = procs[i].ProcessName;
                    for (int j = 0; j < cfg.WatchedGameProcesses.Count; j++)
                    {
                        string w = cfg.WatchedGameProcesses[j];
                        if (string.IsNullOrEmpty(w)) continue;
                        if (w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) w = w.Substring(0, w.Length - 4);
                        if (string.Equals(pname, w, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { }
            finally
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }
            return false;
        }

        public void Dispose()
        {
            _amd.Dispose();
            _nvml.Dispose();
            _amdGpu.Dispose();
            _generic.Dispose();
            _rtss.Dispose();
            _etw.Dispose();
            _ping.Dispose();
            _pmsLive.Dispose();
            _batteryLive.Dispose();
        }
    }
}
