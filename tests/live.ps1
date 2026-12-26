# Runs the real PillHub.exe from a copy in the temp folder, with one real pill, and closes only what it started.
# Skips the pill when a copy of it is already running. Build first with build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$s = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubLive-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
$script:bad = 0
function Check($what, $ok) { if ($ok) { "ok    $what" } else { $script:bad++; "FAIL  $what" } }
function Mine($name) { @(Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$s\*" }) }
function Wait($what, $seconds, [scriptblock]$test) {
    for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $test) { break }; Start-Sleep -Milliseconds 200 }
    Check $what ([bool](& $test))
}
function MB($p) { [math]::Round((Get-Process -Id $p.Id).PrivateMemorySize64 / 1MB, 1) }
# the pills somebody uses on this PC: the oldest process of each program, because a pill may open a panel as a second one
function Others { @(Get-Process NetSpeedPill, PhoneSend, Interlude, PulsePill -ErrorAction SilentlyContinue | Where-Object { $_.Path -notlike "$s\*" } | Group-Object Path | ForEach-Object { ($_.Group | Sort-Object StartTime)[0].Id }) }
$others = Others
$pill = -not (Get-Process PulsePill -ErrorAction SilentlyContinue)
try {
    Copy-Item "$root\dist\PillHub\*" $s -Recurse
    if ($pill) { '{"enabled":["pulse"]}' | Out-File "$s\hub.json" -Encoding ascii }
    $exe = "$s\PillHub.exe"; $a = '--catalog http://localhost:1/none'
    Start-Process $exe "--background $a"
    Wait 'the hub runs in the background' 8 { (Mine PillHub).Count -eq 1 }
    if ($pill) { Wait 'it starts the pill that is on' 8 { (Mine PulsePill).Count -eq 1 } }
    Start-Sleep 2
    $first = Mine PillHub
    Check 'it is still running after a moment' ($first.Count -eq 1)
    "      in the background: $(MB $first[0]) MB"
    $pulse = (Mine PulsePill).Id
    Start-Process $exe $a
    Wait 'starting it again opens the window of the first' 10 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -eq $first[0].Id -and $m[0].MainWindowTitle -eq 'Pill Hub' }
    Start-Sleep 1
    "      with the window: $(MB $first[0]) MB"
    [void](Mine PillHub)[0].CloseMainWindow()
    Wait 'closing the window leaves a fresh hub in the background' 10 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -ne $first[0].Id }
    Start-Sleep 2
    Check 'the pill was not interrupted' ((Mine PulsePill).Id -eq $pulse)
    if ($pill) {
        Stop-Process -Id $pulse -Force
        Wait 'a pill that breaks down is started again' 12 { $m = Mine PulsePill; $m.Count -eq 1 -and $m[0].Id -ne $pulse }
    }
    Check 'other running pills were left alone' (-not (Compare-Object @($others) @(Others)))
    if (Test-Path "$s\log.txt") { '      log:'; Get-Content "$s\log.txt" -TotalCount 15 }
}
finally {
    Mine PillHub | Stop-Process -Force
    Mine PulsePill | Stop-Process -Force
    Start-Sleep 1
    Remove-Item $s -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad FAILED"; exit 1 } else { 'Live run passed' }
