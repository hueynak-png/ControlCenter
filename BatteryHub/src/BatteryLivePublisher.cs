using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace BatteryHub
{
    public sealed class BatteryLivePublisher : IDisposable
    {
        private const string MapName = "Local\\BatteryHub_LiveState_v1";
        private const int MagicValue = 0x42485542; // "BHUB"
        private const int FormatVersion = 1;
        private const int MapSize = 128;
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

        public BatteryLivePublisher()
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

        public void Publish(int deviceCount, int lowestBatteryPct, bool anyLowAlert, bool anyCharging, bool anySleeping, string lowestDeviceName)
        {
            lock (_lock)
            {
                if (_disposed || _pView == IntPtr.Zero) return;

                int flags = 0;
                if (anyLowAlert) flags |= 1;
                if (anyCharging) flags |= 2;
                if (anySleeping) flags |= 4;

                byte[] nameBytes = Encoding.UTF8.GetBytes(lowestDeviceName ?? "");
                int nameLen = Math.Min(60, nameBytes.Length);

                _sequence++;
                try
                {
                    Marshal.WriteInt32(_pView, 0, MagicValue);
                    Marshal.WriteInt32(_pView, 4, FormatVersion);
                    Marshal.WriteInt32(_pView, 8, deviceCount);
                    Marshal.WriteInt32(_pView, 12, lowestBatteryPct);
                    Marshal.WriteInt32(_pView, 16, flags);
                    Marshal.WriteInt32(_pView, 20, _sequence);
                    Marshal.WriteInt32(_pView, 24, _pid);
                    Marshal.WriteInt32(_pView, 28, nameLen);
                    for (int i = 0; i < 60; i++)
                    {
                        Marshal.WriteByte(_pView, 32 + i, i < nameLen ? nameBytes[i] : (byte)0);
                    }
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
