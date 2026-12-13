using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace BatteryHub
{
    public sealed class MchoseBatteryProvider : IBatteryProvider
    {
        private static readonly object PacingLock = new object();
        private static long _lastTxTick;

        public string Name
        {
            get { return "MCHOSE HID"; }
        }

        public void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics)
        {
            Dictionary<string, List<HidDeviceInfo>> groups = new Dictionary<string, List<HidDeviceInfo>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < hidDevices.Count; i++)
            {
                HidDeviceInfo d = hidDevices[i];
                if (d.VendorId != 0x5253 && d.VendorId != 0x3837) continue;

                string key = string.Format("{0:X4}:{1:X4}:{2}", d.VendorId, d.ProductId, d.SerialNumber ?? "");
                List<HidDeviceInfo> list;
                if (!groups.TryGetValue(key, out list))
                {
                    list = new List<HidDeviceInfo>();
                    groups[key] = list;
                }
                list.Add(d);
            }

            if (groups.Count == 0)
            {
                diagnostics.Add("[MCHOSE] 未发现 0x5253 / 0x3837 HID 设备");
                return;
            }

            foreach (KeyValuePair<string, List<HidDeviceInfo>> kv in groups)
            {
                HidDeviceInfo classicEp = PickClassicEndpoint(kv.Value);
                HidDeviceInfo newEp = PickNewProtocolEndpoint(kv.Value);

                if (classicEp != null)
                {
                    BatteryDevice dev = QueryClassicDevice(classicEp, diagnostics);
                    if (dev != null)
                    {
                        results.Add(dev);
                        continue;
                    }
                }

                if (newEp != null && newEp.VendorId == 0x3837)
                {
                    BatteryDevice dev = QueryNewProtocolDevice(newEp, diagnostics);
                    if (dev != null)
                    {
                        results.Add(dev);
                        continue;
                    }
                }

                HidDeviceInfo first = kv.Value[0];
                diagnostics.Add(string.Format("[MCHOSE] {0} ({1:X4}:{2:X4}) 无可用电量通信端点",
                    string.IsNullOrEmpty(first.ProductName) ? "未知设备" : first.ProductName,
                    first.VendorId,
                    first.ProductId));
            }
        }

        private static HidDeviceInfo PickClassicEndpoint(List<HidDeviceInfo> list)
        {
            HidDeviceInfo fallback = null;
            for (int i = 0; i < list.Count; i++)
            {
                HidDeviceInfo d = list[i];
                if ((d.UsagePage == 0xFF01 || d.UsagePage == 0xFF0B) && d.FeatureReportByteLength >= 21)
                {
                    if (d.UsagePage == 0xFF01) return d;
                    if (fallback == null) fallback = d;
                }
            }
            return fallback;
        }

        private static HidDeviceInfo PickNewProtocolEndpoint(List<HidDeviceInfo> list)
        {
            HidDeviceInfo fallback = null;
            for (int i = 0; i < list.Count; i++)
            {
                HidDeviceInfo d = list[i];
                if ((d.UsagePage == 0xFF01 || d.UsagePage == 0xFF0B) &&
                    d.FeatureReportByteLength < 21 &&
                    d.InputReportByteLength >= 64 &&
                    d.OutputReportByteLength >= 64)
                {
                    if (d.UsagePage == 0xFF0B) return d;
                    if (fallback == null) fallback = d;
                }
            }
            return fallback;
        }

        private static void Pace()
        {
            lock (PacingLock)
            {
                long now = Environment.TickCount;
                long elapsed = unchecked((uint)((int)now - (int)_lastTxTick));
                if (_lastTxTick != 0 && elapsed < 25)
                {
                    Thread.Sleep((int)(25 - elapsed));
                }
                _lastTxTick = Environment.TickCount;
            }
        }

        private static BatteryDevice QueryClassicDevice(HidDeviceInfo ep, List<string> diagnostics)
        {
            IntPtr h = HidHelper.OpenDevice(ep.Path, true, false);
            if (h == HidHelper.INVALID_HANDLE_VALUE)
            {
                diagnostics.Add(string.Format("[MCHOSE] 打开设备失败 VID={0:X4} PID={1:X4} UP={2:X4} Err={3}",
                    ep.VendorId, ep.ProductId, ep.UsagePage, Marshal.GetLastWin32Error()));
                return null;
            }

            try
            {
                int reportLen = Math.Max(21, (int)ep.FeatureReportByteLength);
                byte[] idPayload = null;
                bool hasEcho = false;

                for (int wake = 0; wake < 2; wake++)
                {
                    byte[] p;
                    if (QueryClassicFeature(h, reportLen, 0x06, out p))
                    {
                        hasEcho = true;
                        idPayload = p;
                        ushort innerVid = (ushort)(p[0] | (p[1] << 8));
                        if (innerVid != 0) break;
                    }
                    if (wake == 0) Thread.Sleep(80);
                }

                string rawName = string.IsNullOrEmpty(ep.ProductName)
                    ? string.Format("MCHOSE {0:X4}:{1:X4}", ep.VendorId, ep.ProductId)
                    : ep.ProductName;

                string devId = string.Format("mchose:{0:X4}:{1:X4}", ep.VendorId, ep.ProductId);
                DeviceKind guessedKind = HidHelper.GuessDeviceKindFromName(rawName);
                if (guessedKind == DeviceKind.Unknown) guessedKind = DeviceKind.Mouse;

                if (hasEcho && idPayload != null)
                {
                    ushort innerVid = (ushort)(idPayload[0] | (idPayload[1] << 8));
                    ushort innerPid = (ushort)(idPayload[2] | (idPayload[3] << 8));
                    uint fwRaw = (uint)(idPayload[4] | (idPayload[5] << 8) | (idPayload[6] << 16) | (idPayload[7] << 24));
                    byte flags = idPayload[8];
                    int mode = flags & 0x07;
                    bool linked = (flags & 0x08) != 0;
                    int batt = idPayload[9];
                    int chargeCode = idPayload[10];

                    if (innerVid != 0 && batt <= 100 && (linked || mode == 0 || chargeCode > 0))
                    {
                        BatteryDevice live = new BatteryDevice();
                        live.Id = devId;
                        live.RawName = rawName;
                        live.DisplayName = rawName;
                        live.ProviderName = "MCHOSE HID";
                        live.Kind = guessedKind;
                        live.Connection = mode == 0 ? ConnectionKind.Wired : (mode == 2 ? ConnectionKind.Bluetooth : ConnectionKind.Wireless24G);
                        live.HasBattery = true;
                        live.Percent = batt;
                        live.State = chargeCode == 1
                            ? BatteryState.Charging
                            : (chargeCode == 2 ? BatteryState.Full : BatteryState.Normal);
                        live.FirmwareVersion = fwRaw != 0
                            ? string.Format("{0}.{1}.{2}.{3}", (fwRaw >> 24) & 0xFF, (fwRaw >> 16) & 0xFF, (fwRaw >> 8) & 0xFF, fwRaw & 0xFF)
                            : "";
                        live.DetailNote = string.Format("VID {0:X4} · PID {1:X4} (ID {2:X4})", ep.VendorId, ep.ProductId, innerPid);
                        live.LastUpdatedUtc = DateTime.UtcNow;

                        diagnostics.Add(string.Format("[MCHOSE] {0} 在线: {1}% 状态={2} 模式={3} innerPID={4:X4}",
                            rawName, batt, live.State, live.Connection, innerPid));
                        return live;
                    }
                }

                // Device did not answer live 0x06 (e.g. mouse sleeping). Check 0x03 bond status.
                byte[] bondPayload;
                bool bondOk = QueryClassicFeature(h, reportLen, 0x03, out bondPayload);
                int bond = (bondOk && bondPayload != null && bondPayload.Length > 5) ? bondPayload[0] : 0;
                ushort bondVid = (bondOk && bondPayload != null && bondPayload.Length > 5) ? (ushort)(bondPayload[1] | (bondPayload[2] << 8)) : (ushort)0;

                if (bond == 1 || bondVid != 0)
                {
                    BatteryDevice sleeping = new BatteryDevice();
                    sleeping.Id = devId;
                    sleeping.RawName = rawName;
                    sleeping.DisplayName = rawName;
                    sleeping.ProviderName = "MCHOSE HID";
                    sleeping.Kind = guessedKind;
                    sleeping.Connection = ConnectionKind.Wireless24G;
                    sleeping.State = BatteryState.Sleeping;
                    sleeping.HasBattery = false;
                    sleeping.Percent = -1;
                    sleeping.DetailNote = "2.4G 接收器已配对，移动外设唤醒后自动更新";
                    sleeping.LastUpdatedUtc = DateTime.UtcNow;

                    diagnostics.Add(string.Format("[MCHOSE] {0} ({1:X4}:{2:X4}) 休眠中 (bond={3}, bondVid={4:X4})",
                        rawName, ep.VendorId, ep.ProductId, bond, bondVid));
                    return sleeping;
                }

                diagnostics.Add(string.Format("[MCHOSE] {0} ({1:X4}:{2:X4}) 0x06/0x03 无有效响应 (hasEcho={3})",
                    rawName, ep.VendorId, ep.ProductId, hasEcho));
                return null;
            }
            finally
            {
                HidHelper.CloseHandle(h);
            }
        }

        private static bool QueryClassicFeature(IntPtr h, int reportLen, byte cmd, out byte[] payload)
        {
            payload = new byte[Math.Max(20, reportLen - 2)];
            byte[] lastValidPayload = null;

            for (int attempt = 0; attempt < 4; attempt++)
            {
                byte[] tx = new byte[reportLen];
                for (int i = 0; i < reportLen; i++) tx[i] = 0xFF;
                tx[0] = 0x11;
                tx[1] = (byte)(cmd ^ 0xFF);

                Pace();
                bool okSet = HidHelper.HidD_SetFeature(h, tx, reportLen);
                if (!okSet)
                {
                    Thread.Sleep(25);
                    continue;
                }

                Thread.Sleep(22);

                byte[] rx = new byte[reportLen];
                rx[0] = 0x11;
                Pace();
                bool okGet = HidHelper.HidD_GetFeature(h, rx, reportLen);
                if (!okGet) continue;

                if (rx[1] == (byte)(cmd ^ 0xFF))
                {
                    byte[] dec = new byte[reportLen - 2];
                    bool anyNonZero = false;
                    for (int i = 0; i < dec.Length; i++)
                    {
                        dec[i] = (byte)(rx[i + 2] ^ 0xFF);
                        if (dec[i] != 0) anyNonZero = true;
                    }
                    lastValidPayload = dec;
                    if (anyNonZero)
                    {
                        payload = dec;
                        return true;
                    }
                }
                Thread.Sleep(25);
            }

            if (lastValidPayload != null)
            {
                payload = lastValidPayload;
                return true;
            }
            return false;
        }

        private static BatteryDevice QueryNewProtocolDevice(HidDeviceInfo ep, List<string> diagnostics)
        {
            IntPtr h = HidHelper.OpenDevice(ep.Path, true, true);
            if (h == HidHelper.INVALID_HANDLE_VALUE)
            {
                diagnostics.Add(string.Format("[MCHOSE-New] 打开失败 {0:X4}:{1:X4} Err={2}",
                    ep.VendorId, ep.ProductId, Marshal.GetLastWin32Error()));
                return null;
            }

            try
            {
                int outLen = Math.Max(64, (int)ep.OutputReportByteLength);
                int inLen = Math.Max(64, (int)ep.InputReportByteLength);

                byte[] tx = new byte[outLen];
                tx[0] = 0x4D;
                tx[1] = 0x01; // version
                tx[2] = 0x01; // flags (checksum bit 0)
                tx[3] = 0x00; // payload length
                tx[4] = 0x00; // cmd low (0x0900 LE)
                tx[5] = 0x09; // cmd high
                tx[6] = 0x00; // bizCode
                tx[7] = 0x00; // sequence
                byte xor = 0;
                for (int i = 2; i <= 7; i++) xor ^= tx[i];
                tx[8] = xor;

                if (!HidHelper.WriteOverlapped(h, tx, outLen, 250))
                {
                    diagnostics.Add(string.Format("[MCHOSE-New] 写入超时 {0:X4}:{1:X4}", ep.VendorId, ep.ProductId));
                    return null;
                }

                Stopwatch sw = Stopwatch.StartNew();
                byte[] rx = new byte[inLen];
                while (sw.ElapsedMilliseconds < 450)
                {
                    int n = HidHelper.ReadOverlapped(h, rx, inLen, 180);
                    if (n < 21) break;
                    if (rx[0] != 0x4D) continue;
                    if (rx[4] != 0x00 || rx[5] != 0x09) continue;

                    byte connCode = rx[18];
                    byte charging = rx[19];
                    byte battery = rx[20];
                    if (battery > 100) continue;

                    string rawName = string.IsNullOrEmpty(ep.ProductName)
                        ? string.Format("MCHOSE {0:X4}:{1:X4}", ep.VendorId, ep.ProductId)
                        : ep.ProductName;

                    BatteryDevice dev = new BatteryDevice();
                    dev.Id = string.Format("mchose:{0:X4}:{1:X4}", ep.VendorId, ep.ProductId);
                    dev.RawName = rawName;
                    dev.DisplayName = rawName;
                    dev.ProviderName = "MCHOSE HID v2";
                    dev.Kind = HidHelper.GuessDeviceKindFromName(rawName);
                    if (dev.Kind == DeviceKind.Unknown) dev.Kind = DeviceKind.Mouse;
                    dev.Connection = ConnectionKind.Wireless24G;

                    if (connCode == 0 && battery == 0 && charging == 0)
                    {
                        dev.State = BatteryState.Sleeping;
                        dev.HasBattery = false;
                        dev.Percent = -1;
                        dev.DetailNote = "2.4G 接收器未唤醒";
                    }
                    else
                    {
                        dev.HasBattery = true;
                        dev.Percent = battery;
                        dev.State = charging == 1
                            ? BatteryState.Charging
                            : (charging == 2 ? BatteryState.Full : BatteryState.Normal);
                        dev.DetailNote = string.Format("VID {0:X4} · PID {1:X4}", ep.VendorId, ep.ProductId);
                    }
                    dev.LastUpdatedUtc = DateTime.UtcNow;
                    diagnostics.Add(string.Format("[MCHOSE-New] {0}: {1}% state={2}", rawName, dev.Percent, dev.State));
                    return dev;
                }
            }
            finally
            {
                HidHelper.CloseHandle(h);
            }

            return null;
        }
    }
}
