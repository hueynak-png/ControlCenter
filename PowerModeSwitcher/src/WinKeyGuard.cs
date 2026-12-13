using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PowerModeSwitcher
{
    public class WinKeyGuard : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const uint VK_LWIN = 0x5B;
        private const uint VK_RWIN = 0x5C;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        private const int TripleTapWindowMs = 650;
        private static readonly IntPtr MagicTag = new IntPtr(0x504D5357);

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        private readonly Dispatcher _dispatcher;
        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookId = IntPtr.Zero;
        private bool _winKeyDown;
        private int _tapCount;
        private int _lastTapTick;

        public bool IsActive { get { return _hookId != IntPtr.Zero; } }

        public WinKeyGuard()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _hookProc = HookCallback;
        }

        public void SetEnabled(bool enable)
        {
            if (enable)
            {
                if (_hookId != IntPtr.Zero) return;
                _winKeyDown = false;
                _tapCount = 0;

                IntPtr hMod = IntPtr.Zero;
                using (Process cur = Process.GetCurrentProcess())
                using (ProcessModule mod = cur.MainModule)
                {
                    if (mod != null)
                    {
                        hMod = GetModuleHandle(mod.ModuleName);
                    }
                }
                _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
            }
            else
            {
                if (_hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
                _winKeyDown = false;
                _tapCount = 0;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                KBDLLHOOKSTRUCT kbd = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                // Let our own synthetic Start-Menu trigger pass through untouched
                if (kbd.dwExtraInfo == MagicTag)
                {
                    return CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                int msg = wParam.ToInt32();
                bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                if (kbd.vkCode == VK_LWIN || kbd.vkCode == VK_RWIN)
                {
                    if (isDown)
                    {
                        if (!_winKeyDown)
                        {
                            _winKeyDown = true;
                            int now = Environment.TickCount;
                            int delta = unchecked(now - _lastTapTick);
                            if (_tapCount == 0 || delta < 0 || delta > TripleTapWindowMs)
                            {
                                _tapCount = 1;
                            }
                            else
                            {
                                _tapCount++;
                            }
                            _lastTapTick = now;
                        }
                        return new IntPtr(1);
                    }
                    else if (isUp)
                    {
                        _winKeyDown = false;
                        if (_tapCount >= 3)
                        {
                            _tapCount = 0;
                            _dispatcher.BeginInvoke(new Action(SendSyntheticWinTap));
                        }
                        return new IntPtr(1);
                    }
                }
                else if (isDown && _tapCount > 0)
                {
                    // Another key was pressed between Win taps; reset count to prevent false triggers in-game
                    _tapCount = 0;
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private static void SendSyntheticWinTap()
        {
            try
            {
                INPUT[] inputs = new INPUT[2];
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].U.ki.wVk = (ushort)VK_LWIN;
                inputs[0].U.ki.dwFlags = 0;
                inputs[0].U.ki.dwExtraInfo = MagicTag;

                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].U.ki.wVk = (ushort)VK_LWIN;
                inputs[1].U.ki.dwFlags = KEYEVENTF_KEYUP;
                inputs[1].U.ki.dwExtraInfo = MagicTag;

                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            }
            catch { }
        }

        public void Dispose()
        {
            SetEnabled(false);
        }
    }
}
