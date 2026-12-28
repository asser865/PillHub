// The card that says there is something new for Pill Hub or one of its pills: at the bottom right, until it is closed. It takes
// no typing away, and it waits while something fills the whole screen. It is drawn here, like the cards of the pills, so that
// the hub does not have to load its window for it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class NewsItem
{
    public string Of;    // the id of the pill, or "hub"
    public string Name;  // with the version: "Net speed 1.6.0"
    public string Notes; // what is new in one sentence, in the words of its maker
    public List<string> New = new List<string>(), Fixed = new List<string>();

    // what came after the version "had", up to "now"
    public static NewsItem Make(string of, string name, Version had, Version now, List<Change> changes, string notes)
    {
        var item = new NewsItem { Of = of, Name = name + " " + now, Notes = notes };
        foreach (var c in changes)
        {
            if (c.Version > now || c.Version <= had) continue;
            foreach (var s in c.New) if (!item.New.Contains(s)) item.New.Add(s);
            foreach (var s in c.Fixed) if (!item.Fixed.Contains(s)) item.Fixed.Add(s);
        }
        return item;
    }

    // Where there is no room for all: some of both, so that what was fixed is never left out. The answer is how many are missing.
    public static int Some(List<string> fresh, List<string> right, int most, out List<string> one, out List<string> two)
    {
        int second = Math.Min(right.Count, Math.Max(most / 2, most - fresh.Count)), first = Math.Min(fresh.Count, most - second);
        one = fresh.GetRange(0, first);
        two = right.GetRange(0, second);
        return fresh.Count + right.Count - first - second;
    }
}

sealed class News
{
    public List<NewsItem> Ready = new List<NewsItem>();     // waiting for the user's yes
    public List<NewsItem> Installed = new List<NewsItem>(); // here already: it is said first
    public string Told = "";                                // what is remembered once the card is closed

    public string Title
    {
        get
        {
            if (Installed.Count > 0) return Installed.Count == 1 ? "An update was installed" : Installed.Count + " updates were installed";
            return Ready.Count == 1 ? "An update is ready" : Ready.Count + " updates are ready";
        }
    }

    public List<NewsItem> Items { get { return Installed.Count > 0 ? Installed : Ready; } } // what the card shows now
    public bool Waits { get { return Installed.Count == 0 && Ready.Count > 0; } }           // it can be installed from here
    public News Next { get { return Waits || Ready.Count == 0 ? null : new News { Ready = Ready, Told = Told }; } }    // the card after this one
}

sealed class UpdateCard : NativeWindow
{
    public const int Cross = 0, Quiet = 1, Main = 2, More = 3; // the places to press
    const int Most = 4;                              // items that are written out

    static readonly Color Surface = Color.FromArgb(0x1C, 0x1C, 0x1E), Raised = Color.FromArgb(0x27, 0x27, 0x2A), Lit = Color.FromArgb(0x3A, 0x3A, 0x3F),
        Rule = Color.FromArgb(0x24, 255, 255, 255), Ink = Color.FromArgb(0xEF, 0xEF, 0xEF), Muted = Color.FromArgb(0x9C, 0x9C, 0x9C),
        Blue = Color.FromArgb(0x1F, 0x6F, 0xC4), BlueLit = Color.FromArgb(0x2B, 0x7F, 0xD6), // white on them reads well
        Fresh = Color.FromArgb(0x7D, 0xB8, 0xF2);

    readonly Action<News> update, closed, more; // "Update now"; put away by the user; "What is new"
    readonly Icon icon;
    readonly Timer later = new Timer { Interval = 10000 };
    News news;
    RectangleF[] areas = new RectangleF[4];
    int hot = -1, pressed = -1;
    bool leaveAsked;

    public UpdateCard(Icon icon, Action<News> update, Action<News> closed, Action<News> more)
    {
        this.icon = icon;
        this.update = update;
        this.closed = closed;
        this.more = more;
        later.Tick += delegate { Show(); };
    }

    public News Now { get { return news; } }

    // on the thread of the tray icon
    public void Say(News fresh)
    {
        if (news != null)
        {
            // what was installed is kept until it has been seen
            foreach (var old in news.Installed)
                if (!fresh.Installed.Exists(delegate(NewsItem i) { return i.Name == old.Name; })) fresh.Installed.Add(old);
            if (fresh.Ready.Count == 0) { fresh.Ready = news.Ready; fresh.Told = news.Told; }
        }
        news = fresh;
        Show();
    }

    void Show()
    {
        if (news == null) return;
        if (Handle == IntPtr.Zero && FullScreen()) { later.Start(); return; }
        later.Stop();
        bool first = Handle == IntPtr.Zero;
        if (first)
        {
            var how = new CreateParams
            {
                Caption = news.Title + ". " + Spoken(news.Items),
                Style = unchecked((int)0x80000000),                           // a pop-up
                ExStyle = 0x00080000 | 0x08000000 | 0x00000080 | 0x00000008, // see-through, never takes focus, no button on the taskbar, on top
            };
            CreateHandle(how);
        }
        Present();
        if (first)
        {
            ShowWindow(Handle, 4); // without taking the keyboard
            NotifyWinEvent(2, Handle, -4, 0); // an alert, for a screen reader
        }
    }

    static bool FullScreen()
    {
        int state;
        return SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3 || state == 4); // full screen, a game, a talk
    }

    static string Names(List<NewsItem> items) { return string.Join(", ", items.ConvertAll(delegate(NewsItem i) { return i.Name; })); }

    // for a screen reader: the names, and what is new when it is about one
    static string Spoken(List<NewsItem> items)
    {
        if (items.Count > 1) return Names(items);
        return items[0].Name + ". " + (items[0].New.Count > 0 ? "New: " + string.Join(". ", items[0].New) + ". " : "") + (items[0].Fixed.Count > 0 ? "Fixed: " + string.Join(". ", items[0].Fixed) + "." : "");
    }

    // ---- the picture ----

    // "hot" is the place the pointer is on; "areas" gets the places to press, with an empty one for what is not there
    public static Bitmap Picture(News news, float scale, Icon icon, int hot, RectangleF[] areas)
    {
        int height;
        using (var one = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(one)) height = Draw(g, news, scale, icon, hot, areas, false);
        var picture = new Bitmap((int)Math.Round(344 * scale), height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var box = new RectangleF(0, 0, picture.Width, picture.Height);
            using (var path = Round(box, 12 * scale))
            using (var brush = new SolidBrush(Surface)) g.FillPath(brush, path);
            using (var path = Round(RectangleF.Inflate(box, -0.5f, -0.5f), 12 * scale))
            using (var pen = new Pen(Rule)) g.DrawPath(pen, path);
            Draw(g, news, scale, icon, hot, areas, true);
        }
        return picture;
    }

    // measures, and draws when "paint"; the answer is the height
    static int Draw(Graphics g, News news, float scale, Icon icon, int hot, RectangleF[] areas, bool paint)
    {
        Func<float, int> px = delegate(float v) { return (int)Math.Round(v * scale); };
        float wide = px(344), pad = px(16), room = wide - 2 * pad, y = px(14);
        using (var small = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel))
        using (var bold = new Font("Segoe UI Semibold", 12 * scale, GraphicsUnit.Pixel))
        using (var title = new Font("Segoe UI Semibold", 16 * scale, GraphicsUnit.Pixel))
        using (var name = new Font("Segoe UI Semibold", 13 * scale, GraphicsUnit.Pixel))
        using (var format = new StringFormat(StringFormat.GenericTypographic))
        {
            format.Trimming = StringTrimming.EllipsisWord;
            format.FormatFlags |= StringFormatFlags.LineLimit;

            // words in the given width, at most so many lines; the answer is how high they are
            float from = pad;
            Func<string, Font, Color, float, int, float, float> write = delegate(string text, Font font, Color color, float top, int lines, float width)
            {
                float line = font.GetHeight(g), high = g.MeasureString(text, font, new SizeF(width, line * lines + 1), format).Height;
                if (paint)
                    using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, new RectangleF(from, top, width, high + 1), format);
                return (float)Math.Ceiling(high);
            };

            areas[Cross] = new RectangleF(wide - px(36), px(8), px(28), px(28));
            if (paint)
            {
                if (icon != null) using (var mark = icon.ToBitmap()) g.DrawImage(mark, new RectangleF(pad, y, px(16), px(16)));
                using (var brush = new SolidBrush(Muted)) g.DrawString("Pill Hub", small, brush, pad + px(24), y, format);
                var cross = areas[Cross];
                if (hot == Cross)
                    using (var path = Round(cross, 6 * scale))
                    using (var brush = new SolidBrush(Raised)) g.FillPath(brush, path);
                using (var pen = new Pen(hot == Cross ? Ink : Muted, 1.3f * scale))
                {
                    float x = cross.X + cross.Width / 2, m = cross.Y + cross.Height / 2, r = 4.5f * scale;
                    g.DrawLine(pen, x - r, m - r, x + r, m + r);
                    g.DrawLine(pen, x - r, m + r, x + r, m - r);
                }
            }
            y += px(28);
            y += write(news.Title, title, Ink, y, 2, room);

            var items = news.Items;
            int each = items.Count == 1 ? 5 : items.Count == 2 ? 3 : 0; // sentences for one of them; with more there is room for one line only
            for (int i = 0; i < items.Count && i < Most; i++)
            {
                y += px(10);
                y += write(items[i].Name, name, Ink, y, 1, room);
                if (items[i].New.Count + items[i].Fixed.Count > 0 && (each > 0 || string.IsNullOrEmpty(items[i].Notes)))
                {
                    List<string> one, two;
                    int left = NewsItem.Some(items[i].New, items[i].Fixed, Math.Max(1, each), out one, out two);
                    foreach (var part in new[] { one, two })
                        for (int k = 0; k < part.Count; k++)
                        {
                            y += px(k == 0 ? 5 : 3);
                            from = pad;
                            if (k == 0) write(part == one ? "New" : "Fixed", bold, part == one ? Fresh : Ink, y, 1, px(44));
                            from = pad + px(44);
                            y += write(part[k], small, Muted, y, 2, room - px(44));
                        }
                    if (left > 0 && each > 0) y += px(4) + write("and " + left + " more", small, Muted, y + px(4), 1, room - px(44));
                    from = pad;
                }
                else if (!string.IsNullOrEmpty(items[i].Notes)) y += px(2) + write(items[i].Notes, small, Muted, y + px(2), 3, room);
            }
            if (items.Count > Most) y += px(8) + write("and " + (items.Count - Most) + " more", small, Muted, y + px(8), 1, room);

            // both at once: first what is here, then the card for what waits
            if (news.Ready.Count > 0 && !news.Waits)
            {
                y += px(12);
                if (paint) using (var pen = new Pen(Rule)) g.DrawLine(pen, pad, y, wide - pad, y);
                y += px(8);
                y += write(news.Ready.Count == 1 ? "1 more update is ready" : news.Ready.Count + " more updates are ready", small, Muted, y, 2, room);
            }

            y += px(16);
            float high2 = px(32), right = wide - pad;
            Func<string, bool, int, RectangleF> button = delegate(string words, bool strong, int which)
            {
                float width = (float)Math.Ceiling(g.MeasureString(words, name, int.MaxValue, format).Width) + px(32);
                var area = new RectangleF(right - width, y, width, high2);
                right = area.Left - px(8);
                if (paint)
                {
                    using (var path = Round(area, 6 * scale))
                    using (var brush = new SolidBrush(strong ? hot == which ? BlueLit : Blue : hot == which ? Lit : Raised)) g.FillPath(brush, path);
                    var size = g.MeasureString(words, name, int.MaxValue, format);
                    using (var brush = new SolidBrush(strong ? Color.White : Ink)) g.DrawString(words, name, brush, area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, format);
                }
                return area;
            };
            if (news.Waits)
            {
                areas[Main] = button("Update now", true, Main);
                areas[Quiet] = button("Later", false, Quiet);
            }
            else
            {
                areas[Main] = RectangleF.Empty;
                areas[Quiet] = button(news.Ready.Count > 0 ? "Next" : "Close", news.Ready.Count > 0, Quiet);
            }
            right = pad + (float)Math.Ceiling(g.MeasureString("What is new", name, int.MaxValue, format).Width) + px(32); // at the left end
            areas[More] = button("What is new", false, More);
            y += high2 + pad;
        }
        return (int)Math.Ceiling(y);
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

    void Present()
    {
        float scale;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        using (var picture = Picture(news, scale, icon, hot, areas))
        {
            var work = Screen.PrimaryScreen.WorkingArea;
            var at = new Point(work.Right - picture.Width - (int)(12 * scale), work.Bottom - picture.Height - (int)(12 * scale));
            var size = picture.Size;
            var from = Point.Empty;
            var blend = new BLEND { Alpha = 255, Format = 1 };
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), pixels = picture.GetHbitmap(Color.FromArgb(0)), before = SelectObject(memory, pixels);
            UpdateLayeredWindow(Handle, screen, ref at, ref size, memory, ref from, 0, ref blend, 2);
            SelectObject(memory, before);
            DeleteObject(pixels);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // ---- the pointer ----

    public int At(Point at)
    {
        for (int i = 0; i < areas.Length; i++)
            if (!areas[i].IsEmpty && areas[i].Contains(at)) return i;
        return -1;
    }

    public void Press(int area)
    {
        if (area < 0 || news == null) return;
        var was = news;
        news = null;
        later.Stop();
        if (Handle != IntPtr.Zero) DestroyHandle();
        hot = pressed = -1;
        leaveAsked = false;
        if (area == Main && was.Waits) update(was);
        if (area == More) more(was); // the page there has both
        else if (was.Next != null)
        {
            closed(new News { Installed = was.Installed });
            news = was.Next;
            Show();
            return;
        }
        closed(was);
    }

    // the hub is ending: nothing is marked as seen
    public void Drop()
    {
        news = null;
        later.Dispose();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }

    static Point Place(IntPtr l) { long v = l.ToInt64(); return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF)); }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x21: m.Result = (IntPtr)3; return; // a click does not activate it
            case 0x20: // the cursor
                if (hot < 0) break;
                SetCursor(Cursors.Hand.Handle);
                m.Result = (IntPtr)1;
                return;
            case 0x200: // the pointer moves
                if (!leaveAsked)
                {
                    var track = new TRACK { Size = Marshal.SizeOf(typeof(TRACK)), Flags = 2, Window = Handle };
                    leaveAsked = TrackMouseEvent(ref track);
                }
                int on = At(Place(m.LParam));
                if (on != hot && news != null) { hot = on; Present(); }
                return;
            case 0x2A3: // and leaves
                leaveAsked = false;
                if (hot >= 0 && news != null) { hot = -1; Present(); }
                return;
            case 0x201: pressed = At(Place(m.LParam)); return;
            case 0x202:
                int up = At(Place(m.LParam)), down = pressed;
                pressed = -1;
                if (up == down) Press(up);
                return;
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct TRACK { public int Size, Flags; public IntPtr Window; public int Hover; }

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern void NotifyWinEvent(uint what, IntPtr window, int thing, int child);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr from, ref Point start, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACK track);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
}
