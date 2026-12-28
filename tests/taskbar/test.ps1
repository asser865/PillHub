# Tests how pills find their place, move and lock: first the arithmetic alone, then the real programs on a hidden desktop
# with a pretend taskbar. The user's own taskbar and pills are not touched. Build first with build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillBar-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
function Build([string[]]$o) { $out = & "$fw\csc.exe" /nologo /codepage:65001 /nowarn:649 @o; if ($LASTEXITCODE -ne 0) { $out | Out-Host; throw 'The tests did not build.' } }
$code = 0
try {
    Build "/out:$work\Tests.exe", "$root\src\shared\taskbar\BarArrange.cs", "$PSScriptRoot\Tests.cs"
    Build "/out:$work\Readable.exe", "$root\src\shared\taskbar\BarLook.cs", "$PSScriptRoot\Readable.cs"
    Build "/out:$work\MenuTest.exe", "/r:$fw\System.Drawing.dll", "/r:$fw\System.Windows.Forms.dll", "/r:$fw\Accessibility.dll", "$root\src\shared\common\BarMenu.cs", "$PSScriptRoot\MenuTest.cs"
    Build "/out:$work\Live.exe", "$PSScriptRoot\Live.cs"
    New-Item -ItemType Directory "$work\pills" | Out-Null
    foreach ($id in 'netspeed', 'pulse') { Copy-Item "$root\dist\PillHub\widgets\$id" "$work\pills\$id" -Recurse }
    # under other names, so that a hub that is tested at the same time does not take them for copies of the user
    Rename-Item "$work\pills\netspeed\NetSpeedPill.exe" 'BarTestSpeed.exe'
    if (Test-Path "$work\pills\netspeed\NetSpeedPill.exe.config") { Rename-Item "$work\pills\netspeed\NetSpeedPill.exe.config" 'BarTestSpeed.exe.config' }
    Rename-Item "$work\pills\pulse\PulsePill.exe" 'BarTestPulse.exe'
    foreach ($name in 'one', 'two') { # two pills made with the kit
        $folder = (New-Item -ItemType Directory "$work\pills\test-$name").FullName
        [IO.File]::WriteAllText("$folder\pill.cs", [IO.File]::ReadAllText("$root\src\pill-kit\template\Pill.cs.txt").Replace('__NAME__', "Test $name"))
        Build (@('/target:winexe', "/out:$folder\Test$name.exe", "/win32manifest:$root\src\pill-kit\template\app.manifest", "/r:$fw\System.Core.dll", "/r:$fw\Accessibility.dll", "$folder\pill.cs", "$root\src\pill-kit\Pill.cs") + (Get-ChildItem "$root\src\shared\taskbar", "$root\src\shared\common" -Filter *.cs).FullName)
    }
    & "$work\Tests.exe"; if ($LASTEXITCODE -ne 0) { $code = 1 }
    & "$work\Readable.exe"; if ($LASTEXITCODE -ne 0) { $code = 1 }
    & "$work\MenuTest.exe"; if ($LASTEXITCODE -ne 0) { $code = 1 }
    $out = & "$work\Live.exe" "$work\pills"
    $out
    if (-not ($out -match '^Moving pills: \d+ checks passed')) { $code = 1 } # it ends itself, so its exit code says nothing
} finally { Start-Sleep -Milliseconds 500; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
