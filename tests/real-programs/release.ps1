# The whole way, with the real programs: make a pill, publish it, add it in a hub that does not have it, change it,
# publish updates of the pill and of the hub, and install both by pressing the buttons. All in the temp folder, with a
# web server on this PC in place of GitHub.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$t = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubRelease-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [Windows.Automation.AutomationElement]
$script:bad = 0; $clock = [Diagnostics.Stopwatch]::StartNew()
function Check($what, $ok) { if ($ok) { Write-Host ("ok    {0}  ({1:0} s)" -f $what, $clock.Elapsed.TotalSeconds) } else { $script:bad++; Write-Host "FAIL  $what" } }
function Wait($what, $seconds, [scriptblock]$test) {
    $end = (Get-Date).AddSeconds($seconds)
    while (-not (& $test) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 250 }
    Check $what ([bool](& $test))
}
function Mine($name) { @(Get-Process $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$t\*" }) }
function Window {
    foreach ($p in Mine PillHub) { if ($p.MainWindowHandle -ne 0) { return $A::FromHandle($p.MainWindowHandle) } }
}
function Find-All($name) {
    $w = Window; if (-not $w) { return @() }
    $by = if ($name.EndsWith('*')) { New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem) } else { New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name }
    @($w.FindAll('Descendants', $by) | Where-Object { $_.Current.IsEnabled -and $_.Current.Name -like $name })
}
function Press($name, $which = 0) {
    $end = (Get-Date).AddSeconds(15)
    do {
        $found = @(Find-All $name | Where-Object { $_.GetSupportedPatterns().ProgrammaticName -match 'Invoke|Toggle|SelectionItem' })
        if ($found.Count -gt $which) {
            $e = $found[$which]; $p = $null
            if ($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() }
            elseif ($e.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle() }
            else { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
            return
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $end)
    Write-Host "      '$name' is not there. There is: $((@((Window).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique) -join ' | ')"
    throw "no $name"
}
$server = $null
try {
    # a project of its own, without the other pills
    New-Item -ItemType Directory "$t\project\src\pills", "$t\project\tools" | Out-Null
    foreach ($i in 'src\hub', 'src\installer', 'src\shared', 'src\pill-kit', 'build.ps1', 'tools\new-pill.ps1', 'publish.ps1') { Copy-Item "$root\$i" "$t\project\$i" -Recurse }
    [IO.File]::WriteAllText("$t\project\src\hub\version.json", '{ "version": "1.0.0" }')
    [IO.File]::WriteAllText("$t\project\src\hub\changes.json", '{ "changes": [ { "version": "1.0.0", "new": [ "The first version" ] } ] }')
    & "$t\project\tools\new-pill.ps1" 'Trial pill' | Out-Null
    $publish = "$t\project\publish.ps1"; $web = "$t\web"
    $said = & $publish -LocalFolder $web 6>&1 | Out-String
    Check 'a new pill is made and published' ($said -match 'Trial pill 1\.0\.0 \(new\)' -and (Test-Path "$web\catalog.json"))
    $said = & $publish -LocalFolder $web 6>&1 | Out-String
    Check 'publishing again sends nothing' ($said -match 'Nothing new')

    # somebody else's hub, which has no pills yet
    Copy-Item "$t\project\dist\PillHub" "$t\app" -Recurse
    Remove-Item "$t\app\widgets\trial-pill" -Recurse
    $port = Get-Random -Minimum 20000 -Maximum 40000
    $server = Start-Job -ArgumentList $web, $port {
        param($web, $port)
        $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://localhost:$port/"); $l.Start()
        while ($true) {
            $c = $l.GetContext()
            if ($c.Request.Url.LocalPath -eq '/quit') { $c.Response.Close(); $l.Stop(); return }
            $f = Join-Path $web ([IO.Path]::GetFileName($c.Request.Url.LocalPath))
            if (Test-Path $f) { $b = [IO.File]::ReadAllBytes($f); $c.Response.ContentLength64 = $b.Length; $c.Response.OutputStream.Write($b, 0, $b.Length) } else { $c.Response.StatusCode = 404 }
            $c.Response.Close()
        }
    }
    Start-Process "$t\app\PillHub.exe" "--catalog http://localhost:$port/catalog.json"
    Wait 'the hub opens without any pill' 10 { Window }
    Press 'Hub settings'; Press 'Check now'
    Press 'Get more pills, 1 new'; Press 'Add Trial pill'
    Wait 'Add brings the new pill and starts it' 20 { (Mine TrialPill).Count -eq 1 }
    Start-Sleep 1
    Press 'Trial pill'
    Wait 'its switch turns it off' 10 { -not (Mine TrialPill) }
    Press 'Trial pill'
    Wait 'and on again' 10 { (Mine TrialPill).Count -eq 1 }
    Press 'Trial pill, *'
    Press 'Show seconds'
    Wait 'a changed setting is saved' 8 { (Test-Path "$t\app\widgets\trial-pill\settings.ini") -and (Get-Content "$t\app\widgets\trial-pill\settings.ini") -contains 'seconds=1' }
    Wait 'and the pill runs with it' 8 { (Mine TrialPill).Count -eq 1 }
    # what the pill's own menu does for "Settings..."
    Press 'Hub settings'; Start-Sleep 1
    Start-Process "$t\app\PillHub.exe" "--catalog http://localhost:$port/catalog.json --show trial-pill"
    Wait 'Settings in the pill''s menu opens its page here' 8 { @(Find-All 'Show seconds').Count -gt 0 }

    # updates
    Add-Content "$t\project\src\pills\trial-pill\TrialPill.cs" '// changed'
    $said = & $publish -LocalFolder $web 3>&1 6>&1 | Out-String
    Check 'a change without a higher version is pointed out' ($said -match 'was changed, but its version is still 1\.0\.0')
    & $publish trial-pill 1.1.0 'Now with "quotes" and more' -LocalFolder $web 6>&1 | Out-Null
    & $publish hub 1.1.0 'A better hub' -New 'A clock' -Fixed 'It "stopped"', 'It was slow' -LocalFolder $web 6>&1 | Out-Null
    $list = Get-Content "$web\catalog.json" -Raw | ConvertFrom-Json
    $setup = "$web\PillHub-Setup.exe"
    Check 'the installer goes along with the hub' ((Test-Path $setup) -and (Get-Item $setup).VersionInfo.FileVersion -eq '1.1.0.0')
    Check 'both updates are on the list, with what is new' ($list.widgets[0].version -eq '1.1.0' -and $list.widgets[0].notes -eq 'Now with "quotes" and more' -and $list.hub.version -eq '1.1.0' -and $list.widgets[0].changes[0].new[0] -eq 'Now with "quotes" and more' -and $list.hub.changes[0].new[0] -eq 'A clock' -and $list.hub.changes[0].fixed[1] -eq 'It was slow' -and $list.hub.changes[1].version -eq '1.0.0')
    Press 'Hub settings'; Press 'Check now'
    Press 'Update Trial pill'
    $exe = "$t\app\widgets\trial-pill\TrialPill.exe"
    Wait 'one press installs the pill''s update' 20 { (Test-Path $exe) -and (Get-Item $exe).VersionInfo.FileVersion -eq '1.1.0.0' -and (Mine TrialPill).Count -eq 1 }
    Check 'its settings are still there' ((Get-Content "$t\app\widgets\trial-pill\settings.ini") -contains 'seconds=1')
    Start-Sleep 2
    $pill = (Mine TrialPill).Id; $hub = (Mine PillHub).Id
    Press 'Hub settings, update ready'; Press 'Update'
    Wait 'one press installs the hub''s update, and it comes back' 25 { $h = Mine PillHub; $h.Count -eq 1 -and $h[0].Id -ne $hub -and $h[0].MainModule.FileVersionInfo.FileVersion -eq '1.1.0.0' }
    Start-Sleep 2
    Check 'the pill ran on meanwhile' ((Mine TrialPill).Id -eq $pill)
    Wait 'its window is open again' 8 { Window }
}
catch { $script:bad++; Write-Host "FAIL  $_ $($_.InvocationInfo.PositionMessage)" }
finally {
    if ($script:bad -and (Test-Path "$t\app\log.txt")) { Get-Content "$t\app\log.txt" -Tail 20 }
    foreach ($n in 'PillHub', 'TrialPill') { Mine $n | Stop-Process -Force }
    if ($server) { try { [void](Invoke-WebRequest "http://localhost:$port/quit" -UseBasicParsing -TimeoutSec 5) } catch { }; [void](Wait-Job $server -Timeout 5); Remove-Job $server -Force }
    Start-Sleep 1
    Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad) { "$script:bad FAILED"; exit 1 } else { 'Release run passed' }
