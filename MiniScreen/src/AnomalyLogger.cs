using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LittleTools.Shared;

namespace MiniScreen
{
    public sealed unsafe class AnomalyLogger : IDisposable
    {
        private const int WindowSize = 20;
        private const int MaxQueueSize = 32;
        private const long MaxLogBytes = 512L * 1024L;
        private const int AnomalyRetentionDays = 7;
        private const int MaxAnomalyEntries = 200;
        private const uint PingCooldownMs = 8000u;
        private const uint FpsCooldownMs = 10000u;
        private const uint GatewayCacheMs = 15000u;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern IntPtr IcmpCreateFile();

        [DllImport("iphlpapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IcmpCloseHandle(IntPtr IcmpHandle);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint IcmpSendEcho(
            IntPtr IcmpHandle,
            uint DestinationAddress,
            byte[] RequestData,
            ushort RequestSize,
            IntPtr RequestOptions,
            IntPtr ReplyBuffer,
            uint ReplySize,
            uint Timeout);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly string _logDir;
        private readonly string _logFilePath;
        private readonly string _prevLogFilePath;
        private readonly Func<string> _fgProvider;

        private readonly Queue<Action> _queue = new Queue<Action>();
        private readonly object _queueLock = new object();
        private readonly object _fileLock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _workerThread;
        private volatile bool _stopRequested;

        private readonly byte[] _probeReqData = new byte[16];
        private IntPtr _icmpHandle;
        private IntPtr _replyBuf;

        // Ping rolling state
        private readonly int[] _pingWindow = new int[WindowSize];
        private int _pingHead;
        private int _pingWindowCount;
        private int _pingSamplesCount;
        private int _lastPingSeq;
        private string _lastPingHost = "";
        private bool _everHadValidPing;
        private bool _hasLastPingLogTick;
        private int _lastPingLogTick;

        // FPS rolling state
        private readonly float[] _fpsWindow = new float[WindowSize];
        private int _fpsHead;
        private int _fpsWindowCount;
        private int _fpsInactiveStreak;
        private string _fpsTrackedApp = "";
        private bool _hasLastFpsLogTick;
        private int _lastFpsLogTick;

        // Cached foreground process name lookup
        private uint _cachedFgPid;
        private string _cachedFgName = "";
        private readonly StringBuilder _exePathSb = new StringBuilder(512);

        // Cached active physical IPv4 gateway & TUN state
        private string _cachedGwIp = "";
        private uint _cachedGwAddr;
        private bool _cachedTunUp;
        private bool _hasCachedGw;
        private int _lastGwResolveTick;
        private readonly uint _wanProbeAddr;

        private int _sessionEventCount;

        public string LogDir
        {
            get { return _logDir; }
        }

        public string LogFilePath
        {
            get { return _logFilePath; }
        }

        public int SessionEventCount
        {
            get { return Thread.VolatileRead(ref _sessionEventCount); }
        }

        public AnomalyLogger()
            : this(null, null)
        {
        }

        public AnomalyLogger(string customLogDir, Func<string> fgProcessNameProvider)
        {
            _logDir = string.IsNullOrEmpty(customLogDir)
                ? Path.Combine(ConfigStore.BaseDir, "logs")
                : customLogDir;
            _logFilePath = Path.Combine(_logDir, "anomaly.log");
            _prevLogFilePath = Path.Combine(_logDir, "anomaly.prev.log");
            _fgProvider = fgProcessNameProvider;

            _wanProbeAddr = IpToUInt32(IPAddress.Parse("223.5.5.5"));
            _icmpHandle = IcmpCreateFile();
            _replyBuf = Marshal.AllocHGlobal(128);

            PruneOldEntriesSync();

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Priority = ThreadPriority.BelowNormal;
            _workerThread.Name = "MiniScreenAnomalyLog";
            _workerThread.Start();
        }

        public void Observe(HardwareSnapshot snap, ScreenConfig cfg, bool isIdle)
        {
            if (_stopRequested || snap == null || cfg == null || !cfg.AnomalyLogEnabled)
            {
                return;
            }

            ObservePing(snap, cfg);
            if (!isIdle)
            {
                ObserveFps(snap, cfg);
            }
        }

        private void ObservePing(HardwareSnapshot snap, ScreenConfig cfg)
        {
            if (snap.PingSeq <= 0 || snap.PingSeq == _lastPingSeq)
            {
                return;
            }
            _lastPingSeq = snap.PingSeq;

            string curHost = snap.PingHost ?? "";
            if (!string.IsNullOrEmpty(_lastPingHost) && !string.Equals(_lastPingHost, curHost, StringComparison.OrdinalIgnoreCase))
            {
                _pingWindowCount = 0;
                _pingHead = 0;
                _pingSamplesCount = 0;
                _everHadValidPing = false;
            }
            _lastPingHost = curHost;

            int baselinePing = ComputeIntMedian(_pingWindow, _pingWindowCount);
            bool isLoss = _everHadValidPing && snap.PingConsecutiveFailures >= 2;
            bool isSpike = snap.HasPing
                && _pingSamplesCount >= 3
                && snap.PingMs >= Math.Max(cfg.PingSpikeThresholdMs, baselinePing + cfg.PingSpikeDeltaMs);

            if (isLoss || isSpike)
            {
                int nowTick = Environment.TickCount;
                if (!_hasLastPingLogTick || ElapsedMs(nowTick, _lastPingLogTick) >= PingCooldownMs)
                {
                    _hasLastPingLogTick = true;
                    _lastPingLogTick = nowTick;

                    DateTime ts = snap.Timestamp == DateTime.MinValue ? DateTime.Now : snap.Timestamp;
                    string host = string.IsNullOrEmpty(snap.PingHost) ? "119.29.29.29" : snap.PingHost;
                    int rtt = snap.PingMs;
                    uint status = snap.PingStatus;
                    double upBps = snap.NetUpBytesPerSec;
                    double downBps = snap.NetDownBytesPerSec;
                    string appName = (snap.HasFps && !string.IsNullOrEmpty(snap.FpsAppName)) ? snap.FpsAppName : "-";
                    bool hasFps = snap.HasFps;
                    float fps = snap.Fps;
                    float cpuLoad = snap.CpuLoadPct;
                    string modeName = string.IsNullOrEmpty(snap.ActivePowerModeName) ? "-" : snap.ActivePowerModeName;
                    int spikeFloor = cfg.PingSpikeThresholdMs;
                    int spikeDelta = cfg.PingSpikeDeltaMs;

                    EnqueueJob(delegate()
                    {
                        WritePingAnomaly(
                            ts, isLoss, host, rtt, baselinePing, status,
                            upBps, downBps, appName, hasFps, fps, cpuLoad, modeName,
                            spikeFloor, spikeDelta);
                    });
                }
            }

            if (snap.HasPing && snap.PingMs >= 0)
            {
                _everHadValidPing = true;
                _pingSamplesCount++;
                _pingWindow[_pingHead] = snap.PingMs;
                _pingHead = (_pingHead + 1) % WindowSize;
                if (_pingWindowCount < WindowSize) _pingWindowCount++;
            }
        }

        private void ObserveFps(HardwareSnapshot snap, ScreenConfig cfg)
        {
            if (!snap.HasFps || snap.Fps < 1.0f || string.IsNullOrEmpty(snap.FpsAppName))
            {
                MarkFpsInactive();
                return;
            }

            string fgApp = GetForegroundAppName();
            if (string.IsNullOrEmpty(fgApp) || !string.Equals(fgApp, snap.FpsAppName, StringComparison.OrdinalIgnoreCase))
            {
                MarkFpsInactive();
                return;
            }

            _fpsInactiveStreak = 0;

            if (!string.Equals(_fpsTrackedApp, snap.FpsAppName, StringComparison.OrdinalIgnoreCase))
            {
                _fpsTrackedApp = snap.FpsAppName;
                _fpsHead = 0;
                _fpsWindowCount = 0;
            }

            float baselineFps = ComputeFloatMedian(_fpsWindow, _fpsWindowCount);

            bool avgFpsDrop = snap.Fps < cfg.FpsDropMaxTriggerFps
                && snap.Fps < baselineFps * cfg.FpsDropRatio
                && (baselineFps - snap.Fps) >= cfg.FpsDropMinDelta;
            bool severeStutter = snap.Fps1PctLow > 0.0f
                && snap.MaxFrameTimeMs >= 33.0f
                && snap.Fps1PctLow < Math.Min(60.0f, baselineFps * 0.35f);

            if (_fpsWindowCount >= 10
                && baselineFps >= cfg.FpsDropMinBaseline
                && (avgFpsDrop || severeStutter))
            {
                int nowTick = Environment.TickCount;
                if (!_hasLastFpsLogTick || ElapsedMs(nowTick, _lastFpsLogTick) >= FpsCooldownMs)
                {
                    _hasLastFpsLogTick = true;
                    _lastFpsLogTick = nowTick;

                    DateTime ts = snap.Timestamp == DateTime.MinValue ? DateTime.Now : snap.Timestamp;
                    string app = snap.FpsAppName;
                    float fps = snap.Fps;
                    float ftMs = snap.FrameTimeMs;
                    float fps1PctLow = snap.Fps1PctLow;
                    float maxFtMs = snap.MaxFrameTimeMs;
                    string fpsSrc = snap.RtssRunning ? "RTSS" : (snap.EtwActive ? "ETW" : "-");
                    float cpuLoad = snap.CpuLoadPct;
                    float cpuTemp = snap.CpuTempC;
                    float cpuClock = snap.CpuClockGHz;
                    float cpuPower = snap.CpuPowerW;
                    bool cpuAvail = snap.CpuAvailable;
                    bool gpuAvail = snap.GpuAvailable;
                    float gpuLoad = snap.GpuLoadPct;
                    float gpuTemp = snap.GpuTempC;
                    float gpuClock = snap.GpuClockMHz;
                    float gpuPower = snap.GpuPowerW;
                    float vramUsed = snap.GpuVramUsedGB;
                    float vramTotal = snap.GpuVramTotalGB;
                    float ramUsed = snap.RamUsedGB;
                    float ramTotal = snap.RamTotalGB;
                    float ramPct = snap.RamPct;
                    bool hasPing = snap.HasPing;
                    int pingMs = snap.PingMs;
                    double upBps = snap.NetUpBytesPerSec;
                    double downBps = snap.NetDownBytesPerSec;
                    string modeName = string.IsNullOrEmpty(snap.ActivePowerModeName) ? "-" : snap.ActivePowerModeName;

                    EnqueueJob(delegate()
                    {
                        WriteFpsAnomaly(
                            ts, app, fps, baselineFps, ftMs, fps1PctLow, maxFtMs, fpsSrc,
                            cpuAvail, cpuLoad, cpuTemp, cpuClock, cpuPower,
                            gpuAvail, gpuLoad, gpuTemp, gpuClock, gpuPower, vramUsed, vramTotal,
                            ramUsed, ramTotal, ramPct,
                            hasPing, pingMs, upBps, downBps, modeName);
                    });
                }
            }

            _fpsWindow[_fpsHead] = snap.Fps;
            _fpsHead = (_fpsHead + 1) % WindowSize;
            if (_fpsWindowCount < WindowSize) _fpsWindowCount++;
        }

        private void MarkFpsInactive()
        {
            _fpsInactiveStreak++;
            if (_fpsInactiveStreak >= 3)
            {
                _fpsWindowCount = 0;
                _fpsHead = 0;
                _fpsTrackedApp = "";
            }
        }

        private void EnqueueJob(Action job)
        {
            if (_stopRequested) return;
            lock (_queueLock)
            {
                if (_queue.Count >= MaxQueueSize) return;
                _queue.Enqueue(job);
            }
            _signal.Set();
        }

        private void WorkerLoop()
        {
            while (true)
            {
                Action job = null;
                lock (_queueLock)
                {
                    if (_queue.Count > 0)
                    {
                        job = _queue.Dequeue();
                    }
                }

                if (job != null)
                {
                    try { job(); } catch { }
                    continue;
                }

                if (_stopRequested) break;
                _signal.WaitOne(1000);
            }
        }

        private void WritePingAnomaly(
            DateTime ts,
            bool isLoss,
            string host,
            int rtt,
            int baselinePing,
            uint status,
            double upBps,
            double downBps,
            string appName,
            bool hasFps,
            float fps,
            float cpuLoad,
            string modeName,
            int spikeFloor,
            int spikeDelta)
        {
            string gwIp;
            uint gwAddr;
            bool tunOn;
            bool hasGw = TryGetNetworkContext(out gwIp, out gwAddr, out tunOn);
            int gwRtt = hasGw ? ProbeIcmpMs(gwAddr, 500) : -2;
            int wanRtt = ProbeIcmpMs(_wanProbeAddr, 500);

            string suspect;
            if (hasGw && (gwRtt < 0 || gwRtt > 15))
            {
                suspect = "LAN/Router";
            }
            else if (upBps >= 2.0 * 1024.0 * 1024.0 || downBps >= 20.0 * 1024.0 * 1024.0)
            {
                suspect = "LocalBandwidth";
            }
            else if (wanRtt < 0 || wanRtt >= Math.Max(spikeFloor, baselinePing + spikeDelta))
            {
                suspect = "ISP/WAN";
            }
            else
            {
                suspect = "TargetRoute";
            }

            string gwText = !hasGw
                ? "gw(-)=na"
                : string.Format(CultureInfo.InvariantCulture, "gw({0})={1}", gwIp, gwRtt >= 0 ? (gwRtt.ToString(CultureInfo.InvariantCulture) + "ms") : "timeout");
            string wanText = string.Format(CultureInfo.InvariantCulture, "wan(223.5.5.5)={0}", wanRtt >= 0 ? (wanRtt.ToString(CultureInfo.InvariantCulture) + "ms") : "timeout");
            string fpsText = hasFps ? Math.Round(fps).ToString(CultureInfo.InvariantCulture) : "-";

            string headPart;
            if (isLoss)
            {
                headPart = string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] [PING_LOSS] host={1} status={2} base={3}ms",
                    ts.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    host,
                    status,
                    baselinePing);
            }
            else
            {
                int diff = rtt - baselinePing;
                headPart = string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] [PING_SPIKE] host={1} rtt={2}ms base={3}ms (+{4}ms)",
                    ts.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    host,
                    rtt,
                    baselinePing,
                    diff);
            }

            string line = string.Format(
                CultureInfo.InvariantCulture,
                "{0} | probe {1} {2} tun={3} | net up={4} down={5} | app={6} fps={7} cpu={8}% mode={9} | suspect={10}",
                headPart,
                gwText,
                wanText,
                tunOn ? "ON" : "OFF",
                FormatRate(upBps),
                FormatRate(downBps),
                appName,
                fpsText,
                Math.Round(cpuLoad).ToString(CultureInfo.InvariantCulture),
                modeName,
                suspect);

            AppendLineToLog(line);
        }

        private void WriteFpsAnomaly(
            DateTime ts,
            string app,
            float fps,
            float baselineFps,
            float ftMs,
            float fps1PctLow,
            float maxFtMs,
            string fpsSrc,
            bool cpuAvail,
            float cpuLoad,
            float cpuTemp,
            float cpuClock,
            float cpuPower,
            bool gpuAvail,
            float gpuLoad,
            float gpuTemp,
            float gpuClock,
            float gpuPower,
            float vramUsed,
            float vramTotal,
            float ramUsed,
            float ramTotal,
            float ramPct,
            bool hasPing,
            int pingMs,
            double upBps,
            double downBps,
            string modeName)
        {
            string suspect;
            if (cpuAvail && cpuTemp >= 88.0f)
            {
                suspect = "CpuThermal";
            }
            else if (gpuAvail && gpuTemp >= 83.0f)
            {
                suspect = "GpuThermal";
            }
            else if (ramPct >= 92.0f)
            {
                suspect = "RamPressure";
            }
            else if (gpuAvail && vramTotal > 0.0f && (vramUsed / vramTotal) >= 0.95f)
            {
                suspect = "VramFull";
            }
            else if (cpuLoad >= 90.0f)
            {
                suspect = "CpuBottleneck";
            }
            else
            {
                suspect = "Engine/SceneOrBgTask";
            }

            int dropPct = baselineFps > 0.0f ? (int)Math.Round((baselineFps - fps) * 100.0f / baselineFps) : 0;
            string cpuText = cpuAvail
                ? string.Format(CultureInfo.InvariantCulture, "{0}% {1:0.0}C {2:0.00}GHz {3:0}W", Math.Round(cpuLoad), cpuTemp, cpuClock, cpuPower)
                : string.Format(CultureInfo.InvariantCulture, "{0}%", Math.Round(cpuLoad));
            string gpuText = gpuAvail
                ? string.Format(CultureInfo.InvariantCulture, "{0}% {1:0.0}C {2:0}MHz {3:0}W vram={4:0.0}/{5:0.0}GB", Math.Round(gpuLoad), gpuTemp, gpuClock, gpuPower, vramUsed, vramTotal)
                : "na";
            string pingText = hasPing ? (pingMs.ToString(CultureInfo.InvariantCulture) + "ms") : "loss";
            string low1Part = fps1PctLow > 0.0f
                ? string.Format(CultureInfo.InvariantCulture, " low1={0} maxft={1:0.0}ms", Math.Round(fps1PctLow), maxFtMs)
                : "";
            string bgPart = "";
            if (suspect == "Engine/SceneOrBgTask")
            {
                string topBg = CaptureTopBackgroundCpuProcesses(app);
                if (!string.IsNullOrEmpty(topBg))
                {
                    bgPart = " bg=" + topBg;
                }
            }

            string line = string.Format(
                CultureInfo.InvariantCulture,
                "[{0}] [FPS_DROP] app={1} fps={2} base={3} (-{4}%) ft={5:0.0}ms{6} src={7} | cpu={8} | gpu={9} | ram={10:0.0}/{11:0.0}GB({12}%) | ping={13} net up={14} down={15} mode={16} | suspect={17}{18}",
                ts.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                app,
                Math.Round(fps).ToString(CultureInfo.InvariantCulture),
                Math.Round(baselineFps).ToString(CultureInfo.InvariantCulture),
                dropPct,
                ftMs,
                low1Part,
                fpsSrc,
                cpuText,
                gpuText,
                ramUsed,
                ramTotal,
                Math.Round(ramPct).ToString(CultureInfo.InvariantCulture),
                pingText,
                FormatRate(upBps),
                FormatRate(downBps),
                modeName,
                suspect,
                bgPart);

            AppendLineToLog(line);
        }

        private string CaptureTopBackgroundCpuProcesses(string excludeGameName)
        {
            Dictionary<int, double> t1 = new Dictionary<int, double>();
            Dictionary<int, string> names = new Dictionary<int, string>();
            long startMs = Stopwatch.GetTimestamp();

            Process[] procs1 = null;
            try
            {
                procs1 = Process.GetProcesses();
                for (int i = 0; i < procs1.Length; i++)
                {
                    Process p = procs1[i];
                    try
                    {
                        int pid = p.Id;
                        if (pid <= 4) continue;
                        string pname = p.ProcessName;
                        if (string.IsNullOrEmpty(pname)) continue;
                        if (string.Equals(pname, "MiniScreen", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pname, "Idle", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pname, "System", StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(excludeGameName) && string.Equals(pname, excludeGameName, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                        t1[pid] = p.TotalProcessorTime.TotalMilliseconds;
                        names[pid] = pname;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { return ""; }

            for (int w = 0; w < 7; w++)
            {
                if (_stopRequested) return "";
                Thread.Sleep(50);
            }

            long endMs = Stopwatch.GetTimestamp();
            double elapsedMs = (endMs - startMs) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < 80.0) return "";

            int cores = Math.Max(1, Environment.ProcessorCount);
            string top1Name = "";
            double top1Pct = 0.0;
            string top2Name = "";
            double top2Pct = 0.0;

            Process[] procs2 = null;
            try
            {
                procs2 = Process.GetProcesses();
                for (int i = 0; i < procs2.Length; i++)
                {
                    Process p = procs2[i];
                    try
                    {
                        int pid = p.Id;
                        double prevCpu;
                        if (!t1.TryGetValue(pid, out prevCpu)) continue;
                        double curCpu = p.TotalProcessorTime.TotalMilliseconds;
                        double delta = curCpu - prevCpu;
                        if (delta <= 0.0) continue;
                        double pct = (delta / (elapsedMs * cores)) * 100.0;
                        if (pct < 1.5) continue;

                        string pname;
                        if (!names.TryGetValue(pid, out pname)) pname = p.ProcessName;
                        if (pct > top1Pct)
                        {
                            top2Pct = top1Pct;
                            top2Name = top1Name;
                            top1Pct = pct;
                            top1Name = pname;
                        }
                        else if (pct > top2Pct)
                        {
                            top2Pct = pct;
                            top2Name = pname;
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(top1Name)) return "none";
            if (string.IsNullOrEmpty(top2Name))
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}({1}%)", top1Name, Math.Round(top1Pct));
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}({1}%),{2}({3}%)",
                top1Name, Math.Round(top1Pct), top2Name, Math.Round(top2Pct));
        }

        private void PruneOldEntriesSync()
        {
            lock (_fileLock)
            {
                try
                {
                    if (File.Exists(_prevLogFilePath))
                    {
                        try
                        {
                            if ((DateTime.Now - File.GetLastWriteTime(_prevLogFilePath)).TotalDays > AnomalyRetentionDays)
                            {
                                File.Delete(_prevLogFilePath);
                            }
                        }
                        catch { }
                    }
                    if (!File.Exists(_logFilePath)) return;

                    DateTime cutoff = DateTime.Now.AddDays(-AnomalyRetentionDays);
                    string[] lines = File.ReadAllLines(_logFilePath, Utf8NoBom);
                    List<string> headers = new List<string>();
                    List<string> entries = new List<string>();
                    bool modified = false;

                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i] ?? "";
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0) continue;
                        if (trimmed.StartsWith("#", StringComparison.Ordinal))
                        {
                            headers.Add(trimmed);
                            continue;
                        }
                        DateTime ts;
                        if (TryParseAnomalyTimestamp(trimmed, out ts))
                        {
                            if (ts >= cutoff) entries.Add(trimmed);
                            else modified = true;
                        }
                        else
                        {
                            entries.Add(trimmed);
                        }
                    }

                    if (entries.Count > MaxAnomalyEntries)
                    {
                        entries.RemoveRange(0, entries.Count - MaxAnomalyEntries);
                        modified = true;
                    }

                    if (modified)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < headers.Count; i++) sb.AppendLine(headers[i]);
                        if (headers.Count > 0) sb.AppendLine();
                        for (int i = 0; i < entries.Count; i++) sb.AppendLine(entries[i]);
                        PlatformUtil.WriteTextAtomic(_logFilePath, sb.ToString());
                    }
                }
                catch { }
            }
        }

        private static bool TryParseAnomalyTimestamp(string line, out DateTime ts)
        {
            ts = DateTime.MinValue;
            if (string.IsNullOrEmpty(line) || line[0] != '[') return false;
            int close = line.IndexOf(']');
            if (close <= 1) return false;
            string inner = line.Substring(1, close - 1);
            return DateTime.TryParseExact(inner, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out ts)
                || DateTime.TryParseExact(inner, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out ts);
        }

        private void AppendLineToLog(string line)
        {
            lock (_fileLock)
            {
                try
                {
                    if (!Directory.Exists(_logDir))
                    {
                        Directory.CreateDirectory(_logDir);
                    }
                    RotateIfNeededLocked();
                    File.AppendAllText(_logFilePath, line + "\r\n", Utf8NoBom);
                    int count = Interlocked.Increment(ref _sessionEventCount);
                    if (count % 25 == 0)
                    {
                        PruneOldEntriesSync();
                    }
                }
                catch { }
            }
        }

        private void RotateIfNeededLocked()
        {
            try
            {
                if (!File.Exists(_logFilePath)) return;
                FileInfo fi = new FileInfo(_logFilePath);
                if (fi.Length >= MaxLogBytes)
                {
                    if (File.Exists(_prevLogFilePath))
                    {
                        File.Delete(_prevLogFilePath);
                    }
                    File.Move(_logFilePath, _prevLogFilePath);
                }
            }
            catch { }
        }

        public void OpenLogFile()
        {
            lock (_fileLock)
            {
                try
                {
                    if (!Directory.Exists(_logDir))
                    {
                        Directory.CreateDirectory(_logDir);
                    }
                    if (!File.Exists(_logFilePath))
                    {
                        string header =
                            "# MiniScreen 异常监控日志 (UTF-8)\r\n" +
                            "# 仅在发生 Ping 飙高/丢包 或 前台游戏 FPS 异常骤降 时记录，平时零磁盘写入。\r\n" +
                            "# PING_SPIKE: RTT >= max(阈值60ms, 近期中位数 + 25ms) | PING_LOSS: 连续2次丢包或超时\r\n" +
                            "# FPS_DROP: 前台游戏 FPS < 160 且低于近期中位数 60%(降幅 >= 35)，或 1% Low 严重卡顿 (自动排除切屏/后台)\r\n\r\n";
                        File.WriteAllText(_logFilePath, header, Utf8NoBom);
                    }
                }
                catch { }
            }

            try
            {
                Process.Start("notepad.exe", "\"" + _logFilePath + "\"");
            }
            catch { }
        }

        private int ProbeIcmpMs(uint destAddr, uint timeoutMs)
        {
            if (destAddr == 0u || _icmpHandle == IntPtr.Zero || _icmpHandle == INVALID_HANDLE_VALUE || _replyBuf == IntPtr.Zero)
            {
                return -1;
            }
            try
            {
                uint count = IcmpSendEcho(_icmpHandle, destAddr, _probeReqData, (ushort)_probeReqData.Length, IntPtr.Zero, _replyBuf, 128, timeoutMs);
                if (count > 0)
                {
                    byte* rp = (byte*)_replyBuf.ToPointer();
                    uint status = *(uint*)(rp + 4);
                    uint rtt = *(uint*)(rp + 8);
                    if (status == 0 && rtt <= 5000)
                    {
                        return (int)rtt;
                    }
                }
            }
            catch { }
            return -1;
        }

        private bool TryGetNetworkContext(out string gwIp, out uint gwAddr, out bool tunUp)
        {
            int nowTick = Environment.TickCount;
            if (_hasCachedGw && ElapsedMs(nowTick, _lastGwResolveTick) < GatewayCacheMs)
            {
                gwIp = _cachedGwIp;
                gwAddr = _cachedGwAddr;
                tunUp = _cachedTunUp;
                return !string.IsNullOrEmpty(gwIp) && gwAddr != 0u;
            }

            _lastGwResolveTick = nowTick;
            _hasCachedGw = true;
            _cachedGwIp = "";
            _cachedGwAddr = 0u;
            _cachedTunUp = false;

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;

                    bool isVirtualName = IsVirtualOrProxyName(nic.Name) || IsVirtualOrProxyName(nic.Description);
                    IPInterfaceProperties props = nic.GetIPProperties();
                    bool hasMetaIp = false;
                    if (props != null)
                    {
                        for (int u = 0; u < props.UnicastAddresses.Count; u++)
                        {
                            IPAddress uip = props.UnicastAddresses[u].Address;
                            if (uip.AddressFamily == AddressFamily.InterNetwork && uip.ToString().StartsWith("198.18.", StringComparison.Ordinal))
                            {
                                hasMetaIp = true;
                                break;
                            }
                        }
                    }

                    if (isVirtualName || hasMetaIp)
                    {
                        _cachedTunUp = true;
                        continue;
                    }

                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (props == null || _cachedGwAddr != 0u) continue;

                    for (int g = 0; g < props.GatewayAddresses.Count; g++)
                    {
                        IPAddress gip = props.GatewayAddresses[g].Address;
                        if (gip != null && gip.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string s = gip.ToString();
                            if (s != "0.0.0.0" && !s.StartsWith("198.18.", StringComparison.Ordinal))
                            {
                                _cachedGwIp = s;
                                _cachedGwAddr = IpToUInt32(gip);
                                break;
                            }
                        }
                    }
                }
            }
            catch { }

            gwIp = _cachedGwIp;
            gwAddr = _cachedGwAddr;
            tunUp = _cachedTunUp;
            return !string.IsNullOrEmpty(gwIp) && gwAddr != 0u;
        }

        private static bool IsVirtualOrProxyName(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("Meta", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Clash", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Mihomo", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("sing-box", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string GetForegroundAppName()
        {
            if (_fgProvider != null)
            {
                try { return _fgProvider() ?? ""; } catch { return ""; }
            }

            IntPtr fgHwnd = GetForegroundWindow();
            if (fgHwnd == IntPtr.Zero) return "";

            uint pid = 0;
            GetWindowThreadProcessId(fgHwnd, out pid);
            if (pid == 0) return "";

            if (pid == _cachedFgPid && !string.IsNullOrEmpty(_cachedFgName))
            {
                return _cachedFgName;
            }

            string name = QueryProcessNameZeroThrow(pid);
            _cachedFgPid = pid;
            _cachedFgName = name;
            return name;
        }

        private string QueryProcessNameZeroThrow(uint pid)
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return "";
            try
            {
                _exePathSb.Clear();
                uint len = (uint)_exePathSb.Capacity;
                if (QueryFullProcessImageNameW(hProc, 0, _exePathSb, ref len) && len > 0)
                {
                    string path = _exePathSb.ToString(0, (int)len);
                    return Path.GetFileNameWithoutExtension(path);
                }
            }
            catch { }
            finally
            {
                CloseHandle(hProc);
            }
            return "";
        }

        private static uint ElapsedMs(int nowTick, int prevTick)
        {
            return unchecked((uint)(nowTick - prevTick));
        }

        private static uint IpToUInt32(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return 0u;
            byte[] bytes = ip.GetAddressBytes();
            return (bytes != null && bytes.Length == 4) ? BitConverter.ToUInt32(bytes, 0) : 0u;
        }

        private static int ComputeIntMedian(int[] buf, int count)
        {
            if (count <= 0) return 0;
            int[] copy = new int[count];
            Array.Copy(buf, 0, copy, 0, count);
            Array.Sort(copy);
            return copy[count / 2];
        }

        private static float ComputeFloatMedian(float[] buf, int count)
        {
            if (count <= 0) return 0.0f;
            float[] copy = new float[count];
            Array.Copy(buf, 0, copy, 0, count);
            Array.Sort(copy);
            return copy[count / 2];
        }

        private static string FormatRate(double bytesPerSec)
        {
            if (bytesPerSec < 0.0) bytesPerSec = 0.0;
            double kbps = bytesPerSec / 1024.0;
            if (kbps >= 1024.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0}MB/s", kbps / 1024.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0}KB/s", kbps);
        }

        public void Dispose()
        {
            if (_stopRequested) return;
            _stopRequested = true;
            _signal.Set();

            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(1500);
            }

            if (_icmpHandle != IntPtr.Zero && _icmpHandle != INVALID_HANDLE_VALUE)
            {
                try { IcmpCloseHandle(_icmpHandle); } catch { }
                _icmpHandle = IntPtr.Zero;
            }
            if (_replyBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_replyBuf);
                _replyBuf = IntPtr.Zero;
            }
            _signal.Dispose();
        }
    }
}
