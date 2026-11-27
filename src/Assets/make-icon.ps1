# Generates Assets\app.ico (16-256 px, PNG frames) and Assets\app-256.png
# ASCII only on purpose (Windows PowerShell 5.1 reads scripts as ANSI).
param([string]$outDir = $PSScriptRoot)
Add-Type -AssemblyName System.Drawing

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Render([int]$S) {
    $bmp = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Background: rounded square, blue -> violet diagonal gradient
    $pad = [Math]::Max(0.5, $S * 0.03)
    $bg = RoundRect $pad $pad ($S - 2 * $pad) ($S - 2 * $pad) ($S * 0.23)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $S, $S), ([System.Drawing.Color]::FromArgb(255, 56, 140, 255)), ([System.Drawing.Color]::FromArgb(255, 132, 76, 255))
    $g.FillPath($grad, $bg)

    # Soft top highlight
    if ($S -ge 32) {
        $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, ($S * 0.6)), ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
        $g.SetClip($bg)
        $g.FillRectangle($hl, 0, 0, $S, ($S * 0.6 - 1))
        $g.ResetClip()
    }

    $white = [System.Drawing.Color]::White
    $stroke = [Math]::Max(1.4, $S * 0.065)
    $pen = New-Object System.Drawing.Pen $white, $stroke
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'

    # Monitor body
    $mx = $S * 0.20; $my = $S * 0.23; $mw = $S * 0.60; $mh = $S * 0.41
    $screen = RoundRect $mx $my $mw $mh ($S * 0.07)
    $g.DrawPath($pen, $screen)

    # Stand
    $cx = $S * 0.5
    $g.DrawLine($pen, $cx, ($my + $mh), $cx, ($S * 0.75))
    $g.DrawLine($pen, ($S * 0.36), ($S * 0.77), ($S * 0.64), ($S * 0.77))

    # Brightness symbol inside the screen: half-filled circle (+ rays on large sizes)
    $cy = $my + $mh / 2
    $r = $S * 0.095
    $brush = New-Object System.Drawing.SolidBrush $white
    if ($S -lt 24) {
        $g.FillEllipse($brush, ($cx - $r), ($cy - $r), (2 * $r), (2 * $r))
    } else {
        $thin = New-Object System.Drawing.Pen $white, ([Math]::Max(1.2, $S * 0.035))
        $thin.StartCap = 'Round'; $thin.EndCap = 'Round'
        $g.DrawEllipse($thin, ($cx - $r), ($cy - $r), (2 * $r), (2 * $r))
        $g.FillPie($brush, ($cx - $r), ($cy - $r), (2 * $r), (2 * $r), 90, 180)
        if ($S -ge 48) {
            for ($i = 0; $i -lt 8; $i++) {
                $a = $i * [Math]::PI / 4
                $r1 = $r * 1.45; $r2 = $r * 1.85
                $g.DrawLine($thin, ($cx + [Math]::Cos($a) * $r1), ($cy + [Math]::Sin($a) * $r1), ($cx + [Math]::Cos($a) * $r2), ($cy + [Math]::Sin($a) * $r2))
            }
        }
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $b = Render $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $b.Save((Join-Path $outDir 'app-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    $pngs += , $ms.ToArray()
}

# ICO container with PNG frames
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $outDir 'app.ico'), $out.ToArray())
"app.ico: $($out.Length) bytes, $($sizes.Count) sizes"
