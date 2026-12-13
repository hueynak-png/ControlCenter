using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MiniScreen
{
    public sealed class PowerModeLiveClient : IDisposable
    {
        private const string MapName = "Local\\PowerModeSwitcher_LiveState_v1";
        private const string ApplyEventName = "Local\\PowerModeSwitcher_ApplyMode_Event";
        private const int MagicValue = 0x504D5331; // "PMS1"
        private const uint FILE_MAP_READ = 0x0004;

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

        private IntPtr _hMap = IntPtr.Zero;
        private IntPtr _pView = IntPtr.Zero;
        private int _lastOpenAttemptTick;
        private bool _hasOpenAttempt;
        private bool _disposed;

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

                IntPtr pView = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, new UIntPtr(64));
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
        }

        public void Sample(HardwareSnapshot snap)
        {
            snap.PmsLiveConnected = false;
            snap.PmsImeEnglishLocked = false;
            snap.PmsWinKeyGuarded = false;
            snap.PmsMonitorFpsActive = false;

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

                int flags = Marshal.ReadInt32(_pView, 8);
                snap.PmsLiveConnected = true;
                snap.PmsImeEnglishLocked = (flags & 2) != 0;
                snap.PmsWinKeyGuarded = (flags & 4) != 0;
                snap.PmsMonitorFpsActive = (flags & 8) != 0;
            }
            catch
            {
                CloseMapping();
            }
        }

        public static bool TrySwitchPowerMode(string modeId, string powerModeConfigPath)
        {
            if (string.IsNullOrEmpty(modeId)) return false;

            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ApplyEventName))
                {
                    string signalPath = Path.Combine(Path.GetTempPath(), "PowerModeSwitcher_cli_apply.txt");
                    File.WriteAllText(signalPath, modeId, Encoding.UTF8);
                    ev.Set();
                    return true;
                }
            }
            catch { }

            try
            {
                string cfgRel = string.IsNullOrEmpty(powerModeConfigPath) ? @"..\modes.json" : powerModeConfigPath;
                string cfgFull = Path.IsPathRooted(cfgRel)
                    ? cfgRel
                    : Path.GetFullPath(Path.Combine(ConfigStore.BaseDir, cfgRel));
                string exeDir = Path.GetDirectoryName(cfgFull);
                if (!string.IsNullOrEmpty(exeDir))
                {
                    string exePath = Path.Combine(exeDir, "PowerModeSwitcher.exe");
                    if (File.Exists(exePath))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = exePath;
                        psi.Arguments = "--apply \"" + modeId.Replace("\"", "") + "\"";
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        using (Process p = Process.Start(psi))
                        {
                            if (p != null) p.WaitForExit(3000);
                        }
                        return true;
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
            CloseMapping();
        }
    }
}
