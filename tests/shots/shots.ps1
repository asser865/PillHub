# Saves pictures of the hub's window into a folder, without showing it.   .\shots.ps1 <folder>
# With design\screens as the folder it renews the pictures that the documents show.
param([Parameter(Mandatory)][string]$To)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubShots-' + [guid]::NewGuid().ToString('N')))).FullName
New-Item -ItemType Directory -Force $To | Out-Null
try {
    Copy-Item "$root\dist\PillHub\widgets" "$work\widgets" -Recurse
    $o = @('/nologo', '/target:exe', '/codepage:65001', "/out:$work\Shots.exe", '/main:Shots', "/win32manifest:$root\hub\app.manifest", "/resource:$root\hub\hub.ico,hub.ico", "/resource:$root\hub\Theme.xaml,Theme.xaml")
    foreach ($r in 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.Xaml.dll', 'Microsoft.CSharp.dll', 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll') { $o += "/r:$fw\$r" }
    foreach ($c in Get-ChildItem "$root\hub" -Filter *.cs) { if ($c.Name -ne 'Program.cs') { $o += $c.FullName } }
    Set-Content "$work\version.cs" "[assembly: System.Reflection.AssemblyVersion(`"$((Get-Content "$root\hub\version.json" -Raw | ConvertFrom-Json).version).0`")]"
    $o += "$work\version.cs"
    & "$fw\csc.exe" @o "$PSScriptRoot\Shots.cs"
    if ($LASTEXITCODE -ne 0) { throw 'It did not build.' }
    & "$work\Shots.exe" $work (Resolve-Path $To).Path
} finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
