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
    const int TickTimer = 1, FadeTimer = 2, SettleTimer = 3, TrimTimer = 4, WarmTimer = 5, FollowTimer = 6, ClickTimer = 7, GlideTimer = 8, TipTimer = 9;
    const double SolidSeconds = 0.06, ClearSeconds = 0.17; // the dock turns solid at once and clears more gently

    // While no window is maximized the dock's islands are glass: the backdrop dimmed to 80% under a 10% dark
    // tint (rustyfiles' default look). Laid flat, that is this colour at 28% opacity.
    static readonly Color Clear = Color.FromArgb(72, 7, 7, 9);

    // text style choices: sizes of the figures at 100% scaling, and Segoe UI weights
    static readonly float[] Sizes = { 11.5f, 13, 14.5f, 15.5f }; // legacy dock sizes
    static readonly string[] Families = { "Segoe UI Light", "Segoe UI", "Segoe UI Semibold", "Segoe UI" };
    static readonly FontStyle[] Styles = { FontStyle.Regular, FontStyle.Regular, FontStyle.Regular, FontStyle.Bold };
    // the first is "automatic" (white or dark, whichever reads on the dock), the last opens the colour dialog
    static readonly Color[] Swatches = {
        Color.Empty, Color.White, Color.FromArgb(0xA8, 0xA8, 0xAD), Color.FromArgb(0x5A, 0xA9, 0xFF), Color.FromArgb(0x4C, 0xD9, 0x7B),
        Color.FromArgb(0xFF, 0xD4, 0x3B), Color.FromArgb(0xFF, 0x8A, 0x3D), Color.FromArgb(0xFF, 0x6F, 0xAE), Color.Transparent };

    protected BarStyle style = new BarStyle();
    int dockWeight;   // the one from before version 1.3. The dock keeps it until another is chosen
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
    bool onTaskbar;
    bool upright;          // the bar stands at the left or right edge of the screen
    readonly BarTone tone = new BarTone();
    bool over;
    IntPtr tray;
    Native.RECT bar;
    readonly BarPlace place = new BarPlace(); // where along the bar; shared with the pills of other programs
    BarWatch watch;
    int line;              // how low
    int shownX, shownY, shownWidth;
    int slot;              // the pill's width: it only grows, so what lies beside it stays still

    bool dragging, moved, tracking, rested; // rested: the tip had its turn
    bool secondPress; // of a double-click on a shared place: it counts when let go, unless the pill was dragged
    bool clickWaits; // a click that has not been acted on yet, for it may become a double click
    int clickClosed; // the panel the last click has closed
    protected BarMenu menu;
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
        dockWeight = UsualWeight;
        innerInset = left ? 13 : 4; // until the dock has been read
        positionFile = Path.Combine(Store.Folder, positionFileName);
        place.DockStart = place.TaskbarStart = left;
        place.Changed = SavePosition;
        place.LetGo = LetGo;
        place.Look = Settle;
        place.Open = delegate { return menu != null || PanelRunning; };
        place.Face = OnCard;
        place.LightBar = delegate { return style.LightBar(tone.Light); };
    }

    // ---- what each pill provides ----

    protected virtual int LeadIn(int side, int height) { return side; } // on the dock: the room before the content
    protected virtual int TailOut(int side, int height) { return side; } // and after it
    protected abstract string Title { get; }
    protected abstract string HubPage { get; }                           // its settings in Pill Hub
    // On the taskbar: how wide the content is, and the content itself. All pills there are laid out alike, see BarRows.
    protected virtual int PadOnBar(BarRows rows) { return rows.Pad; }
    protected abstract int MeasureOnBar(BarRows rows, Font big, Font small);
    protected abstract void DrawOnBar(Graphics g, BarRows rows, Font big, Font small, Color ink, int x, int width);
    // On the dock of Rusty Files they look like its islands. This look stays as it is.
    protected virtual int UsualWeight { get { return 2; } }              // the text weight until another is chosen
    protected virtual Color UsualLight { get { return Color.White; } }   // and the colour on a dark dock
    protected abstract float Measure(Graphics g, Font big, Font small);
    protected abstract void Draw(Graphics g, Font big, Font small, Color ink, float x, float width);
    protected abstract void Tick();
    protected abstract string Summary();                  // the hover text
    protected abstract void MenuItems(BarMenu popup);        // the pill's own entries, above the ones that all pills have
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
        // BarWatch handles taskbar changes. The extra hooks are for the dock and floating windows.
        tone.Sample = style.Back == "auto";
        Create(Title, 0x08000000); // never takes focus
        onEvent = WindowEvent;
        watch = new BarWatch(delegate { ChooseHost(); Settle(); }, tone,
            delegate { return onTaskbar && !hidden && !over && !dragging ? Handle : IntPtr.Zero; }, Changed);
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
        return BarMap.HeightOn(bar.Bottom - bar.Top, Paint.Scale);
    }

    // on the taskbar the pill is only its text, like the clock
    Color Backdrop()
    {
        if (!onTaskbar) return back;
        if (over || dragging) return Color.FromArgb(IsLight(TextColour()) ? 28 : 120, 255, 255, 255);
        return Color.FromArgb(1, 0, 0, 0); // looks empty but still takes the mouse
    }

    Color TextColour()
    {
        if (!style.Colour.IsEmpty) return style.Colour;
        if (onTaskbar) return style.Ink(tone.Light);
        return ink.ToArgb() == Color.White.ToArgb() ? UsualLight : ink;
    }

    static bool IsLight(Color text) { return text.GetBrightness() > 0.5f; }

    // readable on a see-through bar too
    void Plate()
    {
        if (onTaskbar) style.Plate(G, Width, Height, Paint.Px(6), tone);
    }

    bool fresh;
    void Render()
    {
        fresh = true;
        if (upright) RenderUpright();
        else if (onTaskbar) RenderOnBar();
        else RenderOnDock();
    }

    int Weight { get { return style.Letters >= 0 ? style.Letters : onTaskbar ? BarRows.Regular : dockWeight; } }

    void RenderOnBar()
    {
        var rows = BarRows.Of(PillHeight(), Paint.Scale);
        var big = rows.Font(style.Points, Weight);
        var small = rows.Font(style.Points, Math.Min(Weight, BarRows.Regular)); // never heavier than needed
        int content = MeasureOnBar(rows, big, small), width = content + 2 * PadOnBar(rows);
        slot = Math.Max(slot, width);
        var g = Surface(slot, rows.Height);
        Plate();
        Paint.Fill(g, new RectangleF(0, 0, Width, Height), Paint.Px(6), Backdrop());
        DrawOnBar(g, rows, big, small, TextColour(), (slot - content) / 2, content);
        Put();
    }

    // the pill as it looks on the card of a shared place
    Bitmap OnCard(bool light)
    {
        var was = style;
        style = style.OnCard();
        try
        {
            var rows = BarRows.Of(PillHeight(), Paint.Scale);
            var big = rows.Font(style.Points, Weight);
            var small = rows.Font(style.Points, Math.Min(Weight, BarRows.Regular));
            int content = MeasureOnBar(rows, big, small), width = Math.Max(slot, content + 2 * PadOnBar(rows));
            var picture = new Bitmap(width, rows.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                DrawOnBar(g, rows, big, small, style.Ink(light), (width - content) / 2, content);
            }
            return picture;
        }
        finally { style = was; }
    }

    // it has something to say: at a shared place it comes to the front
    protected void News() { place.News(); }
    protected bool Behind { get { return place.Behind; } }

    void RenderOnDock()
    {
        int height = IslandHeight;
        float size = Sizes[style.Size];
        var g = G ?? Surface(1, 1);
        // two lines of text have to fit
        float tall = 2 * Paint.LineHeight(g, Paint.Font(Families[Weight], size, Styles[Weight]));
        if (tall > height - 2) size *= (height - 2) / tall;
        var big = Paint.Font(Families[Weight], size, Styles[Weight]);
        var small = Paint.Font(Families[Weight], size * 11 / 13, Styles[Weight]);
        float content = Measure(g, big, small);
        int side = Paint.Px(18);
        int lead = LeadIn(side, height);
        int tail = TailOut(side, height);
        int width = lead + (int)Math.Ceiling(content) + tail;
        slot = Math.Max(slot, width);
        lead += (slot - width) / 2;
        tail += (slot - width) - (slot - width) / 2;
        width = slot;

        g = Surface(width, height);
        var box = new RectangleF(0, 0, width, height);
        float radius = height / 2f; // fully round ends, like the dock islands
        var fill = Backdrop();
        Paint.Fill(g, box, radius, fill);
        // the glass islands catch a little light on their edge
        int rim = 26 * (255 - fill.A) / (255 - Clear.A);
        if (rim > 0) Paint.Outline(g, box, radius, Color.FromArgb(Math.Min(rim, 26), 255, 255, 255));

        Draw(g, big, small, TextColour(), lead, width - lead - tail);
        Put();
    }

    // a bar at the side of the screen is narrow: short lines, one under the other
    void RenderUpright()
    {
        var lines = Lines();
        int width = Math.Max(Paint.Px(36), bar.Right - bar.Left - Paint.Px(4));
        float size = Sizes[style.Size] - 1.5f;
        var g = G ?? Surface(1, 1);
        var font = Paint.Font(Families[Weight], size, Styles[Weight]);
        float widest = 1;
        foreach (var line in lines) widest = Math.Max(widest, Paint.Width(g, line, font));
        if (widest > width - Paint.Px(4)) font = Paint.Font(Families[Weight], size * (width - Paint.Px(4)) / widest, Styles[Weight]);
        float high = Paint.LineHeight(g, font);

        g = Surface(width, (int)Math.Ceiling(high * lines.Length) + Paint.Px(6));
        Plate();
        Paint.Fill(g, new RectangleF(0, 0, Width, Height), Paint.Px(6), Backdrop());
        var colour = TextColour();
        for (int i = 0; i < lines.Length; i++)
            Paint.Text(g, lines[i], font, colour, (Width - Paint.Width(g, lines[i], font)) / 2, Paint.Px(3) + i * high);
        Put();
    }

    void Hide()
    {
        if (hidden) return;
        hidden = true;
        Native.ShowWindow(Handle, 0);
        if (tip != null) tip.Hide();
    }

    float drawnAt = Paint.Scale; // each pill has its own: the first to notice must not hide it from the other

    // The display scaling changed. Windows tells the windows inside the taskbar nothing about it.
    void Follow(float scale)
    {
        if (scale <= 0 || scale == drawnAt) return;
        drawnAt = scale;
        Paint.Rescale(scale);
        slot = 0;
        if (menu != null) menu.Destroy();
        if (tip != null) { tip.Destroy(); tip = null; }
        Changed();
    }

    // Finds the pill's place again: something on the bar has changed, or the pill has another width.
    void Settle()
    {
        if (Handle == IntPtr.Zero || dragging && moved) return;
        Follow(BarApi.ScaleNow());
        if (onTaskbar) SettleOnTaskbar(); else SettleOnDock();
        if (place.Gliding) Native.SetTimer(Handle, (IntPtr)GlideTimer, 15, IntPtr.Zero);
        Put();
        if (!hidden && Child) BarPlace.KeepOnTop(Handle);
    }

    // next to the dock's island: by the tray and clock, or by Start on the left
    void SettleOnDock()
    {
        Native.RECT dock;
        bool found = Island(out dock);
        line = found ? dock.Top + IslandInset : Native.GetSystemMetrics(1) - D(58); // level with the islands
        if (found && dock.Right - dock.Left != islandWidth)
        {
            islandWidth = dock.Right - dock.Left; // icons came or went: read the island again shortly
            nextColourRead = Math.Min(nextColourRead, Now + 0.5);
        }
        if (found) BarApi.Write(island, BarMap.InsetMark, innerInset); // for the pills of other programs too
        var map = found ? BarMap.OfDock(Paint.Scale) : null;
        if (map != null) X = place.Find(Handle, map, Width);
        else X = left ? D(396) + Gap : Native.GetSystemMetrics(0) - D(450) - Gap - Width; // the dock is still starting
    }

    void SettleOnTaskbar()
    {
        var map = BarMap.OfTaskbar(Paint.Scale);
        Attach(map != null && map.HoldsPills ? map.Tray : IntPtr.Zero);
        if (map == null) return;
        tray = map.Tray;
        if (!upright) { X = place.Find(Handle, map, Width); return; }
        // a narrow bar at the side: one above the other, over the clock
        Native.RECT notify, other;
        if (!Taskbar.Read(tray, out bar, out notify)) return;
        X = bar.Left + (bar.Right - bar.Left - Width) / 2;
        line = (left && Neighbour(out other) ? other.Top : notify.Top) - Height - Gap;
    }

    // Puts the pill on the screen where it belongs, out of the way of full-screen apps. Quick: it runs at every drawing.
    void Put()
    {
        if (Handle == IntPtr.Zero) return;
        if (Width != settledWidth) { settledWidth = Width; Settle(); return; }
        // Inside the Windows 10 taskbar the pill is part of it: it stays when Start opens, hides and slides with the bar,
        // and a full-screen app covers both.
        if (!Child && FullScreenAppInFront()) { Hide(); return; }
        if (onTaskbar)
        {
            if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out bar)) { Hide(); return; }
            int wide = bar.Right - bar.Left, high = bar.Bottom - bar.Top;
            // an auto-hiding bar slides off the screen, and a pill on top of it goes with it
            if (!Child && (upright ? Math.Min(bar.Right, Native.GetSystemMetrics(0)) - Math.Max(bar.Left, 0) < wide / 2
                : Math.Min(bar.Bottom, Native.GetSystemMetrics(1)) - Math.Max(bar.Top, 0) < high / 2)) { Hide(); return; }
            Y = upright ? line : bar.Top + (high - Height) / 2;
        }
        else Y = line;
        if (place.NoRoom) { Hide(); return; }
        if (place.HasPlace) X = place.ShownX;

        if (fresh || hidden || !Child || !BarApi.At(Handle, X, Y, Width, Height))
        {
            Present();
            fresh = false;
        }
        if (hidden && started) { hidden = false; Native.ShowWindow(Handle, 8); Raise(); }
        if (X != shownX || Y != shownY || Width != shownWidth)
        {
            shownX = X;
            shownY = Y;
            shownWidth = Width;
            Moved();
        }
    }
    int settledWidth;

    public void StandBeside() { if (upright) Settle(); }

    // the speed pill's window, on a bar at the side of the screen
    bool Neighbour(out Native.RECT r)
    {
        r = new Native.RECT();
        IntPtr other = Native.FindWindow(ClassName, "NetSpeedPill");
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
        bool dock = Island(out island) || (shell == IntPtr.Zero && DockRuns()); // only asked while Explorer has no taskbar
        bool taskbar = !dock && shell != IntPtr.Zero;
        if (!taskbar && !dock && onTaskbar) { tray = IntPtr.Zero; return; } // Explorer is restarting: wait for its bar

        bool changed = taskbar != onTaskbar;
        if (changed) place.Leave();
        onTaskbar = taskbar;
        if (taskbar)
        {
            tray = shell;
            Native.RECT notify;
            Taskbar.Read(tray, out bar, out notify);
        }
        bool stands = taskbar && bar.Bottom - bar.Top > bar.Right - bar.Left;
        if (stands != upright) changed = true;
        upright = stands;

        WatchOutside(!taskbar || upright || Taskbar.Windows11);
        if (!changed) return;

        Native.KillTimer(Handle, (IntPtr)FadeTimer);
        nextRaise = 0;
        slot = settledWidth = 0;
        if (!taskbar) { tray = IntPtr.Zero; Attach(IntPtr.Zero); }
        fading = solid = over = false;
        back = Clear;
        ink = Color.White;
        nextColourRead = Now + 0.3;
        // on top of the bar, not inside it, a click on the bar can cover the pill
        if (taskbar && (upright || Taskbar.Windows11)) Native.SetTimer(Handle, (IntPtr)FollowTimer, 200, IntPtr.Zero);
        else Native.KillTimer(Handle, (IntPtr)FollowTimer);
        Changed();
    }

    void BarMoved()
    {
        Native.RECT now;
        if (tray == IntPtr.Zero || !Native.GetWindowRect(tray, out now)) return;
        if (now.Left != bar.Left || now.Top != bar.Top || now.Right != bar.Right || now.Bottom != bar.Bottom) Settle();
        else if (!hidden && Covered()) Raise();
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

    void Raise()
    {
        if (menu != null) return;
        nextRaise = Now + 5;
        if (Child) { BarPlace.KeepOnTop(Handle); return; }
        IntPtr behind = new IntPtr(-1); // HWND_TOPMOST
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
        // By its windows. To ask for all running programs takes 6 ms, and without a dock that would be every five seconds, for ever.
        for (IntPtr h = BarApi.FindWindow(BarMap.DockWindow, null); h != IntPtr.Zero; h = BarApi.FindWindowEx(IntPtr.Zero, h, BarMap.DockWindow, null))
        {
            Native.RECT r;
            if (Native.IsWindowVisible(h) && Native.GetWindowRect(h, out r) && IsIsland(r) && BarMap.IsOfDock(h)) return h;
        }
        return IntPtr.Zero;
    }

    static bool DockRuns()
    {
        var found = Process.GetProcessesByName("rustyfiles");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    void WatchOutside(bool needed)
    {
        if (needed == (hooks.Count > 0)) return;
        if (needed)
        {
            hooks.Add(Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, onEvent, 0, 0, 2));
            hooks.Add(Native.SetWinEventHook(0x000B, 0x000B, IntPtr.Zero, onEvent, 0, 0, 2));
            hooks.Add(Native.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, onEvent, 0, 0, 2));
            Watch(Native.GetForegroundWindow());
        }
        else
        {
            foreach (var hook in hooks) Native.UnhookWinEvent(hook);
            hooks.Clear();
            Watch(IntPtr.Zero);
        }
    }

    // notices the window in front being maximized or restored with its title bar buttons
    void Watch(IntPtr window)
    {
        if (window == front) return;
        front = window;
        frontZoomed = Native.IsZoomed(window);
        if (frontHook != IntPtr.Zero) Native.UnhookWinEvent(frontHook);
        frontHook = IntPtr.Zero;
        if (window == IntPtr.Zero) return;
        uint pid;
        uint thread = Native.GetWindowThreadProcessId(window, out pid);
        if (thread != 0) frontHook = Native.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, onEvent, pid, thread, 2);
    }

    void WindowEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (ev >= 0x8000 && (obj != 0 || child != 0)) return; // windows only, not carets and cursors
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
        Settle();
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
                Settle();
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

    // the pill is not to be seen: it has no place, or a full-screen app is in front of it
    protected bool OutOfSight { get { return hidden || FullScreenAppInFront(); } }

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
        if (menu != null || dragging || PanelRunning || place.Sharing > 1) return; // a shared place shows its card
        Native.RECT r;
        Native.GetWindowRect(Handle, out r);
        if (tip == null) tip = MakeTip();
        tip.Show(Summary(), r);
    }

    protected void ShowMenu()
    {
        if (tip != null) tip.Hide();
        if (menu != null) { menu.Destroy(); return; } // the second right-click closes it
        var popup = new BarMenu();
        MainPage(popup);
        popup.Closed = delegate { if (menu == popup) menu = null; };
        menu = popup;
        popup.Open(Handle);
    }

    void MainPage(BarMenu popup)
    {
        popup.Clear();
        MenuItems(popup);
        if (!Program.InHub) popup.AddPage("\uE8D2", "Text style", "colour, size and weight", delegate { StylePage(popup); });
        PillLines.Place(popup, !upright, place.Locked, place.HasHome, place.SetLocked, place.Reset);
        PillLines.Stack(popup, place.Sharing > 1, place.Stack != 0, !place.Quiet, delegate(bool on) { place.SetQuiet(!on); }, place.TakeOut);
        bool startup = !Program.InHub && Startup.On;
        if (!Program.InHub) PillLines.Start(popup, startup, delegate { SwitchStartup(!startup); });
        PillLines.End(popup, HubPage, "Net speed and Prayer times", Program.Exit);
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

    void StylePage(BarMenu popup)
    {
        popup.Clear();
        popup.AddPage("\uE72B", "Back", null, delegate { MainPage(popup); });
        popup.Separator();
        popup.Colours("Text colour", Swatches, ColourIndex, PickColour);
        popup.Choice("Text size", new[] { "S", "M", "L", "XL" }, delegate { return style.Size; }, delegate(int i) { style.Size = i; Restyle(); });
        popup.Choice("Text weight", new[] { "Light", "Regular", "Semi", "Bold" }, delegate { return Weight; }, delegate(int i) { style.Letters = i; Restyle(); });
        popup.Separator();
        popup.AddPage("\uE777", "Default text style", null, delegate
        {
            style.Colour = Color.Empty;
            style.Size = 1;
            style.Letters = -1;
            dockWeight = UsualWeight;
            Restyle();
        });
    }

    int ColourIndex()
    {
        if (style.Colour.IsEmpty) return 0;
        for (int i = 1; i < Swatches.Length - 1; i++)
            if (Swatches[i].ToArgb() == style.Colour.ToArgb()) return i;
        return Swatches.Length - 1; // one picked in the dialog
    }

    void PickColour(int index)
    {
        if (index < Swatches.Length - 1) style.Colour = Swatches[index];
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
        Color start = style.Colour.IsEmpty ? Color.White : style.Colour;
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
        if (ok) style.Colour = Color.FromArgb(c.Result & 0xFF, c.Result >> 8 & 0xFF, c.Result >> 16 & 0xFF);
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
        Settle();
    }

    // x is where the pointer is inside the pill
    void StartDrag(int x)
    {
        if (menu != null) menu.Destroy();
        if (tip != null) tip.Hide();
        place.Grab(x);
        dragging = true;
        moved = secondPress = false;
        // On the Windows taskbar the press takes the focus from an open panel, which closes it: often before this pill
        // hears of the press, and always before the button is up. The click still means that panel.
        pressedOn = PanelRunning ? PanelShown : Now - panelLeftAt < 0.2 ? panelLeft : Panels.None;
        Native.SetCapture(Handle);
    }

    // the pill follows the pointer along the bar; nothing is drawn or worked out again meanwhile
    void Drag(int x)
    {
        if (upright || !place.Drag(x, Paint.Px(4))) return;
        if (!moved)
        {
            moved = true;
            Native.SetCursor(Native.LoadCursor(IntPtr.Zero, 32644));
            if (onTaskbar) Render();
        }
        X = place.X;
        Slide();
    }

    // the button is up, and nothing said so: a pill that was carried is put down, a press that moved nothing is forgotten
    void LetGo()
    {
        if (moved) { EndDrag(); return; }
        dragging = secondPress = false;
        Native.ReleaseCapture();
    }

    void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        Native.ReleaseCapture();
        if (moved)
        {
            moved = secondPress = false;
            place.Drop();
            Settle();
            if (onTaskbar) Render();
            return;
        }
        if (tip != null) tip.Hide();
        if (secondPress) { secondPress = false; DoubleClicked(clickClosed); return; }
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
    }

    // the style a new pill starts with: the same as an existing one, if there is one
    protected void CopyStyleFrom(string otherPositionFile)
    {
        if (Program.InHub || File.Exists(positionFile)) return;
        string other = Path.Combine(Store.Folder, otherPositionFile);
        if (!File.Exists(other)) return;
        try
        {
            var lines = new List<string>();
            var copy = new BarStyle();
            foreach (var line in File.ReadAllLines(other))
                if (copy.Read(line) || line.StartsWith("weight=")) lines.Add(line);
            SafeFile.Write(positionFile, lines);
        }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
    }

    void LoadPosition()
    {
        try
        {
            if (!File.Exists(positionFile)) return;
            bool dock = true; // files from before version 1.2 know only one place, and which bar it was on
            foreach (var line in File.ReadAllLines(positionFile))
            {
                var f = line.Split('=');
                if (style.Read(line)) continue;
                if (line == "host=taskbar") dock = false;
                int n;
                if (f.Length != 2 || !int.TryParse(f[1], out n)) continue;
                if (f[0] == "locked") place.Locked = n != 0;
                if (f[0] == "stack") place.Stack = n;
                if (f[0] == "turn") place.Turn = n;
                if (f[0] == "quiet") place.Quiet = n != 0;
                if (f[0] == "taskbar" && n >= 0 && n <= BarPlace.Whole) place.TaskbarHome = n;
                if (f[0] == "dock" && n >= 0 && n <= BarPlace.Whole) place.DockHome = n;
                if (f[0] == "x" && !place.Locked)
                {
                    int part = Math.Max(0, Math.Min(BarPlace.Whole, (int)((long)n * BarPlace.Whole / Math.Max(1, Native.GetSystemMetrics(0)))));
                    if (dock) place.DockHome = part; else place.TaskbarHome = part;
                }
                if (f[0] == "weight" && n >= 0 && n < Families.Length) dockWeight = n;
            }
            // Before 1.3 the weight was always written, also when nobody had chosen it, and the usual ones were the two heavy ones.
            if (style.Letters < 0 && dockWeight <= BarRows.Regular) style.Letters = dockWeight;
            // Before 1.2 "locked" was how every pill began, and meant "beside the clock". Such a pill can be moved now.
            if (place.TaskbarHome < 0 && place.DockHome < 0) place.Locked = false;
        }
        catch (IOException) { }
    }

    // the text was changed in the hub
    public void ReadAgain()
    {
        style = new BarStyle();
        slot = 0;
        dockWeight = UsualWeight;
        LoadPosition();
        tone.Sample = style.Back == "auto";
        Render();
        Settle();
    }

    void SavePosition()
    {
        var lines = new List<string> { "locked=" + (place.Locked ? 1 : 0), "weight=" + dockWeight };
        style.Write(lines);
        if (place.TaskbarHome >= 0) lines.Add("taskbar=" + place.TaskbarHome);
        if (place.DockHome >= 0) lines.Add("dock=" + place.DockHome);
        lines.Add("stack=" + place.Stack); // with whom it shares its place, and which was in front
        lines.Add("turn=" + place.Turn);
        lines.Add("quiet=" + (place.Quiet ? 1 : 0));
        try { SafeFile.WritePosition(positionFile, lines, Program.InHub); }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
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
        watch.Dispose();
        foreach (var hook in new[] { frontHook, dockHook })
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
        frontHook = dockHook = front = island = tray = IntPtr.Zero;
        dockProcess = 0;
        nextSearch = 0;
        slot = shownWidth = settledWidth = 0;
        place.Leave();
        started = hidden = fading = solid = onTaskbar = upright = over = tracking = dragging = false;
        if (menu != null) menu.Destroy();
        Forget();
        Start();
    }

    void Second()
    {
        Tick();
        if (!onTaskbar) { Evaluate(); if (!fading) Settle(); }
        else if (!Child) Put(); // a full-screen app may have come or gone
        if (solid && !fading && Now >= nextColourRead) ReadIsland();
        if (!hidden && Now >= nextRaise && !PanelRunning) Raise();
        if (tip != null && tip.Visible) ShowTip();
    }

    public void Close()
    {
        if (Handle == IntPtr.Zero) return;
        Closing();
        SavePosition();
        place.Leave(); // hand the taskbar back as it was
        watch.Dispose();
        if (panelHost != IntPtr.Zero) Native.PostMessage(panelHost, 0x10, IntPtr.Zero, IntPtr.Zero);
        if (menu != null) menu.Destroy();
        if (tip != null) tip.Destroy();
        foreach (var hook in hooks) Native.UnhookWinEvent(hook);
        hooks.Clear();
        if (frontHook != IntPtr.Zero) Native.UnhookWinEvent(frontHook);
        if (dockHook != IntPtr.Zero) Native.UnhookWinEvent(dockHook);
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
                else if (id == GlideTimer)
                {
                    if (!place.Gliding) Native.KillTimer(Handle, (IntPtr)GlideTimer);
                    if (!place.Held) { X = place.ShownX; Slide(); }
                }
                else if (id == ClickTimer)
                {
                    Native.KillTimer(Handle, (IntPtr)ClickTimer);
                    if (clickWaits) { clickWaits = false; Clicked(); }
                }
                else if (id == TipTimer)
                {
                    Native.KillTimer(Handle, (IntPtr)TipTimer);
                    rested = true;
                    if (over) ShowTip();
                }
                else if (id == WarmTimer)
                {
                    Native.KillTimer(Handle, (IntPtr)WarmTimer);
                    if (over && menu == null) WarmPanel();
                }
                return true;
            case 0x21: result = (IntPtr)3; return true; // a click never activates the pill
            case 0x201: WarmPanel(); StartDrag(At(l).X); return true;
            case 0x203:
                clickWaits = false;
                Native.KillTimer(Handle, (IntPtr)ClickTimer);
                // on a shared place the second press may also drag this pill out: it counts as a double-click when let go
                if (place.Sharing > 1) { StartDrag(At(l).X); secondPress = true; }
                else DoubleClicked(clickClosed);
                return true;
            case 0x200:
                if (dragging && (w.ToInt64() & 1) == 0) LetGo(); // let go without a word
                if (dragging) Drag(At(l).X);
                else if (!tracking)
                {
                    // Ask to be told when the pointer leaves the pill. Not when it rests on it: when it only passes by, to
                    // another window inside the taskbar, the timer of Windows for that never ends.
                    var t = new Native.TRACK { Size = Marshal.SizeOf(typeof(Native.TRACK)), Flags = 2, Hwnd = Handle };
                    tracking = Native.TrackMouseEvent(ref t);
                }
                if (!dragging && !rested) Native.SetTimer(Handle, (IntPtr)TipTimer, 500, IntPtr.Zero); // from the last movement
                if (!over)
                {
                    over = true;
                    Native.SetTimer(Handle, (IntPtr)WarmTimer, 100, IntPtr.Zero); // not when it only passes by
                    PointedAt();
                    if (onTaskbar) Changed();
                }
                return true;
            case 0x2A3: // left
                tracking = over = rested = false;
                Native.KillTimer(Handle, (IntPtr)WarmTimer);
                Native.KillTimer(Handle, (IntPtr)TipTimer);
                if (tip != null) tip.Hide();
                if (onTaskbar) Changed();
                return true;
            case 0x202: EndDrag(); return true;
            case 0x215: if (dragging && !BarPlace.ButtonIsDown()) EndDrag(); return true; // capture taken away
            case 0x205: ShowMenu(); return true; // right button up
            case 0x7E: Nudge(); return true; // resolution changed
            case 0x1A: // a Windows setting, the theme or the accent colour changed: look at the bar again
            case 0x31A:
            case 0x320: nextColourRead = Now + 0.5; if (watch != null) watch.LookAtToneSoon(); return false;
            case 0x2E0: // the display scaling changed
                Follow((int)(w.ToInt64() & 0xFFFF) / 96f);
                Nudge();
                return true;
            case 0x11: Closing(); place.Leave(); result = (IntPtr)1; return true; // signing out
            case 0x16: Closing(); return true;
            case 0x10: Program.Exit(); return true;
            default: return place.Hear(m, w, l) || HearPanel(m, w, ref result) || Other(m, w, l);
        }
    }
}
