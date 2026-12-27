# The tests that only calculate and draw. They start no pill, make no hidden desktop and send no mouse or key messages to
# other programs, so an antivirus has nothing to be suspicious of. One opens the hub's window, off the screen. Build with
# .\build.ps1 first (or -NoSetup). Takes about ten seconds.   .\tests\quick.ps1 [folder for the pictures]
# One test, many times side by side, for a fault that comes only now and then:   .\tests\quick.ps1 -Only Settings -Times 8
param([string]$Pictures, [string]$Only, [int]$Times = 1)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillQuick-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
if (-not $Pictures) { $Pictures = $work } else { $Pictures = (New-Item -ItemType Directory -Force $Pictures).FullName }
$shared = (Get-ChildItem "$root\shared" -Filter *.cs).FullName
# for Deep cleanup: a folder that is really another one
$else = New-Item -ItemType Directory "$work\elsewhere"
Set-Content "$else\keep.txt" 'stays'
$env:PILL_LINK = (New-Item -ItemType Junction "$work\link" -Target $else.FullName).FullName
$bar = "$root\shared\BarStyle.cs", "$root\shared\BarRows.cs", "$root\shared\BarText.cs", "$root\shared\BarLook.cs", "$root\shared\BarPlace.cs", "$root\shared\BarStack.cs", "$root\shared\BarArrange.cs", "/r:$fw\Accessibility.dll"

# the hub without its start, and its window needs the pills of the last build
if (-not (Test-Path "$root\dist\PillHub\widgets")) { throw 'Build it first: .\build.ps1 -NoSetup' }
Copy-Item "$root\dist\PillHub\widgets" "$work\widgets" -Recurse
Copy-Item "$root\sdk\template\widget.json" "$work\template.json"
$hub = @("/win32manifest:$root\hub\app.manifest", "/resource:$root\hub\hub.ico,hub.ico", "/resource:$root\hub\Theme.xaml,Theme.xaml", "/r:$fw\Accessibility.dll", "$root\shared\BarMenu.cs", "$root\shared\SafeFile.cs")
$hub += 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.Xaml.dll', 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll' | ForEach-Object { "/r:$fw\$_" }
$hub += (Get-ChildItem "$root\hub" -Filter *.cs | Where-Object Name -ne 'Program.cs').FullName

# the sources of a pill with what its build.json asks for
function Pill([string]$id) {
    $how = Get-Content "$root\widgets\$id\build.json" -Raw | ConvertFrom-Json
    foreach ($r in $how.references) { "/r:$fw\$($r.Replace('/', '\'))" }
    foreach ($r in $how.winmd) { "/r:$env:WINDIR\System32\WinMetadata\$r" }
    foreach ($name in $how.shared) { "$root\shared\$($name.Replace('/', '\'))" }
    (Get-ChildItem "$root\widgets\$id" -Filter *.cs).FullName
}
$tests = @(
    @{ Name = 'Placing'; From = @("$PSScriptRoot\bar\Tests.cs", "$root\shared\BarArrange.cs") }
    @{ Name = 'ToneTest'; From = @("$PSScriptRoot\bar\ToneTest.cs") + $bar }
    @{ Name = 'Readable'; From = @("$PSScriptRoot\bar\Readable.cs") + $bar; Picture = 'readable.png' }
    @{ Name = 'SignTest'; From = @("$PSScriptRoot\bar\SignTest.cs", '/main:SignTest') + (Pill 'netspeed') + $shared; Picture = 'signs.png' }
    @{ Name = 'Stacks'; From = @("$PSScriptRoot\bar\StackTest.cs", '/main:StackTest', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'Limits'; From = @("$PSScriptRoot\bar\LimitTest.cs", '/main:LimitTest') + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'RowsNet'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/define:NET') + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'RowsPulse'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/define:PULSE', '/platform:x64') + (Pill 'pulse') + $shared; Picture = '' }
    @{ Name = 'RowsPhone'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/r:System.Web.Extensions.dll', "/resource:$root\widgets\phonesend\app.ico,PhoneSend.ico") + (Pill 'phonesend') + $shared; Picture = '' }
    @{ Name = 'Pulse'; From = @("$PSScriptRoot\pulse\Tests.cs", "$PSScriptRoot\pulse\CleanTest.cs", '/main:PulseTests', '/platform:x64') + (Pill 'pulse') + $shared; Picture = '' }
    @{ Name = 'ScalingPulse'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/platform:x64') + (Pill 'pulse') + $shared }
    @{ Name = 'ScalingPhone'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/define:PHONE', '/r:System.Web.Extensions.dll') + (Pill 'phonesend') + $shared }
    @{ Name = 'ScalingKit'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/define:KIT', "$root\sdk\Pill.cs", "$root\sdk\template\Pill.cs.txt") + $shared }
    @{ Name = 'Window'; From = @("$PSScriptRoot\hub\WindowTest.cs", '/main:WindowTest') + $hub; With = $work }
    @{ Name = 'Settings'; From = @("$PSScriptRoot\hub\SettingsTest.cs", '/main:SettingsTest', "$root\shared\HubLink.cs") + $hub; With = $work }
    @{ Name = 'Card'; From = @("$PSScriptRoot\hub\CardTest.cs", '/main:CardTest') + $hub; With = $work; Picture = '' }
)
if ($Only) { $tests = @($tests | Where-Object Name -eq $Only); if (-not $tests) { throw "There is no test called $Only." } }
# all are built side by side, then all run side by side
function Run-All($what) {
    foreach ($w in $what) {
        $with = @{ RedirectStandardOutput = "$work\$($w.Name).txt"; RedirectStandardError = "$work\$($w.Name).err" }
        if ($w.Args) { $with.ArgumentList = $w.Args }
        $w.P = Start-Process $w.Exe -NoNewWindow -PassThru @with
        $null = $w.P.Handle # or its exit code is lost
    }
    foreach ($w in $what) {
        if (-not $w.P.WaitForExit(90000)) { $w.P.Kill(); $w.Code = 'did not finish' } else { $w.Code = $w.P.ExitCode }
        $w.Out = @(Get-Content "$work\$($w.Name).txt") + @(Get-Content "$work\$($w.Name).err")
    }
}
$bad = 0
try {
    foreach ($t in $tests) {
        $o = @('/nologo', '/codepage:65001', '/nowarn:649', "/out:$work\$($t.Name).exe") + $t.From
        Set-Content "$work\$($t.Name).rsp" ($o | ForEach-Object { if ($_ -match '^(/resource:)(.*),(.*)$') { "$($Matches[1])`"$($Matches[2])`",$($Matches[3])" } elseif ($_ -match '^(/[a-z0-9]+:)(.*)$') { "$($Matches[1])`"$($Matches[2])`"" } elseif ($_ -match '^/') { $_ } else { "`"$_`"" } }) -Encoding UTF8
        $t.Exe = "$fw\csc.exe"; $t.Args = "/noconfig `"@$fw\csc.rsp`" `"@$work\$($t.Name).rsp`""
    }
    Run-All $tests
    $built = foreach ($t in $tests) { if ($t.Code -ne 0) { $bad++; "FAIL  $($t.Name) did not build" | Out-Host; $t.Out | Out-Host } else { $t } }
    foreach ($t in $built) { $t.Exe = "$work\$($t.Name).exe"; $t.Args = if ($t.With -and $t.ContainsKey('Picture')) { "`"$($t.With)`" `"$Pictures`"" } elseif ($t.ContainsKey('Picture')) { "`"$(if ($t.Picture) { Join-Path $Pictures $t.Picture } else { $Pictures })`"" } elseif ($t.With) { "`"$($t.With)`"" } else { '' } }
    if ($Times -gt 1) { $built = foreach ($t in $built) { foreach ($i in 1..$Times) { $c = $t.Clone(); $c.Name += "-$i"; $c } } }
    Run-All $built
    foreach ($t in $built) { $t.Out; if ($t.Code -ne 0) { $bad++; "FAIL  $($t.Name) ($($t.Code))" } }
} finally { Start-Sleep -Milliseconds 300; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
'Not run here: everything that needs real pills on a hidden desktop.'
if ($bad) { exit 1 }
