# Builds everything and runs every test, side by side. Takes about a minute.
$root = Split-Path $PSScriptRoot
& "$root\build.ps1"
$log = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubAll-' + [guid]::NewGuid().ToString('N')))).FullName
$runs = foreach ($t in 'test', 'live', 'release', 'phonesend\test', 'bar\test', 'setup') {
    # both start PulsePill, and one would take the other's for a copy outside the hub
    if ($t -eq 'setup') { [void]$live.WaitForExit(200000) }
    $out = Join-Path $log ($t.Replace('\', '-') + '.txt')
    $p = Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\$t.ps1`"" -NoNewWindow -PassThru -RedirectStandardOutput $out
    $null = $p.Handle # or its exit code is lost
    if ($t -eq 'live') { $live = $p }
    [pscustomobject]@{ Name = $t; P = $p; Out = $out }
}
$bad = 0
foreach ($r in $runs) {
    if (-not $r.P.WaitForExit(200000)) { $r.P.Kill(); $code = 'did not finish' } else { $code = $r.P.ExitCode }
    $good = @(Select-String -LiteralPath $r.Out -Pattern '^\s*(ok|PASS)\s').Count
    if ($code -eq 0) { "passed  $($r.Name)" + $(if ($good) { " ($good checks)" }) } else { $bad++; "FAILED  $($r.Name) ($code)"; Get-Content $r.Out -Tail 30 }
    if ($r.Name -eq 'test') { Select-String -LiteralPath $r.Out -Pattern 'passed,' | ForEach-Object { "          $($_.Line)" } }
    if ($r.Name -eq 'live') { Select-String -LiteralPath $r.Out -Pattern ' MB' | ForEach-Object { $_.Line } }
}
Remove-Item $log -Recurse -Force -ErrorAction SilentlyContinue
if ($bad) { exit 1 }
