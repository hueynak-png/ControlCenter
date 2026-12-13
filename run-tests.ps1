$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework 4.0 csc.exe"
}

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
if (-not (Test-Path $wpfDir)) {
    $wpfDir = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF"
}

$outDir = Join-Path $env:TEMP ("ControlCenter-tests-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outExe = Join-Path $outDir "ControlCenter.Tests.exe"

try {
    $sources = @(
        (Join-Path $repoRoot "tests\ControlCenter.Tests.cs"),
        (Join-Path $repoRoot "Shared\LittleToolsIpc.cs"),
        (Join-Path $repoRoot "Shared\DdcCiBus.cs"),
        (Join-Path $repoRoot "Shared\PlatformUtil.cs"),
        (Join-Path $repoRoot "Shared\UiLocalizer.cs"),
        (Join-Path $repoRoot "ControlCenter\src\Models.cs"),
        (Join-Path $repoRoot "BatteryHub\src\Models.cs"),
        (Join-Path $repoRoot "PowerModeSwitcher\src\Models.cs"),
        (Join-Path $repoRoot "PowerModeSwitcher\src\PowerManager.cs"),
        (Join-Path $repoRoot "PowerModeSwitcher\src\MonitorControl.cs"),
        (Join-Path $repoRoot "MiniScreen\src\Models.cs"),
        (Join-Path $repoRoot "MiniScreen\src\FpsSessionTracker.cs"),
        (Join-Path $repoRoot "MiniScreen\src\AmdAdlGpuSensor.cs"),
        (Join-Path $repoRoot "MiniScreen\src\GenericHardwareSensor.cs")
    )

    $args = @(
        "/nologo",
        "/target:exe",
        "/platform:x64",
        "/optimize+",
        "/out:$outExe",
        "/reference:System.dll",
        "/reference:System.Core.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Management.dll",
        "/reference:System.Runtime.Serialization.dll",
        "/reference:System.Xml.dll",
        "/reference:$wpfDir\WindowsBase.dll",
        "/reference:$wpfDir\PresentationCore.dll"
    ) + $sources

    Write-Host "Compiling unit tests..." -ForegroundColor Cyan
    & $csc @args
    if ($LASTEXITCODE -ne 0) {
        throw "Unit test compilation failed with exit code $LASTEXITCODE"
    }

    Write-Host "Running unit tests..." -ForegroundColor Cyan
    & $outExe $repoRoot
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE"
    }
}
finally {
    if (Test-Path $outDir) {
        Remove-Item -Recurse -Force $outDir -ErrorAction SilentlyContinue
    }
}
