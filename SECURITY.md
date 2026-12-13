# Security Policy

## Supported Versions

Only the latest release on the `main` branch is actively supported with security fixes.

| Version | Supported |
| ------- | --------- |
| 1.0.x   | Yes       |

## Reporting a Vulnerability

If you discover a security vulnerability in ControlCenter (for example, an IPC/named-pipe privilege boundary issue, unsafe deserialization, or unintended command execution):

1. **Do not** open a public GitHub issue with exploit details.
2. Report it privately using GitHub's **Private Vulnerability Reporting** feature on the repository's **Security** tab (`https://github.com/hueynak-png/ControlCenter/security/advisories/new`).
3. Include a clear description of the issue, affected component(s), reproduction steps, and potential impact.

We will acknowledge reports within 7 days and work with you on a fix and coordinated disclosure.

## Privilege & Hardware Access Model

ControlCenter is designed to minimize system attack surface:

- **No kernel drivers bundled**: The project does **not** ship `WinRing0`, `inpoutx64`, or any custom kernel driver.
- **No game process injection**: FPS and 1% Low telemetry use Windows Event Tracing (`Microsoft-Windows-DXGI`) or read-only RTSS shared memory; no DLLs are injected into games.
- **Standard Windows APIs + optional vendor DLLs**: Hardware controls rely on Windows inbox APIs (`powrprof.dll`, `dxva2.dll`, `hid.dll`, `setupapi.dll`, `ole32.dll`, `xinput1_4.dll`, etc.). Optional CPU/GPU sensors dynamically load official vendor DLLs (`nvml.dll`, `Platform.dll`) only if the user already has NVIDIA drivers or AMD Ryzen Master installed.
- **Administrator elevation**:
  - `ControlCenter`, `PowerModeSwitcher`, and `BatteryHub` run as standard user processes.
  - `MiniScreen` requests administrator privileges only when ETW DXGI FPS tracing or AMD Ryzen Master SDK access is needed; without elevation, it falls back gracefully to available user-mode metrics.
- **Local-only IPC**: All named pipes (`ControlCenter.*`) and memory-mapped snapshots (`Local\...`) are strictly local to the user session and do not open listening network sockets.
