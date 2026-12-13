using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MiniScreen
{
    public sealed class BatteryLiveClient : IDisposable
    {
        private const string MapName = "Local\\BatteryHub_LiveState_v1";
        private const string ShowEventName = "Local\\BatteryHub_ShowPopover_Event";
        private const int MagicValue = 0x42485542; // "BHUB"
        private const int MapSize = 128;
        private const uint FILE_MAP_READ = 0x0004;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int STILL_ACTIVE = 259;
        private const int ERROR_ACCESS_DENIED = 5;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenFileMappingW(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        private IntPtr _hMap = IntPtr.Zero;
        private IntPtr _pView = IntPtr.Zero;
        private int _lastOpenAttemptTick;
        private bool _hasOpenAttempt;
        private bool _disposed;

        private readonly byte[] _nameBuf = new byte[60];
        private int _lastSeq = -1;
        private int _lastPid = -1;
        private string _cachedName = "";
        private int _lastPidCheckTick;
        private bool _hasPidCheck;

        private void EnsureMapped()
        {
            if (_pView != IntPtr.Zero) return;
            if (_disposed) return;

            int now = Environment.TickCount;
            if (_hasOpenAttempt && unchecked((uint)(now - _lastOpenAttemptTick)) < 2000u)
            {
                return;
            }
            _hasOpenAttempt = true;
            _lastOpenAttemptTick = now;

            try
            {
                IntPtr hMap = OpenFileMappingW(FILE_MAP_READ, false, MapName);
                if (hMap == IntPtr.Zero) return;

                IntPtr pView = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, new UIntPtr(MapSize));
                if (pView == IntPtr.Zero)
                {
                    CloseHandle(hMap);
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
                try { UnmapViewOfFile(_pView); } catch { }
                _pView = IntPtr.Zero;
            }
            if (_hMap != IntPtr.Zero)
            {
                try { CloseHandle(_hMap); } catch { }
                _hMap = IntPtr.Zero;
            }
            _lastSeq = -1;
            _lastPid = -1;
            _cachedName = "";
            _hasPidCheck = false;
        }

        private static bool IsProcessAlive(int pid)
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
                uint exitCode;
                if (!GetExitCodeProcess(hProc, out exitCode)) return false;
                return exitCode == STILL_ACTIVE;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        public void Sample(HardwareSnapshot snap)
        {
            snap.BatteryLiveConnected = false;
            snap.BatteryDeviceCount = 0;
            snap.BatteryLowestPct = -1;
            snap.BatteryAnyLowAlert = false;
            snap.BatteryAnyCharging = false;
            snap.BatteryAnySleeping = false;
            snap.BatteryLowestDeviceName = "";

            EnsureMapped();
            if (_pView == IntPtr.Zero) return;

            try
            {
                int magic = Marshal.ReadInt32(_pView, 0);
                int version = Marshal.ReadInt32(_pView, 4);
                if (magic != MagicValue || version < 1)
                {
                    CloseMapping();
                    return;
                }

                int deviceCount = Marshal.ReadInt32(_pView, 8);
                int lowestPct = Marshal.ReadInt32(_pView, 12);
                int flags = Marshal.ReadInt32(_pView, 16);
                int seq = Marshal.ReadInt32(_pView, 20);
                int pid = Marshal.ReadInt32(_pView, 24);
                int nameLen = Marshal.ReadInt32(_pView, 28);

                if (pid <= 0)
                {
                    CloseMapping();
                    return;
                }

                int now = Environment.TickCount;
                if (!_hasPidCheck || pid != _lastPid || unchecked((uint)(now - _lastPidCheckTick)) >= 2500u)
                {
                    _hasPidCheck = true;
                    _lastPidCheckTick = now;
                    if (!IsProcessAlive(pid))
                    {
                        CloseMapping();
                        return;
                    }
                }

                if (seq != _lastSeq || pid != _lastPid)
                {
                    int clampedLen = nameLen < 0 ? 0 : (nameLen > 60 ? 60 : nameLen);
                    for (int i = 0; i < clampedLen; i++)
                    {
                        _nameBuf[i] = Marshal.ReadByte(_pView, 32 + i);
                    }
                    _cachedName = clampedLen > 0 ? Encoding.UTF8.GetString(_nameBuf, 0, clampedLen) : "";
                    _lastSeq = seq;
                    _lastPid = pid;
                }

                snap.BatteryLiveConnected = true;
                snap.BatteryDeviceCount = deviceCount > 0 ? deviceCount : 0;
                snap.BatteryLowestPct = (lowestPct >= 0 && lowestPct <= 100) ? lowestPct : -1;
                snap.BatteryAnyLowAlert = (flags & 1) != 0;
                snap.BatteryAnyCharging = (flags & 2) != 0;
                snap.BatteryAnySleeping = (flags & 4) != 0;
                snap.BatteryLowestDeviceName = _cachedName ?? "";
            }
            catch
            {
                CloseMapping();
            }
        }

        public static bool TryOpenBatteryHub()
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                {
                    ev.Set();
                    return true;
                }
            }
            catch { }

            try
            {
                string exePath = Path.GetFullPath(Path.Combine(ConfigStore.BaseDir, @"..\BatteryHub\BatteryHub.exe"));
                if (File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                    return true;
                }
            }
            catch { }

            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CloseMapping();
        }
    }
}
