using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    internal static class Program
    {
        private const string MutexName = "Local\\PowerModeSwitcher_SingleInstance_Mutex";
        private const string ShowEventName = "Local\\PowerModeSwitcher_ShowWindow_Event";
        private const string ApplyEventName = "Local\\PowerModeSwitcher_ApplyMode_Event";

        internal static string CliApplySignalPath
        {
            get { return Path.Combine(Path.GetTempPath(), "PowerModeSwitcher_cli_apply.txt"); }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            PlatformUtil.EnableHighDpi();

            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "--apply", StringComparison.OrdinalIgnoreCase))
            {
                return RunCliApply(args[1]);
            }

            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "--preview", StringComparison.OrdinalIgnoreCase))
            {
                return RunPreviewCapture(args[1]);
            }

            bool openOnStart = true;
            bool headless = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        openOnStart = false;
                    }
                    else if (string.Equals(args[i], "--headless", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(args[i], "--no-tray", StringComparison.OrdinalIgnoreCase))
                    {
                        openOnStart = false;
                        headless = true;
                    }
                }
            }

            bool createdNew = false;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle existingEvent = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            existingEvent.Set();
                        }
                    }
                    catch { }
                    return 0;
                }

                using (EventWaitHandle showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (EventWaitHandle applySignal = new EventWaitHandle(false, EventResetMode.AutoReset, ApplyEventName))
                {
                    Application app = new Application();
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    using (TrayController controller = new TrayController(showSignal, applySignal, openOnStart, headless))
                    {
                        app.SessionEnding += delegate(object s, SessionEndingCancelEventArgs e)
                        {
                            controller.Dispose();
                        };
                        app.Run();
                    }
                }
            }
            return 0;
        }

        private static int RunCliApply(string targetNameOrId)
        {
            try
            {
                using (EventWaitHandle existingApply = EventWaitHandle.OpenExisting(ApplyEventName))
                {
                    File.WriteAllText(CliApplySignalPath, targetNameOrId ?? "", System.Text.Encoding.UTF8);
                    existingApply.Set();
                    return 0;
                }
            }
            catch { }

            AppConfig cfg = ConfigStore.Load();
            MonitorControl.ConfigureVcp(
                (byte)cfg.MonitorVcpCode,
                (uint)cfg.MonitorFpsPresetValue,
                (uint)cfg.MonitorNormalPresetValue);
            PowerMode found = null;
            for (int i = 0; i < cfg.Modes.Count; i++)
            {
                PowerMode m = cfg.Modes[i];
                if (string.Equals(m.Name, targetNameOrId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Id, targetNameOrId, StringComparison.OrdinalIgnoreCase))
                {
                    found = m;
                    break;
                }
            }

            if (found == null) return 2;

            PowerManager.ApplyMode(found);
            GamingEngine.ApplyDndForMode(found.GameBoost);
            MonitorControl.SetDisplayPresetSync(found.MonitorFpsPreset ? MonitorControl.ActivePresetFps : MonitorControl.ActivePresetOff);
            cfg.LastAppliedModeId = found.Id;
            ConfigStore.Save(cfg);
            return 0;
        }

        private static int RunPreviewCapture(string outDir)
        {
            Directory.CreateDirectory(outDir);
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            using (TrayController controller = new TrayController(null, false))
            {
                PopoverWindow win = controller.Popover;
                win.SuppressAutoHide = true;

                DispatcherTimer timer = new DispatcherTimer();
                int step = 0;
                timer.Interval = TimeSpan.FromMilliseconds(260);
                timer.Tick += delegate(object s, EventArgs e)
                {
                    if (step == 0)
                    {
                        controller.Config.ThemePreference = "dark";
                        win.ShowPopover();
                        win.BeginAnimation(UIElement.OpacityProperty, null);
                        win.Opacity = 1.0;
                    }
                    else if (step == 1)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "preview-v2-dark-main.png"));
                        win.OpenEditViewForDebug("gaming");
                    }
                    else if (step == 2)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "preview-v2-dark-edit.png"));
                        win.OpenSettingsViewForDebug();
                    }
                    else if (step == 3)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "preview-v2-dark-settings.png"));
                        win.OpenAutoGameViewForDebug();
                    }
                    else if (step == 4)
                    {
                        SaveElementPng(win, Path.Combine(outDir, "preview-v2-dark-autogame.png"));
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
