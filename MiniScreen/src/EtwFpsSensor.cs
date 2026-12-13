using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MiniScreen
{
    public sealed unsafe class EtwFpsSensor : IDisposable
    {
        private const string SessionName = "MiniScreen_FpsTrace";
        private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
        private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
        private const uint EVENT_TRACE_CONTROL_STOP = 1;
        private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
        private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
        private const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000;
        private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        private const uint EVENT_FILTER_TYPE_EVENT_ID = 0x80000200;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        private static readonly Guid DXGI_GUID = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

        private static readonly HashSet<string> IgnoredDesktopProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dwm", "explorer", "MiniScreen", "PowerModeSwitcher", "BatteryHub", "ControlCenter",
            "ApplicationFrameHost",
            "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "TextInputHost",
            "LockApp", "Antigravity", "Code", "chrome", "msedge", "firefox", "quark",
            "wps", "WeChat", "Weixin", "KOOK", "steam", "steamwebhelper", "5EClient",
            "EpicGamesLauncher", "clash-verge", "Taskmgr", "WindowsTerminal", "powershell",
            "pwsh", "cmd", "conhost", "RTSS", "MSIAfterburner", "MCHOSE HUB",
            "nvcontainer", "NVIDIA App", "NVIDIA Overlay"
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void EventRecordCallback(IntPtr eventRecord);

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_FILTER_DESCRIPTOR
        {
            public ulong Ptr;
            public uint Size;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ENABLE_TRACE_PARAMETERS
        {
            public uint Version;
            public uint EnableProperty;
            public uint ControlFlags;
            public Guid SourceId;
            public IntPtr EnableFilterDesc;
            public uint FilterDescCount;
            public uint Pad;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTraceW(out ulong TraceHandle, string InstanceName, IntPtr Properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTraceW(ulong TraceHandle, string InstanceName, IntPtr Properties, uint ControlCode);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(
            ulong TraceHandle,
            ref Guid ProviderId,
            uint ControlCode,
            byte Level,
            ulong MatchAnyKeyword,
            ulong MatchAllKeyword,
            uint Timeout,
            ref ENABLE_TRACE_PARAMETERS EnableParameters);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ulong OpenTraceW(IntPtr Logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(ulong[] HandleArray, uint HandleCount, IntPtr StartTime, IntPtr EndTime);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong TraceHandle);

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

        private const int RING_CAP = 4096;
        private readonly long[] _dxgiQpc = new long[RING_CAP];
        private readonly float[] _deltaBuf = new float[RING_CAP];
        private int _dxgiHead;
        private int _dxgiCount;
        private long _lastRecordedQpc;
        private Action<uint, double> _frameDeltaCallback;

        private readonly object _ringLock = new object();
        private readonly object _ignoreLock = new object();
        private HashSet<string> _extraIgnored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly StringBuilder _exePathSb = new StringBuilder(512);

        private ulong _sessionHandle;
        private ulong _traceHandle = ulong.MaxValue;
        private IntPtr _logfileMem;
        private IntPtr _sessionNamePtr;
        private EventRecordCallback _callbackDelegate;
        private Thread _traceThread;
        private volatile bool _running;
        private volatile bool _disposed;
        private volatile uint _targetPid;

        private uint _lastFgPid;
        private string _lastFgName = "";
        private bool _lastFgIgnored = true;
        private uint _stickyPid;
        private string _stickyName = "";
        private long _lastValidFgQpc;

        public bool IsRunning { get { return _running; } }
        public uint LastStartError { get; private set; }
        public uint CurrentTargetPid { get { return _targetPid; } }

        public void SetFrameDeltaCallback(Action<uint, double> callback)
        {
            _frameDeltaCallback = callback;
        }

        public EtwFpsSensor()
        {
            TryStart();
        }

        private static IntPtr AllocProperties()
        {
            int totalSize = 120 + 1024;
            IntPtr mem = Marshal.AllocHGlobal(totalSize);
            byte* p = (byte*)mem.ToPointer();
            for (int i = 0; i < totalSize; i++) p[i] = 0;

            *(uint*)(p + 0) = (uint)totalSize;
            *(uint*)(p + 40) = 1; // ClientContext = QPC
            *(uint*)(p + 44) = WNODE_FLAG_TRACED_GUID;
            *(uint*)(p + 48) = 16; // 16 KB buffers for low-latency flush
            *(uint*)(p + 52) = 8;  // MinimumBuffers
            *(uint*)(p + 56) = 32; // MaximumBuffers
            *(uint*)(p + 64) = EVENT_TRACE_REAL_TIME_MODE;
            *(uint*)(p + 68) = 1;  // FlushTimer = 1s
            *(uint*)(p + 116) = 120;
            return mem;
        }

        private static uint EnableFilteredProvider(ulong sessionHandle, Guid provider, ulong matchAny, ushort[] ids)
        {
            int filterSize = 4 + ids.Length * 2;
            IntPtr filterBuf = Marshal.AllocHGlobal(filterSize);
            byte* fp = (byte*)filterBuf.ToPointer();
            fp[0] = 1; // FilterIn = TRUE
            fp[1] = 0;
            *(ushort*)(fp + 2) = (ushort)ids.Length;
            for (int i = 0; i < ids.Length; i++)
            {
                *(ushort*)(fp + 4 + i * 2) = ids[i];
            }

            EVENT_FILTER_DESCRIPTOR desc = new EVENT_FILTER_DESCRIPTOR();
            desc.Ptr = (ulong)filterBuf.ToInt64();
            desc.Size = (uint)filterSize;
            desc.Type = EVENT_FILTER_TYPE_EVENT_ID;

            IntPtr descPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(EVENT_FILTER_DESCRIPTOR)));
            Marshal.StructureToPtr(desc, descPtr, false);

            ENABLE_TRACE_PARAMETERS prm = new ENABLE_TRACE_PARAMETERS();
            prm.Version = 2;
            prm.EnableFilterDesc = descPtr;
            prm.FilterDescCount = 1;

            uint rc = EnableTraceEx2(sessionHandle, ref provider, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 4, matchAny, 0, 0, ref prm);

            Marshal.FreeHGlobal(descPtr);
            Marshal.FreeHGlobal(filterBuf);
            return rc;
        }

        private void TryStart()
        {
            try
            {
                // Clean up any leftover session from an unexpected exit
                IntPtr stopProps = AllocProperties();
                ControlTraceW(0, SessionName, stopProps, EVENT_TRACE_CONTROL_STOP);
                Marshal.FreeHGlobal(stopProps);

                IntPtr props = AllocProperties();
                ulong handle;
                uint rc = StartTraceW(out handle, SessionName, props);
                Marshal.FreeHGlobal(props);
                if (rc != 0)
                {
                    LastStartError = rc;
                    return;
                }

                _sessionHandle = handle;

                uint rcDxgi = EnableFilteredProvider(_sessionHandle, DXGI_GUID, 0x2, new ushort[] { 42, 45, 55 });

                if (rcDxgi != 0)
                {
                    LastStartError = rcDxgi;
                    StopSessionOnly();
                    return;
                }
                LastStartError = 0;

                _callbackDelegate = new EventRecordCallback(OnEventRecord);
                _sessionNamePtr = Marshal.StringToHGlobalUni(SessionName);
                _logfileMem = Marshal.AllocHGlobal(440);
                byte* lp = (byte*)_logfileMem.ToPointer();
                for (int i = 0; i < 440; i++) lp[i] = 0;

                *(IntPtr*)(lp + 8) = _sessionNamePtr;
                *(uint*)(lp + 28) = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD | PROCESS_TRACE_MODE_RAW_TIMESTAMP;
                *(IntPtr*)(lp + 424) = Marshal.GetFunctionPointerForDelegate(_callbackDelegate);

                _traceHandle = OpenTraceW(_logfileMem);
                if (_traceHandle == ulong.MaxValue)
                {
                    StopSessionOnly();
                    CleanupNativeHandles();
                    return;
                }

                _running = true;
                _traceThread = new Thread(TraceWorker);
                _traceThread.IsBackground = true;
                _traceThread.Priority = ThreadPriority.Normal;
                _traceThread.Name = "MiniScreenEtw";
                _traceThread.Start();
            }
            catch
            {
                _running = false;
            }
        }

        private void TraceWorker()
        {
            try
            {
                ProcessTrace(new ulong[] { _traceHandle }, 1, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            _running = false;
        }

        private void OnEventRecord(IntPtr rec)
        {
            uint target = _targetPid;
            if (target == 0) return;

            byte* r = (byte*)rec.ToPointer();
            uint pid = *(uint*)(r + 12);
            if (pid != target) return;

            long qpc = *(long*)(r + 16);
            Guid prov = *(Guid*)(r + 24);
            ushort eid = *(ushort*)(r + 40);

            if (prov != DXGI_GUID) return;
            if (eid != 42 && eid != 45 && eid != 55) return;

            if (eid == 42 || eid == 55)
            {
                ushort ulen = *(ushort*)(r + 88);
                IntPtr udata = *(IntPtr*)(r + 96);
                if (ulen >= 12 && udata != IntPtr.Zero)
                {
                    uint flags = *(uint*)((byte*)udata.ToPointer() + 8);
                    if ((flags & 1) != 0) return; // DXGI_PRESENT_TEST
                }
            }

            double deltaMsToReport = -1.0;
            lock (_ringLock)
            {
                if (_targetPid == target)
                {
                    if (_lastRecordedQpc > 0 && qpc > _lastRecordedQpc)
                    {
                        deltaMsToReport = (qpc - _lastRecordedQpc) * 1000.0 / Stopwatch.Frequency;
                    }
                    _lastRecordedQpc = qpc;
                    _dxgiQpc[_dxgiHead] = qpc;
                    _dxgiHead = (_dxgiHead + 1) % RING_CAP;
                    if (_dxgiCount < RING_CAP) _dxgiCount++;
                }
            }

            if (deltaMsToReport > 0.0)
            {
                Action<uint, double> cb = _frameDeltaCallback;
                if (cb != null)
                {
                    cb(target, deltaMsToReport);
                }
            }
        }

        public void UpdateExtraIgnoredProcesses(List<string> extra)
        {
            HashSet<string> next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (extra != null)
            {
                for (int i = 0; i < extra.Count; i++)
                {
                    string raw = extra[i];
                    if (string.IsNullOrEmpty(raw)) continue;
                    string s = raw.Trim();
                    if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        s = s.Substring(0, s.Length - 4).Trim();
                    }
                    if (s.Length > 0) next.Add(s);
                }
            }
            lock (_ignoreLock)
            {
                _extraIgnored = next;
            }
            _lastFgPid = 0;
        }

        private bool IsIgnoredProcess(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (IgnoredDesktopProcesses.Contains(name)) return true;
            lock (_ignoreLock)
            {
                return _extraIgnored.Contains(name);
            }
        }

        private void UpdateTargetProcess(long nowQpc)
        {
            uint fgPid = 0;
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out fgPid);
            }

            if (fgPid != 0)
            {
                if (fgPid != _lastFgPid)
                {
                    _lastFgPid = fgPid;
                    _lastFgName = QueryProcessNameZeroThrow(fgPid);
                    _lastFgIgnored = IsIgnoredProcess(_lastFgName);
                }

                if (!_lastFgIgnored)
                {
                    _lastValidFgQpc = nowQpc;
                    _stickyPid = fgPid;
                    _stickyName = _lastFgName;
                    SetTargetPid(fgPid);
                    return;
                }
            }

            // Transient focus loss / overlay: preserve active target within 3s grace or while DXGI frames are fresh
            if (_targetPid != 0)
            {
                if ((nowQpc - _lastValidFgQpc) < (long)(Stopwatch.Frequency * 3.0))
                {
                    return;
                }

                long latestFrame = 0;
                lock (_ringLock)
                {
                    if (_dxgiCount > 0)
                    {
                        int lastIdx = (_dxgiHead - 1 + RING_CAP) % RING_CAP;
                        latestFrame = _dxgiQpc[lastIdx];
                    }
                }
                if (latestFrame > 0 && (nowQpc - latestFrame) < (long)(Stopwatch.Frequency * 2.5))
                {
                    return;
                }
            }

            SetTargetPid(0);
        }

        private void SetTargetPid(uint pid)
        {
            if (_targetPid == pid) return;
            lock (_ringLock)
            {
                _targetPid = pid;
                _dxgiHead = 0;
                _dxgiCount = 0;
                _lastRecordedQpc = 0;
            }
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

        public void Sample(HardwareSnapshot snap)
        {
            if (!_running || _disposed) return;

            long nowQpc = Stopwatch.GetTimestamp();
            UpdateTargetProcess(nowQpc);
            if (_targetPid == 0) return;

            float fps = 0f;
            float ftMs = 0f;
            float fps1PctLow = 0f;
            float maxFtMs = 0f;
            bool ok = false;

            lock (_ringLock)
            {
                ok = TryComputeFromRing(_dxgiQpc, _dxgiHead, _dxgiCount, nowQpc, out fps, out ftMs, out fps1PctLow, out maxFtMs);
            }

            if (ok)
            {
                snap.HasFps = true;
                snap.Fps = fps;
                snap.FrameTimeMs = ftMs;
                snap.Fps1PctLow = fps1PctLow;
                snap.MaxFrameTimeMs = maxFtMs;
                snap.FpsAppName = string.IsNullOrEmpty(_stickyName) ? "Game" : _stickyName;
            }
        }

        private bool TryComputeFromRing(
            long[] ring,
            int head,
            int count,
            long nowQpc,
            out float fps,
            out float frameTimeMs,
            out float fps1PctLow,
            out float maxFrameTimeMs)
        {
            fps = 0f;
            frameTimeMs = 0f;
            fps1PctLow = 0f;
            maxFrameTimeMs = 0f;
            if (count < 2) return false;

            long freq = Stopwatch.Frequency;
            long maxAllowed = nowQpc + freq;
            long lastQpc = 0;

            for (int i = count - 1; i >= 0; i--)
            {
                int idx = (head - count + i + RING_CAP) % RING_CAP;
                long ts = ring[idx];
                if (ts > 0 && ts <= maxAllowed)
                {
                    lastQpc = ts;
                    break;
                }
            }

            if (lastQpc == 0) return false;
            if ((nowQpc - lastQpc) > (long)(freq * 3.5)) return false;

            // Anchor 1.0s sampling window to latest delivered frame so ETW flush timing never starves the window
            long minQpc = lastQpc - freq;
            long firstQpc = 0;
            long prevTs = 0;
            int valid = 0;
            int deltaCount = 0;

            for (int i = 0; i < count; i++)
            {
                int idx = (head - count + i + RING_CAP) % RING_CAP;
                long ts = ring[idx];
                if (ts < minQpc || ts > lastQpc) continue;
                if (valid == 0) firstQpc = ts;
                if (prevTs > 0 && ts > prevTs && deltaCount < RING_CAP)
                {
                    double dtMs = (ts - prevTs) * 1000.0 / freq;
                    _deltaBuf[deltaCount++] = (float)dtMs;
                }
                prevTs = ts;
                valid++;
            }

            if (valid < 2) return false;

            double spanSec = (lastQpc - firstQpc) / (double)freq;
            if (spanSec < 0.05) return false;

            float computedFps = (float)((valid - 1) / spanSec);
            if (computedFps < 3.0f || computedFps > 2000.0f) return false;

            fps = computedFps;
            frameTimeMs = (float)((spanSec * 1000.0) / (valid - 1));

            if (deltaCount >= 5)
            {
                Array.Sort(_deltaBuf, 0, deltaCount);
                maxFrameTimeMs = _deltaBuf[deltaCount - 1];
                int worstCount = Math.Max(1, deltaCount / 100);
                double sumWorst = 0.0;
                for (int i = deltaCount - worstCount; i < deltaCount; i++)
                {
                    sumWorst += _deltaBuf[i];
                }
                float avgWorstMs = (float)(sumWorst / worstCount);
                fps1PctLow = avgWorstMs > 0.05f ? (1000.0f / avgWorstMs) : computedFps;
            }
            else
            {
                fps1PctLow = computedFps;
                maxFrameTimeMs = frameTimeMs;
            }

            return true;
        }

        private void StopSessionOnly()
        {
            try
            {
                IntPtr p = AllocProperties();
                ControlTraceW(_sessionHandle, SessionName, p, EVENT_TRACE_CONTROL_STOP);
                Marshal.FreeHGlobal(p);
            }
            catch { }
            _sessionHandle = 0;
        }

        private void CleanupNativeHandles()
        {
            if (_logfileMem != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_logfileMem);
                _logfileMem = IntPtr.Zero;
            }
            if (_sessionNamePtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_sessionNamePtr);
                _sessionNamePtr = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            _targetPid = 0;

            StopSessionOnly();

            if (_traceHandle != ulong.MaxValue)
            {
                try { CloseTrace(_traceHandle); } catch { }
                _traceHandle = ulong.MaxValue;
            }

            if (_traceThread != null && _traceThread.IsAlive)
            {
                _traceThread.Join(1500);
            }

            CleanupNativeHandles();
        }
    }
}
