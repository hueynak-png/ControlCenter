using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LittleTools.Shared;

namespace ControlCenter
{
    public sealed class FpsSessionRecord
    {
        public string TimestampText = "";
        public string AppName = "";
        public string DurationText = "";
        public int DurationSec;
        public long Frames;
        public float AvgFps;
        public float OnePctLow;
        public float AvgOnePctLow;
        public float MaxFrameTimeMs;
        public string CpuTempText = "-";
        public string GpuTempText = "-";
        public string PingText = "-";
        public string Source = "ETW";
    }

    public sealed class ServiceStatusInfo
    {
        public string Key;
        public string DisplayName;
        public string ProcessName;
        public string PipeName;
        public string ExePath;
        public bool Managed;
        public bool Running;
        public bool SnapshotConnected;
        public bool TrayVisible;
    }

    public sealed class AggregatedTelemetry
    {
        public PowerModeSnapshotDto Power;
        public bool PowerConnected;

        public MiniScreenSnapshotDto MiniScreen;
        public bool MiniScreenConnected;

        public BatteryHubSnapshotDto Battery;
        public bool BatteryConnected;

        // Native fallback telemetry when MiniScreen is offline
        public float FallbackCpuLoadPct;
        public float FallbackRamUsedGB;
        public float FallbackRamTotalGB;
        public float FallbackRamPct;
    }

    public sealed class ServiceBridge : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

        private readonly ControlCenterConfig _config;
        private readonly JsonSnapshotReader<PowerModeSnapshotDto> _powerReader;
        private readonly JsonSnapshotReader<MiniScreenSnapshotDto> _miniReader;
        private readonly JsonSnapshotReader<BatteryHubSnapshotDto> _batteryReader;
        private readonly IpcCommandServer _controlPipeServer;
        private readonly Mutex _aliveMutex;
        private readonly object _guardLock = new object();
        private readonly HashSet<string> _userStoppedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private volatile bool _tempShowWorkerTrays;
        private int _selfHealCount;
        private string _lastSelfHealNote = "";

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuPrev;
        private bool _disposed;

        public event Action<NotificationRelayDto> NotificationRelayed;
        public event Action ShowPopoverRequested;

        public int SelfHealCount { get { lock (_guardLock) { return _selfHealCount; } } }
        public string LastSelfHealNote { get { lock (_guardLock) { return _lastSelfHealNote; } } }

        public ServiceBridge(ControlCenterConfig config)
        {
            _config = config;
            bool created;
            _aliveMutex = new Mutex(true, IpcConstants.ControlCenterAliveMutex, out created);

            _powerReader = new JsonSnapshotReader<PowerModeSnapshotDto>(
                IpcConstants.PowerModeSnapshotMap, IpcConstants.PowerModeSnapshotMagic);
            _miniReader = new JsonSnapshotReader<MiniScreenSnapshotDto>(
                IpcConstants.MiniScreenSnapshotMap, IpcConstants.MiniScreenSnapshotMagic);
            _batteryReader = new JsonSnapshotReader<BatteryHubSnapshotDto>(
                IpcConstants.BatteryHubSnapshotMap, IpcConstants.BatteryHubSnapshotMagic);

            _controlPipeServer = new IpcCommandServer(IpcConstants.ControlCenterPipe, HandleIncomingCommand);
        }

        private string HandleIncomingCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "ERR:empty";
            string cmd = raw.Trim();
            if (string.Equals(cmd, "ping", StringComparison.OrdinalIgnoreCase))
            {
                return "PONG";
            }
            if (string.Equals(cmd, "show_popover", StringComparison.OrdinalIgnoreCase))
            {
                Action act = ShowPopoverRequested;
                if (act != null)
                {
                    try { act(); } catch { }
                }
                return "OK";
            }
            if (cmd.StartsWith("notify ", StringComparison.OrdinalIgnoreCase))
            {
                string json = cmd.Substring("notify ".Length).Trim();
                NotificationRelayDto dto = IpcJson.DeserializeString<NotificationRelayDto>(json);
                if (dto != null)
                {
                    Action<NotificationRelayDto> handler = NotificationRelayed;
                    if (handler != null)
                    {
                        try { handler(dto); } catch { }
                    }
                }
                return "OK";
            }
            return "ERR:unknown";
        }

        public void EnsureManagedServicesRunningAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                EnsureManagedServicesRunningSync();
            });
        }

        public void EnsureManagedServicesRunningSync()
        {
            if (_disposed) return;
            lock (_guardLock)
            {
                _userStoppedServices.Clear();
            }
            _tempShowWorkerTrays = false;

            EnsureSingleService(
                "PowerModeSwitcher",
                "PowerModeSwitcher",
                IpcConstants.PowerModePipe,
                ConfigStore.ResolveExePath(_config.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe"),
                _config.ManagePowerModeSwitcher,
                false);

            EnsureSingleService(
                "MiniScreen",
                "MiniScreen",
                IpcConstants.MiniScreenPipe,
                ConfigStore.ResolveExePath(_config.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe"),
                _config.ManageMiniScreen,
                false);

            EnsureSingleService(
                "BatteryHub",
                "BatteryHub",
                IpcConstants.BatteryHubPipe,
                ConfigStore.ResolveExePath(_config.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe"),
                _config.ManageBatteryHub,
                false);

            // Reset backoff so ControlCenter picks up fresh MMF snapshots immediately
            _powerReader.ResetBackoff();
            _miniReader.ResetBackoff();
            _batteryReader.ResetBackoff();
        }

        public void RunSelfHealCheckAsync()
        {
            if (_disposed || !_config.SelfHealingEnabled) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                if (_disposed || !_config.SelfHealingEnabled) return;

                CheckAndSelfHealSingle(
                    "PowerModeSwitcher",
                    "PowerModeSwitcher",
                    IpcConstants.PowerModePipe,
                    ConfigStore.ResolveExePath(_config.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe"),
                    _config.ManagePowerModeSwitcher);

                CheckAndSelfHealSingle(
                    "MiniScreen",
                    "MiniScreen",
                    IpcConstants.MiniScreenPipe,
                    ConfigStore.ResolveExePath(_config.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe"),
                    _config.ManageMiniScreen);

                CheckAndSelfHealSingle(
                    "BatteryHub",
                    "BatteryHub",
                    IpcConstants.BatteryHubPipe,
                    ConfigStore.ResolveExePath(_config.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe"),
                    _config.ManageBatteryHub);
            });
        }

        private void CheckAndSelfHealSingle(string key, string procName, string pipeName, string exePath, bool shouldManage)
        {
            if (!shouldManage) return;
            lock (_guardLock)
            {
                if (_userStoppedServices.Contains(key)) return;
            }
            EnsureSingleService(key, procName, pipeName, exePath, true, true);
        }

        private void EnsureSingleService(string key, string procName, string pipeName, string exePath, bool shouldManage, bool recordSelfHeal)
        {
            bool running = IsServiceRunning(procName, pipeName);
            if (!running)
            {
                if (shouldManage && File.Exists(exePath))
                {
                    if (LaunchHeadless(exePath) && recordSelfHeal)
                    {
                        lock (_guardLock)
                        {
                            _selfHealCount++;
                            _lastSelfHealNote = string.Format("{0} 自动拉起 {1}", DateTime.Now.ToString("HH:mm"), key);
                        }
                        ResetReaderBackoff(key);
                    }
                }
            }
            else if (_config.AutoTakeoverTrayIcons && !_tempShowWorkerTrays)
            {
                IpcCommandClient.Send(pipeName, "set_tray 0", 160);
            }
        }

        public void TakeoverRunningTrayIconsAsync()
        {
            if (!_config.AutoTakeoverTrayIcons) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                IpcCommandClient.Send(IpcConstants.PowerModePipe, "set_tray 0", 120);
                IpcCommandClient.Send(IpcConstants.MiniScreenPipe, "set_tray 0", 120);
                IpcCommandClient.Send(IpcConstants.BatteryHubPipe, "set_tray 0", 120);
            });
        }

        private static bool IsServiceRunning(string procName, string pipeName)
        {
            if (string.Equals(IpcCommandClient.Send(pipeName, "ping", 100), "PONG", StringComparison.Ordinal))
            {
                return true;
            }
            try
            {
                return Process.GetProcessesByName(procName).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool LaunchHeadless(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return false;
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = "--tray --headless";
                psi.WorkingDirectory = Path.GetDirectoryName(exePath);
                psi.UseShellExecute = false;
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public AggregatedTelemetry ReadTelemetry()
        {
            AggregatedTelemetry agg = new AggregatedTelemetry();
            agg.Power = _powerReader.Read();
            agg.PowerConnected = _powerReader.IsConnected;

            agg.MiniScreen = _miniReader.Read();
            agg.MiniScreenConnected = _miniReader.IsConnected;

            agg.Battery = _batteryReader.Read();
            agg.BatteryConnected = _batteryReader.IsConnected;

            if (!agg.MiniScreenConnected)
            {
                SampleFallbackTelemetry(agg);
            }
            return agg;
        }

        public ServiceStatusInfo[] GetServiceStatuses()
        {
            PowerModeSnapshotDto pSnap = _powerReader.Read();
            MiniScreenSnapshotDto mSnap = _miniReader.Read();
            BatteryHubSnapshotDto bSnap = _batteryReader.Read();

            return new ServiceStatusInfo[]
            {
                new ServiceStatusInfo
                {
                    Key = "PowerModeSwitcher",
                    DisplayName = "电源模式与游戏增强",
                    ProcessName = "PowerModeSwitcher",
                    PipeName = IpcConstants.PowerModePipe,
                    ExePath = ConfigStore.ResolveExePath(_config.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe"),
                    Managed = _config.ManagePowerModeSwitcher,
                    SnapshotConnected = _powerReader.IsConnected,
                    Running = _powerReader.IsConnected || IsProcessPresent("PowerModeSwitcher"),
                    TrayVisible = pSnap != null && pSnap.TrayVisible
                },
                new ServiceStatusInfo
                {
                    Key = "MiniScreen",
                    DisplayName = "桌面副屏与硬件监控",
                    ProcessName = "MiniScreen",
                    PipeName = IpcConstants.MiniScreenPipe,
                    ExePath = ConfigStore.ResolveExePath(_config.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe"),
                    Managed = _config.ManageMiniScreen,
                    SnapshotConnected = _miniReader.IsConnected,
                    Running = _miniReader.IsConnected || IsProcessPresent("MiniScreen"),
                    TrayVisible = mSnap != null && mSnap.TrayVisible
                },
                new ServiceStatusInfo
                {
                    Key = "BatteryHub",
                    DisplayName = "无线外设电量中心",
                    ProcessName = "BatteryHub",
                    PipeName = IpcConstants.BatteryHubPipe,
                    ExePath = ConfigStore.ResolveExePath(_config.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe"),
                    Managed = _config.ManageBatteryHub,
                    SnapshotConnected = _batteryReader.IsConnected,
                    Running = _batteryReader.IsConnected || IsProcessPresent("BatteryHub"),
                    TrayVisible = bSnap != null && bSnap.TrayVisible
                }
            };
        }

        private static bool IsProcessPresent(string procName)
        {
            try { return Process.GetProcessesByName(procName).Length > 0; }
            catch { return false; }
        }

        // ==================== PowerModeSwitcher Commands ====================
        public void ApplyPowerMode(string modeId)
        {
            if (string.IsNullOrEmpty(modeId)) return;
            IpcCommandClient.SendAsync(IpcConstants.PowerModePipe, "apply_mode " + modeId, 250);
        }

        public void TurnOffScreen()
        {
            string res = IpcCommandClient.Send(IpcConstants.PowerModePipe, "screen_off", 200);
            if (res == null)
            {
                // Fallback direct monitor power off via PostMessage
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    Thread.Sleep(350);
                    SendMessageW(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2));
                });
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        // ==================== MiniScreen Commands ====================
        public void PreviewMiniScreenBrightness(int pct)
        {
            int c = Math.Max(0, Math.Min(100, pct));
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "preview_brightness " + c.ToString(), 150);
        }

        public void CommitMiniScreenBrightness(int pct)
        {
            int c = Math.Max(0, Math.Min(100, pct));
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "commit_brightness " + c.ToString(), 250);
        }

        public void ToggleMiniScreenPower()
        {
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "toggle_power", 250);
        }

        public void SetMiniScreenTheme(string themeId)
        {
            if (string.IsNullOrEmpty(themeId)) return;
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "set_theme " + themeId, 250);
        }

        public void ReconnectMiniScreen()
        {
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "reconnect", 250);
        }

        public void OpenMiniScreenAnomalyLog()
        {
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "open_anomaly_log", 250);
        }

        public void OpenMiniScreenFpsLog()
        {
            IpcCommandClient.SendAsync(IpcConstants.MiniScreenPipe, "open_fps_log", 250);
        }

        public void ClearMiniScreenFpsLog()
        {
            string res = IpcCommandClient.Send(IpcConstants.MiniScreenPipe, "clear_fps_log", 250);
            if (res == null)
            {
                try
                {
                    string logPath = ResolveFpsSessionLogPath();
                    if (File.Exists(logPath))
                    {
                        PlatformUtil.WriteTextAtomic(logPath, "# MiniScreen 游戏帧率会话记录 (UTF-8)\r\n\r\n");
                    }
                }
                catch { }
            }
        }

        public List<FpsSessionRecord> ReadFpsSessionHistory()
        {
            List<FpsSessionRecord> list = new List<FpsSessionRecord>();
            try
            {
                string logPath = ResolveFpsSessionLogPath();
                if (!File.Exists(logPath)) return list;

                string[] lines = File.ReadAllLines(logPath, Encoding.UTF8);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = (lines[i] ?? "").Trim();
                    if (line.Length == 0 || line[0] != '[') continue;
                    FpsSessionRecord rec = ParseFpsSessionLine(line);
                    if (rec != null) list.Add(rec);
                }
            }
            catch { }
            return list;
        }

        private string ResolveFpsSessionLogPath()
        {
            string miniExe = ConfigStore.ResolveExePath(_config.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe");
            string dir = Path.GetDirectoryName(miniExe);
            return string.IsNullOrEmpty(dir) ? @"logs\fps-sessions.log" : Path.Combine(dir, @"logs\fps-sessions.log");
        }

        private static FpsSessionRecord ParseFpsSessionLine(string line)
        {
            try
            {
                int close = line.IndexOf(']');
                if (close <= 1) return null;
                string tsFull = line.Substring(1, close - 1).Trim();
                string tsShort = tsFull.Length >= 16 ? tsFull.Substring(5, 11) : tsFull;

                string app = ExtractLogToken(line, "app=");
                if (string.IsNullOrEmpty(app)) return null;

                string durRaw = ExtractLogToken(line, "dur=");
                string durText = durRaw;
                int durSec = 0;
                int lp = durRaw.IndexOf('(');
                int rp = durRaw.IndexOf("s)", StringComparison.Ordinal);
                if (lp > 0) durText = durRaw.Substring(0, lp);
                if (lp >= 0 && rp > lp + 1) int.TryParse(durRaw.Substring(lp + 1, rp - lp - 1), out durSec);

                long frames = 0;
                long.TryParse(ExtractLogToken(line, "frames="), out frames);

                float avg = ParseLogFloat(ExtractLogToken(line, "avg="));
                float low1 = ParseLogFloat(ExtractLogToken(line, "low1="));
                float avgLow1 = ParseLogFloat(ExtractLogToken(line, "avg_low1="));
                string maxFtRaw = ExtractLogToken(line, "maxft=").Replace("ms", "");
                float maxFt = ParseLogFloat(maxFtRaw);

                string cpu = ExtractLogToken(line, "cpu=");
                string gpu = ExtractLogToken(line, "gpu=");
                string ping = ExtractLogToken(line, "ping=");
                string src = ExtractLogToken(line, "src=");

                return new FpsSessionRecord
                {
                    TimestampText = tsShort,
                    AppName = app,
                    DurationText = string.IsNullOrEmpty(durText) ? "-" : durText,
                    DurationSec = durSec,
                    Frames = frames,
                    AvgFps = avg,
                    OnePctLow = low1,
                    AvgOnePctLow = avgLow1 > 0f ? avgLow1 : low1,
                    MaxFrameTimeMs = maxFt,
                    CpuTempText = string.IsNullOrEmpty(cpu) ? "-" : cpu,
                    GpuTempText = string.IsNullOrEmpty(gpu) ? "-" : gpu,
                    PingText = string.IsNullOrEmpty(ping) ? "-" : ping,
                    Source = string.IsNullOrEmpty(src) ? "ETW" : src
                };
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractLogToken(string line, string prefix)
        {
            int idx = line.IndexOf(prefix, StringComparison.Ordinal);
            if (idx < 0) return "";
            int start = idx + prefix.Length;
            int end = line.IndexOf(' ', start);
            if (end < 0) end = line.Length;
            return line.Substring(start, end - start).Trim();
        }

        private static float ParseLogFloat(string raw)
        {
            float v;
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0f;
        }

        // ==================== BatteryHub Commands ====================
        public void RefreshBatteryHub()
        {
            IpcCommandClient.SendAsync(IpcConstants.BatteryHubPipe, "refresh", 250);
        }

        // ==================== Generic Service Lifecycle ====================
        public void OpenServicePopover(string key)
        {
            string pipe = ResolvePipe(key);
            if (pipe == null) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string reply = IpcCommandClient.Send(pipe, "show_popover", 250);
                if (reply == null)
                {
                    StartServiceSync(key);
                    Thread.Sleep(600);
                    IpcCommandClient.Send(pipe, "show_popover", 350);
                }
            });
        }

        public void StartServiceAsync(string key)
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                StartServiceSync(key);
            });
        }

        public void StartServiceSync(string key)
        {
            lock (_guardLock)
            {
                _userStoppedServices.Remove(key);
            }
            string exe = ResolveExe(key);
            string pipe = ResolvePipe(key);
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;
            if (pipe != null && string.Equals(IpcCommandClient.Send(pipe, "ping", 100), "PONG", StringComparison.Ordinal))
            {
                if (_config.AutoTakeoverTrayIcons && !_tempShowWorkerTrays)
                {
                    IpcCommandClient.Send(pipe, "set_tray 0", 150);
                }
                return;
            }
            LaunchHeadless(exe);
            ResetReaderBackoff(key);
        }

        public void StopServiceAsync(string key)
        {
            lock (_guardLock)
            {
                _userStoppedServices.Add(key);
            }
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                StopServiceSync(key);
            });
        }

        public void StopServiceSync(string key)
        {
            string pipe = ResolvePipe(key);
            string procName = ResolveProcName(key);
            if (pipe != null)
            {
                IpcCommandClient.Send(pipe, "shutdown", 300);
                Thread.Sleep(350);
            }
            if (!string.IsNullOrEmpty(procName))
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(procName);
                    for (int i = 0; i < procs.Length; i++)
                    {
                        try { procs[i].Kill(); } catch { }
                        finally { procs[i].Dispose(); }
                    }
                }
                catch { }
            }
        }

        public void RestartServiceAsync(string key)
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                StopServiceSync(key);
                Thread.Sleep(250);
                StartServiceSync(key);
            });
        }

        public void RestoreWorkerTrayIconsSync()
        {
            _tempShowWorkerTrays = true;
            IpcCommandClient.Send(IpcConstants.PowerModePipe, "set_tray 1", 180);
            IpcCommandClient.Send(IpcConstants.MiniScreenPipe, "set_tray 1", 180);
            IpcCommandClient.Send(IpcConstants.BatteryHubPipe, "set_tray 1", 180);
        }

        public void RestartAllManagedWorkersAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                ShutdownAllWorkersSync();
                Thread.Sleep(550);
                EnsureManagedServicesRunningSync();
            });
        }

        public void ShutdownAllWorkersSync()
        {
            IpcCommandClient.Send(IpcConstants.MiniScreenPipe, "shutdown", 350);
            IpcCommandClient.Send(IpcConstants.PowerModePipe, "shutdown", 250);
            IpcCommandClient.Send(IpcConstants.BatteryHubPipe, "shutdown", 250);
        }

        private string ResolvePipe(string key)
        {
            if (string.Equals(key, "PowerModeSwitcher", StringComparison.OrdinalIgnoreCase)) return IpcConstants.PowerModePipe;
            if (string.Equals(key, "MiniScreen", StringComparison.OrdinalIgnoreCase)) return IpcConstants.MiniScreenPipe;
            if (string.Equals(key, "BatteryHub", StringComparison.OrdinalIgnoreCase)) return IpcConstants.BatteryHubPipe;
            return null;
        }

        private string ResolveProcName(string key)
        {
            if (string.Equals(key, "PowerModeSwitcher", StringComparison.OrdinalIgnoreCase)) return "PowerModeSwitcher";
            if (string.Equals(key, "MiniScreen", StringComparison.OrdinalIgnoreCase)) return "MiniScreen";
            if (string.Equals(key, "BatteryHub", StringComparison.OrdinalIgnoreCase)) return "BatteryHub";
            return null;
        }

        private string ResolveExe(string key)
        {
            if (string.Equals(key, "PowerModeSwitcher", StringComparison.OrdinalIgnoreCase))
                return ConfigStore.ResolveExePath(_config.PowerModeExePath, @"..\PowerModeSwitcher\PowerModeSwitcher.exe");
            if (string.Equals(key, "MiniScreen", StringComparison.OrdinalIgnoreCase))
                return ConfigStore.ResolveExePath(_config.MiniScreenExePath, @"..\MiniScreen\MiniScreen.exe");
            if (string.Equals(key, "BatteryHub", StringComparison.OrdinalIgnoreCase))
                return ConfigStore.ResolveExePath(_config.BatteryHubExePath, @"..\BatteryHub\BatteryHub.exe");
            return null;
        }

        private void ResetReaderBackoff(string key)
        {
            if (string.Equals(key, "PowerModeSwitcher", StringComparison.OrdinalIgnoreCase)) _powerReader.ResetBackoff();
            else if (string.Equals(key, "MiniScreen", StringComparison.OrdinalIgnoreCase)) _miniReader.ResetBackoff();
            else if (string.Equals(key, "BatteryHub", StringComparison.OrdinalIgnoreCase)) _batteryReader.ResetBackoff();
        }

        private void SampleFallbackTelemetry(AggregatedTelemetry agg)
        {
            try
            {
                FILETIME idleFt, kernelFt, userFt;
                if (GetSystemTimes(out idleFt, out kernelFt, out userFt))
                {
                    ulong idle = ((ulong)idleFt.dwHighDateTime << 32) | idleFt.dwLowDateTime;
                    ulong kernel = ((ulong)kernelFt.dwHighDateTime << 32) | kernelFt.dwLowDateTime;
                    ulong user = ((ulong)userFt.dwHighDateTime << 32) | userFt.dwLowDateTime;
                    if (_hasCpuPrev)
                    {
                        ulong dIdle = idle - _prevIdle;
                        ulong dKernel = kernel - _prevKernel;
                        ulong dUser = user - _prevUser;
                        ulong total = dKernel + dUser;
                        if (total > 0)
                        {
                            double busy = (double)(total - dIdle) * 100.0 / total;
                            agg.FallbackCpuLoadPct = (float)Math.Max(0.0, Math.Min(100.0, busy));
                        }
                    }
                    _prevIdle = idle;
                    _prevKernel = kernel;
                    _prevUser = user;
                    _hasCpuPrev = true;
                }
            }
            catch { }

            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
                {
                    double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                    agg.FallbackRamTotalGB = (float)totalGb;
                    agg.FallbackRamUsedGB = (float)usedGb;
                    agg.FallbackRamPct = (float)(usedGb * 100.0 / totalGb);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _controlPipeServer.Dispose(); } catch { }
            try { _powerReader.Dispose(); } catch { }
            try { _miniReader.Dispose(); } catch { }
            try { _batteryReader.Dispose(); } catch { }
            if (_aliveMutex != null)
            {
                try { _aliveMutex.ReleaseMutex(); } catch { }
                try { _aliveMutex.Dispose(); } catch { }
            }
        }
    }
}
