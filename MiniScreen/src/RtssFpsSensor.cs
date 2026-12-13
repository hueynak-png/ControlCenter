using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MiniScreen
{
    public sealed unsafe class RtssFpsSensor : IDisposable
    {
        private const uint FILE_MAP_READ = 0x0004;
        private const uint RTSS_SIGNATURE = 0x52545353; // 'RTSS'
        private const uint RTSS_DEAD = 0xDEAD;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenFileMappingW(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private IntPtr _hMap;
        private IntPtr _pView;
        private uint _lastAppPid;
        private string _cachedAppName = "";
        private readonly byte[] _nameBuf = new byte[260];

        private void EnsureMapped()
        {
            if (_pView != IntPtr.Zero)
            {
                uint sig = *(uint*)_pView.ToPointer();
                if (sig == RTSS_SIGNATURE) return;
                CloseMapping();
            }

            IntPtr hMap = OpenFileMappingW(FILE_MAP_READ, false, "RTSSSharedMemoryV2");
            if (hMap == IntPtr.Zero) return;

            IntPtr pView = MapViewOfFile(hMap, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
            if (pView == IntPtr.Zero)
            {
                CloseHandle(hMap);
                return;
            }

            _hMap = hMap;
            _pView = pView;
        }

        private void CloseMapping()
        {
            if (_pView != IntPtr.Zero)
            {
                UnmapViewOfFile(_pView);
                _pView = IntPtr.Zero;
            }
            if (_hMap != IntPtr.Zero)
            {
                CloseHandle(_hMap);
                _hMap = IntPtr.Zero;
            }
            _lastAppPid = 0;
            _cachedAppName = "";
        }

        public void Sample(HardwareSnapshot snap)
        {
            snap.RtssRunning = false;
            snap.HasFps = false;
            snap.Fps = 0f;
            snap.FrameTimeMs = 0f;
            snap.Fps1PctLow = 0f;
            snap.MaxFrameTimeMs = 0f;
            snap.FpsAppName = "";

            EnsureMapped();
            if (_pView == IntPtr.Zero) return;

            byte* basePtr = (byte*)_pView.ToPointer();
            uint sig = *(uint*)(basePtr + 0);
            if (sig == RTSS_DEAD || sig != RTSS_SIGNATURE)
            {
                CloseMapping();
                return;
            }

            uint version = *(uint*)(basePtr + 4);
            if ((version >> 16) < 2) return;

            snap.RtssRunning = true;

            uint appEntrySize = *(uint*)(basePtr + 8);
            uint appArrOffset = *(uint*)(basePtr + 12);
            uint appArrSize = *(uint*)(basePtr + 16);
            if (appEntrySize < 284 || appArrSize == 0 || appArrSize > 256) return;

            uint fgPid = 0;
            IntPtr fgHwnd = GetForegroundWindow();
            if (fgHwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fgHwnd, out fgPid);
            }

            uint lastRtssFgPid = (version >= 0x00020010) ? *(uint*)(basePtr + 68) : 0;
            uint nowTick = unchecked((uint)Environment.TickCount);

            int bestIdx = -1;
            int bestScore = -1;
            uint bestTime1 = 0;

            for (int i = 0; i < (int)appArrSize; i++)
            {
                byte* entry = basePtr + appArrOffset + (long)i * appEntrySize;
                uint pid = *(uint*)(entry + 0);
                if (pid == 0) continue;

                uint time0 = *(uint*)(entry + 268);
                uint time1 = *(uint*)(entry + 272);
                uint frames = *(uint*)(entry + 276);
                uint frameTimeUs = *(uint*)(entry + 280);

                if (time0 == 0 || time1 <= time0) continue;
                uint age = unchecked(nowTick - time1);
                if (age > 2500) continue;
                if (frames == 0 && frameTimeUs == 0) continue;

                int score = 1;
                if (pid == fgPid) score = 3;
                else if (pid == lastRtssFgPid) score = 2;

                if (score > bestScore || (score == bestScore && time1 > bestTime1))
                {
                    bestScore = score;
                    bestIdx = i;
                    bestTime1 = time1;
                }
            }

            if (bestIdx < 0) return;

            byte* best = basePtr + appArrOffset + (long)bestIdx * appEntrySize;
            uint bestPid = *(uint*)(best + 0);
            uint t0 = *(uint*)(best + 268);
            uint t1 = *(uint*)(best + 272);
            uint f = *(uint*)(best + 276);
            uint ftUs = *(uint*)(best + 280);

            float fps = 0f;
            if (f > 0 && t1 > t0)
            {
                fps = 1000.0f * f / (t1 - t0);
            }
            else if (ftUs > 0)
            {
                fps = 1000000.0f / ftUs;
            }

            if (fps <= 0.1f || fps > 5000.0f) return;

            snap.HasFps = true;
            snap.Fps = fps;
            snap.FrameTimeMs = ftUs > 0 ? (ftUs / 1000.0f) : (1000.0f / fps);

            if (bestPid != _lastAppPid)
            {
                _lastAppPid = bestPid;
                int len = 0;
                while (len < 259 && best[4 + len] != 0)
                {
                    _nameBuf[len] = best[4 + len];
                    len++;
                }
                string fullName = Encoding.Default.GetString(_nameBuf, 0, len);
                try
                {
                    string file = Path.GetFileNameWithoutExtension(fullName);
                    _cachedAppName = string.IsNullOrEmpty(file) ? "3D App" : file;
                }
                catch
                {
                    _cachedAppName = "3D App";
                }
            }
            snap.FpsAppName = _cachedAppName;
        }

        public void Dispose()
        {
            CloseMapping();
        }
    }
}
