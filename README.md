# ControlCenter

English | [简体中文](README.zh-CN.md)

[![Build Windows Binaries](https://github.com/hueynak-png/ControlCenter/actions/workflows/build.yml/badge.svg)](https://github.com/hueynak-png/ControlCenter/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10/11](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4.svg)](#system-requirements--hardware-compatibility)

**ControlCenter** is a lightweight, zero-dependency Windows desktop utility suite that unifies daily hardware control, power/gaming automation, wireless peripheral battery tracking, and live system telemetry into a single native system-tray popover.

Built directly on inbox .NET Framework 4.0 and WPF without NuGet packages, Electron, or unsigned kernel drivers, all four compiled executables together are under 750 KB.

---

## Screenshots

| Control Center (Dark) | Control Center (Light) |
| :---: | :---: |
| ![ControlCenter Dark Mode](docs/screenshots/cc-dark-main-en.png) | ![ControlCenter Light Mode](docs/screenshots/cc-light-main-en.png) |

| Preferences & Language Switcher | Audio Output Switcher |
| :---: | :---: |
| ![Preferences](docs/screenshots/cc-dark-settings-en.png) | ![Audio Output Switcher](docs/screenshots/cc-dark-audio.png) |

---

## Core Features & Technical Highlights

ControlCenter is organized as a unified frontend (`ControlCenter.exe`) paired with three independent background workers that can also run standalone:

### 1. ControlCenter (`ControlCenter.exe`)
- **Unified Single-Tray Entry**: Optionally hides worker tray icons so only one icon sits in the Windows notification area, and automatically restores worker trays if ControlCenter exits.
- **Power Mode Switching**: Large one-click tiles for `Home`, `Office`, and `Game` modes, synced live with `PowerModeSwitcher`.
- **CoreAudio Control**: Instant playback device switching, master volume slider, and one-click global microphone mute (default comms or all active capture endpoints).
- **Hardware Display Brightness**: Controls desktop monitor backlight via DDC/CI (`dxva2.dll`) with WMI laptop panel fallback, plus brightness/backlight control for the USB secondary screen.
- **Live Telemetry & FPS History**: Displays CPU/GPU temperature, power draw, network latency, and recent game FPS / 1% Low session records streamed from `MiniScreen`.
- **Peripheral Battery Rings**: Shows live battery percentages for wireless mice, headsets, and gamepads streamed from `BatteryHub`.
- **Bilingual UI (`en-US` / `zh-CN`)**: Automatically follows your Windows UI language or lets you switch between `Auto`, `中文`, and `English` in Preferences.
- **Self-Healing & Unified Backup**: 30-second heartbeat watchdog restarts crashed workers automatically, and a built-in backup/restore tool exports or imports all four JSON configs in one step.

### 2. PowerModeSwitcher (`PowerModeSwitcher.exe`)
- **Automated Game Detection**: Background-thread `GameWatcher` automatically enters Game Mode when configured executables launch and restores the previous mode on exit.
- **Gaming Environment Helpers**: Applies Windows power plan GUIDs, display/sleep timeouts, 1 ms multimedia timer (`timeBeginPeriod`), Do Not Disturb toggle, monitor max-refresh-rate check, and configurable DDC/CI VCP presets.
- **Input & Accidental-Press Protection**: `SetWinEventHook`-based English IME lock for games, triple-tap `WinKeyGuard`, optional global hotkeys (`Ctrl+Alt+G` / `Ctrl+Alt+L`), and CLI IPC (`--apply`).

### 3. MiniScreen (`MiniScreen.exe`)
- **Driverless 3.5" USB LCD Support**: Directly drives Turing Smart Screen / TURZX 480×320 USB serial displays (`VID_1A86&PID_5722`) without vendor background bloatware.
- **Dirty-Tile Differential Rendering**: Splits the framebuffer into 40×32 tiles and pushes only changed regions, automatically coalescing into a full-frame transfer when dirty coverage reaches ≥65%.
- **Zero-Injection FPS & Hardware Telemetry**:
  - Measures FPS and 1% Low via Windows ETW (`Microsoft-Windows-DXGI`) with optional RTSS shared-memory fallback—no DLL injection into games (compatible with strict anti-cheat modes such as CS2 Trusted Mode).
  - Reads CPU telemetry via AMD Ryzen Master SDK (`Platform.dll`, with 3.0.x ABI layout guard) with universal fallback for Intel / non-Ryzen-Master CPUs (Windows Registry + Performance Counters + ACPI WMI thermal zones).
  - Reads GPU metrics via NVIDIA NVML (`nvml.dll`), AMD Radeon ADL (`atiadlxx.dll` / `atiadlxy.dll`), or Windows WDDM GPU Engine / Adapter Memory Performance Counters (Intel Arc / integrated GPUs)—all dynamically loaded only when installed by the user's official drivers.
  - Logs frame-drop and latency spikes (`AnomalyLogger`) along with the top-2 background CPU consumers.

### 4. BatteryHub (`BatteryHub.exe`)
- **Multi-Protocol Peripheral Battery Monitor**: Supports MCHOSE 2.4 GHz HID mice, Bluetooth/BLE devices (`DEVPKEY_Bluetooth_Battery`), Xbox (XInput) / DualSense / DualShock 4 controllers, Logitech HID++ 2.0 devices, and standard HID battery-page peripherals.
- **Sleep-State Caching & Alerts**: Retains last-known battery levels while wireless mice sleep and sends configurable low-battery notifications.

---

## System Requirements & Hardware Compatibility

- **OS**: Windows 10 (1903+) or Windows 11 (64-bit). Windows 11 Acrylic backdrop is enabled automatically on supported builds.
- **Runtime**: .NET Framework 4.0+ (pre-installed on all Windows 10/11 systems; no extra runtime download required).
- **Hardware Support**:
  - **Core features** (power plans, CoreAudio, volume/mic mute, WMI brightness, Bluetooth/XInput battery): Works on standard Windows PCs and laptops.
  - **Monitor brightness & VCP presets**: Requires a desktop monitor with DDC/CI enabled in its OSD.
  - **GPU telemetry**: Supports NVIDIA GPUs (`nvml.dll`), AMD Radeon GPUs (`atiadlxx.dll` / `atiadlxy.dll`), and Intel Arc / integrated / generic WDDM GPUs (Windows Performance Counters).
  - **CPU temperature/power/clock**: Uses AMD Ryzen Master SDK (`Platform.dll`) when installed; falls back to Windows Performance Counters (live clock & load) and ACPI WMI thermal zones on Intel and non-Ryzen-Master systems.
  - **Secondary USB screen**: Optional; targets Turing Smart Screen / TURZX 3.5" 480×320 USB displays (`CH340` / `VID_1A86&PID_5722`).
- **Administrator Privileges**:
  - `ControlCenter`, `PowerModeSwitcher`, and `BatteryHub` run as standard user processes.
  - `MiniScreen` only requires administrator elevation for ETW DXGI FPS tracing and AMD Ryzen Master SDK access; without elevation, it gracefully degrades to user-mode metrics.
  - No kernel drivers (`WinRing0`, etc.) are bundled or installed.

---

## Download, Installation & Usage

1. Download `ControlCenter-v1.0.0-win-x64.zip` and `SHA256SUMS.txt` from the [GitHub Releases](https://github.com/hueynak-png/ControlCenter/releases) page.
2. Verify the archive checksum (optional):
   ```powershell
   Get-FileHash .\ControlCenter-v1.0.0-win-x64.zip -Algorithm SHA256
   ```
3. Extract the archive to a permanent folder (for example, `C:\Tools\ControlCenter`).
4. Run `ControlCenter\ControlCenter.exe`.
   - On first launch, each tool creates its own local JSON config file automatically (see `*.example.json` in each subfolder for reference).
   - Enable **Start with Windows** inside ControlCenter's Preferences page if you want ControlCenter to manage all background workers automatically on login.
5. Each sub-tool (`PowerModeSwitcher.exe`, `MiniScreen.exe`, `BatteryHub.exe`) can also be launched independently if you only want a specific module.

---

## Building from Source

No Visual Studio, .NET SDK, or NuGet restore is required. Every module compiles directly with the inbox Windows .NET Framework 4.0 compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

```powershell
git clone https://github.com/hueynak-png/ControlCenter.git
cd ControlCenter
.\build-all.ps1
```

This compiles all four executables in place:
- `ControlCenter\ControlCenter.exe`
- `PowerModeSwitcher\PowerModeSwitcher.exe`
- `MiniScreen\MiniScreen.exe`
- `BatteryHub\BatteryHub.exe`

You can also run `build.ps1` inside any individual module folder.

### Running Tests

Run the zero-dependency unit test suite (covers shared IPC memory-mapped snapshots, named pipes, cross-process DDC/CI mutex, `PlatformUtil`, module models, and example config schema validation):

```powershell
.\run-tests.ps1
```

---

## Technical Architecture

```text
┌──────────────────────────────────────────────────────────────────────┐
│                        ControlCenter.exe (WPF)                       │
│   Single-tray UI · CoreAudio · DDC/CI Brightness · Watchdog/Backup   │
└───────────┬──────────────────────┬──────────────────────┬────────────┘
            │ Named Pipe + MMF     │ Named Pipe + MMF     │ Named Pipe + MMF
            ▼                      ▼                      ▼
┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐
│ PowerModeSwitcher  │  │     MiniScreen     │  │     BatteryHub     │
│ Power plans, Game  │  │ TURZX 3.5" LCD,    │  │ MCHOSE, BLE, HID++ │
│ Watcher, IME lock, │  │ ETW FPS, NVML/AMD  │  │ XInput, DualSense  │
│ WinKeyGuard, VCP   │  │ telemetry, logger  │  │ battery publisher  │
└─────────┬──────────┘  └────────────────────┘  └────────────────────┘
          │
          └────── Cross-process DDC/CI Mutex (Shared/DdcCiBus.cs) ─────┘
```

- **Process Isolation**: Each worker runs in its own process. A stall in USB serial I/O, HID polling, or DDC/CI monitor communication never freezes the ControlCenter UI or other modules.
- **IPC (`Shared/LittleToolsIpc.cs`)**:
  - **Memory-Mapped Files (`Local\...`)**: Lock-free, low-overhead live state snapshots (telemetry, FPS history, active power mode, peripheral batteries).
  - **Named Pipes**: Explicit control commands (switch power mode, toggle backlight, show/hide worker tray icon, open native panel, reload config).
- **Hardware Bus Serialization (`Shared/DdcCiBus.cs`)**: A global named mutex coordinates DDC/CI transactions between `ControlCenter` (brightness slider) and `PowerModeSwitcher` (game-mode VCP presets) so concurrent I²C-over-DisplayPort calls do not collide.

---

## Known Limitations

- **UI Localization**: `ControlCenter` supports `en-US` and `zh-CN` (auto-detected or selectable in Preferences); the standalone native panels of the three background workers (`PowerModeSwitcher`, `MiniScreen`, `BatteryHub`) are currently Simplified Chinese.
- **CPU / GPU Telemetry Fallback Limits**: On Intel CPUs or systems without AMD Ryzen Master, CPU temperature depends on OEM ACPI thermal zone availability (`MSAcpi_ThermalZoneTemperature`) and package power draw is not exposed without kernel drivers. On generic WDDM GPUs without NVML/ADL, utilization and dedicated VRAM are reported without GPU temperature/fan metrics.
- **USB Secondary Display**: `MiniScreen` currently targets Turing Smart Screen / TURZX 3.5" (480×320) Revision A/B serial displays.
- **Unsigned Binaries**: Release binaries are not Authenticode code-signed; Windows SmartScreen may prompt on first launch (you can verify SHA-256 hashes or build directly from source in seconds with `.\build-all.ps1`).
- **2.4 GHz HID Battery Protocols**: Proprietary wireless mouse dongles vary widely by vendor; currently MCHOSE 2.4 GHz, Logitech HID++ 2.0, Bluetooth/BLE, standard HID battery page, and major gamepads are implemented.

---

## Roadmap

- [x] English / bilingual UI localization (`en-US` & `zh-CN`) in `ControlCenter`
- [x] Additional GPU/CPU telemetry providers (AMD ADL / Intel & WDDM GPU / non-Ryzen-Master CPU fallback)
- [ ] Extend `en-US` localization to standalone worker popovers (`PowerModeSwitcher`, `MiniScreen`, `BatteryHub`)
- [ ] Expanded HID battery protocol definitions for more 2.4 GHz wireless peripherals
- [x] Automated unit tests in GitHub Actions CI (`.\run-tests.ps1`)
- [ ] Optional MSI / Winget packaging once user adoption grows

---

## License & Contributing

ControlCenter is released under the [MIT License](LICENSE).

Contributions, bug reports, and hardware protocol additions are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request, and report security issues privately per [SECURITY.md](SECURITY.md).
