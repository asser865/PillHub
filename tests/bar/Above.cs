// Windows 11, where the pills lie on top of the taskbar: they stay seen when the bar comes up, while Search or Start is open and
// when they are stacked, and hide for a film. One pill and its partner, on the bar of the test above the screen. The window "in
// front" is one of the test that is never shown. Part of HandTest and of StackTest.
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;

static class Above
{
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Kind { public int Size, Style; public IntPtr Heard; public int ClassExtra, WindowExtra; public IntPtr Instance, Icon, Cursor, Background; public string Menu, Name; public IntPtr SmallIcon; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref Kind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string kind, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    static readonly Proc proc = delegate(IntPtr h, uint m, IntPtr w, IntPtr l) { return DefWindowProc(h, m, w, l); };

    // a window as large as the screen that nobody sees
    static IntPtr Full(string kind)
    {
        var made = new Kind { Size = Marshal.SizeOf(typeof(Kind)), Heard = Marshal.GetFunctionPointerForDelegate(proc), Name = kind };
        RegisterClassEx(ref made);
        return CreateWindowEx(0x80 | 0x08000000, kind, "", 0x80000000, 0, 0, BarApi.GetSystemMetrics(0), BarApi.GetSystemMetrics(1), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    static IntPtr front;
    static string program = "";
    public static void Prepare()
    {
        BarFilm.Front = delegate { return front; }; // not what the user has in front
        BarFilm.Program = delegate { return program; };
    }

    static bool Over(IntPtr window, IntPtr below) // is it above?
    {
        for (int i = 0; below != IntPtr.Zero && i < 5000; i++) if ((below = BarApi.GetWindow(below, 3)) == window) return true;
        return false;
    }
    static void Click(IntPtr tray) { BarApi.SetWindowPos(tray, new IntPtr(-1), 0, 0, 0, 0, 0x13); } // what a click on the bar does with it

    static IntPtr Dots(BarPlace place)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic;
        object part = typeof(BarPlace).GetField("dots", any).GetValue(place);
        return part == null ? IntPtr.Zero : (IntPtr)typeof(BarPart).GetField("window", any).GetValue(part);
    }

    // "look": all pills look at the bar; "pill": the window of the one that is seen
    public static void Run(string name, Action<bool, string> True, IntPtr tray, BarPlace place, Func<IntPtr> pill, Action look, Action<int> pump)
    {
        string who = name + (place.Sharing > 1 ? " in a stack" : " alone");
        bool stacked = place.Sharing > 1;
        Func<bool> seen = delegate { return BarApi.IsWindowVisible(pill()) && (!stacked || BarApi.IsWindowVisible(Dots(place))); };
        True(seen(), who + ": it is seen");
        True(Over(pill(), tray), who + ": it lies above the bar");

        Click(tray); // and nobody looks
        True(Over(pill(), tray), who + ": the bar comes up and the pill with it, at once");
        if (stacked) True(Over(Dots(place), tray), who + ": and its dots");

        // the bar no longer owns them: seen to at the next look
        BarApi.SetOwner(pill(), IntPtr.Zero);
        if (stacked) BarApi.SetOwner(Dots(place), IntPtr.Zero);
        BarApi.SetWindowPos(pill(), tray, 0, 0, 0, 0, 0x13); // and it lies over them
        if (stacked) BarApi.SetWindowPos(Dots(place), tray, 0, 0, 0, 0, 0x13);
        True(!Over(pill(), tray), who + ": the bar covers it now");
        if (stacked)
        {
            pump(600);
            True(Over(pill(), tray) && Over(Dots(place), tray), who + ": it comes up by itself, with its dots");
        }
        look();
        True(BarApi.OwnerOf(pill()) == tray, who + ": the bar owns it again");
        True(Over(pill(), tray), who + ": and it lies above it again");
        Click(tray);
        True(Over(pill(), tray), who + ": and brings it along again");

        IntPtr core = Full("Windows.UI.Core.CoreWindow"), film = Full("A film of the test");
        try
        {
            foreach (string each in new[] { "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "" })
            {
                front = core;
                program = each;
                look();
                True(seen(), who + ": it stays while " + (each == "" ? "a window of Windows" : each) + " is open");
            }
            foreach (IntPtr full in new[] { core, film })
            {
                front = full;
                program = "SomeGame";
                look();
                True(!BarApi.IsWindowVisible(pill()) && (!stacked || !BarApi.IsWindowVisible(Dots(place))), who + ": it hides for a " + (full == core ? "game from the Store" : "film"));
                front = IntPtr.Zero;
                look();
                True(seen() && Over(pill(), tray), who + ": and comes back");
            }
        }
        finally { front = IntPtr.Zero; DestroyWindow(core); DestroyWindow(film); }
    }

    // what counts as a film
    public static void Films(Action<bool, string> True)
    {
        var screen = new Size(1920, 1080);
        var all = new Rectangle(Point.Empty, screen);
        True(BarFilm.Is("Chrome_WidgetWin_1", "", false, false, all, screen), "a film in the browser is one");
        True(BarFilm.Is("UnityWndClass", "", true, false, all, screen), "a game without a title is one, also when it says it is maximized");
        True(!BarFilm.Is("Notepad", "", true, true, new Rectangle(-8, -8, 1936, 1096), screen), "a maximized window is none");
        True(!BarFilm.Is("Notepad", "", false, true, new Rectangle(0, 0, 1920, 1032), screen), "a window above the bar is none");
        True(BarFilm.Is("Windows.UI.Core.CoreWindow", "SomeGame", false, false, all, screen), "a game from the Store is one");
        foreach (string shell in new[] { "SearchHost", "searchapp", "SearchUI", "StartMenuExperienceHost", "ShellExperienceHost", "" })
            True(!BarFilm.Is("Windows.UI.Core.CoreWindow", shell, false, false, all, screen), "Search and Start are none: " + shell);
        foreach (string kind in new[] { "Progman", "WorkerW", "Shell_TrayWnd", "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "ForegroundStaging", "rustyfiles.Dock" })
            True(!BarFilm.Is(kind, "", false, false, all, screen), kind + " is none");
    }
}
