# Makes the sound of a prayer notice, out of nothing but sine waves. Three to choose from go to try\sounds\, and the
# chosen one is the pill's own: copy it to src\pills\netspeed\chime.wav. Only needed again when the sound should change.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$rate = 22050

# a struck bell or bowl: each part is how many times the note, how loud, and how many seconds until it has faded to a third
function Add-Strike($mix, $at, $note, $loud, $parts) {
    $first = [int]($at * $rate)
    for ($p = 0; $p -lt $parts.Count; $p += 3) {
        $step = 2 * [Math]::PI * $note * $parts[$p] / $rate
        $strength = $loud * $parts[$p + 1]
        $fade = [Math]::Exp(-1 / ($parts[$p + 2] * $rate))
        $now = 1.0
        for ($i = 0; $first + $i -lt $mix.Length -and $now -gt 0.002; $i++) {
            $rise = if ($i -lt 220) { $i / 220 } else { 1 } # ten thousandths of a second, so that it does not click
            $mix[$first + $i] += [Math]::Sin($step * $i) * $strength * $now * $rise
            $now *= $fade
        }
    }
}

function Save-Wave($mix, $file) {
    # a little room around it, then as loud as is polite
    foreach ($echo in @(@(641, 0.22), @(953, 0.16), @(1433, 0.11))) {
        for ($i = $echo[0]; $i -lt $mix.Length; $i++) { $mix[$i] += $mix[$i - $echo[0]] * $echo[1] }
    }
    $most = 0.0
    foreach ($v in $mix) { $most = [Math]::Max($most, [Math]::Abs($v)) }
    $out = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $out
    $w.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $w.Write([int](36 + 2 * $mix.Length)); $w.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
    $w.Write([int]16); $w.Write([int16]1); $w.Write([int16]1); $w.Write([int]$rate); $w.Write([int](2 * $rate)); $w.Write([int16]2); $w.Write([int16]16)
    $w.Write([Text.Encoding]::ASCII.GetBytes('data')); $w.Write([int](2 * $mix.Length))
    $tail = [int](0.25 * $rate) # the end goes quiet, not off
    for ($i = 0; $i -lt $mix.Length; $i++) {
        $left = $mix.Length - 1 - $i
        $soft = if ($left -lt $tail) { $left / $tail } else { 1 }
        $w.Write([int16][Math]::Round($mix[$i] / $most * 0.55 * 32767 * $soft))
    }
    [IO.File]::WriteAllBytes($file, $out.ToArray())
    $w.Dispose()
}

$folder = (New-Item -ItemType Directory -Force "$root\try\sounds").FullName
$bell = 1, 1.0, 1.1, 2.0, 0.32, 0.6, 3.01, 0.12, 0.35, 4.17, 0.06, 0.2

# three soft bells that rise: D, A, and the D above
$mix = New-Object double[] ([int](3.2 * $rate))
Add-Strike $mix 0.00 587.33 0.8 $bell
Add-Strike $mix 0.38 880.00 0.7 $bell
Add-Strike $mix 0.76 1174.66 0.6 $bell
Save-Wave $mix "$folder\bells.wav"

# one deep bowl, whose two nearly equal notes beat slowly against each other
$mix = New-Object double[] ([int](4.0 * $rate))
Add-Strike $mix 0.0 293.66 0.8 @(1, 1.0, 2.2, 1.0027, 0.7, 2.2, 2.71, 0.35, 1.3, 5.19, 0.12, 0.5)
Save-Wave $mix "$folder\bowl.wav"

# two short wooden notes
$mix = New-Object double[] ([int](1.8 * $rate))
$wood = 1, 1.0, 0.45, 3.93, 0.2, 0.07, 9.2, 0.06, 0.03
Add-Strike $mix 0.00 493.88 0.9 $wood
Add-Strike $mix 0.22 659.26 0.9 $wood
Save-Wave $mix "$folder\wood.wav"

Copy-Item "$folder\bells.wav" "$root\src\pills\netspeed\chime.wav" -Force
"Made in $folder; src\pills\netspeed\chime.wav is bells.wav"
