# Publishes updates and new pills. Everyone who has Pill Hub sees them there and installs them with one click.
# GitHub runs it by itself at each push to main: .github\workflows\publish.yml
#   .\publish.ps1 pulse 1.3.0 "Shows the temperature too"   raise one pill's version, say what is new, and publish
#   .\publish.ps1 hub 1.1.0 "New look"                      the same for Pill Hub itself
#   .\publish.ps1 pulse 1.3.0 "Warmer" -New "A clock", "A sound" -Fixed "It stopped after sleep"      with a list for the users
#   .\publish.ps1                                           publish everything whose version is higher than online
#   .\publish.ps1 -Remove coffee-timer                      take a pill off the list (people who have it keep it)
#   .\publish.ps1 -LocalFolder C:\somewhere                 write the files there instead, to try it out
#
# The users read what is new and what is fixed in src\hub\changes.json or in the changes.json of the pill. A version that says
# nothing there is not built. The one sentence with the version, "notes", stands on the small card.
#
# Step by step: write  "share": 10  or  "early": true  beside the version in version.json or widget.json, and the new version
# goes to 10 of 100 installations, or only to those who want previews. Then, without building anything:
#   .\publish.ps1 -Reach hub -Share 50                      now to 50 of 100. With 100 it is the version for everybody
#   .\publish.ps1 -Pause hub                                offer it to nobody, at once. Who has it keeps it
#   .\publish.ps1 -Resume hub                               go on where it was
#   .\publish.ps1 -State                                    who is offered what
param([string]$Id, [string]$Version, [string]$Notes, [string[]]$New, [string[]]$Fixed, [string]$Remove, [string]$LocalFolder, [string]$Reach, [ValidateRange(0, 100)][int]$Share = -1, [string]$Pause, [string]$Resume, [switch]$State)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding $false
$source = [IO.File]::ReadAllText("$here\src\hub\core\Program.cs")
if ($source -notmatch 'github\.com/([^/"]+/[^/"]+)/releases/download/([^/"]+)/catalog\.json') { throw 'src\hub\core\Program.cs does not name the update page.' }
$repo = $Matches[1]; $tag = $Matches[2]

function Read-Json([string]$file) { [IO.File]::ReadAllText($file) | ConvertFrom-Json }
function Get-Number([string]$v) { $n = $null; if ([version]::TryParse($v, [ref]$n)) { New-Object version $n.Major, $n.Minor, ([math]::Max(0, $n.Build)) } }
function Get-Sha([string]$file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }

# what this version and some before it brought: somebody may have missed a few
function Get-Changes([string]$folder, [string]$version) {
    @((Read-Json "$folder\changes.json").changes | Where-Object { (Get-Number $_.version) -le (Get-Number $version) } | Sort-Object { Get-Number $_.version } -Descending | Select-Object -First 8)
}

# Tells whether the source has changed since it was published. The programs cannot tell: each build differs a little.
function Get-SourceSha([string[]]$places) {
    $lines = foreach ($f in $places | ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -File } | Sort-Object FullName) {
        # the version and what is said about it are not a change in themselves
        if ($f.Name -eq 'changes.json') { continue }
        if ($f.Name -in 'widget.json', 'version.json') { (([IO.File]::ReadAllText($f.FullName) -replace '"(version|notes)"\s*:\s*"(\\.|[^"\\])*"\s*,?', '' -replace '"(share|early)"\s*:\s*\w+\s*,?', '') -replace '\s+', '') }
        else { "$($f.Name) $(Get-Sha $f.FullName)" }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return -join ($sha.ComputeHash($utf8.GetBytes($lines -join "`n")) | ForEach-Object { $_.ToString('x2') }) } finally { $sha.Dispose() }
}

$about = 'Download **PillHub-Setup.exe**, open it and click Install. PillHub.zip is the same without installing. The other files are the updates that Pill Hub installs by itself.'

# The list has two parts: what everybody is offered, and under "next" the versions that are not for everybody (yet). A hub up to
# 1.5.2 does not know "next", so it only ever sees the first part.
function Get-Entry($list, [string]$id) { if ($list) { if ($id -eq 'hub') { $list.hub } else { @($list.widgets) | Where-Object { $_ -and $_.id -eq $id } } } }
function New-List($list) {
    $new = @{ hub = $list.hub; widgets = [ordered]@{} }
    foreach ($o in @($list.widgets)) { if ($o) { $new.widgets[$o.id] = $o } }
    $new
}
function Set-Entry($part, [string]$id, $entry) {
    if ($id -eq 'hub') { $part.hub = $entry } elseif ($entry) { $part.widgets[$id] = $entry } else { $part.widgets.Remove($id) }
}
function Set-Field($entry, [string]$name, $value) {
    if ($entry -is [Collections.IDictionary]) { $entry.Remove($name); if ($null -ne $value) { $entry[$name] = $value } }
    else { $entry.PSObject.Properties.Remove($name); if ($null -ne $value) { $entry | Add-Member $name $value } }
}
function Get-ListText($all, $next) {
    $list = [ordered]@{ hub = $all.hub; widgets = @($all.widgets.Values) }
    if ($next.hub -or $next.widgets.Count) { $list.next = [ordered]@{ widgets = @($next.widgets.Values) }; if ($next.hub) { $list.next.hub = $next.hub } }
    $list | ConvertTo-Json -Depth 8
}
function Get-Who($entry) {
    if ($entry.paused) { 'paused: nobody' }
    else { "$(if ($null -ne $entry.share) { "$($entry.share) of 100" } else { 'all' })$(if ($entry.preview) { ' who want previews' })" }
}

function gh-do { & gh @args; if ($LASTEXITCODE -ne 0) { throw "GitHub refused: gh $($args[0..1] -join ' ')" } }

# ---- the version and what is new ----

if ($Id) {
    $file = if ($Id -eq 'hub') { "$here\src\hub\version.json" } else { "$here\src\pills\$Id\widget.json" }
    if (-not (Test-Path $file)) { throw "There is no pill '$Id'. The pills are: $((Get-ChildItem "$here\src\pills" -Directory).Name -join ', '), and hub." }
    $number = Get-Number $Version
    if (-not $number) { throw 'Say the new version too, for example:  .\publish.ps1 pulse 1.3.0 "What is new"' }
    $text = [IO.File]::ReadAllText($file)
    $old = Get-Number (Read-Json $file).version
    if ($number -lt $old) { throw "$Id is already at $old. The new version has to be higher." }
    # only these two values change; the rest of the file keeps its layout
    $q = (ConvertTo-Json $Notes -Compress)
    $text = [regex]::Replace($text, ',?\s*"notes"\s*:\s*"(\\.|[^"\\])*"', '', 'None')
    $text = (New-Object regex '"version"\s*:\s*"[^"]*"').Replace($text, [Text.RegularExpressions.MatchEvaluator] { param($m) "`"version`": `"$Version`", `"notes`": $q" }, 1)
    [void]($text | ConvertFrom-Json) # still sound?
    [IO.File]::WriteAllText($file, $text, $utf8)

    # what the users read; an entry that is there already stays as it was written
    $list = Join-Path (Split-Path $file) 'changes.json'
    if (-not (Test-Path $list)) { [IO.File]::WriteAllText($list, "{ `"changes`": [`n] }`n", $utf8) }
    if (-not @((Read-Json $list).changes | Where-Object { $_.version -eq $Version })) {
        if (-not $New -and -not $Fixed) { $New = @($Notes | Where-Object { $_ }) }
        $entry = "  { `"version`": `"$Version`", `"day`": `"$(Get-Date -Format 'yyyy-MM-dd')`""
        foreach ($part in @('new', $New), @('fixed', $Fixed)) { if ($part[1]) { $entry += ",`n    `"$($part[0])`": [`n$(@($part[1] | ForEach-Object { '      ' + (ConvertTo-Json $_ -Compress) }) -join ",`n") ]" } }
        $text = [IO.File]::ReadAllText($list)
        $first = [regex]::Match($text, '"changes"\s*:\s*\[').Index + [regex]::Match($text, '"changes"\s*:\s*\[').Length
        $rest = $text.Substring($first).TrimStart()
        $text = $text.Substring(0, $first) + "`n$entry }" + $(if ($rest.StartsWith(']')) { "`n" } else { ",`n  " }) + $rest
        [void]($text | ConvertFrom-Json)
        [IO.File]::WriteAllText($list, $text, $utf8)
    }

    # a version that is also written in the source goes along
    if ($Id -ne 'hub') {
        foreach ($c in Get-ChildItem "$here\src\pills\$Id" -Filter *.cs -Recurse) {
            $code = [IO.File]::ReadAllText($c.FullName)
            $four = '{0}.{1}.{2}.0' -f $number.Major, $number.Minor, $number.Build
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

    $all = New-List $online; $next = New-List $online.next

    # ---- who gets it, without a new version ----

    $change = $Reach + $Pause + $Resume
    if ($State -or $change) {
        if (-not $online) { throw 'Nothing is published yet.' }
        if ($change) {
            if (@($Reach, $Pause, $Resume | Where-Object { $_ }).Count -ne 1) { throw 'One at a time: -Reach, -Pause or -Resume.' }
            if ($Reach -and $Share -lt 0) { throw "Say to how many of 100 too, for example:  .\publish.ps1 -Reach $Reach -Share 50" }
            $entry = Get-Entry $online.next $change
            if (-not $entry -and $Pause) { $entry = Get-Entry $online $change; Set-Entry $all $change $null } # so that hubs up to 1.5.2 do not see it either
            if (-not $entry) { throw "There is no version of '$change' $(if ($Pause) { 'in the list' } else { 'that is not already for everybody' }). See:  .\publish.ps1 -State" }
            if ($Pause) { Set-Field $entry 'paused' $true }
            else {
                Set-Field $entry 'paused' $null
                if ($Reach) { Set-Field $entry 'preview' $null; Set-Field $entry 'share' $(if ($Share -lt 100) { $Share }) }
            }
            $forAll = -not $entry.paused -and -not $entry.preview -and $null -eq $entry.share
            Set-Entry $next $change $(if (-not $forAll) { $entry })
            if ($forAll) { Set-Entry $all $change $entry }
            [IO.File]::WriteAllText("$work\catalog.json", (Get-ListText $all $next), $utf8)
            if ($LocalFolder) { Copy-Item "$work\catalog.json" $LocalFolder -Force } else { gh-do release upload $tag "$work\catalog.json" --repo $repo --clobber | Out-Null }
        }
        foreach ($part in $all, $next) {
            if ($part.hub) { '  {0,-14} {1,-9} {2}' -f 'Pill Hub', $part.hub.version, (Get-Who $part.hub) }
            foreach ($o in $part.widgets.Values) { '  {0,-14} {1,-9} {2}' -f $o.name, $o.version, (Get-Who $o) }
        }
        return
    }

    # ---- build, and choose what is new ----

    & "$here\build.ps1"
    $out = New-Item -ItemType Directory (Join-Path $work 'out')
    $upload = @(); $news = @()
    if ($Remove) {
        if (Test-Path "$here\src\pills\$Remove") { throw "src\pills\$Remove is still here and would be published again. Move that folder away first." }
        Set-Entry $all $Remove $null; Set-Entry $next $Remove $null
        $news += "  $Remove is taken off the list"
    }

    # the highest version that anybody is offered: one that only some have must not be published again to all
    function Get-Newest([string]$id) {
        $a = Get-Entry $online $id; $b = Get-Entry $online.next $id
        if ($a -and $b) { if ((Get-Number $a.version) -ge (Get-Number $b.version)) { $a } else { $b } } elseif ($a) { $a } else { $b }
    }
    function Add-Offer([string]$id, $offer, $info) {
        if ($null -ne $info.share -and $info.share -lt 100) { $offer.share = [int]$info.share }
        if ($info.early -eq $true) { $offer.preview = $true } # "preview" in widget.json is the picture of the pill
        if ($null -ne $offer.share -or $offer.preview) { Set-Entry $next $id $offer }
        else { Set-Entry $all $id $offer; Set-Entry $next $id $null }
    }

    foreach ($w in Get-ChildItem "$here\src\pills" -Directory) {
        $info = Read-Json "$($w.FullName)\widget.json"
        # the parts that it shares with others belong to it too
        $how = if (Test-Path "$($w.FullName)\build.json") { Read-Json "$($w.FullName)\build.json" }
        $places = @($w.FullName)
        if ($how.kit) { $places += "$here\src\pill-kit\Pill.cs" }
        if ($how.kit -or $how.bar) { $places += "$here\src\shared" } else { foreach ($name in $how.shared) { $places += "$here\src\shared\$name" } }
        $mark = Get-SourceSha $places
        $before = Get-Newest $info.id
        if ($before -and (Get-Number $info.version) -le (Get-Number $before.version)) {
            Set-Field $before 'changes' @(Get-Changes $w.FullName $before.version) # for those who have it from before the lists came
            if ($before.source -ne $mark) { Write-Warning "$($info.name) was changed, but its version is still $($info.version), so it is not published. Publish it with:  .\publish.ps1 $($info.id) <new version> `"What is new`"" }
            continue
        }
        $file = "$($info.id)-$($info.version).pill"
        $package = "$here\dist\packages\$file"
        Copy-Item $package $out
        $upload += $file
        $offer = [ordered]@{ id = $info.id; name = $info.name; description = $info.description; version = $info.version; url = $file; sha256 = Get-Sha $package; size = (Get-Item $package).Length; notes = "$($info.notes)"; changes = @(Get-Changes "$($w.FullName)" $info.version); source = $mark }
        if ($info.minHub) { $offer.minHub = $info.minHub }
        if ($info.icon) { $offer.icon = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$($w.FullName)\$($info.icon)")) }
        Add-Offer $info.id $offer $info
        $news += "  $($info.name) $($info.version)$(if (-not $before) { ' (new)' }), for $(Get-Who $offer)"
    }

    $own = Read-Json "$here\src\hub\version.json"
    $hub = Get-Newest 'hub'
    $mark = Get-SourceSha @("$here\src\hub", "$here\src\installer")
    if (-not $hub -or (Get-Number $own.version) -gt (Get-Number $hub.version)) {
        $file = "PillHub-$($own.version).exe"
        Copy-Item "$here\dist\PillHub\PillHub.exe" "$out\$file"
        # the installer only changes together with the hub: Windows trusts a file more the longer people have downloaded it
        Copy-Item "$here\dist\PillHub-Setup.exe" $out
        $upload += $file, 'PillHub-Setup.exe'
        $hub = [ordered]@{ version = $own.version; url = $file; sha256 = Get-Sha "$out\$file"; size = (Get-Item "$out\$file").Length; notes = "$($own.notes)"; changes = @(Get-Changes "$here\src\hub" $own.version); source = $mark }
        Add-Offer 'hub' $hub $own
        $news += "  Pill Hub $($own.version), for $(Get-Who $hub)"
    }
    elseif ($hub.source -ne $mark) { Write-Warning "Pill Hub itself was changed, but its version is still $($own.version), so it is not published. Publish it with:  .\publish.ps1 hub <new version> `"What is new`"" }

    if (-not $news) { Write-Host 'Nothing new to publish.'; return }

    # ---- send: first the packages and the installer, then the ZIP, and last the list that points to them ----

    Copy-Item "$here\dist\PillHub.zip" $out
    [IO.File]::WriteAllText("$out\catalog.json", (Get-ListText $all $next), $utf8)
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
