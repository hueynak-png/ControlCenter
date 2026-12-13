using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace LittleTools.Shared
{
    public static class IpcConstants
    {
        public const string ControlCenterAliveMutex = "Local\\LittleTools_ControlCenter_Alive_v1";

        public const string PowerModeSnapshotMap = "Local\\PowerModeSwitcher_Snapshot_v1";
        public const int PowerModeSnapshotMagic = 0x504D5332; // "PMS2"

        public const string MiniScreenSnapshotMap = "Local\\MiniScreen_Snapshot_v1";
        public const int MiniScreenSnapshotMagic = 0x4D534331; // "MSC1"

        public const string BatteryHubSnapshotMap = "Local\\BatteryHub_Snapshot_v1";
        public const int BatteryHubSnapshotMagic = 0x42485532; // "BHU2"

        public const string PowerModePipe = "LittleTools_PowerModeSwitcher_Cmd_v1";
        public const string MiniScreenPipe = "LittleTools_MiniScreen_Cmd_v1";
        public const string BatteryHubPipe = "LittleTools_BatteryHub_Cmd_v1";
        public const string ControlCenterPipe = "LittleTools_ControlCenter_Cmd_v1";
    }

    [DataContract]
    public class PowerModeSummaryItem
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string Name { get; set; }

        [DataMember]
        public string IconKey { get; set; }

        [DataMember]
        public string ColorHex { get; set; }

        [DataMember]
        public bool GameBoost { get; set; }

        [DataMember]
        public string Subtitle { get; set; }
    }

    [DataContract]
    public class PowerModeSnapshotDto
    {
        [DataMember]
        public string ActiveModeId { get; set; }

        [DataMember]
        public string ActiveModeName { get; set; }

        [DataMember]
        public string ActiveModeColorHex { get; set; }

        [DataMember]
        public string SchemeName { get; set; }

        [DataMember]
        public bool HasBattery { get; set; }

        [DataMember]
        public int AcDisplayMinutes { get; set; }

        [DataMember]
        public int AcSleepMinutes { get; set; }

        [DataMember]
        public bool BoostActive { get; set; }

        [DataMember]
        public bool ImeEnglishLocked { get; set; }

        [DataMember]
        public bool WinKeyGuarded { get; set; }

        [DataMember]
        public string WinKeyGuardMode { get; set; }

        [DataMember]
        public bool MonitorFpsActive { get; set; }

        [DataMember]
        public int RefreshRateHz { get; set; }

        [DataMember]
        public bool AutoGameSwitchEnabled { get; set; }

        [DataMember]
        public string DetectedGameProcess { get; set; }

        [DataMember]
        public bool TrayVisible { get; set; }

        [DataMember]
        public List<PowerModeSummaryItem> Modes { get; set; }

        public PowerModeSnapshotDto()
        {
            ActiveModeId = "";
            ActiveModeName = "";
            ActiveModeColorHex = "#0A84FF";
            SchemeName = "";
            WinKeyGuardMode = "off";
            DetectedGameProcess = "";
            Modes = new List<PowerModeSummaryItem>();
        }
    }

    [DataContract]
    public class MiniScreenSnapshotDto
    {
        [DataMember]
        public bool LcdConnected { get; set; }

        [DataMember]
        public string ActivePort { get; set; }

        [DataMember]
        public bool ScreenOn { get; set; }

        [DataMember]
        public int Brightness { get; set; }

        [DataMember]
        public string ThemeId { get; set; }

        [DataMember]
        public string Orientation { get; set; }

        [DataMember]
        public bool TrayVisible { get; set; }

        [DataMember]
        public bool CpuAvailable { get; set; }

        [DataMember]
        public string CpuName { get; set; }

        [DataMember]
        public float CpuTempC { get; set; }

        [DataMember]
        public float CpuLoadPct { get; set; }

        [DataMember]
        public float CpuPowerW { get; set; }

        [DataMember]
        public float CpuClockGHz { get; set; }

        [DataMember]
        public bool GpuAvailable { get; set; }

        [DataMember]
        public string GpuName { get; set; }

        [DataMember]
        public float GpuTempC { get; set; }

        [DataMember]
        public float GpuLoadPct { get; set; }

        [DataMember]
        public float GpuPowerW { get; set; }

        [DataMember]
        public float GpuFanPct { get; set; }

        [DataMember]
        public float GpuClockMHz { get; set; }

        [DataMember]
        public float GpuVramUsedGB { get; set; }

        [DataMember]
        public float GpuVramTotalGB { get; set; }

        [DataMember]
        public float RamUsedGB { get; set; }

        [DataMember]
        public float RamTotalGB { get; set; }

        [DataMember]
        public float RamPct { get; set; }

        [DataMember]
        public double NetDownBytesPerSec { get; set; }

        [DataMember]
        public double NetUpBytesPerSec { get; set; }

        [DataMember]
        public bool HasPing { get; set; }

        [DataMember]
        public int PingMs { get; set; }

        [DataMember]
        public string PingHost { get; set; }

        [DataMember]
        public int PingConsecutiveFailures { get; set; }

        [DataMember]
        public bool EtwActive { get; set; }

        [DataMember]
        public bool RtssRunning { get; set; }

        [DataMember]
        public bool HasFps { get; set; }

        [DataMember]
        public float Fps { get; set; }

        [DataMember]
        public float FrameTimeMs { get; set; }

        [DataMember]
        public float Fps1PctLow { get; set; }

        [DataMember]
        public string FpsAppName { get; set; }

        [DataMember]
        public int AnomalySessionCount { get; set; }

        [DataMember]
        public bool HasLiveSession { get; set; }

        [DataMember]
        public string LiveSessionApp { get; set; }

        [DataMember]
        public int LiveSessionDurationSec { get; set; }

        [DataMember]
        public float LiveSessionAvgFps { get; set; }

        [DataMember]
        public float LiveSession1PctLow { get; set; }

        [DataMember]
        public float LiveSessionAvg1PctLow { get; set; }

        [DataMember]
        public bool HasLastSession { get; set; }

        [DataMember]
        public string LastSessionApp { get; set; }

        [DataMember]
        public string LastSessionEndedLocal { get; set; }

        [DataMember]
        public int LastSessionDurationSec { get; set; }

        [DataMember]
        public float LastSessionAvgFps { get; set; }

        [DataMember]
        public float LastSession1PctLow { get; set; }

        [DataMember]
        public float LastSessionAvg1PctLow { get; set; }

        public MiniScreenSnapshotDto()
        {
            ActivePort = "";
            ThemeId = "apple_dark";
            Orientation = "landscape";
            CpuName = "CPU";
            GpuName = "GPU";
            PingHost = "";
            FpsAppName = "";
            LiveSessionApp = "";
            LastSessionApp = "";
            LastSessionEndedLocal = "";
        }
    }

    [DataContract]
    public class BatteryDeviceDto
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string DisplayName { get; set; }

        [DataMember]
        public string Kind { get; set; }

        [DataMember]
        public string Connection { get; set; }

        [DataMember]
        public string State { get; set; }

        [DataMember]
        public int Percent { get; set; }

        [DataMember]
        public bool IsFromCache { get; set; }

        [DataMember]
        public bool IsLowBattery { get; set; }

        [DataMember]
        public string DetailNote { get; set; }

        public BatteryDeviceDto()
        {
            Id = "";
            DisplayName = "";
            Kind = "Unknown";
            Connection = "Unknown";
            State = "Normal";
            Percent = -1;
            DetailNote = "";
        }
    }

    [DataContract]
    public class BatteryHubSnapshotDto
    {
        [DataMember]
        public int DeviceCount { get; set; }

        [DataMember]
        public int LowestPercent { get; set; }

        [DataMember]
        public bool AnyLowAlert { get; set; }

        [DataMember]
        public bool AnyCharging { get; set; }

        [DataMember]
        public bool AnySleeping { get; set; }

        [DataMember]
        public string LowestDeviceName { get; set; }

        [DataMember]
        public bool TrayVisible { get; set; }

        [DataMember]
        public List<BatteryDeviceDto> Devices { get; set; }

        public BatteryHubSnapshotDto()
        {
            LowestPercent = -1;
            LowestDeviceName = "";
            Devices = new List<BatteryDeviceDto>();
        }
    }

    [DataContract]
    public class NotificationRelayDto
    {
        [DataMember]
        public string Source { get; set; }

        [DataMember]
        public string Level { get; set; }

        [DataMember]
        public string Title { get; set; }

        [DataMember]
        public string Message { get; set; }
    }

    internal static class IpcSecurityHelper
    {
        private const uint SDDL_REVISION_1 = 1;
        private const string CrossIntegritySddl = "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;IU)S:(ML;;NW;;;ME)";

        [StructLayout(LayoutKind.Sequential)]
        internal struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bInheritHandle;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string StringSecurityDescriptor,
            uint StringSDRevision,
            out IntPtr SecurityDescriptor,
            out uint SecurityDescriptorSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static IntPtr AllocateCrossIntegritySecurityAttributes(out IntPtr sdPtr)
        {
            sdPtr = IntPtr.Zero;
            try
            {
                uint sdSize;
                if (ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    CrossIntegritySddl, SDDL_REVISION_1, out sdPtr, out sdSize) && sdPtr != IntPtr.Zero)
                {
                    SECURITY_ATTRIBUTES sa = new SECURITY_ATTRIBUTES();
                    sa.nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES));
                    sa.lpSecurityDescriptor = sdPtr;
                    sa.bInheritHandle = false;

                    IntPtr saPtr = Marshal.AllocHGlobal(sa.nLength);
                    Marshal.StructureToPtr(sa, saPtr, false);
                    return saPtr;
                }
            }
            catch
            {
                if (sdPtr != IntPtr.Zero)
                {
                    try { LocalFree(sdPtr); } catch { }
                    sdPtr = IntPtr.Zero;
                }
            }
            return IntPtr.Zero;
        }

        public static void FreeSecurityAttributes(IntPtr saPtr, IntPtr sdPtr)
        {
            if (saPtr != IntPtr.Zero)
            {
                try { Marshal.FreeHGlobal(saPtr); } catch { }
            }
            if (sdPtr != IntPtr.Zero)
            {
                try { LocalFree(sdPtr); } catch { }
            }
        }
    }

    public static class IpcJson
    {
        public static byte[] SerializeUtf8<T>(T value)
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
            using (MemoryStream ms = new MemoryStream())
            {
                ser.WriteObject(ms, value);
                return ms.ToArray();
            }
        }

        public static string SerializeString<T>(T value)
        {
            byte[] bytes = SerializeUtf8(value);
            return Encoding.UTF8.GetString(bytes);
        }

        public static T DeserializeUtf8<T>(byte[] bytes, int offset, int count) where T : class
        {
            if (bytes == null || count <= 0) return null;
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
            using (MemoryStream ms = new MemoryStream(bytes, offset, count, false))
            {
                return ser.ReadObject(ms) as T;
            }
        }

        public static T DeserializeString<T>(string json) where T : class
        {
            if (string.IsNullOrEmpty(json)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            return DeserializeUtf8<T>(bytes, 0, bytes.Length);
        }
    }

    internal static class IpcNative
    {
        public const uint PAGE_READWRITE = 0x04;
        public const uint FILE_MAP_WRITE = 0x0002;
        public const uint FILE_MAP_READ = 0x0004;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const int STILL_ACTIVE = 259;
        public const int ERROR_ACCESS_DENIED = 5;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileMappingW(
            IntPtr hFile, IntPtr lpAttributes, uint flProtect,
            uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr OpenFileMappingW(
            uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(
            IntPtr hFileMappingObject, uint dwDesiredAccess,
            uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(
            uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        public static bool IsProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return err == ERROR_ACCESS_DENIED;
            }
            try
            {
                uint code;
                if (!GetExitCodeProcess(hProc, out code)) return false;
                return code == STILL_ACTIVE;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }
    }

    public sealed class JsonSnapshotPublisher<T> : IDisposable where T : class
    {
        private const int FormatVersion = 1;
        private const int HeaderSize = 32;
        private const int MapSize = 16384;
        private const int MaxPayloadSize = MapSize - HeaderSize;

        private readonly object _lock = new object();
        private readonly int _magic;
        private readonly int _pid;
        private IntPtr _hMap = IntPtr.Zero;
        private IntPtr _pView = IntPtr.Zero;
        private int _sequence;
        private bool _disposed;

        public JsonSnapshotPublisher(string mapName, int magic)
        {
            _magic = magic;
            _pid = Process.GetCurrentProcess().Id;

            IntPtr sdPtr;
            IntPtr saPtr = IpcSecurityHelper.AllocateCrossIntegritySecurityAttributes(out sdPtr);
            try
            {
                _hMap = IpcNative.CreateFileMappingW(new IntPtr(-1), saPtr, IpcNative.PAGE_READWRITE, 0, (uint)MapSize, mapName);
                if (_hMap == IntPtr.Zero && saPtr != IntPtr.Zero)
                {
                    _hMap = IpcNative.CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, IpcNative.PAGE_READWRITE, 0, (uint)MapSize, mapName);
                }
                if (_hMap != IntPtr.Zero)
                {
                    _pView = IpcNative.MapViewOfFile(_hMap, IpcNative.FILE_MAP_WRITE, 0, 0, new UIntPtr((uint)MapSize));
                    if (_pView == IntPtr.Zero)
                    {
                        IpcNative.CloseHandle(_hMap);
                        _hMap = IntPtr.Zero;
                    }
                }
            }
            catch { }
            finally
            {
                IpcSecurityHelper.FreeSecurityAttributes(saPtr, sdPtr);
            }
        }

        public void Publish(T snapshot)
        {
            if (snapshot == null) return;
            lock (_lock)
            {
                if (_disposed || _pView == IntPtr.Zero) return;
                try
                {
                    byte[] payload = IpcJson.SerializeUtf8(snapshot);
                    if (payload.Length > MaxPayloadSize) return;

                    Marshal.Copy(payload, 0, new IntPtr(_pView.ToInt64() + HeaderSize), payload.Length);
                    Thread.MemoryBarrier();

                    _sequence++;
                    Marshal.WriteInt32(_pView, 0, _magic);
                    Marshal.WriteInt32(_pView, 4, FormatVersion);
                    Marshal.WriteInt32(_pView, 12, _pid);
                    Marshal.WriteInt32(_pView, 16, payload.Length);
                    Marshal.WriteInt32(_pView, 20, 0);
                    Marshal.WriteInt64(_pView, 24, DateTime.UtcNow.Ticks);
                    Thread.MemoryBarrier();
                    Marshal.WriteInt32(_pView, 8, _sequence);
                }
                catch { }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_pView != IntPtr.Zero)
                {
                    try { Marshal.WriteInt32(_pView, 0, 0); } catch { }
                    try { IpcNative.UnmapViewOfFile(_pView); } catch { }
                    _pView = IntPtr.Zero;
                }
                if (_hMap != IntPtr.Zero)
                {
                    try { IpcNative.CloseHandle(_hMap); } catch { }
                    _hMap = IntPtr.Zero;
                }
            }
        }
    }

    public sealed class JsonSnapshotReader<T> : IDisposable where T : class
    {
        private const int HeaderSize = 32;
        private const int MapSize = 16384;
        private const int MaxPayloadSize = MapSize - HeaderSize;

        private readonly string _mapName;
        private readonly int _expectedMagic;
        private readonly byte[] _buffer = new byte[MaxPayloadSize];

        private IntPtr _hMap = IntPtr.Zero;
        private IntPtr _pView = IntPtr.Zero;
        private bool _hasOpenAttempt;
        private int _lastOpenAttemptTick;
        private bool _hasPidCheck;
        private int _lastPidCheckTick;
        private int _lastPid = -1;
        private int _lastSeq = -1;
        private T _cached;
        private bool _disposed;

        public bool IsConnected { get; private set; }
        public int RemotePid { get { return _lastPid; } }
        public DateTime LastPublishedUtc { get; private set; }

        public JsonSnapshotReader(string mapName, int expectedMagic)
        {
            _mapName = mapName;
            _expectedMagic = expectedMagic;
        }

        public void ResetBackoff()
        {
            _hasOpenAttempt = false;
        }

        private void EnsureMapped()
        {
            if (_pView != IntPtr.Zero || _disposed) return;

            int now = Environment.TickCount;
            if (_hasOpenAttempt && unchecked((uint)(now - _lastOpenAttemptTick)) < 1200u)
            {
                return;
            }
            _hasOpenAttempt = true;
            _lastOpenAttemptTick = now;

            try
            {
                IntPtr hMap = IpcNative.OpenFileMappingW(IpcNative.FILE_MAP_READ, false, _mapName);
                if (hMap == IntPtr.Zero) return;

                IntPtr pView = IpcNative.MapViewOfFile(hMap, IpcNative.FILE_MAP_READ, 0, 0, new UIntPtr((uint)MapSize));
                if (pView == IntPtr.Zero)
                {
                    IpcNative.CloseHandle(hMap);
                    return;
                }

                _hMap = hMap;
                _pView = pView;
            }
            catch { }
        }

        private void CloseMapping()
        {
            if (_pView != IntPtr.Zero)
            {
                try { IpcNative.UnmapViewOfFile(_pView); } catch { }
                _pView = IntPtr.Zero;
            }
            if (_hMap != IntPtr.Zero)
            {
                try { IpcNative.CloseHandle(_hMap); } catch { }
                _hMap = IntPtr.Zero;
            }
            IsConnected = false;
            _lastSeq = -1;
            _lastPid = -1;
            _hasPidCheck = false;
            _cached = null;
        }

        public T Read()
        {
            if (_disposed) return null;
            EnsureMapped();
            if (_pView == IntPtr.Zero)
            {
                IsConnected = false;
                return null;
            }

            try
            {
                int magic = Marshal.ReadInt32(_pView, 0);
                int ver = Marshal.ReadInt32(_pView, 4);
                if (magic != _expectedMagic || ver < 1)
                {
                    CloseMapping();
                    return null;
                }

                int seq1 = Marshal.ReadInt32(_pView, 8);
                Thread.MemoryBarrier();
                int pid = Marshal.ReadInt32(_pView, 12);
                int len = Marshal.ReadInt32(_pView, 16);
                long ticks = Marshal.ReadInt64(_pView, 24);

                if (pid <= 0 || len <= 0 || len > MaxPayloadSize)
                {
                    CloseMapping();
                    return null;
                }

                int now = Environment.TickCount;
                if (!_hasPidCheck || pid != _lastPid || unchecked((uint)(now - _lastPidCheckTick)) >= 2500u)
                {
                    _hasPidCheck = true;
                    _lastPidCheckTick = now;
                    if (!IpcNative.IsProcessAlive(pid))
                    {
                        CloseMapping();
                        return null;
                    }
                }

                if (_cached == null || seq1 != _lastSeq || pid != _lastPid)
                {
                    Marshal.Copy(new IntPtr(_pView.ToInt64() + HeaderSize), _buffer, 0, len);
                    Thread.MemoryBarrier();
                    int seq2 = Marshal.ReadInt32(_pView, 8);
                    if (seq2 == seq1)
                    {
                        T parsed = IpcJson.DeserializeUtf8<T>(_buffer, 0, len);
                        if (parsed != null)
                        {
                            _cached = parsed;
                            _lastSeq = seq1;
                            _lastPid = pid;
                            if (ticks > 0)
                            {
                                LastPublishedUtc = new DateTime(ticks, DateTimeKind.Utc);
                            }
                        }
                    }
                }

                IsConnected = (_cached != null);
                return _cached;
            }
            catch
            {
                CloseMapping();
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CloseMapping();
        }
    }

    public sealed class IpcCommandServer : IDisposable
    {
        private const uint PIPE_ACCESS_DUPLEX = 0x00000003;
        private const uint PIPE_TYPE_MESSAGE = 0x00000004;
        private const uint PIPE_READMODE_MESSAGE = 0x00000002;
        private const uint PIPE_WAIT = 0x00000000;
        private const uint PIPE_UNLIMITED_INSTANCES = 255;
        private const int ERROR_PIPE_CONNECTED = 535;
        private const string StopSentinel = "__ipc_stop__";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateNamedPipeW(
            string lpName,
            uint dwOpenMode,
            uint dwPipeMode,
            uint nMaxInstances,
            uint nOutBufferSize,
            uint nInBufferSize,
            uint nDefaultTimeOut,
            IntPtr lpSecurityAttributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ConnectNamedPipe(IntPtr hNamedPipe, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DisconnectNamedPipe(IntPtr hNamedPipe);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadFile(
            IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead,
            out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WriteFile(
            IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite,
            out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushFileBuffers(IntPtr hFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        private readonly string _pipeName;
        private readonly string _fullPipePath;
        private readonly Func<string, string> _handler;
        private readonly Thread _thread;
        private volatile bool _stopRequested;
        private bool _disposed;

        public IpcCommandServer(string pipeName, Func<string, string> handler)
        {
            _pipeName = pipeName;
            _fullPipePath = @"\\.\pipe\" + pipeName;
            _handler = handler;

            _thread = new Thread(ServerLoop);
            _thread.IsBackground = true;
            _thread.Name = "IpcPipe_" + pipeName;
            _thread.Start();
        }

        private void ServerLoop()
        {
            byte[] inBuf = new byte[8192];
            while (!_stopRequested)
            {
                IntPtr hPipe = CreatePipeInstance();
                if (hPipe == InvalidHandle || hPipe == IntPtr.Zero)
                {
                    Thread.Sleep(250);
                    continue;
                }

                try
                {
                    bool connected = ConnectNamedPipe(hPipe, IntPtr.Zero);
                    if (!connected)
                    {
                        int err = Marshal.GetLastWin32Error();
                        connected = (err == ERROR_PIPE_CONNECTED);
                    }

                    if (!connected || _stopRequested)
                    {
                        continue;
                    }

                    uint bytesRead;
                    if (ReadFile(hPipe, inBuf, (uint)inBuf.Length, out bytesRead, IntPtr.Zero) && bytesRead > 0)
                    {
                        string cmd = Encoding.UTF8.GetString(inBuf, 0, (int)bytesRead).Trim();
                        if (string.Equals(cmd, StopSentinel, StringComparison.Ordinal))
                        {
                            WriteReply(hPipe, "BYE");
                            break;
                        }

                        string reply = "OK";
                        if (_handler != null)
                        {
                            try
                            {
                                reply = _handler(cmd) ?? "OK";
                            }
                            catch (Exception ex)
                            {
                                reply = "ERR:" + ex.Message;
                            }
                        }
                        WriteReply(hPipe, reply);
                    }
                }
                catch { }
                finally
                {
                    try { FlushFileBuffers(hPipe); } catch { }
                    try { DisconnectNamedPipe(hPipe); } catch { }
                    try { CloseHandle(hPipe); } catch { }
                }
            }
        }

        private IntPtr CreatePipeInstance()
        {
            IntPtr sdPtr;
            IntPtr saPtr = IpcSecurityHelper.AllocateCrossIntegritySecurityAttributes(out sdPtr);
            try
            {
                IntPtr h = CreateNamedPipeW(
                    _fullPipePath,
                    PIPE_ACCESS_DUPLEX,
                    PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT,
                    PIPE_UNLIMITED_INSTANCES,
                    8192,
                    8192,
                    250,
                    saPtr);
                if (h == InvalidHandle && saPtr != IntPtr.Zero)
                {
                    h = CreateNamedPipeW(
                        _fullPipePath,
                        PIPE_ACCESS_DUPLEX,
                        PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT,
                        PIPE_UNLIMITED_INSTANCES,
                        8192,
                        8192,
                        250,
                        IntPtr.Zero);
                }
                return h;
            }
            finally
            {
                IpcSecurityHelper.FreeSecurityAttributes(saPtr, sdPtr);
            }
        }

        private static void WriteReply(IntPtr hPipe, string reply)
        {
            byte[] outBytes = Encoding.UTF8.GetBytes(reply ?? "OK");
            uint written;
            WriteFile(hPipe, outBytes, (uint)outBytes.Length, out written, IntPtr.Zero);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopRequested = true;
            try
            {
                IpcCommandClient.Send(_pipeName, StopSentinel, 80);
            }
            catch { }
        }
    }

    public static class IpcCommandClient
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CallNamedPipeW(
            string lpNamedPipeName,
            byte[] lpInBuffer,
            uint nInBufferSize,
            byte[] lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesRead,
            uint nTimeOut);

        public static string Send(string pipeName, string command, int timeoutMs)
        {
            if (string.IsNullOrEmpty(pipeName) || string.IsNullOrEmpty(command)) return null;
            try
            {
                byte[] req = Encoding.UTF8.GetBytes(command);
                byte[] resp = new byte[4096];
                uint bytesRead;
                bool ok = CallNamedPipeW(
                    @"\\.\pipe\" + pipeName,
                    req,
                    (uint)req.Length,
                    resp,
                    (uint)resp.Length,
                    out bytesRead,
                    (uint)Math.Max(20, timeoutMs));
                if (!ok) return null;
                return bytesRead > 0 ? Encoding.UTF8.GetString(resp, 0, (int)bytesRead).Trim() : "OK";
            }
            catch
            {
                return null;
            }
        }

        public static void SendAsync(string pipeName, string command, int timeoutMs)
        {
            string p = pipeName;
            string c = command;
            int t = timeoutMs;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                Send(p, c, t);
            });
        }
    }

    public static class ControlCenterBridgeUtil
    {
        public static bool IsControlCenterAlive()
        {
            try
            {
                using (Mutex m = Mutex.OpenExisting(IpcConstants.ControlCenterAliveMutex))
                {
                    if (m != null) return true;
                }
            }
            catch { }

            return string.Equals(
                IpcCommandClient.Send(IpcConstants.ControlCenterPipe, "ping", 60),
                "PONG",
                StringComparison.Ordinal);
        }

        public static void RelayNotification(string source, string level, string title, string message)
        {
            NotificationRelayDto dto = new NotificationRelayDto
            {
                Source = source ?? "",
                Level = level ?? "info",
                Title = title ?? "",
                Message = message ?? ""
            };
            try
            {
                string payload = "notify " + IpcJson.SerializeString(dto);
                IpcCommandClient.SendAsync(IpcConstants.ControlCenterPipe, payload, 200);
            }
            catch { }
        }

        public static void ShowControlCenter()
        {
            IpcCommandClient.SendAsync(IpcConstants.ControlCenterPipe, "show_popover", 250);
        }
    }
}
