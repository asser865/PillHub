// Do the pills on the taskbar look like one system? Draws each of them at every scaling of Windows and on bars of every
// height, and measures the drawn points: the lines that the letters stand on, the ring and how thick its line is, the sign in
// it, and whether anything moves while the values change. Built once for each program: NET, PULSE or PHONE.
//   RowsTest.exe [folder for the pictures]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;

static class RowsTest
{
    static int bad, done;
    static readonly HashSet<string> told = new HashSet<string>();
    static void True(bool ok, string what) { done++; if (ok) return; bad++; if (told.Count < 40 && told.Add(what)) Console.WriteLine("FAIL  " + what); }

    static BarRows rows;
    static bool lightText = true;
    static BarStyle style = new BarStyle();
    static readonly BarTone tone = new BarTone();
    static Color Ink { get { return style.Ink(!lightText); } }

#if NET
    const string Name = "Net speed and Prayer times";
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object o, Type t, string name, object value)
    {
        var f = t.GetField(name, All);
        if (f == null) throw new Exception("no field " + name);
        f.SetValue(o, value);
    }
    static Bitmap Shoot(DockPill p, int size)
    {
        var bar = new Native.RECT { Top = 0, Bottom = barHeight, Right = 1920 };
        Set(p, typeof(DockPill), "onTaskbar", true); Set(p, typeof(DockPill), "bar", bar); Set(p, typeof(DockPill), "slot", 0); Set(p, typeof(DockPill), "style", new BarStyle { Back = style.Back, Contrast = style.Contrast, Outline = style.Outline, Size = size, Letters = style.Letters, Colour = Ink });
        typeof(DockPill).GetMethod("Render", All).Invoke(p, null);
        return new Bitmap((Bitmap)typeof(Layer).GetField("bitmap", All).GetValue(p));
    }
    static readonly NetPill net = new NetPill();
    static readonly PrayerPill prayer = new PrayerPill();
    static Bitmap Net(double up, double down, string total, long today, long sent, string label, int size)
    {
        Set(net, typeof(NetPill), "up", "\u2191 " + Store.Speed(up * 1e6 / 8)); Set(net, typeof(NetPill), "down", "\u2193 " + Store.Speed(down * 1e6 / 8));
        Set(net, typeof(NetPill), "total", total); Set(net, typeof(NetPill), "today", today); Set(net, typeof(NetPill), "todayUp", sent); Set(net, typeof(NetPill), "label", label);
        return Shoot(net, size);
    }
    static Bitmap Prayer(string name, string time, string left, int coming, float passed, bool soon, int size)
    {
        Set(prayer, typeof(PrayerPill), "name", name); Set(prayer, typeof(PrayerPill), "time", time); Set(prayer, typeof(PrayerPill), "left", left);
        Set(prayer, typeof(PrayerPill), "coming", coming); Set(prayer, typeof(PrayerPill), "done", passed); Set(prayer, typeof(PrayerPill), "soon", soon);
        return Shoot(prayer, size);
    }
    static void Scale(float scale) { Paint.Rescale(scale); }

    static void Measure()
    {
        // the same lines for every size of letters
        for (int size = 0; size < 4; size++)
        {
            using (var b = Net(2.41, 38.6, "4.20 GB", 4200, 0, "Wi-Fi today", size)) // a whole ring
            {
                int start = rows.Pad + rows.Px(13), end = start + rows.Px(16); // only digits
                Stands(b, start, end, "Net speed, size " + size);
                Ring(b, b.Width - rows.Pad - rows.Ring, "Net speed");
                Free(b, "Net speed, size " + size);
            }
            using (var b = Prayer("Asr", "2:47 PM", "1h 12m", 3, 0.6f, false, size))
            {
                Stands(b, rows.Near + rows.Ring + rows.Close, b.Width - 1, "Prayer times, size " + size);
                Ring(b, rows.Near, "Prayer times");
                Sign(b, rows.Near, "the sun");
                Free(b, "Prayer times, size " + size);
            }
        }
        using (var b = Prayer("Isha", "7:47 PM", "1h", 5, 0, false, 1)) Sign(b, rows.Near, "the moon");
        using (var b = Net(0, 0, "0 B", 0, 0, "Offline", 1)) Sign(b, b.Width - rows.Pad - rows.Ring, "the sign for no internet");
        int wide = 0;
        Bitmap units = null;
        foreach (double speed in new[] { 0, 0.04, 1.11, 9.99, 10, 38.6, 99.9, 100, 444, 999, 999.6, 1000, 2500, 9999, 10000, 40000 })
            using (var b = Net(speed, speed / 3, "4.20 GB", 4200, 700, "Wi-Fi today", 1))
            {
                if (wide == 0) { wide = b.Width; units = Cut(b, b.Width - rows.Pad - rows.Ring - 1, rows.Pad + rows.Ring); }
                True(b.Width == wide, At("Net speed keeps its width: " + wide + ", but " + b.Width + " at " + speed + " Mb/s"));
                using (var ring = Cut(b, b.Width - rows.Pad - rows.Ring - 1, rows.Pad + rows.Ring)) True(Same(ring, units), At("its ring stays while the speed changes to " + speed));
                Free(b, "Net speed at " + speed);
            }
        units.Dispose();
        foreach (var total in new[] { "0 B", "999 B", "88.8 KB", "999 MB", "0.98 GB", "44.4 GB", "888 GB", "8.88 TB" })
            using (var b = Net(1, 1, total, 10, 2, "Today", 1)) Inside(b, b.Width - rows.Pad - rows.Ring, "the amount " + total);
    }
    // Net speed is drawn once a second for ever, so a drawing has to be cheap: one thousandth of a second of it is 0.1% of a core.
    static void Cost()
    {
        double bar = OneDrawing(true), dock = OneDrawing(false);
        Console.WriteLine("      one drawing of Net speed: {0:0.00} ms on the taskbar, {1:0.00} ms on the dock", bar, dock);
        // and it asks Windows for the counters of the network as often
        var meter = new Meter();
        var active = new List<string>();
        var reads = new List<double>();
        double whole = 0;
        for (int i = 0; i < 100; i++)
        {
            active.Clear();
            var t = System.Diagnostics.Stopwatch.StartNew();
            meter.Read(delegate { }, active);
            whole += t.Elapsed.TotalMilliseconds;
            reads.Add(t.Elapsed.TotalMilliseconds);
        }
        reads.Sort();
        Console.WriteLine("      one reading of the network: {0:0.00} ms, with the search for adapters {1:0.00} ms on average, longest {2:0.0} ms, {3} in use", reads[50], whole / 100, reads[99], active.Count);
        // while there is no dock, each of its two pills looks for one every five seconds
        var find = (Func<IntPtr>)Delegate.CreateDelegate(typeof(Func<IntPtr>), net, typeof(DockPill).GetMethod("FindIsland", All));
        var looks = new List<double>();
        for (int i = 0; i < 30; i++)
        {
            var t = System.Diagnostics.Stopwatch.StartNew();
            find();
            looks.Add(t.Elapsed.TotalMilliseconds);
        }
        looks.Sort();
        Console.WriteLine("      one look for the dock: {0:0.00} ms", looks[15]);
        True(looks[15] < 2, "looking for the dock takes " + looks[15].ToString("0.0") + " ms");
        True(bar < 3, "a drawing of Net speed on the taskbar takes " + bar.ToString("0.00") + " ms");
    }
    static double OneDrawing(bool taskbar)
    {
        Net(1, 1, "4.20 GB", 4200, 700, "Wi-Fi today", 1).Dispose();
        Set(net, typeof(DockPill), "onTaskbar", taskbar);
        var render = (Action)Delegate.CreateDelegate(typeof(Action), net, typeof(DockPill).GetMethod("Render", All));
        var times = new List<double>();
        for (int i = 0; i < 400; i++)
        {
            Set(net, typeof(NetPill), "up", "\u2191 " + Store.Speed(i * 7e3)); Set(net, typeof(NetPill), "down", "\u2193 " + Store.Speed(i * 9e4));
            var t = System.Diagnostics.Stopwatch.StartNew();
            render();
            times.Add(t.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        return times[200]; // the middle one, because other tests run at the same time
    }
    static Bitmap[] Samples()
    {
        return new[] { Net(2.41, 38.6, "4.20 GB", 4200, 700, "Wi-Fi today", 1), Prayer("Asr", "2:47 PM", "1h 12m", 3, 0.6f, false, 1), Net(0, 0, "0 B", 0, 0, "Offline", 1), Net(1250, 940, "128 GB", 4200, 3000, "Today", 1), Prayer("Maghrib", "18:04", "9m", 4, 0.93f, true, 1), Prayer("Fajr", "5:17 AM", "2h 10m", 0, 0.8f, false, 1) };
    }
#elif PULSE
    const string Name = "PulsePill";
    static Bitmap Pulse(int[] parts, params double[] values)
    {
        var s = new Sample();
        for (int i = 0; i < 3; i++) s.Readings[i] = values[i];
        var b = new Bitmap(Design.WideOnBar(parts.Length, rows, style), rows.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var design = new Design(g);
            style.Plate(g, b.Width / rows.Scale, b.Height / rows.Scale, 6, tone);
            design.PillOnBar(s, parts, rows, style.LightBar(!lightText), false, style);
        }
        return b;
    }
    static void Scale(float scale) { Paint.Scale = scale; }
    static readonly int[] all = { 0, 1, 2 };
    static void Measure()
    {
        int between = 2 * rows.Px(5) + 1, column, step; // from one column to the next: room, a line, room
        using (var b = Pulse(all, 12, 54, 28))
        {
            Stands(b, 0, b.Width, "PulsePill");
            Free(b, "PulsePill");
            step = (b.Width - 2 * rows.Near + between) / 3;
            column = step - between;
            True(b.Width == 2 * rows.Near + 3 * column + 2 * between, At("three equal columns"));
        }
        for (int part = 0; part < 3; part++)
        {
            int left = rows.Near + part * step, line = left - rows.Px(5) - 1;
            Bitmap name = null;
            foreach (double value in new double[] { 11, 0, 5, 9, 10, 47, 88, 99, 100 })
                using (var b = Pulse(all, part == 0 ? value : 50, part == 1 ? value : 50, part == 2 ? value : 50))
                {
                    string what = "reading " + part + " at " + value;
                    using (var upper = b.Clone(new Rectangle(left, 0, column, rows.First + 1), b.PixelFormat))
                        if (name == null) name = new Bitmap(upper); else True(Same(name, new Bitmap(upper)), At("the name stays: " + what));
                    True(Math.Abs(Room(b, left, column, 0, rows.First)) <= 2 * rows.Scale, At("the name stands in the middle of its column: " + what));
                    True(Math.Abs(Room(b, left, column, rows.Second - rows.Px(6), rows.Second)) <= 3 * rows.Scale + 1, /* a "1" leaves room before it */ At("the value stands in the middle of its column: " + what));
                    if (part > 0) using (var before = Cut(b, line - 2, 5)) True(Empty(before, 0) && Empty(before, 1) && Empty(before, 3) && Empty(before, 4), At("nothing touches the line: " + what));
                    Free(b, "PulsePill at " + value);
                }
            name.Dispose();
        }
        using (var one = Pulse(new[] { 1 }, 12, 54, 28)) True(one.Width == 2 * rows.Near + column, At("one reading alone is one column"));
        using (var none = Pulse(all, -1, 54, -1)) Free(none, "PulsePill without a reading");
    }
    // the free points left of what is drawn, less those right of it
    static int Room(Bitmap b, int left, int width, int top, int bottom)
    {
        int first = width, end = -1;
        for (int x = 0; x < width; x++) for (int y = top; y < bottom; y++) if (b.GetPixel(left + x, y).A > 60) { first = Math.Min(first, x); end = x; }
        return first - (width - 1 - end);
    }
    static Bitmap[] Samples() { return new[] { Pulse(all, 12, 54, 8), Pulse(all, 100, 100, 100), Pulse(new[] { 0, 1 }, 5, 71, 0) }; }
#else
    const string Name = "PhoneSend";
    static Bitmap Phone(PhoneSend.PillMood mood, string second, float progress)
    {
        using (var painter = new PhoneSend.PillPainter(rows.Scale, rows.Height, false, false, style))
        {
            var b = new Bitmap(painter.Width, rows.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                painter.Draw(g, new PhoneSend.PillPainter.Frame { Mood = mood, OldMood = mood, First = "Phone", Second = second, OldFirst = "", OldSecond = "", Change = 1, Progress = progress, Ink = Ink, Plate = style.Opacity(tone) });
            }
            return b;
        }
    }
    static void Scale(float scale) { }
    static void Measure()
    {
        int words = rows.Pad + rows.Ring + rows.Gap, wide = 0;
        foreach (var one in new[] { new { Mood = PhoneSend.PillMood.Ready, Word = "Ready" }, new { Mood = PhoneSend.PillMood.Connecting, Word = "Wait..." }, new { Mood = PhoneSend.PillMood.Offline, Word = "Offline" }, new { Mood = PhoneSend.PillMood.Sending, Word = "Sending" }, new { Mood = PhoneSend.PillMood.Sending, Word = "99%" }, new { Mood = PhoneSend.PillMood.NotSent, Word = "Failed" }, new { Mood = PhoneSend.PillMood.News, Word = "99 new" } })
            using (var b = Phone(one.Mood, one.Word, one.Word == "99%" ? 0.99f : -1))
            {
                if (wide == 0) wide = b.Width;
                True(b.Width == wide, At("PhoneSend keeps its width for " + one.Word));
                if (one.Word.IndexOfAny("yg".ToCharArray()) < 0) Stands(b, words, b.Width, "PhoneSend, " + one.Word);
                Free(b, "PhoneSend, " + one.Word);
                if (one.Mood == PhoneSend.PillMood.Ready) { Ring(b, rows.Pad, "PhoneSend"); Sign(b, rows.Pad, "the plane"); }
            }
    }
    static Bitmap[] Samples() { return new[] { Phone(PhoneSend.PillMood.Ready, "Ready", -1), Phone(PhoneSend.PillMood.Offline, "Offline", -1), Phone(PhoneSend.PillMood.Sending, "60%", 0.6f), Phone(PhoneSend.PillMood.Sent, "Sent", -1), Phone(PhoneSend.PillMood.NotSent, "Failed", -1), Phone(PhoneSend.PillMood.News, "2 new", -1) }; }
#endif

    // ---- measuring ----

    static int barHeight;
    static string At(string what) { return what + " (" + rows.Scale * 100 + "%, bar " + barHeight + ")"; }

    static Bitmap Cut(Bitmap b, int x, int width) { return b.Clone(new Rectangle(x, 0, Math.Min(width, b.Width - x), b.Height), b.PixelFormat); }
    static bool Same(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return false;
        for (int y = 0; y < a.Height; y++) for (int x = 0; x < a.Width; x++) if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
        return true;
    }
    static bool Empty(Bitmap b, int column) { for (int y = 0; y < b.Height; y++) if (b.GetPixel(column, y).A > 60) return false; return true; }

    // the lowest line of points between two heights that has letters in it
    static int Lowest(Bitmap b, int from, int to, int top, int bottom)
    {
        for (int y = Math.Min(bottom, b.Height) - 1; y >= top; y--) for (int x = Math.Max(0, from); x < Math.Min(to, b.Width); x++) if (b.GetPixel(x, y).A >= 128) return y;
        return -1;
    }

    static void Stands(Bitmap b, int from, int to, string what)
    {
        int first = Lowest(b, from, to, 0, rows.First + rows.Px(1.6f)) + 1, second = Lowest(b, from, to, rows.First + rows.Px(1.6f), b.Height) + 1; // on a low bar the second begins soon
        True(first == rows.First, At(what + ": the first line stands on " + rows.First + ", not on " + first));
        True(second == rows.Second, At(what + ": the second line stands on " + rows.Second + ", not on " + second));
    }

    // the ring's line where it crosses the middle, at the left: where it begins, and how thick it is
    static void Ring(Bitmap b, int left, string what)
    {
        int y = b.Height / 2;
        double sum = 0, most = 0;
        for (int x = left - 2; x < left + 4 * rows.Scale + 2; x++)
        {
            int a = b.GetPixel(x, y).A;
            if (a <= 1) continue;
            sum += a;
            most = Math.Max(most, a);
        }
        // the ring that is measured is at least as thick as one point, so its strongest point is as strong as its colour
        double thick = sum / most;
        True(Math.Abs(thick - rows.Line) <= 0.34, At(what + ": the ring's line is " + thick.ToString("0.00") + " thick, not " + rows.Line));
        True(b.GetPixel(left - 1, y).A <= 6 && b.GetPixel(left, y).A > 20, At(what + ": the ring begins at " + left));
        int top = 0, bottom = b.Height - 1, middle = left + rows.Ring / 2;
        while (b.GetPixel(middle, top).A < 20) top++;
        while (b.GetPixel(middle, bottom).A < 20) bottom--;
        True(top == b.Height - 1 - bottom, At(what + ": as much room above the ring as below: " + top + " and " + (b.Height - 1 - bottom)));
        True(bottom - top + 1 == rows.Ring, At(what + ": the ring is " + rows.Ring + " high, not " + (bottom - top + 1)));
    }

    // The sign stands where it looks centred: half way between the middle of the circle around it and its centre of weight. A
    // moon by the circle alone hangs to the lower right.
    static void Sign(Bitmap b, int left, string what)
    {
        double middleX = left + rows.Ring / 2.0, middleY = b.Height / 2.0, room = rows.Ring / 2.0 - rows.Line - 1.5;
        var points = new List<PointF>();
        for (int y = 0; y < b.Height; y++)
            for (int x = left; x < left + rows.Ring; x++)
            {
                double dx = x + 0.5 - middleX, dy = y + 0.5 - middleY;
                if (dx * dx + dy * dy < room * room && b.GetPixel(x, y).A > 45) points.Add(new PointF((float)dx, (float)dy));
            }
        if (points.Count < 8) { True(false, At(what + " is missing")); return; }
        double x1 = 0, y1 = 0, all1 = 0;
        foreach (var row in System.Linq.Enumerable.GroupBy(points, p => p.Y)) // filled from its first point to its last
        {
            double from = 99, to = -99;
            foreach (var p in row) { from = Math.Min(from, p.X - 0.5); to = Math.Max(to, p.X + 0.5); }
            x1 += (from + to) / 2 * (to - from); y1 += row.Key * (to - from); all1 += to - from;
        }
        var round = BarRows.Middle(points.ToArray());
        var at = new PointF((float)(round.X + x1 / all1) / 2, (float)(round.Y + y1 / all1) / 2);
        double allowed = 0.6 + 0.15 * rows.Scale; // only whole points can be seen here
        True(Math.Abs(at.X) <= allowed && Math.Abs(at.Y) <= allowed, At(what + " is off the middle by " + at.X.ToString("0.00") + ", " + at.Y.ToString("0.00")));
    }

    // an amount in the ring keeps away from the ring's line
    static void Inside(Bitmap b, int left, string what)
    {
        double middleX = left + rows.Ring / 2.0, middleY = b.Height / 2.0, outer = rows.Ring / 2.0 - rows.Line - 0.8, inner = outer - 0.7;
        bool free = true;
        for (int y = 0; y < b.Height; y++)
            for (int x = left; x < left + rows.Ring; x++)
            {
                double d = Math.Sqrt(Math.Pow(x + 0.5 - middleX, 2) + Math.Pow(y + 0.5 - middleY, 2));
                if (d < outer && d > inner && b.GetPixel(x, y).A > 110) free = false;
            }
        True(free, At(what + " does not touch the ring"));
    }

    // nothing is cut off by the edge
    static void Free(Bitmap b, string what)
    {
        bool free = true;
        for (int y = 0; y < b.Height; y++) if (b.GetPixel(0, y).A > 60 || b.GetPixel(b.Width - 1, y).A > 60) free = false;
        for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, 0).A > 60 || b.GetPixel(x, b.Height - 1).A > 60) free = false;
        True(free, At(what + ": nothing reaches the edge"));
    }

    // Check the actual glyphs, including descenders, only inside the text columns.
    static void Separated(Bitmap b, int left, int end, string label)
    {
        int gaps = 0;
        for (int y = rows.First; y < rows.Second; y++)
        {
            int x = left;
            while (x < end && b.GetPixel(x, y).A < 60) x++;
            if (x == end) gaps++;
        }
        True(gaps > 0, At(label + " lines touch at size " + style.Size + " weight " + style.Weight));
        Free(b, label + " size " + style.Size + " weight " + style.Weight);
    }

    static void Appearance()
    {
        for (int size = 0; size <= 3; size++)
            for (int weight = 0; weight <= 3; weight++)
            {
                style = new BarStyle { Size = size, Letters = weight };
#if NET
                using (var a = Net(999, 1000, "128 GB", 4200, 700, "Today", size))
                using (var b = Net(0, 10, "0 B", 0, 0, "Offline", size))
                {
                    True(a.Width == b.Width, At("units never change the width"));
                    Separated(a, rows.Pad, a.Width - rows.Pad - rows.Ring, "speed");
                }
                foreach (var name in new[] { "Maghrib", "Jumu'ah" })
                    using (var b = Prayer(name, "18:04", "1h 12m", 4, .4f, false, size))
                        Separated(b, rows.Near + rows.Ring + rows.Close, b.Width, name);
#elif PULSE
                int width = 0;
                foreach (int value in new[] { -1, 0, 9, 10, 100 })
                    using (var b = Pulse(all, value, 9, 100))
                    {
                        if (width == 0) width = b.Width;
                        True(width == b.Width, At("columns stay fixed while readings change"));
                        Separated(b, rows.Near, (b.Width - 2 * rows.Near - 2 * (2 * rows.Px(5) + 1)) / 3 + rows.Near, "processor");
                    }
#else
                int width = 0;
                foreach (string word in new[] { "Ready", "to send", "Sending", "Ctrl+V", "99 new" })
                    using (var b = Phone(PhoneSend.PillMood.Ready, word, -1))
                    {
                        if (width == 0) width = b.Width;
                        True(width == b.Width, At("the phone keeps its width"));
                        Separated(b, rows.Pad + rows.Ring + rows.Gap, b.Width, word);
                    }
#endif
            }
        foreach (string back in new[] { "clear", "auto", "dark", "light" })
        {
            style = new BarStyle { Back = back };
            foreach (var b in Samples()) using (b)
            {
                var edge = b.GetPixel(2, b.Height / 2);
                True(Math.Abs(edge.A - style.Opacity(tone) * 2.55) <= 2, At(back + " plate at the edge"));
                if (back == "dark" || back == "light") True((edge.R > 128) == (back == "light"), At(back + " plate colour"));
            }
        }
        ForTheLetters();
        style = new BarStyle();
    }

    // Contrast and outline are for letters and numbers: they change nothing else, and nothing changes its size.
    static void ForTheLetters()
    {
        style = new BarStyle(); var plain = Samples();
        style = new BarStyle { Contrast = 100 }; var strong = Samples();
        style = new BarStyle { Outline = 100 }; var lined = Samples();
        int thick = Math.Max(1, (int)rows.Scale);
        for (int i = 0; i < plain.Length; i++)
            using (var a = plain[i]) using (var s = strong[i]) using (var o = lined[i])
            {
                bool sizes = a.Size == s.Size && a.Size == o.Size;
                True(sizes, At("contrast and outline keep the size of the pill"));
                if (!sizes) continue;
                int stronger = 0, edged = 0, far = 0, grey = 0, beside = 0;
                for (int y = 0; y < a.Height; y++)
                    for (int x = 0; x < a.Width; x++)
                    {
                        Color was = a.GetPixel(x, y), more = s.GetPixel(x, y), line = o.GetPixel(x, y);
                        if (more != was) { stronger++; if (was.A <= 1 && more.A > 4) beside++; }
                        if (line == was) continue;
                        edged++;
                        if (!Near(a, x, y, thick)) far++;
                        if (was.A <= 1 && line.A > 40 && Math.Max(line.R, Math.Max(line.G, line.B)) > 80) grey++;
                    }
                True(stronger > 20, At("contrast makes the letters stronger"));
                True(beside == 0, At("contrast puts nothing beside the letters"));
                True(edged > 40, At("an outline round the letters"));
                True(far == 0, At("the outline stays " + thick + " from what is written: " + far + " points further"));
                True(grey == 0, At("the edge round light letters is black"));
            }
        var white = Color.FromArgb(255, 255, 255, 255);
        True(BarText.Stronger(BarInk.Text(false), 100) == white && BarText.Stronger(BarRows.Soft(BarInk.Text(false)), 100) == white, "full contrast: light words are white and solid");
        True(BarText.Stronger(BarInk.Text(true), 100) == Color.FromArgb(255, 0, 0, 0), "full contrast: dark words are black");
        True(BarText.Stronger(BarInk.Text(false), 0) == BarInk.Text(false), "no contrast changes nothing");
        var blue = BarText.Stronger(BarInk.Blue(false), 100);
        True(blue != BarInk.Blue(false) && blue.B > blue.R + 40, "a blue name stays blue");
        True(BarText.Stronger(Color.FromArgb(100, 245, 246, 250), 50).A < 255, "a word that fades still fades");
    }
    static bool Near(Bitmap b, int x, int y, int within)
    {
        for (int dy = -within; dy <= within; dy++)
            for (int dx = Math.Abs(dy) - within; dx <= within - Math.Abs(dy); dx++)
                if (x + dx >= 0 && x + dx < b.Width && y + dy >= 0 && y + dy < b.Height && b.GetPixel(x + dx, y + dy).A > 1) return true;
        return false;
    }

    // One sheet to look at, enlarged twice: the letters as they are, with contrast, with outline and with both, on a dark bar
    // and on a pale wallpaper, at the scaling of the PC this is made for.
    static void Letters(string file)
    {
        lightText = true; barHeight = 50; Scale(1.25f); rows = BarRows.Of(BarMap.HeightOn(50, 1.25f), 1.25f);
        var looks = new[] { new BarStyle(), new BarStyle { Contrast = 100 }, new BarStyle { Outline = 100 }, new BarStyle { Contrast = 100, Outline = 100 } };
        var backs = new[] { Color.FromArgb(30, 31, 36), Color.FromArgb(156, 162, 171) };
        const int pills = 2, gap = 14;
        Bitmap sheet = null;
        Graphics g = null;
        for (int look = 0; look < looks.Length; look++)
        {
            style = looks[look];
            var samples = Samples();
            int width = gap;
            for (int i = 0; i < pills; i++) width += samples[i].Width + gap;
            if (sheet == null) { sheet = new Bitmap(width * backs.Length, rows.Height * looks.Length + gap * (looks.Length + 1)); g = Graphics.FromImage(sheet); }
            for (int back = 0; back < backs.Length; back++)
            {
                using (var brush = new SolidBrush(backs[back])) g.FillRectangle(brush, width * back, look == 0 ? 0 : look * (rows.Height + gap) + gap / 2, width, rows.Height + gap * 2);
                for (int i = 0, x = width * back + gap; i < pills; i++) { g.DrawImageUnscaled(samples[i], x, gap + look * (rows.Height + gap)); x += samples[i].Width + gap; }
            }
            foreach (var sample in samples) sample.Dispose();
        }
        g.Dispose();
        using (var large = new Bitmap(sheet.Width * 2, sheet.Height * 2))
        using (var draw = Graphics.FromImage(large))
        {
            draw.InterpolationMode = InterpolationMode.NearestNeighbor;
            draw.PixelOffsetMode = PixelOffsetMode.Half;
            draw.DrawImage(sheet, new Rectangle(0, 0, large.Width, large.Height));
            large.Save(file, ImageFormat.Png);
        }
        sheet.Dispose();
    }

    static int Main(string[] args)
    {
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.5f })
            foreach (int bar in new[] { 30, 40, 48 }) // small buttons, usual, Windows 11
            {
                barHeight = (int)Math.Round(bar * scale);
                Scale(scale);
                rows = BarRows.Of(BarMap.HeightOn(barHeight, scale), scale);
                True(rows.Second + (int)Math.Ceiling(rows.Font(BarRows.Letters, 1).Size * 0.22f) <= rows.Height && rows.First - rows.Font(BarRows.Letters, 1).Size * 0.75f >= 0, At("both lines fit"));
                Measure();
                Appearance();
            }
#if NET
        barHeight = 50; Scale(1.25f); rows = BarRows.Of(BarMap.HeightOn(50, 1.25f), 1.25f); // the PC this is made for
        Cost();
#endif
        if (args.Length > 0)
            foreach (int percent in new[] { 100, 125, 150 })
                foreach (bool light in new[] { true, false })
                {
                    lightText = light;
                    barHeight = 40 * percent / 100;
                    Scale(percent / 100f);
                    rows = BarRows.Of(BarMap.HeightOn(barHeight, percent / 100f), percent / 100f);
                    foreach (string prefix in new[] { "rows", "strong", "lined", "both" })
                    {
                        style = new BarStyle { Contrast = prefix == "strong" || prefix == "both" ? 100 : 0, Outline = prefix == "lined" || prefix == "both" ? 100 : 0 };
                        int n = 0;
                        foreach (var b in Samples()) using (b) b.Save(System.IO.Path.Combine(args[0], prefix + "-" + Name.Split(' ')[0] + "-" + percent + (light ? "" : "-dark-text") + "-" + n++ + ".png"), ImageFormat.Png);
                    }
                }
        if (args.Length > 0) Letters(System.IO.Path.Combine(args[0], "letters-" + Name.Split(' ')[0] + ".png"));
#if !NET && !PULSE
        // the window that connects the phone, drawn off the screen
        if (args.Length > 0)
            using (var form = new PhoneSend.SetupForm(new PhoneSend.AppEnvironment(), null) { StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new Point(-4000, 0), ShowInTaskbar = false })
            {
                form.Show();
                using (var picture = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(picture, new Rectangle(0, 0, picture.Width, picture.Height));
                    picture.Save(System.IO.Path.Combine(args[0], "phonesend-setup.png"), ImageFormat.Png);
                }
            }
#endif
        Console.WriteLine(bad == 0 ? "Rows, " + Name + ": " + done + " checks passed" : "Rows, " + Name + ": " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
