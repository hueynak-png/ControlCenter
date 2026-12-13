using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LittleTools.Shared;

namespace ControlCenter
{
    public static class Program
    {
        private const string MutexName = "Local\\ControlCenter_SingleInstance_Mutex";
        private const string EventName = "Local\\ControlCenter_ShowPopover_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            PlatformUtil.EnableHighDpi();

            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "--preview", StringComparison.OrdinalIgnoreCase))
            {
                string langOverride = args.Length >= 3 ? args[2] : null;
                return RunPreviewCapture(args[1], langOverride);
            }

            bool trayOnly = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        trayOnly = true;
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
                catch
                {
                    IpcCommandClient.Send(IpcConstants.ControlCenterPipe, "show_popover", 200);
                }
                instanceMutex.Dispose();
                return 0;
            }

            EventWaitHandle showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            TrayController controller = new TrayController(showSignal, !trayOnly);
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

        private static int RunPreviewCapture(string outDir, string langOverride)
        {
            Directory.CreateDirectory(outDir);
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            using (TrayController controller = new TrayController(null, false))
            {
                if (!string.IsNullOrEmpty(langOverride))
                {
                    controller.Config.LanguagePreference = UiLocalizer.NormalizePreference(langOverride);
                    UiLocalizer.SetPreference(controller.Config.LanguagePreference);
                }
                PopoverWindow win = controller.Popover;
                win.SuppressAutoHide = true;
                win.ForceOpaquePreview = true;

                DispatcherTimer timer = new DispatcherTimer();
                int step = 0;
                timer.Interval = TimeSpan.FromMilliseconds(450);
                timer.Tick += delegate(object s, EventArgs e)
                {
                    if (step == 0)
                    {
                        controller.Config.ThemePreference = "dark";
                        win.ShowPopover();
                    }
                    else if (step == 1)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-dark-main.png"));
                        win.ShowViewForDebug("audio");
                    }
                    else if (step == 2)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-dark-audio.png"));
                        win.ShowViewForDebug("fps");
                    }
                    else if (step == 3)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-dark-fps.png"));
                        win.ShowViewForDebug("services");
                    }
                    else if (step == 4)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-dark-services.png"));
                        win.ShowViewForDebug("settings");
                    }
                    else if (step == 5)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-dark-settings.png"));
                        controller.Config.ThemePreference = "light";
                        win.ShowViewForDebug("main");
                    }
                    else if (step == 6)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "cc-light-main.png"));
                        timer.Stop();
                        app.Shutdown();
                    }
                    step++;
                };
                timer.Start();
                app.Run();
            }
            return 0;
        }

        private static void SaveElementPng(FrameworkElement el, string path)
        {
            el.UpdateLayout();
            int w = Math.Max(1, (int)Math.Ceiling(el.ActualWidth));
            int h = Math.Max(1, (int)Math.Ceiling(el.ActualHeight));
            RenderTargetBitmap rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(el);

            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(path))
            {
                enc.Save(fs);
            }
        }
    }
}
