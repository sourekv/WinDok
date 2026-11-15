# Generates src/WinDok/Assets/app.ico (multi-size, PNG-compressed entries).
# Run with PowerShell 7 on Windows:  pwsh tools/make-icon.ps1
Add-Type -AssemblyName System.Drawing

$assets = Join-Path $PSScriptRoot '..\src\WinDok\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$out = Join-Path (Resolve-Path $assets).Path 'app.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Background: dark rounded square (same family as TasmoPanel)
    $m = [Math]::Max(1, $s * 0.06)
    $body = New-RoundedRect $m $m ($s - 2 * $m) ($s - 2 * $m) ($s * 0.2)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(56, 59, 66)), ([System.Drawing.Color]::FromArgb(26, 27, 30))
    $g.FillPath($grad, $body)

    # Amber radio: antenna, cabinet outline, speaker ring and two dial lines
    $amber = [System.Drawing.Color]::FromArgb(242, 169, 59)
    $w = [Math]::Max(1.3, $s * 0.07)
    $pen = New-Object System.Drawing.Pen $amber, $w
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $bx = $s * 0.20; $by = $s * 0.40; $bw = $s * 0.60; $bh = $s * 0.40
    $g.DrawLine($pen, $bx + $bw * 0.22, $by, $s * 0.66, $s * 0.20)
    $cab = New-RoundedRect $bx $by $bw $bh ($s * 0.07)
    $g.DrawPath($pen, $cab)
    $r = $bh * 0.27
    $cx = $bx + $bw * 0.33; $cy = $by + $bh / 2
    $g.DrawEllipse($pen, $cx - $r, $cy - $r, 2 * $r, 2 * $r)
    if ($s -ge 24) {
        $x1 = $bx + $bw * 0.62; $x2 = $bx + $bw * 0.82
        $g.DrawLine($pen, $x1, $by + $bh * 0.38, $x2, $by + $bh * 0.38)
        $g.DrawLine($pen, $x1, $by + $bh * 0.62, $x2, $by + $bh * 0.62)
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$images = foreach ($s in $sizes) { , (New-IconPng $s) }

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $images[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
Write-Host "Wrote $out"
