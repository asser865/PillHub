# For tests with real programs: runs the rest of a script on a hidden desktop, and finds windows there.
# There a process has no "main window" that can be trusted, so windows are found by their title.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
function Invoke-Hidden([string]$script, [int]$seconds, [string[]]$more) {
    $exe = Join-Path $env:TEMP ('PillHubDesk-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.exe')
    try {
        & $csc /nologo /target:exe "/out:$exe" "$PSScriptRoot\Desk.cs" | Out-Host
        & $exe $seconds powershell -NoProfile -ExecutionPolicy Bypass -File $script -Hidden @more | Out-Host
        $LASTEXITCODE
    } finally { Start-Sleep -Milliseconds 300; Remove-Item $exe -Force -ErrorAction SilentlyContinue }
}
Add-Type @'
using System; using System.Text; using System.Runtime.InteropServices;
public static class Windows {
  delegate bool Each(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int p);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr a, IntPtr b);
  // the window of a process with this title; with "" the one that has any
  public static IntPtr Of(int process, string title) {
    var found = IntPtr.Zero;
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      int p; GetWindowThreadProcessId(h, out p);
      if (p != process || !IsWindowVisible(h)) return true;
      var b = new StringBuilder(200); GetWindowText(h, b, 200);
      if (title == "" ? b.Length > 0 : b.ToString() == title) found = h;
      return true; }, IntPtr.Zero);
    return found; }
  public static void Close(IntPtr h) { PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); } }
'@
