// What Pill Hub asks of Windows itself: which programs run from where, following them, and closing them politely.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class Os
{
    delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder name, ref int size);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    public static string PathOf(int id)
    {
        IntPtr h = OpenProcess(0x1000, false, id); // limited information: also allowed for programs with more rights
        if (h == IntPtr.Zero) return null;
        try
        {
            var name = new StringBuilder(2048);
            int size = name.Capacity;
            return QueryFullProcessImageName(h, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    // Do both lead to the same file? What is no path at all leads nowhere.
    public static bool Same(string a, string b)
    {
        if (a == null || b == null) return false;
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }

    // the polite ways a pill knows, besides the event that the hub gives it
    public static void AskToClose(Manifest m, string exe)
    {
        if (m.QuitWindow != null) CloseWindows(m.QuitWindow, exe);
        if (m.QuitArgs == null || !File.Exists(exe)) return;
        try { using (Process.Start(new ProcessStartInfo(exe, m.QuitArgs) { UseShellExecute = false })) { } }
        catch (System.ComponentModel.Win32Exception e) { Log.Write(e); }
    }

    // running programs with this name, the oldest first: a pill may start helpers of its own
    public static List<KeyValuePair<int, string>> Running(string name)
    {
        var found = new List<KeyValuePair<DateTime, KeyValuePair<int, string>>>();
        foreach (var p in Process.GetProcessesByName(name))
            using (p)
            {
                string path = PathOf(p.Id);
                if (path == null) continue;
                DateTime since;
                try { since = p.StartTime; }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { since = DateTime.MaxValue; }
                found.Add(new KeyValuePair<DateTime, KeyValuePair<int, string>>(since, new KeyValuePair<int, string>(p.Id, path)));
            }
        found.Sort(delegate(KeyValuePair<DateTime, KeyValuePair<int, string>> a, KeyValuePair<DateTime, KeyValuePair<int, string>> b) { return a.Key.CompareTo(b.Key); });
        return found.ConvertAll(delegate(KeyValuePair<DateTime, KeyValuePair<int, string>> f) { return f.Value; });
    }

    public static int Find(string exe)
    {
        foreach (var p in Running(Path.GetFileNameWithoutExtension(exe)))
            if (Same(p.Value, exe)) return p.Key;
        return 0;
    }

    // asks the windows with this class and title to close, wherever they are: a pill can sit inside the taskbar
    public static void CloseWindows(string classAndTitle, string exe)
    {
        var wanted = classAndTitle.Split('|');
        EnumProc look = delegate(IntPtr h, IntPtr l)
        {
            var text = new StringBuilder(256);
            GetClassName(h, text, text.Capacity);
            if (text.ToString() != wanted[0]) return true;
            text.Length = 0;
            GetWindowText(h, text, text.Capacity);
            if (wanted.Length > 1 && text.ToString() != wanted[1]) return true;
            int pid;
            GetWindowThreadProcessId(h, out pid);
            if (Same(PathOf(pid), exe)) PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
            return true;
        };
        EnumWindows(look, IntPtr.Zero);
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero) EnumChildWindows(tray, look, IntPtr.Zero);
        GC.KeepAlive(look);
    }

    // A process the hub follows, whether it started it itself or found it running.
    public sealed class Watched : IDisposable
    {
        IntPtr h;
        public readonly int Id;
        Watched(IntPtr h, int id) { this.h = h; Id = id; }

        public static Watched Open(int id)
        {
            IntPtr h = id == 0 ? IntPtr.Zero : OpenProcess(0x1000 | 0x100000 | 0x1, false, id); // look, wait, end
            return h == IntPtr.Zero ? null : new Watched(h, id);
        }

        public bool Ended(int ms) { return WaitForSingleObject(h, (uint)ms) == 0; }
        public int Code { get { int c; return GetExitCodeProcess(h, out c) ? c : -1; } }
        public void Kill() { TerminateProcess(h, 1); }
        public void Dispose() { if (h != IntPtr.Zero) CloseHandle(h); h = IntPtr.Zero; }
    }
}
