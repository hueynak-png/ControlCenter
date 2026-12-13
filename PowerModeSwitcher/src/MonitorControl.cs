using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    public static class MonitorControl
    {
        public const byte VcpDisplayMode = 0xDC;
        public const uint PresetOff = 0x00;
        public const uint PresetFps = 0x0B;

        private static readonly object SyncLock = new object();
        private static readonly HashSet<string> ConfirmedSupportedMonitors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> ConsecutiveReadFailures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> UnsupportedMonitors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _hasPendingPreset;
        private static uint _pendingPreset;
        private static bool _pendingOnlyIfCurrentlyFps;
        private static bool _pendingConfirmAfterDelay;
        private static bool _asyncWorkerActive;
        private static int _requestGeneration;
        private static byte _activeVcpCode = VcpDisplayMode;
        private static uint _activePresetFps = PresetFps;
        private static uint _activePresetOff = PresetOff;

        public static uint ActivePresetFps
        {
            get { lock (SyncLock) { return _activePresetFps; } }
        }

        public static uint ActivePresetOff
        {
            get { lock (SyncLock) { return _activePresetOff; } }
        }

        public static void ConfigureVcp(byte vcpCode, uint fpsValue, uint normalValue)
        {
            lock (SyncLock)
            {
                if (_activeVcpCode != vcpCode)
                {
                    UnsupportedMonitors.Clear();
                    ConsecutiveReadFailures.Clear();
                    ConfirmedSupportedMonitors.Clear();
                }
                _activeVcpCode = vcpCode;
                _activePresetFps = fpsValue;
                _activePresetOff = normalValue;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out int pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        public static void SetDisplayPresetAsync(uint targetPreset)
        {
            EnqueuePresetRequest(targetPreset, false, targetPreset == ActivePresetOff);
        }

        public static void RestoreFromFpsIfStuckAsync()
        {
            EnqueuePresetRequest(ActivePresetOff, true, false);
        }

        private static void EnqueuePresetRequest(uint targetPreset, bool onlyIfCurrentlyFps, bool confirmAfterDelay)
        {
            bool shouldStart = false;
            lock (SyncLock)
            {
                _requestGeneration++;
                _pendingPreset = targetPreset;
                _pendingOnlyIfCurrentlyFps = onlyIfCurrentlyFps;
                _pendingConfirmAfterDelay = confirmAfterDelay;
                _hasPendingPreset = true;
                if (!_asyncWorkerActive)
                {
                    _asyncWorkerActive = true;
                    shouldStart = true;
                }
            }

            if (shouldStart)
            {
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    while (true)
                    {
                        uint nextPreset;
                        bool onlyIfFps;
                        bool confirmDelay;
                        int gen;
                        lock (SyncLock)
                        {
                            if (!_hasPendingPreset)
                            {
                                _asyncWorkerActive = false;
                                break;
                            }
                            nextPreset = _pendingPreset;
                            onlyIfFps = _pendingOnlyIfCurrentlyFps;
                            confirmDelay = _pendingConfirmAfterDelay;
                            gen = _requestGeneration;
                            _hasPendingPreset = false;
                        }

                        ExecutePresetWithRetries(nextPreset, onlyIfFps, gen);

                        // Fullscreen-to-desktop mode-set can take 1-2.5s; re-verify after settle when restoring normal preset
                        if (confirmDelay && IsGenerationCurrent(gen))
                        {
                            Thread.Sleep(2400);
                            if (IsGenerationCurrent(gen))
                            {
                                ExecutePresetWithRetries(nextPreset, false, gen);
                            }
                        }
                    }
                });
            }
        }

        private static bool IsGenerationCurrent(int gen)
        {
            lock (SyncLock)
            {
                return _requestGeneration == gen && !_hasPendingPreset;
            }
        }

        public static bool SetDisplayPresetSync(uint targetPreset)
        {
            int gen;
            lock (SyncLock)
            {
                gen = ++_requestGeneration;
            }
            return ExecutePresetWithRetries(targetPreset, false, gen);
        }

        private static bool ExecutePresetWithRetries(uint targetPreset, bool onlyIfCurrentlyFps, int gen)
        {
            // Retry delays cover transient DDC/CI drops during fullscreen exit display mode switches
            int[] backoffMs = new int[] { 0, 500, 1100, 1800 };
            for (int attempt = 0; attempt < backoffMs.Length; attempt++)
            {
                if (backoffMs[attempt] > 0)
                {
                    Thread.Sleep(backoffMs[attempt]);
                }
                if (!IsGenerationCurrent(gen))
                {
                    return false;
                }

                bool allVerified;
                bool anySupported;
                TryApplyOnceFreshHandles(targetPreset, onlyIfCurrentlyFps, out allVerified, out anySupported);
                if (allVerified || !anySupported)
                {
                    return allVerified;
                }
            }
            return false;
        }

        private static void TryApplyOnceFreshHandles(uint targetPreset, bool onlyIfCurrentlyFps, out bool allVerified, out bool anySupported)
        {
            bool verifiedFlag = true;
            bool supportedFlag = false;

            byte vcpCode;
            uint fpsValue;
            lock (SyncLock)
            {
                vcpCode = _activeVcpCode;
                fpsValue = _activePresetFps;
            }

            DdcCiBus.RunExclusive(delegate()
            {
                try
                {
                    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d)
                    {
                        uint count = 0;
                        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0)
                        {
                            return true;
                        }
                        PHYSICAL_MONITOR[] monitors = new PHYSICAL_MONITOR[count];
                        if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors))
                        {
                            return true;
                        }
                        try
                        {
                            for (int i = 0; i < monitors.Length; i++)
                            {
                                string desc = (monitors[i].szPhysicalMonitorDescription ?? "").Trim();
                                lock (SyncLock)
                                {
                                    if (desc.Length > 0 && UnsupportedMonitors.Contains(desc))
                                    {
                                        continue;
                                    }
                                }

                                IntPtr h = monitors[i].hPhysicalMonitor;
                                int vct;
                                uint cur, max;
                                bool readOk = GetVCPFeatureAndVCPFeatureReply(h, vcpCode, out vct, out cur, out max);

                                if (readOk)
                                {
                                    supportedFlag = true;
                                    lock (SyncLock)
                                    {
                                        if (desc.Length > 0)
                                        {
                                            ConfirmedSupportedMonitors.Add(desc);
                                            ConsecutiveReadFailures.Remove(desc);
                                        }
                                    }

                                    if (cur == targetPreset)
                                    {
                                        continue;
                                    }
                                    if (onlyIfCurrentlyFps && cur != fpsValue)
                                    {
                                        continue;
                                    }
                                }
                                else if (onlyIfCurrentlyFps)
                                {
                                    // Transient DDC/CI busy while checking stuck FPS state -> retry on next backoff
                                    supportedFlag = true;
                                    verifiedFlag = false;
                                    continue;
                                }

                                bool writeOk = SetVCPFeature(h, vcpCode, targetPreset);
                                if (writeOk)
                                {
                                    // Give monitor OSD firmware time to commit before read-back verification
                                    Thread.Sleep(180);
                                    int v2;
                                    uint cur2, max2;
                                    bool verifyOk = GetVCPFeatureAndVCPFeatureReply(h, vcpCode, out v2, out cur2, out max2);
                                    if (verifyOk)
                                    {
                                        supportedFlag = true;
                                        lock (SyncLock)
                                        {
                                            if (desc.Length > 0)
                                            {
                                                ConfirmedSupportedMonitors.Add(desc);
                                                ConsecutiveReadFailures.Remove(desc);
                                            }
                                        }
                                        if (cur2 != targetPreset)
                                        {
                                            verifiedFlag = false;
                                        }
                                    }
                                    else
                                    {
                                        // Monitor may still be re-syncing during mode-set; trigger retry
                                        supportedFlag = true;
                                        verifiedFlag = false;
                                    }
                                }
                                else
                                {
                                    if (!readOk && desc.Length > 0)
                                    {
                                        bool isConfirmed;
                                        lock (SyncLock)
                                        {
                                            isConfirmed = ConfirmedSupportedMonitors.Contains(desc);
                                            if (!isConfirmed)
                                            {
                                                int fails;
                                                ConsecutiveReadFailures.TryGetValue(desc, out fails);
                                                fails++;
                                                ConsecutiveReadFailures[desc] = fails;
                                                if (fails >= 6)
                                                {
                                                    UnsupportedMonitors.Add(desc);
                                                }
                                            }
                                        }
                                        if (isConfirmed)
                                        {
                                            supportedFlag = true;
                                            verifiedFlag = false;
                                        }
                                        else
                                        {
                                            // Keep retrying transiently until failure threshold is hit
                                            supportedFlag = true;
                                            verifiedFlag = false;
                                        }
                                    }
                                    else
                                    {
                                        supportedFlag = true;
                                        verifiedFlag = false;
                                    }
                                }
                            }
                        }
                        finally
                        {
                            DestroyPhysicalMonitors(count, monitors);
                        }
                        return true;
                    }, IntPtr.Zero);
                }
                catch
                {
                    verifiedFlag = false;
                }
            }, 2500);

            allVerified = supportedFlag && verifiedFlag;
            anySupported = supportedFlag;
        }
    }
}
