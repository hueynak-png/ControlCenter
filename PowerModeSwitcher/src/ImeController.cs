using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace PowerModeSwitcher
{
    public class ImeController : IDisposable
    {
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint WM_IME_CONTROL = 0x0283;
        private const int IMC_SETCONVERSIONMODE = 0x0002;
        private const int IMC_SETOPENSTATUS = 0x0006;
        private const uint SPI_SETDEFAULTINPUTLANG = 0x005A;
        private const int IME_CMODE_NATIVE_SYMBOL = 0x0401;
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll")]
        private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref IntPtr pvParam, uint fWinIni);

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        private readonly DispatcherTimer _guardTimer;
        private readonly WinEventDelegate _winEventDelegate;
        private readonly uint _selfPid;
        private IntPtr _winEventHook = IntPtr.Zero;
        private IntPtr _hklEnglish = IntPtr.Zero;
        private IntPtr _hklChinese = IntPtr.Zero;
        private bool _lockedEnglish;

        public bool IsEnglishLocked { get { return _lockedEnglish; } }

        public ImeController()
        {
            _selfPid = (uint)Process.GetCurrentProcess().Id;
            _winEventDelegate = OnForegroundChanged;
            DiscoverLayouts();

            _guardTimer = new DispatcherTimer();
            _guardTimer.Interval = TimeSpan.FromMilliseconds(2500);
            _guardTimer.Tick += GuardTimer_Tick;
        }

        private void OnForegroundChanged(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (!_lockedEnglish) return;
            EnforceEnglishOnForeground();
        }

        private void DiscoverLayouts()
        {
            try
            {
                int count = GetKeyboardLayoutList(0, null);
                if (count <= 0) return;
                IntPtr[] list = new IntPtr[count];
                GetKeyboardLayoutList(count, list);

                for (int i = 0; i < list.Length; i++)
                {
                    int langId = (int)(list[i].ToInt64() & 0xFFFF);
                    int primary = langId & 0x03FF;
                    if (_hklEnglish == IntPtr.Zero && (langId == 0x0409 || primary == 0x09))
                    {
                        _hklEnglish = list[i];
                    }
                    if (_hklChinese == IntPtr.Zero && (langId == 0x0804 || primary == 0x04))
                    {
                        _hklChinese = list[i];
                    }
                }
            }
            catch { }
        }

        public void SetEnglishLock(bool enable)
        {
            DiscoverLayouts();

            if (enable)
            {
                _lockedEnglish = true;
                if (_hklEnglish != IntPtr.Zero)
                {
                    IntPtr hkl = _hklEnglish;
                    SystemParametersInfo(SPI_SETDEFAULTINPUTLANG, 0, ref hkl, 0);
                }
                if (_winEventHook == IntPtr.Zero)
                {
                    _winEventHook = SetWinEventHook(
                        EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                        IntPtr.Zero, _winEventDelegate, 0, 0, WINEVENT_OUTOFCONTEXT);
                }
                EnforceEnglishOnForeground();
                _guardTimer.Start();
            }
            else if (_lockedEnglish)
            {
                _lockedEnglish = false;
                _guardTimer.Stop();
                if (_winEventHook != IntPtr.Zero)
                {
                    UnhookWinEvent(_winEventHook);
                    _winEventHook = IntPtr.Zero;
                }
                RestoreChinese();
            }
        }

        private void GuardTimer_Tick(object sender, EventArgs e)
        {
            if (!_lockedEnglish) return;
            EnforceEnglishOnForeground();
        }

        private void EnforceEnglishOnForeground()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return;

                uint pid;
                uint tid = GetWindowThreadProcessId(fg, out pid);
                // Do not fight typing inside our own settings popover
                if (pid == _selfPid) return;

                IntPtr target = ResolveFocusWindow(fg, tid);
                if (_hklEnglish != IntPtr.Zero)
                {
                    IntPtr curHkl = GetKeyboardLayout(tid);
                    int curLang = (int)(curHkl.ToInt64() & 0xFFFF);
                    if (curLang != (int)(_hklEnglish.ToInt64() & 0xFFFF))
                    {
                        PostMessage(target, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, _hklEnglish);
                        if (target != fg)
                        {
                            PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, _hklEnglish);
                        }
                    }
                }
                else
                {
                    // Fallback if only Chinese IME is installed: force alphanumeric mode
                    SetImeConversion(target, false);
                }
            }
            catch { }
        }

        private void RestoreChinese()
        {
            try
            {
                if (_hklChinese != IntPtr.Zero)
                {
                    IntPtr hkl = _hklChinese;
                    SystemParametersInfo(SPI_SETDEFAULTINPUTLANG, 0, ref hkl, 0);
                }

                ApplyChineseToForeground();

                // Follow-up pass after game window finishes tearing down and desktop/app regains focus
                DispatcherTimer followUp = new DispatcherTimer();
                int ticks = 0;
                followUp.Interval = TimeSpan.FromMilliseconds(300);
                followUp.Tick += delegate(object s, EventArgs e)
                {
                    ticks++;
                    if (_lockedEnglish)
                    {
                        followUp.Stop();
                        return;
                    }
                    ApplyChineseToForeground();
                    if (ticks >= 3)
                    {
                        followUp.Stop();
                    }
                };
                followUp.Start();
            }
            catch { }
        }

        private void ApplyChineseToForeground()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return;

                uint pid;
                uint tid = GetWindowThreadProcessId(fg, out pid);
                IntPtr target = ResolveFocusWindow(fg, tid);

                if (_hklChinese != IntPtr.Zero)
                {
                    IntPtr curHkl = GetKeyboardLayout(tid);
                    int curLang = (int)(curHkl.ToInt64() & 0xFFFF);
                    if (curLang != (int)(_hklChinese.ToInt64() & 0xFFFF))
                    {
                        PostMessage(target, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, _hklChinese);
                        if (target != fg)
                        {
                            PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, _hklChinese);
                        }
                    }
                }

                SetImeConversion(target, true);
            }
            catch { }
        }

        private static IntPtr ResolveFocusWindow(IntPtr fg, uint tid)
        {
            try
            {
                GUITHREADINFO gti = new GUITHREADINFO();
                gti.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero)
                {
                    return gti.hwndFocus;
                }
            }
            catch { }
            return fg;
        }

        private static void SetImeConversion(IntPtr hwnd, bool chineseNative)
        {
            if (hwnd == IntPtr.Zero) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    IntPtr imeWnd = ImmGetDefaultIMEWnd(hwnd);
                    if (imeWnd == IntPtr.Zero) return;
                    IntPtr ignored;
                    if (chineseNative)
                    {
                        SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_SETOPENSTATUS), new IntPtr(1), 0x0002, 120, out ignored);
                        SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_SETCONVERSIONMODE), new IntPtr(IME_CMODE_NATIVE_SYMBOL), 0x0002, 120, out ignored);
                    }
                    else
                    {
                        SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_SETCONVERSIONMODE), IntPtr.Zero, 0x0002, 120, out ignored);
                    }
                }
                catch { }
            });
        }

        public void Dispose()
        {
            _guardTimer.Stop();
            if (_winEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }
            if (_lockedEnglish)
            {
                _lockedEnglish = false;
                if (_hklChinese != IntPtr.Zero)
                {
                    IntPtr hkl = _hklChinese;
                    SystemParametersInfo(SPI_SETDEFAULTINPUTLANG, 0, ref hkl, 0);
                }
                ApplyChineseToForeground();
            }
        }
    }
}
