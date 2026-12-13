$ErrorActionPreference = 'Stop'

$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fxDir 'csc.exe'
$wpfDir = Join-Path $fxDir 'WPF'
if (-not (Test-Path $csc)) {
    throw "未找到 .NET 编译器: $csc"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outExe = Join-Path $root 'ControlCenter.exe'
$iconPath = Join-Path $root 'src\app.ico'

# Generate macOS Control Center squircle app icon (twin toggle pills)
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
            [System.Drawing.Color]::FromArgb(46, 52, 68),
            [System.Drawing.Color]::FromArgb(18, 22, 32),
            55.0)
        $g.FillPath($bgBrush, $gp)

        $pillX = [float]($sz * 0.20)
        $pillW = [float]($sz * 0.60)
        $pillH = [float]($sz * 0.22)
        $pillR = [float]($pillH / 2.0)
        $pillD = $pillH

        # Top pill (white filled, dark knob right)
        $y1 = [float]($sz * 0.25)
        $p1 = New-Object System.Drawing.Drawing2D.GraphicsPath
        $p1.AddArc($pillX, $y1, $pillD, $pillD, 90, 180)
        $p1.AddArc($pillX + $pillW - $pillD, $y1, $pillD, $pillD, 270, 180)
        $p1.CloseFigure()
        $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $g.FillPath($whiteBrush, $p1)

        $knobSize = [float]($pillH * 0.68)
        $knobInset = [float](($pillH - $knobSize) / 2.0)
        $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(10, 132, 255))
        $g.FillEllipse($accentBrush, [float]($pillX + $pillW - $knobSize - $knobInset), [float]($y1 + $knobInset), $knobSize, $knobSize)

        # Bottom pill (translucent outline, white knob left)
        $y2 = [float]($sz * 0.54)
        $p2 = New-Object System.Drawing.Drawing2D.GraphicsPath
        $p2.AddArc($pillX, $y2, $pillD, $pillD, 90, 180)
        $p2.AddArc($pillX + $pillW - $pillD, $y2, $pillD, $pillD, 270, 180)
        $p2.CloseFigure()
        $penW = [float]([Math]::Max(1.3, $sz * 0.055))
        $whitePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(225, 255, 255, 255), $penW)
        $g.DrawPath($whitePen, $p2)
        $g.FillEllipse($whiteBrush, [float]($pillX + $knobInset), [float]($y2 + $knobInset), $knobSize, $knobSize)

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBlobs.Add($ms.ToArray())

        $ms.Dispose()
        $whitePen.Dispose()
        $p2.Dispose()
        $accentBrush.Dispose()
        $whiteBrush.Dispose()
        $p1.Dispose()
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
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Management.dll',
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
