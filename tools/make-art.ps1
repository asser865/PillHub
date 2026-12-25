# Draws the icons. Only needed again when they should change.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot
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
    Capsule $g $light 4 14 88 30
    Capsule $g $blue 4 52 88 30
    $g.FillEllipse($dark, 9, 19, 20, 20)
    $g.FillEllipse($light, 67, 57, 20, 20)
    return $b
}
function Draw-Speed($size) {
    $b, $g = New-Canvas $size
    $g.FillEllipse((New-Object Drawing.SolidBrush (C '#1F5FA8')), 2, 2, 92, 92)
    foreach ($a in @(36, 70, 28, '#BBD9F8'), @(60, 26, 68, '#FFFFFF')) {
        $pen = New-Object Drawing.Pen (C $a[3]), 8; $pen.StartCap = $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
        $d = if ($a[1] -gt $a[2]) { 13 } else { -13 }
        $g.DrawLine($pen, $a[0], $a[1], $a[0], $a[2])
        $g.DrawLines($pen, [Drawing.PointF[]]@((New-Object Drawing.PointF ($a[0] - 12), ($a[2] + $d)), (New-Object Drawing.PointF $a[0], $a[2]), (New-Object Drawing.PointF ($a[0] + 12), ($a[2] + $d))))
    }
    return $b
}
function Draw-Prayer($size) {
    $b, $g = New-Canvas $size
    $g.FillEllipse((New-Object Drawing.SolidBrush (C '#1D4B52')), 2, 2, 92, 92)
    $moon = New-Object Drawing.Drawing2D.GraphicsPath; $moon.AddEllipse(22, 20, 56, 56)
    $cut = New-Object Drawing.Drawing2D.GraphicsPath; $cut.AddEllipse(38, 14, 50, 50)
    $g.SetClip($cut, 'Exclude'); $g.FillPath((New-Object Drawing.SolidBrush (C '#FFD98A')), $moon)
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
function Save-FromIco($ico, $png) {
    $d = [IO.File]::ReadAllBytes($ico); $n = [BitConverter]::ToInt32($d, 14); $at = [BitConverter]::ToInt32($d, 18)
    $image = if ($d[$at] -eq 0x89) { [Drawing.Image]::FromStream((New-Object IO.MemoryStream $d, $at, $n)) } else { (New-Object Drawing.Icon $ico, 256, 256).ToBitmap() }
    $b, $g = New-Canvas 96; $g.ResetTransform(); $g.InterpolationMode = 'HighQualityBicubic'
    $g.DrawImage($image, 0, 0, 96, 96); $b.Save($png)
}
Save-Ico "$root\hub\hub.ico" ${function:Draw-Hub} @(16, 20, 24, 32, 48, 256)
(Draw-Speed 96).Save("$root\widgets\netspeed\icon.png")
(Draw-Prayer 96).Save("$root\widgets\netspeed\icon-prayer.png")
Save-FromIco "$root\widgets\pulse\pulse.ico" "$root\widgets\pulse\icon.png"
Save-FromIco "$root\widgets\interlude\interlude.ico" "$root\widgets\interlude\icon.png"
