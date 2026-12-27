# Publishes updates and new pills. Everyone who has Pill Hub sees them there and installs them with one click.
# GitHub runs it by itself at each push to main: .github\workflows\publish.yml
#   .\publish.ps1 pulse 1.3.0 "Shows the temperature too"   raise one pill's version, say what is new, and publish
#   .\publish.ps1 hub 1.1.0 "New look"                      the same for Pill Hub itself
#   .\publish.ps1                                           publish everything whose version is higher than online
#   .\publish.ps1 -Remove coffee-timer                      take a pill off the list (people who have it keep it)
#   .\publish.ps1 -LocalFolder C:\somewhere                 write the files there instead, to try it out
param([string]$Id, [string]$Version, [string]$Notes, [string]$Remove, [string]$LocalFolder)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding $false
$source = [IO.File]::ReadAllText("$here\hub\Program.cs")
if ($source -notmatch 'github\.com/([^/"]+/[^/"]+)/releases/download/([^/"]+)/catalog\.json') { throw 'hub\Program.cs does not name the update page.' }
$repo = $Matches[1]; $tag = $Matches[2]

function Read-Json([string]$file) { [IO.File]::ReadAllText($file) | ConvertFrom-Json }
function Get-Number([string]$v) { $n = $null; if ([version]::TryParse($v, [ref]$n)) { New-Object version $n.Major, $n.Minor, ([math]::Max(0, $n.Build)) } }
function Get-Sha([string]$file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }

# Tells whether the source has changed since it was published. The programs cannot tell: each build differs a little.
function Get-SourceSha([string[]]$places) {
    $lines = foreach ($f in $places | ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -File } | Sort-Object FullName) {
        # the version and the notes are not a change in themselves
        if ($f.Name -in 'widget.json', 'version.json') { (([IO.File]::ReadAllText($f.FullName) -replace '"(version|notes)"\s*:\s*"(\\.|[^"\\])*"\s*,?', '') -replace '\s+', '') }
        else { "$($f.Name) $(Get-Sha $f.FullName)" }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return -join ($sha.ComputeHash($utf8.GetBytes($lines -join "`n")) | ForEach-Object { $_.ToString('x2') }) } finally { $sha.Dispose() }
}

$about = 'Download **PillHub-Setup.exe**, open it and click Install. PillHub.zip is the same without installing. The other files are the updates that Pill Hub installs by itself.'

function gh-do { & gh @args; if ($LASTEXITCODE -ne 0) { throw "GitHub refused: gh $($args[0..1] -join ' ')" } }

# ---- the version and what is new ----

if ($Id) {
    $file = if ($Id -eq 'hub') { "$here\hub\version.json" } else { "$here\widgets\$Id\widget.json" }
    if (-not (Test-Path $file)) { throw "There is no pill '$Id'. The pills are: $((Get-ChildItem "$here\widgets" -Directory).Name -join ', '), and hub." }
    $new = Get-Number $Version
    if (-not $new) { throw 'Say the new version too, for example:  .\publish.ps1 pulse 1.3.0 "What is new"' }
    $text = [IO.File]::ReadAllText($file)
    $old = Get-Number (Read-Json $file).version
    if ($new -lt $old) { throw "$Id is already at $old. The new version has to be higher." }
    # only these two values change; the rest of the file keeps its layout
    $q = (ConvertTo-Json $Notes -Compress)
    $text = [regex]::Replace($text, ',?\s*"notes"\s*:\s*"(\\.|[^"\\])*"', '', 'None')
    $text = (New-Object regex '"version"\s*:\s*"[^"]*"').Replace($text, [Text.RegularExpressions.MatchEvaluator] { param($m) "`"version`": `"$Version`", `"notes`": $q" }, 1)
    [void]($text | ConvertFrom-Json) # still sound?
    [IO.File]::WriteAllText($file, $text, $utf8)

    # a version that is also written in the source goes along
    if ($Id -ne 'hub') {
        foreach ($c in Get-ChildItem "$here\widgets\$Id" -Filter *.cs) {
            $code = [IO.File]::ReadAllText($c.FullName)
            $four = '{0}.{1}.{2}.0' -f $new.Major, $new.Minor, $new.Build
            $with = [regex]::Replace($code, '(assembly:\s*Assembly(?:File)?Version\(")[^"]*("\))', "`${1}$four`$2")
            if ($with -ne $code) {
                $bom = [IO.File]::ReadAllBytes($c.FullName)[0] -eq 0xEF
                [IO.File]::WriteAllText($c.FullName, $with, (New-Object Text.UTF8Encoding $bom))
            }
        }
    }
}

# ---- what is online now ----

$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillPublish-' + [guid]::NewGuid().ToString('N')))).FullName
try {
    $online = $null
    if ($LocalFolder) {
        New-Item -ItemType Directory -Force $LocalFolder | Out-Null
        if (Test-Path "$LocalFolder\catalog.json") { $online = Read-Json "$LocalFolder\catalog.json" }
    }
    else {
        if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'GitHub''s command line program (gh) is needed: https://cli.github.com' }
        $ErrorActionPreference = 'Continue'
        $seen = gh repo view $repo --json visibility 2>$null | ConvertFrom-Json
        $ErrorActionPreference = 'Stop'
        if (-not $seen) { throw "github.com/$repo cannot be reached. Look at the connection, and at who is signed in with:  gh auth status" }
        if ($seen.visibility -ne 'PUBLIC') { throw "github.com/$repo is private, so nobody else could download from it. Make it public there first, under Settings." }
        $ErrorActionPreference = 'Continue'
        $assets = gh release view $tag --repo $repo --json assets 2>$null | ConvertFrom-Json
        $ErrorActionPreference = 'Stop'
        if (-not $assets) { gh-do release create $tag --repo $repo --title 'Pill Hub' --notes $about | Out-Null }
        elseif ($assets.assets.name -contains 'catalog.json') {
            # without the list that is there, going on would put a poorer one in its place, so a failure ends it here
            gh-do release download $tag --repo $repo --pattern catalog.json --dir $work
            $online = Read-Json "$work\catalog.json"
            Remove-Item "$work\catalog.json"
        }
    }

    # ---- build, and choose what is new ----

    & "$here\build.ps1"
    $out = New-Item -ItemType Directory (Join-Path $work 'out')
    $pills = [ordered]@{}
    foreach ($o in @($online.widgets)) { if ($o -and $o.id -ne $Remove) { $pills[$o.id] = $o } }
    $upload = @(); $news = @()
    if ($Remove) {
        if (Test-Path "$here\widgets\$Remove") { throw "widgets\$Remove is still here and would be published again. Move that folder away first." }
        $news += "  $Remove is taken off the list"
    }

    foreach ($w in Get-ChildItem "$here\widgets" -Directory) {
        $info = Read-Json "$($w.FullName)\widget.json"
        # the parts that it shares with others belong to it too
        $how = if (Test-Path "$($w.FullName)\build.json") { Read-Json "$($w.FullName)\build.json" }
        $places = @($w.FullName)
        if ($how.sdk) { $places += "$here\sdk\Pill.cs" }
        if ($how.sdk -or $how.bar) { $places += "$here\shared" } else { foreach ($name in $how.shared) { $places += "$here\shared\$name" } }
        $mark = Get-SourceSha $places
        $before = $pills[$info.id]
        if ($before -and (Get-Number $info.version) -le (Get-Number $before.version)) {
            if ($before.source -ne $mark) { Write-Warning "$($info.name) was changed, but its version is still $($info.version), so it is not published. Publish it with:  .\publish.ps1 $($info.id) <new version> `"What is new`"" }
            continue
        }
        $file = "$($info.id)-$($info.version).pill"
        $package = "$here\dist\packages\$file"
        Copy-Item $package $out
        $upload += $file
        $offer = [ordered]@{ id = $info.id; name = $info.name; description = $info.description; version = $info.version; url = $file; sha256 = Get-Sha $package; size = (Get-Item $package).Length; notes = "$($info.notes)"; source = $mark }
        if ($info.minHub) { $offer.minHub = $info.minHub }
        if ($info.icon) { $offer.icon = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$($w.FullName)\$($info.icon)")) }
        $pills[$info.id] = [pscustomobject]$offer
        $news += "  $($info.name) $($info.version)$(if (-not $before) { ' (new)' })"
    }

    $own = Read-Json "$here\hub\version.json"
    $hub = $online.hub
    $mark = Get-SourceSha @("$here\hub", "$here\setup")
    if (-not $hub -or (Get-Number $own.version) -gt (Get-Number $hub.version)) {
        $file = "PillHub-$($own.version).exe"
        Copy-Item "$here\dist\PillHub\PillHub.exe" "$out\$file"
        # the installer only changes together with the hub: Windows trusts a file more the longer people have downloaded it
        Copy-Item "$here\dist\PillHub-Setup.exe" $out
        $upload += $file, 'PillHub-Setup.exe'
        $hub = [ordered]@{ version = $own.version; url = $file; sha256 = Get-Sha "$out\$file"; size = (Get-Item "$out\$file").Length; notes = "$($own.notes)"; source = $mark }
        $news += "  Pill Hub $($own.version)"
    }
    elseif ($hub.source -ne $mark) { Write-Warning "Pill Hub itself was changed, but its version is still $($own.version), so it is not published. Publish it with:  .\publish.ps1 hub <new version> `"What is new`"" }

    if (-not $news) { Write-Host 'Nothing new to publish.'; return }

    # ---- send: first the packages and the installer, then the ZIP, and last the list that points to them ----

    Copy-Item "$here\dist\PillHub.zip" $out
    $list = [ordered]@{ hub = $hub; widgets = @($pills.Values) }
    [IO.File]::WriteAllText("$out\catalog.json", ($list | ConvertTo-Json -Depth 6), $utf8)
    foreach ($file in $upload + 'PillHub.zip' + 'catalog.json') {
        if ($LocalFolder) { Copy-Item "$out\$file" $LocalFolder -Force }
        else { gh-do release upload $tag "$out\$file" --repo $repo --clobber | Out-Null }
    }
    Write-Host 'Published:'
    $news | ForEach-Object { Write-Host $_ }
    if (-not $LocalFolder) {
        Write-Host "People see it in Pill Hub within 6 hours, or at once with Check now."
        Write-Host "To install Pill Hub: https://github.com/$repo/releases/download/$tag/PillHub-Setup.exe"
        gh-do release edit $tag --repo $repo --notes $about | Out-Null
    }
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
