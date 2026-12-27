// Runs a command on a hidden desktop and gives back its exit code, so that a test shows nothing and meets none of the
// user's own windows and pills:   Desk.exe <seconds> <command line>
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

static class Desk
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup { public int Size; public string R, Desktop, Title; public int X, Y, W, H, CX, CY, Fill, Flags; public short Show, R2; public IntPtr R3, In, Out, Err; }
    struct Started { public IntPtr Process, Thread; public int Id, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr c);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string exe, StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string folder, ref Startup s, out Started p);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);

    static int Main(string[] args)
    {
        string name = "PillHubDesk" + Process.GetCurrentProcess().Id;
        if (CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero) == IntPtr.Zero) { Console.WriteLine("FAIL  no hidden desktop"); return 99; }
        var line = new StringBuilder();
        for (int i = 1; i < args.Length; i++) line.Append(i > 1 ? " " : "").Append(args[i].IndexOf(' ') >= 0 ? "\"" + args[i] + "\"" : args[i]);
        var s = new Startup { Desktop = name, Flags = 0x100, In = GetStdHandle(-10), Out = GetStdHandle(-11), Err = GetStdHandle(-12) };
        s.Size = Marshal.SizeOf(typeof(Startup));
        Started p;
        if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref s, out p)) { Console.WriteLine("FAIL  not started: " + Marshal.GetLastWin32Error()); return 98; }
        if (WaitForSingleObject(p.Process, uint.Parse(args[0]) * 1000) != 0) { TerminateProcess(p.Process, 97); Console.WriteLine("FAIL  not finished after " + args[0] + " seconds"); }
        int code;
        GetExitCodeProcess(p.Process, out code);
        return code;
    }
}
