# Runs all tests of the hub. Build first with build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
if (-not (Test-Path "$root\dist\PillHub\widgets")) { throw 'Run build.ps1 first.' }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillHubTest-' + [guid]::NewGuid().ToString('N')))).FullName
$bin = (New-Item -ItemType Directory "$work\bin").FullName
function Build([string[]]$o) { $out = & "$fw\csc.exe" /nologo /codepage:65001 @o; if ($LASTEXITCODE -ne 0) { $out | Out-Host; throw 'The tests did not build.' } }
try {
    foreach ($n in 1, 2) {
        Set-Content "$work\v.cs" "static class VERSION { public const string Text = `"$n`"; }"
        Build "/target:winexe", "/out:$bin\v$n.exe", "$PSScriptRoot\FakePill.cs", "$work\v.cs"
    }
    Build "/target:winexe", "/define:BROKEN", "/nowarn:162", "/out:$bin\broken.exe", "$PSScriptRoot\FakePill.cs", "$work\v.cs"
    Set-Content "$work\hub9.cs" '[assembly: System.Reflection.AssemblyVersion("9.0.0.0")] static class P { static void Main() { } }'
    Build "/target:winexe", "/out:$bin\hub9.exe", "$work\hub9.cs"
    $o = @('/target:exe', "/out:$bin\Tests.exe", '/main:Tests')
    foreach ($r in 'System.Core.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'Microsoft.CSharp.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'Accessibility.dll', 'System.Xaml.dll', 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll') { $o += "/r:$fw\$r" }
    $o += (Get-ChildItem "$root\src\hub" -Filter *.cs -Recurse | Where-Object Name -ne 'Program.cs').FullName # all but its start, so that a new file is never forgotten
    foreach ($c in 'BarMenu', 'SafeFile', 'Journal') { $o += "$root\src\shared\common\$c.cs" }
    Build ($o + "$PSScriptRoot\Tests.cs")
    # the groups do not touch each other, so they run side by side
    $runs = foreach ($g in 'Files', 'Switching', 'Updates', 'Faults', 'Parts', 'Moving', 'Hub', 'Internet', 'Undo', 'Damage') {
        $p = Start-Process "$bin\Tests.exe" -ArgumentList "`"$bin`"", "`"$work`"", "`"$root\dist\PillHub\widgets`"", $g -NoNewWindow -PassThru -RedirectStandardOutput "$work\$g.txt"
        [void]$p.Handle # keeps the exit code readable
        [pscustomobject]@{ Name = $g; Process = $p }
    }
    $code = 0
    foreach ($r in $runs) {
        if (-not $r.Process.WaitForExit(90000)) { $r.Process.Kill(); "$($r.Name): not finished after 90 seconds"; $code = 1 }
        Get-Content "$work\$($r.Name).txt"
        if ($r.Process.ExitCode -ne 0) { $code = 1; Get-ChildItem "$work\$($r.Name)" -Recurse -Filter log.txt | ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 30 } }
    }
} finally { Start-Sleep -Milliseconds 500; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
