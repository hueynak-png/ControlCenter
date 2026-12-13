using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PowerModeSwitcher
{
    public struct PowerStateSnapshot
    {
        public Guid SchemeGuid;
        public string SchemeName;
        public string SchemeKind; // "balanced", "high", "ultimate", "other"
        public int AcDisplayMinutes;
        public int DcDisplayMinutes;
        public int AcSleepMinutes;
        public int DcSleepMinutes;
        public bool HasBattery;
        public bool IsOnAcPower;
    }

    public static class PowerManager
    {
        private static readonly Guid SCHEME_BALANCED = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        private static readonly Guid SCHEME_HIGH = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        private static readonly Guid SCHEME_ULTIMATE_BUILTIN = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        private static readonly Guid SUB_VIDEO = new Guid("7516b95f-f776-4464-8c53-06167f40cc99");
        private static readonly Guid VIDEOIDLE = new Guid("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");

        private static readonly Guid SUB_SLEEP = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
        private static readonly Guid STANDBYIDLE = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");

        private static readonly Guid SUB_PCIEXPRESS = new Guid("501a4d13-42af-4429-9fd1-a8218c268e20");
        private static readonly Guid ASPM = new Guid("ee12f906-d277-404b-b6da-e5fa1a576df5");

        private static readonly Guid SUB_USB = new Guid("2a737441-1930-4402-8d77-b2bebba308a3");
        private static readonly Guid USBSELECTIVESUSPEND = new Guid("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

        private const uint ACCESS_SCHEME = 16;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MONITORPOWER = 0xF170;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid SchemeGuid);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerEnumerate(
            IntPtr RootPowerKey,
            IntPtr SchemeGuid,
            IntPtr SubGroupOfPowerSettingsGuid,
            uint AccessFlags,
            uint Index,
            byte[] Buffer,
            ref uint BufferSize);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerReadACValueIndex(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            ref Guid SubGroupOfPowerSettingsGuid,
            ref Guid PowerSettingGuid,
            out uint AcValueIndex);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerReadDCValueIndex(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            ref Guid SubGroupOfPowerSettingsGuid,
            ref Guid PowerSettingGuid,
            out uint DcValueIndex);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerWriteACValueIndex(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            ref Guid SubGroupOfPowerSettingsGuid,
            ref Guid PowerSettingGuid,
            uint AcValueIndex);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerWriteDCValueIndex(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            ref Guid SubGroupOfPowerSettingsGuid,
            ref Guid PowerSettingGuid,
            uint DcValueIndex);

        [DllImport("powrprof.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint PowerReadFriendlyName(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            IntPtr SubGroupOfPowerSettingsGuid,
            IntPtr PowerSettingGuid,
            byte[] Buffer,
            ref uint BufferSize);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendNotifyMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        private static Guid GetActiveSchemeGuid()
        {
            IntPtr ptr = IntPtr.Zero;
            uint res = PowerGetActiveScheme(IntPtr.Zero, out ptr);
            if (res != 0 || ptr == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法读取当前 Windows 电源方案（错误码: " + res + "）。");
            }
            try
            {
                return (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
            }
            finally
            {
                LocalFree(ptr);
            }
        }

        private static List<Guid> EnumerateSchemes()
        {
            List<Guid> list = new List<Guid>();
            byte[] buf = new byte[16];
            for (uint idx = 0; idx < 64; idx++)
            {
                uint size = 16;
                uint res = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, idx, buf, ref size);
                if (res != 0) break;
                list.Add(new Guid(buf));
            }
            return list;
        }

        private static string GetSchemeFriendlyName(Guid scheme)
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size);
            if (size == 0) return "当前电源方案";

            byte[] buffer = new byte[size];
            uint res = PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size);
            if (res != 0) return "当前电源方案";

            return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        }

        private static string ClassifyScheme(Guid guid, string name)
        {
            if (guid == SCHEME_BALANCED) return "balanced";
            if (guid == SCHEME_HIGH) return "high";
            if (guid == SCHEME_ULTIMATE_BUILTIN) return "ultimate";

            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("卓越") || n.Contains("ultimate")) return "ultimate";
            if (n.Contains("高性能") || n.Contains("high performance")) return "high";
            if (n.Contains("平衡") || n.Contains("balanced")) return "balanced";
            return "other";
        }

        private static Guid ResolveTargetScheme(string planPreference, Guid fallback)
        {
            if (string.IsNullOrEmpty(planPreference)) return fallback;

            List<Guid> all = EnumerateSchemes();
            Guid? balanced = null;
            Guid? high = null;
            Guid? ultimate = null;

            for (int i = 0; i < all.Count; i++)
            {
                Guid g = all[i];
                string kind = ClassifyScheme(g, GetSchemeFriendlyName(g));
                if (kind == "balanced" && !balanced.HasValue) balanced = g;
                else if (kind == "high" && !high.HasValue) high = g;
                else if (kind == "ultimate" && !ultimate.HasValue) ultimate = g;
            }

            if (string.Equals(planPreference, "ultimate", StringComparison.OrdinalIgnoreCase))
            {
                if (ultimate.HasValue) return ultimate.Value;
                if (high.HasValue) return high.Value;
                return fallback;
            }
            if (string.Equals(planPreference, "high", StringComparison.OrdinalIgnoreCase))
            {
                if (high.HasValue) return high.Value;
                if (ultimate.HasValue) return ultimate.Value;
                return fallback;
            }
            if (string.Equals(planPreference, "balanced", StringComparison.OrdinalIgnoreCase))
            {
                if (balanced.HasValue) return balanced.Value;
                return fallback;
            }

            return fallback;
        }

        private static int SecondsToMinutes(uint seconds)
        {
            if (seconds == 0) return 0;
            return (int)Math.Max(1, Math.Round(seconds / 60.0));
        }

        public static PowerStateSnapshot ReadCurrentState()
        {
            Guid scheme = GetActiveSchemeGuid();
            string name = GetSchemeFriendlyName(scheme);
            Guid subVideo = SUB_VIDEO;
            Guid videoIdle = VIDEOIDLE;
            Guid subSleep = SUB_SLEEP;
            Guid standbyIdle = STANDBYIDLE;

            uint acVideo = 0, dcVideo = 0, acSleep = 0, dcSleep = 0;
            PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subVideo, ref videoIdle, out acVideo);
            PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subVideo, ref videoIdle, out dcVideo);
            PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subSleep, ref standbyIdle, out acSleep);
            PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subSleep, ref standbyIdle, out dcSleep);

            SYSTEM_POWER_STATUS sps;
            bool hasBattery = false;
            bool isOnAc = true;
            if (GetSystemPowerStatus(out sps))
            {
                hasBattery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255;
                isOnAc = sps.ACLineStatus != 0;
            }

            PowerStateSnapshot snap = new PowerStateSnapshot();
            snap.SchemeGuid = scheme;
            snap.SchemeName = name;
            snap.SchemeKind = ClassifyScheme(scheme, name);
            snap.AcDisplayMinutes = SecondsToMinutes(acVideo);
            snap.DcDisplayMinutes = SecondsToMinutes(dcVideo);
            snap.AcSleepMinutes = SecondsToMinutes(acSleep);
            snap.DcSleepMinutes = SecondsToMinutes(dcSleep);
            snap.HasBattery = hasBattery;
            snap.IsOnAcPower = isOnAc;
            return snap;
        }

        public static void ApplyMode(PowerMode mode)
        {
            if (mode == null) throw new ArgumentNullException("mode");

            Guid current = GetActiveSchemeGuid();
            Guid scheme = ResolveTargetScheme(mode.PowerPlanPreference, current);

            Guid subVideo = SUB_VIDEO;
            Guid videoIdle = VIDEOIDLE;
            Guid subSleep = SUB_SLEEP;
            Guid standbyIdle = STANDBYIDLE;

            uint acVideoSec = (uint)Math.Max(0, mode.AcDisplayMinutes) * 60u;
            uint dcVideoSec = (uint)Math.Max(0, mode.DcDisplayMinutes) * 60u;
            uint acSleepSec = (uint)Math.Max(0, mode.AcSleepMinutes) * 60u;
            uint dcSleepSec = (uint)Math.Max(0, mode.DcSleepMinutes) * 60u;

            uint r1 = PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subVideo, ref videoIdle, acVideoSec);
            uint r2 = PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subVideo, ref videoIdle, dcVideoSec);
            uint r3 = PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subSleep, ref standbyIdle, acSleepSec);
            uint r4 = PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subSleep, ref standbyIdle, dcSleepSec);

            if (r1 != 0 || r2 != 0 || r3 != 0 || r4 != 0)
            {
                throw new InvalidOperationException(
                    string.Format("写入电源设置失败（错误码: {0}, {1}, {2}, {3}）。", r1, r2, r3, r4));
            }

            if (mode.GameBoost)
            {
                // Ensure PCIe ASPM is Off (0) and USB selective suspend is Disabled (0) on AC
                Guid subPcie = SUB_PCIEXPRESS;
                Guid aspm = ASPM;
                PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subPcie, ref aspm, 0u);

                Guid subUsb = SUB_USB;
                Guid usbSusp = USBSELECTIVESUSPEND;
                PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subUsb, ref usbSusp, 0u);
            }

            uint rApply = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
            if (rApply != 0)
            {
                throw new InvalidOperationException("激活电源方案失败（错误码: " + rApply + "）。");
            }
        }

        public static void TurnOffMonitorNow()
        {
            SendNotifyMessage(HWND_BROADCAST, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
        }

        // Returns null on success or user-cancelled UAC; returns error message only on real failure.
        public static string RebootToBios(out bool cancelledByUser)
        {
            cancelledByUser = false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "shutdown.exe";
                psi.Arguments = "/r /fw /t 0";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(5000);
                        if (p.HasExited && p.ExitCode != 0)
                        {
                            return "系统返回错误码 " + p.ExitCode + "（请确认主板以 UEFI 模式启动）。";
                        }
                    }
                }
                return null;
            }
            catch (Win32Exception ex)
            {
                // 1223 = ERROR_CANCELLED (user clicked No on UAC prompt)
                if (ex.NativeErrorCode == 1223)
                {
                    cancelledByUser = true;
                    return null;
                }
                return ex.Message;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static string FormatMinutes(int minutes)
        {
            if (minutes <= 0) return "从不";
            if (minutes < 60) return minutes + " 分钟";
            int hours = minutes / 60;
            int rem = minutes % 60;
            if (rem == 0) return hours + " 小时";
            return hours + " 小时 " + rem + " 分钟";
        }

        public static string FormatPlanKind(string kind)
        {
            if (string.Equals(kind, "ultimate", StringComparison.OrdinalIgnoreCase)) return "卓越性能";
            if (string.Equals(kind, "high", StringComparison.OrdinalIgnoreCase)) return "高性能";
            return "平衡";
        }
    }
}
