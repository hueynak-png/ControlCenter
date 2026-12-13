using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace MiniScreen
{
    public sealed unsafe class AmdRyzenSensor : IDisposable
    {
        private const string SdkBinDir = @"C:\Program Files\AMD\RyzenMasterSDK\bin";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("Platform.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr GetPlatform();

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool PlatformInitDel(IntPtr thisPtr, IntPtr pszBoardVendor, [MarshalAs(UnmanagedType.I1)] bool bUseCPUOnly);

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool PlatformUnInitDel(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate IntPtr PlatformGetMgrDel(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate IntPtr MgrGetDeviceByIndexDel(IntPtr thisPtr, uint uIndex);

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate IntPtr CpuGetNameDel(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate int CpuGetPMTableDataDel(IntPtr thisPtr, IntPtr pPMTable);

        private IntPtr _platform;
        private IntPtr _cpu;
        private IntPtr _pmBuf;
        private PlatformUnInitDel _unInit;
        private CpuGetPMTableDataDel _getPMTableData;
        private bool _initialized;
        private bool _hasPolledOnce;
        private bool _disposed;

        public bool IsAvailable { get { return _initialized; } }
        public string CpuName { get; private set; }
        public string DetectedSdkVersion { get; private set; }
        public string StatusMessage { get; private set; }

        public AmdRyzenSensor()
        {
            CpuName = "AMD Ryzen";
            DetectedSdkVersion = "";
            StatusMessage = "";
            TryInitialize();
        }

        private static T GetVTableDelegate<T>(IntPtr objPtr, int slot) where T : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(objPtr);
            IntPtr fn = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
        }

        private void TryInitialize()
        {
            try
            {
                string platformDll = Path.Combine(SdkBinDir, "Platform.dll");
                if (!File.Exists(platformDll))
                {
                    StatusMessage = "未检测到 AMD RyzenMasterSDK (Platform.dll)";
                    return;
                }

                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(platformDll);
                DetectedSdkVersion = vi.FileVersion ?? "";
                if (vi.FileMajorPart != 3 || vi.FileMinorPart != 0)
                {
                    StatusMessage = "AMD RyzenMasterSDK 版本 (" + DetectedSdkVersion + ") 与已验证 ABI (3.0.x) 不符，已安全跳过防止闪退";
                    return;
                }

                IntPtr hMod = IntPtr.Zero;
                SetDllDirectory(SdkBinDir);
                try
                {
                    hMod = LoadLibrary(platformDll);
                }
                finally
                {
                    SetDllDirectory(null);
                }
                if (hMod == IntPtr.Zero) return;

                _platform = GetPlatform();
                if (_platform == IntPtr.Zero) return;

                PlatformInitDel init = GetVTableDelegate<PlatformInitDel>(_platform, 0);
                _unInit = GetVTableDelegate<PlatformUnInitDel>(_platform, 1);
                PlatformGetMgrDel getMgr = GetVTableDelegate<PlatformGetMgrDel>(_platform, 2);

                if (!init(_platform, IntPtr.Zero, true)) return;

                IntPtr mgr = getMgr(_platform);
                if (mgr == IntPtr.Zero)
                {
                    _unInit(_platform);
                    return;
                }

                MgrGetDeviceByIndexDel getDev = GetVTableDelegate<MgrGetDeviceByIndexDel>(mgr, 2);
                _cpu = getDev(mgr, 0);
                if (_cpu == IntPtr.Zero)
                {
                    _unInit(_platform);
                    return;
                }

                CpuGetNameDel getName = GetVTableDelegate<CpuGetNameDel>(_cpu, 2);
                string rawName = Marshal.PtrToStringUni(getName(_cpu));
                if (!string.IsNullOrEmpty(rawName))
                {
                    string trimmed = rawName.Trim();
                    if (trimmed.IndexOf("Ryzen", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        CpuName = SimplifyCpuName(trimmed);
                    }
                    else
                    {
                        _unInit(_platform);
                        return;
                    }
                }

                _getPMTableData = GetVTableDelegate<CpuGetPMTableDataDel>(_cpu, 77);
                _pmBuf = Marshal.AllocHGlobal(512);
                byte* p = (byte*)_pmBuf.ToPointer();
                for (int i = 0; i < 512; i++) p[i] = 0;

                _initialized = true;
            }
            catch
            {
                _initialized = false;
            }
        }

        private static string SimplifyCpuName(string full)
        {
            string s = full.Replace("AMD ", "").Replace(" Processor", "").Replace(" 8-Core", "").Trim();
            return s.Length > 0 ? s : "AMD Ryzen";
        }

        public bool Sample(ref float tempC, ref float powerW, ref float clockGHz)
        {
            if (!_initialized || _disposed) return false;

            byte* p = (byte*)_pmBuf.ToPointer();
            if (_hasPolledOnce)
            {
                // Reuse MSVC std::vector internal capacity across polls so unmanaged heap never grows
                *(long*)(p + 240) = *(long*)(p + 232);
                *(long*)(p + 264) = *(long*)(p + 256);
                *(long*)(p + 376) = *(long*)(p + 368);
            }

            int rc = _getPMTableData(_cpu, _pmBuf);
            if (rc != 0) return false;
            _hasPolledOnce = true;

            float ppt = *(float*)(p + 4);
            float chtc = *(float*)(p + 88);
            double dTemp = *(double*)(p + 304);
            double dPeakSpeed = *(double*)(p + 328);

            float t = (chtc > 0.0f && chtc < 130.0f) ? chtc : (float)dTemp;
            if (t > 0.0f && t < 130.0f) tempC = t;
            if (ppt >= 0.0f && ppt < 400.0f) powerW = ppt;

            double sumActive = 0.0;
            int activeCount = 0;
            uint uLen = *(uint*)(p + 200);
            IntPtr dCurPtr = *(IntPtr*)(p + 216);
            if (uLen > 0 && uLen <= 32 && dCurPtr != IntPtr.Zero)
            {
                double* curArr = (double*)dCurPtr.ToPointer();
                for (int i = 0; i < (int)uLen; i++)
                {
                    double mhz = curArr[i];
                    if (mhz > 100.0 && mhz < 8000.0)
                    {
                        sumActive += mhz;
                        activeCount++;
                    }
                }
            }

            if (activeCount > 0)
            {
                clockGHz = (float)((sumActive / activeCount) / 1000.0);
            }
            else if (dPeakSpeed > 100.0 && dPeakSpeed < 8000.0)
            {
                clockGHz = (float)(dPeakSpeed / 1000.0);
            }

            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_initialized && _unInit != null && _platform != IntPtr.Zero)
                {
                    _unInit(_platform);
                }
            }
            catch { }

            if (_pmBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pmBuf);
                _pmBuf = IntPtr.Zero;
            }
            _initialized = false;
        }
    }
}
