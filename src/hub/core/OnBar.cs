// The pills as they lie on the taskbar right now. Every pill writes on its own window what the others have to know
// (see src/shared/taskbar/BarPlace.cs), and the hub reads the same.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

class OnBar
{
    struct Box { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box box);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

    const int Shift = 1 << 24; // the pills add this to a number that they write on a window, to tell 0 from none

    internal static IntPtr Pretend; // only the tests set it: a taskbar of their own
    IntPtr window;
    public int Process, Left;  // Left: of its place, when it shares one
    public string Title;
    public bool Locked, NoRoom, Shares, Fits; // Shares: it is in a stack; Fits: and there is room for it beside the others
    public bool Moves;         // it can be asked for another place
    public bool Front = true;  // of those in a stack: this one is seen
    public bool Auto, Dock;    // nobody ever moved it; and it lies on the dock of Rusty Files
    public int Home, Stack, Turn; // where it was put, and in which stack
    bool forgets;              // it can be told to be as one that nobody ever moved

    public bool Hangs { get { return IsHungAppWindow(window); } }

    // from left to right
    public static List<OnBar> Read()
    {
        var found = new List<OnBar>();
        EnumProc look = delegate(IntPtr h, IntPtr l)
        {
            long mark = GetProp(h, "PillHub.Pill").ToInt64();
            if (mark == 0) return true;
            Box box;
            GetWindowRect(h, out box);
            var title = new StringBuilder(128);
            GetWindowText(h, title, title.Capacity);
            var pill = new OnBar { window = h, Left = box.Left, Title = title.ToString(), Locked = (mark & 1) != 0, Moves = (mark & 16) != 0, NoRoom = GetProp(h, "PillHub.NoRoom") != IntPtr.Zero,
                Auto = (mark & 2) != 0, Dock = (mark & 8) != 0, forgets = (mark & 32) != 0, Home = Number(h, "PillHub.Home", 0), Stack = Number(h, "PillHub.Stack", 0), Turn = Number(h, "PillHub.Turn", 0) };
            int shares = Number(h, "PillHub.Shares", 0);
            pill.Shares = shares > 0;
            pill.Fits = shares == 2;
            if (pill.Shares)
            {
                pill.Left = Number(h, "PillHub.Place", box.Left);
                pill.Front = Number(h, "PillHub.Front", 1) == 1;
            }
            GetWindowThreadProcessId(h, out pill.Process);
            found.Add(pill);
            return true;
        };
        EnumWindows(look, IntPtr.Zero);
        IntPtr tray = Pretend != IntPtr.Zero ? Pretend : FindWindow("Shell_TrayWnd", null); // on Windows 10 they live inside the taskbar
        if (tray != IntPtr.Zero)
            for (IntPtr h = FindWindowEx(tray, IntPtr.Zero, null, null); h != IntPtr.Zero; h = FindWindowEx(tray, h, null, null)) look(h, IntPtr.Zero);
        found.Sort(delegate(OnBar a, OnBar b) { return a.Left != b.Left ? a.Left.CompareTo(b.Left) : string.CompareOrdinal(a.Title, b.Title); }); // in a stack as its dots
        return found;
    }

    // on a taskbar at the side of the screen pills lie beside it, and write nothing on their windows
    public static bool Upright
    {
        get
        {
            Box box;
            IntPtr tray = Pretend != IntPtr.Zero ? Pretend : FindWindow("Shell_TrayWnd", null);
            return tray != IntPtr.Zero && GetWindowRect(tray, out box) && box.Bottom - box.Top > box.Right - box.Left;
        }
    }

    // ---- remembered, and given back later ----

    public struct Place
    {
        public bool Auto, Locked;
        public int Home, Stack, Turn;
        public bool Same(Place p) { return Auto == p.Auto && (Auto || Home == p.Home) && Stack == p.Stack && Turn == p.Turn && Locked == p.Locked; }
    }

    // One that was never moved is remembered by where it lies: a pill from before cannot forget that it was moved.
    public Place Lies { get { return new Place { Auto = Auto, Locked = Locked, Home = Auto ? Left : Home, Stack = Stack, Turn = Turn }; } }

    bool IsHome(Place was) { return (was.Auto && (forgets || Auto) ? Auto : Home == was.Home && !Auto) && Stack == was.Stack && Turn == was.Turn; }
    public bool Is(Place was) { return IsHome(was) && Locked == was.Locked; }

    // Asks it to go there. Ask until it is so: the lock comes last, because a pill that is locked keeps the place where it is.
    public void Return(Place was)
    {
        if (IsHome(was)) { Lock(was.Locked); return; } // last: it keeps the place where it is locked
        PostMessage(window, RegisterWindowMessage("PillHub.NewHome"), new IntPtr(was.Auto && forgets ? -1 : was.Home), new IntPtr(Dock ? 1 : 0));
        PostMessage(window, RegisterWindowMessage("PillHub.Stack"), new IntPtr(was.Stack), new IntPtr(was.Turn));
    }

    // out of its stack, onto the taskbar beside it; the pill does it, as for the line in its own menu
    public void TakeOut() { PostMessage(window, RegisterWindowMessage("PillHub.TakeOut"), IntPtr.Zero, IntPtr.Zero); }

    // Beside another pill or onto it, alone or with its whole stack. The pill does it, or leaves everything as it is.
    public const int Before = 1, After = 2, Onto = 3, Whole = 4;
    public void Put(OnBar other, int how) { PostMessage(window, RegisterWindowMessage("PillHub.Put"), other.window, new IntPtr(how)); }

    public bool With(OnBar other) { return this == other || Shares && other.Shares && Left == other.Left; } // in the same stack

    static int Number(IntPtr h, string name, int none)
    {
        IntPtr v = GetProp(h, name);
        return v == IntPtr.Zero ? none : (int)v.ToInt64() - Shift;
    }

    // it stays where it is, also when it is dragged
    public void Lock(bool on) { PostMessage(window, RegisterWindowMessage("PillHub.Lock"), new IntPtr(on ? 1 : 0), IntPtr.Zero); }

    public static void LockAll(bool on) { foreach (var pill in Read()) pill.Lock(on); }
}
