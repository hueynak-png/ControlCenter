using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PowerModeSwitcher
{
    public sealed class LiveStatePublisher : IDisposable
    {
        private const string MapName = "Local\\PowerModeSwitcher_LiveState_v1";
        private const int MagicValue = 0x504D5331; // "PMS1"
        private const int FormatVersion = 1;
        private const int MapSize = 64;
        private const uint PAGE_READWRITE = 0x04;
        private const uint FILE_MAP_WRITE = 0x0002;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileMappingW(
            IntPtr hFile, IntPtr lpAttributes, uint flProtect,
            uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(
            IntPtr hFileMappingObject, uint dwDesiredAccess,
            uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly object _lock = new object();
        private readonly int _pid;
        private IntPtr _hMap = IntPtr.Zero;
        private IntPtr _pView = IntPtr.Zero;
        private int _sequence;
        private bool _disposed;

        public LiveStatePublisher()
        {
            _pid = Process.GetCurrentProcess().Id;
            try
            {
                _hMap = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, PAGE_READWRITE, 0, MapSize, MapName);
                if (_hMap != IntPtr.Zero)
                {
                    _pView = MapViewOfFile(_hMap, FILE_MAP_WRITE, 0, 0, new UIntPtr(MapSize));
                    if (_pView == IntPtr.Zero)
                    {
                        CloseHandle(_hMap);
                        _hMap = IntPtr.Zero;
                    }
                }
            }
            catch { }
        }

        public void Publish(bool boostActive, bool imeLocked, bool winKeyGuarded, bool monitorFpsActive, int refreshRateHz)
        {
            lock (_lock)
            {
                if (_disposed || _pView == IntPtr.Zero) return;
                int flags = 0;
                if (boostActive) flags |= 1;
                if (imeLocked) flags |= 2;
                if (winKeyGuarded) flags |= 4;
                if (monitorFpsActive) flags |= 8;

                _sequence++;
                try
                {
                    Marshal.WriteInt32(_pView, 0, MagicValue);
                    Marshal.WriteInt32(_pView, 4, FormatVersion);
                    Marshal.WriteInt32(_pView, 8, flags);
                    Marshal.WriteInt32(_pView, 12, refreshRateHz);
                    Marshal.WriteInt32(_pView, 16, _sequence);
                    Marshal.WriteInt32(_pView, 20, _pid);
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
                    try { UnmapViewOfFile(_pView); } catch { }
                    _pView = IntPtr.Zero;
                }
                if (_hMap != IntPtr.Zero)
                {
                    try { CloseHandle(_hMap); } catch { }
                    _hMap = IntPtr.Zero;
                }
            }
        }
    }
}
