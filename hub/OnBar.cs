// The pills as they lie on the taskbar right now. Every pill writes on its own window what the others have to know
// (see shared/BarPlace.cs), and the hub reads the same.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

class OnBar
{
    struct Box { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box box);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

    IntPtr window;
    public int Process, Left;
    public string Title;
    public bool Locked, NoRoom;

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
            var pill = new OnBar { window = h, Left = box.Left, Title = title.ToString(), Locked = (mark & 1) != 0, NoRoom = GetProp(h, "PillHub.NoRoom") != IntPtr.Zero };
            GetWindowThreadProcessId(h, out pill.Process);
            found.Add(pill);
            return true;
        };
        EnumWindows(look, IntPtr.Zero);
        IntPtr tray = FindWindow("Shell_TrayWnd", null); // on Windows 10 they live inside the taskbar
        if (tray != IntPtr.Zero)
            for (IntPtr h = FindWindowEx(tray, IntPtr.Zero, null, null); h != IntPtr.Zero; h = FindWindowEx(tray, h, null, null)) look(h, IntPtr.Zero);
        found.Sort(delegate(OnBar a, OnBar b) { return a.Left.CompareTo(b.Left); });
        return found;
    }

    public static OnBar Of(List<OnBar> all, Widget w, Part p)
    {
        if (w.Proc == null) return null;
        int id = w.Proc.Id;
        return all.Find(delegate(OnBar b) { return b.Process == id && (p.Window == null || p.Window == b.Title); });
    }

    public static void LockAll(bool on)
    {
        uint message = RegisterWindowMessage("PillHub.Lock");
        foreach (var pill in Read()) PostMessage(pill.window, message, new IntPtr(on ? 1 : 0), IntPtr.Zero);
    }
}
