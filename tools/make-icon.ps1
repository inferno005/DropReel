# Draws the DropReel icon (cream rounded square + dark download arrow) and writes a multi-size .ico.
param([string]$Out = (Join-Path $PSScriptRoot '..\src\app.ico'))
Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = $size / 256.0
    # dark rounded tile
    $r = 56 * $s; $pad = 8 * $s; $w = $size - 2 * $pad
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $r, $r, 180, 90); $path.AddArc($pad + $w - $r, $pad, $r, $r, 270, 90)
    $path.AddArc($pad + $w - $r, $pad + $w - $r, $r, $r, 0, 90); $path.AddArc($pad, $pad + $w - $r, $r, $r, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(23, 24, 28))), $path)
    # cream inner tile
    $ip = 44 * $s; $iw = $size - 2 * $ip; $ir = 40 * $s
    $p2 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p2.AddArc($ip, $ip, $ir, $ir, 180, 90); $p2.AddArc($ip + $iw - $ir, $ip, $ir, $ir, 270, 90)
    $p2.AddArc($ip + $iw - $ir, $ip + $iw - $ir, $ir, $ir, 0, 90); $p2.AddArc($ip, $ip + $iw - $ir, $ir, $ir, 90, 90)
    $p2.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(247, 238, 211))), $p2)
    # arrow
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(23, 24, 28)), ([Math]::Max(1.5, 17 * $s))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $cx = 128 * $s
    $g.DrawLine($pen, $cx, 84 * $s, $cx, 152 * $s)
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF (98 * $s), (124 * $s)),
        (New-Object System.Drawing.PointF $cx, (154 * $s)),
        (New-Object System.Drawing.PointF (158 * $s), (124 * $s))))
    $g.DrawLine($pen, 92 * $s, 176 * $s, 164 * $s, 176 * $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) { , (New-IconPng $sz) }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $pngs[$i].Length
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz }))); $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$len); $bw.Write([UInt32]$offset); $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
"Wrote $Out"
