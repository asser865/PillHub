// Runs the real pills on a hidden desktop with a pretend Windows 10 taskbar, and moves them with mouse messages.
// Nothing of it can be seen, and the user's own taskbar and pills are not touched.
//   Live.exe <folder with the pills> <folder to work in>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Live
{
    struct Box { public int Left, Top, Right, Bottom; public override string ToString() { return Left + "-" + Right; } }
    struct Msg { public IntPtr W; public uint M; public IntPtr A, B; public uint T; public int X, Y; }
    delegate IntPtr Proc(IntPtr w, uint m, IntPtr a, IntPtr b);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Kind { public uint Style; public Proc Proc; public int A, B; public IntPtr Instance, Icon, Cursor, Back; public string Menu, Name; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup { public int Size; public string R, Desktop, Title; public int X, Y, W, H, CX, CY, Fill, Flags; public short Show, R2; public IntPtr R3, In, Out, Err; }
    struct Started { public IntPtr Process, Thread; public int Id, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr c);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref Kind k);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string c, string t, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProcW(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMessageW(out Msg m, IntPtr w, uint a, uint b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessageW(ref Msg m);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Box b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr w, string n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr w, string n, IntPtr v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr w, uint m, IntPtr a, IntPtr b, uint f, uint ms, out IntPtr r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string exe, StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string folder, ref Startup s, out Started p);

    static int bad, done;
    static void Check(bool ok, string what)
    {
        done++;
        if (!ok) bad++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (ok ? "" : "   " + All()));
    }

    static string desktop;
    static IntPtr bar, clock, band, list, strip;
    static int width, high = 50, top;
    static volatile int buttons;
    static int usual; // where the buttons of the open apps end
    static readonly Proc proc = Hear;
    static volatile int barMenus; // how often the taskbar would have opened its own menu
    static IntPtr Hear(IntPtr w, uint m, IntPtr a, IntPtr b)
    {
        if (m == 0x7B && w == bar) { barMenus++; return IntPtr.Zero; }
        return DefWindowProcW(w, m, a, b);
    }
    static readonly Dictionary<string, Process> running = new Dictionary<string, Process>();
    static readonly string[] titles = { "NetSpeedPill", "NetSpeedPill prayers", "PulsePill", "Test one", "Test two" };

    static IntPtr Window(string kind, IntPtr parent, int x, int y, int w, int h)
    {
        var k = new Kind { Proc = proc, Name = kind };
        RegisterClassW(ref k);
        return CreateWindowExW(parent == IntPtr.Zero ? 0x88u : 0, kind, "", (parent == IntPtr.Zero ? 0x80000000u : 0x44000000u) | 0x10000000, x, y, w, h, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    // like the bar of this kind of PC: Start, an empty toolbar that pushes the apps to the middle, the apps, the clock
    static void RunBar(IntPtr desk, ManualResetEvent ready)
    {
        SetThreadDesktop(desk);
        bar = Window("Shell_TrayWnd", IntPtr.Zero, 0, top, width, high);
        Window("Start", bar, 0, 0, 48, high);
        clock = Window("TrayNotifyWnd", bar, width - 305, 0, 305, high);
        strip = Window("ReBarWindow32", bar, 48, 0, width - 305 - 48, high);
        Window("ToolbarWindow32", strip, 2, 0, 550, high);
        band = Window("MSTaskSwWClass", strip, 560, 0, width - 305 - 48 - 560, high);
        list = Window("MSTaskListWClass", band, 0, 0, 900, high);
        ready.Set();
        Msg m;
        while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref m);
    }

    // the pills take the end of the app buttons from here instead of asking Explorer
    static void TellButtons()
    {
        while (true)
        {
            SetProp(band, "PillHub.Buttons", new IntPtr(buttons + (1 << 24)));
            SetProp(band, "PillHub.ReadAt", new IntPtr((Environment.TickCount & 0xFFFFFF) + (1 << 24)));
            Thread.Sleep(50);
        }
    }

    // ---- the Rusty Files dock: islands at both ends of the lower edge, and nothing in between ----

    // in a program of its own with the dock's name, for pills also look at whose windows they are
    static void RunDock(int h)
    {
        int bottom = top + high;
        Window("GPUI::Window", IntPtr.Zero, 0, bottom - h, 420, h);
        Window("GPUI::Window", IntPtr.Zero, width - 420, bottom - h, 420, h);
        Msg m;
        while (GetMessageW(out m, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref m);
    }

    static bool Between()
    {
        var all = new List<Box>();
        foreach (var t in titles) { var b = At(t); if (b.Left < 410 || b.Right > width - 410 || b.Top < top + high - 100) return false; all.Add(b); }
        for (int i = 0; i < all.Count; i++) for (int j = 0; j < i; j++) if (all[i].Left < all[j].Right && all[j].Left < all[i].Right) return false;
        return true;
    }

    static void Dock(float scale)
    {
        string self = System.Reflection.Assembly.GetExecutingAssembly().Location, exe = Path.Combine(Path.GetDirectoryName(self), "rustyfiles.exe"), other = Path.Combine(Path.GetDirectoryName(self), "OtherEditor.exe");
        File.Copy(self, exe, true);
        File.Copy(self, other, true);
        int h = (int)(64 * scale);
        var before = Places();
        Start(other, "dock " + h);
        Check(Wait(delegate { return FindWindowEx(IntPtr.Zero, IntPtr.Zero, "GPUI::Window", null) != IntPtr.Zero; }) && !Wait(delegate { return !Same(before); }, 4000),
            "windows of another program that look like the dock's move no pill");
        Kill(other);
        Start(exe, "dock " + h);
        Check(Wait(Between, 8000), "all pills go over to the dock of Rusty Files, between its islands");
        Thread.Sleep(1500);
        Console.WriteLine("      " + All());
        Drag("PulsePill", 700);
        Check(Between() && Math.Abs(At("PulsePill").Left - 700) < 40, "there one can be dragged too");
        Lock("PulsePill", true);
        int home = At("PulsePill").Left;
        Drag("PulsePill", 900);
        Check(At("PulsePill").Left == home, "and locked");
        Drag("Test one", home + 30);
        Check(At("PulsePill").Left == home && Between(), "another one that is dropped on it goes beside it");
        IntPtr rightIsland = IntPtr.Zero, one = IntPtr.Zero;
        while ((one = FindWindowEx(IntPtr.Zero, one, "GPUI::Window", null)) != IntPtr.Zero) { Box b; GetWindowRect(one, out b); if (b.Left > 0) rightIsland = one; }
        SetWindowPos(rightIsland, IntPtr.Zero, width - 560, top + high - h, 560, h, 0x14);
        Check(Wait(delegate { foreach (var t in titles) if (At(t).Right > width - 550) return false; return true; }), "they make way when an island grows");
        Check(At("PulsePill").Left == home, "but not the locked one");
        Kill(exe);
        Check(Wait(delegate { return Apart() && At("Test two").Top >= top; }, 8000), "and all return to the taskbar when the dock goes");
        Lock("PulsePill", false);
    }

    static void Start(string exe, string args = "")
    {
        var s = new Startup { Desktop = desktop };
        s.Size = Marshal.SizeOf(s);
        Started p;
        if (!CreateProcess(exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, Path.GetDirectoryName(exe), ref s, out p)) throw new Exception("not started: " + exe + " " + Marshal.GetLastWin32Error());
        running[exe] = Process.GetProcessById(p.Id);
    }

    static void Kill(string exe)
    {
        var p = running[exe];
        running.Remove(exe);
        try { if (!p.HasExited) p.Kill(); }
        catch (System.ComponentModel.Win32Exception) { } // it was just ending by itself
        p.WaitForExit(5000);
    }

    static IntPtr Find(string title)
    {
        IntPtr inside = FindWindowEx(bar, IntPtr.Zero, null, title);
        return inside != IntPtr.Zero ? inside : FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, title);
    }
    static Box At(string title) { Box b; GetWindowRect(Find(title), out b); return b; }
    static string All()
    {
        var text = new List<string>();
        foreach (var t in titles) text.Add(t + " " + At(t));
        Box b;
        GetWindowRect(band, out b);
        return string.Join(", ", text.ToArray()) + ", apps " + b;
    }

    static bool Wait(Func<bool> test, int ms = 6000)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Thread.Sleep(25)) if (test()) return true;
        return test();
    }

    static void Send(IntPtr w, uint m, int a, int x, int y)
    {
        IntPtr r;
        SendMessageTimeout(w, m, new IntPtr(a), new IntPtr(y << 16 | x & 0xFFFF), 2, 3000, out r);
    }

    static double slowest;
    static void Drag(string title, int to, int grab = 30)
    {
        IntPtr w = Find(title);
        Box b;
        GetWindowRect(w, out b);
        int from = b.Left;
        Send(w, 0x200, 0, grab, 20);
        Send(w, 0x201, 1, grab, 20);
        for (int i = 1; i <= 40; i++)
        {
            int target = from + (to - from) * i / 40;
            GetWindowRect(w, out b);
            var t = Stopwatch.StartNew();
            Send(w, 0x200, 1, target - b.Left + grab, 20);
            slowest = Math.Max(slowest, t.Elapsed.TotalMilliseconds);
        }
        GetWindowRect(w, out b);
        if (IsFree(title)) Check(b.Left == Math.Max(0, Math.Min(to, width - (b.Right - b.Left))), title + " is under the pointer while it is dragged");
        Send(w, 0x202, 0, grab, 20);
        Send(w, 0x2A3, 0, 0, 0);
        Thread.Sleep(400);
    }

    static readonly HashSet<string> locked = new HashSet<string>();
    static bool IsFree(string title) { return !locked.Contains(title); }
    static void Lock(string title, bool on)
    {
        Send2(title, "PillHub.Lock", on ? 1 : 0);
        if (on) locked.Add(title); else locked.Remove(title);
        Thread.Sleep(100);
    }
    static void Send2(string title, string message, int a)
    {
        IntPtr r;
        SendMessageTimeout(Find(title), RegisterWindowMessage(message), new IntPtr(a), IntPtr.Zero, 2, 3000, out r);
    }

    static bool Apart()
    {
        var all = new List<Box>();
        foreach (var t in Seen()) all.Add(At(t));
        Box c;
        GetWindowRect(clock, out c);
        all.Add(c);
        all.Add(new Box { Left = 0, Right = 48 });
        all.Add(new Box { Left = 608, Right = Math.Max(608 + 96, buttons) });
        for (int i = 0; i < all.Count; i++)
            for (int j = 0; j < i; j++) if (all[i].Left < all[j].Right && all[j].Left < all[i].Right) return false;
        return true;
    }

    static Box At2(IntPtr w) { Box b; GetWindowRect(w, out b); return b; }
    static List<string> Seen()
    {
        var seen = new List<string>();
        foreach (var t in titles) if (Find(t) != IntPtr.Zero && IsShown(Find(t))) seen.Add(t);
        return seen;
    }
    // the hidden desktop has no visible windows of its own, so this asks for the window's own state
    static bool IsShown(IntPtr w) { return (GetWindowLong(w, -16) & 0x10000000) != 0; }

    static Dictionary<string, int> Places()
    {
        var p = new Dictionary<string, int>();
        foreach (var t in titles) p[t] = At(t).Left;
        return p;
    }
    static bool Same(Dictionary<string, int> before, params string[] except)
    {
        foreach (var t in titles) if (Array.IndexOf(except, t) < 0 && before[t] != At(t).Left) return false;
        return true;
    }

    static int Main(string[] args)
    {
        SetProcessDPIAware();
        width = GetSystemMetrics(0);
        top = GetSystemMetrics(1) - high;
        if (args[0] == "dock") { RunDock(int.Parse(args[1])); return 0; }
        desktop = "PillHubTest" + Process.GetCurrentProcess().Id;
        IntPtr desk = CreateDesktop(desktop, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desk == IntPtr.Zero || !SetThreadDesktop(desk)) throw new Exception("no hidden desktop");
        var ready = new ManualResetEvent(false);
        new Thread(delegate() { RunBar(desk, ready); }) { IsBackground = true }.Start();
        ready.WaitOne();
        // as many open apps as leave room for five pills, however large Windows shows things
        float scale;
        using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96;
        usual = Math.Min(1055, width - 305 - (int)(505 * scale));
        Console.WriteLine("      at " + scale * 100 + "%");
        buttons = usual;
        new Thread(TellButtons) { IsBackground = true }.Start();
        string root = args[0];
        string net = Path.Combine(root, @"netspeed\BarTestSpeed.exe"), pulse = Path.Combine(root, @"pulse\BarTestPulse.exe"),
            one = Path.Combine(root, @"test-one\TestOne.exe"), two = Path.Combine(root, @"test-two\TestTwo.exe");
        try
        {
            foreach (var exe in new[] { net, pulse, one, two }) Start(exe);
            Check(Wait(delegate { foreach (var t in titles) if (Find(t) == IntPtr.Zero || !IsWindowVisible(Find(t)) || At(t).Right == 0) return false; return true; }, 15000), "all pills are on the taskbar");
            Thread.Sleep(1500);
            Check(Apart(), "and lie over nothing");
            Console.WriteLine("      " + All());
            var before = Places();
            Thread.Sleep(3000);
            Check(Same(before), "they lie still");

            // all at once and again and again: none may miss another one that comes at the same moment
            bool never = true;
            for (int i = 0; i < 4; i++)
            {
                foreach (var exe in new[] { pulse, one, two }) Kill(exe);
                foreach (var exe in new[] { pulse, one, two }) Start(exe);
                never &= Wait(delegate { foreach (var t in titles) if (Find(t) == IntPtr.Zero || At(t).Right == 0) return false; return true; }, 10000);
                Thread.Sleep(700);
                never &= Apart();
            }
            Check(never, "started together four times, they never lie over each other");
            before = Places();

            Drag("PulsePill", 200 + At("NetSpeedPill prayers").Right - 60);
            Check(Apart() && At("PulsePill").Left < 608, "one goes to the left of the apps");
            Check(Same(before, "PulsePill"), "and the others stay where they are");
            Drag("Test one", 1290);
            Check(At("Test one").Left == 1290, "one stays exactly where it was dropped");
            Lock("Test one", true);
            Drag("Test one", 1400);
            Check(At("Test one").Left == 1290, "a locked one cannot be dragged");
            before = Places();
            Drag("Test two", 1330);
            Check(At("Test one").Left == 1290 && Apart(), "one that is dropped on it goes beside it");
            Check(Same(before, "Test two"), "and nothing else moves");
            Drag("Test two", At("NetSpeedPill").Left - 40);
            Check(Apart(), "dropped on a loose one, both find room");

            foreach (var t in titles) Lock(t, true);
            before = Places();
            buttons = 1400;
            Thread.Sleep(5600);
            Check(Same(before), "locked pills stay when more apps open");
            Box b;
            GetWindowRect(band, out b);
            int first = width;
            foreach (var t in titles) if (At(t).Left > 608) first = Math.Min(first, At(t).Left);
            Check(b.Right <= first, "and the list of apps ends before them");
            buttons = usual;
            foreach (var t in titles) Lock(t, false);
            Check(Same(before), "unlocking moves nothing");

            SetWindowPos(clock, IntPtr.Zero, width - 405, 0, 405, high, 0x14);
            Check(Wait(Apart), "they make way when the clock's part grows");
            SetWindowPos(clock, IntPtr.Zero, width - 305, 0, 305, high, 0x14);
            Check(Wait(delegate { return Same(before); }), "and go home when it shrinks");

            // the clock's part grows until not all of them fit: nothing may lie over anything, and a locked one stays
            Lock("PulsePill", true);
            int kept = At("PulsePill").Left;
            var clockWas = At2(clock);
            int narrow = At("PulsePill").Right + 60;
            SetWindowPos(clock, IntPtr.Zero, narrow, 0, width - narrow, high, 0x14);
            Check(Wait(delegate { return Seen().Count < titles.Length; }), "on a full bar one is hidden");
            Thread.Sleep(600);
            Check(Apart() && Seen().Contains("PulsePill") && At("PulsePill").Left == kept, "the others lie over nothing, and the locked one stays where it is");
            string gone = Array.Find(titles, delegate(string t) { return !Seen().Contains(t); });
            Check(GetProp(Find(gone), "PillHub.NoRoom") != IntPtr.Zero, "the hub can see that " + gone + " has no room");
            SetWindowPos(clock, IntPtr.Zero, clockWas.Left, 0, clockWas.Right - clockWas.Left, high, 0x14);
            Check(Wait(delegate { return Seen().Count == titles.Length && Same(before); }), "with room again all are back at their places");
            Check(GetProp(Find(gone), "PillHub.NoRoom") == IntPtr.Zero, "and nobody is without room");
            Lock("PulsePill", false);

            Lock("PulsePill", true);
            Thread.Sleep(300);
            before = Places();
            foreach (var exe in new[] { pulse, one }) { Kill(exe); }
            Thread.Sleep(1500);
            Check(At("Test two").Left == before["Test two"] && At("NetSpeedPill").Left == before["NetSpeedPill"], "when others close, the rest stays");
            foreach (var exe in new[] { pulse, one }) Start(exe);
            Check(Wait(delegate { return Find("PulsePill") != IntPtr.Zero && Find("Test one") != IntPtr.Zero && Same(before); }, 10000), "started again, each is back at its place");
            Drag("PulsePill", 900);
            Check(Same(before), "and the locked one is still locked");
            Lock("PulsePill", false);
            Dock(scale);

            Send2("Test two", "PillHub.Look", 0);
            Console.WriteLine("      the slowest answer to a mouse move: " + slowest.ToString("0.0") + " ms");
            Check(slowest < 30, "dragging does not lag");
            // how light each one is while nothing special happens
            var used = new Dictionary<Process, double>();
            foreach (var p in running.Values) { p.Refresh(); used[p] = p.TotalProcessorTime.TotalMilliseconds; }
            Thread.Sleep(20000);
            foreach (var p in running.Values)
            {
                p.Refresh();
                if (p.HasExited) continue;
                Console.WriteLine("      " + p.ProcessName + ": " + (p.PrivateMemorySize64 / 1048576.0).ToString("0.0") + " MB, processor " + ((p.TotalProcessorTime.TotalMilliseconds - used[p]) / 200).ToString("0.00") + "% of one core");
            }
            // last, because the menus stay open
            foreach (var t in titles) { PostMessage(Find(t), 0x204, new IntPtr(2), new IntPtr(20 << 16 | 20)); PostMessage(Find(t), 0x205, IntPtr.Zero, new IntPtr(20 << 16 | 20)); }
            Thread.Sleep(1500);
            Check(barMenus == 0, "a right-click on a pill does not open the taskbar's menu");
            PostMessage(clock, 0x7B, IntPtr.Zero, IntPtr.Zero);
            Check(Wait(delegate { return barMenus == 1; }), "and the pretend taskbar would have noticed");
        }
        catch (Exception e) { bad++; Console.WriteLine("FAIL  " + e); }
        finally { foreach (var exe in new List<string>(running.Keys)) Kill(exe); }
        foreach (var file in Directory.GetFiles(root, "error.txt", SearchOption.AllDirectories)) { bad++; Console.WriteLine("FAIL  " + file + "\n" + File.ReadAllText(file)); }
        Console.WriteLine(bad == 0 ? "Moving pills: " + done + " checks passed" : "Moving pills: " + bad + " FAILED");
        Console.Out.Flush();
        Process.GetCurrentProcess().Kill(); // the pretend bar's thread has no end
        return 0;
    }
}
