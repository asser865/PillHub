# The tests that make no hidden desktop and send no mouse or key messages to other programs, so an antivirus has little to be
# suspicious of. Most only calculate and draw. One opens the hub's window, off the screen, and "Safety" starts and ends copies
# of itself in place of pills. Build with .\build.ps1 first (or -NoSetup). Takes a few minutes.   .\tests\quick.ps1 [folder for the pictures]
# One test, many times side by side, for a fault that comes only now and then:   .\tests\quick.ps1 -Only Settings -Times 8
# To see that a test fails without a piece of the program: take that piece out of a copy of this folder.   .\tests\quick.ps1 -Only Guide -Program folder
param([string]$Pictures, [string[]]$Only, [int]$Times = 1, [int]$Seconds = 90, [string]$Program)
$ErrorActionPreference = 'Stop'
$root = if ($Program) { (Resolve-Path $Program).Path } else { Split-Path $PSScriptRoot }
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillQuick-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
if (-not $Pictures) { $Pictures = $work } else { $Pictures = (New-Item -ItemType Directory -Force $Pictures).FullName }
$shared = (Get-ChildItem "$root\shared" -Filter *.cs).FullName
# for Deep cleanup: a folder that is really another one
$else = New-Item -ItemType Directory "$work\elsewhere"
Set-Content "$else\keep.txt" 'stays'
$env:PILL_LINK = (New-Item -ItemType Junction "$work\link" -Target $else.FullName).FullName
$bar = "$root\shared\BarStyle.cs", "$root\shared\BarRows.cs", "$root\shared\BarText.cs", "$root\shared\BarLook.cs", "$root\shared\BarPlace.cs", "$root\shared\BarStack.cs", "$root\shared\BarCarry.cs", "$root\shared\BarArrange.cs", "/r:$fw\Accessibility.dll"

# the hub without its start, and its window needs the pills of the last build
if (-not (Test-Path "$root\dist\PillHub\widgets")) { throw 'Build it first: .\build.ps1 -NoSetup' }
Copy-Item "$root\dist\PillHub\widgets" "$work\widgets" -Recurse
Copy-Item "$root\sdk\template\widget.json" "$work\template.json"
foreach ($own in 'sizes', 'guide', 'mine', 'looks') { New-Item -ItemType Directory "$work\$own" | Out-Null; Copy-Item "$work\widgets" "$work\$own\widgets" -Recurse }
$hub = @("/win32manifest:$root\hub\app.manifest", "/resource:$root\hub\hub.ico,hub.ico", "/resource:$root\hub\Theme.xaml,Theme.xaml", "/r:$fw\Accessibility.dll", "$root\shared\BarMenu.cs", "$root\shared\SafeFile.cs", "$root\shared\Journal.cs")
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
    @{ Name = 'Stacks'; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$root\hub\OnBar.cs", '/main:StackTest', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'TakeOut'; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$root\hub\OnBar.cs", '/main:StackTest', '/define:HAND', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'PutThere'; Own = $true; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$root\hub\OnBar.cs", '/main:StackTest', '/define:HAND;PUT', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'TakeOut10'; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$root\hub\OnBar.cs", '/main:StackTest', '/define:MANY', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared }
    @{ Name = 'TakeOut11'; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$root\hub\OnBar.cs", '/main:StackTest', '/define:MANY;MANY11', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared }
    @{ Name = 'AboveNet'; From = @("$PSScriptRoot\bar\StackTest.cs", "$PSScriptRoot\bar\TakeOutTest.cs", "$PSScriptRoot\bar\TakeOutMany.cs", "$PSScriptRoot\bar\Above.cs", "$root\hub\OnBar.cs", '/main:StackTest', '/define:HAND;ABOVE', "/win32manifest:$root\widgets\netspeed\app.manifest") + (Pill 'netspeed') + $shared } # as on Windows 11
    @{ Name = 'HandPulse'; From = @("$PSScriptRoot\bar\HandTest.cs", '/main:HandTest', '/platform:x64') + (Pill 'pulse') + $shared }
    @{ Name = 'AbovePulse'; From = @("$PSScriptRoot\bar\HandTest.cs", "$PSScriptRoot\bar\Above.cs", '/main:HandTest', '/platform:x64', '/define:ABOVE') + (Pill 'pulse') + $shared }
    @{ Name = 'HandPhone'; From = @("$PSScriptRoot\bar\HandTest.cs", '/main:HandTest', '/define:PHONE', '/r:System.Web.Extensions.dll', "/resource:$root\widgets\phonesend\app.ico,PhoneSend.ico") + (Pill 'phonesend') + $shared }
    @{ Name = 'AbovePhone'; From = @("$PSScriptRoot\bar\HandTest.cs", "$PSScriptRoot\bar\Above.cs", '/main:HandTest', '/define:PHONE;ABOVE', '/r:System.Web.Extensions.dll', "/resource:$root\widgets\phonesend\app.ico,PhoneSend.ico") + (Pill 'phonesend') + $shared }
    @{ Name = 'HandKit'; From = @("$PSScriptRoot\bar\HandTest.cs", '/main:HandTest', '/define:KIT', "$root\sdk\Pill.cs", "$root\sdk\template\Pill.cs.txt") + $shared }
    @{ Name = 'AboveKit'; From = @("$PSScriptRoot\bar\HandTest.cs", "$PSScriptRoot\bar\Above.cs", '/main:HandTest', '/define:KIT;ABOVE', "$root\sdk\Pill.cs", "$root\sdk\template\Pill.cs.txt") + $shared }
    @{ Name = 'Limits'; From = @("$PSScriptRoot\bar\LimitTest.cs", '/main:LimitTest') + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'RowsNet'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/define:NET') + (Pill 'netspeed') + $shared; Picture = '' }
    @{ Name = 'RowsPulse'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/define:PULSE', '/platform:x64') + (Pill 'pulse') + $shared; Picture = '' }
    @{ Name = 'RowsPhone'; From = @("$PSScriptRoot\bar\RowsTest.cs", '/main:RowsTest', '/r:System.Web.Extensions.dll', "/resource:$root\widgets\phonesend\app.ico,PhoneSend.ico") + (Pill 'phonesend') + $shared; Picture = '' }
    @{ Name = 'Interlude'; From = @("$PSScriptRoot\interlude\Tests.cs", '/main:InterludeTest') + (Pill 'interlude') }
    @{ Name = 'Pulse'; From = @("$PSScriptRoot\pulse\Tests.cs", "$PSScriptRoot\pulse\CleanTest.cs", '/main:PulseTests', '/platform:x64') + (Pill 'pulse') + $shared; Picture = '' }
    @{ Name = 'ScalingPulse'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/platform:x64') + (Pill 'pulse') + $shared }
    @{ Name = 'ScalingPhone'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/define:PHONE', '/r:System.Web.Extensions.dll') + (Pill 'phonesend') + $shared }
    @{ Name = 'ScalingKit'; From = @("$PSScriptRoot\bar\ScalingTest.cs", '/main:ScalingTest', '/define:KIT', "$root\sdk\Pill.cs", "$root\sdk\template\Pill.cs.txt") + $shared }
    @{ Name = 'Window'; From = @("$PSScriptRoot\hub\WindowTest.cs", '/main:WindowTest') + $hub; With = $work; Picture = '' }
    @{ Name = 'WindowSizes'; From = @("$PSScriptRoot\hub\WindowTest.cs", '/main:WindowTest', '/define:SIZES') + $hub; With = "$work\sizes"; Picture = '' } # every page in five widths
    @{ Name = 'Guide'; From = @("$PSScriptRoot\hub\WindowTest.cs", "$PSScriptRoot\hub\GuideTest.cs", '/main:WindowTest', '/define:GUIDE') + $hub; With = "$work\guide" }
    @{ Name = 'GuideMine'; From = @("$PSScriptRoot\hub\WindowTest.cs", "$PSScriptRoot\hub\GuideTest.cs", '/main:WindowTest', '/define:GUIDE;MINE') + $hub; With = "$work\mine" }
    @{ Name = 'GuideLooks'; From = @("$PSScriptRoot\hub\WindowTest.cs", "$PSScriptRoot\hub\GuideTest.cs", '/main:WindowTest', '/define:GUIDE;LOOKS') + $hub; With = "$work\looks"; Picture = '' } # each step in five widths
    @{ Name = 'Settings'; From = @("$PSScriptRoot\hub\SettingsTest.cs", '/main:SettingsTest', "$root\shared\HubLink.cs") + $hub; With = $work }
    @{ Name = 'Safety'; From = @("$PSScriptRoot\hub\SafetyTest.cs", '/main:SafetyTest') + $hub; With = $work }
    @{ Name = 'Updates'; From = @("$PSScriptRoot\hub\UpdateTest.cs", '/main:UpdateTest') + $hub; With = $work }
    @{ Name = 'Support'; From = @("$PSScriptRoot\hub\SupportTest.cs", '/main:SupportTest') + $hub; With = "$work`" `"$root" }
    @{ Name = 'Card'; From = @("$PSScriptRoot\hub\CardTest.cs", '/main:CardTest') + $hub; With = $work; Picture = '' }
)
if ($Only) { $tests = @($tests | Where-Object Name -in $Only); if (-not $tests) { throw "There is no test called $($Only -join ', ')." } }
# Side by side, but only a few more than the PC has processors: many checks wait for something, and a PC that is too busy is late.
function Run-All($what) {
    $each = [Math]::Max(4, [Environment]::ProcessorCount + 2)
    $what = @($what)
    for ($i = 0; $i -lt $what.Count; $i += $each) { Run-Some $what[$i..([Math]::Min($i + $each, $what.Count) - 1)] }
}
function Run-Some($what) {
    foreach ($w in $what) {
        $with = @{ RedirectStandardOutput = "$work\$($w.Name).txt"; RedirectStandardError = "$work\$($w.Name).err" }
        if ($w.Args) { $with.ArgumentList = $w.Args }
        $w.P = Start-Process $w.Exe -NoNewWindow -PassThru @with
        $null = $w.P.Handle # or its exit code is lost
    }
    foreach ($w in $what) {
        if (-not $w.P.WaitForExit($Seconds * 1000)) { $w.P.Kill(); $w.Code = 'did not finish' } else { $w.Code = $w.P.ExitCode }
        $w.Out = @(Get-Content "$work\$($w.Name).txt") + @(Get-Content "$work\$($w.Name).err")
    }
}
$bad = 0
try {
    foreach ($t in $tests) {
        $t.File = "$(if ($t.Own) { New-Item -ItemType Directory "$work\own-$($t.Name)" } else { $work })\$($t.Name).exe" # a pill keeps its settings beside its program
        $o = @('/nologo', '/codepage:65001', '/nowarn:649', "/out:$($t.File)") + $t.From
        Set-Content "$work\$($t.Name).rsp" ($o | ForEach-Object { if ($_ -match '^(/resource:)(.*),(.*)$') { "$($Matches[1])`"$($Matches[2])`",$($Matches[3])" } elseif ($_ -match '^(/[a-z0-9]+:)(.*)$') { "$($Matches[1])`"$($Matches[2])`"" } elseif ($_ -match '^/') { $_ } else { "`"$_`"" } }) -Encoding UTF8
        $t.Exe = "$fw\csc.exe"; $t.Args = "/noconfig `"@$fw\csc.rsp`" `"@$work\$($t.Name).rsp`""
    }
    Run-All $tests
    $built = foreach ($t in $tests) { if ($t.Code -ne 0) { $bad++; "FAIL  $($t.Name) did not build" | Out-Host; $t.Out | Out-Host } else { $t } }
    foreach ($t in $built) { $t.Exe = $t.File; $t.Args = if ($t.With -and $t.ContainsKey('Picture')) { "`"$($t.With)`" `"$Pictures`"" } elseif ($t.ContainsKey('Picture')) { "`"$(if ($t.Picture) { Join-Path $Pictures $t.Picture } else { $Pictures })`"" } elseif ($t.With) { "`"$($t.With)`"" } else { '' } }
    if ($Times -gt 1) { $built = foreach ($t in $built) { foreach ($i in 1..$Times) { $c = $t.Clone(); $c.Name += "-$i"; $c.Args = $c.Args.Replace("`"$Pictures`"", "`"$((New-Item -ItemType Directory -Force "$Pictures\$i").FullName)`""); Copy-Item "$work\template.json" "$Pictures\$i"; $c } } }
    Run-All $built
    foreach ($t in $built) { $t.Out; if ($t.Code -ne 0) { $bad++; "FAIL  $($t.Name) ($($t.Code))" } }
} finally { Start-Sleep -Milliseconds 300; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
'Not run here: everything that needs real pills on a hidden desktop.'
if ($bad) { exit 1 }
