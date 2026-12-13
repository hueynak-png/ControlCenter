using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using LittleTools.Shared;

namespace ControlCenterTests
{
    internal static class Assert
    {
        public static void IsTrue(bool condition, string message)
        {
            if (!condition) throw new Exception("Assert.IsTrue failed: " + message);
        }

        public static void IsFalse(bool condition, string message)
        {
            if (condition) throw new Exception("Assert.IsFalse failed: " + message);
        }

        public static void AreEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception("Assert.AreEqual failed (" + message + "): expected=[" + expected + "], actual=[" + actual + "]");
            }
        }

        public static void NotNull(object obj, string message)
        {
            if (obj == null) throw new Exception("Assert.NotNull failed: " + message);
        }

        public static void IsNull(object obj, string message)
        {
            if (obj != null) throw new Exception("Assert.IsNull failed: " + message);
        }
    }

    internal static class Program
    {
        private static int _passed;
        private static int _failed;
        private static string _repoRoot;

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        public static int Main(string[] args)
        {
            _repoRoot = (args != null && args.Length > 0 && Directory.Exists(args[0]))
                ? Path.GetFullPath(args[0])
                : Environment.CurrentDirectory;

            Console.WriteLine("=== ControlCenter Unit Test Suite ===");
            Console.WriteLine("RepoRoot: " + _repoRoot);

            // 1. Shared IPC - Memory-Mapped Snapshots
            Run("IPC.Snapshot.PowerMode_RoundTrip", TestIpcPowerModeSnapshotRoundTrip);
            Run("IPC.Snapshot.MiniScreen_UnicodeAndUpdates", TestIpcMiniScreenSnapshotUpdates);
            Run("IPC.Snapshot.BatteryHub_DeviceList", TestIpcBatteryHubSnapshotRoundTrip);
            Run("IPC.Snapshot.MagicMismatch_ReturnsNull", TestIpcMagicMismatch);
            Run("IPC.Snapshot.PublisherDispose_DisconnectsReader", TestIpcPublisherDispose);

            // 2. Shared IPC - Named Pipes
            Run("IPC.NamedPipe.RequestReply_AndUnicode", TestIpcNamedPipeRoundTrip);
            Run("IPC.NamedPipe.HandlerException_ReturnsError", TestIpcNamedPipeHandlerException);

            // 3. Shared DdcCiBus
            Run("Shared.DdcCiBus.RunExclusive_BasicAndNullGuards", TestDdcCiBusBasic);
            Run("Shared.DdcCiBus.RunExclusive_CrossThreadMutualExclusion", TestDdcCiBusMutualExclusion);

            // 4. Shared PlatformUtil
            Run("Shared.PlatformUtil.FormatJson_PreservesStringsAndEscapes", TestPlatformUtilFormatJson);
            Run("Shared.PlatformUtil.WriteTextAtomic_CreateOverwriteNoTempLeftover", TestPlatformUtilWriteTextAtomic);
            Run("Shared.PlatformUtil.ResolveIsDark_ExplicitModes", TestPlatformUtilResolveIsDark);

            // 5. ControlCenter Models & Example Config
            Run("ControlCenter.Config.DefaultsAndPathResolution", TestControlCenterConfigDefaults);
            Run("ControlCenter.ExampleConfig.DeserializesCleanly", TestControlCenterExampleJson);

            // 6. BatteryHub Models & Example Config
            Run("BatteryHub.BatteryDevice.CloneIsIndependent", TestBatteryDeviceClone);
            Run("BatteryHub.ExampleConfig.DeserializesCleanly", TestBatteryHubExampleJson);

            // 7. PowerModeSwitcher Models & Example Config
            Run("PowerModeSwitcher.PowerMode.CloneAndMatching", TestPowerModeMatching);
            Run("PowerModeSwitcher.ExampleConfig.DeserializesCleanly", TestPowerModeExampleJson);

            // 8. MiniScreen Models, Example Config & FpsSessionTracker
            Run("MiniScreen.ExampleConfig.DeserializesCleanly", TestMiniScreenExampleJson);
            Run("MiniScreen.FpsSessionTracker.IgnoresInvalidDeltasSafely", TestFpsSessionTrackerGuards);

            // 9. Bilingual UI Localizer
            Run("Shared.UiLocalizer.PreferenceResolutionAndTranslation", TestUiLocalizer);

            // 10. Expanded Hardware Sensors (AMD ADL + Generic Intel/WDDM Fallback)
            Run("MiniScreen.GenericHardwareSensor.NameCleaningAndAcpiTemp", TestGenericHardwareSensorHelpers);
            Run("MiniScreen.AmdAdlGpuSensor.PowerDecodeAndSafeInit", TestAmdAdlGpuSensorHelpers);

            Console.WriteLine("-------------------------------------");
            Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static string UniqueIpcName(string prefix)
        {
            return prefix + "_" + Guid.NewGuid().ToString("N");
        }

        private static void TestIpcPowerModeSnapshotRoundTrip()
        {
            string mapName = @"Local\" + UniqueIpcName("CC_Test_PM");
            const int magic = 0x54455331;
            using (JsonSnapshotPublisher<PowerModeSnapshotDto> pub = new JsonSnapshotPublisher<PowerModeSnapshotDto>(mapName, magic))
            using (JsonSnapshotReader<PowerModeSnapshotDto> reader = new JsonSnapshotReader<PowerModeSnapshotDto>(mapName, magic))
            {
                PowerModeSnapshotDto dto = new PowerModeSnapshotDto
                {
                    ActiveModeId = "gaming",
                    ActiveModeName = "Game Mode",
                    ActiveModeColorHex = "#FF453A",
                    SchemeName = "High performance",
                    HasBattery = false,
                    AcDisplayMinutes = 0,
                    AcSleepMinutes = 0,
                    BoostActive = true,
                    ImeEnglishLocked = true,
                    WinKeyGuarded = true,
                    RefreshRateHz = 240,
                    AutoGameSwitchEnabled = true,
                    DetectedGameProcess = "cs2.exe",
                    TrayVisible = false
                };
                pub.Publish(dto);

                PowerModeSnapshotDto got = reader.Read();
                Assert.NotNull(got, "snapshot should be read");
                Assert.IsTrue(reader.IsConnected, "reader should be connected");
                Assert.AreEqual("gaming", got.ActiveModeId, "ActiveModeId");
                Assert.AreEqual(240, got.RefreshRateHz, "RefreshRateHz");
                Assert.AreEqual("cs2.exe", got.DetectedGameProcess, "DetectedGameProcess");
                Assert.IsTrue(got.BoostActive && got.ImeEnglishLocked, "gaming flags");
            }
        }

        private static void TestIpcMiniScreenSnapshotUpdates()
        {
            string mapName = @"Local\" + UniqueIpcName("CC_Test_MS");
            const int magic = 0x54455332;
            using (JsonSnapshotPublisher<MiniScreenSnapshotDto> pub = new JsonSnapshotPublisher<MiniScreenSnapshotDto>(mapName, magic))
            using (JsonSnapshotReader<MiniScreenSnapshotDto> reader = new JsonSnapshotReader<MiniScreenSnapshotDto>(mapName, magic))
            {
                MiniScreenSnapshotDto first = new MiniScreenSnapshotDto
                {
                    LcdConnected = true,
                    ActivePort = "COM3",
                    ScreenOn = true,
                    Brightness = 80,
                    ThemeId = "minimal",
                    CpuAvailable = true,
                    CpuName = "AMD Ryzen 7 7800X3D",
                    FpsAppName = "测试游戏",
                    HasPing = true,
                    PingMs = 24
                };
                pub.Publish(first);

                MiniScreenSnapshotDto got1 = reader.Read();
                Assert.NotNull(got1, "first snapshot");
                Assert.AreEqual(80, got1.Brightness, "initial brightness");
                Assert.AreEqual("测试游戏", got1.FpsAppName, "Unicode FpsAppName");

                first.Brightness = 35;
                first.PingMs = 18;
                pub.Publish(first);

                MiniScreenSnapshotDto got2 = reader.Read();
                Assert.NotNull(got2, "second snapshot");
                Assert.AreEqual(35, got2.Brightness, "updated brightness");
                Assert.AreEqual(18, got2.PingMs, "updated ping");
            }
        }

        private static void TestIpcBatteryHubSnapshotRoundTrip()
        {
            string mapName = @"Local\" + UniqueIpcName("CC_Test_BH");
            const int magic = 0x54455333;
            using (JsonSnapshotPublisher<BatteryHubSnapshotDto> pub = new JsonSnapshotPublisher<BatteryHubSnapshotDto>(mapName, magic))
            using (JsonSnapshotReader<BatteryHubSnapshotDto> reader = new JsonSnapshotReader<BatteryHubSnapshotDto>(mapName, magic))
            {
                BatteryHubSnapshotDto dto = new BatteryHubSnapshotDto
                {
                    DeviceCount = 2,
                    LowestPercent = 18,
                    AnyLowAlert = true,
                    AnyCharging = false,
                    LowestDeviceName = "Wireless Mouse"
                };
                dto.Devices.Add(new BatteryDeviceDto
                {
                    Id = "mouse:1",
                    DisplayName = "Wireless Mouse",
                    Kind = "Mouse",
                    Connection = "Wireless24G",
                    Percent = 18,
                    IsLowBattery = true
                });
                dto.Devices.Add(new BatteryDeviceDto
                {
                    Id = "pad:1",
                    DisplayName = "Gamepad",
                    Kind = "Gamepad",
                    Connection = "Bluetooth",
                    Percent = 85,
                    IsLowBattery = false
                });
                pub.Publish(dto);

                BatteryHubSnapshotDto got = reader.Read();
                Assert.NotNull(got, "battery snapshot");
                Assert.AreEqual(2, got.DeviceCount, "DeviceCount");
                Assert.AreEqual(2, got.Devices.Count, "Devices.Count");
                Assert.AreEqual(18, got.LowestPercent, "LowestPercent");
                Assert.IsTrue(got.AnyLowAlert, "AnyLowAlert");
            }
        }

        private static void TestIpcMagicMismatch()
        {
            string mapName = @"Local\" + UniqueIpcName("CC_Test_Magic");
            using (JsonSnapshotPublisher<PowerModeSnapshotDto> pub = new JsonSnapshotPublisher<PowerModeSnapshotDto>(mapName, 0x11112222))
            using (JsonSnapshotReader<PowerModeSnapshotDto> reader = new JsonSnapshotReader<PowerModeSnapshotDto>(mapName, 0x33334444))
            {
                pub.Publish(new PowerModeSnapshotDto { ActiveModeId = "home" });
                PowerModeSnapshotDto got = reader.Read();
                Assert.IsNull(got, "magic mismatch must return null");
                Assert.IsFalse(reader.IsConnected, "reader must not report connected");
            }
        }

        private static void TestIpcPublisherDispose()
        {
            string mapName = @"Local\" + UniqueIpcName("CC_Test_Dispose");
            const int magic = 0x54455335;
            using (JsonSnapshotReader<PowerModeSnapshotDto> reader = new JsonSnapshotReader<PowerModeSnapshotDto>(mapName, magic))
            {
                using (JsonSnapshotPublisher<PowerModeSnapshotDto> pub = new JsonSnapshotPublisher<PowerModeSnapshotDto>(mapName, magic))
                {
                    pub.Publish(new PowerModeSnapshotDto { ActiveModeId = "office" });
                    Assert.NotNull(reader.Read(), "reader should read before dispose");
                }
                PowerModeSnapshotDto after = reader.Read();
                Assert.IsNull(after, "reader must return null after publisher clears magic on dispose");
                Assert.IsFalse(reader.IsConnected, "reader disconnected after dispose");
            }
        }

        private static void TestIpcNamedPipeRoundTrip()
        {
            string pipeName = UniqueIpcName("CC_TestPipe");
            using (IpcCommandServer server = new IpcCommandServer(pipeName, delegate(string cmd)
            {
                if (cmd == "ping") return "PONG";
                return "ECHO:" + cmd;
            }))
            {
                Thread.Sleep(50);
                string r1 = IpcCommandClient.Send(pipeName, "ping", 1000);
                Assert.AreEqual("PONG", r1, "ping response");

                Thread.Sleep(40);
                string r2 = IpcCommandClient.Send(pipeName, "mode 办公外出", 1000);
                Assert.AreEqual("ECHO:mode 办公外出", r2, "Unicode echo response");
            }
        }

        private static void TestIpcNamedPipeHandlerException()
        {
            string pipeName = UniqueIpcName("CC_TestPipeErr");
            using (IpcCommandServer server = new IpcCommandServer(pipeName, delegate(string cmd)
            {
                if (cmd == "boom") throw new InvalidOperationException("simulated failure");
                return "OK";
            }))
            {
                Thread.Sleep(50);
                string errReply = IpcCommandClient.Send(pipeName, "boom", 1000);
                Assert.NotNull(errReply, "error reply should not be null");
                Assert.IsTrue(errReply.StartsWith("ERR:"), "error reply prefix");

                Thread.Sleep(40);
                string okReply = IpcCommandClient.Send(pipeName, "healthy", 1000);
                Assert.AreEqual("OK", okReply, "server should stay healthy after handler exception");
            }
        }

        private static void TestDdcCiBusBasic()
        {
            DdcCiBus.RunExclusive(null, 200);
            int fallback = DdcCiBus.RunExclusive<int>(null, 42, 200);
            Assert.AreEqual(42, fallback, "null func returns fallback");

            bool ran = false;
            DdcCiBus.RunExclusive(delegate { ran = true; }, 1000);
            Assert.IsTrue(ran, "action should run");

            int computed = DdcCiBus.RunExclusive<int>(delegate { return 100; }, -1, 1000);
            Assert.AreEqual(100, computed, "func return value");
        }

        private static void TestDdcCiBusMutualExclusion()
        {
            int activeInside = 0;
            int maxConcurrent = 0;
            int completed = 0;
            object metricLock = new object();

            ThreadStart worker = delegate
            {
                for (int i = 0; i < 15; i++)
                {
                    DdcCiBus.RunExclusive(delegate
                    {
                        int cur = Interlocked.Increment(ref activeInside);
                        lock (metricLock)
                        {
                            if (cur > maxConcurrent) maxConcurrent = cur;
                        }
                        Thread.Sleep(2);
                        Interlocked.Decrement(ref activeInside);
                        Interlocked.Increment(ref completed);
                    }, 3000);
                }
            };

            Thread t1 = new Thread(worker);
            Thread t2 = new Thread(worker);
            t1.Start();
            t2.Start();
            t1.Join();
            t2.Join();

            Assert.AreEqual(30, completed, "all 30 exclusive sections completed");
            Assert.AreEqual(1, maxConcurrent, "at most 1 thread inside DdcCiBus at a time");
        }

        private static void TestPlatformUtilFormatJson()
        {
            string raw = "{\"url\":\"https://example.com:8080/a\",\"msg\":\"say \\\"hi\\\"\",\"arr\":[1,2]}";
            string formatted = PlatformUtil.FormatJson(raw);
            Assert.IsTrue(formatted.Contains("\"https://example.com:8080/a\""), "colons inside strings must stay intact");
            Assert.IsTrue(formatted.Contains("\"say \\\"hi\\\"\""), "escaped quotes must stay intact");
            Assert.IsTrue(formatted.Contains(Environment.NewLine), "formatted JSON should contain newlines");
        }

        private static void TestPlatformUtilWriteTextAtomic()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cc-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "sample.json");
                PlatformUtil.WriteTextAtomic(file, "hello-1");
                Assert.AreEqual("hello-1", File.ReadAllText(file, Encoding.UTF8), "initial write");
                Assert.IsFalse(File.Exists(file + ".tmp"), "no leftover .tmp after create");

                PlatformUtil.WriteTextAtomic(file, "hello-2-中文");
                Assert.AreEqual("hello-2-中文", File.ReadAllText(file, Encoding.UTF8), "atomic overwrite");
                Assert.IsFalse(File.Exists(file + ".tmp"), "no leftover .tmp after overwrite");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestPlatformUtilResolveIsDark()
        {
            Assert.IsTrue(PlatformUtil.ResolveIsDark("dark"), "dark -> true");
            Assert.IsTrue(PlatformUtil.ResolveIsDark("DARK"), "DARK -> true");
            Assert.IsFalse(PlatformUtil.ResolveIsDark("light"), "light -> false");
            Assert.IsFalse(PlatformUtil.ResolveIsDark("LIGHT"), "LIGHT -> false");
        }

        private static void TestControlCenterConfigDefaults()
        {
            ControlCenter.ControlCenterConfig cfg = new ControlCenter.ControlCenterConfig();
            Assert.AreEqual(2, cfg.SchemaVersion, "SchemaVersion");
            Assert.AreEqual("auto", cfg.ThemePreference, "ThemePreference");
            Assert.IsTrue(cfg.EnableAcrylicBackdrop && cfg.SelfHealingEnabled, "modern defaults enabled");

            string rooted = ControlCenter.ConfigStore.ResolveExePath(@"C:\Windows\notepad.exe", "fallback.exe");
            Assert.AreEqual(@"C:\Windows\notepad.exe", rooted, "rooted path preserved");

            string fallback = ControlCenter.ConfigStore.ResolveExePath("", @"..\PowerModeSwitcher\PowerModeSwitcher.exe");
            Assert.IsTrue(Path.IsPathRooted(fallback) && fallback.EndsWith("PowerModeSwitcher.exe", StringComparison.OrdinalIgnoreCase), "fallback resolved");
        }

        private static T DeserializeFile<T>(string relativePath) where T : class
        {
            string fullPath = Path.Combine(_repoRoot, relativePath);
            Assert.IsTrue(File.Exists(fullPath), "Example config missing: " + fullPath);
            byte[] bytes = File.ReadAllBytes(fullPath);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
                return ser.ReadObject(ms) as T;
            }
        }

        private static void TestControlCenterExampleJson()
        {
            ControlCenter.ControlCenterConfig cfg = DeserializeFile<ControlCenter.ControlCenterConfig>(@"ControlCenter\controlcenter.example.json");
            Assert.NotNull(cfg, "controlcenter.example.json deserialized");
            Assert.AreEqual(2, cfg.SchemaVersion, "example SchemaVersion");
            Assert.AreEqual("auto", cfg.ThemePreference, "example ThemePreference");
            Assert.IsTrue(cfg.ManagePowerModeSwitcher && cfg.ManageMiniScreen && cfg.ManageBatteryHub, "manage flags");
        }

        private static void TestBatteryDeviceClone()
        {
            BatteryHub.BatteryDevice orig = new BatteryHub.BatteryDevice
            {
                Id = "mchose:1",
                RawName = "MCHOSE A7 Pro",
                DisplayName = "Mouse",
                Kind = BatteryHub.DeviceKind.Mouse,
                Connection = BatteryHub.ConnectionKind.Wireless24G,
                State = BatteryHub.BatteryState.Normal,
                HasBattery = true,
                Percent = 77,
                IsLowBattery = false
            };
            BatteryHub.BatteryDevice copy = orig.Clone();
            copy.Percent = 12;
            copy.DisplayName = "Changed";
            Assert.AreEqual(77, orig.Percent, "original Percent unchanged");
            Assert.AreEqual("Mouse", orig.DisplayName, "original DisplayName unchanged");
            Assert.AreEqual(12, copy.Percent, "copy Percent updated");
        }

        private static void TestBatteryHubExampleJson()
        {
            BatteryHub.BatteryConfig cfg = DeserializeFile<BatteryHub.BatteryConfig>(@"BatteryHub\batteryhub.example.json");
            Assert.NotNull(cfg, "batteryhub.example.json deserialized");
            Assert.AreEqual(1, cfg.SchemaVersion, "BatteryHub SchemaVersion");
            Assert.AreEqual(30, cfg.PollIntervalSec, "PollIntervalSec");
            Assert.AreEqual(20, cfg.LowBatteryThresholdPct, "LowBatteryThresholdPct");
        }

        private static void TestPowerModeMatching()
        {
            PowerModeSwitcher.PowerMode mode = new PowerModeSwitcher.PowerMode
            {
                Id = "gaming",
                Name = "Game",
                ColorHex = "not-a-color",
                AcDisplayMinutes = 0,
                AcSleepMinutes = 0,
                DcDisplayMinutes = 5,
                DcSleepMinutes = 15,
                PowerPlanPreference = "high",
                GameBoost = true
            };

            Assert.AreEqual("gamepad", mode.GetEffectiveIconKey(), "gaming icon fallback");
            Assert.AreEqual("high", mode.GetEffectivePlan(), "effective plan");
            Color fallbackColor = mode.GetDrawingColor();
            Assert.AreEqual(Color.FromArgb(10, 132, 255), fallbackColor, "invalid hex falls back to system blue");

            PowerModeSwitcher.PowerMode clone = mode.Clone();
            clone.Name = "Other";
            Assert.AreEqual("Game", mode.Name, "clone independence");

            PowerModeSwitcher.PowerStateSnapshot desktopMatch = new PowerModeSwitcher.PowerStateSnapshot
            {
                HasBattery = false,
                AcDisplayMinutes = 0,
                AcSleepMinutes = 0,
                SchemeKind = "high"
            };
            Assert.IsTrue(mode.Matches(desktopMatch), "desktop snapshot should match");

            PowerModeSwitcher.PowerStateSnapshot wrongPlan = new PowerModeSwitcher.PowerStateSnapshot
            {
                HasBattery = false,
                AcDisplayMinutes = 0,
                AcSleepMinutes = 0,
                SchemeKind = "balanced"
            };
            Assert.IsFalse(mode.Matches(wrongPlan), "wrong power plan should not match");
        }

        private static void TestPowerModeExampleJson()
        {
            PowerModeSwitcher.AppConfig cfg = DeserializeFile<PowerModeSwitcher.AppConfig>(@"PowerModeSwitcher\modes.example.json");
            Assert.NotNull(cfg, "modes.example.json deserialized");
            Assert.NotNull(cfg.Modes, "Modes list not null");
            Assert.IsTrue(cfg.Modes.Count >= 2, "at least 2 default modes in modes.example.json");
        }

        private static void TestMiniScreenExampleJson()
        {
            MiniScreen.ScreenConfig cfg = DeserializeFile<MiniScreen.ScreenConfig>(@"MiniScreen\miniscreen.example.json");
            Assert.NotNull(cfg, "miniscreen.example.json deserialized");
            Assert.IsTrue(cfg.Brightness >= 0 && cfg.Brightness <= 100, "example brightness in [0..100]");
        }

        private static void TestFpsSessionTrackerGuards()
        {
            using (MiniScreen.FpsSessionTracker tracker = new MiniScreen.FpsSessionTracker(7, 30))
            {
                tracker.RecordRawFrameDelta(0, 16.6);
                tracker.RecordRawFrameDelta(1234, 0.05);
                tracker.RecordRawFrameDelta(1234, 3000.0);
                tracker.RecordRawFrameDelta(1234, 16.6);
                Assert.IsTrue(tracker.LogFilePath.EndsWith("fps-sessions.log", StringComparison.OrdinalIgnoreCase), "LogFilePath");
            }
        }

        private static void TestUiLocalizer()
        {
            Assert.AreEqual("en", UiLocalizer.NormalizePreference("en-US"), "normalize en-US");
            Assert.AreEqual("zh", UiLocalizer.NormalizePreference("zh-CN"), "normalize zh-CN");
            Assert.AreEqual("auto", UiLocalizer.NormalizePreference("unknown"), "normalize unknown -> auto");

            Assert.IsFalse(UiLocalizer.ResolveIsEnglish("auto", "zh-CN"), "auto + zh-CN -> Chinese");
            Assert.IsTrue(UiLocalizer.ResolveIsEnglish("auto", "en-US"), "auto + en-US -> English");
            Assert.IsTrue(UiLocalizer.ResolveIsEnglish("en", "zh-CN"), "explicit en overrides zh-CN");
            Assert.IsFalse(UiLocalizer.ResolveIsEnglish("zh", "en-US"), "explicit zh overrides en-US");

            string prev = UiLocalizer.Preference;
            try
            {
                UiLocalizer.SetPreference("en");
                Assert.AreEqual("ControlCenter", UiLocalizer.T("控制中心", "ControlCenter"), "T in en");
                Assert.AreEqual("Home", UiLocalizer.TranslateModeName("在家模式", "home"), "mode Home");
                Assert.AreEqual("Game", UiLocalizer.TranslateModeName("游戏模式", "gaming"), "mode Game");
                Assert.IsTrue(UiLocalizer.TranslateModeSubtitle("高性能 · 永不熄屏").Contains("High Perf"), "subtitle translation");

                UiLocalizer.SetPreference("zh");
                Assert.AreEqual("控制中心", UiLocalizer.T("控制中心", "ControlCenter"), "T in zh");
                Assert.AreEqual("在家模式", UiLocalizer.TranslateModeName("在家模式", "home"), "zh passthrough");
            }
            finally
            {
                UiLocalizer.SetPreference(prev);
            }
        }

        private static void TestGenericHardwareSensorHelpers()
        {
            Assert.AreEqual("Core i7-14700K", MiniScreen.GenericHardwareSensor.CleanCpuName("Intel(R) Core(TM) i7-14700K CPU @ 3.40GHz"), "Intel CPU clean");
            Assert.AreEqual("Ryzen 7 7800X3D", MiniScreen.GenericHardwareSensor.CleanCpuName("AMD Ryzen 7 7800X3D 8-Core Processor"), "AMD CPU clean");
            Assert.AreEqual("Radeon RX 7900 XTX", MiniScreen.GenericHardwareSensor.CleanGpuName("AMD Radeon(TM) RX 7900 XTX"), "AMD GPU clean");
            Assert.AreEqual("Arc A770", MiniScreen.GenericHardwareSensor.CleanGpuName("Intel(R) Arc(TM) A770 Graphics"), "Intel Arc GPU clean");

            Assert.AreEqual(45.0f, MiniScreen.GenericHardwareSensor.KelvinTenthsToCelsius(3182), "45.0C from 3182 dK");
            Assert.AreEqual(0f, MiniScreen.GenericHardwareSensor.KelvinTenthsToCelsius(1000), "out-of-range low temp -> 0");
            Assert.AreEqual(0f, MiniScreen.GenericHardwareSensor.KelvinTenthsToCelsius(5000), "out-of-range high temp -> 0");

            using (MiniScreen.GenericHardwareSensor gen = new MiniScreen.GenericHardwareSensor())
            {
                Assert.IsTrue(!string.IsNullOrEmpty(gen.CpuName), "registry CPU name populated");
                MiniScreen.HardwareSnapshot snap = new MiniScreen.HardwareSnapshot();
                gen.SampleCpuFallback(snap);
                Assert.IsTrue(snap.CpuAvailable, "generic CPU fallback sets CpuAvailable");
            }
        }

        private static void TestAmdAdlGpuSensorHelpers()
        {
            Assert.AreEqual(125.0f, MiniScreen.AmdAdlGpuSensor.DecodeOverdrive6PowerWatts(125 * 256), "Q8.8 power decode");
            Assert.AreEqual(0f, MiniScreen.AmdAdlGpuSensor.DecodeOverdrive6PowerWatts(-10), "negative power -> 0");

            using (MiniScreen.AmdAdlGpuSensor adl = new MiniScreen.AmdAdlGpuSensor())
            {
                // Must initialize/dispose cleanly even on systems without AMD GPU drivers
                Assert.NotNull(adl.GpuName, "GpuName never null");
            }
        }
    }
}
