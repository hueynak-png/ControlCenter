using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace PowerModeSwitcher
{
    public class GameWatcher : IDisposable
    {
        private static readonly HashSet<string> IgnoredSystemProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "PowerModeSwitcher", "ApplicationFrameHost", "SystemSettings",
            "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost",
            "SearchHost", "LockApp", "Taskmgr", "cmd", "powershell", "conhost",
            "WindowsTerminal", "dwm", "csrss", "winlogon", "svchost", "msedgewebview2"
        };

        private readonly TrayController _controller;
        private readonly Dispatcher _dispatcher;
        private readonly AutoResetEvent _stopEvent = new AutoResetEvent(false);
        private readonly Thread _workerThread;

        private volatile bool _stopRequested;
        private volatile bool _autoEngaged;
        private volatile bool _userOverrodeSession;
        private volatile string _activeGameProcess;
        private string _previousModeId;
        private PowerMode _previousCustomSnapshot;

        public bool IsAutoEngaged { get { return _autoEngaged; } }
        public string DetectedGameProcess { get { return _activeGameProcess; } }

        public GameWatcher(TrayController controller)
        {
            _controller = controller;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _workerThread = new Thread(WatcherLoop);
            _workerThread.IsBackground = true;
            _workerThread.Priority = ThreadPriority.BelowNormal;
            _workerThread.Name = "PowerModeGameWatcher";
            _workerThread.Start();
        }

        public void NotifyManualModeSwitch(PowerMode mode)
        {
            if (_autoEngaged && (mode == null || !mode.GameBoost))
            {
                // User manually left game mode while game is still running; respect their choice
                _userOverrodeSession = true;
                _autoEngaged = false;
            }
        }

        public static List<string> GetRunningWindowedProcessNames()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> results = new List<string>();
            try
            {
                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.MainWindowTitle))
                        {
                            string name = p.ProcessName;
                            if (!string.IsNullOrEmpty(name) &&
                                !IgnoredSystemProcesses.Contains(name) &&
                                seen.Add(name))
                            {
                                results.Add(name);
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }

            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results;
        }

        private string FindRunningWatchedGame(bool enabled, string[] watchedList)
        {
            if (!enabled || watchedList == null || watchedList.Length == 0)
            {
                return null;
            }

            HashSet<string> watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < watchedList.Length; i++)
            {
                string norm = ConfigStore.NormalizeProcessName(watchedList[i]);
                if (norm.Length > 0) watched.Add(norm);
            }
            if (watched.Count == 0) return null;

            Process[] procs = Process.GetProcesses();
            string matched = null;
            try
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        string name = procs[i].ProcessName;
                        if (!string.IsNullOrEmpty(name) && watched.Contains(name))
                        {
                            matched = name;
                            break;
                        }
                    }
                    catch { }
                }
            }
            finally
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }
            return matched;
        }

        private void WatcherLoop()
        {
            while (!_stopRequested)
            {
                try
                {
                    bool enabled;
                    string[] watchedList;
                    _controller.GetWatchedGamesSnapshot(out enabled, out watchedList);

                    string runningGame = FindRunningWatchedGame(enabled, watchedList);
                    if (runningGame != null)
                    {
                        _activeGameProcess = runningGame;
                        if (!_autoEngaged && !_userOverrodeSession)
                        {
                            string capturedGame = runningGame;
                            _dispatcher.BeginInvoke(new Action(delegate()
                            {
                                if (!_stopRequested)
                                {
                                    HandleGameDetectedOnUi(capturedGame);
                                }
                            }));
                        }
                    }
                    else
                    {
                        bool hadState = _autoEngaged || _userOverrodeSession || _activeGameProcess != null;
                        _activeGameProcess = null;
                        _userOverrodeSession = false;
                        if (hadState && _autoEngaged)
                        {
                            _dispatcher.BeginInvoke(new Action(delegate()
                            {
                                if (!_stopRequested)
                                {
                                    HandleGameExitedOnUi();
                                }
                            }));
                        }
                    }
                }
                catch { }

                if (_stopEvent.WaitOne(3500)) break;
            }
        }

        private void HandleGameDetectedOnUi(string runningGame)
        {
            _activeGameProcess = runningGame;
            if (_autoEngaged || _userOverrodeSession) return;

            PowerMode gamingMode = _controller.FindGamingMode();
            if (gamingMode == null) return;

            PowerStateSnapshot snap = PowerManager.ReadCurrentState();
            PowerMode current = _controller.FindMatchingMode(snap);

            if (current != null && current.Id == gamingMode.Id)
            {
                return;
            }

            _previousModeId = current != null ? current.Id : null;
            _previousCustomSnapshot = current == null ? new PowerMode
            {
                Name = "原系统设置",
                AcDisplayMinutes = snap.AcDisplayMinutes,
                DcDisplayMinutes = snap.DcDisplayMinutes,
                AcSleepMinutes = snap.AcSleepMinutes,
                DcSleepMinutes = snap.DcSleepMinutes,
                PowerPlanPreference = snap.SchemeKind,
                GameBoost = false
            } : null;

            _autoEngaged = true;
            _controller.SwitchToModeInternal(gamingMode, true, true);
        }

        private void HandleGameExitedOnUi()
        {
            if (!_autoEngaged) return;

            _autoEngaged = false;
            PowerMode restoreMode = null;

            if (!string.IsNullOrEmpty(_previousModeId))
            {
                for (int i = 0; i < _controller.Config.Modes.Count; i++)
                {
                    if (_controller.Config.Modes[i].Id == _previousModeId)
                    {
                        restoreMode = _controller.Config.Modes[i];
                        break;
                    }
                }
            }

            if (restoreMode != null)
            {
                _controller.SwitchToModeInternal(restoreMode, true, true);
            }
            else if (_previousCustomSnapshot != null)
            {
                _controller.SwitchToModeInternal(_previousCustomSnapshot, false, true);
            }

            _previousModeId = null;
            _previousCustomSnapshot = null;
        }

        public void Dispose()
        {
            if (_stopRequested) return;
            _stopRequested = true;
            _stopEvent.Set();
            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(1000);
            }
            _stopEvent.Dispose();
        }
    }
}
