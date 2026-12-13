using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BatteryHub
{
    public sealed class BluetoothBatteryProvider : IBatteryProvider
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDevicePropertyW(
            IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData,
            ref DEVPROPKEY propertyKey,
            out uint propertyType,
            byte[] propertyBuffer,
            uint propertyBufferSize,
            out uint requiredSize,
            uint flags);

        [DllImport("setupapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        private static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery = new DEVPROPKEY
        {
            fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
            pid = 2
        };

        private static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        private static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new DEVPROPKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 2
        };

        private static readonly DEVPROPKEY DEVPKEY_Device_ContainerId = new DEVPROPKEY
        {
            fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
            pid = 2
        };

        private static readonly DEVPROPKEY DEVPKEY_Bluetooth_DeviceAddress = new DEVPROPKEY
        {
            fmtid = new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"),
            pid = 1
        };

        public string Name
        {
            get { return "Bluetooth"; }
        }

        public void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            IntPtr devInfo = SetupDiGetClassDevs(
                IntPtr.Zero,
                null,
                IntPtr.Zero,
                HidHelper.DIGCF_ALLCLASSES | HidHelper.DIGCF_PRESENT);

            if (devInfo == HidHelper.INVALID_HANDLE_VALUE)
            {
                diagnostics.Add("[Bluetooth] SetupDiGetClassDevs 失败");
                return;
            }

            int foundCount = 0;
            HashSet<string> seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                SP_DEVINFO_DATA devData = new SP_DEVINFO_DATA();
                devData.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                uint idx = 0;

                while (SetupDiEnumDeviceInfo(devInfo, idx++, ref devData))
                {
                    int batt = ReadByteProperty(devInfo, ref devData, DEVPKEY_Bluetooth_Battery);
                    if (batt < 0 || batt > 100) continue;

                    string name = ReadStringProperty(devInfo, ref devData, DEVPKEY_Device_FriendlyName);
                    if (string.IsNullOrEmpty(name))
                    {
                        name = ReadStringProperty(devInfo, ref devData, DEVPKEY_Device_DeviceDesc);
                    }
                    if (string.IsNullOrEmpty(name)) name = "蓝牙设备";

                    // Clean typical Windows suffix like " Hands-Free" or " Stereo"
                    string cleanName = CleanBluetoothSuffix(name);
                    string addr = ReadStringProperty(devInfo, ref devData, DEVPKEY_Bluetooth_DeviceAddress);
                    Guid containerId = ReadGuidProperty(devInfo, ref devData, DEVPKEY_Device_ContainerId);

                    string dedupeKey = !string.IsNullOrEmpty(addr)
                        ? ("addr:" + addr)
                        : (containerId != Guid.Empty ? ("cid:" + containerId.ToString("N")) : ("name:" + cleanName));

                    if (!seenKeys.Add(dedupeKey)) continue;

                    BatteryDevice dev = new BatteryDevice();
                    dev.Id = "bth:" + dedupeKey;
                    dev.RawName = cleanName;
                    dev.DisplayName = cleanName;
                    dev.ProviderName = "Bluetooth";
                    dev.Kind = HidHelper.GuessDeviceKindFromName(cleanName);
                    if (dev.Kind == DeviceKind.Unknown) dev.Kind = DeviceKind.Headset;
                    dev.Connection = ConnectionKind.Bluetooth;
                    dev.State = BatteryState.Normal;
                    dev.HasBattery = true;
                    dev.Percent = batt;
                    dev.DetailNote = !string.IsNullOrEmpty(addr) ? ("蓝牙 · " + addr) : "蓝牙无线连接";
                    dev.LastUpdatedUtc = DateTime.UtcNow;

                    results.Add(dev);
                    foundCount++;
                    diagnostics.Add(string.Format("[Bluetooth] {0}: {1}%", cleanName, batt));
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add("[Bluetooth] 枚举异常: " + ex.Message);
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }

            if (foundCount == 0)
            {
                diagnostics.Add("[Bluetooth] 未发现上报电量的已连接蓝牙设备");
            }
        }

        private static string CleanBluetoothSuffix(string name)
        {
            string s = name.Trim();
            string[] suffixes = { " Hands-Free AG Audio", " Hands-Free", " Stereo", " Avrcp Transport", " LE" };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (s.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase) && s.Length > suffixes[i].Length + 2)
                {
                    s = s.Substring(0, s.Length - suffixes[i].Length).Trim();
                }
            }
            return s;
        }

        private static int ReadByteProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            uint reqSize;
            byte[] buf = new byte[16];
            if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, buf, (uint)buf.Length, out reqSize, 0))
            {
                return -1;
            }
            if (reqSize >= 1) return buf[0];
            return -1;
        }

        private static string ReadStringProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            uint reqSize;
            byte[] probe = new byte[4];
            SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, probe, (uint)probe.Length, out reqSize, 0);
            if (reqSize == 0 || reqSize > 4096) return "";

            byte[] buf = new byte[reqSize];
            if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, buf, reqSize, out reqSize, 0))
            {
                return "";
            }
            string s = System.Text.Encoding.Unicode.GetString(buf);
            if (string.IsNullOrEmpty(s)) return "";
            int nul = s.IndexOf('\0');
            if (nul >= 0) s = s.Substring(0, nul);
            return s.Trim();
        }

        private static Guid ReadGuidProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
        {
            uint propType;
            uint reqSize;
            byte[] buf = new byte[16];
            if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out propType, buf, 16, out reqSize, 0))
            {
                return Guid.Empty;
            }
            if (reqSize != 16) return Guid.Empty;
            return new Guid(buf);
        }
    }
}
