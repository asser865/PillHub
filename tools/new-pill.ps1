# Starts a new pill:  .\tools\new-pill.ps1 "Coffee timer"
# It makes src\pills\coffee-timer with a small working pill to change into yours.
param([Parameter(Mandatory)][string]$Name)
$ErrorActionPreference = 'Stop'
if ($Name -match '["\\<>&]') { throw 'Please leave out quotes, slashes and < > & in the name.' }
$id = ($Name.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
if ($id.Length -lt 2 -or $id.Length -gt 41) { throw 'The name needs 2 to 41 English letters or digits, because the folder is named after it. You can change the shown name in widget.json afterwards.' }
$src = Join-Path (Split-Path $PSScriptRoot) 'src'
$folder = Join-Path $src "pills\$id"
if (Test-Path $folder) { throw "There is already a pill in $folder" }
$exe = (($id -split '-') | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1) }) -join ''
$utf8 = New-Object Text.UTF8Encoding $false
New-Item -ItemType Directory $folder | Out-Null
foreach ($pair in @('Pill.cs.txt', "$exe.cs"), @('widget.json', 'widget.json')) {
    $text = [IO.File]::ReadAllText("$src\pill-kit\template\$($pair[0])").Replace('__NAME__', $Name).Replace('__ID__', $id).Replace('__EXE__', $exe)
    [IO.File]::WriteAllText("$folder\$($pair[1])", $text, $utf8)
}
Copy-Item "$src\pill-kit\template\app.manifest", "$src\pill-kit\template\changes.json" $folder
[IO.File]::WriteAllText("$folder\build.json", "{ `"kit`": true }`n", $utf8)

# a first icon: the letter it starts with. Replace icon.png with your own, 96 by 96.
Add-Type -AssemblyName System.Drawing
$b = New-Object Drawing.Bitmap 96, 96; $g = [Drawing.Graphics]::FromImage($b)
$g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAlias'
$g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(58, 58, 66))), 2, 2, 92, 92)
$f = New-Object Drawing.StringFormat; $f.Alignment = 'Center'; $f.LineAlignment = 'Center'
$g.DrawString($Name.Substring(0, 1).ToUpper(), (New-Object Drawing.Font 'Segoe UI Semibold', 50, ([Drawing.GraphicsUnit]::Pixel)), [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 0, 96, 94), $f)
$b.Save("$folder\icon.png"); $g.Dispose(); $b.Dispose()

Write-Host "Made $folder"
Write-Host "  See it:      .\tools\try-pill.ps1 $id"
Write-Host "  Change it:   $exe.cs (what it draws) and widget.json (name, description, settings)"
Write-Host "  Share it:    .\publish.ps1"
