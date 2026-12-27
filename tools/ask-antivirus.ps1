# Asks the antivirus of this PC about every program that people download, in the two ways that Windows has for it:
# as a browser does when a download is complete, and by its contents. Changes nothing, and works on copies in Temp.
#   .\tools\ask-antivirus.ps1            what build.ps1 made
#   .\tools\ask-antivirus.ps1 <files>    other files, such as fresh downloads
param([string[]]$Files)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Files) { $Files = @("$root\dist\PillHub-Setup.exe", "$root\dist\PillHub.zip") + @(Get-ChildItem "$root\dist\PillHub" -Recurse -Filter *.exe | ForEach-Object { $_.FullName }) + @(Get-ChildItem "$root\dist\packages" | ForEach-Object { $_.FullName }) }
Add-Type @'
using System; using System.IO; using System.Runtime.InteropServices;
public static class Ask {
  [ComImport, Guid("4125dd96-e03a-4103-8f70-e0597d803b9c")] class AttachmentServices { }
  [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("73db1241-1e85-4581-8e4f-a81e1d0f8c57")]
  interface IAttachmentExecute {
    void SetClientTitle([MarshalAs(UnmanagedType.LPWStr)] string s); void SetClientGuid(ref Guid g);
    void SetLocalPath([MarshalAs(UnmanagedType.LPWStr)] string s); void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string s);
    void SetSource([MarshalAs(UnmanagedType.LPWStr)] string s); void SetReferrer([MarshalAs(UnmanagedType.LPWStr)] string s);
    [PreserveSig] int CheckPolicy(); [PreserveSig] int Prompt(IntPtr h, int p, out int a); [PreserveSig] int Save();
    [PreserveSig] int Execute(IntPtr h, [MarshalAs(UnmanagedType.LPWStr)] string v, out IntPtr p); [PreserveSig] int SaveWithUI(IntPtr h); [PreserveSig] int ClearClientState(); }
  public static int Download(string file, string from) {
    var a = (IAttachmentExecute)new AttachmentServices(); var g = Guid.NewGuid();
    a.SetClientGuid(ref g); a.SetSource(from); a.SetLocalPath(file); int r = a.Save(); Marshal.ReleaseComObject(a); return r; }
  [DllImport("amsi.dll", CharSet = CharSet.Unicode)] static extern int AmsiInitialize(string app, out IntPtr c);
  [DllImport("amsi.dll", CharSet = CharSet.Unicode)] static extern int AmsiScanBuffer(IntPtr c, byte[] b, uint n, string name, IntPtr s, out int r);
  [DllImport("amsi.dll")] static extern void AmsiUninitialize(IntPtr c);
  public static string Contents(string file) {
    IntPtr c; int h = AmsiInitialize("PillHub check", out c); if (h != 0) return "no answer (" + h.ToString("X8") + ")";
    try { var b = File.ReadAllBytes(file); int r; h = AmsiScanBuffer(c, b, (uint)b.Length, Path.GetFileName(file), IntPtr.Zero, out r);
      return h != 0 ? "no answer (" + h.ToString("X8") + ")" : r >= 32768 ? "FLAGGED" : r >= 16384 ? "blocked by a rule" : "clean"; } finally { AmsiUninitialize(c); } }
}
'@
"Antivirus: " + ((Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct | ForEach-Object { "$($_.displayName) $(if (($_.productState -band 0xF000) -eq 0x1000) { 'on' } else { 'off' })" }) -join ', ')
"Asked by contents: " + ((Get-ChildItem HKLM:\SOFTWARE\Microsoft\AMSI\Providers | ForEach-Object { (Get-ItemProperty "HKLM:\SOFTWARE\Classes\CLSID\$($_.PSChildName)" -ErrorAction SilentlyContinue).'(default)' }) -join ', ')
$t = (New-Item -ItemType Directory (Join-Path $env:TEMP ('PillAsk-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))).FullName
$bad = 0
try {
    foreach ($f in $Files) {
        $copy = Join-Path $t ([IO.Path]::GetFileName($f)); Copy-Item -LiteralPath $f $copy
        $sum = (Get-FileHash $copy).Hash
        $said = [Ask]::Download($copy, 'https://github.com/asser865/PillHub/releases/download/store/' + [IO.Path]::GetFileName($f))
        $there = (Test-Path -LiteralPath $copy) -and (Get-FileHash $copy).Hash -eq $sum
        $asDownload = if ($said -ge 0 -and $there) { 'clean' } else { 'FLAGGED ({0:X8})' -f $said }
        $contents = if ($there) { [Ask]::Contents($copy) } else { '-' }
        if ($asDownload -ne 'clean' -or $contents -ne 'clean') { $bad++ }
        '{0,-26} as a download: {1,-10} by contents: {2}' -f [IO.Path]::GetFileName($f), $asDownload, $contents
    }
    Start-Sleep 3 # one that looks later would have taken them by now
    if (@(Get-ChildItem $t).Count -ne $Files.Count) { $bad++; 'Some of the copies were taken away afterwards.' }
} finally { Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue }
if ($bad) { "$bad of $($Files.Count) not clean"; exit 1 } else { "All $($Files.Count) clean" }
