using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BatteryHub
{
    public sealed class HidDeviceInfo
    {
        public string Path;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
        public ushort UsagePage;
        public ushort Usage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public string ProductName;
        public string Manufacturer;
        public string SerialNumber;

        public HidDeviceInfo()
        {
            Path = "";
            ProductName = "";
            Manufacturer = "";
            SerialNumber = "";
        }
    }

    public static class HidHelper
    {
        public const uint DIGCF_PRESENT = 0x00000002;
        public const uint DIGCF_ALLCLASSES = 0x00000004;
        public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 0x00000001;
        public const uint FILE_SHARE_WRITE = 0x00000002;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const uint WAIT_OBJECT_0 = 0x00000000;
        public const uint ERROR_IO_PENDING = 997;

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Explicit, Size = 72)]
        public struct HIDP_VALUE_CAPS
        {
            [FieldOffset(0)]
            public ushort UsagePage;
            [FieldOffset(2)]
            public byte ReportID;
            [FieldOffset(3)]
            public byte IsAlias;
            [FieldOffset(4)]
            public ushort BitField;
            [FieldOffset(6)]
            public ushort LinkCollection;
            [FieldOffset(8)]
            public ushort LinkUsage;
            [FieldOffset(10)]
            public ushort LinkUsagePage;
            [FieldOffset(12)]
            public byte IsRange;
            [FieldOffset(13)]
            public byte IsStringRange;
            [FieldOffset(14)]
            public byte IsDesignatorRange;
            [FieldOffset(15)]
            public byte IsAbsolute;
            [FieldOffset(16)]
            public byte HasNull;
            [FieldOffset(18)]
            public ushort BitSize;
            [FieldOffset(20)]
            public ushort ReportCount;
            [FieldOffset(36)]
            public int LogicalMin;
            [FieldOffset(40)]
            public int LogicalMax;
            [FieldOffset(56)]
            public ushort UsageMin;
            [FieldOffset(58)]
            public ushort UsageMax;
        }

        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetProductString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);

        [DllImport("hid.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetManufacturerString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);

        [DllImport("hid.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetSerialNumberString(IntPtr hidDeviceObject, StringBuilder buffer, int bufferLength);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll")]
        public static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] valueCaps, ref ushort valueCapsLength, IntPtr preparsedData);

        [DllImport("hid.dll")]
        public static extern int HidP_GetUsageValue(
            int reportType,
            ushort usagePage,
            ushort linkCollection,
            ushort usage,
            out uint usageValue,
            IntPtr preparsedData,
            byte[] report,
            uint reportLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_SetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool HidD_GetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr deviceInfoSet,
            IntPtr deviceInfoData,
            ref Guid interfaceClassGuid,
            uint memberIndex,
            ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(
            IntPtr deviceInfoSet,
            ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
            IntPtr deviceInterfaceDetailData,
            uint deviceInterfaceDetailDataSize,
            out uint requiredSize,
            IntPtr deviceInfoData);

        [DllImport("setupapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReadFile(
            IntPtr hFile,
            byte[] lpBuffer,
            uint nNumberOfBytesToRead,
            out uint lpNumberOfBytesRead,
            ref NativeOverlapped lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WriteFile(
            IntPtr hFile,
            byte[] lpBuffer,
            uint nNumberOfBytesToWrite,
            out uint lpNumberOfBytesWritten,
            ref NativeOverlapped lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetOverlappedResult(
            IntPtr hFile,
            ref NativeOverlapped lpOverlapped,
            out uint lpNumberOfBytesTransferred,
            [MarshalAs(UnmanagedType.Bool)] bool bWait);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateEvent(IntPtr lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        public static IntPtr OpenDevice(string path, bool readWrite, bool overlapped)
        {
            uint access = readWrite ? (GENERIC_READ | GENERIC_WRITE) : 0u;
            uint flags = overlapped ? FILE_FLAG_OVERLAPPED : 0u;
            return CreateFile(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
        }

        public static bool WriteOverlapped(IntPtr handle, byte[] buffer, int length, int timeoutMs)
        {
            IntPtr evt = CreateEvent(IntPtr.Zero, true, false, null);
            if (evt == IntPtr.Zero) return false;
            try
            {
                NativeOverlapped ov = new NativeOverlapped();
                ov.EventHandle = evt;
                uint written;
                bool ok = WriteFile(handle, buffer, (uint)length, out written, ref ov);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_IO_PENDING) return false;
                    uint wait = WaitForSingleObject(evt, (uint)timeoutMs);
                    if (wait != WAIT_OBJECT_0)
                    {
                        CancelIoEx(handle, IntPtr.Zero);
                        return false;
                    }
                    if (!GetOverlappedResult(handle, ref ov, out written, false)) return false;
                }
                return written > 0;
            }
            finally
            {
                CloseHandle(evt);
            }
        }

        public static int ReadOverlapped(IntPtr handle, byte[] buffer, int length, int timeoutMs)
        {
            IntPtr evt = CreateEvent(IntPtr.Zero, true, false, null);
            if (evt == IntPtr.Zero) return -1;
            try
            {
                NativeOverlapped ov = new NativeOverlapped();
                ov.EventHandle = evt;
                uint readBytes;
                bool ok = ReadFile(handle, buffer, (uint)length, out readBytes, ref ov);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_IO_PENDING) return -1;
                    uint wait = WaitForSingleObject(evt, (uint)timeoutMs);
                    if (wait != WAIT_OBJECT_0)
                    {
                        CancelIoEx(handle, IntPtr.Zero);
                        return 0;
                    }
                    if (!GetOverlappedResult(handle, ref ov, out readBytes, false)) return -1;
                }
                return (int)readBytes;
            }
            finally
            {
                CloseHandle(evt);
            }
        }

        public static List<HidDeviceInfo> EnumerateHidDevices()
        {
            List<HidDeviceInfo> list = new List<HidDeviceInfo>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == INVALID_HANDLE_VALUE) return list;

            try
            {
                SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                uint idx = 0;

                while (SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx++, ref did))
                {
                    uint reqSize;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref did, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                    if (reqSize <= 4) continue;

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref did, detailBuf, reqSize, out reqSize, IntPtr.Zero))
                        {
                            continue;
                        }

                        string path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        IntPtr h = OpenDevice(path, false, false);
                        if (h == INVALID_HANDLE_VALUE) continue;

                        try
                        {
                            HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
                            attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                            if (!HidD_GetAttributes(h, ref attr)) continue;

                            IntPtr ppd;
                            if (!HidD_GetPreparsedData(h, out ppd)) continue;

                            try
                            {
                                HIDP_CAPS caps;
                                HidP_GetCaps(ppd, out caps);

                                HidDeviceInfo info = new HidDeviceInfo();
                                info.Path = path;
                                info.VendorId = attr.VendorID;
                                info.ProductId = attr.ProductID;
                                info.VersionNumber = attr.VersionNumber;
                                info.UsagePage = caps.UsagePage;
                                info.Usage = caps.Usage;
                                info.InputReportByteLength = caps.InputReportByteLength;
                                info.OutputReportByteLength = caps.OutputReportByteLength;
                                info.FeatureReportByteLength = caps.FeatureReportByteLength;
                                info.ProductName = ReadHidString(h, 0);
                                info.Manufacturer = ReadHidString(h, 1);
                                info.SerialNumber = ReadHidString(h, 2);
                                list.Add(info);
                            }
                            finally
                            {
                                HidD_FreePreparsedData(ppd);
                            }
                        }
                        finally
                        {
                            CloseHandle(h);
                        }
                    }
                    catch { }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }

            return list;
        }

        private static string ReadHidString(IntPtr h, int kind)
        {
            try
            {
                StringBuilder sb = new StringBuilder(256);
                bool ok = false;
                if (kind == 0) ok = HidD_GetProductString(h, sb, sb.Capacity);
                else if (kind == 1) ok = HidD_GetManufacturerString(h, sb, sb.Capacity);
                else ok = HidD_GetSerialNumberString(h, sb, sb.Capacity);
                if (!ok) return "";
                string s = sb.ToString();
                if (s == null) return "";
                return s.Trim('\0', ' ');
            }
            catch
            {
                return "";
            }
        }

        public static DeviceKind GuessDeviceKindFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return DeviceKind.Unknown;
            string low = name.ToLowerInvariant();

            if (low.Contains("mouse") || low.Contains("鼠标") || low.Contains("a7 pro") || low.Contains("a7 v2") || low.Contains("a7 v3") ||
                low.Contains("a7 ultra") || low.Contains("l7 ") || low.Contains("l7 pro") || low.Contains("l7 ultra") ||
                low.Contains("m7 ") || low.Contains("k7 ") || low.Contains("a5 ") || low.Contains("viper") ||
                low.Contains("deathadder") || low.Contains("superlight") || low.Contains("g pro") || low.Contains("mx master") ||
                low.Contains("mx anywhere") || low.Contains("basilisk"))
            {
                return DeviceKind.Mouse;
            }

            if (low.Contains("keyboard") || low.Contains("键盘") || low.Contains("ace 60") || low.Contains("ace 68") ||
                low.Contains("g87") || low.Contains("g75") || low.Contains("k87") || low.Contains("keychron") ||
                low.Contains("blackwidow") || low.Contains("mx keys") || low.Contains("hhkb"))
            {
                return DeviceKind.Keyboard;
            }

            if (low.Contains("headset") || low.Contains("headphone") || low.Contains("earbud") || low.Contains("earpod") ||
                low.Contains("airpods") || low.Contains("耳机") || low.Contains("wh-1000") || low.Contains("wf-1000") ||
                low.Contains("cloud") || low.Contains("barracuda") || low.Contains("arctis") || low.Contains("qc45") ||
                low.Contains("momentum") || low.Contains("buds"))
            {
                return DeviceKind.Headset;
            }

            if (low.Contains("controller") || low.Contains("xbox") || low.Contains("dualsense") || low.Contains("dualshock") ||
                low.Contains("gamepad") || low.Contains("手柄") || low.Contains("wireless controller") || low.Contains("8bitdo"))
            {
                return DeviceKind.Gamepad;
            }

            if (low.Contains("speaker") || low.Contains("soundbar") || low.Contains("音箱"))
            {
                return DeviceKind.Speaker;
            }

            return DeviceKind.Unknown;
        }
    }
}
