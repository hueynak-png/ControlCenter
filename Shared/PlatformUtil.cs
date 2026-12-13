using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace LittleTools.Shared
{
    public static class PlatformUtil
    {
        private const string StartupRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ThemeRegPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("shell32.dll")]
        private static extern uint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        public static void EnableHighDpi()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        public static int GetTaskbarEdge()
        {
            try
            {
                APPBARDATA abd = new APPBARDATA();
                abd.cbSize = (uint)Marshal.SizeOf(typeof(APPBARDATA));
                if (SHAppBarMessage(5, ref abd) != 0)
                {
                    return (int)abd.uEdge;
                }
            }
            catch { }
            return -1;
        }

        public static bool IsSystemDarkMode()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ThemeRegPath, false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null) return Convert.ToInt32(val) == 0;
                    }
                }
            }
            catch { }
            return true;
        }

        public static bool ResolveIsDark(string themePreference)
        {
            if (string.Equals(themePreference, "dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(themePreference, "light", StringComparison.OrdinalIgnoreCase)) return false;
            return IsSystemDarkMode();
        }

        public static bool IsAutoStartEnabled(string appName, string executablePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(appName);
                    if (val == null) return false;
                    string actual = val.ToString().Trim();
                    string exeQuoted = "\"" + executablePath + "\"";
                    return actual.StartsWith(exeQuoted, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public static void SetAutoStart(string appName, string executablePath, bool enable)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRegPath, true))
            {
                if (key == null) return;
                if (enable)
                {
                    key.SetValue(appName, "\"" + executablePath + "\" --tray");
                }
                else
                {
                    if (key.GetValue(appName) != null)
                    {
                        key.DeleteValue(appName, false);
                    }
                }
            }
        }

        public static void WriteTextAtomic(string path, string content)
        {
            string tmpPath = path + ".tmp";
            File.WriteAllText(tmpPath, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmpPath, path, null, true);
                }
                catch
                {
                    File.Copy(tmpPath, path, true);
                    try { File.Delete(tmpPath); } catch { }
                }
            }
            else
            {
                File.Move(tmpPath, path);
            }
        }

        public static string FormatJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            bool escaped = false;
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped) { sb.Append(ch); escaped = false; continue; }
                if (ch == '\\' && inQuotes) { sb.Append(ch); escaped = true; continue; }
                if (ch == '"') { inQuotes = !inQuotes; sb.Append(ch); continue; }

                if (!inQuotes)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(' ', indent * 2);
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(' ', indent * 2);
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
