// The right-click menu of every pill, of the icons beside the clock and of the hub. One look and one behaviour for all:
// it opens beside the pill and goes away with a click or tap anywhere else, with Escape, or when another window comes up.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Accessibility;

sealed class BarMenu
{
    class Item
    {
        public string Glyph, Label, Hint;
        public Image Picture; // instead of a sign
        public bool? On;
        public Action Run;
        public RectangleF Area;
        public bool Stay; // the menu stays open, to show another page
        // a row of choices: words, or dots of colour when Dots is set
        public string[] Choices;
        public Color[] Dots;
        public Func<int> Chosen;
        public Action<int> Pick;
        public RectangleF[] Cells;
        public int Count { get { return Dots != null ? Dots.Length : Choices.Length; } }
    }

    static readonly Color Card = Color.FromArgb(0x1C, 0x1C, 0x1E), Lit = Color.FromArgb(0x17, 255, 255, 255), Rule = Color.FromArgb(0x24, 255, 255, 255),
        Ink = Color.FromArgb(0xEF, 0xEF, 0xEF), Muted = Color.FromArgb(0x9C, 0x9C, 0x9C), OnBlue = Color.FromArgb(0x33, 0x8C, 0xED), Off = Color.FromArgb(0x3A, 0x3A, 0x3F);
    const string Signs = "Segoe MDL2 Assets", ClassName = "PillHub.Menu";
    const int Retake = 0x8001; // WM_APP + 1

    static readonly Proc proc = Dispatch; // held, so that it is not collected while Windows calls it
    static bool registered;
    static BarMenu open;

    // the buttons, the pointer and the window in front; a test puts its own here
    static Func<int, bool> pressed = delegate(int key) { return (GetAsyncKeyState(key) & 0x8001) != 0; }; // down now, or a short tap since the last look
    static Func<Point> pointer = delegate { POINT p; GetCursorPos(out p); return new Point(p.X, p.Y); };
    static Func<IntPtr> front = GetForegroundWindow;

    // what to do with a fault in one of the actions; without it the fault goes on to the program
    public static Action<Exception> Failed;

    // the one that is on screen now, or null
    public static BarMenu Current { get { return open; } }

    readonly List<Item> items = new List<Item>();
    readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
    readonly StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
    float scale = 1;
    Rectangle anchor;
    int x, y, width, height, hover = -1;
    DateTime opened;
    IntPtr handle, before; // before: what is in front when Windows does not let the menu be
    Point rests; // where the pointer was last
    bool tracking;
    Reader reader;
    public Action Closed;
    public bool Used; // it closed because something was chosen

    public IntPtr Handle { get { return handle; } }

    public BarMenu()
    {
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        // .NET has one GenericTypographic for the whole program. A pill that changed it would move the words here
        format.Alignment = format.LineAlignment = StringAlignment.Near;
    }

    // ---- what is in it ----

    // on: null for a plain line, otherwise the state of a switch
    public void Add(string glyph, string label, string hint, bool? on, Action run) { items.Add(new Item { Glyph = glyph, Label = label, Hint = hint, On = on, Run = run }); }
    public void Add(string glyph, string label, string hint, Action run) { Add(glyph, label, hint, null, run); }

    public void Add(Image picture, string label, string hint, bool? on, Action run) { items.Add(new Item { Picture = picture, Label = label, Hint = hint, On = on, Run = run }); }

    public void Separator() { if (items.Count > 0 && items[items.Count - 1].Label != null) items.Add(new Item()); }

    // a line that swaps the menu for another page instead of closing it
    public void AddPage(string glyph, string label, string hint, Action show) { items.Add(new Item { Glyph = glyph, Label = label, Hint = hint, Run = show, Stay = true }); }

    public void Choice(string label, string[] choices, Func<int> chosen, Action<int> pick) { items.Add(new Item { Label = label, Choices = choices, Chosen = chosen, Pick = pick }); }

    // a dot of Color.Empty means automatic, Color.Transparent means "pick any colour"
    public void Colours(string label, Color[] dots, Func<int> chosen, Action<int> pick) { items.Add(new Item { Label = label, Dots = dots, Chosen = chosen, Pick = pick }); }

    public void Clear()
    {
        items.Clear();
        hover = -1;
    }

    // ---- opening and closing ----

    // beside a pill
    public void Open(IntPtr pill)
    {
        RECT r;
        GetWindowRect(pill, out r);
        Open(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
    }

    // for an icon beside the clock: where the pointer is
    public void OpenAtPointer()
    {
        Open(new Rectangle(pointer(), new Size(1, 1)));
    }

    public void Open(Rectangle beside)
    {
        if (open != null) open.Destroy();
        anchor = beside;
        if (!registered)
        {
            var c = new WNDCLASSEX { Size = Marshal.SizeOf(typeof(WNDCLASSEX)), Proc = proc, Instance = GetModuleHandle(null), Cursor = LoadCursor(IntPtr.Zero, 32512), ClassName = ClassName };
            RegisterClassEx(ref c);
            registered = true;
        }
        // layered, not in Alt+Tab, on top
        handle = CreateWindowEx(0x00080000 | 0x80 | 0x8, ClassName, "Menu", 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (handle == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        scale = ScaleOf(handle);
        open = this;
        opened = DateTime.UtcNow;
        Layout();
        ShowWindow(handle, 5);
        SetForegroundWindow(handle);
        before = IntPtr.Zero;
        POINT now;
        GetCursorPos(out now);
        rests = new Point(now.X, now.Y);
        for (int key = 1; key <= 4; key++) pressed(key); // the click that opened it does not count
        SetTimer(handle, (IntPtr)1, 30, IntPtr.Zero);
        NotifyWinEvent(6, handle, -4, 0); // a menu opened
    }

    public void Close() { if (handle != IntPtr.Zero) PostMessage(handle, 0x10, IntPtr.Zero, IntPtr.Zero); }

    public void Destroy()
    {
        if (handle == IntPtr.Zero) return;
        IntPtr h = handle;
        NotifyWinEvent(7, h, -4, 0);
        handle = IntPtr.Zero;
        if (open == this) open = null;
        KillTimer(h, (IntPtr)1);
        DestroyWindow(h);
        foreach (var font in fonts.Values) font.Dispose();
        fonts.Clear();
        if (Closed != null) Closed();
    }

    // ---- drawing ----

    // as it is now: it can have changed since the program started
    static float ScaleOf(IntPtr window)
    {
        try { return GetDpiForWindow(window) / 96f; }
        catch (EntryPointNotFoundException) { } // before Windows 10 1607
        IntPtr screen = GetDC(IntPtr.Zero);
        int dpi = GetDeviceCaps(screen, 88); // LOGPIXELSX
        ReleaseDC(IntPtr.Zero, screen);
        return dpi / 96f;
    }

    int Px(float size) { return (int)Math.Round(size * scale); }

    Font Face(string family, float size)
    {
        Font font;
        string key = family + size;
        if (!fonts.TryGetValue(key, out font)) fonts[key] = font = new Font(family, size * scale, GraphicsUnit.Pixel);
        return font;
    }

    float Wide(Graphics g, string text, Font font) { return g.MeasureString(text, font, int.MaxValue, format).Width; }

    void Text(Graphics g, string text, Font font, Color color, float left, float top)
    {
        using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, left, top, format);
    }

    string Fit(Graphics g, string text, Font font, float room)
    {
        if (Wide(g, text, font) <= room) return text;
        while (text.Length > 1 && Wide(g, text + "\u2026", font) > room) text = text.Substring(0, text.Length - 1);
        return text.TrimEnd() + "\u2026";
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        using (var path = Round(r, radius))
        using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
    }

    // sizes and place, for what is in it now
    void Layout()
    {
        float wide = Px(248), pad = Px(6), at = pad;
        using (var b = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(b))
            foreach (var item in items)
                if (item.Label != null && item.Pick == null)
                    wide = Math.Max(wide, Math.Max(Wide(g, item.Label, Face("Segoe UI", 13)), item.Hint == null ? 0 : Wide(g, item.Hint, Face("Segoe UI", 11))) + Px(item.On.HasValue ? 108 : 62));
        wide = Math.Min(wide, Px(340));
        foreach (var item in items)
        {
            float h = item.Label == null ? Px(9) : item.Pick != null ? Px(56) : Px(item.Hint == null ? 32 : 46);
            item.Area = new RectangleF(pad, at, wide - 2 * pad, h);
            at += h;
        }
        width = (int)wide;
        height = (int)Math.Ceiling(at + pad);

        // just above the pill, or below it when the taskbar is at the top, and always wholly on screen
        const int edge = 8;
        var facts = new ScreenFacts { Size = Marshal.SizeOf(typeof(ScreenFacts)) };
        GetMonitorInfo(MonitorFromPoint(new POINT { X = anchor.Left + anchor.Width / 2, Y = anchor.Top + anchor.Height / 2 }, 2), ref facts);
        var a = facts.Work;
        x = anchor.Width > 1 ? anchor.Right - width : anchor.Left - width / 2;
        x = Math.Max(a.Left + edge, Math.Min(x, a.Right - width - edge));
        y = anchor.Top - height - 12;
        if (y < a.Top + edge) y = anchor.Bottom + 12;
        y = Math.Max(a.Top + edge, Math.Min(y, a.Bottom - height - edge));
        Show();
    }

    // draws it and puts it on the screen
    void Show()
    {
        if (handle == IntPtr.Zero) return;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits;
        var info = new BITMAPINFOHEADER { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        IntPtr picture = CreateDIBSection(screen, ref info, 0, out bits, IntPtr.Zero, 0), old = SelectObject(memory, picture);
        try
        {
            using (var bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits))
            using (var g = Graphics.FromImage(bitmap)) Draw(g);
            POINT at = new POINT { X = x, Y = y }, size = new POINT { X = width, Y = height }, from = new POINT();
            var blend = new BLEND { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(handle, IntPtr.Zero, ref at, ref size, memory, ref from, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(picture);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        Fill(g, new RectangleF(0, 0, width, height), Px(12), Card);
        using (var path = Round(new RectangleF(0.5f, 0.5f, width - 1, height - 1), Px(12) - 0.5f))
        using (var pen = new Pen(Rule)) g.DrawPath(pen, path);

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var a = item.Area;
            if (item.Label == null)
            {
                using (var brush = new SolidBrush(Rule)) g.FillRectangle(brush, a.Left + Px(8), a.Top + (int)(a.Height / 2), a.Width - Px(16), 1);
                continue;
            }
            if (i == hover) Fill(g, a, Px(8), Lit);
            if (item.Pick != null) { DrawChoices(g, item); continue; }
            if (item.Picture != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(item.Picture, a.Left + Px(8), a.Top + (a.Height - Px(18)) / 2, Px(18), Px(18));
            }
            else if (item.Glyph != null) Text(g, item.Glyph, Face(Signs, 14), Ink, a.Left + Px(10), a.Top + (a.Height - Px(14)) / 2);

            Font label = Face("Segoe UI", 13), hint = Face("Segoe UI", 11);
            float first = label.GetHeight(g), second = item.Hint == null ? 0 : hint.GetHeight(g);
            float top = a.Top + (a.Height - first - second) / 2, left = a.Left + Px(36), room = a.Right - left - Px(item.On.HasValue ? 48 : 8);
            Text(g, Fit(g, item.Label, label, room), label, Ink, left, top);
            if (item.Hint != null) Text(g, Fit(g, item.Hint, hint, room), hint, Muted, left, top + first);
            if (!item.On.HasValue) continue;

            var track = new RectangleF(a.Right - Px(8) - Px(32), a.Top + (a.Height - Px(16)) / 2, Px(32), Px(16));
            Fill(g, track, track.Height / 2, item.On.Value ? OnBlue : Off);
            float knob = Px(10), inset = (track.Height - knob) / 2;
            using (var brush = new SolidBrush(Ink)) g.FillEllipse(brush, item.On.Value ? track.Right - inset - knob : track.Left + inset, track.Top + inset, knob, knob);
        }
    }

    void DrawChoices(Graphics g, Item item)
    {
        var a = item.Area;
        Text(g, item.Label, Face("Segoe UI", 11), Muted, a.Left + Px(10), a.Top + Px(5));
        int count = item.Count, chosen = item.Chosen();
        float left = a.Left + Px(8), wide = a.Width - Px(16), top = a.Top + Px(25), high = Px(26);
        item.Cells = new RectangleF[count];
        for (int i = 0; i < count; i++) item.Cells[i] = new RectangleF(left + i * wide / count, top, wide / count, high);

        if (item.Dots == null)
        {
            var font = Face("Segoe UI", 12);
            Fill(g, new RectangleF(left, top, wide, high), Px(7), Off);
            for (int i = 0; i < count; i++)
            {
                var cell = item.Cells[i];
                if (i == chosen) Fill(g, cell, Px(7), OnBlue);
                Text(g, item.Choices[i], font, Ink, cell.Left + (cell.Width - Wide(g, item.Choices[i], font)) / 2, cell.Top + (cell.Height - font.GetHeight(g)) / 2);
            }
            return;
        }

        float size = Px(16);
        for (int i = 0; i < count; i++)
        {
            var cell = item.Cells[i];
            var dot = new RectangleF(cell.Left + (cell.Width - size) / 2, cell.Top + (cell.Height - size) / 2, size, size);
            var colour = item.Dots[i];
            if (colour.IsEmpty) // automatic: half light, half dark
            {
                using (var light = new SolidBrush(Ink)) g.FillPie(light, dot.X, dot.Y, size, size, 90, 180);
                using (var dark = new SolidBrush(Color.FromArgb(0x11, 0x12, 0x16))) g.FillPie(dark, dot.X, dot.Y, size, size, 270, 180);
                using (var pen = new Pen(Muted)) g.DrawEllipse(pen, dot);
            }
            else if (colour.A == 0) // any other colour
            {
                using (var pen = new Pen(Muted, scale)) g.DrawEllipse(pen, dot);
                Text(g, "\uE710", Face(Signs, 9), Ink, dot.Left + (size - Px(9)) / 2, dot.Top + (size - Px(9)) / 2);
            }
            else
            {
                using (var brush = new SolidBrush(colour)) g.FillEllipse(brush, dot);
            }
            if (i != chosen) continue;
            dot.Inflate(Px(3), Px(3));
            using (var pen = new Pen(OnBlue, 1.6f * scale)) g.DrawEllipse(pen, dot);
        }
    }

    // ---- using it ----

    int ItemAt(Point p)
    {
        for (int i = 0; i < items.Count; i++)
            if (items[i].Label != null && items[i].Area.Contains(p.X, p.Y)) return i;
        return -1;
    }

    void Hovering(int index, bool byKey)
    {
        if (index == hover) return;
        hover = index;
        Show();
        if (byKey && index >= 0) NotifyWinEvent(0x8005, handle, -4, index + 1); // a screen reader says it
    }

    // to the next line that is not a separator
    void Step(int way)
    {
        if (items.Count == 0) return;
        int i = hover < 0 ? (way > 0 ? -1 : items.Count) : hover;
        for (int n = 0; n < items.Count; n++)
        {
            i = (i + way + items.Count) % items.Count;
            if (items[i].Label != null) { Hovering(i, true); return; }
        }
    }

    void Choose(Item item, int cell)
    {
        // the colour dialog takes over, so the menu goes first
        if (item.Dots != null && !item.Dots[cell].IsEmpty && item.Dots[cell].A == 0) Destroy();
        item.Pick(cell);
        if (handle != IntPtr.Zero) Show();
    }

    void Use(int index)
    {
        if (index < 0 || index >= items.Count || items[index].Label == null || items[index].Pick != null) return;
        var run = items[index].Run;
        if (items[index].Stay)
        {
            run();
            if (handle != IntPtr.Zero) Layout();
            return;
        }
        Used = true;
        Destroy();
        run();
    }

    // Somebody clicked or tapped beside it, or another window came to the front. The menu cannot count on being told:
    // the taskbar and the dock never take the keyboard, and Windows does not always hand it to the menu.
    bool LeftAlone()
    {
        bool left = false, other = false;
        for (int key = 1; key <= 4; key++) // left, right, (3 is no button), middle
        {
            if (key == 3 || !pressed(key)) continue;
            if (key == 1) left = true; else other = true;
        }
        if (left || other)
        {
            var p = pointer();
            if (new Rectangle(x, y, width, height).Contains(p)) return false;
            if (left || !anchor.Contains(p)) return true; // the pill itself sees to a right-click on it
        }
        // for a moment after opening no window at all may be in front, and then the one from before again
        IntPtr first = front();
        if (first == IntPtr.Zero || first == handle) return false;
        if (before == IntPtr.Zero || (DateTime.UtcNow - opened).TotalMilliseconds < 400) before = first;
        return first != before;
    }

    static IntPtr Dispatch(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        var menu = open;
        if (menu != null && menu.handle == h)
        {
            try
            {
                IntPtr result = IntPtr.Zero;
                if (menu.Message(m, w, l, ref result)) return result;
            }
            catch (Exception e)
            {
                if (Failed == null) throw;
                Failed(e);
            }
        }
        return DefWindowProc(h, m, w, l);
    }

    static Point At(IntPtr l)
    {
        long v = l.ToInt64();
        return new Point(unchecked((short)(v & 0xFFFF)), unchecked((short)((v >> 16) & 0xFFFF)));
    }

    bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        switch (m)
        {
            case 0x10: Destroy(); return true;
            case 0x06: // activation changed
                if ((w.ToInt64() & 0xFFFF) != 0) return false;
                // right after opening, the keyboard can bounce back to the window underneath: take it again instead of vanishing
                if ((DateTime.UtcNow - opened).TotalMilliseconds < 400) PostMessage(handle, Retake, IntPtr.Zero, IntPtr.Zero);
                else Close();
                return false;
            case Retake: SetForegroundWindow(handle); return true;
            case 0x113: if (LeftAlone()) Destroy(); return true;
            case 0x7E: Close(); return true; // the screen changed
            case 0x7B: return true; // a right-click in it
            case 0x3D: // a screen reader asks what this is
                if (unchecked((int)l.ToInt64()) != -4) return false;
                if (reader == null) reader = new Reader(this);
                IntPtr unknown = Marshal.GetIUnknownForObject(reader);
                try
                {
                    var kind = typeof(IAccessible).GUID;
                    result = LresultFromObject(ref kind, w, unknown);
                }
                finally { Marshal.Release(unknown); }
                return true;
            case 0x200: // the pointer moves
                if (!tracking)
                {
                    var t = new TRACK { Size = Marshal.SizeOf(typeof(TRACK)), Flags = 2, Window = handle };
                    tracking = TrackMouseEvent(ref t);
                }
                // Windows also says this when only the picture under a resting pointer changed; that must not undo the arrow keys
                var spot = new Point(At(l).X + x, At(l).Y + y);
                if (spot == rests) return true;
                rests = spot;
                Hovering(ItemAt(At(l)), false);
                return true;
            case 0x2A3: tracking = false; rests = new Point(int.MinValue, 0); Hovering(-1, false); return true; // the pointer left
            case 0x20: // which pointer
                if (hover < 0 || items[hover].Pick != null) return false;
                SetCursor(LoadCursor(IntPtr.Zero, 32649));
                result = (IntPtr)1;
                return true;
            case 0x202: // left button up
            {
                var at = At(l);
                int i = ItemAt(at);
                if (i < 0) return true;
                if (items[i].Pick == null) { Use(i); return true; }
                for (int c = 0; c < items[i].Cells.Length; c++)
                    if (items[i].Cells[c].Contains(at.X, at.Y)) { Choose(items[i], c); break; }
                return true;
            }
            case 0x100: // a key
                switch ((int)w.ToInt64())
                {
                    case 27: Close(); break;
                    case 40: Step(1); break;
                    case 38: Step(-1); break;
                    case 9: Step(GetKeyState(16) < 0 ? -1 : 1); break;
                    case 36: hover = -1; Step(1); break;
                    case 35: hover = -1; Step(-1); break;
                    case 13: case 32: Use(hover); break;
                    case 37: case 39:
                        if (hover < 0 || items[hover].Pick == null) break;
                        int next = items[hover].Chosen() + (w.ToInt64() == 39 ? 1 : -1);
                        if (next < 0 || next >= items[hover].Count) break;
                        Choose(items[hover], next);
                        if (handle != IntPtr.Zero) NotifyWinEvent(0x800E, handle, -4, hover + 1); // its value changed
                        break;
                }
                return true;
            default: return false;
        }
    }

    // ---- for screen readers ----

    [ComVisible(true)]
    public sealed class Reader : IAccessible
    {
        readonly BarMenu menu;
        internal Reader(BarMenu menu) { this.menu = menu; }

        Item Of(object child)
        {
            int i = child is int ? (int)child : 0;
            return i > 0 && i <= menu.items.Count ? menu.items[i - 1] : null;
        }

        public object accParent { get { return null; } }
        public int accChildCount { get { return menu.items.Count; } }
        public object get_accChild(object child) { return null; } // simple ones, known by their number
        public string get_accName(object child) { var i = Of(child); return i == null ? "Menu" : i.Label; }
        public string get_accValue(object child)
        {
            var i = Of(child);
            if (i == null || i.Pick == null) return null;
            int chosen = i.Chosen();
            return i.Choices != null ? (chosen >= 0 && chosen < i.Count ? i.Choices[chosen] : null) : (chosen + 1) + " of " + i.Count;
        }
        public string get_accDescription(object child) { var i = Of(child); return i == null ? null : i.Hint; }
        public object get_accRole(object child) { var i = Of(child); return i == null ? 11 : i.Label == null ? 21 : 12; } // menu, separator, menu item
        public object get_accState(object child)
        {
            var i = Of(child);
            if (i == null || i.Label == null) return 0;
            return 0x100000 | (menu.hover >= 0 && menu.items[menu.hover] == i ? 0x84 : 0) | (i.On == true ? 0x10 : 0);
        }
        public string get_accHelp(object child) { return null; }
        public int get_accHelpTopic(out string file, object child) { file = null; return 0; }
        public string get_accKeyboardShortcut(object child) { return null; }
        public object accFocus { get { return menu.hover < 0 ? null : (object)(menu.hover + 1); } }
        public object accSelection { get { return null; } }
        public string get_accDefaultAction(object child) { var i = Of(child); return i == null || i.Run == null ? null : "Choose"; }
        public void accSelect(int how, object child) { if (Of(child) != null) menu.Hovering((int)child - 1, true); }
        public void accLocation(out int left, out int top, out int wide, out int high, object child)
        {
            var i = Of(child);
            left = menu.x + (i == null ? 0 : (int)i.Area.Left);
            top = menu.y + (i == null ? 0 : (int)i.Area.Top);
            wide = i == null ? menu.width : (int)i.Area.Width;
            high = i == null ? menu.height : (int)i.Area.Height;
        }
        public object accNavigate(int way, object start) { return null; }
        public object accHitTest(int left, int top)
        {
            int i = menu.ItemAt(new Point(left - menu.x, top - menu.y));
            return i >= 0 ? (object)(i + 1) : 0;
        }
        public void accDoDefaultAction(object child) { if (Of(child) != null) menu.Use((int)child - 1); }
        public void set_accName(object child, string name) { }
        public void set_accValue(object child, string value) { }
    }

    // ---- Windows ----

    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte Operation, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct TRACK { public int Size, Flags; public IntPtr Window; public int HoverTime; }
    [StructLayout(LayoutKind.Sequential)] struct ScreenFacts { public int Size; public RECT Whole, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, Used, Important; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int Size, Style; public Proc Proc; public int Extra, WindowExtra; public IntPtr Instance, Icon, Cursor, Back; public string Menu, ClassName; public IntPtr SmallIcon; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACK t);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern void NotifyWinEvent(uint what, IntPtr h, int thing, int child);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint otherwise);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr screen, ref ScreenFacts facts);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref POINT at, ref POINT size, IntPtr from, ref POINT start, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int what);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("oleacc.dll")] static extern IntPtr LresultFromObject(ref Guid kind, IntPtr w, IntPtr thing);
}
