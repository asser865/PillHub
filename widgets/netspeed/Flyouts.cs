// The right-click menu and the hover summary of the pill.
using System;
using System.Collections.Generic;
using System.Drawing;

class Menu : Layer
{
    class Item
    {
        public string Glyph, Label, Hint;
        public bool? On;
        public Action Run;
        public RectangleF Area;
        public bool Stay; // the menu stays open, to show another page
        // a row of choices: text segments, or colour dots when Dots is set
        public string[] Choices;
        public Color[] Dots;
        public Func<int> Chosen;
        public Action<int> Pick;
        public RectangleF[] Cells;
    }

    const int Retake = 0x8001; // WM_APP + 1
    readonly List<Item> items = new List<Item>();
    readonly DateTime opened = DateTime.UtcNow;
    Native.RECT anchor;
    int hover = -1;
    bool tracking;
    public Action Closed;

    // on: null for a plain entry, otherwise the state of a switch
    public void Add(string glyph, string label, string hint, bool? on, Action run)
    {
        items.Add(new Item { Glyph = glyph, Label = label, Hint = hint, On = on, Run = run });
    }

    public void Separator() { items.Add(new Item()); }

    // an entry that swaps the menu for another page instead of closing it
    public void AddPage(string glyph, string label, string hint, Action show)
    {
        items.Add(new Item { Glyph = glyph, Label = label, Hint = hint, Run = show, Stay = true });
    }

    public void Choice(string label, string[] choices, Func<int> chosen, Action<int> pick)
    {
        items.Add(new Item { Label = label, Choices = choices, Chosen = chosen, Pick = pick });
    }

    // a dot of Color.Empty means automatic, Color.Transparent means "pick any colour"
    public void Colours(string label, Color[] dots, Func<int> chosen, Action<int> pick)
    {
        items.Add(new Item { Label = label, Dots = dots, Chosen = chosen, Pick = pick });
    }

    public void Clear()
    {
        items.Clear();
        hover = -1;
    }

    public void Open(IntPtr pill)
    {
        Native.GetWindowRect(pill, out anchor);
        Create("NetSpeedPill menu", 0);
        Reflow();
        Native.ShowWindow(Handle, 5);
        Native.SetForegroundWindow(Handle);
        Native.SetTimer(Handle, (IntPtr)1, 30, IntPtr.Zero);
    }

    void Reflow()
    {
        Draw();
        var at = Desk.Beside(anchor, anchor.Right - Width, Width, Height, 12);
        X = at.X;
        Y = at.Y;
        Present();
    }

    void Draw()
    {
        float width = Paint.Px(248), pad = Paint.Px(6), y = pad;
        foreach (var item in items)
        {
            float h = item.Label == null ? Paint.Px(9) : item.Pick != null ? Paint.Px(56) : Paint.Px(item.Hint == null ? 32 : 46);
            item.Area = new RectangleF(pad, y, width - 2 * pad, h);
            y += h;
        }
        var g = Surface((int)width, (int)Math.Ceiling(y + pad));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(12), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(12), Paint.Rule);

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var a = item.Area;
            if (item.Label == null)
            {
                using (var brush = new SolidBrush(Paint.Rule)) g.FillRectangle(brush, a.Left + Paint.Px(8), a.Top + a.Height / 2, a.Width - Paint.Px(16), 1);
                continue;
            }
            if (item.Pick != null)
            {
                DrawChoices(g, item);
                continue;
            }
            if (i == hover) Paint.Fill(g, a, Paint.Px(8), Paint.Hover);
            var glyph = Paint.Font("Segoe MDL2 Assets", 14);
            Paint.Text(g, item.Glyph, glyph, Paint.Ink, a.Left + Paint.Px(10), a.Top + (a.Height - Paint.Px(14)) / 2);

            var label = Paint.Font(13);
            var hint = Paint.Font(11);
            float first = Paint.LineHeight(g, label), second = item.Hint == null ? 0 : Paint.LineHeight(g, hint);
            float top = a.Top + (a.Height - first - second) / 2, left = a.Left + Paint.Px(36);
            Paint.Text(g, item.Label, label, Paint.Ink, left, top);
            if (item.Hint != null) Paint.Text(g, item.Hint, hint, Paint.Muted, left, top + first);

            if (item.On.HasValue)
            {
                var pill = new RectangleF(a.Right - Paint.Px(8) - Paint.Px(32), a.Top + (a.Height - Paint.Px(16)) / 2, Paint.Px(32), Paint.Px(16));
                Paint.Fill(g, pill, pill.Height / 2, item.On.Value ? Paint.On : Paint.Off);
                float knob = Paint.Px(10), inset = (pill.Height - knob) / 2;
                float kx = item.On.Value ? pill.Right - inset - knob : pill.Left + inset;
                using (var brush = new SolidBrush(Paint.Ink)) g.FillEllipse(brush, kx, pill.Top + inset, knob, knob);
            }
        }
    }

    void DrawChoices(Graphics g, Item item)
    {
        var a = item.Area;
        Paint.Text(g, item.Label, Paint.Font(11), Paint.Muted, a.Left + Paint.Px(10), a.Top + Paint.Px(5));
        int count = item.Dots != null ? item.Dots.Length : item.Choices.Length, chosen = item.Chosen();
        float left = a.Left + Paint.Px(8), width = a.Width - Paint.Px(16), top = a.Top + Paint.Px(25), height = Paint.Px(26);
        item.Cells = new RectangleF[count];
        for (int i = 0; i < count; i++) item.Cells[i] = new RectangleF(left + i * width / count, top, width / count, height);

        if (item.Dots == null)
        {
            var font = Paint.Font(12);
            Paint.Fill(g, new RectangleF(left, top, width, height), Paint.Px(7), Paint.Off);
            for (int i = 0; i < count; i++)
            {
                var cell = item.Cells[i];
                if (i == chosen) Paint.Fill(g, cell, Paint.Px(7), Paint.On);
                Paint.Text(g, item.Choices[i], font, Paint.Ink, cell.Left + (cell.Width - Paint.Width(g, item.Choices[i], font)) / 2, cell.Top + (cell.Height - Paint.LineHeight(g, font)) / 2);
            }
            return;
        }

        float size = Paint.Px(16);
        for (int i = 0; i < count; i++)
        {
            var cell = item.Cells[i];
            var dot = new RectangleF(cell.Left + (cell.Width - size) / 2, cell.Top + (cell.Height - size) / 2, size, size);
            var colour = item.Dots[i];
            if (colour.IsEmpty) // automatic: half light, half dark
            {
                using (var light = new SolidBrush(Paint.Ink)) g.FillPie(light, dot.X, dot.Y, size, size, 90, 180);
                using (var dark = new SolidBrush(Color.FromArgb(0x11, 0x12, 0x16))) g.FillPie(dark, dot.X, dot.Y, size, size, 270, 180);
                using (var pen = new Pen(Paint.Muted)) g.DrawEllipse(pen, dot);
            }
            else if (colour.A == 0) // any other colour
            {
                using (var pen = new Pen(Paint.Muted, Paint.Scale)) g.DrawEllipse(pen, dot);
                var plus = Paint.Font("Segoe MDL2 Assets", 9);
                Paint.Text(g, "\uE710", plus, Paint.Ink, dot.Left + (size - Paint.Px(9)) / 2, dot.Top + (size - Paint.Px(9)) / 2);
            }
            else
            {
                using (var brush = new SolidBrush(colour)) g.FillEllipse(brush, dot);
            }
            if (i == chosen)
            {
                var ring = dot;
                ring.Inflate(Paint.Px(3), Paint.Px(3));
                using (var pen = new Pen(Paint.On, 1.6f * Paint.Scale)) g.DrawEllipse(pen, ring);
            }
        }
    }

    int ItemAt(Point p)
    {
        for (int i = 0; i < items.Count; i++)
            if (items[i].Label != null && items[i].Area.Contains(p.X, p.Y)) return i;
        return -1;
    }

    void Hovering(int index)
    {
        if (index == hover) return;
        hover = index;
        Draw();
        Present();
    }

    public void Close() { if (Handle != IntPtr.Zero) Native.PostMessage(Handle, 0x10, IntPtr.Zero, IntPtr.Zero); }

    public override void Destroy()
    {
        if (Handle == IntPtr.Zero) return;
        Native.KillTimer(Handle, (IntPtr)1);
        base.Destroy();
        if (Closed != null) Closed();
    }

    static bool Inside(Native.RECT r, Native.POINT p) { return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom; }

    protected override bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        switch (m)
        {
            case 0x10: Destroy(); return true;
            case 0x06: // activation changed
                if ((w.ToInt64() & 0xFFFF) != 0) return false;
                // right after opening, focus can bounce back to the window underneath: take it again instead of vanishing
                if ((DateTime.UtcNow - opened).TotalMilliseconds < 400) Native.PostMessage(Handle, Retake, IntPtr.Zero, IntPtr.Zero);
                else Close();
                return false;
            case Retake: Native.SetForegroundWindow(Handle); return true;
            case 0x113: // a click on something that never takes focus, such as the dock, still closes the menu
                if ((Native.GetAsyncKeyState(1) & 0x8000) == 0 && (Native.GetAsyncKeyState(2) & 0x8000) == 0) return true;
                Native.POINT p;
                Native.RECT me = new Native.RECT { Left = X, Top = Y, Right = X + Width, Bottom = Y + Height };
                Native.GetCursorPos(out p);
                if (!Inside(me, p) && !Inside(anchor, p)) Close();
                return true;
            case 0x200: // mouse move
                if (!tracking)
                {
                    var t = new Native.TRACK { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.TRACK)), Flags = 2, Hwnd = Handle };
                    tracking = Native.TrackMouseEvent(ref t);
                }
                Hovering(ItemAt(At(l)));
                return true;
            case 0x2A3: tracking = false; Hovering(-1); return true; // mouse left
            case 0x20: // cursor
                if (hover < 0) return false;
                if (items[hover].Pick != null) return false;
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero, 32649));
                result = (IntPtr)1;
                return true;
            case 0x202: // left button up
                var at = At(l);
                int i = ItemAt(at);
                if (i < 0) return true;
                var picked = items[i];
                if (picked.Pick != null)
                {
                    for (int c = 0; c < picked.Cells.Length; c++)
                    {
                        if (!picked.Cells[c].Contains(at.X, at.Y)) continue;
                        var pick = picked.Pick;
                        // the colour dialog takes over, so the menu goes first
                        if (picked.Dots != null && !picked.Dots[c].IsEmpty && picked.Dots[c].A == 0) Destroy();
                        pick(c);
                        if (Handle != IntPtr.Zero) { Draw(); Present(); }
                        break;
                    }
                    return true;
                }
                if (picked.Stay)
                {
                    picked.Run();
                    Reflow();
                    return true;
                }
                var run = picked.Run;
                Destroy();
                run();
                return true;
            case 0x100: // key down
                if (w.ToInt64() == 27) Close();
                return true;
            default: return false;
        }
    }
}

class Tip : Layer
{
    string shown;
    bool visible;

    public Tip() { Create("NetSpeedPill summary", 0x08000000 | 0x20); } // never takes focus or clicks

    public bool Visible { get { return visible; } }

    // what else the card shows; it is only drawn again when this or the text is different
    protected virtual string Extra() { return ""; }

    public void Show(string text, Native.RECT pill)
    {
        string content = Extra() + "\n" + text;
        if (content != shown)
        {
            shown = content;
            Draw(text);
        }
        var at = Desk.Beside(pill, pill.Left + (pill.Right - pill.Left - Width) / 2, Width, Height, 10);
        X = at.X;
        Y = at.Y;
        Present();
        if (!visible) Native.ShowWindow(Handle, 8); // show without activating
        visible = true;
    }

    protected virtual void Draw(string text)
    {
        var font = Paint.Font(12);
        var lines = text.Replace("\r", "").Split('\n');
        var g = Surface(1, 1);
        float line = Paint.LineHeight(g, font), widest = 0;
        foreach (var s in lines) widest = Math.Max(widest, Paint.Width(g, s, font));
        g = Surface((int)Math.Ceiling(widest) + Paint.Px(20), (int)Math.Ceiling(line * lines.Length) + Paint.Px(14));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(8), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(8), Paint.Rule);
        for (int i = 0; i < lines.Length; i++) Paint.Text(g, lines[i], font, Paint.Ink, Paint.Px(10), Paint.Px(7) + i * line);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        Native.ShowWindow(Handle, 0);
    }
}

// The speed pill's card: the apps that use the internet most, over the totals.
class AppsTip : Tip
{
    const int Most = 4;
    static readonly Color Faded = Color.FromArgb(115, Paint.Ink); // for what goes up, as on the pill
    readonly Func<AppList> read;
    readonly List<AppUse> top = new List<AppUse>();
    string title, note;
    bool live;

    public AppsTip(Func<AppList> read) { this.read = read; }

    // decides what to show and tells it in words, so an unchanged card is not drawn again
    protected override string Extra()
    {
        var list = read();
        top.Clear();
        title = "Using the internet now";
        note = null;
        if (list == null) note = "Looking\u2026";
        else if (list.Offline) note = "This PC is offline";
        else if (list.Failed) note = "Windows did not say";
        else
        {
            // the busy ones first, then those that were online a moment ago, so the card does not shrink and grow
            foreach (var use in list.Apps) if (use.Speed >= AppsPanel.Quiet || use.Total >= 10 * 1024) top.Add(use);
            top.Sort(delegate(AppUse a, AppUse b)
            {
                int c = (Idle(b) ? 0 : b.Speed).CompareTo(Idle(a) ? 0 : a.Speed);
                return c != 0 ? c : b.Total.CompareTo(a.Total);
            });
            if (top.Count > Most) top.RemoveRange(Most, top.Count - Most);
            if (top.Count == 0) note = "All quiet: no app is using much";
            else if (!list.Live) title = "Used the internet in the last minute";
            else if (Idle(top[0])) title = "All quiet now. Used the internet lately:";
        }
        live = list != null && list.Live;
        string words = title + note;
        foreach (var use in top) words += "|" + use.App.Name + Figure(use);
        return words;
    }

    static bool Idle(AppUse use) { return use.Speed < AppsPanel.Quiet; }

    string Figure(AppUse use) { return !live ? Store.Size(use.Total) : Idle(use) ? "Idle" : Store.Speed(use.Speed); }

    // each line of the text is "name, tab, received, tab, sent", or just words
    protected override void Draw(string text)
    {
        var small = Paint.Font(11);
        var font = Paint.Font(12);
        var strong = Paint.Font("Segoe UI Semibold", 12);
        var lines = text.Replace("\r", "").Split('\n');
        var g = Surface(1, 1);
        float pad = Paint.Px(12), row = Paint.Px(26), icon = Paint.Px(18), line = Paint.LineHeight(g, font) + Paint.Px(2), head = Paint.LineHeight(g, small);
        int width = Paint.Px(272);
        float height = pad + head + Paint.Px(5) + row * Math.Max(1, top.Count) + Paint.Px(13) + line * lines.Length + pad - Paint.Px(3);
        g = Surface(width, (int)Math.Ceiling(height));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(12), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(12), Paint.Rule);

        float right = width - pad, y = pad;
        Paint.Text(g, title, small, Paint.Muted, pad, y);
        y += head + Paint.Px(5);
        float middle = (row - Paint.LineHeight(g, font)) / 2;
        if (note != null) { Paint.Text(g, note, font, Paint.Ink, pad, y + middle); y += row; }
        foreach (var use in top)
        {
            string figure = Figure(use);
            bool idle = live && Idle(use);
            float wide = Paint.Width(g, figure, idle ? font : strong), left = pad + icon + Paint.Px(9);
            DrawIcon(g, use.App, new RectangleF(pad, y + (row - icon) / 2, icon, icon));
            Paint.Text(g, Fit(g, use.App.Name, font, right - wide - Paint.Px(10) - left), font, Paint.Ink, left, y + middle);
            Paint.Text(g, figure, idle ? font : strong, idle ? Paint.Muted : Paint.Ink, right - wide, y + middle);
            y += row;
        }

        using (var brush = new SolidBrush(Paint.Rule)) g.FillRectangle(brush, pad, y + Paint.Px(6), width - 2 * pad, 1);
        y += Paint.Px(13);
        float column = Paint.Px(82); // room for one amount with its arrow
        foreach (var words in lines)
        {
            var parts = words.Split('\t');
            Paint.Text(g, parts[0], parts.Length == 3 ? font : small, Paint.Muted, pad, y);
            if (parts.Length == 3)
                for (int i = 0; i < 2; i++)
                {
                    float x = right - (1 - i) * column - Paint.Width(g, parts[i + 1], font);
                    Paint.Text(g, parts[i + 1], font, Paint.Ink, x, y);
                    Paint.Text(g, i == 0 ? "\u2193" : "\u2191", strong, i == 0 ? Paint.Ink : Faded, x - Paint.Px(13), y);
                }
            y += line;
        }
    }

    static string Fit(Graphics g, string text, Font font, float room)
    {
        if (Paint.Width(g, text, font) <= room) return text;
        while (text.Length > 1 && Paint.Width(g, text + "\u2026", font) > room) text = text.Substring(0, text.Length - 1);
        return text.TrimEnd() + "\u2026";
    }

    static void DrawIcon(Graphics g, AppInfo app, RectangleF at)
    {
        if (app.Icon != null)
        {
            var before = g.InterpolationMode;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(app.Icon, at);
            g.InterpolationMode = before;
            return;
        }
        Paint.Fill(g, at, Paint.Px(5), Paint.Off);
        string sign = app.Glyph ?? app.Name.Substring(0, 1).ToUpperInvariant();
        var font = app.Glyph != null ? Paint.Font("Segoe MDL2 Assets", 9.5f) : Paint.Font("Segoe UI Semibold", 10.5f);
        Paint.Text(g, sign, font, Paint.Ink, at.Left + (at.Width - Paint.Width(g, sign, font)) / 2, at.Top + (at.Height - Paint.LineHeight(g, font)) / 2);
    }
}
