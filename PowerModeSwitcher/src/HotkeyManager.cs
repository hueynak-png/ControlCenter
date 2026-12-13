using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PowerModeSwitcher
{
    public sealed class HotkeyManager : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HotkeyToggleGameId = 1;
        private const int HotkeyTurnOffScreenId = 2;

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_G = 0x47;
        private const uint VK_L = 0x4C;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly Action _onToggleGameMode;
        private readonly Action _onTurnOffScreen;
        private bool _registered1;
        private bool _registered2;
        private bool _disposed;

        public HotkeyManager(Action onToggleGameMode, Action onTurnOffScreen)
        {
            _onToggleGameMode = onToggleGameMode;
            _onTurnOffScreen = onTurnOffScreen;

            CreateParams cp = new CreateParams();
            cp.Caption = "PowerModeSwitcherHotkeys";
            CreateHandle(cp);
        }

        public bool SetEnabled(bool enable)
        {
            if (_disposed || Handle == IntPtr.Zero) return false;

            if (!enable)
            {
                UnregisterAll();
                return true;
            }

            uint mods = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT;
            if (!_registered1)
            {
                _registered1 = RegisterHotKey(Handle, HotkeyToggleGameId, mods, VK_G);
            }
            if (!_registered2)
            {
                _registered2 = RegisterHotKey(Handle, HotkeyTurnOffScreenId, mods, VK_L);
            }
            return _registered1 || _registered2;
        }

        private void UnregisterAll()
        {
            if (Handle == IntPtr.Zero) return;
            if (_registered1)
            {
                try { UnregisterHotKey(Handle, HotkeyToggleGameId); } catch { }
                _registered1 = false;
            }
            if (_registered2)
            {
                try { UnregisterHotKey(Handle, HotkeyTurnOffScreenId); } catch { }
                _registered2 = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyToggleGameId && _onToggleGameMode != null)
                {
                    _onToggleGameMode();
                }
                else if (id == HotkeyTurnOffScreenId && _onTurnOffScreen != null)
                {
                    _onTurnOffScreen();
                }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnregisterAll();
            if (Handle != IntPtr.Zero)
            {
                try { DestroyHandle(); } catch { }
            }
        }
    }
}
