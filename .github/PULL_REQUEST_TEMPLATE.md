## Summary

Describe what this pull request changes and why.

## Affected Components

- [ ] `ControlCenter`
- [ ] `PowerModeSwitcher`
- [ ] `MiniScreen`
- [ ] `BatteryHub`
- [ ] `Shared` / Build / Docs

## Verification

- [ ] Built cleanly with `.\build-all.ps1` (exit code 0) using inbox .NET Framework 4.0 `csc.exe`
- [ ] Verified no C# 6+ syntax or `unsafe` blocks were added to `Shared/`
- [ ] Verified no local config files (`*.json` excluding `*.example.json`), logs, binaries, or personal paths are included
- [ ] Tested gracefully when optional hardware (DDC/CI monitor, TURZX USB LCD, HID peripherals) is disconnected

## Related Issues

Closes #
