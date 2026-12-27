// What the panel shows, and how. It is drawn from this description alone, so every state of it can be drawn into a
// picture without a window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed class PanelState
{
    public Metrics Metrics;
    public int Open = -1;      // whose list of apps is open: 0 processor, 1 memory, 2 graphics
    public AppLoads Loads;     // that list
    public AutoBoost Auto;
    public TempClean Temp;     // the cleaning that runs by itself
    public bool Working;       // Boost, or emptying the file cache
    public string Note;        // what came of it
    public Cleanup Cleanup;    // Deep cleanup
    public bool Cleans;        // the panel shows that, and not the readings
    public int Room;           // how high the screen lets it be, in points, or 0
    public int Hover, Focus;   // one of the areas below, or 0
}

sealed class PanelLook
{
    public const int Cpu = 1, Ram = 2, Gpu = 3, BoostNow = 4, Less = 5, More = 6, Auto = 7, Manager = 8, Scan = 9, Back = 10, Kind = 11 /* to 15 */, Go = 16, Storage = 17, TempSmaller = 18, TempBigger = 19, TempAuto = 20;
    const float Usual = 1.15f; // the whole panel with everything in it is this much larger than the sizes here
    public const int Width = 340;
    const int Edge = 18, Meter = 58, Line = 28, Free = 68, AutoRow = 42, Clean = 58, Last = 42, Top = 6;
    const int Title = 46, Sum = 74, KindRow = 46, Finish = 60; // of the cleanup
    const int List = AppLoads.Shown * Line + 26;

    static readonly Color Card = Color.FromArgb(0x1C, 0x1C, 0x1E), Rim = Color.FromArgb(0x30, 255, 255, 255), Rule = Color.FromArgb(0x24, 255, 255, 255),
        Lit = Color.FromArgb(0x14, 255, 255, 255), Ink = Color.FromArgb(0xEF, 0xEF, 0xEF), Muted = Color.FromArgb(0xA6, 0xA6, 0xAA), Faint = Color.FromArgb(0x5C, 0x5C, 0x62),
        On = Color.FromArgb(0x33, 0x8C, 0xED), Off = Color.FromArgb(0x4A, 0x4A, 0x50), OnMint = Color.FromArgb(0x07, 0x24, 0x1C);
    static readonly Color[] Colours = { Color.FromArgb(0x78, 0xC5, 0xFF), Color.FromArgb(0x68, 0xDF, 0xBC), Color.FromArgb(0xC3, 0xA3, 0xFF) };
    static readonly string[] Names = { "CPU", "RAM", "GPU" };
    static readonly Color[] KindColours = { Colours[1], Colours[0], Colours[2], Color.FromArgb(0xF2, 0xC1, 0x6B), Color.FromArgb(0xB4, 0xB4, 0xBA) };
    static readonly string[] KindNames = { "App caches", "Browser caches", "Temporary files", "Windows caches", "Recycle Bin" };
    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    readonly PanelState s;
    readonly Dictionary<int, RectangleF> areas = new Dictionary<int, RectangleF>();
    readonly float free, auto, clean, tidy, last;
    public readonly float Height;
    public float Larger { get { return s.Room <= 0 ? Usual : Math.Min(Usual, s.Room / Paint.Scale / Height); } } // less on a low screen
    public int PixelsWide { get { return Paint.Px(Width * Larger); } }
    public int PixelsHigh { get { return Paint.Px(Height * Larger); } }

    // the order of the Tab key
    public readonly List<int> Order = new List<int>();

    public PanelLook(PanelState state)
    {
        s = state;
        float y = Top;
        if (s.Cleans)
        {
            Put(Back, new RectangleF(8, 9, 32, 32));
            y = Title + Sum;
            bool choose = s.Cleanup.Stage == Cleanup.Found;
            for (int i = 0; i < Cleanup.Kinds; i++, y += KindRow) if (choose && s.Cleanup.Of(i) > 0) Put(Kind + i, new RectangleF(6, y, Width - 12, KindRow));
            clean = y += 6;
            Put(Go, new RectangleF(Width - Edge - 92, y + 14, 92, 32));
            last = y += Finish;
            Put(Storage, new RectangleF(6, y + 5, Width - 12, Last - 8));
            Height = y + Last + 2;
            return;
        }
        for (int i = 0; i < 3; i++)
        {
            Put(Cpu + i, new RectangleF(6, y, Width - 12, Meter));
            y += Meter + (s.Open == i ? List : 0);
        }
        free = y += 6;
        Put(BoostNow, new RectangleF(Width - Edge - 92, y + 11, 92, 32));
        auto = y += Free;
        if (s.Auto.Enabled)
        {
            Put(Less, new RectangleF(Width - Edge - 144, y + 6, 30, 30));
            Put(More, new RectangleF(Width - Edge - 76, y + 6, 30, 30));
        }
        Put(Auto, new RectangleF(Width - Edge - 38, y + 9, 42, 24));
        clean = y += AutoRow + 4;
        Put(Scan, new RectangleF(Width - Edge - 92, y + 13, 92, 32));
        tidy = y += Clean - 4;
        if (s.Temp.Limit > 0)
        {
            Put(TempSmaller, new RectangleF(Width - Edge - 158, y + 6, 30, 30));
            Put(TempBigger, new RectangleF(Width - Edge - 76, y + 6, 30, 30));
        }
        Put(TempAuto, new RectangleF(Width - Edge - 38, y + 9, 42, 24));
        last = y += AutoRow + 4;
        Put(Manager, new RectangleF(6, y + 5, Width - 12, Last - 8));
        Height = y + Last + 2;
    }

    void Put(int id, RectangleF area) { areas[id] = area; Order.Add(id); }

    public int At(float x, float y)
    {
        foreach (int id in Order) if (areas[id].Contains(x, y)) return id;
        return 0;
    }

    // ---- drawing ----

    Graphics g;

    static Font Font(float size, bool strong, string family = null)
    {
        family = family ?? (strong ? "Segoe UI Semibold" : "Segoe UI");
        Font f;
        string key = family + size;
        if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(family, size, GraphicsUnit.Pixel);
        return f;
    }

    // "middle": the height of the middle of the line; "width": what does not fit ends in dots
    float Text(string text, float x, float middle, float size, Color colour, bool strong = false, StringAlignment align = StringAlignment.Near, float width = 0)
    {
        using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
        using (var brush = new SolidBrush(colour))
        {
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            format.Alignment = align;
            format.LineAlignment = StringAlignment.Center;
            var font = Font(size, strong);
            if (width > 0)
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, font, brush, new RectangleF(x, middle - size, width, size * 2), format);
                return width;
            }
            g.DrawString(text, font, brush, new PointF(x, middle), format);
            return g.MeasureString(text, font, 1000, format).Width;
        }
    }

    // whether a note is written out whole
    public static bool Fits(string note)
    {
        using (var b = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(b))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            return g.MeasureString(note, Font(12, false), 1000, StringFormat.GenericTypographic).Width <= Width - 2 * Edge - 6;
        }
    }

    void Glyph(string sign, float x, float y, float size, Color colour)
    {
        using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
        using (var brush = new SolidBrush(colour))
        {
            format.Alignment = format.LineAlignment = StringAlignment.Center;
            g.DrawString(sign, Font(size, false, "Segoe MDL2 Assets"), brush, new PointF(x, y), format);
        }
    }

    void Across(float y)
    {
        using (var pen = new Pen(Rule)) g.DrawLine(pen, Edge, y, Width - Edge, y);
    }

    void Mark(int id, float radius)
    {
        RectangleF r = areas[id];
        if (s.Hover == id) Paint.Fill(g, r, radius, Lit);
        if (s.Focus == id) Paint.Outline(g, r, radius, Ink);
    }

    public void Draw(Graphics to)
    {
        g = to;
        g.ResetTransform();
        g.ScaleTransform(Paint.Scale * Larger, Paint.Scale * Larger);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        Paint.Fill(g, new RectangleF(0, 0, Width, Height), 12, Card);
        Paint.Outline(g, new RectangleF(0, 0, Width, Height), 12, Rim);
        if (s.Cleans) { DrawCleanup(); return; }

        var now = s.Metrics.Current;
        for (int i = 0; i < 3; i++)
        {
            RectangleF r = areas[Cpu + i];
            Mark(Cpu + i, 8);
            string name = Names[i];
            float wide = Text(name, Edge, r.Top + 18, 11.5f, Colours[i], true);
            if (i == 2 && s.Open == 2 && now.Engine.Length > 0) Text(Part(now.Engine), Edge + wide + 6, r.Top + 18, 11.5f, Muted);
            Text(now.Percent(i), Edge, r.Top + 38, 21, Ink, true);
            Chart(i, new RectangleF(100, r.Top + 12, Width - 100 - 46, 34));
            Glyph(s.Open == i ? "\uE70E" : "\uE70D", Width - 25, r.Top + Meter / 2f, 10, s.Hover == Cpu + i ? Ink : Muted);
            if (s.Open == i) Apps(r.Bottom);
        }

        Across(free);
        float line = free + 27;
        if (now.Total > 0)
        {
            float wide = Text(BoostRules.Size(now.Available * 1024) + " free", Edge, line, 15, Ink, true);
            Text("of " + now.Total.ToString("0.0") + " GB", Edge + wide + 6, line + 1, 12, Muted);
        }
        else Text("No reading of the memory", Edge, line, 13, Muted);
        string note = s.Note ?? (now.Cache >= 0 ? "File cache " + BoostRules.Size(now.Cache) : "");
        Text(note, Edge, free + 53, 12, s.Note != null && !s.Working ? Ink : Muted, false, StringAlignment.Near, Width - 2 * Edge);
        Button(BoostNow, s.Working ? "Working\u2026" : "Boost", !s.Working);

        float row = auto + AutoRow / 2f;
        float label = Text("Auto Boost", Edge, row, 13, Ink, true);
        if (s.Auto.Enabled)
        {
            Text("at", Edge + label + 6, row, 12, Muted);
            Mark(Less, 8);
            Mark(More, 8);
            Glyph("\uE738", areas[Less].Left + 15, row, 11, s.Auto.Threshold > AutoBoost.Minimum ? Ink : Faint);
            Glyph("\uE710", areas[More].Left + 15, row, 11, s.Auto.Threshold < AutoBoost.Maximum ? Ink : Faint);
            Text(s.Auto.Threshold + "%", (areas[Less].Right + areas[More].Left) / 2, row, 13, Ink, true, StringAlignment.Center);
        }
        else Text("when memory runs full", Edge + label + 8, row, 12, Muted);
        RectangleF knob = areas[Auto];
        if (s.Focus == Auto) Paint.Outline(g, knob, 12, Ink);
        Switch(new RectangleF(Width - Edge - 34, row - 9.5f, 34, 19), s.Auto.Enabled, s.Hover == Auto);

        Across(clean);
        float middle = clean + Clean / 2f;
        bool works = s.Cleanup != null && s.Cleanup.Working;
        Glyph("\uEA99", Edge + 9, middle, 17, Ink);
        Text("Deep cleanup", Edge + 28, middle - 9, 13, Ink, true);
        Text(works ? s.Cleanup.Stage == Cleanup.Cleaning ? CleanRules.Size(s.Cleanup.Freed) + " cleaned so far" : CleanRules.Size(s.Cleanup.All) + " found so far" : "Caches and temporary files", Edge + 28, middle + 9, 12, Muted);
        Button(Scan, works ? "Show" : "Scan", false);

        // under it, as Auto Boost is under Boost
        float below = tidy + AutoRow / 2f;
        float named = Text("Auto clean", Edge + 28, below, 13, Ink, true);
        bool tidies = s.Temp.Limit > 0;
        if (tidies)
        {
            Text("at", Edge + 28 + named + 6, below, 12, Muted);
            Mark(TempSmaller, 8);
            Mark(TempBigger, 8);
            Glyph("\uE738", areas[TempSmaller].Left + 15, below, 11, TempClean.Step(s.Temp.Limit, -1) < s.Temp.Limit ? Ink : Faint);
            Glyph("\uE710", areas[TempBigger].Left + 15, below, 11, TempClean.Step(s.Temp.Limit, 1) > s.Temp.Limit ? Ink : Faint);
            Text(CleanRules.Size(s.Temp.Limit * 1048576L), (areas[TempSmaller].Right + areas[TempBigger].Left) / 2, below, 13, Ink, true, StringAlignment.Center);
        }
        else Text("temporary files", Edge + 28 + named + 8, below, 12, Muted);
        if (s.Focus == TempAuto) Paint.Outline(g, areas[TempAuto], 12, Ink);
        Switch(new RectangleF(Width - Edge - 34, below - 9.5f, 34, 19), tidies, s.Hover == TempAuto);

        Foot(Manager, "Task Manager");
    }

    void Foot(int id, string text)
    {
        Across(last);
        Mark(id, 8);
        float middle = areas[id].Top + areas[id].Height / 2;
        Text(text, Edge, middle, 13, Ink);
        Glyph("\uE8A7", Width - 25, middle, 12, s.Hover == id ? Ink : Muted);
    }

    // "first": the one that the panel is for; the others are quieter
    void Button(int id, string text, bool first)
    {
        RectangleF r = areas[id];
        Paint.Fill(g, r, 8, first ? s.Hover == id ? Color.FromArgb(0x8C, 0xEE, 0xD0) : Colours[1] : s.Hover == id ? Color.FromArgb(0x58, 0x58, 0x5F) : Off);
        if (s.Focus == id) Paint.Outline(g, RectangleF.Inflate(r, 3, 3), 11, Ink);
        Text(text, r.Left + r.Width / 2, r.Top + r.Height / 2, 13, first ? OnMint : Ink, true, StringAlignment.Center);
    }

    // ---- Deep cleanup ----

    void DrawCleanup()
    {
        var c = s.Cleanup;
        int stage = c.Stage;
        Mark(Back, 8);
        Glyph("\uE72B", areas[Back].Left + 16, areas[Back].Top + 16, 13, Ink);
        Text("Deep cleanup", 46, areas[Back].Top + 16, 14, Ink, true);

        long all = c.All;
        bool done = stage == Cleanup.Done;
        float line = Title + 18;
        float wide = Text(CleanRules.Size(done || stage == Cleanup.Cleaning ? c.Freed : all), Edge, line, 21, Ink, true);
        string say = done ? "cleaned" : stage == Cleanup.Cleaning ? "cleaned so far" : stage == Cleanup.Looking ? "found so far" : stage == Cleanup.Found ? "can be cleaned" : c.Failed ? "It stopped. Scan again." : "";
        Text(say, Edge + wide + 7, line + 3, 12.5f, Muted);
        var bar = new RectangleF(Edge, line + 24, Width - 2 * Edge, 8);
        Paint.Fill(g, bar, 4, Off);
        if (!done && all > 0) Shares(c, bar, all);

        for (int i = 0; i < Cleanup.Kinds; i++)
        {
            var r = new RectangleF(6, Title + Sum + i * KindRow, Width - 12, KindRow);
            float middle = r.Top + KindRow / 2f;
            long size = c.Of(i);
            bool can = areas.ContainsKey(Kind + i), ticked = c.Picked(i) && (size > 0 || stage != Cleanup.Found);
            if (can) Mark(Kind + i, 8);
            bool gone = done && c.Picked(i) && size > 0;
            var box = new RectangleF(Edge + 1, middle - 8, 16, 16);
            if (ticked)
            {
                Paint.Fill(g, box, 4, stage == Cleanup.Found ? KindColours[i] : Color.FromArgb(120, KindColours[i]));
                Glyph("\uE73E", box.Left + 8, box.Top + 8, 10, Card);
            }
            else Paint.Outline(g, box, 4, can ? Muted : Faint);
            Color name = stage == Cleanup.Found && size == 0 ? Muted : Ink;
            float value = Text(stage == Cleanup.Looking && size == 0 ? "\u2026" : gone ? c.Stopped ? "partly" : "cleaned" : CleanRules.Size(size), Width - Edge - 2, middle, 12.5f, gone ? Muted : name, !gone, StringAlignment.Far);
            float room = Width - 2 * Edge - 28 - value - 12;
            Text(KindNames[i], Edge + 28, middle - 8.5f, 13, name, true, StringAlignment.Near, room);
            Text(About(c, i), Edge + 28, middle + 8.5f, 11.5f, Muted, false, StringAlignment.Near, room);
        }

        Across(clean);
        float width = Width - 2 * Edge - 92 - 14;
        if (stage == Cleanup.Looking) Text("Looking only. Nothing is deleted yet.", Edge, clean + Finish / 2f, 12, Muted, false, StringAlignment.Near, width);
        else if (stage == Cleanup.Cleaning) Text("You can close this panel meanwhile.", Edge, clean + Finish / 2f, 12, Muted, false, StringAlignment.Near, width);
        else if (done) Text(c.Stopped ? "Stopped. The rest stays." : c.Left == 0 ? "All of it is gone." : c.Left == 1 ? "1 file was in use and stays." : c.Left.ToString("N0") + " files were in use and stay.", Edge, clean + Finish / 2f, 12, Muted, false, StringAlignment.Near, width);
        else if (c.OpenNames.Count > 0)
        {
            Text(CleanRules.Size(c.OpenSize) + " more in open apps:", Edge, clean + Finish / 2f - 8.5f, 12, Ink, false, StringAlignment.Near, width);
            Text(CleanRules.Names(c.OpenNames, 2), Edge, clean + Finish / 2f + 8.5f, 12, Muted, false, StringAlignment.Near, width);
        }
        else if (stage == Cleanup.Found) Text(CleanRules.Size(c.Chosen) + " chosen", Edge, clean + Finish / 2f, 12, Muted, false, StringAlignment.Near, width);
        bool ready = stage == Cleanup.Found && c.Chosen > 0;
        Button(Go, c.Working ? "Stop" : done ? "Done" : stage == Cleanup.Found ? "Clean" : "Scan", ready);

        Foot(Storage, "Windows Update files, in Settings");
    }

    static string About(Cleanup c, int kind)
    {
        bool known = c.Stage == Cleanup.Found || c.Stage == Cleanup.Cleaning || c.Stage == Cleanup.Done;
        switch (kind)
        {
            case Cleanup.Apps: return known && c.Names[kind].Count > 0 ? CleanRules.Names(c.Names[kind], 2) : "Apps build them again";
            case Cleanup.Browsers: return known && c.Names[kind].Count > 0 ? CleanRules.Names(c.Names[kind], 2) + ". You stay signed in" : "You stay signed in";
            case Cleanup.Temporary: return "Not used for a day or longer";
            case Cleanup.Windows: return "Graphics, thumbnails, error reports";
            default: return known && c.BinCount > 0 ? (c.BinCount == 1 ? "1 item" : c.BinCount.ToString("N0") + " items") + ". Cannot be brought back" : "What you have deleted";
        }
    }

    // how much of it each kind is; what is not chosen is faint
    void Shares(Cleanup c, RectangleF bar, long all)
    {
        var state = g.Save();
        using (var round = Paint.Round(bar, bar.Height / 2)) g.SetClip(round);
        float x = bar.Left;
        for (int i = 0; i < Cleanup.Kinds; i++)
        {
            float wide = (float)((double)c.Of(i) / all * bar.Width);
            if (wide <= 0) continue;
            using (var brush = new SolidBrush(c.Picked(i) ? KindColours[i] : Color.FromArgb(80, KindColours[i]))) g.FillRectangle(brush, x, bar.Top, Math.Max(0.5f, wide - 1.5f), bar.Height);
            x += wide;
        }
        g.Restore(state);
    }

    // the busiest part of the graphics card, in words
    static string Part(string engine)
    {
        switch (engine.ToLowerInvariant())
        {
            case "3d": return "drawing";
            case "videodecode": case "videodecoding": return "playing video";
            case "videoencode": case "videoencoding": return "recording video";
            case "copy": return "copying";
            case "compute": case "compute_0": case "compute_1": return "computing";
            default: return "";
        }
    }

    void Switch(RectangleF r, bool on, bool lit)
    {
        Paint.Fill(g, r, r.Height / 2, on ? On : Off);
        if (lit) Paint.Fill(g, r, r.Height / 2, Lit);
        float x = on ? r.Right - r.Height / 2 : r.Left + r.Height / 2;
        using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, x - 6.5f, r.Top + r.Height / 2 - 6.5f, 13, 13);
    }

    void Apps(float top)
    {
        var loads = s.Loads;
        if (loads == null || loads.Top == null || loads.Top.Count == 0)
        {
            string say = loads != null && loads.Failed ? "Windows gives no numbers right now." : loads == null || loads.Top == null ? "Measuring\u2026"
                : loads.Kind == AppLoads.Graphics ? "No app uses the graphics now." : "No app uses it now.";
            Text(say, Width / 2f, top + List / 2f - 4, 12.5f, Muted, false, StringAlignment.Center);
            return;
        }
        float y = top;
        foreach (var app in loads.Top)
        {
            float middle = y + Line / 2f;
            Picture(app, new RectangleF(Edge + 1, middle - 9, 18, 18));
            string value = AppLoads.Say(loads.Kind, app.Value);
            float wide = Text(value, Width - Edge - 2, middle, 12.5f, Ink, true, StringAlignment.Far);
            Text(app.Title, Edge + 28, middle, 12.5f, Ink, false, StringAlignment.Near, Width - 2 * Edge - 28 - wide - 14);
            y += Line;
        }
        if (loads.Others > 0) Text(loads.Others == 1 ? "1 more app uses less" : loads.Others + " more use less", Edge + 28, top + AppLoads.Shown * Line + 9, 11.5f, Muted);
    }

    void Picture(AppLoad app, RectangleF at)
    {
        if (app.Icon != null) { g.DrawImage(app.Icon, at); return; }
        Paint.Fill(g, at, 4, Off);
        if (app.Glyph != null) Glyph(app.Glyph, at.Left + at.Width / 2, at.Top + at.Height / 2, 11, Ink);
        else Text(app.Title.Substring(0, 1).ToUpper(), at.Left + at.Width / 2, at.Top + at.Height / 2, 11, Ink, true, StringAlignment.Center);
    }

    // the last 60 seconds; where there was no reading there is a gap
    void Chart(int index, RectangleF r)
    {
        using (var pen = new Pen(Rule, 1)) g.DrawLine(pen, r.Left, r.Bottom, r.Right, r.Bottom);
        var points = new List<PointF>(68);
        long before = 0;
        foreach (var sample in s.Metrics.History)
        {
            double value = sample.Readings[index];
            if (value < 0 || sample.Time - before > 6500) Trace(points, Colours[index], r);
            if (value >= 0) points.Add(new PointF(r.Right - (s.Metrics.Current.Time - sample.Time) * r.Width / 60000f, r.Bottom - (float)Math.Min(100, value) * r.Height / 100));
            before = sample.Time;
        }
        if (points.Count > 0)
        {
            PointF end = points[points.Count - 1];
            Trace(points, Colours[index], r);
            using (var brush = new SolidBrush(Colours[index])) g.FillEllipse(brush, end.X - 2.2f, end.Y - 2.2f, 4.4f, 4.4f);
        }
        else if (s.Metrics.Current.Readings[index] < 0) Text("No reading", r.Right, r.Top + r.Height / 2, 11.5f, Muted, false, StringAlignment.Far);
    }

    void Trace(List<PointF> points, Color colour, RectangleF r)
    {
        if (points.Count > 1)
        {
            using (var pen = new Pen(colour, 1.5f) { LineJoin = LineJoin.Round }) g.DrawLines(pen, points.ToArray());
            points.Add(new PointF(points[points.Count - 1].X, r.Bottom));
            points.Add(new PointF(points[0].X, r.Bottom));
            using (var brush = new SolidBrush(Color.FromArgb(0x22, colour))) g.FillPolygon(brush, points.ToArray());
        }
        points.Clear();
    }
}
