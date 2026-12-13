using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MiniScreen
{
    public sealed class NvidiaNvmlSensor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlUtilization
        {
            public uint gpu;
            public uint memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlMemory
        {
            public ulong total;
            public ulong free;
            public ulong used;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlInit_v2();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlShutdown();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMilliWatts);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speedPercent);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetClockInfo(IntPtr device, uint clockType, out uint clockMHz);

        private IntPtr _device;
        private bool _initialized;
        private bool _disposed;

        public bool IsAvailable { get { return _initialized; } }
        public string GpuName { get; private set; }

        public NvidiaNvmlSensor()
        {
            GpuName = "NVIDIA GPU";
            TryInitialize();
        }

        private void TryInitialize()
        {
            try
            {
                string sysNvml = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll");
                if (!File.Exists(sysNvml) && LoadLibrary("nvml.dll") == IntPtr.Zero)
                {
                    return;
                }

                if (nvmlInit_v2() != 0) return;
                if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0 || _device == IntPtr.Zero)
                {
                    nvmlShutdown();
                    return;
                }

                byte[] nameBuf = new byte[96];
                if (nvmlDeviceGetName(_device, nameBuf, (uint)nameBuf.Length) == 0)
                {
                    int len = Array.IndexOf<byte>(nameBuf, 0);
                    if (len < 0) len = nameBuf.Length;
                    string raw = System.Text.Encoding.ASCII.GetString(nameBuf, 0, len).Trim();
                    if (raw.Length > 0)
                    {
                        GpuName = raw.Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", "").Trim();
                    }
                }

                _initialized = true;
            }
            catch
            {
                _initialized = false;
            }
        }

        public bool Sample(HardwareSnapshot snap)
        {
            if (!_initialized || _disposed) return false;

            uint temp, powerMw, fan, clk;
            NvmlUtilization util;
            NvmlMemory mem;

            if (nvmlDeviceGetTemperature(_device, 0, out temp) == 0)
            {
                snap.GpuTempC = temp;
            }
            if (nvmlDeviceGetUtilizationRates(_device, out util) == 0)
            {
                snap.GpuLoadPct = util.gpu;
            }
            if (nvmlDeviceGetMemoryInfo(_device, out mem) == 0 && mem.total > 0)
            {
                snap.GpuVramUsedGB = (float)(mem.used / (1024.0 * 1024.0 * 1024.0));
                snap.GpuVramTotalGB = (float)(mem.total / (1024.0 * 1024.0 * 1024.0));
            }
            if (nvmlDeviceGetPowerUsage(_device, out powerMw) == 0)
            {
                snap.GpuPowerW = powerMw / 1000.0f;
            }
            if (nvmlDeviceGetFanSpeed(_device, out fan) == 0)
            {
                snap.GpuFanPct = fan;
            }
            if (nvmlDeviceGetClockInfo(_device, 0, out clk) == 0)
            {
                snap.GpuClockMHz = clk;
            }

            snap.GpuAvailable = true;
            snap.GpuName = GpuName;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_initialized)
            {
                try { nvmlShutdown(); } catch { }
                _initialized = false;
            }
        }
    }
}
