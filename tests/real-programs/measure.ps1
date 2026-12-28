# Measures how light the hub is: memory, processor and graphics, in the background and with its window open.
#   measure.ps1 [folder with PillHub.exe]   without one: dist\PillHub
# Runs a copy in the temp folder without pills. Pills are measured by tests\taskbar\test.ps1.
param([string]$App, [int]$Seconds = 12)
$ErrorActionPreference = 'Stop'
if (-not $App) { $App = "$(Split-Path (Split-Path $PSScriptRoot))\dist\PillHub" }
$s = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubLight-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
function Mine { @(Get-Process PillHub -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$s\*" })[0] }
function Look($what) {
    $p = Mine; if (-not $p) { "$what : it is not running"; return }
    $before = $p.TotalProcessorTime.TotalMilliseconds
    $gpu = 0; $samples = 0
    $end = (Get-Date).AddSeconds($Seconds); $t = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Date) -lt $end) {
        $c = Get-Counter "\GPU Engine(pid_$($p.Id)_*)\Utilization Percentage" -ErrorAction SilentlyContinue
        if ($c) { $gpu += ($c.CounterSamples | Measure-Object CookedValue -Sum).Sum }
        $samples++; Start-Sleep -Milliseconds 500
    }
    $p.Refresh()
    $cpu = ($p.TotalProcessorTime.TotalMilliseconds - $before) / $t.ElapsedMilliseconds * 100
    '{0,-18} {1,5:0.0} MB   processor {2:0.00}% of one core   graphics {3:0.00}%   {4} threads' -f $what, ($p.PrivateMemorySize64 / 1MB), $cpu, ($gpu / [math]::Max(1, $samples)), $p.Threads.Count
}
try {
    Copy-Item "$App\*" $s -Recurse
    $a = '--catalog http://localhost:1/none'
    Start-Process "$s\PillHub.exe" "--background $a"; Start-Sleep 5
    Look 'in the background'
    Start-Process "$s\PillHub.exe" $a; Start-Sleep 4
    Look 'with the window'
    $id = (Mine).Id; [void](Mine).CloseMainWindow(); Start-Sleep 6
    Look 'window closed'
} finally {
    Get-Process PillHub -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$s\*" } | Stop-Process -Force
    Start-Sleep 1; Remove-Item $s -Recurse -Force -ErrorAction SilentlyContinue
}
