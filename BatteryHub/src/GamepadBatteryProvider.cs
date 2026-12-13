using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BatteryHub
{
    public sealed class GamepadBatteryProvider : IBatteryProvider
    {
        private const byte BATTERY_DEVTYPE_GAMEPAD = 0x00;
        private const byte BATTERY_TYPE_DISCONNECTED = 0x00;
        private const byte BATTERY_TYPE_WIRED = 0x01;
        private const byte BATTERY_TYPE_ALKALINE = 0x02;
        private const byte BATTERY_TYPE_NIMH = 0x03;

        private const byte BATTERY_LEVEL_EMPTY = 0x00;
        private const byte BATTERY_LEVEL_LOW = 0x01;
        private const byte BATTERY_LEVEL_MEDIUM = 0x02;
        private const byte BATTERY_LEVEL_FULL = 0x03;

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_BATTERY_INFORMATION
        {
            public byte BatteryType;
            public byte BatteryLevel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState_14(uint dwUserIndex, out XINPUT_STATE pState);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
        private static extern uint XInputGetBatteryInformation_14(uint dwUserIndex, byte devType, out XINPUT_BATTERY_INFORMATION pBatteryInformation);

        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState_13(uint dwUserIndex, out XINPUT_STATE pState);

        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetBatteryInformation")]
        private static extern uint XInputGetBatteryInformation_13(uint dwUserIndex, byte devType, out XINPUT_BATTERY_INFORMATION pBatteryInformation);

        public string Name
        {
            get { return "Gamepad"; }
        }

        public void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            CollectXInput(results, diagnostics);
            CollectSonyHid(hidDevices, results, diagnostics);
        }

        private static void CollectXInput(List<BatteryDevice> results, List<string> diagnostics)
        {
            int found = 0;
            for (uint slot = 0; slot < 4; slot++)
            {
                XINPUT_STATE st;
                XINPUT_BATTERY_INFORMATION info;
                uint rcState;
                uint rcBatt;

                try
                {
                    rcState = XInputGetState_14(slot, out st);
                    rcBatt = XInputGetBatteryInformation_14(slot, BATTERY_DEVTYPE_GAMEPAD, out info);
                }
                catch
                {
                    try
                    {
                        rcState = XInputGetState_13(slot, out st);
                        rcBatt = XInputGetBatteryInformation_13(slot, BATTERY_DEVTYPE_GAMEPAD, out info);
                    }
                    catch
                    {
                        diagnostics.Add("[XInput] 未检测到 xinput1_4 / xinput1_3 运行库");
                        return;
                    }
                }

                if (rcState != 0 || rcBatt != 0) continue;
                if (info.BatteryType == BATTERY_TYPE_DISCONNECTED) continue;

                BatteryDevice dev = new BatteryDevice();
                dev.Id = "xinput:" + slot.ToString();
                dev.RawName = "Xbox 手柄 #" + (slot + 1).ToString();
                dev.DisplayName = dev.RawName;
                dev.ProviderName = "XInput";
                dev.Kind = DeviceKind.Gamepad;
                dev.HasBattery = true;

                if (info.BatteryType == BATTERY_TYPE_WIRED)
                {
                    dev.Connection = ConnectionKind.Wired;
                    dev.State = BatteryState.Full;
                    dev.Percent = 100;
                    dev.DetailNote = "有线连接";
                }
                else
                {
                    dev.Connection = (info.BatteryType == BATTERY_TYPE_ALKALINE || info.BatteryType == BATTERY_TYPE_NIMH)
                        ? ConnectionKind.XboxWireless
                        : ConnectionKind.Wireless24G;
                    dev.State = BatteryState.Normal;
                    dev.Percent = MapXInputLevel(info.BatteryLevel);
                    dev.DetailNote = string.Format("XInput 槽位 {0} · {1}", slot + 1, LevelText(info.BatteryLevel));
                }
                dev.LastUpdatedUtc = DateTime.UtcNow;

                results.Add(dev);
                found++;
                diagnostics.Add(string.Format("[XInput] 槽位 {0}: {1}% ({2})", slot + 1, dev.Percent, dev.Connection));
            }

            if (found == 0)
            {
                diagnostics.Add("[XInput] 无已连接 Xbox 手柄");
            }
        }

        private static int MapXInputLevel(byte lvl)
        {
            switch (lvl)
            {
                case BATTERY_LEVEL_EMPTY: return 5;
                case BATTERY_LEVEL_LOW: return 25;
                case BATTERY_LEVEL_MEDIUM: return 65;
                case BATTERY_LEVEL_FULL: return 100;
                default: return 50;
            }
        }

        private static string LevelText(byte lvl)
        {
            switch (lvl)
            {
                case BATTERY_LEVEL_EMPTY: return "电量极低";
                case BATTERY_LEVEL_LOW: return "电量偏低";
                case BATTERY_LEVEL_MEDIUM: return "中等电量";
                case BATTERY_LEVEL_FULL: return "电量充足";
                default: return "正常";
            }
        }

        private static void CollectSonyHid(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            for (int i = 0; i < hidDevices.Count; i++)
            {
                HidDeviceInfo d = hidDevices[i];
                if (d.VendorId != 0x054C) continue;
                if (d.UsagePage != 0x0001 || d.Usage != 0x0005) continue;

                bool isDualSense = (d.ProductId == 0x0CE6 || d.ProductId == 0x0DF2);
                bool isDs4 = (d.ProductId == 0x05C4 || d.ProductId == 0x09CC);
                if (!isDualSense && !isDs4) continue;

                IntPtr h = HidHelper.OpenDevice(d.Path, true, true);
                if (h == HidHelper.INVALID_HANDLE_VALUE) continue;

                try
                {
                    int len = Math.Max(64, (int)d.InputReportByteLength);
                    byte[] buf = new byte[len];
                    int read = HidHelper.ReadOverlapped(h, buf, len, 120);
                    if (read <= 0)
                    {
                        diagnostics.Add(string.Format("[Sony] {0:X4}:{1:X4} 读取超时", d.VendorId, d.ProductId));
                        continue;
                    }

                    int battPct = -1;
                    bool charging = false;
                    bool full = false;
                    bool bt = (len > 64 || buf[0] == 0x31 || buf[0] == 0x11);

                    if (isDualSense)
                    {
                        int offset = (buf[0] == 0x01 && read >= 56) ? 53 : ((buf[0] == 0x31 && read >= 57) ? 54 : -1);
                        if (offset >= 0)
                        {
                            byte raw = buf[offset];
                            int level = raw & 0x0F;
                            int status = (raw >> 4) & 0x0F;
                            battPct = Math.Min(100, level * 10 + 5);
                            charging = (status == 0x01);
                            full = (status == 0x02);
                            if (full) battPct = 100;
                        }
                    }
                    else if (isDs4)
                    {
                        int offset = (buf[0] == 0x01 && read >= 32) ? 30 : ((buf[0] == 0x11 && read >= 34) ? 32 : -1);
                        if (offset >= 0)
                        {
                            byte raw = buf[offset];
                            int level = raw & 0x0F;
                            bool cable = (raw & 0x10) != 0;
                            if (cable)
                            {
                                battPct = Math.Min(100, level * 10 + 5);
                                charging = level < 10;
                                full = level >= 10;
                            }
                            else
                            {
                                battPct = Math.Min(100, level * 10 + 5);
                            }
                        }
                    }

                    if (battPct >= 0)
                    {
                        string rawName = !string.IsNullOrEmpty(d.ProductName)
                            ? d.ProductName
                            : (isDualSense ? "DualSense 手柄" : "DualShock 4 手柄");

                        BatteryDevice dev = new BatteryDevice();
                        dev.Id = string.Format("sony:{0:X4}:{1:X4}", d.VendorId, d.ProductId);
                        dev.RawName = rawName;
                        dev.DisplayName = rawName;
                        dev.ProviderName = "Sony HID";
                        dev.Kind = DeviceKind.Gamepad;
                        dev.Connection = bt ? ConnectionKind.Bluetooth : ConnectionKind.Wired;
                        dev.HasBattery = true;
                        dev.Percent = battPct;
                        dev.State = full ? BatteryState.Full : (charging ? BatteryState.Charging : BatteryState.Normal);
                        dev.DetailNote = string.Format("VID {0:X4} · PID {1:X4}", d.VendorId, d.ProductId);
                        dev.LastUpdatedUtc = DateTime.UtcNow;

                        results.Add(dev);
                        diagnostics.Add(string.Format("[Sony] {0}: {1}% ({2})", rawName, battPct, dev.State));
                    }
                }
                finally
                {
                    HidHelper.CloseHandle(h);
                }
            }
        }
    }
}
