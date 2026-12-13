using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using LittleTools.Shared;

namespace MiniScreen
{
    public sealed class FpsSessionSummary
    {
        public string AppName = "";
        public DateTime EndedLocal = DateTime.MinValue;
        public int DurationSec;
        public long TotalFrames;
        public float AvgFps;
        public float OnePctLowFps;
        public float AvgOnePctLowFps;
        public float MaxFrameTimeMs;
        public float AvgCpuTempC;
        public float AvgGpuTempC;
        public int AvgPingMs;
        public string Source = "ETW";
    }

    public sealed class FpsSessionTracker : IDisposable
    {
        // High-res frame-time histogram (fixed ~6.8 KB, zero heap growth over multi-hour sessions):
        //   [0..999]     : 0.0ms .. 99.9ms at 0.1ms step
        //   [1000..1399] : 100ms .. 499ms  at 1.0ms step
        //   [1400..1699] : 500ms .. 1995ms at 5.0ms step
        //   [1700]       : >= 2000ms
        private const int BucketCount = 1701;
        private const int MinPersistDurationSec = 15;
        private const long MinPersistFrames = 150;
        private const int BackgroundTimeoutSec = 180;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int STILL_ACTIVE = 259;
        private const int ERROR_ACCESS_DENIED = 5;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly object _lock = new object();
        private readonly string _logDir;
        private readonly string _logFilePath;
        private readonly uint[] _hist = new uint[BucketCount];

        private int _retentionDays = 7;
        private int _maxEntries = 30;

        // Active session state
        private bool _hasActive;
        private string _activeApp = "";
        private uint _activePid;
        private string _activeSource = "ETW";
        private double _activePlaySec;
        private long _totalFrames;
        private double _totalFrameTimeMs;
        private double _maxFrameTimeMs;
        private double _sumSecFps;
        private double _sumSecLow1;
        private int _secSampleCount;
        private int _secLow1Count;
        private double _sumCpuTemp;
        private int _cpuTempCount;
        private double _sumGpuTemp;
        private int _gpuTempCount;
        private long _sumPingMs;
        private int _pingCount;

        private int _enterStreak;
        private string _candidateApp = "";
        private DateTime _lastActiveSampleUtc = DateTime.MinValue;
        private DateTime _lastTickUtc = DateTime.MinValue;
        private bool _isCurrentlyRecording;

        // Cached live & latest finalized summaries
        private FpsSessionSummary _liveSummary;
        private FpsSessionSummary _lastCompleted;
        private bool _disposed;

        public string LogFilePath { get { return _logFilePath; } }

        public FpsSessionTracker(int retentionDays, int maxEntries)
        {
            _retentionDays = Math.Max(1, Math.Min(90, retentionDays));
            _maxEntries = Math.Max(5, Math.Min(200, maxEntries));
            _logDir = Path.Combine(ConfigStore.BaseDir, "logs");
            _logFilePath = Path.Combine(_logDir, "fps-sessions.log");

            PruneAndLoadLatestFromDisk();
        }

        public void UpdateRetention(int retentionDays, int maxEntries)
        {
            lock (_lock)
            {
                _retentionDays = Math.Max(1, Math.Min(90, retentionDays));
                _maxEntries = Math.Max(5, Math.Min(200, maxEntries));
            }
        }

        /// <summary>
        /// O(1) zero-allocation raw ETW frame delta accumulation (called directly from ETW trace thread).
        /// </summary>
        public void RecordRawFrameDelta(uint pid, double dtMs)
        {
            if (_disposed || pid == 0) return;
            // Filter duplicate zero-deltas and long Alt-Tab / map-load pauses (> 2.5s)
            if (dtMs < 0.2 || dtMs > 2500.0) return;

            lock (_lock)
            {
                if (!_hasActive || !_isCurrentlyRecording) return;
                if (_activePid != 0 && _activePid != pid) return;

                int idx = MapDeltaToBucket(dtMs);
                _hist[idx]++;
                _totalFrames++;
                _totalFrameTimeMs += dtMs;
                if (dtMs > _maxFrameTimeMs) _maxFrameTimeMs = dtMs;
            }
        }

        public void Observe(HardwareSnapshot snap, uint etwTargetPid, bool isIdle)
        {
            if (_disposed || snap == null) return;
            DateTime nowUtc = DateTime.UtcNow;

            lock (_lock)
            {
                double dtSec = _lastTickUtc == DateTime.MinValue ? 0.5 : (nowUtc - _lastTickUtc).TotalSeconds;
                if (dtSec < 0.05) dtSec = 0.05;
                if (dtSec > 3.0) dtSec = 1.0;
                _lastTickUtc = nowUtc;

                bool validFps = !isIdle && snap.HasFps && snap.Fps >= 10.0f && !string.IsNullOrEmpty(snap.FpsAppName);
                string app = validFps ? snap.FpsAppName.Trim() : "";

                if (validFps)
                {
                    if (!_hasActive)
                    {
                        if (string.Equals(_candidateApp, app, StringComparison.OrdinalIgnoreCase))
                        {
                            _enterStreak++;
                        }
                        else
                        {
                            _candidateApp = app;
                            _enterStreak = 1;
                        }

                        if (_enterStreak >= 2)
                        {
                            StartSessionLocked(app, etwTargetPid, snap.EtwActive ? "ETW" : "RTSS", nowUtc);
                        }
                    }
                    else if (!string.Equals(_activeApp, app, StringComparison.OrdinalIgnoreCase))
                    {
                        // Switched to a different game: finalize old session and start new one
                        FinalizeSessionLocked(DateTime.Now);
                        StartSessionLocked(app, etwTargetPid, snap.EtwActive ? "ETW" : "RTSS", nowUtc);
                    }

                    if (_hasActive)
                    {
                        if (_activePid == 0 && etwTargetPid != 0) _activePid = etwTargetPid;
                        _isCurrentlyRecording = true;
                        _lastActiveSampleUtc = nowUtc;
                        _activePlaySec += dtSec;

                        _sumSecFps += snap.Fps;
                        _secSampleCount++;
                        if (snap.Fps1PctLow > 0.5f)
                        {
                            _sumSecLow1 += snap.Fps1PctLow;
                            _secLow1Count++;
                        }
                        if (snap.CpuAvailable && snap.CpuTempC > 1.0f)
                        {
                            _sumCpuTemp += snap.CpuTempC;
                            _cpuTempCount++;
                        }
                        if (snap.GpuAvailable && snap.GpuTempC > 1.0f)
                        {
                            _sumGpuTemp += snap.GpuTempC;
                            _gpuTempCount++;
                        }
                        if (snap.HasPing && snap.PingMs >= 0)
                        {
                            _sumPingMs += snap.PingMs;
                            _pingCount++;
                        }

                        // If RTSS fallback is running without ETW raw frames, accumulate approximate frame count
                        if (!snap.EtwActive && snap.FrameTimeMs > 0.2f && snap.FrameTimeMs < 2000.0f)
                        {
                            int estFrames = Math.Max(1, (int)Math.Round(snap.Fps * dtSec));
                            int bIdx = MapDeltaToBucket(snap.FrameTimeMs);
                            _hist[bIdx] += (uint)estFrames;
                            _totalFrames += estFrames;
                            _totalFrameTimeMs += estFrames * (double)snap.FrameTimeMs;
                            if (snap.MaxFrameTimeMs > _maxFrameTimeMs) _maxFrameTimeMs = snap.MaxFrameTimeMs;
                        }

                        _liveSummary = BuildCurrentSummaryLocked(DateTime.Now);
                    }
                }
                else
                {
                    _enterStreak = 0;
                    _candidateApp = "";
                    _isCurrentlyRecording = false;

                    if (_hasActive)
                    {
                        double idleSec = (nowUtc - _lastActiveSampleUtc).TotalSeconds;
                        bool procGone = (_activePid != 0 && idleSec >= 2.0 && !IsProcessAlive(_activePid));
                        bool timedOut = (_activePid == 0 && idleSec >= 15.0) || (idleSec >= BackgroundTimeoutSec);

                        if (procGone || timedOut)
                        {
                            FinalizeSessionLocked(DateTime.Now);
                        }
                    }
                }
            }
        }

        public void FlushActiveSession()
        {
            lock (_lock)
            {
                if (_hasActive)
                {
                    FinalizeSessionLocked(DateTime.Now);
                }
            }
        }

        public void GetSummaries(out FpsSessionSummary live, out FpsSessionSummary lastCompleted)
        {
            lock (_lock)
            {
                live = _hasActive && _liveSummary != null ? CloneSummary(_liveSummary) : null;
                lastCompleted = _lastCompleted != null ? CloneSummary(_lastCompleted) : null;
            }
        }

        public void OpenLogFile()
        {
            lock (_lock)
            {
                EnsureLogFileHeaderLocked();
            }
            try
            {
                Process.Start("notepad.exe", "\"" + _logFilePath + "\"");
            }
            catch { }
        }

        public void ClearHistory()
        {
            lock (_lock)
            {
                _lastCompleted = null;
                try
                {
                    if (!Directory.Exists(_logDir)) Directory.CreateDirectory(_logDir);
                    PlatformUtil.WriteTextAtomic(_logFilePath, BuildHeaderText());
                }
                catch { }
            }
        }

        private void StartSessionLocked(string app, uint pid, string source, DateTime nowUtc)
        {
            Array.Clear(_hist, 0, _hist.Length);
            _hasActive = true;
            _activeApp = app;
            _activePid = pid;
            _activeSource = source;
            _activePlaySec = 0.0;
            _totalFrames = 0;
            _totalFrameTimeMs = 0.0;
            _maxFrameTimeMs = 0.0;
            _sumSecFps = 0.0;
            _sumSecLow1 = 0.0;
            _secSampleCount = 0;
            _secLow1Count = 0;
            _sumCpuTemp = 0.0;
            _cpuTempCount = 0;
            _sumGpuTemp = 0.0;
            _gpuTempCount = 0;
            _sumPingMs = 0;
            _pingCount = 0;
            _lastActiveSampleUtc = nowUtc;
            _isCurrentlyRecording = true;
            _liveSummary = null;
        }

        private void FinalizeSessionLocked(DateTime endedLocal)
        {
            FpsSessionSummary summary = BuildCurrentSummaryLocked(endedLocal);
            _hasActive = false;
            _isCurrentlyRecording = false;
            _liveSummary = null;
            _activeApp = "";
            _activePid = 0;

            if (summary != null &&
                summary.DurationSec >= MinPersistDurationSec &&
                (summary.TotalFrames >= MinPersistFrames || _secSampleCount >= 15))
            {
                _lastCompleted = summary;
                PersistAndPruneLocked(summary);
            }
        }

        private FpsSessionSummary BuildCurrentSummaryLocked(DateTime endedLocal)
        {
            if (!_hasActive || string.IsNullOrEmpty(_activeApp)) return null;

            float avgFps = 0f;
            if (_totalFrames >= 10 && _totalFrameTimeMs > 50.0)
            {
                avgFps = (float)(_totalFrames * 1000.0 / _totalFrameTimeMs);
            }
            else if (_secSampleCount > 0)
            {
                avgFps = (float)(_sumSecFps / _secSampleCount);
            }
            if (avgFps < 1.0f) return null;

            float avgLow1 = _secLow1Count > 0 ? (float)(_sumSecLow1 / _secLow1Count) : avgFps;
            float wholeLow1 = ComputeHistogramOnePctLowLocked();
            if (wholeLow1 <= 0.1f) wholeLow1 = avgLow1;
            if (wholeLow1 > avgFps) wholeLow1 = avgFps;
            if (avgLow1 > avgFps) avgLow1 = avgFps;

            return new FpsSessionSummary
            {
                AppName = _activeApp,
                EndedLocal = endedLocal,
                DurationSec = Math.Max(1, (int)Math.Round(_activePlaySec)),
                TotalFrames = _totalFrames,
                AvgFps = avgFps,
                OnePctLowFps = wholeLow1,
                AvgOnePctLowFps = avgLow1,
                MaxFrameTimeMs = (float)_maxFrameTimeMs,
                AvgCpuTempC = _cpuTempCount > 0 ? (float)(_sumCpuTemp / _cpuTempCount) : 0f,
                AvgGpuTempC = _gpuTempCount > 0 ? (float)(_sumGpuTemp / _gpuTempCount) : 0f,
                AvgPingMs = _pingCount > 0 ? (int)Math.Round((double)_sumPingMs / _pingCount) : -1,
                Source = _activeSource
            };
        }

        private float ComputeHistogramOnePctLowLocked()
        {
            if (_totalFrames < 50) return 0f;
            long targetWorst = Math.Max(1L, _totalFrames / 100L);
            long remaining = targetWorst;
            double sumWorstMs = 0.0;

            for (int i = BucketCount - 1; i >= 0 && remaining > 0; i--)
            {
                uint c = _hist[i];
                if (c == 0) continue;
                long take = c < remaining ? (long)c : remaining;
                sumWorstMs += take * BucketCenterMs(i);
                remaining -= take;
            }

            long counted = targetWorst - remaining;
            if (counted <= 0 || sumWorstMs <= 0.1) return 0f;
            double avgWorstMs = sumWorstMs / counted;
            return avgWorstMs > 0.05 ? (float)(1000.0 / avgWorstMs) : 0f;
        }

        private static int MapDeltaToBucket(double dtMs)
        {
            if (dtMs < 100.0)
            {
                int idx = (int)(dtMs * 10.0);
                return idx < 0 ? 0 : (idx > 999 ? 999 : idx);
            }
            if (dtMs < 500.0)
            {
                int idx = 1000 + (int)(dtMs - 100.0);
                return idx > 1399 ? 1399 : idx;
            }
            if (dtMs < 2000.0)
            {
                int idx = 1400 + (int)((dtMs - 500.0) / 5.0);
                return idx > 1699 ? 1699 : idx;
            }
            return 1700;
        }

        private static double BucketCenterMs(int idx)
        {
            if (idx < 1000) return (idx + 0.5) * 0.1;
            if (idx < 1400) return 100.0 + (idx - 1000) + 0.5;
            if (idx < 1700) return 500.0 + (idx - 1400) * 5.0 + 2.5;
            return 2200.0;
        }

        private void EnsureLogFileHeaderLocked()
        {
            try
            {
                if (!Directory.Exists(_logDir)) Directory.CreateDirectory(_logDir);
                if (!File.Exists(_logFilePath))
                {
                    PlatformUtil.WriteTextAtomic(_logFilePath, BuildHeaderText());
                }
            }
            catch { }
        }

        private string BuildHeaderText()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "# MiniScreen 游戏帧率会话记录 (UTF-8)\r\n" +
                "# 自动清理策略：仅保留最近 {0} 天内、最多 {1} 条记录（退出游戏自动结算，切屏暂停统计）\r\n" +
                "# 字段说明：avg=整局平均帧 | low1=整局1%Low | avg_low1=每秒1%Low均值 | maxft=最大帧时间\r\n\r\n",
                _retentionDays,
                _maxEntries);
        }

        private void PersistAndPruneLocked(FpsSessionSummary newSummary)
        {
            try
            {
                if (!Directory.Exists(_logDir)) Directory.CreateDirectory(_logDir);
                List<string> kept = ReadValidEntriesLocked();
                kept.Add(FormatSessionLine(newSummary));
                TrimEntriesList(kept, _maxEntries);
                WritePrunedFileLocked(kept);
            }
            catch { }
        }

        private void PruneAndLoadLatestFromDisk()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(_logFilePath)) return;
                    List<string> kept = ReadValidEntriesLocked();
                    TrimEntriesList(kept, _maxEntries);
                    WritePrunedFileLocked(kept);

                    for (int i = kept.Count - 1; i >= 0; i--)
                    {
                        FpsSessionSummary parsed = TryParseSessionLine(kept[i]);
                        if (parsed != null)
                        {
                            _lastCompleted = parsed;
                            break;
                        }
                    }
                }
                catch { }
            }
        }

        private List<string> ReadValidEntriesLocked()
        {
            List<string> kept = new List<string>();
            if (!File.Exists(_logFilePath)) return kept;

            DateTime cutoff = DateTime.Now.AddDays(-_retentionDays);
            string[] lines = File.ReadAllLines(_logFilePath, Utf8NoBom);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = (lines[i] ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                DateTime ts;
                if (TryParseLeadingTimestamp(line, out ts))
                {
                    if (ts >= cutoff) kept.Add(line);
                }
            }
            return kept;
        }

        private static void TrimEntriesList(List<string> entries, int maxCount)
        {
            if (entries.Count > maxCount)
            {
                entries.RemoveRange(0, entries.Count - maxCount);
            }
        }

        private void WritePrunedFileLocked(List<string> entries)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(BuildHeaderText());
            for (int i = 0; i < entries.Count; i++)
            {
                sb.AppendLine(entries[i]);
            }
            PlatformUtil.WriteTextAtomic(_logFilePath, sb.ToString());
        }

        private static string FormatSessionLine(FpsSessionSummary s)
        {
            string durStr = FormatDuration(s.DurationSec);
            string cpuStr = s.AvgCpuTempC > 0.5f ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}C", s.AvgCpuTempC) : "-";
            string gpuStr = s.AvgGpuTempC > 0.5f ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}C", s.AvgGpuTempC) : "-";
            string pingStr = s.AvgPingMs >= 0 ? (s.AvgPingMs.ToString(CultureInfo.InvariantCulture) + "ms") : "-";

            return string.Format(
                CultureInfo.InvariantCulture,
                "[{0}] [SESSION] app={1} dur={2}({3}s) frames={4} avg={5:0.0} low1={6:0.0} avg_low1={7:0.0} maxft={8:0.0}ms | cpu={9} gpu={10} ping={11} | src={12}",
                s.EndedLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                s.AppName,
                durStr,
                s.DurationSec,
                s.TotalFrames,
                s.AvgFps,
                s.OnePctLowFps,
                s.AvgOnePctLowFps,
                s.MaxFrameTimeMs,
                cpuStr,
                gpuStr,
                pingStr,
                s.Source);
        }

        private static FpsSessionSummary TryParseSessionLine(string line)
        {
            try
            {
                DateTime ts;
                if (!TryParseLeadingTimestamp(line, out ts)) return null;

                string app = ExtractToken(line, "app=");
                if (string.IsNullOrEmpty(app)) return null;

                float avg = ParseFloatToken(line, "avg=");
                float low1 = ParseFloatToken(line, "low1=");
                float avgLow1 = ParseFloatToken(line, "avg_low1=");
                int durSec = ParseDurationSec(ExtractToken(line, "dur="));

                if (avg <= 0f) return null;
                return new FpsSessionSummary
                {
                    AppName = app,
                    EndedLocal = ts,
                    DurationSec = durSec,
                    AvgFps = avg,
                    OnePctLowFps = low1 > 0f ? low1 : avgLow1,
                    AvgOnePctLowFps = avgLow1 > 0f ? avgLow1 : low1
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool TryParseLeadingTimestamp(string line, out DateTime ts)
        {
            ts = DateTime.MinValue;
            if (string.IsNullOrEmpty(line) || line[0] != '[') return false;
            int close = line.IndexOf(']');
            if (close <= 1) return false;
            string inner = line.Substring(1, close - 1);
            return DateTime.TryParseExact(inner, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out ts)
                || DateTime.TryParseExact(inner, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out ts);
        }

        private static string ExtractToken(string line, string prefix)
        {
            int idx = line.IndexOf(prefix, StringComparison.Ordinal);
            if (idx < 0) return "";
            int start = idx + prefix.Length;
            int end = line.IndexOf(' ', start);
            if (end < 0) end = line.Length;
            return line.Substring(start, end - start).Trim();
        }

        private static float ParseFloatToken(string line, string prefix)
        {
            string val = ExtractToken(line, prefix);
            float f;
            return float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : 0f;
        }

        private static int ParseDurationSec(string durToken)
        {
            if (string.IsNullOrEmpty(durToken)) return 0;
            int lp = durToken.IndexOf('(');
            int rp = durToken.IndexOf("s)", StringComparison.Ordinal);
            if (lp >= 0 && rp > lp + 1)
            {
                int sec;
                if (int.TryParse(durToken.Substring(lp + 1, rp - lp - 1), out sec)) return sec;
            }
            return 0;
        }

        private static string FormatDuration(int sec)
        {
            if (sec < 60) return sec.ToString(CultureInfo.InvariantCulture) + "s";
            int m = sec / 60;
            int s = sec % 60;
            if (m < 60) return string.Format(CultureInfo.InvariantCulture, "{0}m{1:00}s", m, s);
            int h = m / 60;
            m = m % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0}h{1:00}m", h, m);
        }

        private static bool IsProcessAlive(uint pid)
        {
            if (pid == 0) return false;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED;
            }
            try
            {
                uint code;
                if (!GetExitCodeProcess(hProc, out code)) return false;
                return code == STILL_ACTIVE;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        private static FpsSessionSummary CloneSummary(FpsSessionSummary s)
        {
            return new FpsSessionSummary
            {
                AppName = s.AppName,
                EndedLocal = s.EndedLocal,
                DurationSec = s.DurationSec,
                TotalFrames = s.TotalFrames,
                AvgFps = s.AvgFps,
                OnePctLowFps = s.OnePctLowFps,
                AvgOnePctLowFps = s.AvgOnePctLowFps,
                MaxFrameTimeMs = s.MaxFrameTimeMs,
                AvgCpuTempC = s.AvgCpuTempC,
                AvgGpuTempC = s.AvgGpuTempC,
                AvgPingMs = s.AvgPingMs,
                Source = s.Source
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            FlushActiveSession();
            _disposed = true;
        }
    }
}
