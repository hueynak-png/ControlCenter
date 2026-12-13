using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using Microsoft.Win32;

namespace MiniScreen
{
    /// <summary>
    /// Universal zero-driver hardware telemetry fallback using standard Windows APIs
    /// (Registry, Performance Counters, WDDM GPU Engine/Adapter Memory counters, and ACPI WMI).
    /// Covers Intel CPUs, non-Ryzen-Master AMD CPUs, Intel Arc/iGPUs, and generic WDDM GPUs.
    /// </summary>
    public sealed class GenericHardwareSensor : IDisposable
    {
        private readonly string _cpuName;
        private readonly float _cpuBaseMHz;
        private readonly string _gpuName;
        private readonly float _gpuVramTotalGB;

        private PerformanceCounter _cpuPerfPctCounter;
        private bool _cpuCounterTried;

        private readonly List<PerformanceCounter> _gpuEngine3DCounters = new List<PerformanceCounter>();
        private readonly List<PerformanceCounter> _gpuDedicatedMemCounters = new List<PerformanceCounter>();
        private bool _gpuCountersTried;
        private long _lastGpuCounterRefreshTick;

        private long _lastAcpiTempTick;
        private float _cachedAcpiTempC;
        private bool _acpiTempUnsupported;
        private bool _disposed;

        public string CpuName { get { return _cpuName; } }
        public string GpuName { get { return _gpuName; } }
        public bool HasGenericGpuInfo { get { return !string.IsNullOrEmpty(_gpuName); } }

        public GenericHardwareSensor()
        {
            _cpuName = ReadCpuNameFromRegistry();
            _cpuBaseMHz = ReadCpuBaseMHzFromRegistry();
            ReadPrimaryGpuFromRegistry(out _gpuName, out _gpuVramTotalGB);
        }

        public static string CleanCpuName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "CPU";
            string s = raw
                .Replace("(R)", "")
                .Replace("(TM)", "")
                .Replace("Intel ", "")
                .Replace("AMD ", "")
                .Replace("Processor", "")
                .Replace("CPU", "")
                .Trim();

            int atIdx = s.IndexOf('@');
            if (atIdx > 0) s = s.Substring(0, atIdx).Trim();

            int withIdx = s.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
            if (withIdx > 0) s = s.Substring(0, withIdx).Trim();

            int coreCountIdx = s.IndexOf(" 6-Core", StringComparison.OrdinalIgnoreCase);
            if (coreCountIdx < 0) coreCountIdx = s.IndexOf(" 8-Core", StringComparison.OrdinalIgnoreCase);
            if (coreCountIdx < 0) coreCountIdx = s.IndexOf(" 12-Core", StringComparison.OrdinalIgnoreCase);
            if (coreCountIdx < 0) coreCountIdx = s.IndexOf(" 16-Core", StringComparison.OrdinalIgnoreCase);
            if (coreCountIdx > 0) s = s.Substring(0, coreCountIdx).Trim();

            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Length > 0 ? s : "CPU";
        }

        public static string CleanGpuName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "GPU";
            string s = raw
                .Replace("(R)", "")
                .Replace("(TM)", "")
                .Replace("NVIDIA GeForce ", "")
                .Replace("NVIDIA ", "")
                .Replace("AMD Radeon ", "Radeon ")
                .Replace("AMD ", "")
                .Replace("Intel ", "")
                .Replace(" Graphics", "")
                .Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Length > 0 ? s : "GPU";
        }

        public static float KelvinTenthsToCelsius(uint kelvinTenths)
        {
            if (kelvinTenths < 2832 || kelvinTenths > 3882) return 0f; // [10C .. 115C]
            return (kelvinTenths - 2732) / 10.0f;
        }

        public void SampleCpuFallback(HardwareSnapshot snap)
        {
            if (_disposed || snap == null) return;

            snap.CpuName = _cpuName;
            snap.CpuAvailable = true;

            // Live clock via % Processor Performance * Base MHz
            if (_cpuBaseMHz > 0f)
            {
                EnsureCpuPerfCounter();
                float clockGHz = _cpuBaseMHz / 1000.0f;
                if (_cpuPerfPctCounter != null)
                {
                    try
                    {
                        float pct = _cpuPerfPctCounter.NextValue();
                        if (pct > 5f && pct < 300f)
                        {
                            clockGHz = (_cpuBaseMHz * (pct / 100.0f)) / 1000.0f;
                        }
                    }
                    catch { }
                }
                snap.CpuClockGHz = clockGHz;
            }

            // Optional ACPI thermal zone temperature (polled every 3 seconds)
            if (!_acpiTempUnsupported)
            {
                long now = Environment.TickCount;
                if (_lastAcpiTempTick == 0 || unchecked((uint)((int)now - (int)_lastAcpiTempTick)) >= 3000u)
                {
                    _lastAcpiTempTick = now;
                    float temp = TryReadAcpiThermalZoneTempC();
                    if (temp > 0f)
                    {
                        _cachedAcpiTempC = temp;
                    }
                }
                if (_cachedAcpiTempC > 0f)
                {
                    snap.CpuTempC = _cachedAcpiTempC;
                }
            }
        }

        public bool SampleGpuFallback(HardwareSnapshot snap)
        {
            if (_disposed || snap == null || string.IsNullOrEmpty(_gpuName)) return false;

            snap.GpuName = _gpuName;
            if (_gpuVramTotalGB > 0f && snap.GpuVramTotalGB <= 0f)
            {
                snap.GpuVramTotalGB = _gpuVramTotalGB;
            }

            long now = Environment.TickCount;
            if (!_gpuCountersTried || unchecked((uint)((int)now - (int)_lastGpuCounterRefreshTick)) >= 30000u)
            {
                RefreshWddmGpuCounters();
                _lastGpuCounterRefreshTick = now;
            }

            if (_gpuEngine3DCounters.Count > 0)
            {
                float utilSum = 0f;
                for (int i = 0; i < _gpuEngine3DCounters.Count; i++)
                {
                    try
                    {
                        float v = _gpuEngine3DCounters[i].NextValue();
                        if (v > 0f) utilSum += v;
                    }
                    catch { }
                }
                if (utilSum > 100f) utilSum = 100f;
                snap.GpuLoadPct = utilSum;
            }

            if (_gpuDedicatedMemCounters.Count > 0)
            {
                double maxBytes = 0.0;
                for (int i = 0; i < _gpuDedicatedMemCounters.Count; i++)
                {
                    try
                    {
                        double b = _gpuDedicatedMemCounters[i].NextValue();
                        if (b > maxBytes) maxBytes = b;
                    }
                    catch { }
                }
                if (maxBytes > 0.0)
                {
                    snap.GpuVramUsedGB = (float)(maxBytes / (1024.0 * 1024.0 * 1024.0));
                }
            }

            snap.GpuAvailable = true;
            return true;
        }

        private void EnsureCpuPerfCounter()
        {
            if (_cpuCounterTried) return;
            _cpuCounterTried = true;
            try
            {
                _cpuPerfPctCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
                _cpuPerfPctCounter.NextValue();
            }
            catch
            {
                _cpuPerfPctCounter = null;
            }
        }

        private float TryReadAcpiThermalZoneTempC()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                {
                    float best = 0f;
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        try
                        {
                            object raw = obj["CurrentTemperature"];
                            if (raw != null)
                            {
                                float c = KelvinTenthsToCelsius(Convert.ToUInt32(raw));
                                if (c > best) best = c;
                            }
                        }
                        finally
                        {
                            obj.Dispose();
                        }
                    }
                    if (best <= 0f) _acpiTempUnsupported = true;
                    return best;
                }
            }
            catch
            {
                _acpiTempUnsupported = true;
                return 0f;
            }
        }

        private void RefreshWddmGpuCounters()
        {
            _gpuCountersTried = true;
            DisposeCounterList(_gpuEngine3DCounters);
            DisposeCounterList(_gpuDedicatedMemCounters);

            try
            {
                if (PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    PerformanceCounterCategory cat = new PerformanceCounterCategory("GPU Engine");
                    string[] instances = cat.GetInstanceNames();
                    for (int i = 0; i < instances.Length; i++)
                    {
                        string inst = instances[i];
                        if (inst != null && inst.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try
                            {
                                PerformanceCounter pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, true);
                                pc.NextValue();
                                _gpuEngine3DCounters.Add(pc);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            try
            {
                if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
                {
                    PerformanceCounterCategory cat = new PerformanceCounterCategory("GPU Adapter Memory");
                    string[] instances = cat.GetInstanceNames();
                    for (int i = 0; i < instances.Length; i++)
                    {
                        try
                        {
                            PerformanceCounter pc = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", instances[i], true);
                            pc.NextValue();
                            _gpuDedicatedMemCounters.Add(pc);
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static string ReadCpuNameFromRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("ProcessorNameString");
                        if (val != null) return CleanCpuName(val.ToString());
                    }
                }
            }
            catch { }
            return "CPU";
        }

        private static float ReadCpuBaseMHzFromRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("~MHz");
                        if (val != null) return Convert.ToSingle(val);
                    }
                }
            }
            catch { }
            return 0f;
        }

        private static void ReadPrimaryGpuFromRegistry(out string gpuName, out float vramTotalGB)
        {
            gpuName = "";
            vramTotalGB = 0f;
            try
            {
                using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}", false))
                {
                    if (cls == null) return;
                    string[] subs = cls.GetSubKeyNames();
                    for (int i = 0; i < subs.Length; i++)
                    {
                        if (subs[i].Length != 4) continue;
                        using (RegistryKey sub = cls.OpenSubKey(subs[i], false))
                        {
                            if (sub == null) continue;
                            object descObj = sub.GetValue("DriverDesc");
                            if (descObj == null) continue;
                            string desc = descObj.ToString().Trim();
                            if (string.IsNullOrEmpty(desc) || desc.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                continue;
                            }

                            ulong bytes = 0;
                            object qwObj = sub.GetValue("HardwareInformation.qwMemorySize");
                            if (qwObj != null)
                            {
                                try { bytes = Convert.ToUInt64(qwObj); } catch { }
                            }
                            if (bytes == 0)
                            {
                                object memObj = sub.GetValue("HardwareInformation.MemorySize");
                                if (memObj is byte[])
                                {
                                    byte[] raw = (byte[])memObj;
                                    if (raw.Length >= 4) bytes = BitConverter.ToUInt32(raw, 0);
                                }
                                else if (memObj != null)
                                {
                                    try { bytes = Convert.ToUInt64(memObj); } catch { }
                                }
                            }

                            float gb = bytes > 0 ? (float)(bytes / (1024.0 * 1024.0 * 1024.0)) : 0f;
                            if (string.IsNullOrEmpty(gpuName) || gb > vramTotalGB)
                            {
                                gpuName = CleanGpuName(desc);
                                vramTotalGB = gb;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static void DisposeCounterList(List<PerformanceCounter> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                try { list[i].Dispose(); } catch { }
            }
            list.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_cpuPerfPctCounter != null)
            {
                try { _cpuPerfPctCounter.Dispose(); } catch { }
                _cpuPerfPctCounter = null;
            }
            DisposeCounterList(_gpuEngine3DCounters);
            DisposeCounterList(_gpuDedicatedMemCounters);
        }
    }
}
