# Draws how the pills look on the taskbar, for the hub's window. Run it again when a pill gets a new look.
#   make-previews.ps1 -Dock <folder>   draws their look on the dock of Rusty Files instead, into that folder
param([string]$Dock, [string]$Widgets)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (-not $Widgets) { $Widgets = "$root\src\pills" }
$work = New-Item -ItemType Directory (Join-Path $env:TEMP ('Previews-' + [guid]::NewGuid().ToString('N')))
foreach ($tool in Get-ChildItem "$PSScriptRoot\previews" -Filter *.cs) {
    $id = $tool.BaseName; $source = "$Widgets\$id"
    $how = Get-Content "$source\build.json" -Raw | ConvertFrom-Json
    $o = @('/nologo', '/target:exe', '/codepage:65001', "/out:$work\$id.exe")
    $o += if ($id -eq 'phonesend') { '/main:PhoneSend.PreviewTool' } else { '/main:PreviewTool' }
    $refs = if ($how.references) { $how.references } else { 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'Accessibility.dll' }
    foreach ($r in $refs) { $o += "/r:$fw\$($r.Replace('/', '\'))" }
    foreach ($r in $how.winmd) { $o += "/r:$env:WINDIR\System32\WinMetadata\$r" }
    foreach ($c in Get-ChildItem $source -Filter *.cs -Recurse) { $o += $c.FullName }
    if ($how.bar) { foreach ($c in Get-ChildItem "$root\src\shared\taskbar", "$root\src\shared\common" -Filter *.cs) { $o += $c.FullName } }
    foreach ($name in $how.shared) { $o += "$root\src\shared\$($name.Replace('/', '\'))" }
    & "$fw\csc.exe" $o $tool.FullName
    if ($LASTEXITCODE -ne 0) { throw "$id did not build" }
    if ($Dock) { & "$work\$id.exe" (Resolve-Path $Dock).Path dock } else { & "$work\$id.exe" $source }
    if ($LASTEXITCODE -ne 0) { throw "$id did not draw" }
}
Remove-Item $work -Recurse -Force
