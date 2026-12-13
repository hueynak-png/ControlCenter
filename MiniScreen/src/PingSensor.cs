using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace MiniScreen
{
    public sealed unsafe class PingSensor : IDisposable
    {
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern IntPtr IcmpCreateFile();

        [DllImport("iphlpapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IcmpCloseHandle(IntPtr IcmpHandle);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint IcmpSendEcho(
            IntPtr IcmpHandle,
            uint DestinationAddress,
            byte[] RequestData,
            ushort RequestSize,
            IntPtr RequestOptions,
            IntPtr ReplyBuffer,
            uint ReplySize,
            uint Timeout);

        private readonly byte[] _reqData = new byte[16];
        private readonly AutoResetEvent _stopEvent = new AutoResetEvent(false);
        private readonly AutoResetEvent _wakeEvent = new AutoResetEvent(false);
        private readonly object _hostLock = new object();
        private readonly Thread _thread;

        private IntPtr _icmpHandle;
        private IntPtr _replyBuf;
        private volatile string _targetHost;
        private string _pendingHost;
        private uint _targetAddr;
        private bool _validTarget;
        private volatile bool _stopRequested;
        private volatile bool _hasPing;
        private volatile int _pingMs;
        private int _pingSeq;
        private volatile uint _lastStatus;
        private volatile int _consecutiveFailures;

        public PingSensor(string host)
        {
            _targetHost = string.IsNullOrEmpty(host) ? "119.29.29.29" : host.Trim();
            _targetAddr = ResolveIPv4(_targetHost, out _validTarget);
            _icmpHandle = IcmpCreateFile();
            _replyBuf = Marshal.AllocHGlobal(128);

            if (_validTarget && _icmpHandle != IntPtr.Zero && _icmpHandle != INVALID_HANDLE_VALUE)
            {
                _thread = new Thread(WorkerLoop);
                _thread.IsBackground = true;
                _thread.Priority = ThreadPriority.BelowNormal;
                _thread.Name = "MiniScreenPing";
                _thread.Start();
            }
        }

        private static uint ResolveIPv4(string host, out bool ok)
        {
            ok = false;
            string target = string.IsNullOrEmpty(host) ? "119.29.29.29" : host.Trim();
            IPAddress ip;
            if (!IPAddress.TryParse(target, out ip))
            {
                try
                {
                    IPAddress[] addrs = Dns.GetHostAddresses(target);
                    for (int i = 0; i < addrs.Length; i++)
                    {
                        if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                        {
                            ip = addrs[i];
                            break;
                        }
                    }
                }
                catch { }
            }
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork)
            {
                ip = IPAddress.Parse("119.29.29.29");
            }

            byte[] bytes = ip.GetAddressBytes();
            ok = bytes != null && bytes.Length == 4;
            return ok ? BitConverter.ToUInt32(bytes, 0) : 0u;
        }

        public void UpdateHost(string host)
        {
            string next = string.IsNullOrEmpty(host) ? "119.29.29.29" : host.Trim();
            lock (_hostLock)
            {
                _pendingHost = next;
            }
            _wakeEvent.Set();
        }

        private void ApplyPendingHostIfNeeded()
        {
            string next = null;
            lock (_hostLock)
            {
                if (_pendingHost != null)
                {
                    next = _pendingHost;
                    _pendingHost = null;
                }
            }
            if (next == null) return;

            bool ok;
            uint addr = ResolveIPv4(next, out ok);
            _targetHost = next;
            _targetAddr = addr;
            _validTarget = ok;
            _consecutiveFailures = 0;
            _hasPing = false;
            _pingMs = 0;
        }

        private void WorkerLoop()
        {
            byte* rp = (byte*)_replyBuf.ToPointer();
            WaitHandle[] waitHandles = new WaitHandle[] { _stopEvent, _wakeEvent };
            while (!_stopRequested)
            {
                ApplyPendingHostIfNeeded();
                uint count = IcmpSendEcho(_icmpHandle, _targetAddr, _reqData, (ushort)_reqData.Length, IntPtr.Zero, _replyBuf, 128, 1000);
                if (count > 0)
                {
                    uint status = *(uint*)(rp + 4);
                    uint rtt = *(uint*)(rp + 8);
                    _lastStatus = status;
                    if (status == 0 && rtt <= 5000)
                    {
                        _consecutiveFailures = 0;
                        _pingMs = (int)rtt;
                        _hasPing = true;
                    }
                    else
                    {
                        int fails = _consecutiveFailures + 1;
                        _consecutiveFailures = fails;
                        if (fails >= 2) _hasPing = false;
                    }
                }
                else
                {
                    _lastStatus = 11010u;
                    int fails = _consecutiveFailures + 1;
                    _consecutiveFailures = fails;
                    if (fails >= 2) _hasPing = false;
                }

                Interlocked.Increment(ref _pingSeq);

                int idx = WaitHandle.WaitAny(waitHandles, 3000);
                if (idx == 0) break;
            }
        }

        public void Sample(HardwareSnapshot snap)
        {
            snap.HasPing = _hasPing;
            snap.PingMs = _pingMs;
            snap.PingSeq = Thread.VolatileRead(ref _pingSeq);
            snap.PingStatus = _lastStatus;
            snap.PingHost = _targetHost;
            snap.PingConsecutiveFailures = _consecutiveFailures;
        }

        public void Dispose()
        {
            if (_stopRequested) return;
            _stopRequested = true;
            _stopEvent.Set();

            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(1200);
            }

            if (_icmpHandle != IntPtr.Zero && _icmpHandle != INVALID_HANDLE_VALUE)
            {
                try { IcmpCloseHandle(_icmpHandle); } catch { }
                _icmpHandle = IntPtr.Zero;
            }
            if (_replyBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_replyBuf);
                _replyBuf = IntPtr.Zero;
            }
            _stopEvent.Dispose();
            _wakeEvent.Dispose();
        }
    }
}
