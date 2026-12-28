# Runs the real PillHub.exe from a copy in the temp folder, with one real pill, and closes only what it started. It runs on
# a hidden desktop, with PulsePill under another name, so it does not meet a PulsePill that somebody uses. Build first.
param([switch]$Hidden)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
. "$PSScriptRoot\desk.ps1"
if (-not $Hidden) { exit (Invoke-Hidden $PSCommandPath 120 $null) }
$pulse = 'LiveTestPulse'
$s = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubLive-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.IO; using System.Net; using System.Threading;
public static class Site { // the update page
  public static int Open(string folder) {
    for (int port = 8991; ; port++) {
      var l = new HttpListener(); l.Prefixes.Add("http://localhost:" + port + "/");
      try { l.Start(); } catch (HttpListenerException) { if (port > 9030) throw; continue; }
      new Thread(delegate() { while (true) { var c = l.GetContext(); string f = Path.Combine(folder, Path.GetFileName(c.Request.Url.LocalPath));
        try { if (File.Exists(f)) { var b = File.ReadAllBytes(f); c.Response.OutputStream.Write(b, 0, b.Length); } else c.Response.StatusCode = 404; c.Response.Close(); } catch (HttpListenerException) { } } }) { IsBackground = true }.Start();
      return port; } } }
'@
$script:bad = 0
function Check($what, $ok) { if ($ok) { "ok    $what" } else { $script:bad++; "FAIL  $what" } }
function Mine($name) { @(Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$s\*" }) }
function Wait($what, $seconds, [scriptblock]$test) {
    for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $test) { break }; Start-Sleep -Milliseconds 200 }
    Check $what ([bool](& $test))
}
function MB($p) { [math]::Round((Get-Process -Id $p.Id).PrivateMemorySize64 / 1MB, 1) }
function Hub { foreach ($p in Mine PillHub) { $h = [Windows]::Of($p.Id, 'Pill Hub'); if ($h -ne 0) { return $h } } }
function Shown($name) {
    $h = Hub; if (-not $h) { return }
    $A = [Windows.Automation.AutomationElement]
    $A::FromHandle($h).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like $name } | Select-Object -First 1
}
function Press($name) {
    for ($i = 0; $i -lt 60; $i++) {
        $e = Shown $name; $p = $null
        if ($e -and $e.Current.IsEnabled -and $e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); return }
        if ($e -and $e.Current.IsEnabled -and $e.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select(); return }
        Start-Sleep -Milliseconds 200
    }
    throw "'$name' is not there"
}
# the pills somebody uses on this PC: the oldest process of each program, because a pill may open a panel as a second one
function Others { @(Get-Process NetSpeedPill, PhoneSend, Interlude, PulsePill -ErrorAction SilentlyContinue | Group-Object Path | ForEach-Object { ($_.Group | Sort-Object StartTime)[0].Id }) }
$others = Others
try {
    Copy-Item "$root\dist\PillHub\*" $s -Recurse
    Remove-Item "$s\widgets\interlude" -Recurse # comes later, as a file
    foreach ($end in 'exe', 'exe.config') { Move-Item "$s\widgets\pulse\PulsePill.$end" "$s\widgets\pulse\$pulse.$end" }
    [IO.File]::WriteAllText("$s\widgets\pulse\widget.json", [IO.File]::ReadAllText("$s\widgets\pulse\widget.json").Replace('PulsePill.exe', "$pulse.exe"))
    '{"enabled":["pulse"]}' | Out-File "$s\hub.json" -Encoding ascii
    New-Item -ItemType Directory "$s\site" | Out-Null
    '{"widgets":[]}' | Out-File "$s\site\catalog.json" -Encoding ascii
    $exe = "$s\PillHub.exe"; $a = "--catalog http://localhost:$([Site]::Open("$s\site"))/catalog.json"
    Start-Process $exe "--background $a"
    Wait 'the hub runs in the background' 8 { (Mine PillHub).Count -eq 1 }
    Wait 'it starts the pill that is on' 8 { (Mine $pulse).Count -eq 1 }
    Start-Sleep 2
    $first = Mine PillHub
    Check 'it is still running after a moment' ($first.Count -eq 1)
    "      in the background: $(MB $first[0]) MB"
    $id = (Mine $pulse).Id
    Start-Process $exe $a
    Wait 'starting it again opens the window of the first' 10 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -eq $first[0].Id -and (Hub) }
    Start-Sleep 1
    "      with the window: $(MB $first[0]) MB"
    [void](New-Item -ItemType Directory "$s\cache" -Force); 'pulse' | Out-File "$s\cache\show.txt" -Encoding ascii
    Start-Process $exe $a
    Wait 'and once more brings it to the front and shows what was asked for' 5 { -not (Test-Path "$s\cache\show.txt") }
    [Windows]::Close((Hub))
    Wait 'closing the window leaves a fresh hub in the background' 10 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -ne $first[0].Id }
    Start-Sleep 2
    Check 'the pill was not interrupted' ((Mine $pulse).Id -eq $id)
    Stop-Process -Id $id -Force
    Wait 'a pill that breaks down is started again' 12 { $m = Mine $pulse; $m.Count -eq 1 -and $m[0].Id -ne $id }

    Copy-Item "$root\dist\packages\*interlude*.pill" "$s\new one.pill"
    Start-Process $exe "$a `"$s\new one.pill`""
    Wait 'a .pill file that is opened while the hub runs: it asks whether to add it' 12 { Shown 'Add *?' }
    $h = (Mine PillHub).Id
    [Windows]::Close((Hub))
    Wait 'the hub goes on after that' 10 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -ne $h }
    Start-Sleep 2

    # a hub that cannot run on this PC comes as an update
    Set-Content "$s\site\p.cs" '[assembly: System.Reflection.AssemblyVersion("9.0.0.0")] static class P { static int Main() { return 5; } }'
    & $csc /nologo /target:winexe "/out:$s\site\PillHub-9.exe" "$s\site\p.cs"
    "{`"hub`":{`"version`":`"9.0.0`",`"url`":`"PillHub-9.exe`",`"sha256`":`"$((Get-FileHash "$s\site\PillHub-9.exe").Hash)`"},`"widgets`":[]}" | Out-File "$s\site\catalog.json" -Encoding ascii
    $id = (Mine $pulse).Id; $was = (Get-Item $exe).VersionInfo.FileVersion
    Start-Process $exe $a
    Press 'Hub settings*'; Press 'Check now'
    Wait 'the update is found' 10 { Shown 'Hub settings, update ready' }
    $h = (Mine PillHub).Id
    Press 'Update'
    Wait 'it does not run here, so the hub from before is back' 20 { $m = Mine PillHub; $m.Count -eq 1 -and $m[0].Id -ne $h -and (Hub) -and (Get-Item $exe).VersionInfo.FileVersion -eq $was }
    Press 'Hub settings*'
    Wait 'and says so' 5 { Shown '*does not run on this PC*' }
    Start-Sleep 3
    Check 'it does not try that again by itself' ((Mine PillHub).Count -eq 1 -and @(Select-String "$s\log.txt" -Pattern 'Updated Pill Hub to 9').Count -eq 1)
    Check 'and the pill went on all the time' ((Mine $pulse).Id -eq $id)
    Check 'other running pills were left alone' (-not (Compare-Object @($others) @(Others)))
}
catch { $script:bad++; "FAIL  $_ $($_.InvocationInfo.PositionMessage)" }
finally {
    if ($script:bad -and (Test-Path "$s\log.txt")) { '      log:'; Get-Content "$s\log.txt" -TotalCount 25 }
    Mine PillHub | Stop-Process -Force
    Mine $pulse | Stop-Process -Force
    Start-Sleep 1
    Remove-Item $s -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad FAILED"; exit 1 } else { 'Live run passed' }
