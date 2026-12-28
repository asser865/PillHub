# Builds one pill and runs it on its own, to see a change:  .\tools\try-pill.ps1 coffee-timer
# Run it again after each change; the copy from before is closed first.
param([Parameter(Mandatory)][string]$Id)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not (Test-Path "$root\src\pills\$Id\widget.json")) { throw "There is no src\pills\$Id. The pills are: $((Get-ChildItem "$root\src\pills" -Directory).Name -join ', ')" }
$folder = Join-Path $root "try\$Id"
Get-Process | Where-Object { $_.Path -like "$folder\*" } | ForEach-Object { $_.Kill(); $_.WaitForExit(5000) | Out-Null }
& "$root\build.ps1" -Only $Id
$package = (Get-ChildItem "$root\dist\packages\$Id-*.pill" | Where-Object { $_.Name -match "^$([regex]::Escape($Id))-\d" } | Select-Object -First 1).FullName
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force $folder | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try { foreach ($e in $zip.Entries) { [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $folder $e.FullName), $true) } } finally { $zip.Dispose() }
$info = Get-Content "$folder\widget.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$start = @{ FilePath = "$folder\$($info.exe)"; WorkingDirectory = $folder; PassThru = $true }
if ($info.args) { $start.ArgumentList = $info.args }
$p = Start-Process @start
Start-Sleep -Milliseconds 1500
if (Test-Path "$folder\error.txt") { Get-Content "$folder\error.txt" }
if ($p.HasExited) { "$($info.name) closed at once. If the hub is running it, switch it off there first." } else { "$($info.name) is running. Right-click it to close it." }
