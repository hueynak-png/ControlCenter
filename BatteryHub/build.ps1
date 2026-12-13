$ErrorActionPreference = 'Stop'

$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fxDir 'csc.exe'
$wpfDir = Join-Path $fxDir 'WPF'
if (-not (Test-Path $csc)) {
    throw "未找到 .NET 编译器: $csc"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outExe = Join-Path $root 'BatteryHub.exe'
$iconPath = Join-Path $root 'src\app.ico'

# Generate Apple-style green squircle battery app icon
Add-Type -AssemblyName System.Drawing
function New-AppIconFile([string]$Path) {
    $sizes = @(16, 32, 48, 64)
    $pngBlobs = New-Object System.Collections.Generic.List[byte[]]

    foreach ($sz in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = [float]($sz * 0.06)
        $rad = [float]($sz * 0.28)
        $rect = New-Object System.Drawing.RectangleF($pad, $pad, ($sz - $pad * 2), ($sz - $pad * 2))
        $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $rad * 2
        $gp.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
        $gp.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
        $gp.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
        $gp.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
        $gp.CloseFigure()

        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(48, 209, 88),
            [System.Drawing.Color]::FromArgb(16, 172, 132),
            55.0)
        $g.FillPath($bgBrush, $gp)

        $penW = [float]([Math]::Max(1.4, $sz * 0.07))
        $whitePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
        $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)

        $bx = [float]($sz * 0.20)
        $by = [float]($sz * 0.32)
        $bw = [float]($sz * 0.54)
        $bh = [float]($sz * 0.36)
        $br = [float]([Math]::Max(1.5, $sz * 0.08))
        $bd = $br * 2

        $bPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $bPath.AddArc($bx, $by, $bd, $bd, 180, 90)
        $bPath.AddArc($bx + $bw - $bd, $by, $bd, $bd, 270, 90)
        $bPath.AddArc($bx + $bw - $bd, $by + $bh - $bd, $bd, $bd, 0, 90)
        $bPath.AddArc($bx, $by + $bh - $bd, $bd, $bd, 90, 90)
        $bPath.CloseFigure()
        $g.DrawPath($whitePen, $bPath)

        # Positive terminal cap
        $g.FillRectangle($whiteBrush, [float]($bx + $bw + $sz * 0.03), [float]($sz * 0.42), [float]([Math]::Max(1.5, $sz * 0.06)), [float]($sz * 0.16))

        # Inner charge fill
        $inset = [float]([Math]::Max(2.0, $sz * 0.08))
        $fillW = [float](($bw - $inset * 2) * 0.78)
        $fillH = [float]($bh - $inset * 2)
        if ($fillW -gt 1 -and $fillH -gt 1) {
            $g.FillRectangle($whiteBrush, [float]($bx + $inset), [float]($by + $inset), $fillW, $fillH)
        }

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBlobs.Add($ms.ToArray())

        $ms.Dispose()
        $bPath.Dispose()
        $whiteBrush.Dispose()
        $whitePen.Dispose()
        $bgBrush.Dispose()
        $gp.Dispose()
        $g.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        $bw.Write([UInt16]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]$sizes.Count)

        $offset = 6 + 16 * $sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $sz = $sizes[$i]
            $blob = $pngBlobs[$i]
            $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
            $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
            $bw.Write([byte]0)
            $bw.Write([byte]0)
            $bw.Write([UInt16]1)
            $bw.Write([UInt16]32)
            $bw.Write([UInt32]$blob.Length)
            $bw.Write([UInt32]$offset)
            $offset += $blob.Length
        }
        for ($i = 0; $i -lt $pngBlobs.Count; $i++) {
            $bw.Write($pngBlobs[$i])
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

New-AppIconFile -Path $iconPath

$sharedSources = Get-ChildItem -Path (Join-Path $root '..\Shared') -Filter '*.cs' | ForEach-Object { $_.FullName }
$localSources = Get-ChildItem -Path (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }
$sources = @($sharedSources) + @($localSources)

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:x64',
    "/win32icon:$iconPath",
    "/out:$outExe",
    '/reference:System.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Runtime.Serialization.dll',
    "/reference:$(Join-Path $fxDir 'System.Xaml.dll')",
    "/reference:$(Join-Path $wpfDir 'WindowsBase.dll')",
    "/reference:$(Join-Path $wpfDir 'PresentationCore.dll')",
    "/reference:$(Join-Path $wpfDir 'PresentationFramework.dll')"
) + $sources

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}

Write-Host "编译成功: $outExe"
