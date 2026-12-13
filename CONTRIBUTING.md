# Contributing to ControlCenter

Thank you for your interest in contributing to ControlCenter.

## Design Principles

Before submitting a pull request, please keep the project's core constraints in mind:

1. **Zero external dependencies**: All four executables compile directly with the inbox Windows .NET Framework 4.0 compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`). Do not introduce NuGet packages, third-party binary DLLs, or kernel drivers.
2. **C# 5 language level**: Because `csc.exe` from .NET Framework 4.0 compiles C# 5 syntax, avoid C# 6+ syntax features (such as `$""` string interpolation, `?.` null-conditional operators, expression-bodied members, or `nameof`).
3. **Safe shared code**: Files in `Shared/` are compiled into all four projects (some of which compile without `/unsafe`). Keep `Shared/` free of `unsafe` blocks and project-specific namespaces.
4. **Decoupled processes**: Each tool (`ControlCenter`, `PowerModeSwitcher`, `MiniScreen`, `BatteryHub`) must remain able to run standalone as well as under `ControlCenter` management. Cross-process communication goes through `Shared/LittleToolsIpc.cs` (named pipes and memory-mapped files) and `Shared/DdcCiBus.cs` (cross-process mutex).
5. **No game injection or unsigned kernel drivers**: Telemetry and gaming helpers must rely strictly on standard Windows APIs (ETW, Win32, DXVA2, CoreAudio, HID) or optional runtime-loaded official vendor DLLs already installed on the user's system.

## Local Development Setup

### Requirements
- Windows 10 or Windows 11 (64-bit)
- .NET Framework 4.0+ (pre-installed on Windows)
- PowerShell 5.1+

### Building & Testing
Run from the repository root:

```powershell
.\build-all.ps1
.\run-tests.ps1
```

Or build an individual module:

```powershell
.\ControlCenter\build.ps1
.\PowerModeSwitcher\build.ps1
.\MiniScreen\build.ps1
.\BatteryHub\build.ps1
```

### Verification Checklist

Before opening a pull request:
- [ ] `.\build-all.ps1` completes with exit code `0` and produces all four executables.
- [ ] `.\run-tests.ps1` passes all unit tests with exit code `0`.
- [ ] No local configuration files (`controlcenter.json`, `modes.json`, `miniscreen.json`, `batteryhub.json`), logs, or compiled binaries are committed.
- [ ] No hardcoded user paths, machine names, or personal identifiers are introduced.
- [ ] Hardware-specific changes (e.g., new HID battery providers or DDC/CI VCP codes) fail gracefully when the target hardware is not present.

## Reporting Bugs & Suggesting Features

- Use the **Bug Report** issue template for defects, including your Windows version, hardware details (CPU/GPU/monitor/peripheral), and steps to reproduce.
- Use the **Feature Request** issue template for new peripheral providers, telemetry sources, or UX improvements.
- For security vulnerabilities, please follow [SECURITY.md](SECURITY.md) instead of opening a public issue.

## License

By contributing, you agree that your contributions will be licensed under the [MIT License](LICENSE).
