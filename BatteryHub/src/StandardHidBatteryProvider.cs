using System;
using System.Collections.Generic;

namespace BatteryHub
{
    public sealed class StandardHidBatteryProvider : IBatteryProvider
    {
        public string Name
        {
            get { return "Standard HID"; }
        }

        public void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            int count = 0;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < hidDevices.Count; i++)
            {
                HidDeviceInfo d = hidDevices[i];
                // Skip vendor-managed VIDs already handled cleanly
                if (d.VendorId == 0x5253 || d.VendorId == 0x3837 || d.VendorId == 0x046D || d.VendorId == 0x054C) continue;
                if (d.FeatureReportByteLength < 2) continue;

                IntPtr h = HidHelper.OpenDevice(d.Path, false, false);
                if (h == HidHelper.INVALID_HANDLE_VALUE) continue;

                try
                {
                    IntPtr ppd;
                    if (!HidHelper.HidD_GetPreparsedData(h, out ppd)) continue;

                    try
                    {
                        HidHelper.HIDP_CAPS caps;
                        if (HidHelper.HidP_GetCaps(ppd, out caps) < 0) continue;
                        if (caps.NumberFeatureValueCaps == 0) continue;

                        ushort len = caps.NumberFeatureValueCaps;
                        HidHelper.HIDP_VALUE_CAPS[] vcaps = new HidHelper.HIDP_VALUE_CAPS[len];
                        if (HidHelper.HidP_GetValueCaps(2 /* HidP_Feature */, vcaps, ref len, ppd) < 0) continue;

                        for (int c = 0; c < len; c++)
                        {
                            HidHelper.HIDP_VALUE_CAPS vc = vcaps[c];
                            ushort u = vc.UsageMin;
                            bool isGenericBatteryStrength = (vc.UsagePage == 0x0006 && u == 0x0020);
                            bool isBatterySystemPct = (vc.UsagePage == 0x0085 && (u == 0x0066 || u == 0x0065));
                            if (!isGenericBatteryStrength && !isBatterySystemPct) continue;

                            byte[] report = new byte[Math.Max(2, (int)caps.FeatureReportByteLength)];
                            report[0] = vc.ReportID;
                            if (!HidHelper.HidD_GetFeature(h, report, report.Length)) continue;

                            uint val;
                            int st = HidHelper.HidP_GetUsageValue(
                                2,
                                vc.UsagePage,
                                vc.LinkCollection,
                                u,
                                out val,
                                ppd,
                                report,
                                (uint)report.Length);
                            if (st < 0) continue;

                            int min = vc.LogicalMin;
                            int max = vc.LogicalMax > vc.LogicalMin ? vc.LogicalMax : 100;
                            int pct = (int)Math.Round(((double)val - min) * 100.0 / (max - min));
                            if (pct < 0) pct = 0;
                            if (pct > 100) pct = 100;

                            string key = string.Format("hid:{0:X4}:{1:X4}:{2}", d.VendorId, d.ProductId, d.SerialNumber ?? "");
                            if (!seen.Add(key)) break;

                            string rawName = !string.IsNullOrEmpty(d.ProductName)
                                ? d.ProductName
                                : string.Format("HID 外设 ({0:X4}:{1:X4})", d.VendorId, d.ProductId);

                            BatteryDevice dev = new BatteryDevice();
                            dev.Id = key;
                            dev.RawName = rawName;
                            dev.DisplayName = rawName;
                            dev.ProviderName = "Standard HID";
                            dev.Kind = HidHelper.GuessDeviceKindFromName(rawName);
                            if (dev.Kind == DeviceKind.Unknown) dev.Kind = DeviceKind.Other;
                            dev.Connection = ConnectionKind.Wireless24G;
                            dev.State = BatteryState.Normal;
                            dev.HasBattery = true;
                            dev.Percent = pct;
                            dev.DetailNote = string.Format("HID 电池页 0x{0:X4}", vc.UsagePage);
                            dev.LastUpdatedUtc = DateTime.UtcNow;

                            results.Add(dev);
                            count++;
                            diagnostics.Add(string.Format("[StdHID] {0}: {1}%", rawName, pct));
                            break;
                        }
                    }
                    finally
                    {
                        HidHelper.HidD_FreePreparsedData(ppd);
                    }
                }
                finally
                {
                    HidHelper.CloseHandle(h);
                }
            }

            if (count == 0)
            {
                diagnostics.Add("[StdHID] 未发现标准 HID 电池页外设");
            }
        }
    }
}
