using System;
using System.Runtime.InteropServices;

namespace MiniScreen
{
    /// <summary>
    /// Native AMD Radeon GPU telemetry via dynamically loaded official ADL library (atiadlxx.dll / atiadlxy.dll).
    /// Zero bundled DLLs and zero kernel drivers: loads only if AMD Radeon drivers are already installed.
    /// </summary>
    public sealed class AmdAdlGpuSensor : IDisposable
    {
        private const int ADL_OK = 0;
        private const int AMD_VENDOR_ID = 0x1002;
        private const int ADL_MAX_PATH = 256;
        private const int ADL_DL_FANCTRL_SPEED_TYPE_PERCENT = 1;
        private const int ADL_ODN_TEMPERATURE_EDGE = 1;
        private const int ADL_OD6_CURRENTPOWER_TOTAL = 0;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr AdlMainMemoryAlloc(int size);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2MainControlCreate(AdlMainMemoryAlloc callback, int enumConnectedAdapters, out IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2MainControlDestroy(IntPtr context);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2AdapterNumberOfAdaptersGet(IntPtr context, out int numAdapters);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2AdapterAdapterInfoGet(IntPtr context, IntPtr info, int inputSize);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2AdapterActiveGet(IntPtr context, int adapterIndex, out int status);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2OverdriveNTemperatureGet(IntPtr context, int adapterIndex, int tempType, out int milliCelsius);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2OverdriveNPerformanceStatusGet(IntPtr context, int adapterIndex, out AdlOdnPerformanceStatus status);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2OverdriveNFanControlGet(IntPtr context, int adapterIndex, out AdlOdnFanControl fan);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2Overdrive5TemperatureGet(IntPtr context, int adapterIndex, int thermalControllerIndex, ref AdlTemperature temp);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2Overdrive5CurrentActivityGet(IntPtr context, int adapterIndex, ref AdlPmActivity activity);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2Overdrive5FanSpeedGet(IntPtr context, int adapterIndex, int thermalControllerIndex, ref AdlFanSpeedValue fanSpeed);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int Adl2Overdrive6CurrentPowerGet(IntPtr context, int adapterIndex, int powerType, out int currentPower);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct AdapterInfo
        {
            public int iSize;
            public int iAdapterIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strUDID;
            public int iBusNumber;
            public int iDeviceNumber;
            public int iFunctionNumber;
            public int iVendorID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strAdapterName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strDisplayName;
            public int iPresent;
            public int iExist;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strDriverPath;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strDriverPathExt;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)]
            public string strPNPString;
            public int iOSDisplayIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlOdnPerformanceStatus
        {
            public int iCoreClock;
            public int iMemoryClock;
            public int iDCEFClock;
            public int iGFXClock;
            public int iUVDClock;
            public int iVCEClock;
            public int iGPUActivityPercent;
            public int iCurrentCorePerformanceLevel;
            public int iCurrentMemoryPerformanceLevel;
            public int iCurrentDCEFPerformanceLevel;
            public int iCurrentGFXPerformanceLevel;
            public int iUVDPerformanceLevel;
            public int iVCEPerformanceLevel;
            public int iCurrentBusSpeed;
            public int iCurrentBusLanes;
            public int iMaximumBusLanes;
            public int iVDDC;
            public int iVDDCI;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlOdnFanControl
        {
            public int iMode;
            public int iFanControlMode;
            public int iCurrentFanSpeedMode;
            public int iCurrentFanSpeed;
            public int iTargetFanSpeed;
            public int iTargetTemperature;
            public int iMinPerformanceClock;
            public int iMinFanLimit;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlTemperature
        {
            public int iSize;
            public int iTemperature;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlPmActivity
        {
            public int iSize;
            public int iEngineClock;
            public int iMemoryClock;
            public int iVddc;
            public int iActivityPercent;
            public int iCurrentPerformanceLevel;
            public int iCurrentBusSpeed;
            public int iCurrentBusLanes;
            public int iMaximumBusLanes;
            public int iReserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlFanSpeedValue
        {
            public int iSize;
            public int iSpeedType;
            public int iFanSpeed;
            public int iFlags;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        private IntPtr _hLib = IntPtr.Zero;
        private IntPtr _context = IntPtr.Zero;
        private int _adapterIndex = -1;
        private bool _initialized;
        private bool _disposed;

        // Keep callback delegate rooted for the lifetime of the ADL context
        private readonly AdlMainMemoryAlloc _allocCallback;
        private Adl2MainControlDestroy _destroyFn;
        private Adl2OverdriveNTemperatureGet _odnTempFn;
        private Adl2OverdriveNPerformanceStatusGet _odnPerfFn;
        private Adl2OverdriveNFanControlGet _odnFanFn;
        private Adl2Overdrive5TemperatureGet _od5TempFn;
        private Adl2Overdrive5CurrentActivityGet _od5ActFn;
        private Adl2Overdrive5FanSpeedGet _od5FanFn;
        private Adl2Overdrive6CurrentPowerGet _od6PowerFn;

        public bool IsAvailable { get { return _initialized; } }
        public string GpuName { get; private set; }

        public AmdAdlGpuSensor()
        {
            GpuName = "AMD Radeon";
            _allocCallback = new AdlMainMemoryAlloc(AllocMemory);
            TryInitialize();
        }

        private static IntPtr AllocMemory(int size)
        {
            return Marshal.AllocHGlobal(size);
        }

        public static float DecodeOverdrive6PowerWatts(int rawQ88)
        {
            if (rawQ88 <= 0) return 0f;
            return rawQ88 / 256.0f;
        }

        private T LoadFn<T>(string name) where T : class
        {
            if (_hLib == IntPtr.Zero) return null;
            IntPtr p = GetProcAddress(_hLib, name);
            if (p == IntPtr.Zero) return null;
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private void TryInitialize()
        {
            try
            {
                _hLib = LoadLibrary("atiadlxx.dll");
                if (_hLib == IntPtr.Zero)
                {
                    _hLib = LoadLibrary("atiadlxy.dll");
                }
                if (_hLib == IntPtr.Zero) return;

                Adl2MainControlCreate createFn = LoadFn<Adl2MainControlCreate>("ADL2_Main_Control_Create");
                _destroyFn = LoadFn<Adl2MainControlDestroy>("ADL2_Main_Control_Destroy");
                Adl2AdapterNumberOfAdaptersGet numFn = LoadFn<Adl2AdapterNumberOfAdaptersGet>("ADL2_Adapter_NumberOfAdapters_Get");
                Adl2AdapterAdapterInfoGet infoFn = LoadFn<Adl2AdapterAdapterInfoGet>("ADL2_Adapter_AdapterInfo_Get");
                Adl2AdapterActiveGet activeFn = LoadFn<Adl2AdapterActiveGet>("ADL2_Adapter_Active_Get");

                if (createFn == null || _destroyFn == null || numFn == null || infoFn == null)
                {
                    CleanupNative();
                    return;
                }

                if (createFn(_allocCallback, 1, out _context) != ADL_OK || _context == IntPtr.Zero)
                {
                    CleanupNative();
                    return;
                }

                int count;
                if (numFn(_context, out count) != ADL_OK || count <= 0 || count > 64)
                {
                    CleanupNative();
                    return;
                }

                int structSize = Marshal.SizeOf(typeof(AdapterInfo));
                int totalBytes = structSize * count;
                IntPtr buf = Marshal.AllocHGlobal(totalBytes);
                try
                {
                    if (infoFn(_context, buf, totalBytes) != ADL_OK)
                    {
                        CleanupNative();
                        return;
                    }

                    int fallbackIdx = -1;
                    string fallbackName = null;
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr elemPtr = new IntPtr(buf.ToInt64() + i * structSize);
                        AdapterInfo info = (AdapterInfo)Marshal.PtrToStructure(elemPtr, typeof(AdapterInfo));
                        if (info.iVendorID != AMD_VENDOR_ID) continue;

                        if (fallbackIdx < 0)
                        {
                            fallbackIdx = info.iAdapterIndex;
                            fallbackName = info.strAdapterName;
                        }

                        int active = 0;
                        if (activeFn != null && activeFn(_context, info.iAdapterIndex, out active) == ADL_OK && active != 0)
                        {
                            _adapterIndex = info.iAdapterIndex;
                            GpuName = GenericHardwareSensor.CleanGpuName(info.strAdapterName);
                            break;
                        }
                    }

                    if (_adapterIndex < 0 && fallbackIdx >= 0)
                    {
                        _adapterIndex = fallbackIdx;
                        GpuName = GenericHardwareSensor.CleanGpuName(fallbackName);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }

                if (_adapterIndex < 0)
                {
                    CleanupNative();
                    return;
                }

                _odnTempFn = LoadFn<Adl2OverdriveNTemperatureGet>("ADL2_OverdriveN_Temperature_Get");
                _odnPerfFn = LoadFn<Adl2OverdriveNPerformanceStatusGet>("ADL2_OverdriveN_PerformanceStatus_Get");
                _odnFanFn = LoadFn<Adl2OverdriveNFanControlGet>("ADL2_OverdriveN_FanControl_Get");
                _od5TempFn = LoadFn<Adl2Overdrive5TemperatureGet>("ADL2_Overdrive5_Temperature_Get");
                _od5ActFn = LoadFn<Adl2Overdrive5CurrentActivityGet>("ADL2_Overdrive5_CurrentActivity_Get");
                _od5FanFn = LoadFn<Adl2Overdrive5FanSpeedGet>("ADL2_Overdrive5_FanSpeed_Get");
                _od6PowerFn = LoadFn<Adl2Overdrive6CurrentPowerGet>("ADL2_Overdrive6_CurrentPower_Get");

                _initialized = true;
            }
            catch
            {
                CleanupNative();
            }
        }

        public bool Sample(HardwareSnapshot snap)
        {
            if (!_initialized || _disposed || snap == null) return false;

            bool anyMetric = false;

            // Temperature
            int milliC;
            if (_odnTempFn != null && _odnTempFn(_context, _adapterIndex, ADL_ODN_TEMPERATURE_EDGE, out milliC) == ADL_OK && milliC > 0)
            {
                snap.GpuTempC = milliC / 1000.0f;
                anyMetric = true;
            }
            else if (_od5TempFn != null)
            {
                AdlTemperature t = new AdlTemperature();
                t.iSize = Marshal.SizeOf(typeof(AdlTemperature));
                if (_od5TempFn(_context, _adapterIndex, 0, ref t) == ADL_OK && t.iTemperature > 0)
                {
                    snap.GpuTempC = t.iTemperature / 1000.0f;
                    anyMetric = true;
                }
            }

            // Activity & core clock
            AdlOdnPerformanceStatus perf;
            if (_odnPerfFn != null && _odnPerfFn(_context, _adapterIndex, out perf) == ADL_OK)
            {
                if (perf.iGPUActivityPercent >= 0 && perf.iGPUActivityPercent <= 100)
                {
                    snap.GpuLoadPct = perf.iGPUActivityPercent;
                    anyMetric = true;
                }
                if (perf.iCoreClock > 0)
                {
                    snap.GpuClockMHz = perf.iCoreClock / 100.0f;
                    anyMetric = true;
                }
            }
            else if (_od5ActFn != null)
            {
                AdlPmActivity act = new AdlPmActivity();
                act.iSize = Marshal.SizeOf(typeof(AdlPmActivity));
                if (_od5ActFn(_context, _adapterIndex, ref act) == ADL_OK)
                {
                    if (act.iActivityPercent >= 0 && act.iActivityPercent <= 100)
                    {
                        snap.GpuLoadPct = act.iActivityPercent;
                        anyMetric = true;
                    }
                    if (act.iEngineClock > 0)
                    {
                        snap.GpuClockMHz = act.iEngineClock / 100.0f;
                        anyMetric = true;
                    }
                }
            }

            // Fan speed (%)
            AdlOdnFanControl odnFan;
            if (_odnFanFn != null && _odnFanFn(_context, _adapterIndex, out odnFan) == ADL_OK &&
                odnFan.iCurrentFanSpeed >= 0 && odnFan.iCurrentFanSpeed <= 100)
            {
                snap.GpuFanPct = odnFan.iCurrentFanSpeed;
            }
            else if (_od5FanFn != null)
            {
                AdlFanSpeedValue fanVal = new AdlFanSpeedValue();
                fanVal.iSize = Marshal.SizeOf(typeof(AdlFanSpeedValue));
                fanVal.iSpeedType = ADL_DL_FANCTRL_SPEED_TYPE_PERCENT;
                if (_od5FanFn(_context, _adapterIndex, 0, ref fanVal) == ADL_OK &&
                    fanVal.iFanSpeed >= 0 && fanVal.iFanSpeed <= 100)
                {
                    snap.GpuFanPct = fanVal.iFanSpeed;
                }
            }

            // Power (W)
            int rawPower;
            if (_od6PowerFn != null && _od6PowerFn(_context, _adapterIndex, ADL_OD6_CURRENTPOWER_TOTAL, out rawPower) == ADL_OK)
            {
                float watts = DecodeOverdrive6PowerWatts(rawPower);
                if (watts > 0f && watts < 1000f)
                {
                    snap.GpuPowerW = watts;
                    anyMetric = true;
                }
            }

            snap.GpuAvailable = anyMetric || _initialized;
            snap.GpuName = GpuName;
            return snap.GpuAvailable;
        }

        private void CleanupNative()
        {
            _initialized = false;
            if (_context != IntPtr.Zero && _destroyFn != null)
            {
                try { _destroyFn(_context); } catch { }
                _context = IntPtr.Zero;
            }
            if (_hLib != IntPtr.Zero)
            {
                try { FreeLibrary(_hLib); } catch { }
                _hLib = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CleanupNative();
        }
    }
}
