// The place of one pill on the Windows taskbar or on the Rusty Files dock: finding it, dragging it, locking it.
// Compiled into every pill. The pills are programs of their own; what they have to know about each other they write on
// their own windows as numbers (window properties), where all others can read it without asking.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Accessibility;
using Microsoft.Win32;

static class BarApi
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Box
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }
    public delegate bool EnumProc(IntPtr window, IntPtr data);
    public delegate void TimerProc(IntPtr window, uint message, IntPtr id, uint time);
    public delegate void EventProc(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr window, [In, Out] char[] text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr window, [In, Out] char[] text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetProp(IntPtr window, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetProp(IntPtr window, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr RemoveProp(IntPtr window, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc each, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr window, int what);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr window, int what, int value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr window, int what, IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr answer);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, EventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint size, out int value, uint change);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint size, out Box value, uint change);
    [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, TimerProc proc);
    [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr window, IntPtr id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] public struct Spot { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Spot at);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern int GetDoubleClickTime();
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr window);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [In, Out] char[] name, ref int size);
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr window, uint id, ref Guid kind, [MarshalAs(UnmanagedType.Interface)] out object found);

    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int what);
    internal static Func<IntPtr, uint> DpiOf = GetDpiForWindow; // the tests change the scaling with it

    // The scaling of the main screen as it is now, 1 for 100%. It changes while a pill runs, for example when the user
    // comes in by Remote Desktop. A program that Windows stretches gets the one from its start, to match what it sees.
    public static float ScaleNow()
    {
        try
        {
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            uint now = tray == IntPtr.Zero || GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != 2 ? 0 : DpiOf(tray);
            if (now > 0) return now / 96f;
        }
        catch (EntryPointNotFoundException) { } // before Windows 10 1607
        IntPtr dc = GetDC(IntPtr.Zero);
        int dpi = GetDeviceCaps(dc, 88); // LOGPIXELSX
        ReleaseDC(IntPtr.Zero, dc);
        return dpi / 96f;
    }

    // Shown, together with the windows that it lies in. Windows' own answer also asks for the desktop, and that one is
    // never shown on the hidden window station of PhoneSend's tests.
    public static bool IsWindowVisible(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        IntPtr desktop = GetDesktopWindow();
        for (int depth = 0; window != IntPtr.Zero && window != desktop && depth < 50; depth++)
        {
            if ((GetWindowLong(window, -16) & 0x10000000) == 0) return false;
            window = GetAncestor(window, 1);
        }
        return true;
    }

    // One place for all that Windows writes into. Unlike a StringBuilder it is not copied at each call, and a pill asks for
    // these names all day.
    [ThreadStatic] static char[] letters;
    static char[] Letters { get { return letters ?? (letters = new char[1024]); } }

    public static string ClassOf(IntPtr window)
    {
        var text = Letters;
        return new string(text, 0, GetClassName(window, text, 128));
    }

    public static string TitleOf(IntPtr window)
    {
        var text = Letters;
        return new string(text, 0, GetWindowText(window, text, 128));
    }

    // the name of the program that a window belongs to, without ".exe"
    public static string ProgramOf(IntPtr window)
    {
        uint id;
        GetWindowThreadProcessId(window, out id);
        IntPtr process = id == 0 ? IntPtr.Zero : OpenProcess(0x1000, false, id); // limited information: allowed for every program
        if (process == IntPtr.Zero) return "";
        try
        {
            var name = Letters;
            int size = name.Length;
            return QueryFullProcessImageName(process, 0, name, ref size) ? System.IO.Path.GetFileNameWithoutExtension(new string(name, 0, size)) : "";
        }
        finally { CloseHandle(process); }
    }

    public static IntPtr OwnerOf(IntPtr window) { return GetWindow(window, 4); }
    public static bool SetOwner(IntPtr window, IntPtr owner) // true when it had another one
    {
        if (OwnerOf(window) == owner) return false;
        if (IntPtr.Size == 8) SetWindowLongPtr(window, -8, owner); else SetWindowLong(window, -8, owner.ToInt32());
        return true;
    }

    public static bool TryBox(IntPtr window, out Rectangle box)
    {
        Box b;
        bool ok = GetWindowRect(window, out b) && b.Right > b.Left && b.Bottom > b.Top;
        box = ok ? b.Rectangle : Rectangle.Empty;
        return ok;
    }

    // Reposition a child only when its actual bounds changed. Even a same-place
    // SetWindowPos can send more work to Explorer and the other pills.
    public static bool At(IntPtr window, int x, int y, int width, int height)
    {
        Rectangle box;
        return TryBox(window, out box) && box.X == x && box.Y == y && box.Width == width && box.Height == height;
    }

    // a number on a window; no number and nought are told apart
    const int Shift = 1 << 24;
    public static void Write(IntPtr window, string name, int value) { SetProp(window, name, new IntPtr(value + Shift)); }
    public static int Read(IntPtr window, string name, int otherwise)
    {
        IntPtr v = GetProp(window, name);
        return v == IntPtr.Zero ? otherwise : (int)v.ToInt64() - Shift;
    }
}

// A film or a game that fills the screen is not disturbed: a pill that lies on top of the bar hides for it. One answer for all
// pills. In a stack only one is seen, so if that one alone took something for a film, the whole stack would be gone.
static class BarFilm
{
    internal static Func<IntPtr> Front = BarApi.GetForegroundWindow; // the tests have their own answers
    internal static Func<IntPtr, string> Program = BarApi.ProgramOf;

    public static bool InFront()
    {
        IntPtr window = Front();
        Rectangle box;
        if (window == IntPtr.Zero || !BarApi.TryBox(window, out box)) return false;
        string kind = BarApi.ClassOf(window);
        return Is(kind, kind == "Windows.UI.Core.CoreWindow" ? Program(window) : "", BarApi.IsZoomed(window), (BarApi.GetWindowLong(window, -16) & 0x00C00000) == 0x00C00000, box,
            new Size(BarApi.GetSystemMetrics(0), BarApi.GetSystemMetrics(1)));
    }

    static readonly string[] Shell = { "searchhost", "searchapp", "searchui", "startmenuexperiencehost", "shellexperiencehost", "shellhost", "lockapp", "explorer" };

    internal static bool Is(string kind, string program, bool zoomed, bool titled, Rectangle box, Size screen)
    {
        if (!box.Contains(new Rectangle(Point.Empty, screen))) return false;
        if (zoomed && titled) return false; // with a bar that hides itself an ordinary maximized window covers the whole screen too
        switch (kind)
        {
            case "Progman": case "WorkerW": case "Shell_TrayWnd": // the desktop and the taskbar
            case "MultitaskingViewFrame": case "XamlExplorerHostIslandWindow": case "ForegroundStaging": return false; // Alt+Tab and Task View
            case "Windows.UI.Core.CoreWindow": // Search, Start and the notices fill the screen without a picture; a game from the Store can be of this kind too
                program = program.ToLowerInvariant();
                return program != "" && Array.IndexOf(Shell, program) < 0;
        }
        return !kind.StartsWith("rustyfiles.", StringComparison.Ordinal);
    }
}

// What there is on a bar at this moment.
sealed class BarMap
{
    public const string Mark = "PillHub.Pill", HomeMark = "PillHub.Home", WidthMark = "PillHub.Width", NoRoomMark = "PillHub.NoRoom";
    public const string StackMark = "PillHub.Stack", TurnMark = "PillHub.Turn", NewsMark = "PillHub.News", OpenMark = "PillHub.Open", // see BarStack
        SharesMark = "PillHub.Shares", // for the hub: 1, it shares its place; 2, and there is room for it beside the others
        PlaceMark = "PillHub.Place", FrontMark = "PillHub.Front"; // and where that place is; and it is the one that is seen there
    public const string PartMark = "PillHub.Part"; // a window of a pill that is not the pill: the dots, a card
    public const string CardMark = "PillHub.Card"; // the pill that shows the card of a shared place
    public const string WheelMark = "PillHub.Wheel"; // when the wheel last turned this shared place
    public const string HandMark = "PillHub.Hand"; // it was taken from its stack and is carried now: nobody places around it
    public const int LockedFlag = 1, AutoFlag = 2, StartFlag = 4, DockFlag = 8, PutFlag = 16, ForgetFlag = 32; // the last two: the hub can ask it for another place, and to forget that it was moved

    public Rectangle Bar;
    public IntPtr Tray;                    // the taskbar, when it is that
    public bool IsDock, Upright;
    public bool HoldsPills;                // the pills live inside the bar's own window (Windows 10)
    public readonly BarFacts Facts = new BarFacts();
    public readonly List<BarPill> Pills = new List<BarPill>();
    public float Scale = 1;
    IntPtr apps;                           // the list of app buttons
    int appsFull;                          // where it ends when it is left alone

    int Px(float size) { return (int)Math.Round(size * Scale); }

    // How high a pill is on a taskbar of this height: one answer for all, so that they look alike side by side. Above it
    // the line stays free on which BarTone reads the bar.
    public static int HeightOn(int bar, float scale)
    {
        return Math.Max((int)Math.Round(20 * scale), Math.Min((int)Math.Round(43.2f * scale), bar - Math.Max(4, (int)Math.Round(4 * scale))));
    }

    // ---- the Windows taskbar ----

    internal static int Build; // only the tests set it, to see how the pills behave on another Windows
    public static bool Windows11
    {
        get
        {
            if (Build == 0) // asked of the registry, because Windows tells programs an older number
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    if (key == null || !int.TryParse(key.GetValue("CurrentBuildNumber") as string, out Build)) Build = 1;
            return Build >= 22000;
        }
    }

    internal static IntPtr Pretend; // only the tests set it: a taskbar of their own, off the screen

    // the main taskbar, or zero while none is on the screen
    public static IntPtr FindTray()
    {
        if (Pretend != IntPtr.Zero) return Pretend;
        IntPtr tray = BarApi.FindWindow("Shell_TrayWnd", null);
        return tray != IntPtr.Zero && BarApi.IsWindowVisible(tray) ? tray : IntPtr.Zero;
    }

    // a bar that hides itself slides off the screen, and a pill on top of it goes with it
    public static bool SlidAway(Rectangle bar)
    {
        if (Pretend != IntPtr.Zero) return false;
        var seen = Rectangle.Intersect(bar, new Rectangle(0, 0, BarApi.GetSystemMetrics(0), BarApi.GetSystemMetrics(1)));
        return seen.Width < bar.Width / 2 || seen.Height < bar.Height / 2;
    }

    public static BarMap OfTaskbar(float scale) { return OfTaskbar(FindTray(), scale); }

    static BarMap OfTaskbar(IntPtr tray, float scale)
    {
        var map = new BarMap { Tray = tray, Scale = scale };
        if (tray == IntPtr.Zero || !BarApi.TryBox(tray, out map.Bar)) return null;
        map.Upright = map.Bar.Height > map.Bar.Width;
        map.HoldsPills = !Windows11 && !map.Upright;
        var f = map.Facts;
        f.From = map.Bar.Left;
        f.To = map.Bar.Right;
        f.Gap = map.Px(5);
        if (map.Upright) return map;
        f.Dots = map.Px(9); // pills share places on the taskbar only

        Rectangle box;
        for (IntPtr child = Next(tray, IntPtr.Zero); child != IntPtr.Zero; child = Next(tray, child))
        {
            if (map.AddPill(child, false) || !BarApi.IsWindowVisible(child) || !BarApi.TryBox(child, out box)) continue;
            string kind = BarApi.ClassOf(child);
            if (kind == "TrayNotifyWnd") { f.Taken.Add(new BarSpan(box.Left, map.Bar.Right)); continue; }
            if (Windows11) continue; // it draws all else in one window of the bar's size, and cannot be asked where
            if (kind == "ReBarWindow32") map.ReadBands(child, box);
            else if (box.Width < map.Bar.Width / 2) f.Taken.Add(new BarSpan(box.Left, box.Right)); // Start, search, task view
        }
        if (f.Taken.Count == 0 || Windows11 && f.Taken.TrueForAll(delegate(BarSpan s) { return s.To < map.Bar.Right; }))
            f.Taken.Add(new BarSpan(map.Bar.Right - map.Px(220), map.Bar.Right)); // no clock to go by: about its usual room
        if (!map.HoldsPills) map.AddLoosePills(false);
        return map;
    }

    static IntPtr Next(IntPtr parent, IntPtr after) { return BarApi.FindWindowEx(parent, after, null, null); }

    void ReadBands(IntPtr strip, Rectangle room)
    {
        var bands = new List<Rectangle>();
        for (IntPtr band = Next(strip, IntPtr.Zero); band != IntPtr.Zero; band = Next(strip, band))
        {
            Rectangle box;
            if (AddPill(band, false) || !BarApi.IsWindowVisible(band) || !BarApi.TryBox(band, out box)) continue;
            string kind = BarApi.ClassOf(band);
            if (kind == "MSTaskSwWClass") { apps = band; continue; }
            IntPtr count = IntPtr.Zero;
            // an empty toolbar, often put there just to push the icons to the middle, is free room (TB_BUTTONCOUNT)
            if (kind == "ToolbarWindow32" && BarApi.SendMessageTimeout(band, 0x418, IntPtr.Zero, IntPtr.Zero, 2, 100, out count) != IntPtr.Zero && count == IntPtr.Zero) continue;
            bands.Add(box);
            Facts.Taken.Add(new BarSpan(box.Left, box.Right));
        }
        Rectangle list;
        if (apps == IntPtr.Zero || !BarApi.TryBox(apps, out list)) return;
        Facts.HasApps = true;
        Facts.AppsFrom = list.Left;
        Facts.AppsLeast = Px(96);
        // an end that no pill asked for is where Explorer itself put it
        appsFull = list.Right;
        if (list.Right == BarApi.Read(apps, "PillHub.Asked", -1)) appsFull = Math.Max(appsFull, BarApi.Read(apps, "PillHub.Full", 0));
        else BarApi.Write(apps, "PillHub.Full", list.Right);
        appsFull = Math.Min(appsFull, room.Right);
        foreach (var b in bands) if (b.Left > list.Left) appsFull = Math.Min(appsFull, b.Left);
        ReadButtons(list);
    }

    // Where the app buttons end; the window that holds them is usually much wider. Asking Explorer takes a few
    // milliseconds, so one pill asks and leaves the answer for the others.
    void ReadButtons(Rectangle list)
    {
        int now = Environment.TickCount & 0xFFFFFF, end = BarApi.Read(apps, "PillHub.Buttons", 0);
        if (end == 0 || ((now - BarApi.Read(apps, "PillHub.ReadAt", 0)) & 0xFFFFFF) > 900)
        {
            end = ButtonsEnd(BarApi.FindWindowEx(apps, IntPtr.Zero, "MSTaskListWClass", null));
            BarApi.Write(apps, "PillHub.Buttons", end);
            BarApi.Write(apps, "PillHub.ReadAt", now);
        }
        Facts.AppsTo = Math.Max(list.Left + Facts.AppsLeast, end);
    }

    static int ButtonsEnd(IntPtr list)
    {
        int end = 0;
        var kind = typeof(IAccessible).GUID;
        object found = null;
        try
        {
            if (list == IntPtr.Zero || BarApi.AccessibleObjectFromWindow(list, 0xFFFFFFFC, ref kind, out found) != 0 || found == null) return 0;
            var buttons = (IAccessible)found;
            for (int i = buttons.accChildCount; i >= 1; i--)
                try
                {
                    int x, y, w, h;
                    buttons.accLocation(out x, out y, out w, out h, i);
                    if (w <= 0 || h <= 0 || x + w <= end) continue;
                    object role = buttons.get_accRole(i);
                    if (role is int && ((int)role == 43 || (int)role == 57)) end = x + w; // buttons, also those with a menu
                }
                catch (ArgumentException) { } // a child that is an object of its own, not a button
                catch (COMException) { }
        }
        catch (COMException) { }
        catch (InvalidCastException) { }
        finally { if (found != null) Marshal.ReleaseComObject(found); }
        return end;
    }

    // Asks the list of app buttons to end here, so that no number of open apps can reach the pills. Explorer lays the
    // bar out again now and then, and another program may insist on its own size: then it is let be for a while.
    static int asked, askedAt, quietUntil;
    public void HoldApps(int end)
    {
        Rectangle list;
        if (apps == IntPtr.Zero || !BarApi.TryBox(apps, out list)) return;
        int target = Pills.Count == 0 ? appsFull : Math.Min(appsFull, end);
        if (list.Right == target || target - list.Left < Facts.AppsLeast) return;
        int now = Environment.TickCount;
        // differences, because the count of milliseconds turns negative after 25 days without a restart
        if (quietUntil != 0 && now - quietUntil < 0) return;
        if (asked == 0 || now - askedAt > 10000 || now - askedAt < 0) { asked = 0; askedAt = now; }
        if (++asked > 12) { quietUntil = now + 60000; return; }
        BarApi.Write(apps, "PillHub.Full", appsFull);
        BarApi.Write(apps, "PillHub.Asked", target);
        // no move, no order, not activated, and without waiting for Explorer
        BarApi.SetWindowPos(apps, IntPtr.Zero, 0, 0, target - list.Left, list.Height, 0x0002 | 0x0004 | 0x0010 | 0x4000);
    }

    // ---- the dock of Rusty Files: islands along the lower edge of the screen ----

    // other programs are made with the same toolkit and have windows of the same kind
    const string DockProgram = "rustyfiles";
    public const string DockWindow = "GPUI::Window", InsetMark = "PillHub.Inset";

    public static bool IsOfDock(IntPtr window) { return string.Equals(BarApi.ProgramOf(window), DockProgram, StringComparison.OrdinalIgnoreCase); }

    public static BarMap OfDock(float scale)
    {
        int width = BarApi.GetSystemMetrics(0), height = BarApi.GetSystemMetrics(1);
        BarMap map = null;
        for (IntPtr h = BarApi.FindWindow(DockWindow, null); h != IntPtr.Zero; h = BarApi.FindWindowEx(IntPtr.Zero, h, DockWindow, null))
        {
            Rectangle b;
            if (!BarApi.IsWindowVisible(h) || !BarApi.TryBox(h, out b) || b.Bottom < height - 5 || b.Top >= height || b.Right <= 0 || b.Left >= width
                || b.Height > 98 * scale || b.Width < 30 * scale
                || !IsOfDock(h)) continue;
            if (map == null) map = new BarMap { IsDock = true, Scale = scale, Bar = new Rectangle(0, b.Top, width, b.Height) };
            bool last = b.Right >= width - 5 && b.Left >= width / 2;
            if (last) map.Bar.Y = b.Top;
            // An island is a little smaller than its window. A pill that has looked closely has written down how much.
            int inset = BarApi.Read(h, InsetMark, map.Px(3.2f));
            map.Facts.Taken.Add(new BarSpan(b.Left + (last ? inset : 0), b.Right - (last ? 0 : inset)));
        }
        if (map == null) return null;
        map.Facts.To = width;
        map.Facts.Gap = map.Px(4.8f);
        map.AddLoosePills(true);
        return map;
    }

    // ---- neither: a strip just above the taskbar, for pills that do not fit a bar at the side of the screen ----

    public static BarMap OfDesk(float scale, int height)
    {
        BarApi.Box free;
        if (!BarApi.SystemParametersInfo(0x30, 0, out free, 0) || free.Right <= free.Left)
            free = new BarApi.Box { Right = BarApi.GetSystemMetrics(0), Bottom = BarApi.GetSystemMetrics(1) };
        var map = new BarMap { Scale = scale };
        map.Bar = new Rectangle(free.Left, free.Bottom - height - map.Px(8), free.Right - free.Left, height);
        map.Facts.From = free.Left;
        map.Facts.To = free.Right;
        map.Facts.Gap = map.Px(8);
        map.AddLoosePills(false);
        return map;
    }

    // ---- the other pills ----

    // pills on top of the bar instead of inside it
    void AddLoosePills(bool dock)
    {
        BarApi.EnumWindows(delegate(IntPtr h, IntPtr data) { if (Pretend == IntPtr.Zero || BarPlace.IsOwn(h)) AddPill(h, dock); return true; }, IntPtr.Zero); // a test does not see the pills of another one
    }

    // True when it is a pill. One from before they shared this engine is something fixed to go around.
    bool AddPill(IntPtr h, bool dock)
    {
        if (BarApi.Read(h, PartMark, 0) != 0 || BarApi.Read(h, HandMark, 0) != 0) return true; // neither a pill nor something to go around
        int flags = BarApi.Read(h, Mark, -1), width = BarApi.Read(h, WidthMark, 0);
        if (flags >= 0)
        {
            if ((flags & DockFlag) != 0 == dock && width > 0)
                Pills.Add(new BarPill { Window = h, Name = BarApi.TitleOf(h), Width = width, Home = BarApi.Read(h, HomeMark, 0),
                    Auto = (flags & AutoFlag) != 0, Locked = (flags & LockedFlag) != 0, AtStart = (flags & StartFlag) != 0,
                    Stack = BarApi.Read(h, StackMark, 0), Turn = BarApi.Read(h, TurnMark, 0), News = BarApi.Read(h, NewsMark, 0) });
            return true;
        }
        if (!BarApi.IsWindowVisible(h)) return false;
        string kind = BarApi.ClassOf(h);
        bool old = kind == "NetSpeedPill.Layer" || kind == "PulsePill.Layer" || kind.StartsWith("WindowsForms") && BarApi.TitleOf(h) == "PhoneSend pill";
        Rectangle box;
        if (!old || !BarApi.TryBox(h, out box)) return false;
        if (box.Height <= Px(60) && box.Top < Bar.Bottom && box.Bottom > Bar.Top) Facts.Taken.Add(new BarSpan(box.Left, box.Right));
        return true;
    }

    public BarPill Find(IntPtr window) { return Pills.Find(delegate(BarPill p) { return p.Window == window; }); }
}

// The place of one pill. The pill calls Find whenever something may have changed and lies where the answer says.
sealed partial class BarPlace
{
    public const int Whole = 100000; // homes are kept as a part of the screen's width, so they still fit another screen
    static readonly uint homeMessage = BarApi.RegisterWindowMessage("PillHub.NewHome"), lookMessage = BarApi.RegisterWindowMessage("PillHub.Look"),
        lockMessage = BarApi.RegisterWindowMessage("PillHub.Lock"), toneMessage = BarApi.RegisterWindowMessage("PillHub.Tone"),
        outMessage = BarApi.RegisterWindowMessage("PillHub.TakeOut"), putMessage = BarApi.RegisterWindowMessage("PillHub.Put");

    public int TaskbarHome = -1, DockHome = -1; // -1: never moved
    public bool Locked;
    public bool DockStart = false, TaskbarStart = false; // where it goes when it was never moved: the start of the bar, or its end
    public Action Changed = delegate { }; // save it
    public Action Look = delegate { };    // go and call Find again

    public int X { get; private set; }       // where it belongs
    public bool Held { get; private set; }   // the user is dragging it
    public bool NoRoom { get; private set; } // hide the window, but keep calling Find: the bar is full, or another is seen at its place
    bool full;                               // no room at all
    IntPtr window;
    BarMap map;
    int width, grabX;

    static int Screen { get { return Math.Max(1, BarApi.GetSystemMetrics(0)); } }
    static int Part(int x) { return (int)Math.Round(Math.Max(0, x) * (double)Whole / Screen); }

    bool OnDock { get { return map != null && map.IsDock; } }
    int Home
    {
        get { return OnDock ? DockHome : TaskbarHome; }
        set { if (OnDock) DockHome = value; else TaskbarHome = value; }
    }
    public bool HasPlace { get { return shown && !NoRoom || Held; } } // X means something
    public bool HasHome { get { return Home >= 0; } }

    // the same bar as it is now
    static BarMap Again(BarMap map)
    {
        return map.IsDock ? BarMap.OfDock(map.Scale) : map.Tray != IntPtr.Zero ? BarMap.OfTaskbar(map.Scale) : BarMap.OfDesk(map.Scale, map.Bar.Height);
    }

    // writes on its window what the others have to know; true when that is new to them
    bool Tell()
    {
        bool start = OnDock ? DockStart : TaskbarStart;
        int flags = (Locked ? BarMap.LockedFlag : 0) | (Home < 0 ? BarMap.AutoFlag : 0) | (start ? BarMap.StartFlag : 0) | (OnDock ? BarMap.DockFlag : 0) | BarMap.PutFlag | BarMap.ForgetFlag;
        int home = Home < 0 ? 0 : (int)Math.Round(Home * (double)Screen / Whole);
        if (BarApi.Read(window, BarMap.Mark, -1) == flags && BarApi.Read(window, BarMap.HomeMark, -1) == home && BarApi.Read(window, BarMap.WidthMark, -1) == width
            && BarApi.Read(window, BarMap.StackMark, 0) == Stack && BarApi.Read(window, BarMap.TurnMark, 0) == Turn) return false;
        BarApi.Write(window, BarMap.StackMark, Stack);
        BarApi.Write(window, BarMap.TurnMark, Turn);
        BarApi.Write(window, BarMap.HomeMark, home);
        BarApi.Write(window, BarMap.WidthMark, width);
        BarApi.Write(window, BarMap.Mark, flags);
        return true;
    }

    // Where the left end of the pill belongs on this bar.
    public int Find(IntPtr window, BarMap map, int width)
    {
        if (Held) return X;
        if (row) { NoRoom = Behind = true; shown = false; return X; } // its row of the card stands for it
        this.window = window;
        this.map = map;
        this.width = width;
        if (!map.HoldsPills && BarApi.SetOwner(window, OwnerOn(map)) && !map.IsDock) Raise(window); // another owner alone leaves it where it lies
        bool news = Tell();
        // Told first and looked afterwards: of two pills that come at the same moment, one always sees the other.
        if (news) this.map = map = Again(map) ?? map;
        map.Pills.RemoveAll(delegate(BarPill p) { return p.Window == window; });
        var me = new BarPill { Window = window, Name = BarApi.TitleOf(window), Width = width, Home = BarApi.Read(window, BarMap.HomeMark, 0),
            Auto = Home < 0, Locked = Locked, AtStart = OnDock ? DockStart : TaskbarStart, Stack = Stack, Turn = Turn, News = BarApi.Read(window, BarMap.NewsMark, 0) };
        map.Pills.Add(me);
        map.HoldApps(BarArrange.All(map.Pills, map.Facts));
        if (me.NoRoom != full) // the hub says it on the pill's page
        {
            full = me.NoRoom;
            if (full) BarApi.Write(window, BarMap.NoRoomMark, 1); else BarApi.RemoveProp(window, BarMap.NoRoomMark);
        }
        if (NoRoom != (me.NoRoom || me.Behind))
        {
            NoRoom = me.NoRoom || me.Behind;
            shown = false; // it comes back where it belongs, without gliding there from an old place
        }
        if (shown && me.X != X && width == wasWide) Glide(ShownX);
        if (!NoRoom) X = me.X;
        shown = true;
        wasWide = width;
        Shared(me);
        if (news) TellOthers(lookMessage);
        return X;
    }

    // ---- gliding: a pill that gets another place moves there in a moment instead of jumping ----

    const int GlideTime = 150; // milliseconds
    bool shown, gliding;
    int glideFrom, wasWide;
    readonly System.Diagnostics.Stopwatch glide = new System.Diagnostics.Stopwatch();

    void Glide(int from)
    {
        int wanted; // Windows can be told to show no animations
        if (BarApi.SystemParametersInfo(0x1042, 0, out wanted, 0) && wanted == 0) { gliding = false; return; }
        glideFrom = from;
        gliding = true;
        glide.Restart();
    }

    // While this is so, draw the pill at ShownX about every 15 milliseconds.
    public bool Gliding { get { return gliding && !Held; } }

    public int ShownX
    {
        get
        {
            if (!Gliding) return X;
            double left = 1 - glide.ElapsedMilliseconds / (double)GlideTime;
            if (left <= 0) { gliding = false; return X; }
            return (int)Math.Round(X + (glideFrom - X) * left * left * left);
        }
    }

    void TellOthers(uint message)
    {
        foreach (var p in map.Pills) if (p.Window != window) BarApi.PostMessage(p.Window, message, IntPtr.Zero, IntPtr.Zero);
    }

    // The pill is about to go, or has no place now. The others and the app buttons get its room.
    public void Leave()
    {
        if (window == IntPtr.Zero) return;
        LeaveHand();
        LeaveShared();
        foreach (var name in new[] { BarMap.Mark, BarMap.HomeMark, BarMap.WidthMark, BarMap.NoRoomMark }) BarApi.RemoveProp(window, name);
        if (map != null && !map.HoldsPills) BarApi.SetOwner(window, IntPtr.Zero);
        if (map != null)
        {
            var now = map.Tray == IntPtr.Zero ? null : BarMap.OfTaskbar(map.Scale);
            if (now != null)
            {
                now.Pills.RemoveAll(delegate(BarPill p) { return p.Window == window; });
                now.HoldApps(BarArrange.All(now.Pills, now.Facts));
                map = now;
            }
            TellOthers(lookMessage);
        }
        window = IntPtr.Zero;
        map = null;
        Held = shown = gliding = NoRoom = full = false;
        LetHold();
    }

    // ---- moving ----

    // The three steps of a drag. "x" is where the pointer is inside the pill. While it is held nothing is worked out
    // anew: the pill follows the pointer, and the others lie still; only a frame shows where it will lie. On a shared place,
    // one that is dragged at once takes the others along. One that was clicked before, or is held still first, comes out alone.
    public void Grab(int x)
    {
        grabX = x;
        Pressed();
        Hold();
    }

    // Whether the button that drags is still down. The release can get lost on its way to a window inside the taskbar,
    // and the pill would hang where it was carried for good. The tests have an answer of their own.
    internal static Func<bool> ButtonIsDown = delegate { return BarApi.GetAsyncKeyState(BarApi.GetSystemMetrics(23) != 0 ? 2 : 1) < 0; };
    public Action LetGo; // what the pill does when the button is let go
    bool byHand;         // the button was down when the drag began: not so for messages that a program sends

    public bool CanDrag { get { return !Locked && !locked && map != null && !map.Upright; } }

    public bool Drag(int x, int shake)
    {
        if (!CanDrag || !Held && Math.Abs(x - grabX) < shake) return false; // a hand that shakes while it clicks
        if (Held && Escaped()) { Cancel(); return false; }
        if (!Held)
        {
            LetHold(); // moved before it was held long enough
            X = ShownX; // caught while it was gliding
            Escaped(); // what was pressed before does not count
            if (second) TakeApart();
            second = false;
            chosenUntil = 0;
            CloseFaces();
            if (dots != null) dots.Hide();
            byHand = ButtonIsDown();
        }
        Held = true;
        gliding = false;
        Beat(true); // it looks after the button
        Leash(true);
        int to = Math.Max(map.Bar.Left, Math.Min(X + x - grabX, map.Bar.Right - width));
        bool moved = to != X;
        X = to;
        if (moved && lifted) { lifted = false; DropRing(); } // it is on its way
        ShowWhere();
        return moved;
    }

    // The user lets go. It settles in the nearest free place; call Find or Look for it afterwards.
    public bool Drop()
    {
        if (!Held) return false;
        HideLanding();
        Leash(false);
        lifted = false;
        int at = X;
        if (apart)
        {
            bool there = OverBar();
            Held = false;
            if (there) PutDown(at); else { LetAim(); PutBack(); }
            return true;
        }
        Held = false;
        if (Join()) return true; // put onto another one
        var now = Again(map);
        if (now == null) return true;
        map = now;
        var me = map.Find(window);
        if (me == null) return true;
        BarArrange.Drop(map.Pills, me, at, map.Facts, Snap);
        Settled(me);
        return true;
    }

    // The homes that a drop has led to are told to everybody, and kept.
    void Settled(BarPill me)
    {
        foreach (var p in map.Pills)
        {
            if (p == me || !p.Moved) continue;
            // written at once, so that everybody arranges by the same facts, and then told, so that it is remembered
            int flags = BarApi.Read(p.Window, BarMap.Mark, 0) & ~BarMap.AutoFlag;
            BarApi.Write(p.Window, BarMap.HomeMark, p.Home);
            BarApi.Write(p.Window, BarMap.Mark, flags);
            BarApi.PostMessage(p.Window, homeMessage, new IntPtr(p.Home), new IntPtr(map.IsDock ? 1 : 0));
        }
        Home = Part(me.Home);
        Tell();
        TellOthers(lookMessage);
        Changed();
    }

    public void SetLocked(bool locked)
    {
        if (Locked == locked) return;
        if (Held) Drop();
        Locked = locked;
        if (locked && map != null) Home = Part(X); // exactly where it is now
        if (window != IntPtr.Zero) { Tell(); TellOthers(lookMessage); }
        Changed();
        Look();
    }

    // back to the place it had before it was ever moved
    public void Reset()
    {
        Home = -1;
        Locked = false;
        Stack = Turn = 0;
        if (window != IntPtr.Zero) { Tell(); TellOthers(lookMessage); }
        Changed();
        Look();
    }

    // The messages that pills and the hub send. True when this was one of them.
    public bool Hear(uint message, IntPtr w, IntPtr l)
    {
        if (message == 0) return false;
        if (HearShared(message, w, l)) return true;
        if (message == lookMessage) { Look(); return true; }
        if (message == toneMessage) { BarWatch.LookAtTone(); return true; }
        if (message == outMessage) { TakeOut(); return true; }
        if (message == putMessage) { Put(w, (int)l.ToInt64()); return true; }
        if (message == lockMessage) { SetLocked(w != IntPtr.Zero); return true; }
        if (message != homeMessage) return false;
        int home = (int)w.ToInt64() == -1 ? -1 : Part((int)w.ToInt64()); // -1: as if it was never moved
        if (l != IntPtr.Zero) DockHome = home; else TaskbarHome = home;
        Changed();
        Look();
        return true;
    }

    // Another pill has found that the text has to be dark now, or light.
    internal static void TellTone(IntPtr tray)
    {
        BarApi.EnumProc tell = delegate(IntPtr h, IntPtr data) { if (BarApi.Read(h, BarMap.Mark, -1) >= 0) BarApi.PostMessage(h, toneMessage, IntPtr.Zero, IntPtr.Zero); return true; };
        for (IntPtr child = BarApi.FindWindowEx(tray, IntPtr.Zero, null, null); child != IntPtr.Zero; child = BarApi.FindWindowEx(tray, child, null, null)) tell(child, IntPtr.Zero);
        if (BarMap.Windows11) BarApi.EnumWindows(tell, IntPtr.Zero); // there they lie on top of the bar
    }

    // Where the pills lie on top of the taskbar, the bar comes up whenever it is clicked or Start or Search opens, and while it
    // is in front no other window gets over it. Only the windows that it owns stay above it, so the pill is made one of those.
    static IntPtr OwnerOn(BarMap map) { return map.HoldsPills || map.IsDock ? IntPtr.Zero : map.Tray; }

    // over the bar, without taking the bar along
    public static void Raise(IntPtr window) { BarApi.SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200); }

    // and if the bar has come above it all the same
    public static bool Covered(IntPtr window, IntPtr tray)
    {
        for (int i = 0; i < 1000 && window != IntPtr.Zero; i++)
        {
            window = BarApi.GetWindow(window, 3); // the next one up
            if (window == tray) return window != IntPtr.Zero;
        }
        return false;
    }

    // Inside the taskbar its other parts can come to lie over the pill. Pills do not mind each other.
    public static void KeepOnTop(IntPtr window)
    {
        for (IntPtr above = BarApi.GetWindow(window, 3); above != IntPtr.Zero; above = BarApi.GetWindow(above, 3))
        {
            if (BarApi.Read(above, BarMap.Mark, -1) >= 0 || BarApi.Read(above, BarMap.PartMark, 0) != 0) continue;
            BarApi.SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            return;
        }
    }
}

// Tells when the taskbar or the dock may have changed, so that nobody has to keep looking, and keeps the text of the pill
// readable on it. Needs a message loop.
sealed class BarWatch : IDisposable
{
    const uint Soon = 60, Again = 1000, Seldom = 5000; // milliseconds
    static readonly uint[] ToneSoon = { 120, 300, 500 }; // after a window has changed: it takes a moment to settle
    static readonly List<BarWatch> all = new List<BarWatch>(); // the pills of this program
    internal static Func<IntPtr> Front = BarApi.GetForegroundWindow; // the tests have one of their own
    readonly BarApi.EventProc heard, front, placed; // held so that they are not collected while Windows calls them
    readonly BarApi.TimerProc rang, toneRang;
    readonly Action changed, redraw;
    readonly Func<IntPtr> pill;
    readonly BarTone tone;
    readonly List<IntPtr> hooks = new List<IntPtr>();
    IntPtr tray, timer, toneTimer, frontWindow, frontHook;
    bool frontFull;
    bool settling;
    int toneStep = ToneSoon.Length;

    // "changed": look for a place again. "pill": the window of the pill while its colours matter, which is while it lies on
    // the Windows taskbar and is not lit up; else zero. "redraw": the text has to have another colour, or the pill another plate.
    public BarWatch(Action changed, BarTone tone, Func<IntPtr> pill, Action redraw)
    {
        this.changed = changed;
        this.tone = tone;
        this.pill = pill;
        this.redraw = redraw;
        heard = delegate(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time)
        {
            if (item != 0 || child != 0 || window == IntPtr.Zero) return; // windows, not carets or pointers
            settling = true;
            Ring(Soon); // several things change together, so it waits for the last of them
            if (what == 3) WatchFront();
            if (tone.Sample) ToneMayChange();
        };
        front = delegate { if (tone.Sample) ToneMayChange(); };
        placed = delegate(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time)
        {
            if (item != 0 || child != 0 || window != frontWindow || BarApi.IsZoomed(window) == frontFull) return;
            frontFull = !frontFull;
            ToneMayChange();
        };
        rang = delegate
        {
            // An app shows its button only a moment after its window: look once more. Then only now and then.
            Ring(settling ? Again : Seldom);
            settling = false;
            Follow();
            this.changed();
            ClearUp();
        };
        toneRang = delegate { ReadTone(); };
        all.Add(this);
        Follow();
        WatchFront();
        Ring(Seldom);
        ToneRing(1);
    }

    // .NET clears up only when as much is left over as the cache of the processor holds, often more than 10 MB. A pill leaves
    // so little that this takes an hour, and it grows all the while. Clearing up after each MB takes a few milliseconds.
    static long kept;
    internal static void ClearUp()
    {
        if (GC.GetTotalMemory(false) - kept < 1 << 20) return;
        GC.Collect();
        kept = GC.GetTotalMemory(false);
    }

    void Ring(uint after)
    {
        if (timer != IntPtr.Zero) BarApi.KillTimer(IntPtr.Zero, timer);
        timer = BarApi.SetTimer(IntPtr.Zero, IntPtr.Zero, after, rang);
    }

    void ToneRing(uint after)
    {
        if (toneTimer != IntPtr.Zero) BarApi.KillTimer(IntPtr.Zero, toneTimer);
        toneTimer = BarApi.SetTimer(IntPtr.Zero, IntPtr.Zero, after, toneRang);
    }

    void ToneMayChange()
    {
        tone.Stir();
        toneStep = 1;
        ToneRing(ToneSoon[0]);
    }

    internal static void LookAtTone() { foreach (var watch in all) watch.ToneRing(1); }

    internal static void SamplingChanged(BarTone mode)
    {
        foreach (var watch in all)
            if (watch.tone == mode)
            {
                watch.WatchFront();
                if (mode.Sample) watch.ToneRing(1);
            }
    }

    // the theme, the accent colour or the place of the pill has changed
    public void LookAtToneSoon() { ToneMayChange(); }

    void ReadTone()
    {
        IntPtr window = pill();
        Rectangle bar, box;
        bool news = false;
        if (window != IntPtr.Zero && BarApi.TryBox(tray, out bar) && BarApi.TryBox(window, out box))
            news = tone.Read(tray, bar, box, delegate { BarPlace.TellTone(tray); });
        ToneRing(toneStep < ToneSoon.Length && !(window != IntPtr.Zero && tone.Unsure) ? ToneSoon[toneStep++] : (uint)tone.Pause);
        if (news) redraw();
    }

    // Windows gives no notice that a window was maximized, only that something has another place, and that for everything on
    // the screen. So only the window in front is listened to: a taskbar program paints the bar anew then.
    void WatchFront()
    {
        // Only Automatic depends on maximized windows. Theme notices and
        // the fallback theme check still work with the other backgrounds.
        IntPtr now = tone.Sample ? Front() : IntPtr.Zero;
        if (now == frontWindow && frontHook != IntPtr.Zero) return;
        if (frontHook != IntPtr.Zero) BarApi.UnhookWinEvent(frontHook);
        frontHook = IntPtr.Zero;
        frontWindow = now;
        uint process, thread = now == IntPtr.Zero ? 0 : BarApi.GetWindowThreadProcessId(now, out process);
        if (thread == 0) return;
        frontFull = BarApi.IsZoomed(now);
        frontHook = BarApi.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, placed, 0, thread, 0);
    }

    // Explorer can start again and have another taskbar
    void Follow()
    {
        IntPtr now = BarApi.FindWindow("Shell_TrayWnd", null);
        if (now == tray && hooks.Count > 0) return;
        Unhook();
        tray = now;
        hooks.Add(BarApi.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, heard, 0, 0, 2)); // another app in front: one may have opened or closed
        hooks.Add(BarApi.SetWinEventHook(0x000B, 0x000B, IntPtr.Zero, front, 0, 0, 2)); // a window has been moved
        hooks.Add(BarApi.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, front, 0, 0, 2)); // minimized, or restored
        uint process, thread = now == IntPtr.Zero ? 0 : BarApi.GetWindowThreadProcessId(now, out process);
        if (thread == 0) return;
        BarApi.GetWindowThreadProcessId(now, out process);
        hooks.Add(BarApi.SetWinEventHook(0x8002, 0x8004, IntPtr.Zero, heard, process, thread, 2)); // shown, hidden, another order
        hooks.Add(BarApi.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, heard, process, thread, 2)); // moved or resized
    }

    void Unhook()
    {
        foreach (var hook in hooks) BarApi.UnhookWinEvent(hook);
        hooks.Clear();
    }

    public void Dispose()
    {
        all.Remove(this);
        Unhook();
        if (frontHook != IntPtr.Zero) BarApi.UnhookWinEvent(frontHook);
        frontHook = IntPtr.Zero;
        if (timer != IntPtr.Zero) BarApi.KillTimer(IntPtr.Zero, timer);
        if (toneTimer != IntPtr.Zero) BarApi.KillTimer(IntPtr.Zero, toneTimer);
        timer = toneTimer = IntPtr.Zero;
    }
}
