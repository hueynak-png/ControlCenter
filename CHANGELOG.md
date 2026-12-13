# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Zero-dependency unit test suite (`tests/ControlCenter.Tests.cs` and `run-tests.ps1`) covering shared IPC memory-mapped snapshots, named pipe command server/client, cross-process `DdcCiBus` mutual exclusion, `PlatformUtil`, module models, and `*.example.json` schema validation.
- Integrated `.\run-tests.ps1` into GitHub Actions CI (`Build Windows Binaries` workflow).

### Fixed
- Updated `ControlCenter/controlcenter.example.json` to `SchemaVersion: 2` with `EnableAcrylicBackdrop` and `SelfHealingEnabled` fields.

## [1.0.0] - 2026-12-13

### Added
- **ControlCenter**: Unified single-tray Windows 10/11 desktop control center with dark/light/system themes and Windows 11 Acrylic backdrop.
  - One-click power mode switching (`Home`, `Office`, `Game`) coordinated with `PowerModeSwitcher`.
  - CoreAudio output device switcher, per-device master volume slider, and global microphone mute toggle.
  - Main monitor hardware brightness control via DDC/CI (`dxva2.dll`) with WMI laptop backlight fallback, plus MiniScreen brightness slider and theme switcher.
  - Peripheral battery summary rings synced from `BatteryHub`.
  - Live CPU/GPU/latency telemetry strip and recent game FPS session history synced from `MiniScreen`.
  - Headless worker tray takeover, 30-second heartbeat crash self-healing, unified notification relay, and one-click JSON config backup/restore across all four tools.
- **PowerModeSwitcher**: Power plan and gaming-session automation daemon.
  - Custom power profiles with Windows power plan GUIDs, display/sleep timeouts, DND toggle, 1 ms multimedia timer (`timeBeginPeriod`), and configurable DDC/CI monitor VCP presets.
  - Background-thread `GameWatcher` for automatic game mode entry/exit, max refresh rate check, `SetWinEventHook`-based English IME lock, triple-tap `WinKeyGuard`, optional global hotkeys (`Ctrl+Alt+G` / `Ctrl+Alt+L`), and `--apply` CLI IPC.
- **MiniScreen**: Driverless Turing Smart Screen / TURZX 3.5" (480×320) USB LCD companion and hardware telemetry engine.
  - Tile-based 40×32 dirty-region differential rendering with automatic full-frame coalescing when dirty coverage reaches ≥65%.
  - Hardware telemetry via AMD Ryzen Master SDK (`Platform.dll`, with 3.0.x ABI layout guard), NVIDIA NVML (`nvml.dll`), and Windows Performance Counters.
  - Zero-injection FPS & 1% Low monitoring via Windows ETW DXGI (`Microsoft-Windows-DXGI`) with optional RTSS shared-memory fallback, per-game session tracking (`FpsSessionTracker`), and anomaly logging (`AnomalyLogger`) with top-2 background CPU process capture.
- **BatteryHub**: Wireless peripheral battery monitor and shared-memory publisher.
  - Supports MCHOSE 2.4 GHz HID mice, Bluetooth/BLE (`DEVPKEY_Bluetooth_Battery`), Xbox (XInput) / DualSense / DualShock 4 gamepads, Logitech HID++ 2.0, and standard HID battery devices.
  - Sleep-state battery caching and configurable low-battery notifications.
- **Shared Library & Tooling**:
  - Shared IPC (`LittleToolsIpc.cs`), cross-process DDC/CI mutex bus (`DdcCiBus.cs`), platform helpers (`PlatformUtil.cs`), and UI base classes (`AppleUiBase.cs`, `AppleMenuRenderer.cs`).
  - Zero-dependency build script (`build-all.ps1`) targeting built-in .NET Framework 4.0 `csc.exe`, plus GitHub Actions CI workflow.
