$ErrorActionPreference = "Stop"

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $projectDir "app.ico"

Add-Type -AssemblyName System.Drawing

function Draw-StageIcon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $size / 64.0

    function New-RoundPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
        $p = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $r * 2
        $p.AddArc($x, $y, $d, $d, 180, 90)
        $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
        $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
        $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
        $p.CloseFigure()
        return $p
    }

    # macOS squircle dark glass background
    $bgRect = [System.Drawing.RectangleF]::new([float](2 * $s), [float](2 * $s), [float](60 * $s), [float](60 * $s))
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $bgRect,
        [System.Drawing.Color]::FromArgb(255, 42, 118, 246),
        [System.Drawing.Color]::FromArgb(255, 22, 56, 148),
        45.0)
    $bgPath = New-RoundPath (2 * $s) (2 * $s) (60 * $s) (60 * $s) (14 * $s)
    $g.FillPath($bgBrush, $bgPath)

    # Left 3 stage cards
    $cardBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 255, 255, 255))
    foreach ($cy in @(14, 27, 40)) {
        $cp = New-RoundPath (10 * $s) ($cy * $s) (12 * $s) (10 * $s) (3 * $s)
        $g.FillPath($cardBrush, $cp)
        $cp.Dispose()
    }

    # Right main stage window
    $mainBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(250, 255, 255, 255))
    $mp = New-RoundPath (26 * $s) (15 * $s) (28 * $s) (34 * $s) (6 * $s)
    $g.FillPath($mainBrush, $mp)
    $mp.Dispose()

    $cardBrush.Dispose()
    $mainBrush.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()
    return $bmp
}

# Write multi-resolution PNG-encoded ICO (256, 64, 48, 32, 16)
$sizes = @(256, 64, 48, 32, 16)
$pngStreams = @()
foreach ($sz in $sizes) {
    $bmp = Draw-StageIcon $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngStreams += ,($sz, $ms.ToArray())
    $ms.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$pngStreams.Count)

$offset = 6 + (16 * $pngStreams.Count)
foreach ($entry in $pngStreams) {
    $sz = $entry[0]
    $bytes = $entry[1]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($entry in $pngStreams) {
    $bw.Write($entry[1])
}
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Host "Generated icon: $icoPath"
