using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using LittleTools.Shared;

namespace BatteryHub
{
    public static class Program
    {
        private const string MutexName = "Local\\BatteryHub_SingleInstance_Mutex";
        private const string EventName = "Local\\BatteryHub_ShowPopover_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            PlatformUtil.EnableHighDpi();

            bool trayOnly = false;
            bool headless = false;
            string scanOutPath = null;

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
                    else if (string.Equals(args[i], "--scan-out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        scanOutPath = args[i + 1];
                        i++;
                    }
                }
            }

            if (!string.IsNullOrEmpty(scanOutPath))
            {
                return RunDiagnosticScan(scanOutPath);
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
                try { instanceMutex.ReleaseMutex(); } catch { }
                instanceMutex.Dispose();
            };

            return app.Run();
        }

        private static int RunDiagnosticScan(string outPath)
        {
            BatteryConfig cfg = ConfigStore.Load();
            using (BatteryManager mgr = new BatteryManager(cfg))
            {
                BatterySnapshot snap = mgr.RunSingleScanSync();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== BatteryHub Diagnostic Scan ===");
                sb.AppendLine("Detected Devices: " + snap.AllDetectedDevices.Count.ToString());
                for (int i = 0; i < snap.AllDetectedDevices.Count; i++)
                {
                    BatteryDevice d = snap.AllDetectedDevices[i];
                    sb.AppendLine(string.Format("  [{0}] {1} | Id={2} | Conn={3} | State={4} | Pct={5}% | Cache={6} | {7}",
                        d.ProviderName, d.DisplayName, d.Id, d.Connection, d.State, d.Percent, d.IsFromCache, d.DetailNote));
                }
                sb.AppendLine("=== Provider Logs ===");
                for (int i = 0; i < snap.Diagnostics.Count; i++)
                {
                    sb.AppendLine(snap.Diagnostics[i]);
                }
                File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            }
            return 0;
        }
    }
}
