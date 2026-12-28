# Tries the Pill Hub that was just built with your own pills and settings, on the real taskbar. The installed one stays
# as it is, and is only closed meanwhile.
#   try-hub.ps1          asks you to quit Pill Hub, then starts the new one from the folder "try\hub"
#   try-hub.ps1 -Back    asks you to quit the new one, then starts the installed one again
# With -Close it does not wait for you: it asks the running one itself to close its pills and end, as the installer does.
# Run again after a new build, it only exchanges the programs of the trial. After a restart of the PC the installed one is
# back by itself.   -Installed, -Try and -NoStart are for testing this script.
param([switch]$Back, [switch]$Close, [string]$Installed = "$env:LOCALAPPDATA\Programs\PillHub", [string]$Try, [switch]$NoStart)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Try) { $Try = "$root\try\hub" }
$usage = 'widgets\netspeed\usage.csv'
$then = "$Try\before\$usage" # in "before" is the data as it was when the trial began

function Same($a, $b) { (Test-Path $a) -and (Test-Path $b) -and (Get-FileHash $a).Hash -eq (Get-FileHash $b).Hash }

function Running($folder) { @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$folder\", 'OrdinalIgnoreCase') }) }

# The same sign that the installer gives, see QuitSign in src\hub\install\Installed.cs.
function Ask-Quit($folder) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($folder).TrimEnd('\').ToLowerInvariant())), 0, 6).Replace('-', '')
    $sign = $null
    if (-not [Threading.EventWaitHandle]::TryOpenExisting("Local\PillHub.QuitAll.$key", [ref]$sign)) { throw 'It does not listen, so nothing was changed. Close it at its icon.' }
    [void]$sign.Set(); $sign.Dispose()
}

# It is not closed by force: each pill saves when it closes.
function Wait-Closed($folder, $what) {
    if (-not (Running $folder)) { return }
    if ($Close) { Ask-Quit $folder; "Closing $what." }
    else { "Please right-click the icon of $what beside the clock and choose Quit. This goes on by itself then." }
    $end = (Get-Date).AddMinutes(5)
    while (Running $folder) {
        if ((Get-Date) -gt $end) { throw "$what is still running, so nothing was changed. Run this again when you like." }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Milliseconds 500
}

# Explorer starts it, so that it does not end together with this window.
function Start-Hub($folder) { if (-not $NoStart) { Start-Process explorer.exe "`"$folder\PillHub.exe`"" } }

if (-not (Test-Path "$Installed\PillHub.exe")) { throw "There is no Pill Hub in $Installed." }

if ($Back) {
    Wait-Closed $Try 'the new Pill Hub'
    # The data that was used meanwhile counts too, unless the installed one has counted on by itself.
    if ((Test-Path "$Try\$usage") -and (Same "$Installed\$usage" $then)) { Copy-Item "$Try\$usage" "$Installed\$usage" }
    Start-Hub $Installed
    'The installed Pill Hub is back.'
    return
}

$from = "$root\dist\PillHub"
if (-not (Test-Path "$from\PillHub.exe")) { throw 'Run build.ps1 -NoSetup first.' }
Wait-Closed $Try 'the new Pill Hub'
Wait-Closed $Installed 'Pill Hub'
if (Same "$Installed\$usage" $then) { # the trial goes on
    Copy-Item "$from\*" $Try -Recurse -Force
    Start-Hub $Try
    'The programs of the trial are exchanged, and it is starting again.'
    return
}
# Everything comes from the installed one, except what was only changed in an earlier trial. The time of a file says nothing:
# a pill writes its file again whenever it closes.
$last = "$Try-last"
if (Test-Path $last) { Remove-Item $last -Recurse -Force }
if (Test-Path $Try) { Move-Item $Try $last }
function Copy-Data($name) {
    $from = "$Installed\$name"
    if ((Test-Path "$last\$name") -and (Same $from "$last\before\$name")) { $from = "$last\$name" }
    if (-not (Test-Path $from)) { return }
    Copy-Item $from "$Try\$name"
    New-Item -ItemType Directory -Force (Split-Path "$Try\before\$name") | Out-Null
    if (Test-Path "$Installed\$name") { Copy-Item "$Installed\$name" "$Try\before\$name" }
}
New-Item -ItemType Directory $Try | Out-Null
Copy-Item "$from\*" $Try -Recurse
Copy-Data 'hub.json'
foreach ($pill in Get-ChildItem "$Installed\widgets" -Directory) {
    $here = "$Try\widgets\$($pill.Name)"
    if (-not (Test-Path $here)) { continue }
    foreach ($name in (Get-Content "$here\widget.json" -Raw -Encoding UTF8 | ConvertFrom-Json).data) { Copy-Data "widgets\$($pill.Name)\$name" }
}
if (Test-Path $last) { Remove-Item $last -Recurse -Force }
Start-Hub $Try
"Pill Hub $((Get-Content "$root\src\hub\version.json" -Raw | ConvertFrom-Json).version) is starting, with a copy of your settings."
'To go back:  .\tools\try-hub.ps1 -Back'
