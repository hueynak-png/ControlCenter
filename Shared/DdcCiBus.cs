using System;
using System.Threading;

namespace LittleTools.Shared
{
    public static class DdcCiBus
    {
        private const string MutexName = "Local\\LittleTools_DdcCi_Bus_Mutex";

        public static void RunExclusive(Action action, int timeoutMs)
        {
            if (action == null) return;
            Mutex mutex = null;
            bool acquired = false;
            try
            {
                mutex = new Mutex(false, MutexName);
                try
                {
                    acquired = mutex.WaitOne(timeoutMs);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (acquired)
                {
                    action();
                }
            }
            finally
            {
                if (acquired && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null)
                {
                    try { mutex.Dispose(); } catch { }
                }
            }
        }

        public static T RunExclusive<T>(Func<T> func, T fallback, int timeoutMs)
        {
            if (func == null) return fallback;
            Mutex mutex = null;
            bool acquired = false;
            try
            {
                mutex = new Mutex(false, MutexName);
                try
                {
                    acquired = mutex.WaitOne(timeoutMs);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (acquired)
                {
                    return func();
                }
            }
            finally
            {
                if (acquired && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null)
                {
                    try { mutex.Dispose(); } catch { }
                }
            }
            return fallback;
        }
    }
}
