# Draws the icons. Only needed again when they should change.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path (Split-Path $PSScriptRoot)
function C($hex) { [Drawing.ColorTranslator]::FromHtml($hex) }
function New-Canvas($size) {
    $b = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.ScaleTransform($size / 96, $size / 96)
    return $b, $g
}
function Capsule($g, $brush, $x, $y, $w, $h) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $h, $h, 90, 180); $p.AddArc($x + $w - $h, $y, $h, $h, 270, 180); $p.CloseFigure()
    $g.FillPath($brush, $p)
}
function Draw-Hub($size) {
    $b, $g = New-Canvas $size
    $blue = New-Object Drawing.SolidBrush (C '#338CED'); $light = New-Object Drawing.SolidBrush (C '#EFEFEF'); $dark = New-Object Drawing.SolidBrush (C '#1C1C1E')
    if ($size -ge 32) { # with room for it, a dark tile, so that it can be seen on white too
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $p.AddArc(2, 2, 44, 44, 180, 90); $p.AddArc(50, 2, 44, 44, 270, 90); $p.AddArc(50, 50, 44, 44, 0, 90); $p.AddArc(2, 50, 44, 44, 90, 90); $p.CloseFigure()
        $g.FillPath((New-Object Drawing.SolidBrush (C '#2B2E35')), $p)
        $g.TranslateTransform(12, 12); $g.ScaleTransform(0.75, 0.75)
    }
    Capsule $g $light 4 14 88 30
    Capsule $g $blue 4 52 88 30
    $g.FillEllipse($dark, 9, 19, 20, 20)
    $g.FillEllipse($light, 67, 57, 20, 20)
    return $b
}
# The pills' icons in the hub are one family: a tile with a white sign.
function New-Tile($top, $bottom) {
    $b, $g = New-Canvas 96
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc(4, 4, 44, 44, 180, 90); $p.AddArc(48, 4, 44, 44, 270, 90); $p.AddArc(48, 48, 44, 44, 0, 90); $p.AddArc(4, 48, 44, 44, 90, 90); $p.CloseFigure()
    $g.FillPath((New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF 0, 96), (C $top), (C $bottom)), $p)
    return $b, $g
}
function New-RoundPen($color, $width) { $pen = New-Object Drawing.Pen (C $color), $width; $pen.StartCap = $pen.EndCap = $pen.LineJoin = 'Round'; return $pen }
function Points([double[]]$xy) { [Drawing.PointF[]]@(for ($i = 0; $i -lt $xy.Count; $i += 2) { New-Object Drawing.PointF $xy[$i], $xy[$i + 1] }) }
$white = New-Object Drawing.SolidBrush (C '#FFFFFF')
function Draw-Speed {
    $b, $g = New-Tile '#6374F2' '#3D4AC4'
    $pen = New-RoundPen '#FFFFFF' 7
    $g.DrawLine($pen, 36, 28, 36, 68); $g.DrawLines($pen, (Points 24, 40, 36, 28, 48, 40))
    $g.DrawLine($pen, 61, 28, 61, 68); $g.DrawLines($pen, (Points 49, 56, 61, 68, 73, 56))
    return $b
}
function Draw-Prayer {
    $b, $g = New-Tile '#2F7682' '#1A4650'
    $moon = New-Object Drawing.Drawing2D.GraphicsPath; $moon.AddEllipse(23, 22, 52, 52)
    $cut = New-Object Drawing.Drawing2D.GraphicsPath; $cut.AddEllipse(39, 15, 46, 46)
    $g.SetClip($cut, 'Exclude'); $g.FillPath($white, $moon)
    return $b
}
function Draw-Plane {
    $b, $g = New-Tile '#3DB6F0' '#1682C8'
    $g.FillPolygon($white, (Points 20, 47, 76, 24, 62, 74, 44, 61, 37, 72, 35, 54))
    $g.DrawLine((New-RoundPen '#1E8ED2' 3.5), 37, 55, 65, 34)
    return $b
}
function Draw-Pulse {
    $b, $g = New-Tile '#EF5D74' '#BD2F4C'
    $g.DrawLines((New-RoundPen '#FFFFFF' 7), (Points 18, 50, 32, 50, 41, 28, 54, 69, 63, 50, 78, 50))
    return $b
}
function Draw-Note {
    $b, $g = New-Tile '#3CBC74' '#1E8A4D'
    $g.FillEllipse($white, 24, 57, 19, 16); $g.FillEllipse($white, 53, 51, 19, 16)
    $g.FillPolygon($white, (Points 37, 32, 72, 24, 72, 59, 66, 59, 66, 37, 43, 42, 43, 65, 37, 65))
    return $b
}
function Save-Ico($file, $draw, $sizes) {
    $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
    $data = foreach ($s in $sizes) { $m = New-Object IO.MemoryStream; (& $draw $s).Save($m, [Drawing.Imaging.ImageFormat]::Png); , $m.ToArray() }
    $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count); $at = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $n = [byte]($sizes[$i] % 256); $w.Write($n); $w.Write($n); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$data[$i].Length); $w.Write([int]$at); $at += $data[$i].Length
    }
    foreach ($d in $data) { $w.Write([byte[]]$d) }
    [IO.File]::WriteAllBytes($file, $ms.ToArray())
}
Save-Ico "$root\src\hub\hub.ico" ${function:Draw-Hub} @(16, 20, 24, 32, 48, 256)
(Draw-Speed).Save("$root\src\pills\netspeed\icon.png")
(Draw-Prayer).Save("$root\src\pills\netspeed\icon-prayer.png")
(Draw-Plane).Save("$root\src\pills\phonesend\icon.png")
(Draw-Pulse).Save("$root\src\pills\pulse\icon.png")
(Draw-Note).Save("$root\src\pills\interlude\icon.png")
