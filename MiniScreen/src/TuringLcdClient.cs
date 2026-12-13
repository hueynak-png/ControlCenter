using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MiniScreen
{
    public sealed unsafe class TuringLcdClient : IDisposable
    {
        private const int CMD_RESET = 101;
        private const int CMD_CLEAR = 102;
        private const int CMD_TO_BLACK = 103;
        private const int CMD_SCREEN_OFF = 108;
        private const int CMD_SCREEN_ON = 109;
        private const int CMD_SET_BRIGHTNESS = 110;
        private const int CMD_SET_ORIENTATION = 121;
        private const int CMD_DISPLAY_BITMAP = 197;

        private const int TILE_W = 40;
        private const int TILE_H = 32;
        private const int MAX_FRAME_BYTES = 480 * 320 * 2;

        private readonly byte[] _currFrame = new byte[MAX_FRAME_BYTES];
        private readonly byte[] _prevFrame = new byte[MAX_FRAME_BYTES];
        private readonly byte[] _stripBuf = new byte[MAX_FRAME_BYTES];
        private readonly byte[] _cmd6 = new byte[6];
        private readonly byte[] _cmd16 = new byte[16];
        private readonly bool[] _dirtyTiles = new bool[256];
        private readonly object _ioLock = new object();

        private SerialPort _port;
        private bool _hasPrevFrame;
        private long _lastReconnectAttemptTick;
        private bool _disposed;

        public string ActivePortName { get; private set; }
        public bool IsConnected { get { return _port != null && _port.IsOpen; } }
        public bool IsScreenOn { get; private set; }
        public string LastError { get; private set; }

        public TuringLcdClient()
        {
            ActivePortName = "";
            IsScreenOn = true;
            LastError = "";
        }

        public static string DetectComPort(string configuredPort)
        {
            if (!string.IsNullOrEmpty(configuredPort) &&
                !string.Equals(configuredPort, "AUTO", StringComparison.OrdinalIgnoreCase))
            {
                return configuredPort.Trim().ToUpperInvariant();
            }

            try
            {
                using (RegistryKey usbRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_1A86&PID_5722", false))
                {
                    if (usbRoot != null)
                    {
                        string[] instances = usbRoot.GetSubKeyNames();
                        for (int i = 0; i < instances.Length; i++)
                        {
                            using (RegistryKey devParams = usbRoot.OpenSubKey(instances[i] + @"\Device Parameters", false))
                            {
                                if (devParams != null)
                                {
                                    object portObj = devParams.GetValue("PortName");
                                    if (portObj != null)
                                    {
                                        string port = portObj.ToString().Trim();
                                        if (port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                                        {
                                            return port.ToUpperInvariant();
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            string[] available = SerialPort.GetPortNames();
            for (int i = 0; i < available.Length; i++)
            {
                if (string.Equals(available[i], "COM3", StringComparison.OrdinalIgnoreCase))
                {
                    return "COM3";
                }
            }
            return available.Length > 0 ? available[0] : "COM3";
        }

        public static int ResolveOrientationCode(string orientation)
        {
            if (string.Equals(orientation, "landscape_flipped", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(orientation, "portrait", StringComparison.OrdinalIgnoreCase)) return 0;
            return 2; // landscape
        }

        public static void ResolveDimensions(string orientation, out int width, out int height)
        {
            if (string.Equals(orientation, "portrait", StringComparison.OrdinalIgnoreCase))
            {
                width = 320;
                height = 480;
            }
            else
            {
                width = 480;
                height = 320;
            }
        }

        public bool EnsureConnected(string configuredPort, string orientation, int brightnessPct, bool forceAttempt)
        {
            lock (_ioLock)
            {
                if (_disposed) return false;
                if (_port != null && _port.IsOpen) return true;

                long now = Environment.TickCount;
                if (!forceAttempt && _lastReconnectAttemptTick != 0 &&
                    unchecked((uint)((int)now - (int)_lastReconnectAttemptTick)) < 3000)
                {
                    return false;
                }
                _lastReconnectAttemptTick = now;

                ClosePortInternal();

                string portName = DetectComPort(configuredPort);
                try
                {
                    SerialPort sp = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One);
                    sp.DtrEnable = true;
                    sp.RtsEnable = true;
                    sp.WriteTimeout = 1500;
                    sp.ReadTimeout = 400;
                    sp.Open();
                    sp.DiscardInBuffer();
                    sp.DiscardOutBuffer();

                    _port = sp;
                    ActivePortName = portName;
                    LastError = "";
                    _hasPrevFrame = false;

                    InitializeDeviceInternal(orientation, brightnessPct);
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    ClosePortInternal();
                    return false;
                }
            }
        }

        private void InitializeDeviceInternal(string orientation, int brightnessPct)
        {
            // Hello wakeup (6 x 0x45)
            for (int i = 0; i < 6; i++) _cmd6[i] = 0x45;
            _port.Write(_cmd6, 0, 6);
            Thread.Sleep(50);
            if (_port.BytesToRead > 0) _port.DiscardInBuffer();

            if (IsScreenOn)
            {
                SendCmd6Internal(CMD_SCREEN_ON, 0, 0, 0, 0);
            }
            else
            {
                SendCmd6Internal(CMD_SCREEN_OFF, 0, 0, 0, 0);
            }
            Thread.Sleep(20);
            ApplyBrightnessInternal(brightnessPct);
            Thread.Sleep(20);
            ApplyOrientationInternal(orientation);
            Thread.Sleep(30);
        }

        public void Reconnect(string configuredPort, string orientation, int brightnessPct)
        {
            lock (_ioLock)
            {
                ClosePortInternal();
                _hasPrevFrame = false;
            }
            EnsureConnected(configuredPort, orientation, brightnessPct, true);
        }

        public void SetScreenPower(bool on, int brightnessPct)
        {
            lock (_ioLock)
            {
                IsScreenOn = on;
                if (_port == null || !_port.IsOpen) return;
                try
                {
                    SendCmd6Internal(on ? CMD_SCREEN_ON : CMD_SCREEN_OFF, 0, 0, 0, 0);
                    if (on)
                    {
                        ApplyBrightnessInternal(brightnessPct);
                        _hasPrevFrame = false;
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    ClosePortInternal();
                }
            }
        }

        public void SetBrightness(int brightnessPct)
        {
            lock (_ioLock)
            {
                if (_port == null || !_port.IsOpen) return;
                try
                {
                    ApplyBrightnessInternal(brightnessPct);
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    ClosePortInternal();
                }
            }
        }

        public void SetOrientation(string orientation)
        {
            lock (_ioLock)
            {
                _hasPrevFrame = false;
                if (_port == null || !_port.IsOpen) return;
                try
                {
                    ApplyOrientationInternal(orientation);
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    ClosePortInternal();
                }
            }
        }

        public void InvalidateFrameCache()
        {
            lock (_ioLock)
            {
                _hasPrevFrame = false;
            }
        }

        private void ApplyBrightnessInternal(int brightnessPct)
        {
            int clamped = Math.Max(0, Math.Min(100, brightnessPct));
            int absLevel = 255 - (int)Math.Round(clamped * 2.55);
            if (absLevel < 0) absLevel = 0;
            if (absLevel > 255) absLevel = 255;
            SendCmd6Internal(CMD_SET_BRIGHTNESS, absLevel, 0, 0, 0);
        }

        private void ApplyOrientationInternal(string orientation)
        {
            int w, h;
            ResolveDimensions(orientation, out w, out h);
            int code = ResolveOrientationCode(orientation);

            FillCmd6(_cmd16, CMD_SET_ORIENTATION, 0, 0, 0, 0);
            _cmd16[6] = (byte)(code + 100);
            _cmd16[7] = (byte)(w >> 8);
            _cmd16[8] = (byte)(w & 255);
            _cmd16[9] = (byte)(h >> 8);
            _cmd16[10] = (byte)(h & 255);
            for (int i = 11; i < 16; i++) _cmd16[i] = 0;

            _port.Write(_cmd16, 0, 16);
        }

        private static void FillCmd6(byte[] buf, int cmd, int x, int y, int ex, int ey)
        {
            buf[0] = (byte)(x >> 2);
            buf[1] = (byte)(((x & 3) << 6) + (y >> 4));
            buf[2] = (byte)(((y & 15) << 4) + (ex >> 6));
            buf[3] = (byte)(((ex & 63) << 2) + (ey >> 8));
            buf[4] = (byte)(ey & 255);
            buf[5] = (byte)cmd;
        }

        private void SendCmd6Internal(int cmd, int x, int y, int ex, int ey)
        {
            FillCmd6(_cmd6, cmd, x, y, ex, ey);
            _port.Write(_cmd6, 0, 6);
        }

        private void WriteChunkedInternal(byte[] buf, int totalBytes)
        {
            int offset = 0;
            while (offset < totalBytes)
            {
                int count = Math.Min(4096, totalBytes - offset);
                _port.Write(buf, offset, count);
                offset += count;
            }
        }

        public bool PushFrame(Bitmap bmp, bool forceFull)
        {
            if (bmp == null) return false;
            lock (_ioLock)
            {
                if (_disposed || _port == null || !_port.IsOpen || !IsScreenOn) return false;

                int w = bmp.Width;
                int h = bmp.Height;
                if (w * h * 2 > MAX_FRAME_BYTES) return false;

                // Convert ARGB32 Bitmap to pre-allocated RGB565 little-endian buffer
                Rectangle rect = new Rectangle(0, 0, w, h);
                BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    fixed (byte* dstBase = _currFrame)
                    {
                        byte* srcBase = (byte*)bd.Scan0.ToPointer();
                        int stride = bd.Stride;
                        for (int y = 0; y < h; y++)
                        {
                            uint* srcRow = (uint*)(srcBase + y * stride);
                            ushort* dstRow = (ushort*)(dstBase + y * w * 2);
                            for (int x = 0; x < w; x++)
                            {
                                uint argb = srcRow[x];
                                uint r = (argb >> 16) & 0xFF;
                                uint g = (argb >> 8) & 0xFF;
                                uint b = argb & 0xFF;
                                dstRow[x] = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                            }
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(bd);
                }

                try
                {
                    if (forceFull || !_hasPrevFrame)
                    {
                        SendCmd6Internal(CMD_DISPLAY_BITMAP, 0, 0, w - 1, h - 1);
                        WriteChunkedInternal(_currFrame, w * h * 2);
                        Buffer.BlockCopy(_currFrame, 0, _prevFrame, 0, w * h * 2);
                        _hasPrevFrame = true;
                        return true;
                    }

                    int cols = w / TILE_W;
                    int rows = h / TILE_H;
                    int rowBytes = w * 2;
                    int tileRowUlongs = (TILE_W * 2) / 8; // 80 bytes = 10 ulongs
                    int totalTiles = rows * cols;
                    int dirtyCount = 0;

                    fixed (byte* currPtr = _currFrame)
                    fixed (byte* prevPtr = _prevFrame)
                    {
                        for (int ty = 0; ty < rows; ty++)
                        {
                            int y0 = ty * TILE_H;
                            int rowBaseIdx = ty * cols;
                            for (int tx = 0; tx < cols; tx++)
                            {
                                bool changed = false;
                                int xByteOff = tx * TILE_W * 2;
                                for (int dy = 0; dy < TILE_H; dy++)
                                {
                                    int lineOff = (y0 + dy) * rowBytes + xByteOff;
                                    ulong* cU = (ulong*)(currPtr + lineOff);
                                    ulong* pU = (ulong*)(prevPtr + lineOff);
                                    for (int u = 0; u < tileRowUlongs; u++)
                                    {
                                        if (cU[u] != pU[u])
                                        {
                                            changed = true;
                                            break;
                                        }
                                    }
                                    if (changed) break;
                                }
                                _dirtyTiles[rowBaseIdx + tx] = changed;
                                if (changed) dirtyCount++;
                            }
                        }
                    }

                    if (dirtyCount == 0)
                    {
                        return true;
                    }

                    if (dirtyCount * 100 >= totalTiles * 65)
                    {
                        SendCmd6Internal(CMD_DISPLAY_BITMAP, 0, 0, w - 1, h - 1);
                        WriteChunkedInternal(_currFrame, w * h * 2);
                        Buffer.BlockCopy(_currFrame, 0, _prevFrame, 0, w * h * 2);
                        return true;
                    }

                    for (int ty = 0; ty < rows; ty++)
                    {
                        int y0 = ty * TILE_H;
                        int rowBaseIdx = ty * cols;
                        int c = 0;
                        while (c < cols)
                        {
                            if (!_dirtyTiles[rowBaseIdx + c]) { c++; continue; }
                            int cStart = c;
                            while (c < cols && _dirtyTiles[rowBaseIdx + c]) c++;
                            int cEnd = c - 1;

                            int rx = cStart * TILE_W;
                            int rw = (cEnd - cStart + 1) * TILE_W;
                            int stripRowBytes = rw * 2;

                            for (int dy = 0; dy < TILE_H; dy++)
                            {
                                int srcOff = (y0 + dy) * rowBytes + rx * 2;
                                int dstOff = dy * stripRowBytes;
                                Buffer.BlockCopy(_currFrame, srcOff, _stripBuf, dstOff, stripRowBytes);
                            }

                            SendCmd6Internal(CMD_DISPLAY_BITMAP, rx, y0, rx + rw - 1, y0 + TILE_H - 1);
                            WriteChunkedInternal(_stripBuf, stripRowBytes * TILE_H);
                        }
                    }

                    Buffer.BlockCopy(_currFrame, 0, _prevFrame, 0, w * h * 2);
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    ClosePortInternal();
                    return false;
                }
            }
        }

        private void ClosePortInternal()
        {
            if (_port != null)
            {
                try
                {
                    if (_port.IsOpen) _port.Close();
                }
                catch { }
                try { _port.Dispose(); } catch { }
                _port = null;
            }
        }

        public void CloseOnSuspend()
        {
            lock (_ioLock)
            {
                ClosePortInternal();
                _hasPrevFrame = false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_ioLock)
            {
                ClosePortInternal();
            }
        }
    }
}
