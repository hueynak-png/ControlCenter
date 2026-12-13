using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BatteryHub
{
    public sealed class LogitechHidppProvider : IBatteryProvider
    {
        public string Name
        {
            get { return "Logitech HID++"; }
        }

        public void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            List<HidDeviceInfo> candidates = new List<HidDeviceInfo>();
            for (int i = 0; i < hidDevices.Count; i++)
            {
                HidDeviceInfo d = hidDevices[i];
                if (d.VendorId == 0x046D && d.UsagePage == 0xFF00 && (d.OutputReportByteLength >= 20 || d.OutputReportByteLength == 7))
                {
                    candidates.Add(d);
                }
            }

            if (candidates.Count == 0)
            {
                diagnostics.Add("[Logitech] 未发现罗技 HID++ 设备");
                return;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < candidates.Count; i++)
            {
                HidDeviceInfo ep = candidates[i];
                bool isReceiver = (ep.ProductId == 0xC52B || ep.ProductId == 0xC534 || ep.ProductId == 0xC539 ||
                                   ep.ProductId == 0xC547 || ep.ProductId == 0xC548);

                byte[] slots = isReceiver ? new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06 } : new byte[] { 0xFF };
                for (int s = 0; s < slots.Length; s++)
                {
                    BatteryDevice dev = ProbeSlot(ep, slots[s], isReceiver, diagnostics);
                    if (dev != null && seen.Add(dev.Id))
                    {
                        results.Add(dev);
                    }
                }
            }
        }

        private static BatteryDevice ProbeSlot(HidDeviceInfo ep, byte devIdx, bool isReceiver, List<string> diagnostics)
        {
            IntPtr h = HidHelper.OpenDevice(ep.Path, true, true);
            if (h == HidHelper.INVALID_HANDLE_VALUE) return null;

            try
            {
                // Try Unified Battery (0x1004) first, then Battery Status (0x1000)
                byte[] res;
                byte featIdx;
                if (TryGetFeatureIndex(h, ep, devIdx, 0x1004, out featIdx))
                {
                    if (SendHidpp20(h, ep, devIdx, featIdx, 0x10, null, out res) && res.Length >= 8)
                    {
                        int pct = res[4];
                        int status = res[6]; // 0 discharging, 1 charging, 2 slow charge, 3 complete
                        if (pct >= 0 && pct <= 100)
                        {
                            return BuildDevice(ep, devIdx, isReceiver, pct, status == 1 || status == 2, status == 3, diagnostics);
                        }
                    }
                }

                if (TryGetFeatureIndex(h, ep, devIdx, 0x1000, out featIdx))
                {
                    if (SendHidpp20(h, ep, devIdx, featIdx, 0x00, null, out res) && res.Length >= 7)
                    {
                        int pct = res[4];
                        int status = res[6];
                        if (pct >= 0 && pct <= 100)
                        {
                            return BuildDevice(ep, devIdx, isReceiver, pct, status == 1 || status == 2, status == 3, diagnostics);
                        }
                    }
                }
            }
            finally
            {
                HidHelper.CloseHandle(h);
            }
            return null;
        }

        private static BatteryDevice BuildDevice(
            HidDeviceInfo ep,
            byte devIdx,
            bool isReceiver,
            int pct,
            bool charging,
            bool full,
            List<string> diagnostics)
        {
            string rawName = string.IsNullOrEmpty(ep.ProductName)
                ? string.Format("Logitech {0:X4}", ep.ProductId)
                : ep.ProductName;

            BatteryDevice dev = new BatteryDevice();
            dev.Id = string.Format("logi:{0:X4}:{1:X2}", ep.ProductId, devIdx);
            dev.RawName = rawName;
            dev.DisplayName = rawName;
            dev.ProviderName = "Logitech HID++";
            dev.Kind = HidHelper.GuessDeviceKindFromName(rawName);
            if (dev.Kind == DeviceKind.Unknown) dev.Kind = DeviceKind.Mouse;
            dev.Connection = isReceiver ? ConnectionKind.Wireless24G : ConnectionKind.Wired;
            dev.HasBattery = true;
            dev.Percent = pct;
            dev.State = full ? BatteryState.Full : (charging ? BatteryState.Charging : BatteryState.Normal);
            dev.DetailNote = string.Format("HID++ 2.0 · 槽位 0x{0:X2}", devIdx);
            dev.LastUpdatedUtc = DateTime.UtcNow;

            diagnostics.Add(string.Format("[Logitech] {0} (slot 0x{1:X2}): {2}%", rawName, devIdx, pct));
            return dev;
        }

        private static bool TryGetFeatureIndex(IntPtr h, HidDeviceInfo ep, byte devIdx, ushort featureId, out byte featureIndex)
        {
            featureIndex = 0;
            byte[] args = new byte[] { (byte)((featureId >> 8) & 0xFF), (byte)(featureId & 0xFF), 0x00 };
            byte[] res;
            if (!SendHidpp20(h, ep, devIdx, 0x00, 0x00, args, out res)) return false;
            if (res.Length >= 5 && res[4] != 0)
            {
                featureIndex = res[4];
                return true;
            }
            return false;
        }

        private static bool SendHidpp20(IntPtr h, HidDeviceInfo ep, byte devIdx, byte featIdx, byte funcAndSw, byte[] args, out byte[] response)
        {
            response = null;
            bool useLong = ep.OutputReportByteLength >= 20;
            int outLen = useLong ? Math.Max(20, (int)ep.OutputReportByteLength) : 7;
            byte[] tx = new byte[outLen];
            tx[0] = (byte)(useLong ? 0x11 : 0x10);
            tx[1] = devIdx;
            tx[2] = featIdx;
            tx[3] = (byte)((funcAndSw & 0xF0) | 0x0A); // SW ID = 0xA
            if (args != null)
            {
                for (int i = 0; i < args.Length && (4 + i) < tx.Length; i++)
                {
                    tx[4 + i] = args[i];
                }
            }

            if (!HidHelper.WriteOverlapped(h, tx, outLen, 120)) return false;

            int inLen = Math.Max(20, (int)ep.InputReportByteLength);
            byte[] rx = new byte[inLen];
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 150)
            {
                int n = HidHelper.ReadOverlapped(h, rx, inLen, 100);
                if (n < 7) break;
                if ((rx[0] == 0x10 || rx[0] == 0x11) && rx[1] == devIdx)
                {
                    if (rx[2] == 0xFF) return false; // HID++ error
                    if (rx[2] == featIdx)
                    {
                        response = rx;
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
