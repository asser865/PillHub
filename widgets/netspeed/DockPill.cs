// What every pill shares: finding its place on the rustyfiles dock or the Windows taskbar, matching its look,
// text style, menu and dragging.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

abstract class DockPill : Layer
{
    public static readonly string Exe = Assembly.GetExecutingAssembly().Location;

    // Physical pixels, measured on the dock at 125% scaling and fitted to other scales by D(): the islands are
    // 54 px tall and sit 4 px below the top of their window. Sideways their place inside the window varies, so it
    // is read from the window (ReadIsland).
    static int D(int at125) { return (int)Math.Round(at125 * Paint.Scale / 1.25f); }
    static int IslandInset { get { return D(4); } }
    static int Gap { get { return D(6); } }
    static int IslandHeight { get { return D(54); } }
    const int TickTimer = 1, FadeTimer = 2, SettleTimer = 3, TrimTimer = 4, WarmTimer = 5, FollowTimer = 6, ClickTimer = 7;
    const double SolidSeconds = 0.06, ClearSeconds = 0.17; // the dock turns solid at once and clears more gently

    // While no window is maximized the dock's islands are glass: the backdrop dimmed to 80% under a 10% dark
    // tint (rustyfiles' default look). Laid flat, that is this colour at 28% opacity.
    static readonly Color Clear = Color.FromArgb(72, 7, 7, 9);

    // text style choices: sizes of the figures at 100% scaling, and Segoe UI weights
    static readonly float[] Sizes = { 11.5f, 13, 14.5f, 15.5f };
    static readonly string[] Families = { "Segoe UI Light", "Segoe UI", "Segoe UI Semibold", "Segoe UI" };
    static readonly FontStyle[] Styles = { FontStyle.Regular, FontStyle.Regular, FontStyle.Regular, FontStyle.Bold };
    // the first is "automatic" (white or dark, whichever reads on the dock), the last opens the colour dialog
    static readonly Color[] Swatches = {
        Color.Empty, Color.White, Color.FromArgb(0xA8, 0xA8, 0xAD), Color.FromArgb(0x5A, 0xA9, 0xFF), Color.FromArgb(0x4C, 0xD9, 0x7B),
        Color.FromArgb(0xFF, 0xD4, 0x3B), Color.FromArgb(0xFF, 0x8A, 0x3D), Color.FromArgb(0xFF, 0x6F, 0xAE), Color.Transparent };

    Color textColour = Color.Empty; // Empty follows the dock
    int textSize = 1, textWeight;
    IntPtr customColours, colourDialog;
    Native.WndProc colourHook;
    bool choosing;

    readonly bool left; // which end of the taskbar this pill lives on
    readonly string positionFile;
    readonly Stopwatch clock = Stopwatch.StartNew();
    Native.EventProc onEvent;
    readonly List<IntPtr> hooks = new List<IntPtr>();
    IntPtr island, frontHook, dockHook, front;
    uint dockProcess;
    bool frontZoomed;

    int innerInset, islandWidth; // empty pixels in the dock's window on the side facing the pill
    double nextSearch, nextRaise, nextColourRead, zoomSeen, zoomGone, lastEvaluate;
    bool stripFollows = true; // the dock turns solid for a maximized window, as far as is known
    int settleStep;

    Color solidBack = Paint.Surface, readBack = Paint.Surface; // the dock's solid colour, and the one last read
    Color back = Clear, ink = Color.White, fromBack, fromInk, toBack, toInk;
    bool solid, fading, hidden, started;
    double fadeStart, fadeSeconds;

    // the Windows taskbar, used when there is no rustyfiles dock
    bool onTaskbar, dockRunning;
    bool upright;          // the bar stands at the left or right edge of the screen
    bool onBar;            // the pill lies on the bar, not dragged off it
    bool lightBar, over;
    IntPtr tray, trayHook;
    Native.RECT bar;
    string savedHost = "dock";
    int snapX;             // where the pill rests when it has not been dragged
    int snapY;             // and how low
    int snapMin, snapMax;  // the room a locked pill has without covering anything
    int shownX, shownY, shownWidth;
    int slot;              // the widget's width: it only grows, so the app buttons beside it stay still

    // On the Windows 10 taskbar the locked speed pill is a widget: inside the bar, in a slot of its own.
    bool Widget { get { return onTaskbar && !left && locked && !upright && !Taskbar.Windows11; } }

    bool locked = true, dragging, moved, tracking;
    bool clickWaits; // a click that has not been acted on yet, for it may become a double click
    int clickClosed; // the panel the last click has closed
    Native.POINT grab;
    int grabX, grabY;
    int? savedX, savedY;
    protected Menu menu;
    Tip tip;
    Process panel;
    IntPtr panelHost;           // the window that listens there, once it is ready
    int panelOpen, panelWanted; // what it shows, and what it has been asked for but does not show yet
    int panelLeft, pressedOn;   // the panel that last closed by itself, and the one a press of the button found open
    double panelLeftAt = -1;

    protected double Now { get { return clock.Elapsed.TotalSeconds; } }

    protected DockPill(bool left, string positionFileName)
    {
        this.left = left;
        textWeight = UsualWeight;
        innerInset = left ? 13 : 4; // until the dock has been read
        positionFile = Path.Combine(Store.Folder, positionFileName);
    }

    // on the Windows taskbar the pills have their own design; on the dock they look like its islands
    protected bool TaskbarLook { get { return onTaskbar; } }

    // What both pills share on the taskbar, so that they read as one set: the rings are as far from the
    // text, and nearly as large, and the two lines of text stand level.
    protected static int BarRing { get { return Paint.Px(30); } }
    protected static int BarGap { get { return Paint.Px(10); } }

    // Where the letters of a line (0 or 1) stand: as far apart as the lines of the Windows clock, and with the capitals
    // and figures of the two together in the middle.
    protected float BarLine(Graphics g, Font big, int line)
    {
        float tall = CapHeight(big);
        float pitch = (float)Math.Round(Math.Min(Paint.LineHeight(g, big) + Paint.Px(1.5f), Height - tall - Paint.Px(3)));
        return (float)Math.Round((Height - pitch - tall) / 2 + tall) + line * pitch;
    }

    // The top of a text whose letters stand there. On screen a font is drawn at a whole number of pixels, and so is the
    // height of its letters.
    protected static float Above(float stands, Font font)
    {
        return (float)(Math.Round(stands) - Math.Round(Math.Round(font.Size) * Paint.Ascent(font) / font.Size));
    }

    protected static float CapHeight(Font font) { return font.Size * 0.7f; } // Segoe UI

    // ---- what each pill provides ----

    protected virtual int LeadIn(int side, int height) { return side; } // the room before the content
    protected virtual int TailOut(int side, int height) { return side; } // and after it
    protected virtual int TaskbarPadding { get { return 8; } }          // the room at each end on the taskbar
    protected abstract string Title { get; }
    protected virtual int UsualWeight { get { return 2; } }              // the text weight until another is chosen
    protected virtual Color UsualLight { get { return Color.White; } }   // and the colour on a dark bar
    // width of the content between the rounded ends
    protected abstract float Measure(Graphics g, Font big, Font small);
    protected abstract void Draw(Graphics g, Font big, Font small, Color ink, float x, float width);
    protected abstract void Tick();
    protected abstract string Summary();                  // the hover text
    protected abstract void MenuItems(Menu popup);        // the pill's own entries, above the shared ones
    protected virtual void MoreMenuItems(Menu popup) { }  // below the shared ones, above Exit
    protected virtual void Clicked() { }                  // a single left click while no panel is open; otherwise it closes that
    protected virtual int ClickWait { get { return 0; } } // milliseconds a click waits for a second one
    protected virtual void DoubleClicked(int closed) { }  // closed: the panel that the first of the two clicks has closed
    protected abstract int UsualPanel { get; }            // the panel behind a single click
    protected virtual void PointedAt() { }                // the pointer came onto the pill; the hover card follows soon
    protected virtual Tip MakeTip() { return new Tip(); }
    protected virtual void Closing() { }
    protected virtual void Moved() { }                    // the pill is somewhere else now, or another width
    protected abstract string[] Lines();                  // what fits on a bar standing at the side of the screen
    protected virtual bool Other(uint m, IntPtr w, IntPtr l) { return false; }

    public void Start()
    {
        LoadPosition();
        Create(Title, 0x08000000); // never takes focus
        onEvent = WindowEvent;
        // foreground window, end of a move or resize, minimize start and end
        hooks.Add(Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, onEvent, 0, 0, 2));
        hooks.Add(Native.SetWinEventHook(0x000B, 0x000B, IntPtr.Zero, onEvent, 0, 0, 2));
        hooks.Add(Native.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, onEvent, 0, 0, 2));
        Watch(Native.GetForegroundWindow());

        ChooseHost();
        Tick();
        Evaluate();
        fading = false;
        Native.KillTimer(Handle, (IntPtr)FadeTimer);
        back = solid ? solidBack : Clear;
        ink = solid ? Readable(solidBack) : Color.White;
        started = true;
        Render();
        if (!hidden) Native.ShowWindow(Handle, 8);
        Native.SetTimer(Handle, (IntPtr)TickTimer, 1000, IntPtr.Zero);
        Native.SetTimer(Handle, (IntPtr)TrimTimer, 8000, IntPtr.Zero);
    }

    // ---- drawing ----

    // redraws after the content changed, unless a fade is about to do it anyway
    protected void Changed() { if (started && !fading) Render(); }

    int PillHeight()
    {
        if (!onTaskbar) return IslandHeight;
        return Math.Max(Paint.Px(20), Math.Min(IslandHeight, bar.Bottom - bar.Top - Paint.Px(4)));
    }

    // on the taskbar the pill is only its text, like the clock; dragged off it, it needs a body of its own
    Color Backdrop()
    {
        if (!onTaskbar) return back;
        if (!onBar) return Paint.Surface;
        if (over || dragging) return Color.FromArgb(lightBar ? 120 : 28, 255, 255, 255);
        return Color.FromArgb(1, 0, 0, 0); // looks empty but still takes the mouse
    }

    Color TextColour()
    {
        if (!textColour.IsEmpty) return textColour;
        var automatic = !onTaskbar ? ink : onBar && lightBar ? Color.FromArgb(0x11, 0x12, 0x16) : Color.White;
        return automatic.ToArgb() == Color.White.ToArgb() ? UsualLight : automatic;
    }

    void Render()
    {
        if (upright) { RenderUpright(); return; }
        int height = PillHeight();
        float size = Sizes[textSize];
        var g = G ?? Surface(1, 1);
        // two lines of text have to fit, however low the taskbar is
        float tall = 2 * Paint.LineHeight(g, Paint.Font(Families[textWeight], size, Styles[textWeight]));
        if (tall > height - 2) size *= (height - 2) / tall;
        var big = Paint.Font(Families[textWeight], size, Styles[textWeight]);
        var small = Paint.Font(Families[textWeight], size * 11 / 13, Styles[textWeight]);
        float content = Measure(g, big, small);
        int side = Paint.Px(onTaskbar ? TaskbarPadding : 18);
        int lead = LeadIn(side, height);
        int tail = TailOut(side, height);
        int width = lead + (int)Math.Ceiling(content) + tail;
        if (Widget)
        {
            slot = Math.Max(slot, width);
            lead += (slot - width) / 2;
            tail += (slot - width) - (slot - width) / 2;
            width = slot;
        }

        g = Surface(width, height);
        var box = new RectangleF(0, 0, width, height);
        float radius = onTaskbar ? Paint.Px(6) : height / 2f; // fully round ends, like the dock islands
        var fill = Backdrop();
        Paint.Fill(g, box, radius, fill);
        // the glass islands catch a little light on their edge
        int rim = onTaskbar ? 0 : 26 * (255 - fill.A) / (255 - Clear.A);
        if (rim > 0) Paint.Outline(g, box, radius, Color.FromArgb(Math.Min(rim, 26), 255, 255, 255));

        Draw(g, big, small, TextColour(), lead, width - lead - tail);
        Place();
    }

    // a bar at the side of the screen is narrow: short lines, one under the other
    void RenderUpright()
    {
        var lines = Lines();
        int width = Math.Max(Paint.Px(36), bar.Right - bar.Left - Paint.Px(4));
        float size = Sizes[textSize] - 1.5f;
        var g = G ?? Surface(1, 1);
        var font = Paint.Font(Families[textWeight], size, Styles[textWeight]);
        float widest = 1;
        foreach (var line in lines) widest = Math.Max(widest, Paint.Width(g, line, font));
        if (widest > width - Paint.Px(4)) font = Paint.Font(Families[textWeight], size * (width - Paint.Px(4)) / widest, Styles[textWeight]);
        float high = Paint.LineHeight(g, font);

        g = Surface(width, (int)Math.Ceiling(high * lines.Length) + Paint.Px(6));
        Paint.Fill(g, new RectangleF(0, 0, Width, Height), Paint.Px(6), Backdrop());
        var colour = TextColour();
        for (int i = 0; i < lines.Length; i++)
            Paint.Text(g, lines[i], font, colour, (Width - Paint.Width(g, lines[i], font)) / 2, Paint.Px(3) + i * high);
        Place();
    }

    void Hide()
    {
        if (hidden) return;
        hidden = true;
        Native.ShowWindow(Handle, 0);
        if (tip != null) tip.Hide();
    }

    // Keeps the pill on its bar and out of the way of full-screen apps, then puts it on screen.
    public void Place()
    {
        if (Handle == IntPtr.Zero) return;
        // Locked onto the Windows 10 taskbar, the pill is part of it: it stays when Start opens, hides and slides
        // with the bar, and a full-screen app covers both.
        Attach(onTaskbar && locked && !Taskbar.Windows11 ? tray : IntPtr.Zero);
        if (!Child && FullScreenAppInFront()) { Hide(); return; }

        int screenW = Native.GetSystemMetrics(0), screenH = Native.GetSystemMetrics(1);
        int x, line;
        if (!onTaskbar) DockSpot(out x, out line);
        else if (!TaskbarSpot(out x, out line)) { Hide(); return; } // the taskbar is tucked away
        snapX = x;
        snapY = line;

        x = savedX ?? x;
        int y = savedY ?? line;
        if (locked && !upright) x = Math.Max(snapMin, Math.Min(x, snapMax)); // never over what the bar holds
        X = Math.Max(0, Math.Min(x, screenW - Width));
        Y = Math.Max(0, Math.Min(y, screenH - Height));

        if (onTaskbar)
        {
            int cx = X + Width / 2, cy = Y + Height / 2;
            bool lies = cx >= bar.Left && cx < bar.Right && cy >= bar.Top && cy < bar.Bottom;
            if (lies != onBar && started) { onBar = lies; Render(); return; }
            onBar = lies;
        }

        Present();
        if (hidden && started) { hidden = false; Native.ShowWindow(Handle, 8); Raise(); }
        if (X != shownX || Y != shownY || Width != shownWidth)
        {
            shownX = X;
            shownY = Y;
            shownWidth = Width;
            Moved();
        }
    }

    // next to the dock's island: by the tray and clock, or by Start on the left
    void DockSpot(out int x, out int line)
    {
        Native.RECT dock;
        bool found = Island(out dock);
        line = found ? dock.Top + IslandInset : Native.GetSystemMetrics(1) - D(58); // level with the islands
        if (found && dock.Right - dock.Left != islandWidth)
        {
            islandWidth = dock.Right - dock.Left; // icons came or went: read the island again shortly
            nextColourRead = Math.Min(nextColourRead, Now + 0.5);
        }
        if (left) x = (found ? dock.Right - innerInset : D(396)) + Gap;
        else x = (found ? dock.Left + innerInset : Native.GetSystemMetrics(0) - D(450)) - Gap - Width;
        snapMin = left ? x : 0; // never over the dock's own island
        snapMax = left ? Native.GetSystemMetrics(0) : x;
    }

    // On the Windows taskbar the pills go where nothing is: the speed pill as far right as it fits, the prayer
    // pill at the left when there is room by the Start button, and otherwise next to the speed pill.
    bool TaskbarSpot(out int x, out int y)
    {
        x = y = 0;
        Native.RECT notify, other;
        if (tray == IntPtr.Zero || !Taskbar.Read(tray, out bar, out notify)) return false;
        int screenW = Native.GetSystemMetrics(0), screenH = Native.GetSystemMetrics(1);
        int wide = bar.Right - bar.Left, high = bar.Bottom - bar.Top;
        // an auto-hiding bar slides off the screen, and the pill goes with it
        if (upright ? Math.Min(bar.Right, screenW) - Math.Max(bar.Left, 0) < wide / 2 : Math.Min(bar.Bottom, screenH) - Math.Max(bar.Top, 0) < high / 2) return false;

        snapMin = 0;
        snapMax = screenW;
        if (Widget)
        {
            Taskbar.Release(this);
            if (Taskbar.Reserve(Width + Gap))
            {
                x = snapMin = snapMax = Taskbar.SlotRight - Gap / 2 - Width;
                y = bar.Top + (high - Height) / 2;
                return true;
            }
        }
        else if (!left) Taskbar.Reserve(0);
        if (upright)
        {
            x = bar.Left + (wide - Width) / 2;
            y = (left && Neighbour(out other) ? other.Top : notify.Top) - Height - Gap;
            return true;
        }
        y = bar.Top + (high - Height) / 2;
        var taken = Taskbar.Taken(tray);
        if (taken != null)
        {
            var used = new List<Span>(taken);
            if (left && Neighbour(out other)) used.Add(new Span(other.Left, other.Right, false));
            int from, to;
            bool afterApps;
            int need = Width + 2 * Gap;
            Taskbar.Uses(this, need);
            if (Taskbar.FreeStretch(used, bar.Left, bar.Right, need, savedX, !left, out from, out to, out afterApps))
            {
                snapMin = from + Gap;
                snapMax = to - Gap - Width;
                x = left && !afterApps ? snapMin : snapMax;
                return true;
            }
            Taskbar.MakeRoom(this, need);
        }
        else if (left && Taskbar.FreeOnTheLeft)
        {
            x = snapMin = bar.Left + D(10) + (Taskbar.Widgets ? D(200) : 0);
            return true;
        }
        x = snapMax = (left && Neighbour(out other) ? other.Left : notify.Left) - Gap - Width;
        return true;
    }

    // the speed pill's window, while it is on the bar
    bool Neighbour(out Native.RECT r)
    {
        r = new Native.RECT();
        IntPtr other = Native.FindWindowEx(tray, IntPtr.Zero, ClassName, "NetSpeedPill");
        if (other == IntPtr.Zero) other = Native.FindWindow(ClassName, "NetSpeedPill");
        if (other == IntPtr.Zero || !Native.IsWindowVisible(other) || !Native.GetWindowRect(other, out r)) return false;
        int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        return cx >= bar.Left && cx < bar.Right && cy >= bar.Top && cy < bar.Bottom;
    }

    // ---- which bar ----

    // the rustyfiles dock when it is there, otherwise the Windows taskbar
    void ChooseHost()
    {
        IntPtr shell = Taskbar.Find();
        Native.RECT island;
        bool dock = Island(out island) || (shell == IntPtr.Zero && dockRunning);
        bool taskbar = !dock && shell != IntPtr.Zero;
        if (!taskbar && !dock && onTaskbar) { tray = IntPtr.Zero; return; } // Explorer is restarting: wait for its bar

        bool changed = taskbar != onTaskbar;
        onTaskbar = taskbar;
        if (taskbar) Taskbar.Apply();
        else LeaveBar();
        if (taskbar)
        {
            if (shell != tray) Follow(shell);
            Native.RECT notify;
            Taskbar.Read(tray, out bar, out notify);
        }
        bool stands = taskbar && bar.Bottom - bar.Top > bar.Right - bar.Left;
        if (stands != upright) changed = true;
        upright = stands;

        string host = taskbar ? "taskbar" : "dock";
        if (savedHost != host)
        {
            savedHost = host; // a spot dragged to on one bar means nothing on the other
            savedX = savedY = null;
        }
        if (!changed) return;

        Native.KillTimer(Handle, (IntPtr)FadeTimer);
        nextRaise = 0;
        slot = 0;
        fading = solid = over = false;
        back = Clear;
        ink = Color.White;
        nextColourRead = Now + 0.3;
        if (taskbar) Native.SetTimer(Handle, (IntPtr)FollowTimer, 200, IntPtr.Zero);
        else
        {
            Native.KillTimer(Handle, (IntPtr)FollowTimer);
            Follow(IntPtr.Zero);
        }
        Changed();
    }

    // watches the taskbar for sliding and resizing
    void Follow(IntPtr window)
    {
        tray = window;
        if (trayHook != IntPtr.Zero) Native.UnhookWinEvent(trayHook);
        trayHook = IntPtr.Zero;
        if (window == IntPtr.Zero) return;
        uint pid;
        uint thread = Native.GetWindowThreadProcessId(window, out pid);
        if (thread != 0) trayHook = Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, onEvent, pid, thread, 2);
    }

    void BarMoved()
    {
        Native.RECT now;
        if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out now)) return;
        if (now.Left != bar.Left || now.Top != bar.Top || now.Right != bar.Right || now.Bottom != bar.Bottom)
        {
            bool resized = now.Right - now.Left != bar.Right - bar.Left || now.Bottom - now.Top != bar.Bottom - bar.Top;
            bar = now;
            if (resized) { upright = bar.Bottom - bar.Top > bar.Right - bar.Left; Changed(); }
            Place();
        }
        else
        {
            if (Widget)
            {
                int before = Taskbar.SlotRight;
                Taskbar.Apply(); // Explorer lays the bar out again now and then
                if (Taskbar.SlotRight != before) Place();
            }
            if (!hidden && (Child ? Buried() : Covered())) Raise();
        }
    }

    // gives the taskbar back what this pill took from it
    void LeaveBar()
    {
        Taskbar.Release(this);
        if (!left) Taskbar.Reserve(0);
    }

    // inside the taskbar: is one of its own parts lying over the pill?
    bool Buried()
    {
        for (IntPtr above = Native.GetWindow(Handle, 3); above != IntPtr.Zero; above = Native.GetWindow(above, 3))
            if (Native.ClassOf(above) != ClassName) return true;
        return false;
    }

    // a click on the taskbar brings it above the pill
    bool Covered()
    {
        IntPtr above = Handle;
        for (int i = 0; i < 200; i++)
        {
            above = Native.GetWindow(above, 3); // GW_HWNDPREV: the next window up
            if (above == IntPtr.Zero) return false;
            if (above == tray) return true;
        }
        return false;
    }

    // whether the text should be dark or light is read from the bar right next to the pill, so it follows the
    // Windows theme, the accent colour and whatever shows through
    void ReadBar()
    {
        nextColourRead = Now + 3;
        if (hidden || !onBar) return;
        int x = upright ? bar.Left + 1 : X >= bar.Left + 4 ? X - 3 : X + Width + 2;
        int y = upright ? Math.Max(bar.Top, Y - 3) : bar.Top + 2;
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        uint pixel = Native.GetPixel(screen, x, y);
        Native.ReleaseDC(IntPtr.Zero, screen);
        if (pixel == 0xFFFFFFFF) return;
        bool light = 0.299 * (pixel & 0xFF) + 0.587 * (pixel >> 8 & 0xFF) + 0.114 * (pixel >> 16 & 0xFF) > 150;
        if (light == lightBar) return;
        lightBar = light;
        Changed();
    }

    void Raise()
    {
        if (menu != null) return;
        nextRaise = Now + 5;
        // top of the taskbar's parts, or HWND_TOPMOST
        IntPtr behind = new IntPtr(Child ? 0 : -1);
        if (!onTaskbar && island != IntPtr.Zero && Native.IsWindowVisible(island))
        {
            // Right behind the dock's island, never over it: the dock keeps its dark strip next to the island, and
            // with a pill in between it laid that strip over everything, the pill and its own island included.
            if (BehindIsland()) return;
            behind = island;
        }
        Native.SetWindowPos(Handle, behind, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // no size, no move, no activate
    }

    // is there nothing but pills between the island and this one?
    bool BehindIsland()
    {
        for (IntPtr above = Native.GetWindow(Handle, 3); above != IntPtr.Zero; above = Native.GetWindow(above, 3))
        {
            if (above == island) return true;
            if (Native.ClassOf(above) != ClassName) return false;
        }
        return false;
    }

    // ---- following the dock ----

    bool Island(out Native.RECT r)
    {
        // looked up once and remembered; searched again only if the window goes away
        r = new Native.RECT();
        if (island != IntPtr.Zero && Native.IsWindowVisible(island) && Native.GetWindowRect(island, out r) && IsIsland(r)) return true;
        if (Now < nextSearch) return false;
        nextSearch = Now + 5;
        island = FindIsland();
        if (island == IntPtr.Zero) return false;
        nextRaise = 0; // a dock that has just come up lies over the pill
        uint pid;
        Native.GetWindowThreadProcessId(island, out pid);
        if (pid != dockProcess)
        {
            dockProcess = pid;
            if (dockHook != IntPtr.Zero) Native.UnhookWinEvent(dockHook);
            // the dock's own windows appearing and disappearing
            dockHook = Native.SetWinEventHook(0x8002, 0x8003, IntPtr.Zero, onEvent, pid, 0, 2);
        }
        return Native.GetWindowRect(island, out r);
    }

    bool IsIsland(Native.RECT r)
    {
        int screenW = Native.GetSystemMetrics(0);
        bool end = left ? r.Left <= 5 && r.Right <= screenW / 2 : r.Right >= screenW - 5 && r.Left >= screenW / 2;
        return end && r.Bottom >= Native.GetSystemMetrics(1) - 5 && r.Bottom - r.Top <= D(110) && r.Right - r.Left > D(40);
    }

    IntPtr FindIsland()
    {
        var dockIds = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("rustyfiles")) { dockIds.Add((uint)p.Id); p.Dispose(); }
        IntPtr result = IntPtr.Zero;
        dockRunning = dockIds.Count > 0;
        if (!dockRunning) return result;
        Native.EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (!dockIds.Contains(pid) || !Native.IsWindowVisible(h) || Native.ClassOf(h) != "GPUI::Window") return true;
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            if (!IsIsland(r)) return true;
            result = h;
            return false;
        }, IntPtr.Zero);
        return result;
    }

    // notices the window in front being maximized or restored with its title bar buttons
    void Watch(IntPtr window)
    {
        if (window == front) return;
        front = window;
        frontZoomed = Native.IsZoomed(window);
        if (frontHook != IntPtr.Zero) Native.UnhookWinEvent(frontHook);
        frontHook = IntPtr.Zero;
        uint pid;
        uint thread = Native.GetWindowThreadProcessId(window, out pid);
        if (thread != 0) frontHook = Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, onEvent, pid, thread, 2);
    }

    void WindowEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (ev >= 0x8000 && (obj != 0 || child != 0)) return; // windows only, not carets and cursors
            if (hook == trayHook)
            {
                if (h == tray) BarMoved();
                return;
            }
            if (hook == frontHook)
            {
                if (h != front || Native.IsZoomed(h) == frontZoomed) return;
                frontZoomed = !frontZoomed;
            }
            if (ev == 0x0003) Watch(h);
            Nudge();
        }
        catch (Exception e) { Store.Log(e); }
    }

    // something moved: look now, and again while the windows and the dock finish changing
    void Nudge()
    {
        if (Now - lastEvaluate > 0.04) Refit();
        settleStep = 0;
        Native.SetTimer(Handle, (IntPtr)SettleTimer, 50, IntPtr.Zero);
    }

    void Refit()
    {
        Evaluate();
        Place();
        if (!hidden) Raise(); // the dock's strip or the taskbar can arrive on top
    }

    // is any window on this screen maximized? (the dock turns solid for the same reason)
    static bool AnyMaximized()
    {
        bool any = false;
        int screenW = Native.GetSystemMetrics(0), screenH = Native.GetSystemMetrics(1);
        Native.EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (!Native.IsZoomed(h) || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            int cloaked;
            if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true; // other virtual desktop
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
            if (cx < 0 || cy < 0 || cx >= screenW || cy >= screenH || Native.ClassOf(h).StartsWith("rustyfiles.")) return true;
            any = true;
            return false;
        }, IntPtr.Zero);
        return any;
    }

    void Evaluate()
    {
        lastEvaluate = Now;
        if (onTaskbar) return;
        IntPtr strip = Native.FindWindow("rustyfiles.DockBackdropLayered", null);
        bool shown = strip != IntPtr.Zero && Native.IsWindowVisible(strip), want;
        if (AnyMaximized())
        {
            // The dock is solid a moment before its strip shows, so the maximized window is the signal. Should the
            // strip not follow, this dock stays glass, and the next window is not taken at its word.
            if (zoomSeen == 0) zoomSeen = Now;
            zoomGone = 0;
            if (shown) stripFollows = true;
            else if (Now - zoomSeen > 1) stripFollows = false;
            want = shown || stripFollows;
        }
        else
        {
            // The dock hides its strip only when its own fade is over. One that stays is believed after a moment.
            zoomSeen = 0;
            if (!shown) zoomGone = 0;
            else if (zoomGone == 0) zoomGone = Now;
            want = shown && Now - zoomGone > 1.5;
        }

        if (want == solid) return;
        solid = want;
        nextColourRead = Now + 0.8;
        if (want) FadeTo(solidBack, Readable(solidBack), 0, SolidSeconds);
        else FadeTo(Clear, Color.White, 0.05, ClearSeconds); // the dock holds its solid look for an instant first
    }

    void FadeTo(Color toColor, Color toText, double delay, double seconds)
    {
        fromBack = back;
        fromInk = ink;
        toBack = toColor;
        toInk = toText;
        fadeStart = Now + delay;
        fadeSeconds = seconds;
        fading = true;
        Native.SetTimer(Handle, (IntPtr)FadeTimer, 15, IntPtr.Zero);
    }

    void Fade()
    {
        double t = Math.Max(0, Math.Min(1, (Now - fadeStart) / fadeSeconds));
        double s = t * t * (3 - 2 * t);
        // mixed weighted by opacity, so a faint colour does not muddy the solid one
        double a = fromBack.A + (toBack.A - fromBack.A) * s;
        Func<int, int, int> channel = delegate(int from, int to)
        {
            double mixed = from * fromBack.A + (to * toBack.A - from * fromBack.A) * s;
            return a <= 0 ? 0 : (int)Math.Round(mixed / a);
        };
        back = Color.FromArgb((int)Math.Round(a), channel(fromBack.R, toBack.R), channel(fromBack.G, toBack.G), channel(fromBack.B, toBack.B));
        ink = Color.FromArgb((int)Math.Round(fromInk.R + (toInk.R - fromInk.R) * s), (int)Math.Round(fromInk.G + (toInk.G - fromInk.G) * s), (int)Math.Round(fromInk.B + (toInk.B - fromInk.B) * s));
        if (t >= 1)
        {
            fading = false;
            Native.KillTimer(Handle, (IntPtr)FadeTimer);
        }
        Render();
    }

    // While solid, reads the dock island's own pixels: its colour, and where it really ends inside its window, which
    // moves with what the island holds. The dock gives none while it is glass, so what was read last stays.
    void ReadIsland()
    {
        nextColourRead = Now + 2;
        if (onTaskbar) return;
        Native.RECT dock;
        if (hidden || zoomGone != 0 || !Island(out dock) || Native.IsHungAppWindow(island)) return;
        int w = dock.Right - dock.Left, h = dock.Bottom - dock.Top, row = IslandInset + IslandHeight / 2;
        if (w < 60 || row >= h) return;
        using (var shot = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        {
            bool ok;
            using (var g = Graphics.FromImage(shot))
            {
                IntPtr dc = g.GetHdc();
                ok = Native.PrintWindow(island, dc, 2); // 2: the window as the compositor shows it
                g.ReleaseHdc(dc);
            }
            if (!ok) return;
            // The colour most of the island has. A single spot will not do: an icon grows under the pointer and spreads
            // over it, and the pill turned as green as the icon.
            Color read;
            if (!MainColour(shot, out read)) return;
            int edge = left ? w - 1 : 0, inward = left ? -1 : 1, empty = 0; // from the side facing the pill
            while (empty < D(40) && (shot.GetPixel(edge + inward * empty, row).ToArgb() & 0xFFFFFF) == 0) empty++;
            if (empty >= D(40)) return;
            // the end of the island itself, not of an icon that hangs over it
            bool bare = Near(shot.GetPixel(edge + inward * (empty + 2), row), read);
            // a colour seen only once may be one the dock is just fading through
            bool steady = read.ToArgb() == readBack.ToArgb();
            readBack = read;
            if (!steady) { nextColourRead = Now + 0.5; return; }
            if (bare && empty != innerInset)
            {
                innerInset = empty;
                if (!fading) Place();
            }
            if (read.ToArgb() == solidBack.ToArgb()) return;
            solidBack = read;
            FadeTo(read, Readable(read), 0, ClearSeconds);
        }
    }

    // The colour of at least half of what the island covers, if there is one. Its window is black around it.
    static bool MainColour(Bitmap shot, out Color colour)
    {
        var counts = new Dictionary<int, int>();
        int all = 0, most = 0, best = 0;
        for (int y = 2; y < shot.Height; y += 5)
            for (int x = 2; x < shot.Width; x += 5)
            {
                int c = shot.GetPixel(x, y).ToArgb() & 0xFFFFFF, n;
                if (c == 0) continue;
                all++;
                counts.TryGetValue(c, out n);
                counts[c] = ++n;
                if (n > most) { most = n; best = c; }
            }
        colour = Color.FromArgb(unchecked(best | (int)0xFF000000));
        return most * 2 >= all && all >= 50;
    }

    static bool Near(Color a, Color b)
    {
        return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 12;
    }

    static Color Readable(Color colour)
    {
        return 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B > 140 ? Color.FromArgb(0x11, 0x12, 0x16) : Color.White;
    }

    bool FullScreenAppInFront()
    {
        IntPtr window = Native.GetForegroundWindow();
        if (window == IntPtr.Zero || window == Handle) return false;
        string c = Native.ClassOf(window);
        // the desktop, the dock, the taskbar, and Alt+Tab or Task View, which fill the screen only for a moment
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "MultitaskingViewFrame" || c == "XamlExplorerHostIslandWindow"
            || c == "ForegroundStaging" || c.StartsWith("rustyfiles.")) return false;
        // with an auto-hiding taskbar an ordinary maximized window covers the whole screen too
        if (Native.IsZoomed(window) && (Native.GetWindowLong(window, -16) & 0x00C00000) == 0x00C00000) return false;
        Native.RECT r;
        Native.GetWindowRect(window, out r);
        return r.Left <= 0 && r.Top <= 0 && r.Right >= Native.GetSystemMetrics(0) && r.Bottom >= Native.GetSystemMetrics(1);
    }

    // ---- the panels, which live in a short-lived process of their own (Panels.cs) ----

    protected bool TipShown { get { return tip != null && tip.Visible; } }

    bool PanelAlive { get { return panel != null && !panel.HasExited; } }

    // the panel that is open or about to be
    protected int PanelShown { get { return !PanelAlive ? Panels.None : panelWanted != Panels.None ? panelWanted : panelOpen; } }

    protected bool PanelRunning { get { return PanelShown != Panels.None; } }

    // gets the process going, so a panel is there at once when it is asked for
    void WarmPanel()
    {
        if (PanelAlive) return;
        ForgetPanel();
        panelWanted = Panels.None;
        panel = Process.Start(new ProcessStartInfo(Exe, "--panels " + Handle.ToInt64().ToString(Store.En) + " " + UsualPanel) { UseShellExecute = false });
    }

    void ForgetPanel()
    {
        if (panel != null) panel.Dispose();
        panel = null;
        panelHost = IntPtr.Zero;
        panelOpen = Panels.None;
    }

    protected void OpenPanel(int which)
    {
        if (tip != null) tip.Hide();
        WarmPanel();
        panelWanted = which;
        Native.AllowSetForegroundWindow(panel.Id);
        // one that is still starting asks for it when it is ready
        if (panelHost != IntPtr.Zero) Native.PostMessage(panelHost, Panels.Show, new IntPtr(which), IntPtr.Zero);
    }

    protected void ClosePanel()
    {
        panelOpen = panelWanted = Panels.None;
        if (panelHost != IntPtr.Zero) Native.PostMessage(panelHost, Panels.Show, IntPtr.Zero, IntPtr.Zero);
    }

    bool HearPanel(uint m, IntPtr w, ref IntPtr result)
    {
        switch (m)
        {
            case Panels.Ready:
                panelHost = w;
                result = (IntPtr)panelWanted;
                return true;
            case Panels.State:
                if (w == IntPtr.Zero && panelOpen != Panels.None) { panelLeft = panelOpen; panelLeftAt = Now; }
                panelOpen = w.ToInt32();
                if (panelOpen == panelWanted) panelWanted = Panels.None;
                return true;
            case Panels.Leaving:
                if (panelWanted != Panels.None) result = (IntPtr)1;
                else ForgetPanel();
                return true;
            default: return false;
        }
    }

    // ---- menu, tip, dragging ----

    void ShowTip()
    {
        if (menu != null || dragging || PanelRunning) return;
        Native.RECT r;
        Native.GetWindowRect(Handle, out r);
        if (tip == null) tip = MakeTip();
        tip.Show(Summary(), r);
    }

    protected void ShowMenu()
    {
        if (tip != null) tip.Hide();
        if (menu != null) menu.Destroy();
        var popup = new Menu();
        MainPage(popup);
        popup.Closed = delegate { if (menu == popup) menu = null; };
        menu = popup;
        popup.Open(Handle);
    }

    void MainPage(Menu popup)
    {
        popup.Clear();
        bool startup = Startup.On;
        MenuItems(popup);
        popup.AddPage("\uE8D2", "Text style", "colour, size and weight", delegate { StylePage(popup); });
        popup.Add("\uE72E", "Lock in place", Widget ? "fixed in its own space by the tray" : !locked ? "drag it anywhere" : onTaskbar ? "fixed on the taskbar" : "fixed beside the dock", locked,
            delegate { locked = !locked; savedX = savedY = null; slot = 0; SavePosition(); Changed(); Place(); });
        if (!Program.InHub) popup.Add("\uE7E8", "Start with Windows", startup ? "opens when you sign in" : "only when you open it", startup,
            delegate { SwitchStartup(!startup); });
        popup.Add("\uE72C", "Reset position", null, null, delegate { savedX = null; savedY = null; SavePosition(); Place(); });
        MoreMenuItems(popup);
        popup.Separator();
        popup.Add("\uE8BB", "Exit", "closes both pills", null, delegate { Program.Exit(); });
    }

    // some security programs stop a program from adding itself to startup: say so instead of doing nothing
    void SwitchStartup(bool on)
    {
        try { Startup.On = on; }
        catch (Exception e)
        {
            Store.Log(e);
            Native.RECT pill;
            Native.GetWindowRect(Handle, out pill);
            new Toast("Start with Windows was not changed", "Windows or your antivirus refused it", pill, delegate { });
        }
    }

    void StylePage(Menu popup)
    {
        popup.Clear();
        popup.AddPage("\uE72B", "Back", null, delegate { MainPage(popup); });
        popup.Separator();
        popup.Colours("Text colour", Swatches, ColourIndex, PickColour);
        popup.Choice("Text size", new[] { "S", "M", "L", "XL" }, delegate { return textSize; }, delegate(int i) { textSize = i; Restyle(); });
        popup.Choice("Text weight", new[] { "Light", "Regular", "Semi", "Bold" }, delegate { return textWeight; }, delegate(int i) { textWeight = i; Restyle(); });
        popup.Separator();
        popup.AddPage("\uE777", "Default text style", null, delegate
        {
            textColour = Color.Empty;
            textSize = 1;
            textWeight = UsualWeight;
            Restyle();
        });
    }

    int ColourIndex()
    {
        if (textColour.IsEmpty) return 0;
        for (int i = 1; i < Swatches.Length - 1; i++)
            if (Swatches[i].ToArgb() == textColour.ToArgb()) return i;
        return Swatches.Length - 1; // one picked in the dialog
    }

    void PickColour(int index)
    {
        if (index < Swatches.Length - 1) textColour = Swatches[index];
        else if (!ChooseColour()) return;
        Restyle();
    }

    // the standard Windows colour dialog, opened in the middle of the screen
    bool ChooseColour()
    {
        if (choosing) { Native.SetForegroundWindow(colourDialog); return false; }
        if (colourHook == null) colourHook = CentreDialog;
        if (customColours == IntPtr.Zero)
        {
            customColours = Marshal.AllocHGlobal(64);
            for (int i = 0; i < 16; i++) Marshal.WriteInt32(customColours, i * 4, 0xFFFFFF);
        }
        Color start = textColour.IsEmpty ? Color.White : textColour;
        var c = new Native.CHOOSECOLOR
        {
            Size = Marshal.SizeOf(typeof(Native.CHOOSECOLOR)),
            CustomColours = customColours,
            Result = start.R | start.G << 8 | start.B << 16,
            Flags = 0x1 | 0x2 | 0x10 | 0x100,
            Hook = Marshal.GetFunctionPointerForDelegate(colourHook)
        };
        choosing = true;
        bool ok = Native.ChooseColor(ref c);
        choosing = false;
        if (ok) textColour = Color.FromArgb(c.Result & 0xFF, c.Result >> 8 & 0xFF, c.Result >> 16 & 0xFF);
        return ok;
    }

    // without this the dialog, which has no owner window, lands in the top left corner
    IntPtr CentreDialog(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (m != 0x110) return IntPtr.Zero; // WM_INITDIALOG
        colourDialog = h;
        Native.RECT r;
        Native.GetWindowRect(h, out r);
        int x = (Native.GetSystemMetrics(0) - (r.Right - r.Left)) / 2, y = (Native.GetSystemMetrics(1) - (r.Bottom - r.Top)) / 2;
        Native.SetWindowPos(h, (IntPtr)(-1), x, y, 0, 0, 0x1);
        Native.SetForegroundWindow(h);
        return IntPtr.Zero;
    }

    void Restyle()
    {
        slot = 0;
        SavePosition();
        Render();
    }

    void StartDrag()
    {
        if (menu != null) menu.Destroy();
        if (tip != null) tip.Hide();
        Native.GetCursorPos(out grab);
        grabX = X;
        grabY = Y;
        dragging = true;
        moved = false;
        // On the Windows taskbar the press takes the focus from an open panel, which closes it: often before this pill
        // hears of the press, and always before the button is up. The click still means that panel.
        pressedOn = PanelRunning ? PanelShown : Now - panelLeftAt < 0.2 ? panelLeft : Panels.None;
        Native.SetCapture(Handle);
    }

    void Drag()
    {
        if (locked) return; // it keeps its place beside what the bar holds, and beside the pills of other programs
        Native.POINT p;
        Native.GetCursorPos(out p);
        if (!moved && Math.Abs(p.X - grab.X) + Math.Abs(p.Y - grab.Y) < 4) return;
        moved = true;
        savedX = grabX + p.X - grab.X;
        savedY = grabY + p.Y - grab.Y;
        Place();
    }

    void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        Native.ReleaseCapture();
        if (!moved)
        {
            if (tip != null) tip.Hide();
            clickClosed = PanelRunning ? PanelShown : pressedOn;
            if (clickClosed != Panels.None)
            {
                if (PanelRunning && panelWanted == Panels.None) ClosePanel(); // otherwise it is still on its way
                return;
            }
            int wait = Math.Min(ClickWait, (int)Native.GetDoubleClickTime());
            clickWaits = wait > 0;
            if (clickWaits) Native.SetTimer(Handle, (IntPtr)ClickTimer, (uint)wait, IntPtr.Zero);
            else Clicked();
            return;
        }
        // Dropped about level with the bar it is level with it, and dropped back where it rests it forgets the spot, so it
        // keeps following when the bar grows or shrinks.
        if (savedY.HasValue && Math.Abs(savedY.Value - snapY) <= Paint.Px(10)) savedY = null;
        if (!savedY.HasValue && savedX.HasValue && Math.Abs(savedX.Value - snapX) <= Paint.Px(10)) savedX = null;
        Changed();
        Place();
        SavePosition();
    }

    // the style a new pill starts with: the same as an existing one, if there is one
    protected void CopyStyleFrom(string otherPositionFile)
    {
        if (File.Exists(positionFile)) return;
        string other = Path.Combine(Store.Folder, otherPositionFile);
        if (!File.Exists(other)) return;
        try
        {
            var lines = new List<string>();
            foreach (var line in File.ReadAllLines(other))
                if (line.StartsWith("colour=") || line.StartsWith("size=") || line.StartsWith("weight=") || line.StartsWith("locked=")) lines.Add(line);
            File.WriteAllLines(positionFile, lines);
        }
        catch (IOException) { }
    }

    void LoadPosition()
    {
        try
        {
            if (!File.Exists(positionFile)) return;
            foreach (var line in File.ReadAllLines(positionFile))
            {
                var f = line.Split('=');
                if (line == "host=taskbar") savedHost = "taskbar";
                int n;
                if (f.Length != 2 || !int.TryParse(f[1], out n)) continue;
                if (f[0] == "locked") locked = n != 0;
                if (f[0] == "x") savedX = n;
                if (f[0] == "y") savedY = n;
                if (f[0] == "colour") textColour = Color.FromArgb(unchecked(n | (int)0xFF000000));
                if (f[0] == "size" && n >= 0 && n < Sizes.Length) textSize = n;
                if (f[0] == "weight" && n >= 0 && n < Families.Length) textWeight = n;
            }
            if (locked) savedX = savedY = null; // older versions let a locked pill be dragged along the bar
        }
        catch (IOException) { }
    }

    void SavePosition()
    {
        var lines = new List<string> { "locked=" + (locked ? 1 : 0), "size=" + textSize, "weight=" + textWeight, "host=" + savedHost };
        if (!textColour.IsEmpty) lines.Add("colour=" + (textColour.ToArgb() & 0xFFFFFF));
        if (savedX.HasValue) lines.Add("x=" + savedX);
        if (savedY.HasValue) lines.Add("y=" + savedY);
        try { File.WriteAllLines(positionFile, lines); }
        catch (IOException) { }
    }

    // ---- messages ----

    // Windows sends its announcements only to windows of their own, so a pill inside the taskbar is told of them
    public void Tell(uint m, IntPtr w, IntPtr l)
    {
        IntPtr result = IntPtr.Zero;
        if (Handle != IntPtr.Zero) Message(m, w, l, ref result);
    }

    // Explorer restarting takes the pills inside its taskbar with it
    public bool Lost { get { return Handle != IntPtr.Zero && !Native.IsWindow(Handle); } }

    public void Revive()
    {
        foreach (var hook in hooks) Native.UnhookWinEvent(hook);
        hooks.Clear();
        foreach (var hook in new[] { frontHook, dockHook, trayHook })
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
        frontHook = dockHook = trayHook = front = island = tray = IntPtr.Zero;
        dockProcess = 0;
        nextSearch = 0;
        slot = shownWidth = 0;
        started = hidden = fading = solid = onTaskbar = upright = over = tracking = dragging = false;
        if (menu != null) menu.Destroy();
        Forget();
        Start();
    }

    void Second()
    {
        ChooseHost();
        Tick();
        Evaluate();
        if (!fading) Place();
        if (onTaskbar && Now >= nextColourRead) ReadBar();
        if (solid && !fading && Now >= nextColourRead) ReadIsland();
        if (!hidden && Now >= nextRaise && !PanelRunning) Raise();
        if (tip != null && tip.Visible) ShowTip();
    }

    public void Close()
    {
        if (Handle == IntPtr.Zero) return;
        Closing();
        SavePosition();
        LeaveBar(); // hand the taskbar back as it was
        if (panelHost != IntPtr.Zero) Native.PostMessage(panelHost, 0x10, IntPtr.Zero, IntPtr.Zero);
        if (menu != null) menu.Destroy();
        if (tip != null) tip.Destroy();
        foreach (var hook in hooks) Native.UnhookWinEvent(hook);
        hooks.Clear();
        if (frontHook != IntPtr.Zero) Native.UnhookWinEvent(frontHook);
        if (dockHook != IntPtr.Zero) Native.UnhookWinEvent(dockHook);
        if (trayHook != IntPtr.Zero) Native.UnhookWinEvent(trayHook);
        Destroy();
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        switch (m)
        {
            case 0x113: // timer
                int id = (int)w.ToInt64();
                if (id == TickTimer) Second();
                else if (id == FadeTimer) Fade();
                else if (id == SettleTimer)
                {
                    Refit();
                    var waits = new uint[] { 100, 250, 600 };
                    if (settleStep < waits.Length) Native.SetTimer(Handle, (IntPtr)SettleTimer, waits[settleStep++], IntPtr.Zero);
                    else Native.KillTimer(Handle, (IntPtr)SettleTimer);
                }
                else if (id == TrimTimer)
                {
                    // hand back the memory that was only needed to start up
                    Native.KillTimer(Handle, (IntPtr)TrimTimer);
                    GC.Collect();
                }
                else if (id == FollowTimer) BarMoved();
                else if (id == ClickTimer)
                {
                    Native.KillTimer(Handle, (IntPtr)ClickTimer);
                    if (clickWaits) { clickWaits = false; Clicked(); }
                }
                else if (id == WarmTimer)
                {
                    Native.KillTimer(Handle, (IntPtr)WarmTimer);
                    if (over && menu == null) WarmPanel();
                }
                return true;
            case 0x21: result = (IntPtr)3; return true; // a click never activates the pill
            case 0x201: WarmPanel(); StartDrag(); return true;
            case 0x203:
                clickWaits = false;
                Native.KillTimer(Handle, (IntPtr)ClickTimer);
                DoubleClicked(clickClosed);
                return true;
            case 0x200:
                if (dragging) Drag();
                else if (!tracking)
                {
                    // ask to be told when the pointer rests on the pill, and when it leaves
                    var t = new Native.TRACK { Size = Marshal.SizeOf(typeof(Native.TRACK)), Flags = 3, Hwnd = Handle, HoverTime = 500 };
                    tracking = Native.TrackMouseEvent(ref t);
                }
                if (!over)
                {
                    over = true;
                    Native.SetTimer(Handle, (IntPtr)WarmTimer, 100, IntPtr.Zero); // not when it only passes by
                    PointedAt();
                    if (onTaskbar) Changed();
                }
                return true;
            case 0x2A1: ShowTip(); return true; // hover
            case 0x2A3: // left
                tracking = over = false;
                Native.KillTimer(Handle, (IntPtr)WarmTimer);
                if (tip != null) tip.Hide();
                if (onTaskbar) Changed();
                return true;
            case 0x202: EndDrag(); return true;
            case 0x215: dragging = false; return true; // capture taken away
            case 0x205: ShowMenu(); return true; // right button up
            case 0x7E: Nudge(); return true; // resolution changed
            case 0x1A: // a Windows setting, the theme or the accent colour changed: look at the bar again
            case 0x31A:
            case 0x320: nextColourRead = Now + 0.5; return false;
            case 0x2E0: // the display scaling changed
                Paint.Rescale((int)(w.ToInt64() & 0xFFFF) / 96f);
                slot = 0;
                if (menu != null) menu.Destroy();
                if (tip != null) { tip.Destroy(); tip = null; }
                Changed();
                Nudge();
                return true;
            case 0x11: Closing(); LeaveBar(); result = (IntPtr)1; return true; // signing out
            case 0x16: Closing(); return true;
            case 0x10: Program.Exit(); return true;
            default: return HearPanel(m, w, ref result) || Other(m, w, l);
        }
    }
}
