# PhoneSend's own tests, against a pretend Telegram and on hidden desktops. Build first with build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$work = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PhoneSendTests-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
$code = 1
try {
    Copy-Item "$root\dist\PillHub\widgets\phonesend\PhoneSend.exe" $work
    & $csc /nologo /target:exe /codepage:65001 /utf8output /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "/r:$work\PhoneSend.exe" "/win32manifest:$root\src\pills\phonesend\app.manifest" "/out:$work\PhoneSendTests.exe" "$PSScriptRoot\Tests.cs"
    if ($LASTEXITCODE -eq 0) { & "$work\PhoneSendTests.exe"; $code = $LASTEXITCODE }
} finally { Start-Sleep 1; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
