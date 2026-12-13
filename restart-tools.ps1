param(
    [switch]$Build,
    [switch]$Standalone,
    [string[]]$Tools = @('ControlCenter', 'PowerModeSwitcher', 'MiniScreen', 'BatteryHub')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$catalog = @{
    'ControlCenter'     = @{ Dir = 'ControlCenter';     Exe = 'ControlCenter.exe';     Proc = 'ControlCenter';     Build = 'build.ps1'; IsHub = $true  }
    'PowerModeSwitcher' = @{ Dir = 'PowerModeSwitcher'; Exe = 'PowerModeSwitcher.exe'; Proc = 'PowerModeSwitcher'; Build = 'build.ps1'; IsHub = $false }
    'MiniScreen'        = @{ Dir = 'MiniScreen';        Exe = 'MiniScreen.exe';        Proc = 'MiniScreen';        Build = 'build.ps1'; IsHub = $false }
    'BatteryHub'        = @{ Dir = 'BatteryHub';        Exe = 'BatteryHub.exe';        Proc = 'BatteryHub';        Build = 'build.ps1'; IsHub = $false }
}

$selected = New-Object System.Collections.Generic.List[string]
foreach ($item in $Tools) {
    foreach ($part in ($item -split ',')) {
        $name = $part.Trim()
        if ([string]::IsNullOrEmpty($name)) { continue }
        $matched = $null
        foreach ($key in $catalog.Keys) {
            if ($key.Equals($name, [System.StringComparison]::OrdinalIgnoreCase)) {
                $matched = $key
                break
            }
        }
        if ($null -eq $matched) {
            throw "未知工具名称: $name（可选: ControlCenter, PowerModeSwitcher, MiniScreen, BatteryHub）"
        }
        if (-not $selected.Contains($matched)) {
            $selected.Add($matched)
        }
    }
}

if ($selected.Count -eq 0) {
    throw "未指定任何需要重启的工具。"
}

# Stop ControlCenter first so it does not relaunch workers while stopping them
$stopOrder = New-Object System.Collections.Generic.List[string]
if ($selected.Contains('ControlCenter')) { $stopOrder.Add('ControlCenter') }
foreach ($k in $selected) {
    if ($k -ne 'ControlCenter') { $stopOrder.Add($k) }
}

Write-Host "[1/3] 正在停止已运行实例: $($stopOrder -join ', ')"
foreach ($key in $stopOrder) {
    $procName = $catalog[$key].Proc
    $procs = @(Get-Process -Name $procName -ErrorAction SilentlyContinue)
    foreach ($p in $procs) {
        try {
            if ($p.MainWindowHandle -ne [IntPtr]::Zero) {
                $null = $p.CloseMainWindow()
            }
        }
        catch { }
    }
    if ($procs.Count -gt 0) {
        Start-Sleep -Milliseconds 300
        foreach ($p in @(Get-Process -Name $procName -ErrorAction SilentlyContinue)) {
            try {
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            }
            catch { }
        }
        $deadline = (Get-Date).AddSeconds(3)
        while ((Get-Date) -lt $deadline) {
            if (@(Get-Process -Name $procName -ErrorAction SilentlyContinue).Count -eq 0) {
                break
            }
            Start-Sleep -Milliseconds 150
        }
    }
}

if ($Build) {
    Write-Host "[2/3] 正在重新编译所选工具..."
    foreach ($key in $selected) {
        $info = $catalog[$key]
        $buildScript = Join-Path (Join-Path $root $info.Dir) $info.Build
        if (-not (Test-Path $buildScript)) {
            throw "未找到编译脚本: $buildScript"
        }
        Write-Host "  -> 编译 $key ..."
        & powershell -NoProfile -ExecutionPolicy Bypass -File $buildScript
        if ($LASTEXITCODE -ne 0) {
            throw "$key 编译失败，退出码: $LASTEXITCODE"
        }
    }
}
else {
    Write-Host "[2/3] 跳过编译（如需编译后重启，请追加 -Build 参数）"
}

$useHeadlessWorkers = (-not $Standalone) -and (
    $selected.Contains('ControlCenter') -or
    (@(Get-Process -Name 'ControlCenter' -ErrorAction SilentlyContinue).Count -gt 0)
)

# Launch workers first (headless if ControlCenter is active/selected), then ControlCenter
$startOrder = New-Object System.Collections.Generic.List[string]
foreach ($k in $selected) {
    if ($k -ne 'ControlCenter') { $startOrder.Add($k) }
}
if ($selected.Contains('ControlCenter')) { $startOrder.Add('ControlCenter') }

if ($useHeadlessWorkers) {
    Write-Host "[3/3] 正在统一托管模式静默启动（后台子工具无托盘，仅显示 ControlCenter 图标）..."
}
else {
    Write-Host "[3/3] 正在后台静默启动 (--tray)..."
}

foreach ($key in $startOrder) {
    $info = $catalog[$key]
    $dirPath = Join-Path $root $info.Dir
    $exePath = Join-Path $dirPath $info.Exe
    if (-not (Test-Path $exePath)) {
        Write-Warning "未找到可执行文件，已跳过: $exePath"
        continue
    }
    $launchArgs = if ((-not $info.IsHub) -and $useHeadlessWorkers) { '--tray --headless' } else { '--tray' }
    Start-Process -FilePath $exePath -ArgumentList $launchArgs -WorkingDirectory $dirPath | Out-Null
}

Start-Sleep -Milliseconds 1400

Write-Host ""
Write-Host "当前运行状态:"
$rows = foreach ($key in $selected) {
    $procName = $catalog[$key].Proc
    $running = @(Get-Process -Name $procName -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        foreach ($p in $running) {
            [PSCustomObject]@{
                Name   = $key
                Id     = $p.Id
                Mode   = if ((-not $catalog[$key].IsHub) -and $useHeadlessWorkers) { 'Headless' } else { 'Tray' }
                Status = 'Running'
            }
        }
    }
    else {
        [PSCustomObject]@{
            Name   = $key
            Id     = '-'
            Mode   = '-'
            Status = 'NotRunning'
        }
    }
}
$rows | Format-Table -AutoSize
