// NetSpeedPill: a small Wi-Fi / Ethernet speed and usage readout that sits on the Windows taskbar or the rustyfiles dock.
// Build with build.cmd (uses the C# compiler that ships with Windows).
//
// The pill itself is plain Win32 and GDI+ to stay small. The panels run in a second, short-lived
// copy of this program (Panels.cs), so the memory they need is given back soon after they are closed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// the files next to the program
static class Store
{
    public static readonly CultureInfo En = CultureInfo.InvariantCulture;
    public static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
    public static string UsageFile { get { return Path.Combine(Folder, "usage.csv"); } }
    public static string PositionFile { get { return Path.Combine(Folder, "position.txt"); } }
    static string LimitFile { get { return Path.Combine(Folder, "limit.txt"); } }

    // key "yyyy-MM-dd|Wi-Fi" -> { downloaded bytes, uploaded bytes }
    public static SortedDictionary<string, long[]> Empty() { return new SortedDictionary<string, long[]>(StringComparer.Ordinal); }

    public static bool Load(SortedDictionary<string, long[]> usage)
    {
        try
        {
            if (!File.Exists(UsageFile)) return true;
            // shared generously, so reading never stops the pill from saving
            using (var stream = new FileStream(UsageFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var f = line.Split(',');
                    long r, s;
                    DateTime date; // a damaged line must not reach the panel, which reads the dates back
                    if (f.Length == 4 && DateTime.TryParseExact(f[0], "yyyy-MM-dd", En, DateTimeStyles.None, out date) && long.TryParse(f[2], out r) && long.TryParse(f[3], out s))
                        usage[f[0] + "|" + f[1]] = new[] { r, s };
                }
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static void Save(SortedDictionary<string, long[]> usage)
    {
        var lines = new List<string> { "date,adapter,downloaded_bytes,uploaded_bytes" };
        foreach (var pair in usage)
            lines.Add(pair.Key.Replace('|', ',') + "," + pair.Value[0] + "," + pair.Value[1]);
        try
        {
            SafeFile.Write(UsageFile, lines);
        }
        catch (IOException) { } // file open elsewhere; the next save catches up
        catch (UnauthorizedAccessException) { }
    }

    public static int ReadLimit()
    {
        try
        {
            int gb;
            return File.Exists(LimitFile) && int.TryParse(File.ReadAllText(LimitFile).Trim(), out gb) ? gb : 0;
        }
        catch (IOException) { return 0; }
    }

    public static void WriteLimit(int gb)
    {
        try { SafeFile.Write(LimitFile, new[] { gb.ToString(En) }); }
        catch (IOException e) { Log(e); }
        catch (UnauthorizedAccessException e) { Log(e); }
    }

    public static void Log(Exception e)
    {
        try
        {
            string file = Path.Combine(Folder, "error.txt");
            if (!File.Exists(file) || new FileInfo(file).Length < 100000) File.AppendAllText(file, DateTime.Now.ToString("s") + " " + e + Environment.NewLine);
        }
        catch (IOException) { }
    }

    // amounts of data, in bytes
    public static string Size(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (bytes >= 1000 && i < units.Length - 1) { bytes /= 1024; i++; }
        return bytes.ToString(i == 0 || bytes >= 100 ? "0" : i >= 3 ? "0.00" : "0.0", En) + " " + units[i];
    }

    // speeds, in megabits per second as internet providers quote them
    public static string Speed(double bytesPerSecond)
    {
        double mb = bytesPerSecond * 8 / 1e6;
        return mb.ToString(mb < 9.995 ? "0.00" : mb < 99.95 ? "0.0" : "0", En) + " Mb/s";
    }
}

static class Startup
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string Name = "NetSpeedPill";

    public static bool On
    {
        get
        {
            using (var run = Registry.CurrentUser.OpenSubKey(Run))
            {
                var command = run == null ? null : run.GetValue(Name) as string;
                if (command == null || command.IndexOf(DockPill.Exe, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            // Task Manager's "Startup" tab keeps its own off switch: an odd first byte means disabled
            using (var approved = Registry.CurrentUser.OpenSubKey(Approved))
            {
                var state = approved == null ? null : approved.GetValue(Name) as byte[];
                return state == null || state.Length == 0 || (state[0] & 1) == 0;
            }
        }
        set
        {
            using (var run = Registry.CurrentUser.CreateSubKey(Run))
            {
                if (value) run.SetValue(Name, "\"" + DockPill.Exe + "\"");
                else run.DeleteValue(Name, false);
            }
            using (var approved = Registry.CurrentUser.OpenSubKey(Approved, true))
                if (approved != null) approved.DeleteValue(Name, false);
        }
    }
}

// reads the byte counters of the real Wi-Fi and Ethernet adapters straight from Windows
class Meter
{
    // layout of MIB_IF_ROW2
    const int RowSize = 1352, AtIndex = 8, AtDescription = 542, AtType = 1128, AtFlags = 1152, AtStatus = 1156, AtIn = 1208, AtOut = 1280;

    class Adapter
    {
        public int Index;
        public string Kind;
        public long Received, Sent;
        public bool Seen;
    }

    readonly IntPtr row = Marshal.AllocHGlobal(RowSize);
    readonly byte[] blank = new byte[RowSize];
    List<Adapter> adapters = new List<Adapter>();
    int age;

    void List()
    {
        IntPtr table;
        if (Native.GetIfTable2(out table) != 0) return;
        var found = new List<Adapter>();
        int count = Marshal.ReadInt32(table);
        for (int i = 0; i < count; i++)
        {
            IntPtr r = new IntPtr(table.ToInt64() + 8 + (long)i * RowSize);
            int flags = Marshal.ReadByte(r, AtFlags);
            if ((flags & 1) == 0 || (flags & 2) != 0) continue; // hardware only, and not the filter layers on top of it
            int type = Marshal.ReadInt32(r, AtType);
            string kind = type == 71 ? "Wi-Fi" : type == 6 ? "Ethernet" : null;
            if (kind == null || Marshal.ReadInt32(r, AtStatus) != 1) continue;
            string description = Marshal.PtrToStringUni(new IntPtr(r.ToInt64() + AtDescription)).ToLowerInvariant();
            if (description.Contains("bluetooth") || description.Contains("virtual")) continue;
            int index = Marshal.ReadInt32(r, AtIndex);
            var adapter = adapters.Find(delegate(Adapter a) { return a.Index == index; });
            found.Add(adapter ?? new Adapter { Index = index, Kind = kind });
        }
        Native.FreeMibTable(table);
        adapters = found;
    }

    // adds what each adapter moved since the last call
    public void Read(Action<string, long, long> moved, List<string> active)
    {
        if (age-- <= 0) { List(); age = 9; } // plugging in a cable is noticed within ten seconds
        foreach (var a in adapters)
        {
            Marshal.Copy(blank, 0, row, RowSize);
            Marshal.WriteInt32(row, AtIndex, a.Index);
            if (Native.GetIfEntry2(row) != 0 || Marshal.ReadInt32(row, AtStatus) != 1) { a.Seen = false; age = 0; continue; }
            long received = Marshal.ReadInt64(row, AtIn), sent = Marshal.ReadInt64(row, AtOut);
            if (!active.Contains(a.Kind)) active.Add(a.Kind);
            if (a.Seen && received >= a.Received && sent >= a.Sent) moved(a.Kind, received - a.Received, sent - a.Sent);
            a.Received = received;
            a.Sent = sent;
            a.Seen = true;
        }
    }
}

// the Wi-Fi / Ethernet readout on the right end of the bar
class NetPill : DockPill
{
    const double Busy = 40000; // bytes per second from which the apps are watched, so the card has its answer ready

    readonly SortedDictionary<string, long[]> usage = Store.Empty();
    readonly Meter meter = new Meter();
    string up = "", down = "", label = "", total = "", day = "";
    long today, todayUp, unsaved; // todayUp: the part of today's total that was sent
    double lastSample, lastSave, panelSaved;

    AppMeter apps;                            // made on first use: a quiet pill needs none of it
    volatile AppList appList;                 // the latest reading, made on a thread of its own
    double appsAsked = -100, appsRead = -100; // when
    int asking;

    LimitWatch limits;
    long stirred;   // moved in the last second
    Toast card;     // of a data limit that was passed
    double carded;  // when it has gone again

    public NetPill() : base(false, "position.txt")
    {
        for (int attempt = 0; !Store.Load(usage); attempt++)
        {
            // never go on without the history: saving would overwrite it
            if (attempt == 20) throw new IOException("usage.csv could not be read");
            Thread.Sleep(250);
        }
        var meters = new UseMeter[3]; // one thread at a time, and made when a limit of that kind is set
        limits = new LimitWatch(delegate(Period period) { return (meters[(int)period] ?? (meters[(int)period] = new UseMeter(period))).Read(); },
            delegate(Action work) { ThreadPool.QueueUserWorkItem(delegate { work(); }); });
    }

    protected override string Title { get { return "NetSpeedPill"; } }
    protected override string HubPage { get { return "netspeed/speed"; } }

    // ---- drawing ----

    float speeds, arrowWidth, numberWidth; // the columns
    float ring;                            // and the circle holding today's total, at their right

    protected override int UsualWeight { get { return 3; } }
    protected override Color UsualLight { get { return Color.FromArgb(0xE9, 0xE9, 0xEB); } }

    // On the taskbar: upload over download, each with a column for its arrow, its number and its unit, and today's total in a
    // ring. The columns are as wide as the widest that can ever stand in them, so nothing moves while the values change.
    protected override int MeasureOnBar(BarRows rows, Font big, Font small)
    {
        arrowWidth = rows.Px(12);
        numberWidth = Math.Max(BarRows.Wide("00.0", big), BarRows.Wide("000", big));
        speeds = arrowWidth + numberWidth + rows.Px(3) + Math.Max(BarRows.Wide("Mb/s", small), BarRows.Wide("Gb/s", small));
        return (int)speeds + rows.Gap + rows.Ring;
    }

    protected override void DrawOnBar(Graphics g, BarRows rows, Font big, Font small, Color ink, int x, int width)
    {
        int right = x + (int)(arrowWidth + numberWidth);
        for (int i = 0; i < 2; i++)
        {
            string speed = i == 0 ? up : down, number = Part(speed, 1), unit = Part(speed, 2);
            double value;
            if (double.TryParse(number, NumberStyles.Float, Store.En, out value) && value >= 1000) // never a fourth digit
            {
                number = (value / 1000).ToString(value < 9995 ? "0.00" : "0.0", Store.En);
                unit = "Gb/s";
            }
            int stands = i == 0 ? rows.First : rows.Second;
            // the two ways are told apart by strength, here and in the ring: bright for what comes down, faint for what goes up
            DrawArrow(g, rows, x + rows.Line / 2 + 2.8f * rows.Scale, stands - big.Size * 0.35f, i == 0, i == 0 ? Faint(ink) : ink);
            rows.Write(g, number, big, number == "0.00" ? BarRows.Soft(ink) : ink, right - BarRows.Wide(number, big), stands, style);
            rows.Write(g, unit, small, i == 1 ? style.Second(ink) : BarRows.Soft(ink), right + rows.Px(3), stands, style);
        }

        float left = x + width - rows.Ring;
        if (label == "Offline")
        {
            rows.Arc(g, left, Color.FromArgb(BarRows.Quiet, ink), 0, 1);
            rows.Sign(g, "\uF384", ink, left, 1);
            return;
        }
        float share = today > 0 ? (float)todayUp / today : 0; // of what was sent
        if (share > 0) share = Math.Max(0.07f, Math.Min(0.93f, share));
        if (today == 0) rows.Arc(g, left, Color.FromArgb(BarRows.Quiet, ink), 0, 1);
        else if (share == 0) rows.Arc(g, left, ink, 0, 1);
        else
        {
            const float gap = 0.045f; // between the two parts
            rows.Arc(g, left, ink, gap / 2, 1 - share - gap);
            rows.Arc(g, left, Faint(ink), 1 - share + gap / 2, share - gap);
        }
        rows.Figure(g, Short(Part(total, 0)), Part(total, 1), ink, left, style);
    }

    static Color Faint(Color ink) { return Color.FromArgb(140, ink); }

    static void DrawArrow(Graphics g, BarRows rows, float x, float middle, bool upward, Color colour)
    {
        float reach = 3.6f * rows.Scale * (upward ? -1 : 1), wide = 2.8f * rows.Scale;
        var before = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var pen = rows.Pen(colour))
        {
            g.DrawLine(pen, x, middle - reach, x, middle + reach);
            g.DrawLines(pen, new[] { new PointF(x - wide, middle + reach * 0.2f), new PointF(x, middle + reach), new PointF(x + wide, middle + reach * 0.2f) });
        }
        g.PixelOffsetMode = before;
    }

    // ---- on the dock ----

    // There is the same space before the speeds, between them and the ring, and after the ring.
    protected override int LeadIn(int side, int height) { return Paint.Px(11); }
    protected override int TailOut(int side, int height) { return LeadIn(side, height); }

    protected override float Measure(Graphics g, Font big, Font small)
    {
        arrowWidth = Paint.Px(10);
        numberWidth = (float)Math.Ceiling(Math.Max(Paint.Width(g, "00.0", big), Math.Max(Paint.Width(g, Number(up), big), Paint.Width(g, Number(down), big))));
        speeds = arrowWidth + numberWidth + Paint.Px(2) + (float)Math.Ceiling(Paint.Width(g, "Mb/s", small));
        ring = Paint.Px(34);
        return speeds + Paint.Px(11) + ring;
    }

    // "\u2191 0.25 Mb/s" -> "0.25"
    static string Number(string speed) { return Part(speed, 1); }

    static string Part(string words, int index)
    {
        var parts = words.Split(' ');
        return index < parts.Length ? parts[index] : "";
    }

    // Upload over download, the figures in a column of their own so they do not shift as they change, and at their
    // right today's total in a ring.
    protected override void Draw(Graphics g, Font big, Font small, Color ink, float x, float width)
    {
        float line = Paint.LineHeight(g, big);
        float top = (Height - 2 * line) / 2, drop = Paint.Ascent(big) - Paint.Ascent(small);
        var muted = Color.FromArgb(165, ink);
        // Only the bar's own ink, as its icons are: the two ways are told apart by strength, bright for what comes
        // down and faded for what goes up, on the arrows and on the ring alike.
        var faded = Color.FromArgb(115, ink);
        float right = x + arrowWidth + numberWidth;
        for (int i = 0; i < 2; i++)
        {
            float y = top + i * line, middle = y + line / 2;
            string number = Number(i == 0 ? up : down);
            DrawArrow(g, x + Paint.Px(3), middle, i == 0, i == 0 ? faded : ink);
            Paint.Text(g, number, big, number == "0.00" ? Color.FromArgb(185, ink) : ink, right - Paint.Width(g, number, big), y);
            Paint.Text(g, "Mb/s", small, muted, right + Paint.Px(2), y + drop);
        }
        DrawRing(g, big, ink, muted, faded, x + width - ring);
    }

    // Three figures say enough in the ring: 1.03, 12.5, 125. So it reads at full size however much gets used.
    static string Short(string figure)
    {
        double value;
        if (!double.TryParse(figure, NumberStyles.Float, Store.En, out value)) return figure;
        if (value >= 999.5) return "999"; // "1000 MB" would touch the ring; it is GB a moment later
        if (figure.Length <= 4) return figure;
        return value.ToString(value < 99.95 ? "0.0" : "0", Store.En);
    }

    static void DrawArrow(Graphics g, float x, float middle, bool upward, Color colour)
    {
        float reach = 3.4f * Paint.Scale, wide = 2.7f * Paint.Scale;
        float tip = upward ? middle - reach : middle + reach, tail = upward ? middle + reach : middle - reach;
        float wing = upward ? tip + 2.9f * Paint.Scale : tip - 2.9f * Paint.Scale;
        using (var pen = new Pen(colour, 1.4f * Paint.Scale))
        {
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawLine(pen, x, tail, x, tip);
            g.DrawLines(pen, new[] { new PointF(x - wide, wing), new PointF(x, tip), new PointF(x + wide, wing) });
        }
    }

    // The circle is split between what came down (bright) and what went up (faded) today. Offline it is faded all
    // round and shows a sign for that in place of the total.
    void DrawRing(Graphics g, Font big, Color ink, Color muted, Color faded, float x)
    {
        float weight = 2 * Paint.Scale, size = Math.Min(ring, Height - Paint.Px(2));
        var circle = new RectangleF(x + weight / 2, (Height - size) / 2 + weight / 2, size - weight, size - weight);
        bool offline = label == "Offline";
        using (var track = new Pen(offline ? faded : Color.FromArgb(40, ink), weight)) g.DrawEllipse(track, circle);
        float middle = circle.Left + circle.Width / 2;
        if (offline)
        {
            Paint.Sign(g, "\uF384", 12, ink, middle, circle.Top + circle.Height / 2);
            return;
        }

        if (today > 0)
        {
            float share = (float)todayUp / today;
            if (share > 0) share = Math.Max(0.06f, Math.Min(0.94f, share));
            float gap = share > 0 && share < 1 ? 18 : 0, coming = 360 * (1 - share) - gap;
            using (var pen = new Pen(ink, weight) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, circle, -90 + gap / 2, coming);
            if (share > 0)
                using (var pen = new Pen(faded, weight) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, circle, -90 + gap * 1.5f + coming, 360 * share - gap);
        }

        // a little smaller than the speeds beside it, for some air inside the circle, and more so if it would not fit
        string figure = Short(Part(total, 0)), unit = Part(total, 1);
        float points = Math.Min(big.Size / Paint.Scale * 0.86f, 11.2f), room = circle.Width - weight - Paint.Px(5);
        var bold = Paint.Font("Segoe UI", points, FontStyle.Bold);
        float wide = Paint.Width(g, figure, bold);
        if (wide > room)
        {
            bold = Paint.Font("Segoe UI", (float)Math.Floor(points * room / wide * 4) / 4, FontStyle.Bold);
            wide = Paint.Width(g, figure, bold);
        }
        var tiny = Paint.Font("Segoe UI Semibold", points * 0.7f);
        // What is seen of the two lines is centred in the circle, at whole pixels, which keep small text sharp.
        Rectangle above = Paint.Seen(figure, bold), under = Paint.Seen(unit, tiny);
        int space = Paint.Px(2.6f);
        float top = (float)Math.Round((Height - above.Height - space - under.Height) / 2f);
        Paint.Text(g, figure, bold, ink, Centred(middle, above), top - above.Top);
        Paint.Text(g, unit, tiny, Color.FromArgb(205, ink), Centred(middle, under), top + above.Height + space - under.Top);
    }

    // an odd pixel over goes to the left of the text: a 7 at the front comes nearest to the circle
    static float Centred(float middle, Rectangle ink) { return (float)Math.Floor(middle - ink.Width / 2f + 0.5f) - ink.Left; }

    protected override string[] Lines() { return new[] { Part(up, 0) + " " + Part(up, 1), Part(down, 0) + " " + Part(down, 1), total }; }

    protected override void Moved() { Program.PlacePrayers(); } // on a bar at the side of the screen the other pill stands on this one

    // ---- counting ----

    void Sample()
    {
        double now = Now;
        double seconds = now - lastSample;
        lastSample = now;
        string date = DateTime.Now.ToString("yyyy-MM-dd", Store.En);
        if (date != day)
        {
            day = date;
            today = todayUp = 0;
            foreach (var pair in usage)
                if (pair.Key.StartsWith(day, StringComparison.Ordinal)) { today += pair.Value[0] + pair.Value[1]; todayUp += pair.Value[1]; }
        }

        long received = 0, sent = 0;
        var active = new List<string>(2);
        meter.Read(delegate(string kind, long r, long s)
        {
            received += r;
            sent += s;
            if (r + s == 0) return;
            long[] v;
            string key = day + "|" + kind;
            if (!usage.TryGetValue(key, out v)) usage[key] = v = new long[2];
            v[0] += r;
            v[1] += s;
            today += r + s;
            todayUp += s;
            unsaved += r + s;
        }, active);
        stirred = received + sent;

        string newUp = "\u2191 " + Store.Speed(seconds > 0 ? sent / seconds : 0);
        string newDown = "\u2193 " + Store.Speed(seconds > 0 ? received / seconds : 0);
        string newLabel = active.Count == 0 ? "Offline" : active.Count == 1 ? active[0] + " today" : "Today";
        string newTotal = Store.Size(today);
        bool changed = newUp != up || newDown != down || newLabel != label || newTotal != total;
        up = newUp;
        down = newDown;
        label = newLabel;
        total = newTotal;
        if (changed) Changed();

        if (now - lastSave > 30) Save();
        // While much is moving they are looked at now and then, so that the card has speeds as soon as it is asked for.
        if (TipShown) AskApps(1.9);
        else if (seconds > 0 && (received + sent) / seconds > Busy) AskApps(4.9);
    }

    // ---- which apps ----

    void AskApps(double rest)
    {
        if (Now - appsAsked < rest || Interlocked.Exchange(ref asking, 1) != 0) return;
        appsAsked = Now;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                if (apps == null) apps = new AppMeter();
                appList = apps.Read();
                Interlocked.Exchange(ref appsRead, Now);
            }
            finally { Interlocked.Exchange(ref asking, 0); }
        });
    }

    protected override void PointedAt() { AskApps(1.9); }

    protected override Tip MakeTip()
    {
        // an old answer is no answer: the next one is on its way
        return new AppsTip(delegate { return Now - Interlocked.CompareExchange(ref appsRead, 0, 0) < 6 ? appList : null; });
    }

    void Save()
    {
        lastSave = Now;
        if (unsaved == 0) return;
        unsaved = 0;
        Store.Save(usage);
    }

    protected override string Summary()
    {
        var text = new StringBuilder();
        foreach (var period in new[] { new[] { "Today", day }, new[] { "This month", day.Substring(0, 7) } })
        {
            foreach (var kind in new[] { "Wi-Fi", "Ethernet" })
            {
                long r = 0, s = 0;
                foreach (var pair in usage)
                    if (pair.Key.StartsWith(period[1], StringComparison.Ordinal) && pair.Key.EndsWith("|" + kind, StringComparison.Ordinal)) { r += pair.Value[0]; s += pair.Value[1]; }
                if (r + s == 0 && kind == "Ethernet") continue; // most PCs use only one of the two
                text.AppendLine(period[0] + (kind == "Wi-Fi" ? "" : ", cable") + "\t" + Store.Size(r) + "\t" + Store.Size(s));
            }
        }
        text.Append("Click for all apps, double-click for the month");
        return text.ToString().TrimEnd();
    }

    protected override void Tick()
    {
        Sample();
        // an open usage panel reads the file, so keep it fresh for it
        if (PanelRunning && Now - panelSaved >= 3) { panelSaved = Now; Save(); }
        limits.Tick(Now, DateTime.Today, stirred, usage);
        ShowLimit();
    }

    // A card that could not be seen waits: behind a full-screen app, or while a panel is open.
    void ShowLimit()
    {
        if (Now < carded || !limits.Waiting || PanelRunning) return;
        News(); // behind another at a shared place, it comes forward
        if (OutOfSight) return;
        var notice = limits.Next();
        carded = Now + 21; // a card goes by itself after 20 seconds, and then comes the next
        Native.PlaySound("SystemNotification", IntPtr.Zero, 0x00010000 | 0x1 | 0x2);
        Native.RECT pill;
        Native.GetWindowRect(Handle, out pill);
        if (card != null) card.Destroy();
        card = new Toast(notice.Title, notice.Body, pill, delegate { Save(); OpenPanel(Panels.Usage); });
    }

    protected override void Closing()
    {
        if (card != null) card.Destroy();
        Save();
    }

    // ---- clicks and menu ----

    protected override int UsualPanel { get { return Panels.Apps; } }

    // Long enough for nearly every double click, so the apps do not flash up before the usage, and short enough not
    // to be felt: the panel is ready by then.
    protected override int ClickWait { get { return 250; } }

    protected override void Clicked() { OpenPanel(Panels.Apps); }

    protected override void DoubleClicked(int closed)
    {
        if (closed == Panels.Usage) return; // that is what the double click was for
        Save();
        OpenPanel(Panels.Usage);
    }

    protected override void MenuItems(BarMenu popup)
    {
        popup.Add("\uE774", "Apps using the internet", "or click the pill", null, delegate { OpenPanel(Panels.Apps); });
        popup.Add("\uE9D2", "Usage details", "or double-click the pill", null, delegate { Save(); OpenPanel(Panels.Usage); });
        bool prayers = Program.PrayersShown;
        if (!Program.InHub) popup.Add("\uE823", "Prayer times pill", prayers ? "shown on the taskbar" : "hidden", prayers, delegate { Program.PrayersShown = !prayers; });
        popup.Add("\uE8A5", "Open usage file", null, null, delegate { Save(); Process.Start("notepad.exe", "\"" + Store.UsageFile + "\""); });
    }
}

// A window of its own that is never shown. It hears what Windows tells all programs, is asked to close by
// installers and by taskkill, and brings the pills back after Explorer restarts.
class Host : Layer
{
    public Host()
    {
        Create("NetSpeedPill host", 0);
        Native.SetTimer(Handle, (IntPtr)1, 1000, IntPtr.Zero);
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        switch (m)
        {
            case 0x113: Program.Revive(); return true;
            case 0x10: Program.Exit(); return true;
            case 0x8002: Program.ReadAgain(); return true;
            case 0x11: Program.Tell(m, w, l); result = (IntPtr)1; return true; // signing out
            case 0x16: case 0x1A: case 0x1E: case 0x7E: case 0x2E0: case 0x31A: case 0x320:
                Program.Tell(m, w, l);
                return false;
            default: return false;
        }
    }
}

static class Program
{
    static NetPill net;
    static PrayerPill prayers;
    static Host host;

    public static void Tell(uint m, IntPtr w, IntPtr l)
    {
        if (net != null) net.Tell(m, w, l);
        if (prayers != null) prayers.Tell(m, w, l);
    }

    public static void Revive()
    {
        bool netLost = net != null && net.Lost, prayersLost = prayers != null && prayers.Lost;
        if (!netLost && !prayersLost) return;
        // wait for a bar to come back
        if (Taskbar.Find() == IntPtr.Zero && Process.GetProcessesByName("rustyfiles").Length == 0) return;
        if (netLost) net.Revive();
        if (prayersLost) prayers.Revive();
    }

    // Pill Hub starts the program with this set. It looks after starting with Windows itself then.
    public static readonly bool InHub = HubLink.InHub;

    static string HiddenFile { get { return Path.Combine(Store.Folder, "no-prayers.txt"); } }

    // only Pill Hub makes this file: the prayer pill can be used alone
    static bool SpeedShown { get { return !InHub || !File.Exists(Path.Combine(Store.Folder, "no-speed.txt")); } }

    public static bool PrayersShown
    {
        get { return !File.Exists(HiddenFile); }
        set
        {
            try
            {
                if (value) File.Delete(HiddenFile);
                else File.WriteAllText(HiddenFile, "the prayer pill is switched off");
            }
            catch (IOException) { }
            if (value) ShowPrayers();
            else if (prayers != null) { prayers.Close(); prayers = null; }
            if (net == null && prayers == null) Exit(); // nothing is left to show
        }
    }

    // a fault in the prayer pill must not take the speed readout with it
    static void ShowPrayers()
    {
        if (prayers != null) return;
        try
        {
            prayers = new PrayerPill();
            prayers.Start();
        }
        catch (Exception e) { Store.Log(e); prayers = null; }
    }

    // a setting was changed in the hub
    public static void ReadAgain()
    {
        if (net != null) net.ReadAgain();
        if (prayers == null) return;
        prayers.ReadAgain();
        Native.PostMessage(prayers.Handle, 0x8002, IntPtr.Zero, IntPtr.Zero); // the times, as when its panel changes them
    }

    public static void PlacePrayers() { if (prayers != null) prayers.StandBeside(); }

    public static void Exit()
    {
        if (prayers != null) prayers.Close();
        prayers = null;
        if (net != null) net.Close();
        net = null;
        if (host != null) host.Destroy();
        host = null;
        Native.PostQuitMessage(0);
    }

    // asks a running copy to close the polite way, so it saves and hands the taskbar back; for install and uninstall
    static void Quit()
    {
        IntPtr running = Native.FindWindow(Layer.ClassName, "NetSpeedPill host");
        if (running != IntPtr.Zero) Native.PostMessage(running, 0x10, IntPtr.Zero, IntPtr.Zero);
        for (int i = 0; i < 50 && Native.FindWindow(Layer.ClassName, "NetSpeedPill host") != IntPtr.Zero; i++) Thread.Sleep(100);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--quit") { Quit(); return; }
        if (args.Length == 1 && args[0] == "--startup") // for install.cmd
        {
            try { Startup.On = true; }
            catch (Exception e) { Store.Log(e); Environment.ExitCode = 1; }
            return;
        }
        BarMenu.Failed = AppInfo.Failed = Store.Log;
        long anchor;
        bool panel = args.Length >= 2 && long.TryParse(args[1], out anchor);
        // the pills follow the taskbar at whatever scaling the screen has now; the panels only need it at their start
        bool aware = false;
        try { aware = !panel && Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } // per monitor, second version
        catch (EntryPointNotFoundException) { } // Windows older than 1703
        if (!aware) Native.SetProcessDPIAware();
        if (panel && long.TryParse(args[1], out anchor))
        {
            int usual;
            if (args[0] == "--panels" && args.Length == 3 && int.TryParse(args[2], out usual)) Panels.Run(new IntPtr(anchor), usual);
            return;
        }
        bool first;
        using (new Mutex(true, HubLink.OnePerDesktop("Local\\NetSpeedPill"), out first))
        {
            if (!first) return;
            try
            {
                host = new Host();
                IntPtr hears = host.Handle;
                HubLink.Listen(delegate { Native.PostMessage(hears, 0x8002, IntPtr.Zero, IntPtr.Zero); });
                if (SpeedShown)
                {
                    net = new NetPill();
                    net.Start();
                }
                if (PrayersShown) ShowPrayers();
                if (net == null && prayers == null) return;
                Native.MSG message;
                while (Native.GetMessage(out message, IntPtr.Zero, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref message);
                    Native.DispatchMessage(ref message);
                }
            }
            catch (Exception e) { Store.Log(e); }
        }
    }
}
