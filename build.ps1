# Builds Pill Hub and its pills with the C# compiler that ships with Windows. Nothing has to be installed.
#   .\build.ps1              everything: dist\PillHub-Setup.exe (installs with one click), dist\PillHub.zip (the same without
#                            installing) and dist\PillHub (ready to run)
#   .\build.ps1 -NoSetup     the same without the installer, for trying and testing
#   .\build.ps1 -Only pulse  one pill, into dist\packages\pulse-<version>.pill
param([string]$Only, [switch]$NoSetup)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$src = Join-Path $here 'src'
$dist = Join-Path $here 'dist'
$packages = Join-Path $dist 'packages'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path "$fw\csc.exe")) { $fw = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319" }
if (-not (Test-Path "$fw\csc.exe")) { throw 'The C# compiler of Windows (.NET Framework 4) was not found.' }

function Invoke-Compiler([string[]]$options) {
    $out = & "$fw\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /utf8output @options
    if ($LASTEXITCODE -ne 0) { $out | Out-Host; throw 'The build failed. The messages above say where.' }
}

# The commit that a build is made from, so that a report leads to exactly that source: 1.5.2+4675658, or +4675658-changed
$madeFrom = ''
if ((Get-Command git -ErrorAction SilentlyContinue) -and (Test-Path "$here\.git")) {
    $commit = git -C $here rev-parse --short=7 HEAD
    if ($LASTEXITCODE -eq 0 -and $commit) { $madeFrom = "+$commit$(if (git -C $here status --porcelain --untracked-files=no) { '-changed' })" }
}

# The version is kept in one place, widget.json, and also written into the program unless its source has its own.
# Name, purpose and maker are what Windows and antivirus programs show about a program.
function Get-VersionSource([string]$version, [string]$name, [string]$work, [string]$about) {
    $file = Join-Path $work 'version.cs'
    $four = ($version.Split('.') + '0', '0', '0')[0..3] -join '.'
    Set-Content -LiteralPath $file -Encoding UTF8 -Value "[assembly: System.Reflection.AssemblyVersion(`"$four`")]`r`n[assembly: System.Reflection.AssemblyFileVersion(`"$four`")]`r`n[assembly: System.Reflection.AssemblyInformationalVersion(`"$version$madeFrom`")]`r`n[assembly: System.Reflection.AssemblyTitle(`"$name`")]`r`n[assembly: System.Reflection.AssemblyProduct(`"$name`")]`r`n[assembly: System.Reflection.AssemblyCompany(`"asser865`")]`r`n[assembly: System.Reflection.AssemblyCopyright(`"asser865, github.com/asser865/PillHub`")]`r`n[assembly: System.Reflection.AssemblyDescription($(ConvertTo-Json $about -Compress))]"
    return $file
}

# One background thread less and a smaller heap, for every program that has no such file of its own.
function Add-LightConfig([string]$exe) {
    $file = "$exe.config"
    if (-not (Test-Path -LiteralPath $file)) { Set-Content -LiteralPath $file -Encoding UTF8 -Value '<?xml version="1.0"?><configuration><runtime><gcConcurrent enabled="false"/></runtime></configuration>' }
}

# What the versions brought, for the user: changes.json beside the source. No version goes out without saying what is new or fixed.
function Read-Changes([string]$folder, [string]$version) {
    $file = "$folder\changes.json"
    $all = if (Test-Path -LiteralPath $file) { @((Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json).changes | ForEach-Object { $_ }) } else { @() }
    $now = @($all | Where-Object { $_.version -eq $version -and @($_.new) + @($_.fixed) -match '\S' })
    if ($now.Count -ne 1) { throw "$file does not say what is new or fixed in $version. Write it there first; the users read it with the update." }
    return @($all | Where-Object { [version]$_.version -le [version]$version }) # one that is still to come stays here
}

function New-Zip([string]$folder, [string]$zip) {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($f in Get-ChildItem -LiteralPath $folder -Recurse -File) {
            $name = $f.FullName.Substring($folder.TrimEnd('\').Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name)
        }
    } finally { $archive.Dispose() }
}

function Build-Widget([string]$source, [string]$target) {
    $info = Get-Content -LiteralPath "$source\widget.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $how = if (Test-Path "$source\build.json") { Get-Content -LiteralPath "$source\build.json" -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
    New-Item -ItemType Directory -Force $target | Out-Null
    $work = Join-Path ([IO.Path]::GetTempPath()) ('PillBuild-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $work | Out-Null
    try {
        $o = @("/out:$target\$($info.exe)", "/platform:$(if ($how.platform) { $how.platform } else { 'anycpu' })")
        $refs = if ($how.references) { $how.references } else { 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'Accessibility.dll' }
        foreach ($r in $refs) { $o += "/r:$fw\$($r.Replace('/', '\'))" }
        foreach ($r in $how.winmd) { $o += "/r:$env:WINDIR\System32\WinMetadata\$r" }
        foreach ($r in $how.resources) { $o += "/resource:$source\$r" }
        if ($how.win32icon) { $o += "/win32icon:$source\$($how.win32icon)" }
        if (Test-Path "$source\app.manifest") { $o += "/win32manifest:$source\app.manifest" }
        $code = Get-ChildItem -LiteralPath $source -Filter *.cs -File -Recurse
        foreach ($c in $code) { $o += $c.FullName }
        if ($how.kit) { $o += "$src\pill-kit\Pill.cs" }
        # the shared part that places a pill on the bar, for every program that shows one
        if ($how.kit -or $how.bar) { foreach ($c in Get-ChildItem "$src\shared\taskbar", "$src\shared\common" -Filter *.cs) { $o += $c.FullName } }
        foreach ($name in $how.shared) { $o += "$src\shared\$($name.Replace('/', '\'))" } # or only some files of it, and those in "optional"
        if (-not @($code | Select-String -Pattern 'assembly:\s*AssemblyVersion')) { $o += Get-VersionSource $info.version $info.name $work $info.description }
        else {
            Set-Content -LiteralPath "$work\commit.cs" -Encoding UTF8 -Value "[assembly: System.Reflection.AssemblyInformationalVersion(`"$($info.version)$madeFrom`")]"
            $o += "$work\commit.cs"
        }
        Invoke-Compiler $o
    } finally { Remove-Item -LiteralPath $work -Recurse -Force }

    # antivirus programs trust a program less when it does not say what it is
    $says = (Get-Item "$target\$($info.exe)").VersionInfo.FileVersion
    if ($says -notlike "$($info.version)*") { throw "$($info.exe) says version $says, but widget.json says $($info.version)." }

    # a pill made with the kit draws its own picture for the hub's window
    if ($how.kit -and $info.preview) {
        $p = Start-Process "$target\$($info.exe)" "--preview `"$target\$($info.preview)`"" -PassThru
        if (-not $p.WaitForExit(20000)) { $p.Kill() }
        if (-not (Test-Path "$target\$($info.preview)")) { throw "$($info.name) could not draw its preview. If your antivirus stopped it, allow this folder. Otherwise look at $target\error.txt." }
        Remove-Item "$target\error.txt" -ErrorAction SilentlyContinue
    }

    $take = @($info.icon, $info.preview) + @($info.pills | ForEach-Object { $_.preview; $_.icon }) + @($how.include) | Where-Object { $_ } | Select-Object -Unique
    foreach ($f in $take) { if (Test-Path -LiteralPath "$target\$f") { continue }; Copy-Item -LiteralPath "$source\$f" -Destination "$target\$f" }
    Add-LightConfig "$target\$($info.exe)"
    $take = @($take) + "$($info.exe).config" | Select-Object -Unique
    # the finished widget.json also lists what belongs to the package, so that an update knows what to take away
    $files = @('widget.json', $info.exe) + $take
    $info | Add-Member -NotePropertyName changes -NotePropertyValue @(Read-Changes $source $info.version) -Force
    $info | Add-Member -NotePropertyName files -NotePropertyValue $files -Force
    [IO.File]::WriteAllText("$target\widget.json", ($info | ConvertTo-Json -Depth 8 -Compress), (New-Object Text.UTF8Encoding $false))
    return $info
}

function Publish-Package([string]$id) {
    $folder = Join-Path $dist "work\$id"
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
    $info = Build-Widget (Join-Path $src "pills\$id") $folder
    if ($info.id -ne $id) { throw "src\pills\$id\widget.json has the id '$($info.id)'. It has to be the same as the folder's name." }
    New-Item -ItemType Directory -Force $packages | Out-Null
    Get-ChildItem $packages -Filter "$id-*.pill" | Where-Object { $_.Name -match "^$([regex]::Escape($id))-\d" } | Remove-Item
    New-Zip $folder (Join-Path $packages "$id-$($info.version).pill")
    Write-Host ("  {0,-14} {1}" -f $info.name, $info.version)
}

# only its own folder goes, so that several pills can be built side by side
if ($Only) { Publish-Package $Only; Remove-Item "$dist\work\$Only" -Recurse -Force; return }

# this folder is made afresh each time, so it must not hold a copy that somebody uses, with its settings
if (Test-Path "$dist\PillHub\hub.json") { throw "Pill Hub is in use from $dist\PillHub. Quit it, move that folder to its own place, such as Documents, and build again." }
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
$app = Join-Path $dist 'PillHub'
New-Item -ItemType Directory "$app\widgets" -Force | Out-Null
$version = (Get-Content "$src\hub\version.json" -Raw | ConvertFrom-Json).version
[void](Read-Changes "$src\hub" $version)
Write-Host 'Building'
$work = New-Item -ItemType Directory (Join-Path $dist 'work')
$o = @("/out:$app\PillHub.exe", "/win32icon:$src\hub\hub.ico", "/resource:$src\hub\hub.ico,hub.ico", "/resource:$src\hub\window\Theme.xaml,Theme.xaml", "/resource:$src\hub\changes.json,changes.json", "/win32manifest:$src\hub\app.manifest")
foreach ($r in 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.Xaml.dll', 'Microsoft.CSharp.dll', 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll') { $o += "/r:$fw\$r" }
foreach ($c in Get-ChildItem "$src\hub" -Filter *.cs -Recurse) { $o += $c.FullName }
$o += "$src\shared\common\BarMenu.cs", "$src\shared\common\SafeFile.cs", "$src\shared\common\Journal.cs", "/r:$fw\Accessibility.dll"
$o += Get-VersionSource $version 'Pill Hub' $work.FullName 'Your taskbar pills in one place'
Invoke-Compiler $o
Add-LightConfig "$app\PillHub.exe"
Write-Host ("  {0,-14} {1}" -f 'Pill Hub', $version)

foreach ($w in Get-ChildItem "$src\pills" -Directory) {
    Publish-Package $w.Name
    Copy-Item "$dist\work\$($w.Name)" "$app\widgets\$($w.Name)" -Recurse
}

# the ZIP holds one folder, so that extracting it makes no mess
$pack = New-Item -ItemType Directory (Join-Path $dist 'zip')
Copy-Item $app $pack -Recurse
New-Zip $pack.FullName (Join-Path $dist 'PillHub.zip')
Remove-Item $pack -Recurse -Force

if ($NoSetup) {
    Remove-Item "$dist\work" -Recurse -Force
    Write-Host "Ready: $app\PillHub.exe to try. The installer was not made."
    return
}

# The installer is one file with the same contents. It shares its window and its code with the hub.
$inside = "$dist\work\app.zip"
New-Zip $app $inside
$o = @("/out:$dist\PillHub-Setup.exe", "/win32icon:$src\hub\hub.ico", "/resource:$src\hub\hub.ico,hub.ico", "/resource:$src\hub\window\Theme.xaml,Theme.xaml", "/resource:$inside,app.zip", "/win32manifest:$src\hub\app.manifest")
foreach ($r in 'System.Core.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.Xaml.dll', 'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll') { $o += "/r:$fw\$r" }
foreach ($c in 'hub\install\Installed.cs', 'hub\install\SetupWindow.cs', 'hub\core\Model.cs', 'hub\core\Os.cs', 'hub\window\Look.cs', 'hub\updates\Trial.cs', 'installer\Setup.cs', 'shared\common\SafeFile.cs', 'shared\common\Journal.cs') { $o += "$src\$c" }
$o += Get-VersionSource $version 'Pill Hub Setup' $work.FullName 'Installs Pill Hub, your taskbar pills in one place'
Invoke-Compiler $o
Remove-Item "$dist\work" -Recurse -Force
Write-Host "Ready: $dist\PillHub-Setup.exe and $dist\PillHub.zip to share, $app\PillHub.exe to try"
