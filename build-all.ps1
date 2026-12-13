$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'PowerModeSwitcher\build.ps1')
if ($LASTEXITCODE -ne 0) {
    throw "PowerModeSwitcher 编译失败，退出码: $LASTEXITCODE"
}

& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'MiniScreen\build.ps1')
if ($LASTEXITCODE -ne 0) {
    throw "MiniScreen 编译失败，退出码: $LASTEXITCODE"
}

& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'BatteryHub\build.ps1')
if ($LASTEXITCODE -ne 0) {
    throw "BatteryHub 编译失败，退出码: $LASTEXITCODE"
}

& powershell -ExecutionPolicy Bypass -File (Join-Path $root 'ControlCenter\build.ps1')
if ($LASTEXITCODE -ne 0) {
    throw "ControlCenter 编译失败，退出码: $LASTEXITCODE"
}

Write-Host "全部项目编译成功。"
