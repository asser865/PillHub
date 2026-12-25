// The prayer times pill, and the notice it raises at prayer time.
using System;
using System.Drawing;

class PrayerPill : DockPill
{
    const int SettingsChanged = 0x8002; // posted by the prayer panel
    static readonly int[] Reminders = { 0, 5, 10, 15, 30 };

    PrayerSettings settings = PrayerSettings.Load();
    NextPrayer next;
    DateTime due;                 // when the next time arrives, in UTC
    DateTime noticed, reminded;   // the times already announced
    long minute;
    string name = "", time = "", left = "";
    bool soon;
    int coming;                   // which time is next, for its sun or moon
    float done;                   // how much of the time between the last one and the next has passed
    Toast toast;

    public PrayerPill() : base(true, "prayer-position.txt")
    {
        CopyStyleFrom("position.txt"); // a new pill looks like the one already there
    }

    protected override string Title { get { return "NetSpeedPill prayers"; } }
    protected override string HubPage { get { return "netspeed/prayer"; } }

    // ---- the clock ----

    protected override void Tick()
    {
        var now = DateTime.UtcNow;
        // a prayer time has just arrived (not one that passed while the PC slept)
        if (next != null && now >= due.AddSeconds(-0.5) && now - due < TimeSpan.FromMinutes(2) && noticed != next.Time)
        {
            noticed = next.Time;
            if (settings.Notify && next.Index != 1) Announce("Time for " + name, time + " \u00B7 " + City());
        }

        // the times are whole minutes, so nothing changes in between
        long current = now.Ticks / TimeSpan.TicksPerMinute;
        if (next == null || current != minute || now >= due)
        {
            minute = current;
            Update();
        }

        if (Width > 0 && settings.RemindMinutes > 0 && next.Index != 1 && reminded != next.Time && due > now
            && due - now <= TimeSpan.FromMinutes(settings.RemindMinutes))
        {
            reminded = next.Time;
            Announce(name + " in " + left, time + " \u00B7 " + City());
        }
    }

    void Update()
    {
        next = PrayerTimes.Next(settings, PrayerTimes.LocalNow(settings));
        due = DateTime.UtcNow + next.Left;
        var n = Name(next.Index, next.Time);
        var t = PrayerTimes.Clock(next.Time, settings.Use24Hour);
        var l = PrayerTimes.Remaining(TimeSpan.FromMinutes(Math.Max(1, Math.Ceiling(next.Left.TotalMinutes - 0.02))));
        bool s = next.Left <= TimeSpan.FromMinutes(15);
        coming = next.Index;
        done = Passed();
        if (n == name && t == time && l == left && s == soon) return;
        name = n;
        time = t;
        left = l;
        soon = s;
        Changed();
    }

    float Passed()
    {
        var now = PrayerTimes.LocalNow(settings);
        for (int back = 0; back <= 2; back++)
        {
            var since = PrayerTimes.For(settings, now.Date.AddDays(-back)).Times[next.Current];
            if (since > now) continue;
            double passed = (now - since).TotalSeconds, all = passed + Math.Max(0, next.Left.TotalSeconds);
            return all <= 0 ? 0 : (float)(passed / all);
        }
        return 0;
    }

    void Refresh()
    {
        settings = PrayerSettings.Load();
        next = null;
        name = "";
        Tick();
    }

    static string Name(int index, DateTime day)
    {
        return index == 2 && day.DayOfWeek == DayOfWeek.Friday ? "Jumu'ah" : PrayerTimes.Names[index];
    }

    string City() { return PrayerTimes.Resolve(settings).Name; }

    // ---- drawing ----

    float ring, gap, nameWidth, headWidth, underWidth;

    // on the dock the ring sits in the island's round end
    protected override int LeadIn(int side, int height)
    {
        return TaskbarLook ? side : Math.Max(0, (height - Paint.Px(28)) / 2);
    }

    protected override float Measure(Graphics g, Font big, Font small)
    {
        ring = TaskbarLook ? BarRing : Paint.Px(28);
        gap = TaskbarLook ? BarGap : Paint.Px(8);
        nameWidth = Paint.Width(g, name + "  ", big);
        headWidth = nameWidth + Paint.Width(g, time, big);
        underWidth = Paint.Width(g, "in " + left, small);
        return ring + gap + (float)Math.Ceiling(Math.Max(headWidth, underWidth));
    }

    // A ring that fills as the next time comes closer, round a sun or a moon; then what comes, when, and how soon.
    protected override void Draw(Graphics g, Font big, Font small, Color ink, float x, float width)
    {
        bool dark = ink.GetBrightness() > 0.5f; // light text means a dark bar
        var accent = soon ? (dark ? Color.FromArgb(0xFF, 0xD4, 0x3B) : Color.FromArgb(0x9A, 0x58, 0x00))
                          : (dark ? Color.FromArgb(0x6F, 0xCB, 0xFF) : Color.FromArgb(0x0A, 0x5C, 0xB8));
        float size = Math.Min(ring, Height - Paint.Px(6));
        float edge = TaskbarLook ? Paint.Scale : 1; // half the line
        var circle = new RectangleF(x + edge, (Height - size) / 2 + edge, size - 2 * edge, size - 2 * edge);
        using (var track = new Pen(Color.FromArgb(45, ink), 2 * Paint.Scale)) g.DrawEllipse(track, circle);
        if (done > 0.005f)
            using (var arc = new Pen(accent, 2 * Paint.Scale)) g.DrawArc(arc, circle, -90, 360 * done);
        // sunrise, Dhuhr and Asr belong to the day
        string glyph = coming >= 1 && coming <= 3 ? "\uE706" : "\uE708";
        var icons = Paint.Font("Segoe MDL2 Assets", 12);
        Paint.Text(g, glyph, icons, ink, x + (size - Paint.Px(12)) / 2, (Height - Paint.Px(12)) / 2f);

        float line = Paint.LineHeight(g, big), labelLine = Paint.LineHeight(g, small);
        float start = x + ring + gap, top = (Height - line - labelLine) / 2, under = top + line;
        if (TaskbarLook)
        {
            top = Above(BarLine(g, big, 0), big);
            under = Above(BarLine(g, big, 1), small);
        }
        Paint.Text(g, name, big, ink, start, top);
        Paint.Text(g, time, big, Color.FromArgb(185, ink), start + nameWidth, top);
        Paint.Text(g, "in " + left, small, soon ? accent : Color.FromArgb(170, ink), start, under);
    }

    protected override string[] Lines() { return new[] { name, time, left }; }

    protected override string Summary()
    {
        var today = PrayerTimes.LocalNow(settings).Date;
        var day = PrayerTimes.For(settings, today);
        var text = City() + " \u00B7 " + PrayerTimes.Hijri(today, settings.HijriOffset);
        for (int i = 0; i < 6; i++)
            text += "\n" + Name(i, today) + "  " + PrayerTimes.Clock(day.Times[i], settings.Use24Hour)
                + (next != null && i == next.Index && next.Time.Date == today ? "   \u2190 next" : "");
        return text + "\nClick for details and settings";
    }

    // ---- notices ----

    void Announce(string title, string body)
    {
        if (Quiet) return;
        Native.PlaySound("SystemNotification", IntPtr.Zero, 0x00010000 | 0x1 | 0x2); // alias, async, no beep if unset
        if (!Native.IsWindowVisible(Handle) || PanelRunning) return; // a full-screen app gets the sound only
        if (toast != null) toast.Destroy();
        Native.RECT pill;
        Native.GetWindowRect(Handle, out pill);
        toast = new Toast(title, body, pill, delegate { OpenPanel(Panels.Prayers); });
    }

    // ---- clicks and menu ----

    protected override int UsualPanel { get { return Panels.Prayers; } }

    protected override void Clicked()
    {
        if (toast != null) toast.Destroy();
        OpenPanel(Panels.Prayers);
    }

    protected override void MenuItems(Menu popup)
    {
        settings = PrayerSettings.Load();
        popup.Add("\uE787", "Today's times", "or click the pill", null, delegate { OpenPanel(Panels.Prayers); });
        if (settings.Notify || settings.RemindMinutes > 0)
            popup.Add("\uE7ED", "Quiet for today", Quiet ? "no notices until midnight" : "leaves out today's notices", Quiet,
                delegate { quietDay = Quiet ? DateTime.MinValue : DateTime.Today; });
        if (Program.InHub) return; // the rest is in the hub's window
        popup.Add("\uEA8F", "Notify at prayer time", settings.Notify ? "a notice and a soft sound" : "off", settings.Notify,
            delegate { Change(delegate(PrayerSettings s) { s.Notify = !s.Notify; }); });
        popup.Choice("Remind me before (minutes)", new[] { "Off", "5", "10", "15", "30" },
            delegate { return Array.IndexOf(Reminders, settings.RemindMinutes); },
            delegate(int i) { Change(delegate(PrayerSettings s) { s.RemindMinutes = Reminders[i]; }); });
        popup.Choice("Clock", new[] { "12-hour", "24-hour" },
            delegate { return settings.Use24Hour ? 1 : 0; },
            delegate(int i) { Change(delegate(PrayerSettings s) { s.Use24Hour = i == 1; }); });
    }

    DateTime quietDay; // the day for which the user wants no notices
    bool Quiet { get { return quietDay == DateTime.Today; } }

    protected override void MoreMenuItems(Menu popup)
    {
        popup.Add("\uE738", "Hide this pill", Program.InHub ? "Pill Hub brings it back" : "the speed pill's menu brings it back", null, delegate { Program.PrayersShown = false; });
    }

    void Change(Action<PrayerSettings> edit)
    {
        var latest = PrayerSettings.Load();
        edit(latest);
        latest.Save();
        Refresh();
    }

    protected override void Closing()
    {
        if (toast != null) toast.Destroy();
    }

    protected override bool Other(uint m, IntPtr w, IntPtr l)
    {
        if (m != SettingsChanged && m != 0x1E) return false; // 0x1E: the PC's clock was changed
        Refresh();
        return true;
    }
}

// a small card above the pill that goes away by itself, or on a click
class Toast : Layer
{
    readonly Action opened;

    public Toast(string title, string body, Native.RECT pill, Action opened)
    {
        this.opened = opened;
        Create("NetSpeedPill prayer notice", 0x08000000); // never takes focus
        var strong = Paint.Font("Segoe UI Semibold", 15, FontStyle.Regular);
        var small = Paint.Font(12);
        var g = Surface(1, 1);
        float first = Paint.LineHeight(g, strong), second = Paint.LineHeight(g, small);
        int width = (int)Math.Ceiling(Math.Max(Paint.Width(g, title, strong), Paint.Width(g, body, small))) + Paint.Px(36);
        g = Surface(Math.Max(width, Paint.Px(200)), (int)Math.Ceiling(first + second) + Paint.Px(24));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(12), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(12), Paint.Rule);
        using (var accent = new SolidBrush(Paint.On)) g.FillRectangle(accent, Paint.Px(10), Paint.Px(13), Paint.Px(3), Height - 2 * Paint.Px(13));
        Paint.Text(g, title, strong, Paint.Ink, Paint.Px(22), Paint.Px(12));
        Paint.Text(g, body, small, Paint.Muted, Paint.Px(22), Paint.Px(12) + first);
        var at = Desk.Beside(pill, pill.Left, Width, Height, 10);
        X = at.X;
        Y = at.Y;
        Present();
        Native.ShowWindow(Handle, 8);
        Native.SetTimer(Handle, (IntPtr)1, 20000, IntPtr.Zero);
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        if (m == 0x21) { result = (IntPtr)3; return true; }
        if (m == 0x113) { Destroy(); return true; }
        if (m == 0x202) { Destroy(); opened(); return true; }
        return false;
    }
}
