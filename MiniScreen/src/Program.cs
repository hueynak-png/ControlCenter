using System;
using System.Threading;
using System.Windows;
using LittleTools.Shared;

namespace MiniScreen
{
    public static class Program
    {
        private const string MutexName = "Local\\MiniScreen_SingleInstance_Mutex";
        private const string EventName = "Local\\MiniScreen_ShowPopover_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            PlatformUtil.EnableHighDpi();

            bool trayOnly = false;
            bool headless = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase))
                    {
                        trayOnly = true;
                    }
                    else if (string.Equals(args[i], "--headless", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(args[i], "--no-tray", StringComparison.OrdinalIgnoreCase))
                    {
                        trayOnly = true;
                        headless = true;
                    }
                }
            }

            bool createdNew;
            Mutex instanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(EventName))
                    {
                        ev.Set();
                    }
                }
                catch { }
                instanceMutex.Dispose();
                return 0;
            }

            EventWaitHandle showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            TrayController controller = new TrayController(showSignal, !trayOnly, headless);
            app.SessionEnding += delegate(object s, SessionEndingCancelEventArgs e)
            {
                controller.OnSystemShutdown();
            };
            app.Exit += delegate(object s, ExitEventArgs e)
            {
                controller.Dispose();
                showSignal.Dispose();
                instanceMutex.ReleaseMutex();
                instanceMutex.Dispose();
            };

            return app.Run();
        }
    }
}
