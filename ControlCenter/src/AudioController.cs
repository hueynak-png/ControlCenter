using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ControlCenter
{
    public sealed class AudioAppSessionItem
    {
        public string GroupKey;
        public string DisplayName;
        public string ProcessName;
        public bool IsSystemSounds;
        public bool IsActive;
        public int VolumePct;
        public bool IsMuted;
        public int SessionCount;
    }

    public sealed class AudioDeviceItem
    {
        public string Id;
        public string Name;
        public string ShortName;
        public bool IsDefault;
        public bool IsMuted;
        public int VolumePct;
    }

    public sealed class AudioSnapshot
    {
        public string DefaultOutputId = "";
        public string DefaultOutputName = "无输出设备";
        public string DefaultOutputShortName = "无输出设备";
        public int MasterVolumePct;
        public bool MasterMuted;
        public List<AudioDeviceItem> OutputDevices = new List<AudioDeviceItem>();

        public int ActiveMicCount;
        public int MutedMicCount;
        public string DefaultMicName = "无麦克风";
        public bool MicMuted;
        public List<AudioDeviceItem> InputDevices = new List<AudioDeviceItem>();
    }

    public sealed class AudioController : IDisposable
    {
        private const uint DEVICE_STATE_ACTIVE = 0x00000001;
        private const uint STGM_READ = 0x00000000;
        private const uint CLSCTX_ALL = 23;
        private const ushort VT_LPWSTR = 31;

        private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static readonly Guid CLSID_PolicyConfigClient = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

        private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new PROPERTYKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        private static readonly PROPERTYKEY PKEY_Device_DeviceDesc = new PROPERTYKEY
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 2
        };

        private enum EDataFlow
        {
            eRender = 0,
            eCapture = 1,
            eAll = 2
        }

        private enum ERole
        {
            eConsole = 0,
            eMultimedia = 1,
            eCommunications = 2
        }

        private enum AudioSessionState
        {
            Inactive = 0,
            Active = 1,
            Expired = 2
        }

        [ComImport]
        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig]
            int SetMasterVolume(float fLevel, ref Guid eventContext);
            [PreserveSig]
            int GetMasterVolume(out float pfLevel);
            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid eventContext);
            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [ComImport]
        [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            [PreserveSig]
            int GetState(out AudioSessionState pRetVal);
            [PreserveSig]
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig]
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig]
            int GetGroupingParam(out Guid pRetVal);
            [PreserveSig]
            int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            [PreserveSig]
            int RegisterAudioSessionNotification(IntPtr newNotifications);
            [PreserveSig]
            int UnregisterAudioSessionNotification(IntPtr newNotifications);
        }

        [ComImport]
        [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // Inherited IAudioSessionControl slots 3..11
            [PreserveSig]
            int GetState(out AudioSessionState pRetVal);
            [PreserveSig]
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig]
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
            [PreserveSig]
            int GetGroupingParam(out Guid pRetVal);
            [PreserveSig]
            int SetGroupingParam(ref Guid @override, ref Guid eventContext);
            [PreserveSig]
            int RegisterAudioSessionNotification(IntPtr newNotifications);
            [PreserveSig]
            int UnregisterAudioSessionNotification(IntPtr newNotifications);

            // IAudioSessionControl2 slots 12..16
            [PreserveSig]
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig]
            int GetProcessId(out uint pRetVal);
            [PreserveSig]
            int IsSystemSoundsSession();
            [PreserveSig]
            int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport]
        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DDE8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig]
            int GetCount(out int sessionCount);
            [PreserveSig]
            int GetSession(int sessionCount, out IAudioSessionControl session);
        }

        [ComImport]
        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig]
            int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, out IntPtr sessionControl);
            [PreserveSig]
            int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, out ISimpleAudioVolume audioVolume);
            [PreserveSig]
            int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr p1;
            public IntPtr p2;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [ComImport]
        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out uint cProps);
            [PreserveSig]
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig]
            int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig]
            int GetState(out uint pdwState);
        }

        [ComImport]
        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig]
            int GetCount(out uint pcDevices);
            [PreserveSig]
            int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [ComImport]
        [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
            void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
            void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
            void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig]
            int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig]
            int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
        }

        [ComImport]
        [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolumeCallback
        {
            [PreserveSig]
            int OnNotify(IntPtr pNotifyData);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig]
            int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
            [PreserveSig]
            int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
            [PreserveSig]
            int GetChannelCount(out uint pnChannelCount);
            [PreserveSig]
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            [PreserveSig]
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            [PreserveSig]
            int GetMasterVolumeLevel(out float pfLevelDB);
            [PreserveSig]
            int GetMasterVolumeLevelScalar(out float pfLevel);
            [PreserveSig]
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            [PreserveSig]
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            [PreserveSig]
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            [PreserveSig]
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
            [PreserveSig]
            int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
            [PreserveSig]
            int VolumeStepUp(ref Guid pguidEventContext);
            [PreserveSig]
            int VolumeStepDown(ref Guid pguidEventContext);
            [PreserveSig]
            int QueryHardwareSupport(out uint pdwHardwareSupportMask);
            [PreserveSig]
            int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
        }

        [ComImport]
        [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig]
            int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig]
            int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig]
            int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
            [PreserveSig]
            int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig]
            int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig]
            int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig]
            int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig]
            int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig]
            int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig]
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
            [PreserveSig]
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }

        [ComImport]
        [Guid("568B9108-44BF-40B4-9006-86AFE5B5A620")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfigVista
        {
            [PreserveSig]
            int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig]
            int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig]
            int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig]
            int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig]
            int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig]
            int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig]
            int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig]
            int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig]
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);
            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
            [PreserveSig]
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }

        private sealed class DeviceNotificationSink : IMMNotificationClient
        {
            private readonly AudioController _owner;
            public DeviceNotificationSink(AudioController owner) { _owner = owner; }
            public void OnDeviceStateChanged(string deviceId, uint newState) { _owner.OnSystemAudioTopologyChanged(); }
            public void OnDeviceAdded(string pwstrDeviceId) { _owner.OnSystemAudioTopologyChanged(); }
            public void OnDeviceRemoved(string deviceId) { _owner.OnSystemAudioTopologyChanged(); }
            public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId) { _owner.OnSystemAudioTopologyChanged(); }
            public void OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) { }
        }

        private sealed class VolumeNotificationSink : IAudioEndpointVolumeCallback
        {
            private readonly AudioController _owner;
            public VolumeNotificationSink(AudioController owner) { _owner = owner; }
            public int OnNotify(IntPtr pNotifyData)
            {
                _owner.OnVolumeOrMuteChanged();
                return 0;
            }
        }

        private readonly object _lock = new object();
        private readonly DeviceNotificationSink _deviceSink;
        private readonly VolumeNotificationSink _volumeSink;
        private readonly List<IAudioEndpointVolume> _watchedVolumes = new List<IAudioEndpointVolume>();
        private IMMDeviceEnumerator _enumerator;
        private bool _muteAllMicrophones = true;
        private bool _disposed;

        public event EventHandler AudioStateChanged;

        public bool MuteAllMicrophones
        {
            get { lock (_lock) { return _muteAllMicrophones; } }
            set { lock (_lock) { _muteAllMicrophones = value; } }
        }

        public AudioController(bool muteAllMicrophones)
        {
            _muteAllMicrophones = muteAllMicrophones;
            _deviceSink = new DeviceNotificationSink(this);
            _volumeSink = new VolumeNotificationSink(this);

            try
            {
                Type t = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
                if (t != null)
                {
                    _enumerator = Activator.CreateInstance(t) as IMMDeviceEnumerator;
                    if (_enumerator != null)
                    {
                        _enumerator.RegisterEndpointNotificationCallback(_deviceSink);
                        RehookVolumeCallbacksLocked();
                    }
                }
            }
            catch { }
        }

        private void OnSystemAudioTopologyChanged()
        {
            if (_disposed) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    RehookVolumeCallbacksLocked();
                }
                RaiseAudioChanged();
            });
        }

        private void OnVolumeOrMuteChanged()
        {
            if (_disposed) return;
            RaiseAudioChanged();
        }

        private void RaiseAudioChanged()
        {
            EventHandler h = AudioStateChanged;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }

        private void UnhookVolumeCallbacksLocked()
        {
            for (int i = 0; i < _watchedVolumes.Count; i++)
            {
                IAudioEndpointVolume v = _watchedVolumes[i];
                try { v.UnregisterControlChangeNotify(_volumeSink); } catch { }
                ReleaseCom(v);
            }
            _watchedVolumes.Clear();
        }

        private void RehookVolumeCallbacksLocked()
        {
            UnhookVolumeCallbacksLocked();
            if (_enumerator == null) return;

            try
            {
                IMMDevice defOut;
                if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out defOut) == 0 && defOut != null)
                {
                    try
                    {
                        IAudioEndpointVolume vol = ActivateEndpointVolume(defOut);
                        if (vol != null)
                        {
                            vol.RegisterControlChangeNotify(_volumeSink);
                            _watchedVolumes.Add(vol);
                        }
                    }
                    finally { ReleaseCom(defOut); }
                }
            }
            catch { }

            try
            {
                IMMDeviceCollection capCol;
                if (_enumerator.EnumAudioEndpoints(EDataFlow.eCapture, DEVICE_STATE_ACTIVE, out capCol) == 0 && capCol != null)
                {
                    try
                    {
                        uint count;
                        if (capCol.GetCount(out count) == 0)
                        {
                            for (uint i = 0; i < count; i++)
                            {
                                IMMDevice dev;
                                if (capCol.Item(i, out dev) == 0 && dev != null)
                                {
                                    try
                                    {
                                        IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                                        if (vol != null)
                                        {
                                            vol.RegisterControlChangeNotify(_volumeSink);
                                            _watchedVolumes.Add(vol);
                                        }
                                    }
                                    finally { ReleaseCom(dev); }
                                }
                            }
                        }
                    }
                    finally { ReleaseCom(capCol); }
                }
            }
            catch { }
        }

        public AudioSnapshot GetSnapshot()
        {
            AudioSnapshot snap = new AudioSnapshot();
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return snap;

                string defRenderId = GetDefaultDeviceIdLocked(EDataFlow.eRender, ERole.eMultimedia);
                if (string.IsNullOrEmpty(defRenderId))
                {
                    defRenderId = GetDefaultDeviceIdLocked(EDataFlow.eRender, ERole.eConsole);
                }
                snap.DefaultOutputId = defRenderId ?? "";

                List<AudioDeviceItem> outputs = EnumDevicesLocked(EDataFlow.eRender, snap.DefaultOutputId);
                snap.OutputDevices = outputs;
                for (int i = 0; i < outputs.Count; i++)
                {
                    if (outputs[i].IsDefault)
                    {
                        snap.DefaultOutputName = outputs[i].Name;
                        snap.DefaultOutputShortName = outputs[i].ShortName;
                        snap.MasterVolumePct = outputs[i].VolumePct;
                        snap.MasterMuted = outputs[i].IsMuted;
                        break;
                    }
                }

                string defCaptureId = GetDefaultDeviceIdLocked(EDataFlow.eCapture, ERole.eCommunications);
                if (string.IsNullOrEmpty(defCaptureId))
                {
                    defCaptureId = GetDefaultDeviceIdLocked(EDataFlow.eCapture, ERole.eConsole);
                }

                List<AudioDeviceItem> inputs = EnumDevicesLocked(EDataFlow.eCapture, defCaptureId ?? "");
                snap.InputDevices = inputs;
                snap.ActiveMicCount = inputs.Count;
                int mutedCount = 0;
                bool defaultMicMuted = false;

                for (int i = 0; i < inputs.Count; i++)
                {
                    if (inputs[i].IsMuted) mutedCount++;
                    if (inputs[i].IsDefault)
                    {
                        snap.DefaultMicName = inputs[i].ShortName;
                        defaultMicMuted = inputs[i].IsMuted;
                    }
                }

                snap.MutedMicCount = mutedCount;
                if (inputs.Count == 0)
                {
                    snap.MicMuted = false;
                }
                else if (_muteAllMicrophones)
                {
                    snap.MicMuted = (mutedCount == inputs.Count);
                }
                else
                {
                    snap.MicMuted = defaultMicMuted;
                }

                if (string.IsNullOrEmpty(snap.DefaultMicName) && inputs.Count > 0)
                {
                    snap.DefaultMicName = inputs[0].ShortName;
                }
            }
            return snap;
        }

        public bool SetMasterVolumePct(int pct)
        {
            int clamped = Math.Max(0, Math.Min(100, pct));
            float scalar = clamped / 100.0f;
            bool ok = false;
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return false;
                IMMDevice dev = null;
                try
                {
                    if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out dev) != 0 || dev == null)
                    {
                        _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                    }
                    if (dev != null)
                    {
                        IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                        if (vol != null)
                        {
                            try
                            {
                                Guid ctx = Guid.Empty;
                                ok = (vol.SetMasterVolumeLevelScalar(scalar, ref ctx) == 0);
                                if (ok && clamped > 0)
                                {
                                    bool muted;
                                    if (vol.GetMute(out muted) == 0 && muted)
                                    {
                                        vol.SetMute(false, ref ctx);
                                    }
                                }
                            }
                            finally { ReleaseCom(vol); }
                        }
                    }
                }
                catch { }
                finally { ReleaseCom(dev); }
            }
            if (ok) RaiseAudioChanged();
            return ok;
        }

        public bool ToggleMasterMute()
        {
            bool ok = false;
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return false;
                IMMDevice dev = null;
                try
                {
                    if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out dev) != 0 || dev == null)
                    {
                        _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                    }
                    if (dev != null)
                    {
                        IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                        if (vol != null)
                        {
                            try
                            {
                                bool cur;
                                if (vol.GetMute(out cur) == 0)
                                {
                                    Guid ctx = Guid.Empty;
                                    ok = (vol.SetMute(!cur, ref ctx) == 0);
                                }
                            }
                            finally { ReleaseCom(vol); }
                        }
                    }
                }
                catch { }
                finally { ReleaseCom(dev); }
            }
            if (ok) RaiseAudioChanged();
            return ok;
        }

        public bool ToggleMicrophoneMute()
        {
            AudioSnapshot snap = GetSnapshot();
            if (snap.ActiveMicCount == 0) return false;
            return SetMicrophoneMute(!snap.MicMuted);
        }

        public bool SetMicrophoneMute(bool mute)
        {
            bool anyOk = false;
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return false;
                if (_muteAllMicrophones)
                {
                    IMMDeviceCollection col = null;
                    try
                    {
                        if (_enumerator.EnumAudioEndpoints(EDataFlow.eCapture, DEVICE_STATE_ACTIVE, out col) == 0 && col != null)
                        {
                            uint count;
                            if (col.GetCount(out count) == 0)
                            {
                                Guid ctx = Guid.Empty;
                                for (uint i = 0; i < count; i++)
                                {
                                    IMMDevice dev;
                                    if (col.Item(i, out dev) == 0 && dev != null)
                                    {
                                        try
                                        {
                                            IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                                            if (vol != null)
                                            {
                                                try
                                                {
                                                    if (vol.SetMute(mute, ref ctx) == 0)
                                                    {
                                                        anyOk = true;
                                                    }
                                                }
                                                finally { ReleaseCom(vol); }
                                            }
                                        }
                                        finally { ReleaseCom(dev); }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally { ReleaseCom(col); }
                }
                else
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eCommunications, out dev) != 0 || dev == null)
                        {
                            _enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out dev);
                        }
                        if (dev != null)
                        {
                            IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                            if (vol != null)
                            {
                                try
                                {
                                    Guid ctx = Guid.Empty;
                                    anyOk = (vol.SetMute(mute, ref ctx) == 0);
                                }
                                finally { ReleaseCom(vol); }
                            }
                        }
                    }
                    catch { }
                    finally { ReleaseCom(dev); }
                }
            }
            if (anyOk) RaiseAudioChanged();
            return anyOk;
        }

        public bool SetDefaultOutputDevice(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;
            bool ok = false;
            object rawObj = null;
            try
            {
                Type t = Type.GetTypeFromCLSID(CLSID_PolicyConfigClient);
                if (t == null) return false;
                rawObj = Activator.CreateInstance(t);
                if (rawObj == null) return false;

                IPolicyConfig cfg = rawObj as IPolicyConfig;
                if (cfg != null)
                {
                    int hr1 = cfg.SetDefaultEndpoint(deviceId, ERole.eConsole);
                    int hr2 = cfg.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                    int hr3 = cfg.SetDefaultEndpoint(deviceId, ERole.eCommunications);
                    ok = (hr1 == 0 || hr2 == 0 || hr3 == 0);
                }
                else
                {
                    IPolicyConfigVista vista = rawObj as IPolicyConfigVista;
                    if (vista != null)
                    {
                        int hr1 = vista.SetDefaultEndpoint(deviceId, ERole.eConsole);
                        int hr2 = vista.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                        int hr3 = vista.SetDefaultEndpoint(deviceId, ERole.eCommunications);
                        ok = (hr1 == 0 || hr2 == 0 || hr3 == 0);
                    }
                }
            }
            catch { }
            finally
            {
                ReleaseCom(rawObj);
            }

            if (ok)
            {
                lock (_lock)
                {
                    if (!_disposed) RehookVolumeCallbacksLocked();
                }
                RaiseAudioChanged();
            }
            return ok;
        }

        // ==================== Per-App Audio Session Mixer ====================
        public List<AudioAppSessionItem> GetAppSessions()
        {
            List<AudioAppSessionItem> result = new List<AudioAppSessionItem>();
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return result;
                IMMDevice dev = null;
                IAudioSessionManager2 mgr = null;
                IAudioSessionEnumerator enumerator = null;
                try
                {
                    if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out dev) != 0 || dev == null)
                    {
                        _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                    }
                    if (dev == null) return result;

                    Guid iid = IID_IAudioSessionManager2;
                    object mgrObj;
                    if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0) return result;
                    mgr = mgrObj as IAudioSessionManager2;
                    if (mgr == null) return result;

                    if (mgr.GetSessionEnumerator(out enumerator) != 0 || enumerator == null) return result;
                    int count;
                    if (enumerator.GetCount(out count) != 0 || count <= 0) return result;

                    Dictionary<string, AudioAppSessionItem> grouped = new Dictionary<string, AudioAppSessionItem>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < count; i++)
                    {
                        IAudioSessionControl ctrl = null;
                        try
                        {
                            if (enumerator.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                            AudioSessionState st;
                            if (ctrl.GetState(out st) != 0 || st == AudioSessionState.Expired) continue;

                            IAudioSessionControl2 ctrl2 = ctrl as IAudioSessionControl2;
                            ISimpleAudioVolume vol = ctrl as ISimpleAudioVolume;
                            if (ctrl2 == null || vol == null) continue;

                            bool isSys = (ctrl2.IsSystemSoundsSession() == 0);
                            uint pid = 0;
                            ctrl2.GetProcessId(out pid);

                            string rawDisp = "";
                            try { ctrl2.GetDisplayName(out rawDisp); } catch { }

                            string procName;
                            string friendlyName;
                            string key = ResolveSessionGroup(isSys, pid, rawDisp, out procName, out friendlyName);
                            if (string.IsNullOrEmpty(key)) continue;

                            float scalar = 1.0f;
                            bool muted = false;
                            vol.GetMasterVolume(out scalar);
                            vol.GetMute(out muted);
                            int pct = Math.Max(0, Math.Min(100, (int)Math.Round(scalar * 100.0f)));

                            AudioAppSessionItem existing;
                            if (!grouped.TryGetValue(key, out existing))
                            {
                                existing = new AudioAppSessionItem
                                {
                                    GroupKey = key,
                                    DisplayName = friendlyName,
                                    ProcessName = procName,
                                    IsSystemSounds = isSys,
                                    IsActive = (st == AudioSessionState.Active),
                                    VolumePct = pct,
                                    IsMuted = muted,
                                    SessionCount = 1
                                };
                                grouped[key] = existing;
                            }
                            else
                            {
                                existing.SessionCount++;
                                if (st == AudioSessionState.Active) existing.IsActive = true;
                                // Prefer active session's level/mute when multiple sessions exist for same app
                                if (st == AudioSessionState.Active)
                                {
                                    existing.VolumePct = pct;
                                    existing.IsMuted = muted;
                                }
                            }
                        }
                        catch { }
                        finally { ReleaseCom(ctrl); }
                    }

                    foreach (AudioAppSessionItem item in grouped.Values)
                    {
                        // Skip inactive system sounds clutter unless active or muted
                        if (item.IsSystemSounds && !item.IsActive && !item.IsMuted && item.VolumePct == 100)
                        {
                            continue;
                        }
                        result.Add(item);
                    }
                }
                catch { }
                finally
                {
                    ReleaseCom(enumerator);
                    ReleaseCom(mgr);
                    ReleaseCom(dev);
                }
            }

            result.Sort(delegate(AudioAppSessionItem a, AudioAppSessionItem b)
            {
                if (a.IsActive != b.IsActive) return a.IsActive ? -1 : 1;
                if (a.IsSystemSounds != b.IsSystemSounds) return a.IsSystemSounds ? 1 : -1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        public bool SetAppSessionVolumePct(string groupKey, int pct)
        {
            if (string.IsNullOrEmpty(groupKey)) return false;
            int clamped = Math.Max(0, Math.Min(100, pct));
            float scalar = clamped / 100.0f;
            return ApplyToAppGroup(groupKey, delegate(ISimpleAudioVolume vol)
            {
                Guid ctx = Guid.Empty;
                vol.SetMasterVolume(scalar, ref ctx);
                if (clamped > 0)
                {
                    bool m;
                    if (vol.GetMute(out m) == 0 && m)
                    {
                        vol.SetMute(false, ref ctx);
                    }
                }
            });
        }

        public bool ToggleAppSessionMute(string groupKey)
        {
            if (string.IsNullOrEmpty(groupKey)) return false;
            List<AudioAppSessionItem> list = GetAppSessions();
            bool targetMute = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].GroupKey, groupKey, StringComparison.OrdinalIgnoreCase))
                {
                    targetMute = !list[i].IsMuted;
                    break;
                }
            }
            return ApplyToAppGroup(groupKey, delegate(ISimpleAudioVolume vol)
            {
                Guid ctx = Guid.Empty;
                vol.SetMute(targetMute, ref ctx);
            });
        }

        private bool ApplyToAppGroup(string groupKey, Action<ISimpleAudioVolume> mutator)
        {
            bool any = false;
            lock (_lock)
            {
                if (_disposed || _enumerator == null) return false;
                IMMDevice dev = null;
                IAudioSessionManager2 mgr = null;
                IAudioSessionEnumerator enumerator = null;
                try
                {
                    if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out dev) != 0 || dev == null)
                    {
                        _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                    }
                    if (dev == null) return false;

                    Guid iid = IID_IAudioSessionManager2;
                    object mgrObj;
                    if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0) return false;
                    mgr = mgrObj as IAudioSessionManager2;
                    if (mgr == null) return false;

                    if (mgr.GetSessionEnumerator(out enumerator) != 0 || enumerator == null) return false;
                    int count;
                    if (enumerator.GetCount(out count) != 0) return false;

                    for (int i = 0; i < count; i++)
                    {
                        IAudioSessionControl ctrl = null;
                        try
                        {
                            if (enumerator.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                            AudioSessionState st;
                            if (ctrl.GetState(out st) != 0 || st == AudioSessionState.Expired) continue;

                            IAudioSessionControl2 ctrl2 = ctrl as IAudioSessionControl2;
                            ISimpleAudioVolume vol = ctrl as ISimpleAudioVolume;
                            if (ctrl2 == null || vol == null) continue;

                            bool isSys = (ctrl2.IsSystemSoundsSession() == 0);
                            uint pid = 0;
                            ctrl2.GetProcessId(out pid);
                            string rawDisp = "";
                            try { ctrl2.GetDisplayName(out rawDisp); } catch { }

                            string procName;
                            string friendlyName;
                            string key = ResolveSessionGroup(isSys, pid, rawDisp, out procName, out friendlyName);
                            if (string.Equals(key, groupKey, StringComparison.OrdinalIgnoreCase))
                            {
                                mutator(vol);
                                any = true;
                            }
                        }
                        catch { }
                        finally { ReleaseCom(ctrl); }
                    }
                }
                catch { }
                finally
                {
                    ReleaseCom(enumerator);
                    ReleaseCom(mgr);
                    ReleaseCom(dev);
                }
            }
            return any;
        }

        private static string ResolveSessionGroup(bool isSys, uint pid, string rawDisplay, out string procName, out string friendlyName)
        {
            procName = "";
            friendlyName = "";
            if (isSys)
            {
                procName = "System";
                friendlyName = "系统声音";
                return "__system__";
            }

            if (pid > 0)
            {
                try
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        procName = p.ProcessName ?? "";
                        try
                        {
                            string desc = p.MainModule != null && p.MainModule.FileVersionInfo != null
                                ? (p.MainModule.FileVersionInfo.FileDescription ?? "").Trim()
                                : "";
                            if (!string.IsNullOrEmpty(desc) && desc.Length <= 28)
                            {
                                friendlyName = desc;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(friendlyName) && !string.IsNullOrEmpty(rawDisplay) && !rawDisplay.StartsWith("@", StringComparison.Ordinal))
            {
                friendlyName = rawDisplay.Trim();
            }

            if (string.IsNullOrEmpty(friendlyName))
            {
                friendlyName = FormatFriendlyProcName(procName);
            }
            if (string.IsNullOrEmpty(friendlyName))
            {
                friendlyName = "应用 (" + pid.ToString() + ")";
            }

            string key = !string.IsNullOrEmpty(procName) ? procName.ToLowerInvariant() : ("pid:" + pid.ToString());
            return key;
        }

        private static string FormatFriendlyProcName(string proc)
        {
            if (string.IsNullOrEmpty(proc)) return "";
            if (proc.Equals("cs2", StringComparison.OrdinalIgnoreCase)) return "Counter-Strike 2";
            if (proc.Equals("chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
            if (proc.Equals("msedge", StringComparison.OrdinalIgnoreCase)) return "Edge";
            if (proc.Equals("firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
            if (proc.Equals("WeChat", StringComparison.OrdinalIgnoreCase) || proc.Equals("Weixin", StringComparison.OrdinalIgnoreCase)) return "微信";
            if (proc.Equals("QQ", StringComparison.OrdinalIgnoreCase)) return "QQ";
            if (proc.Equals("cloudmusic", StringComparison.OrdinalIgnoreCase)) return "网易云音乐";
            if (proc.Equals("QQMusic", StringComparison.OrdinalIgnoreCase)) return "QQ 音乐";
            if (proc.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
            if (proc.Equals("KOOK", StringComparison.OrdinalIgnoreCase)) return "KOOK";
            if (proc.Equals("Discord", StringComparison.OrdinalIgnoreCase)) return "Discord";
            if (proc.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase)) return "Steam";
            return proc;
        }

        private string GetDefaultDeviceIdLocked(EDataFlow flow, ERole role)
        {
            IMMDevice dev = null;
            try
            {
                if (_enumerator.GetDefaultAudioEndpoint(flow, role, out dev) == 0 && dev != null)
                {
                    string id;
                    if (dev.GetId(out id) == 0) return id;
                }
            }
            catch { }
            finally { ReleaseCom(dev); }
            return "";
        }

        private List<AudioDeviceItem> EnumDevicesLocked(EDataFlow flow, string defaultId)
        {
            List<AudioDeviceItem> list = new List<AudioDeviceItem>();
            IMMDeviceCollection col = null;
            try
            {
                if (_enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col) != 0 || col == null)
                {
                    return list;
                }
                uint count;
                if (col.GetCount(out count) != 0) return list;

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (col.Item(i, out dev) != 0 || dev == null) continue;
                        string id;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;

                        string friendly = ReadDeviceStringProp(dev, PKEY_Device_FriendlyName);
                        string desc = ReadDeviceStringProp(dev, PKEY_Device_DeviceDesc);
                        if (string.IsNullOrEmpty(friendly)) friendly = !string.IsNullOrEmpty(desc) ? desc : "音频设备";

                        AudioDeviceItem item = new AudioDeviceItem();
                        item.Id = id;
                        item.Name = friendly;
                        item.ShortName = SimplifyDeviceName(friendly, desc);
                        item.IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);

                        IAudioEndpointVolume vol = ActivateEndpointVolume(dev);
                        if (vol != null)
                        {
                            try
                            {
                                float scalar;
                                if (vol.GetMasterVolumeLevelScalar(out scalar) == 0)
                                {
                                    item.VolumePct = Math.Max(0, Math.Min(100, (int)Math.Round(scalar * 100.0f)));
                                }
                                bool muted;
                                if (vol.GetMute(out muted) == 0)
                                {
                                    item.IsMuted = muted;
                                }
                            }
                            finally { ReleaseCom(vol); }
                        }

                        list.Add(item);
                    }
                    catch { }
                    finally { ReleaseCom(dev); }
                }
            }
            catch { }
            finally { ReleaseCom(col); }

            // Sort default device first, then by display name
            list.Sort(delegate(AudioDeviceItem a, AudioDeviceItem b)
            {
                if (a.IsDefault != b.IsDefault) return a.IsDefault ? -1 : 1;
                return string.Compare(a.ShortName, b.ShortName, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        private static string SimplifyDeviceName(string friendly, string desc)
        {
            if (string.IsNullOrEmpty(friendly)) return "音频设备";
            string s = friendly.Trim();
            // e.g. "扬声器 (Realtek(R) Audio)" -> keep concise readable label
            int lp = s.IndexOf('(');
            int rp = s.LastIndexOf(')');
            if (lp > 0 && rp > lp + 1)
            {
                string inner = s.Substring(lp + 1, rp - lp - 1).Trim();
                string prefix = s.Substring(0, lp).Trim();
                if (!string.IsNullOrEmpty(inner) &&
                    (prefix.Equals("扬声器", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("Speakers", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("耳机", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("Headphones", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("麦克风", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("Microphone", StringComparison.OrdinalIgnoreCase) ||
                     prefix.Equals("Headset Earphone", StringComparison.OrdinalIgnoreCase)))
                {
                    // Keep distinctive device name inside parentheses plus short role prefix when helpful
                    if (inner.Length <= 22) return inner;
                    return inner.Substring(0, 21) + "…";
                }
            }
            if (s.Length > 24) return s.Substring(0, 23) + "…";
            return s;
        }

        private static IAudioEndpointVolume ActivateEndpointVolume(IMMDevice dev)
        {
            if (dev == null) return null;
            try
            {
                Guid iid = IID_IAudioEndpointVolume;
                object obj;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out obj) == 0)
                {
                    return obj as IAudioEndpointVolume;
                }
            }
            catch { }
            return null;
        }

        private static string ReadDeviceStringProp(IMMDevice dev, PROPERTYKEY key)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return "";
                PROPVARIANT pv = new PROPVARIANT();
                try
                {
                    if (store.GetValue(ref key, out pv) == 0 && pv.vt == VT_LPWSTR && pv.p1 != IntPtr.Zero)
                    {
                        return Marshal.PtrToStringUni(pv.p1) ?? "";
                    }
                }
                finally
                {
                    try { PropVariantClear(ref pv); } catch { }
                }
            }
            catch { }
            finally { ReleaseCom(store); }
            return "";
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null)
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                UnhookVolumeCallbacksLocked();
                if (_enumerator != null)
                {
                    try { _enumerator.UnregisterEndpointNotificationCallback(_deviceSink); } catch { }
                    ReleaseCom(_enumerator);
                    _enumerator = null;
                }
            }
        }
    }
}
