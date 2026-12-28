# The installer, the whole way with the real programs: install, use, install over it, remove. Everything goes into one folder
# in Temp and a registry key of its own, so the PC's real programs, start menu and "Start with Windows" are not touched. It runs
# on a hidden desktop, with PulsePill under another name, so it does not meet a PulsePill that somebody uses.
#   -Shots <folder>   also takes pictures of the two windows
param([string]$Shots, [switch]$Hidden)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
. "$PSScriptRoot\desk.ps1"
if (-not $Hidden) { exit (Invoke-Hidden $PSCommandPath 150 $(if ($Shots) { '-Shots', (Resolve-Path $Shots).Path })) }
$pulse = 'SetupTestPulse'
$setup = "$root\dist\PillHub-Setup.exe"
$t = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubSetup-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
$app = "$t\app"; $trial = "--trial `"$t`""
$sha = [Security.Cryptography.SHA256]::Create()
$name = -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($t.ToLowerInvariant()))[0..5] | ForEach-Object { $_.ToString('X2') })
$keys = "HKCU:\Software\PillHubTrial-$name"
$version = (Get-Content "$root\src\hub\version.json" -Raw | ConvertFrom-Json).version
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Shot {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public struct R { public int L, T, Ri, B; } }
'@
[void][Shot]::SetProcessDPIAware()
$A = [Windows.Automation.AutomationElement]
$script:bad = 0
function Check($what, $ok) { if ($ok) { Write-Host "ok    $what" } else { $script:bad++; Write-Host "FAIL  $what" } }
function Wait($what, $seconds, [scriptblock]$test) {
    $end = (Get-Date).AddSeconds($seconds)
    while (-not (& $test) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 200 }
    Check $what ([bool](& $test))
}
function Mine($name) { @(Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$t\*" }) }
function Element($process, $name) {
    if ($process.HasExited) { return }
    $w = [Windows]::Of($process.Id, ''); if ($w -eq 0) { return }
    $A::FromHandle($w).FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name))
}
function Press($process, $name) {
    for ($i = 0; $i -lt 60; $i++) {
        $e = Element $process $name; $p = $null
        if ($e -and $e.Current.IsEnabled) {
            if ($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); return }
            if ($e.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle(); return }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "'$name' is not there"
}
function Picture($process, $file) {
    if (-not $Shots) { return }
    Start-Sleep -Milliseconds 700; $w = [Windows]::Of($process.Id, '')
    $r = New-Object Shot+R; [void][Shot]::GetWindowRect($w, [ref]$r)
    $b = New-Object Drawing.Bitmap ($r.Ri - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc()
    [void][Shot]::PrintWindow($w, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
    $b.Save((Join-Path $Shots $file)); $b.Dispose()
}
function Quiet($exe, $say) { $p = Start-Process $exe "$say --quiet $trial" -PassThru; $null = $p.Handle; if (-not $p.WaitForExit(60000)) { $p.Kill(); return 'did not end' }; $p.ExitCode }
function RenamePill {
    $folder = "$app\widgets\pulse"
    if (-not (Test-Path "$folder\PulsePill.exe")) { return }
    foreach ($end in 'exe', 'exe.config') { Move-Item "$folder\PulsePill.$end" "$folder\$pulse.$end" -Force }
    [IO.File]::WriteAllText("$folder\widget.json", [IO.File]::ReadAllText("$folder\widget.json").Replace('PulsePill.exe', "$pulse.exe"))
}
$programs = { @(Get-ChildItem $app -Recurse -Include *.exe, *.config, widget.json -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($app.Length) }) }
try {
    # somebody new
    $s = Start-Process $setup $trial -PassThru
    Wait 'the installer opens' 15 { Element $s 'Install' }
    Picture $s 'install.png'
    Press $s 'Install'
    Wait 'one press installs, and the hub opens' 30 { $h = Mine PillHub; $h.Count -eq 1 -and (Element $h[0] 'Hub settings') }
    Wait 'the installer is gone' 5 { $s.HasExited }
    $packed = @(Get-ChildItem "$root\dist\PillHub" -Recurse -File)
    $wrong = @($packed | Where-Object { $o = $_.FullName.Replace("$root\dist\PillHub", $app); -not (Test-Path -LiteralPath $o) -or (Get-FileHash $o).Hash -ne (Get-FileHash $_.FullName).Hash })
    Check "all $($packed.Count) files arrived unchanged" (-not $wrong)
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$t\menu\Pill Hub.lnk")
    Check 'it is in the start menu' ($link.TargetPath -eq "$app\PillHub.exe")
    $entry = Get-ItemProperty "$keys\Uninstall\PillHub"
    Check 'and in Windows'' list of apps' ($entry.DisplayName -eq 'Pill Hub' -and $entry.DisplayVersion -eq $version -and $entry.EstimatedSize -gt 100)
    Check 'it starts with Windows, as the switch said' ((Get-ItemProperty "$keys\Run").PillHub -eq "`"$app\PillHub.exe`" --background $trial")

    # the same again, while it runs
    Mine PillHub | Stop-Process -Force; Start-Sleep 1
    RenamePill
    Start-Process "$app\PillHub.exe" $trial
    Wait 'the hub starts again' 15 { $h = Mine PillHub; $h.Count -eq 1 -and (Element $h[0] 'Hub settings') }
    Press (Mine PillHub)[0] 'PulsePill'
    Wait 'a pill runs from there' 15 { (Mine $pulse).Count -eq 1 }
    Start-Sleep 1
    'kept=1' | Out-File "$app\widgets\pulse\settings.ini" -Encoding ascii
    Remove-Item "$app\widgets\interlude" -Recurse
    $m = "$app\widgets\phonesend\widget.json"; [IO.File]::WriteAllText($m, ([IO.File]::ReadAllText($m) -replace '"version":"[^"]*"', '"version":"99.0.0"'))
    Remove-ItemProperty "$keys\Run" PillHub
    Set-ItemProperty "$keys\Uninstall\PillHub" DisplayVersion '0.1.0'
    Check 'installing over it works while it runs' ((Quiet $setup '') -eq 0)
    Check 'the hub and its pill closed for that' (-not (Mine PillHub) -and -not (Mine $pulse))
    Check 'what was switched on is kept' ((Get-Content "$app\hub.json" -Raw) -match 'pulse')
    Check 'a pill that was removed stays away' (-not (Test-Path "$app\widgets\interlude\widget.json"))
    Check 'a pill that is newer already stays' ([IO.File]::ReadAllText($m) -match '99\.0\.0')
    Check 'Start with Windows stays off' (-not (Get-ItemProperty "$keys\Run").PillHub)
    Check 'nothing is left over' (-not (Test-Path "$app\cache\setup"))

    # the hub keeps the list of apps right
    RenamePill
    Set-ItemProperty "$keys\Uninstall\PillHub" DisplayVersion '0.1.0'
    Start-Process "$app\PillHub.exe" "--background $trial"
    Wait 'the hub corrects its version in the list of apps' 10 { (Get-ItemProperty "$keys\Uninstall\PillHub").DisplayVersion -eq $version }
    Wait 'the pill is back' 15 { (Mine $pulse).Count -eq 1 }

    # a hub that was ended by force leaves its pill behind
    Start-Sleep 1
    Mine PillHub | Stop-Process -Force; Start-Sleep 1
    Check 'without its hub the pill runs on' ((Mine $pulse).Count -eq 1)
    Check 'installing works then too' ((Quiet $setup '') -eq 0 -and -not (Mine $pulse))
    RenamePill
    Start-Process "$app\PillHub.exe" "--background $trial"
    Wait 'and the pill is back once more' 15 { (Mine $pulse).Count -eq 1 }

    # the window was opened from the background
    Start-Process "$app\PillHub.exe" $trial
    Wait 'its window opens' 15 { $h = Mine PillHub; $h.Count -eq 1 -and (Element $h[0] 'Hub settings') }
    Check 'installing works while it is open' ((Quiet $setup '') -eq 0 -and -not (Mine PillHub) -and -not (Mine $pulse))
    RenamePill
    Start-Process "$app\PillHub.exe" "--background $trial"
    Wait 'the pill is back' 15 { (Mine $pulse).Count -eq 1 }

    # away with it, settings stay
    $mark = @(Get-Content "$app\widgets\pulse\settings.ini")
    New-ItemProperty "$keys\Run" -Name PhoneSend -Value "`"$app\widgets\phonesend\PhoneSend.exe`" --background" | Out-Null
    New-ItemProperty "$keys\Run" -Name Other -Value '"C:\Other\other.exe"' | Out-Null
    $u = Start-Process "$app\PillHub.exe" "--uninstall $trial" -PassThru
    Wait 'the window to remove it opens' 15 { Element $u 'Remove' }
    Picture $u 'remove.png'
    Press $u 'Remove'
    Wait 'one press removes it while it runs' 40 { Element $u 'Pill Hub is removed' }
    Picture $u 'removed.png'
    Press $u 'Close'
    Wait 'its window closes' 5 { $u.HasExited }
    Check "no program is left $(& $programs)" ((& $programs).Count -eq 0 -and -not (Mine $pulse))
    Check 'the start menu and the list of apps are clean' (-not (Test-Path "$t\menu\Pill Hub.lnk") -and -not (Test-Path "$keys\Uninstall\PillHub"))
    $run = Get-ItemProperty "$keys\Run"
    Check 'only its own entries left Start with Windows' (-not $run.PhoneSend -and $run.Other)
    Check 'settings are still there' ((Test-Path "$app\hub.json") -and "$(Get-Content "$app\widgets\pulse\settings.ini")" -eq "$mark")

    # back again, and away for good
    Check 'it can be installed again' ((Quiet $setup '') -eq 0 -and (Get-Content "$app\hub.json" -Raw) -match 'pulse')
    $u = Start-Process "$app\PillHub.exe" "--uninstall $trial" -PassThru
    Press $u 'Delete my settings and history too'; Press $u 'Remove'
    Wait 'with the switch on, nothing at all is left' 30 { -not (Test-Path $app) }
    Press $u 'Close'

    # a copy that was only put in a folder is not taken for an installed one
    Copy-Item "$root\dist\PillHub" "$t\loose" -Recurse
    Check 'a copy from the ZIP is not removed by it' ((Quiet "$t\loose\PillHub.exe" '--uninstall') -eq 1 -and (Test-Path "$t\loose\PillHub.exe"))
}
catch { $script:bad++; Write-Host "FAIL  $_ $($_.InvocationInfo.PositionMessage)" }
finally {
    if ($script:bad -and (Test-Path "$app\log.txt")) { Get-Content "$app\log.txt" -Tail 20 }
    if ($s -and -not $s.HasExited) { $s.Kill() }; if ($u -and -not $u.HasExited) { $u.Kill() }
    foreach ($n in 'PillHub', $pulse) { Mine $n | Stop-Process -Force }
    Start-Sleep 1
    Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $keys -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem $env:TEMP -Filter 'PillHub-removed-*.exe' | Remove-Item -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad FAILED"; exit 1 } else { 'Installer run passed' }
