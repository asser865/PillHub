// The detail popup of the prayer-times pill. It looks and behaves like the usage panel and reuses its Ui and Popup classes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

enum PrayerView { Main, Settings, Location, Method, Adjust }

class PrayerPanel : Popup
{
    public const string WindowTitle = "NetSpeedPill - prayers";
    const double PanelWidth = 402;
    const double SidePad = 20, TopPad = 14, BottomPad = 12;
    const int Gap = 12; // physical pixels above the pill
    const int MaxAdjust = 30, MaxDays = 366;

    static readonly Brush Accent = Ui.Download;
    static readonly Brush AccentHover = Ui.Frozen("#4A9BF0");
    static readonly Brush AccentWash = Ui.Frozen("#2E338CED");
    static readonly Brush AccentText = Ui.Frozen("#6FB1F7");
    static readonly Brush Clear = Brushes.Transparent;
    static readonly int[] Reminders = { 0, 5, 10, 15, 30 };

    readonly IntPtr pill;
    readonly Func<PrayerSettings, DateTime> clock;
    PrayerSettings settings;

    internal PrayerView View = PrayerView.Main;
    PrayerView locationReturn = PrayerView.Settings;
    int offset;          // the day listed, counted from today
    bool resetArmed;     // "Reset to defaults" asks once more
    FrameworkElement mainPage;
    double pageHeight = 480; // the other views are as tall as the main one was last laid out, so the panel never jumps

    // the parts of the main view that change every second
    TextBlock countdown, percent;
    ColumnDefinition doneColumn, leftColumn;
    string state;

    // location view
    bool coordinates;
    string search = "", latitudeText = "", longitudeText = "";
    int highlight;
    bool applied;
    TextBox searchBox;
    StackPanel cityList;
    ScrollViewer cityScroll;
    readonly List<City> matches = new List<City>();
    readonly List<FrameworkElement> matchRows = new List<FrameworkElement>();

    // focusable controls of the current view by name, to keep the keyboard where it was across a rebuild
    internal readonly Dictionary<string, FrameworkElement> Controls = new Dictionary<string, FrameworkElement>();
    internal readonly Dictionary<string, Action> Actions = new Dictionary<string, Action>();
    Style focusRing;
    string wantFocus;

    public PrayerPanel(IntPtr anchor, PrayerSettings loaded, Func<PrayerSettings, DateTime> localNow) : base(anchor, PanelWidth)
    {
        Title = WindowTitle;
        pill = anchor;
        clock = localNow;
        settings = loaded;
        if (settings.Adjust == null || settings.Adjust.Length != 6)
        {
            var six = new int[6];
            if (settings.Adjust != null) Array.Copy(settings.Adjust, six, Math.Min(6, settings.Adjust.Length));
            settings.Adjust = six;
        }

        focusRing = (Style)XamlReader.Parse(FocusRing);
        Frame.Resources[typeof(ScrollBar)] = XamlReader.Parse(ThinScrollBar);
        Frame.Resources[typeof(TextBox)] = XamlReader.Parse(DarkTextBox);
        KeyboardNavigation.SetTabNavigation(Frame, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(Frame, KeyboardNavigationMode.Contained);
        KeyDown += Keys;
        Build();
    }

    // ---- position ----

    // Popup lines up right edges, which suits a pill by the tray. This pill is at the left end of the taskbar, so
    // every move of the window is rewritten: left edges aligned on the left half of the screen, right edges on the right.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(KeepPlace);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS
    {
        public IntPtr Hwnd, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    IntPtr KeepPlace(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x46 || !Opened) return IntPtr.Zero; // WM_WINDOWPOSCHANGING
        var p = (WINDOWPOS)Marshal.PtrToStructure(l, typeof(WINDOWPOS));
        Native.RECT anchor, me;
        if (!Native.GetWindowRect(pill, out anchor) || !Native.GetWindowRect(h, out me)) return IntPtr.Zero;
        bool sized = (p.Flags & 0x0001) == 0; // not SWP_NOSIZE
        int width = sized ? p.Width : me.Right - me.Left, height = sized ? p.Height : me.Bottom - me.Top;
        if (width <= 0 || height <= 0) return IntPtr.Zero;
        var at = Position(anchor, width, height, Native.GetSystemMetrics(0));
        p.X = at.X;
        p.Y = at.Y;
        p.Flags &= ~0x0002u; // move too, even if only a resize was asked for
        Marshal.StructureToPtr(p, l, false);
        return IntPtr.Zero;
    }

    internal static Native.POINT Position(Native.RECT anchor, int width, int height, int screenW)
    {
        bool leftHalf = (anchor.Left + anchor.Right) / 2 < screenW / 2;
        return Desk.Beside(anchor, leftHalf ? anchor.Left : anchor.Right - width, width, height, Gap);
    }

    // ---- state ----

    class Moment
    {
        public DateTime Now, Since;
        public NextPrayer Next;
        public double Done; // share of the current period that has passed
        public string Key { get { return Now.Date.Ticks + "/" + Next.Index + "/" + Next.Time.Ticks + "/" + Since.Ticks; } }
    }

    Moment Read()
    {
        var m = new Moment { Now = clock(settings) };
        m.Next = PrayerTimes.Next(settings, m.Now);
        // the latest time the current period's prayer came round; before Fajr that is yesterday's Isha
        m.Since = m.Now;
        for (int back = 0; back <= 2; back++)
        {
            var t = PrayerTimes.For(settings, m.Now.Date.AddDays(-back)).Times[m.Next.Current];
            if (t <= m.Now) { m.Since = t; break; }
        }
        double passed = Math.Max(0, (m.Now - m.Since).TotalSeconds), left = Math.Max(0, m.Next.Left.TotalSeconds);
        m.Done = passed + left <= 0 ? 0 : passed / (passed + left);
        return m;
    }

    // called once a second while the panel is open
    internal void Tick()
    {
        if (View != PrayerView.Main) return; // nothing there moves
        var m = Read();
        if (m.Key != state) Build();
        else Live(m);
    }

    void Live(Moment m)
    {
        var left = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(m.Next.Left.TotalSeconds)));
        string text = left.TotalHours >= 1
            ? (int)left.TotalHours + ":" + left.Minutes.ToString("00", Ui.En) + ":" + left.Seconds.ToString("00", Ui.En)
            : left.Minutes + ":" + left.Seconds.ToString("00", Ui.En);
        if (countdown.Text != text) countdown.Text = text;
        string share = (int)Math.Floor(m.Done * 100) + "% elapsed";
        if (percent.Text != share)
        {
            percent.Text = share;
            doneColumn.Width = new GridLength(m.Done, GridUnitType.Star);
            leftColumn.Width = new GridLength(1 - m.Done, GridUnitType.Star);
        }
    }

    // saves a change and tells the pill to read it
    void Commit()
    {
        try { settings.Save(); }
        catch (Exception e) { Store.Log(e); }
        Native.PostMessage(pill, 0x8002, IntPtr.Zero, IntPtr.Zero);
    }

    void Change(Action edit)
    {
        resetArmed = false;
        edit();
        Commit();
        Build();
    }

    internal void Go(PrayerView to)
    {
        var from = View;
        View = to;
        resetArmed = false;
        if (to == PrayerView.Location)
        {
            locationReturn = from == PrayerView.Main ? PrayerView.Main : PrayerView.Settings;
            coordinates = settings.City == "Custom";
            search = "";
            applied = false;
            bool had = settings.Latitude != 0 || settings.Longitude != 0;
            latitudeText = had ? settings.Latitude.ToString("0.####", Ui.En) : "";
            longitudeText = had ? settings.Longitude.ToString("0.####", Ui.En) : "";
            wantFocus = coordinates ? "latitude" : "search";
        }
        else if (to == PrayerView.Method) wantFocus = "method:" + settings.Method;
        else if (to == PrayerView.Adjust) wantFocus = "adjust:0:+";
        else if (to == PrayerView.Settings) wantFocus = from == PrayerView.Method ? "method" : from == PrayerView.Adjust ? "adjust" : "location";
        else wantFocus = from == PrayerView.Settings ? "settings" : "city";
        Build();
    }

    void Back()
    {
        if (View == PrayerView.Main) return;
        Go(View == PrayerView.Settings ? PrayerView.Main : View == PrayerView.Location ? locationReturn : PrayerView.Settings);
    }

    void Step(int by)
    {
        int to = Math.Max(-MaxDays, Math.Min(MaxDays, offset + by));
        if (to == offset) return;
        offset = to;
        Build();
    }

    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool typing = e.OriginalSource is TextBox;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && key == Key.Left) { Back(); e.Handled = true; return; }
        if (typing) return;
        if (key == Key.Back || key == Key.BrowserBack) { Back(); e.Handled = true; }
        else if (View == PrayerView.Main)
        {
            if (key == Key.Left) { Step(-1); e.Handled = true; }
            else if (key == Key.Right) { Step(1); e.Handled = true; }
            else if (key == Key.Home || key == Key.T) { Step(-offset); e.Handled = true; }
            else if (key == Key.S) { Go(PrayerView.Settings); e.Handled = true; }
        }
    }

    // ---- building ----

    internal void Build()
    {
        var focused = Keyboard.FocusedElement as FrameworkElement;
        string keep = wantFocus;
        if (keep == null && focused != null)
            foreach (var pair in Controls)
                if (pair.Value == focused) { keep = pair.Key; break; }
        bool had = IsKeyboardFocusWithin;
        wantFocus = null;
        Controls.Clear();
        Actions.Clear();
        searchBox = null;
        cityList = null;
        if (mainPage != null && mainPage.ActualHeight > 0) pageHeight = mainPage.ActualHeight;

        FrameworkElement page =
            View == PrayerView.Settings ? SettingsPage() :
            View == PrayerView.Location ? LocationPage() :
            View == PrayerView.Method ? MethodPage() :
            View == PrayerView.Adjust ? AdjustPage() : MainPage();
        page.Margin = new Thickness(SidePad, TopPad, SidePad, BottomPad);
        // the main view takes its natural height: a fixed one would clip the time rows, which reach into the side padding
        if (View == PrayerView.Main) mainPage = page;
        else page.Height = pageHeight;
        Frame.Child = page;

        if (View == PrayerView.Location && !coordinates) ShowHighlight(search.Length == 0);

        // the old controls are gone: put the keyboard on the matching new one, or back on the window
        if (had)
        {
            UpdateLayout();
            FrameworkElement again;
            if (keep != null && Controls.TryGetValue(keep, out again) && again.IsEnabled) Keyboard.Focus(again);
            else Keyboard.Focus(this);
        }
    }

    // ---- main view ----

    static string PrayerName(int index, DateTime day)
    {
        return index == 2 && day.DayOfWeek == DayOfWeek.Friday ? "Jumu'ah" : PrayerTimes.Names[index];
    }

    string Time(DateTime t) { return PrayerTimes.Clock(t, settings.Use24Hour); }

    static bool Same(DateTime a, DateTime b) { return Math.Abs((a - b).TotalSeconds) < 30; }

    FrameworkElement MainPage()
    {
        var m = Read();
        state = m.Key;
        var page = new StackPanel();
        page.Children.Add(MainHeader(m.Now));
        page.Children.Add(Hero(m));
        page.Children.Add(DayHeader(m.Now.Date));
        page.Children.Add(Times(m));
        page.Children.Add(Footer());
        Live(m);
        return page;
    }

    UIElement MainHeader(DateTime now)
    {
        var head = new DockPanel();
        var close = IconButton("close", "\uE8BB", 10, Dismiss);
        close.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(Ui.At(close, Dock.Right));
        var gear = IconButton("settings", "\uE713", 13, delegate { Go(PrayerView.Settings); });
        gear.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(Ui.At(gear, Dock.Right));

        var name = new StackPanel { Orientation = Orientation.Horizontal };
        var city = Ui.Strong(settings.City == "Custom" ? "Custom location" : settings.City, 17);
        city.MaxWidth = 250;
        city.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Children.Add(city);
        var chevron = Ui.Glyph("\uE70D", 9, Ui.Muted);
        chevron.Margin = new Thickness(7, 3, 0, 0);
        name.Children.Add(chevron);
        var pick = Press("city", name, delegate { Go(PrayerView.Location); }, Clear);
        pick.Padding = new Thickness(6, 1, 6, 2);
        pick.Margin = new Thickness(-6, 0, 0, 0);
        pick.HorizontalAlignment = HorizontalAlignment.Left;

        var left = new StackPanel();
        left.Children.Add(pick);
        left.Children.Add(Ui.Text(now.ToString("dddd d MMMM", Ui.En) + "  \u00B7  " + PrayerTimes.Hijri(now.Date, settings.HijriOffset), 12, Ui.Muted));
        head.Children.Add(left);
        return head;
    }

    UIElement Hero(Moment m)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        bool tomorrow = m.Next.Time.Date > m.Now.Date && m.Next.Index == 0;
        stack.Children.Add(Ui.Text(m.Next.Index == 1 ? "Fajr ends at" : tomorrow ? "Next prayer  \u00B7  tomorrow" : "Next prayer", 12, Ui.Muted));

        var big = new DockPanel { Margin = new Thickness(0, -2, 0, -2) };
        countdown = Ui.Text("", 36, Ui.Ink);
        countdown.FontFamily = new FontFamily("Segoe UI Light");
        big.Children.Add(Ui.At(countdown, Dock.Right));
        big.Children.Add(Ui.Strong(PrayerName(m.Next.Index, m.Next.Time), 34));
        stack.Children.Add(big);

        var under = new DockPanel();
        under.Children.Add(Ui.At(Ui.Text("remaining", 12, Ui.Muted), Dock.Right));
        under.Children.Add(Ui.Text(Time(m.Next.Time), 15, Ui.Ink));
        stack.Children.Add(under);

        var bar = new Grid { Height = 4, Margin = new Thickness(0, 10, 0, 6) };
        doneColumn = new ColumnDefinition { Width = new GridLength(m.Done, GridUnitType.Star) };
        leftColumn = new ColumnDefinition { Width = new GridLength(1 - m.Done, GridUnitType.Star) };
        bar.ColumnDefinitions.Add(doneColumn);
        bar.ColumnDefinitions.Add(leftColumn);
        var track = new Border { Background = Ui.Selected, CornerRadius = new CornerRadius(2) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = Accent, CornerRadius = new CornerRadius(2) });
        stack.Children.Add(bar);

        var labels = new DockPanel();
        percent = Ui.Text("", 11, Ui.Muted);
        labels.Children.Add(Ui.At(percent, Dock.Right));
        labels.Children.Add(Ui.Text(PrayerName(m.Next.Current, m.Since) + " since " + Time(m.Since), 11, Ui.Muted));
        stack.Children.Add(labels);
        return stack;
    }

    UIElement DayHeader(DateTime today)
    {
        var day = today.AddDays(offset);
        var head = new DockPanel { Height = 26 };
        head.Children.Add(Ui.At(IconButton("next", "\uE76C", 11, delegate { Step(1); }), Dock.Right));
        head.Children.Add(Ui.At(IconButton("previous", "\uE76B", 11, delegate { Step(-1); }), Dock.Right));
        if (offset != 0)
        {
            var back = Small("today", "Back to today", delegate { Step(-offset); });
            back.Margin = new Thickness(0, 1, 4, 1);
            head.Children.Add(Ui.At(back, Dock.Right));
        }
        string title = offset == 0 ? "Today" : offset == 1 ? "Tomorrow" : offset == -1 ? "Yesterday" : day.ToString("ddd d MMM", Ui.En);
        head.Children.Add(Ui.At(Ui.Strong(title, 13), Dock.Left));
        if (offset != 0)
        {
            bool named = offset == 1 || offset == -1;
            var date = Ui.Text("  \u00B7  " + (named ? day.ToString("ddd d MMM", Ui.En) : PrayerTimes.Hijri(day, settings.HijriOffset)), 12, Ui.Muted);
            date.TextTrimming = TextTrimming.CharacterEllipsis;
            date.Margin = new Thickness(0, 1, 0, 0);
            head.Children.Add(date);
        }
        else head.Children.Add(new Border());
        return new Border { BorderBrush = Ui.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(0, 8, 0, 4), Child = head };
    }

    UIElement Times(Moment m)
    {
        var day = m.Now.Date.AddDays(offset);
        var times = PrayerTimes.For(settings, day).Times;
        var rows = new StackPanel { Margin = new Thickness(-8, 0, -8, 0) };
        for (int i = 0; i < 6; i++)
        {
            bool next = Same(times[i], m.Next.Time);
            bool now = !next && Same(times[i], m.Since);
            bool passed = !next && !now && times[i] <= m.Now;
            Brush ink = passed ? Ui.Muted : Ui.Ink;

            var line = new DockPanel();
            var time = Ui.Text(Time(times[i]), 14, ink);
            if (next || now) time.FontWeight = FontWeights.SemiBold;
            line.Children.Add(Ui.At(time, Dock.Right));
            var mark = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Background = next ? Accent : now ? Ui.Muted : Clear, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(Ui.At(mark, Dock.Left));
            var name = Ui.Text(PrayerName(i, day), 14, ink);
            if (next || now) name.FontWeight = FontWeights.SemiBold;
            line.Children.Add(Ui.At(name, Dock.Left));
            var tag = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            if (next || now)
            {
                var label = Ui.Text(next ? "Next" : "Now", 10, next ? AccentText : Ui.Ink);
                label.FontWeight = FontWeights.SemiBold;
                tag.Child = label;
                tag.Background = next ? AccentWash : Ui.Selected;
                tag.CornerRadius = new CornerRadius(8);
                tag.Padding = new Thickness(7, 0, 7, 1);
                tag.Margin = new Thickness(8, 1, 0, 0);
            }
            line.Children.Add(tag);

            rows.Children.Add(new Border
            {
                Height = 32,
                Margin = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(8),
                Background = next ? AccentWash : now ? Ui.Raised : Clear,
                Child = line
            });
        }
        return rows;
    }

    UIElement Footer()
    {
        var stack = new StackPanel();
        stack.Children.Add(Trimmed(MethodName(settings.Method), 11, Ui.Muted));
        string alerts = settings.Notify && settings.RemindMinutes > 0 ? "Alerts " + settings.RemindMinutes + " min before and on time"
            : settings.Notify ? "Alerts at prayer time"
            : settings.RemindMinutes > 0 ? "Alerts " + settings.RemindMinutes + " min before" : "Alerts off";
        bool adjusted = Array.Exists(settings.Adjust, delegate(int a) { return a != 0; });
        stack.Children.Add(Trimmed("Asr " + (settings.HanafiAsr ? "Hanafi" : "Shafi") + "  \u00B7  " + alerts + (adjusted ? "  \u00B7  Times adjusted" : ""), 11, Ui.Muted));
        return new Border { BorderBrush = Ui.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = stack };
    }

    // ---- settings ----

    static string MethodName(string key)
    {
        foreach (var method in PrayerTimes.Methods)
            if (method.Key == key) return method.Value;
        return key;
    }

    City Selected()
    {
        if (settings.City == "Custom") return null;
        foreach (var city in PrayerTimes.Cities)
            if (city.Name == settings.City) return city;
        return null;
    }

    UIElement SubHeader(string title)
    {
        var head = new DockPanel { Height = 28 };
        head.Children.Add(Ui.At(IconButton("close", "\uE8BB", 10, Dismiss), Dock.Right));
        var back = IconButton("back", "\uE72B", 13, Back);
        back.Margin = new Thickness(-8, 0, 4, 0);
        head.Children.Add(Ui.At(back, Dock.Left));
        head.Children.Add(Ui.Strong(title, 17));
        return head;
    }

    static DockPanel Page(UIElement header, UIElement footer, UIElement body)
    {
        var page = new DockPanel();
        page.Children.Add(Ui.At(header, Dock.Top));
        if (footer != null) page.Children.Add(Ui.At(footer, Dock.Bottom));
        page.Children.Add(body);
        return page;
    }

    FrameworkElement SettingsPage()
    {
        var body = new StackPanel();

        body.Children.Add(Section("Prayer times"));
        var city = Selected();
        string place = settings.City == "Custom"
            ? Coordinates(settings.Latitude, settings.Longitude)
            : city == null ? settings.City : city.Name + ", " + city.Country;
        string adjust = AdjustSummary();
        body.Children.Add(Card(
            Link("location", "Location", place, delegate { Go(PrayerView.Location); }),
            Link("method", "Calculation method", MethodName(settings.Method), delegate { Go(PrayerView.Method); }),
            Row("Asr time", null, Segments("asr", new[] { "Shafi", "Hanafi" }, settings.HanafiAsr ? 1 : 0, 168,
                delegate(int i) { Change(delegate { settings.HanafiAsr = i == 1; }); })),
            Link("adjust", "Adjust minutes", adjust, delegate { Go(PrayerView.Adjust); })));

        body.Children.Add(Section("Display"));
        var now = clock(settings);
        body.Children.Add(Card(
            Row("Clock", null, Segments("clock", new[] { "12-hour", "24-hour" }, settings.Use24Hour ? 1 : 0, 168,
                delegate(int i) { Change(delegate { settings.Use24Hour = i == 1; }); })),
            Row("Hijri date", PrayerTimes.Hijri(now.Date, settings.HijriOffset), Stepper("hijri", Days(settings.HijriOffset), settings.HijriOffset > -2, settings.HijriOffset < 2,
                delegate(int by) { Change(delegate { settings.HijriOffset = Math.Max(-2, Math.Min(2, settings.HijriOffset + by)); }); }))));

        body.Children.Add(Section("Notifications"));
        var labels = new string[Reminders.Length];
        for (int i = 0; i < Reminders.Length; i++) labels[i] = Reminders[i] == 0 ? "Off" : Reminders[i].ToString(Ui.En);
        body.Children.Add(Card(
            Row("At prayer time", null, Switch("notify", settings.Notify, delegate { Change(delegate { settings.Notify = !settings.Notify; }); })),
            Row("Remind before", "Minutes ahead", Segments("remind", labels, Array.IndexOf(Reminders, settings.RemindMinutes), 200,
                delegate(int i) { Change(delegate { settings.RemindMinutes = Reminders[i]; }); }))));

        var foot = new DockPanel();
        var reset = Small("reset", resetArmed ? "Click again to reset" : "Reset to defaults", Reset);
        if (resetArmed) ((TextBlock)reset.Child).Foreground = Ui.Critical;
        foot.Children.Add(Ui.At(reset, Dock.Right));
        foot.Children.Add(Ui.Text(resetArmed ? "This also resets the location" : "Changes are saved as you make them", 11, Ui.Muted));

        return Page(SubHeader("Settings"), foot, Scroller(body));
    }

    void Reset()
    {
        if (!resetArmed)
        {
            resetArmed = true;
            Build();
            return;
        }
        Change(delegate { settings = new PrayerSettings(); });
    }

    static string Days(int n) { return n == 0 ? "0 days" : (n > 0 ? "+" : "\u2212") + Math.Abs(n) + (Math.Abs(n) == 1 ? " day" : " days"); }

    static string Minutes(int n) { return n == 0 ? "0 min" : (n > 0 ? "+" : "\u2212") + Math.Abs(n) + " min"; }

    static string Coordinates(double latitude, double longitude)
    {
        return Math.Abs(latitude).ToString("0.####", Ui.En) + "\u00B0 " + (latitude < 0 ? "S" : "N") + ",  " +
               Math.Abs(longitude).ToString("0.####", Ui.En) + "\u00B0 " + (longitude < 0 ? "W" : "E");
    }

    string AdjustSummary()
    {
        var parts = new List<string>();
        for (int i = 0; i < 6; i++)
            if (settings.Adjust[i] != 0) parts.Add(PrayerTimes.Names[i] + " " + Minutes(settings.Adjust[i]));
        return parts.Count == 0 ? "None" : parts.Count <= 2 ? string.Join(",  ", parts) : parts.Count + " times adjusted";
    }

    // ---- location ----

    FrameworkElement LocationPage()
    {
        var head = new StackPanel();
        head.Children.Add(SubHeader("Location"));
        var tabs = Segments("tab", new[] { "Cities", "Coordinates" }, coordinates ? 1 : 0, double.NaN, delegate(int i)
        {
            coordinates = i == 1;
            applied = false;
            Build();
        });
        tabs.Background = Ui.Raised;
        tabs.Margin = new Thickness(0, 8, 0, 10);
        head.Children.Add(tabs);
        return coordinates ? Page(head, null, CoordinateForm()) : CityPicker(head);
    }

    FrameworkElement CityPicker(StackPanel head)
    {
        searchBox = new TextBox { Text = search, Height = 34, Padding = new Thickness(28, 0, 8, 0) };
        var hint = Ui.Text("Search city or country", 13, Ui.Muted);
        hint.Margin = new Thickness(31, 0, 0, 1);
        hint.IsHitTestVisible = false;
        hint.Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var glass = Ui.Glyph("\uE721", 12, Ui.Muted);
        glass.HorizontalAlignment = HorizontalAlignment.Left;
        glass.Margin = new Thickness(10, 0, 0, 0);
        glass.IsHitTestVisible = false;
        var field = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        field.Children.Add(searchBox);
        field.Children.Add(glass);
        field.Children.Add(hint);
        head.Children.Add(field);
        Controls["search"] = searchBox;

        cityList = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        cityScroll = Scroller(cityList);
        cityScroll.Margin = new Thickness(0, 0, -8, 0);
        var box = searchBox;
        box.TextChanged += delegate
        {
            search = box.Text;
            hint.Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            FillCities();
            ShowHighlight();
        };
        box.PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Down || e.Key == Key.Up)
            {
                e.Handled = true;
                if (matches.Count == 0) return;
                int to = Math.Max(0, Math.Min(matches.Count - 1, highlight + (e.Key == Key.Down ? 1 : -1)));
                Highlight(to);
                ShowHighlight();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (highlight >= 0 && highlight < matches.Count) Choose(matches[highlight]);
            }
        };
        FillCities();
        return Page(head, null, cityScroll);
    }

    static bool Contains(string text, string part)
    {
        return Ui.En.CompareInfo.IndexOf(text, part, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    void FillCities()
    {
        cityList.Children.Clear();
        matches.Clear();
        matchRows.Clear();
        string find = search.Trim();
        var found = new List<City>();
        foreach (var city in PrayerTimes.Cities)
            if (find.Length == 0 || Contains(city.Name, find) || Contains(city.Country, find)) found.Add(city);
        found.Sort(delegate(City a, City b)
        {
            int c = string.Compare(a.Country, b.Country, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        highlight = 0;
        string country = null;
        foreach (var city in found)
        {
            if (city.Country != country)
            {
                country = city.Country;
                var title = Ui.Text(country, 11, Ui.Muted);
                title.FontWeight = FontWeights.SemiBold;
                title.Margin = new Thickness(10, cityList.Children.Count == 0 ? 2 : 10, 0, 3);
                cityList.Children.Add(title);
            }
            var pick = city;
            bool current = city.Name == settings.City;
            var line = new DockPanel();
            if (current) line.Children.Add(Ui.At(Ui.Glyph("\uE73E", 12, AccentText), Dock.Right));
            var name = Ui.Text(city.Name, 13, Ui.Ink);
            if (current) name.FontWeight = FontWeights.SemiBold;
            line.Children.Add(name);
            var row = new Border { Child = line, Height = 30, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(8), Background = Clear, Cursor = Cursors.Hand };
            int index = matches.Count;
            row.MouseMove += delegate { if (highlight != index) Highlight(index); };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Choose(pick); };
            Actions["city:" + city.Name] = delegate { Choose(pick); };
            if (current && find.Length == 0) highlight = index;
            matches.Add(city);
            matchRows.Add(row);
            cityList.Children.Add(row);
        }

        if (found.Count == 0)
        {
            var none = Trimmed("No city matches \u201C" + find + "\u201D", 13, Ui.Ink);
            none.Margin = new Thickness(10, 12, 10, 2);
            cityList.Children.Add(none);
            var note = Ui.Text("Enter its coordinates instead.", 12, Ui.Muted);
            note.Margin = new Thickness(10, 0, 0, 8);
            cityList.Children.Add(note);
            var go = Small("coordinates", "Enter coordinates", delegate { coordinates = true; wantFocus = "latitude"; Build(); });
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(10, 0, 0, 0);
            cityList.Children.Add(go);
        }
        Highlight(highlight);
    }

    void Highlight(int index)
    {
        highlight = index;
        for (int i = 0; i < matchRows.Count; i++) ((Border)matchRows[i]).Background = i == index ? Ui.Selected : Clear;
    }

    // scrolls the list so the highlighted city is in view, with its country above it
    void ShowHighlight(bool centre = false)
    {
        if (cityList == null) return;
        var page = (FrameworkElement)Frame.Child;
        var size = new Size(PanelWidth - 2, pageHeight + TopPad + BottomPad);
        page.Measure(size);
        page.Arrange(new Rect(size));
        page.UpdateLayout();
        if (highlight < 0 || highlight >= matchRows.Count) { cityScroll.ScrollToTop(); return; }
        var row = matchRows[highlight];
        double top = row.TransformToAncestor(cityList).Transform(new Point()).Y;
        double view = cityScroll.ViewportHeight, at = cityScroll.VerticalOffset;
        if (centre) cityScroll.ScrollToVerticalOffset(Math.Max(0, top - (view - row.ActualHeight) / 2));
        else if (top - 24 < at) cityScroll.ScrollToVerticalOffset(Math.Max(0, top - 24));
        else if (top + row.ActualHeight > at + view) cityScroll.ScrollToVerticalOffset(top + row.ActualHeight - view);
        page.UpdateLayout();
    }

    void Choose(City city)
    {
        Change(delegate
        {
            settings.City = city.Name;
            // each place has its own usual method; it can still be changed afterwards
            if (!string.IsNullOrEmpty(city.Method)) settings.Method = city.Method;
        });
        Go(locationReturn);
    }

    internal static bool TryDegrees(string text, double limit, out double value)
    {
        text = text.Trim().TrimEnd('\u00B0').Replace('\u2212', '-');
        if (text.IndexOf('.') < 0) text = text.Replace(',', '.'); // a decimal comma
        return double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Ui.En, out value) && value >= -limit && value <= limit;
    }

    // "30.0444, 31.2357" as copied from a map
    internal static bool TrySplit(string text, out string latitude, out string longitude)
    {
        latitude = longitude = null;
        var parts = text.Trim().Trim('(', ')').Split(new[] { ", ", "; ", ";", " " }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 && text.IndexOf('.') >= 0) parts = text.Trim().Split(',');
        double a, b;
        if (parts.Length != 2 || !TryDegrees(parts[0].TrimEnd(','), 90, out a) || !TryDegrees(parts[1], 180, out b)) return false;
        latitude = parts[0].TrimEnd(',').Trim();
        longitude = parts[1].Trim();
        return true;
    }

    UIElement CoordinateForm()
    {
        var latitude = new TextBox { Text = latitudeText, Height = 34, Padding = new Thickness(9, 0, 8, 0), MaxLength = 40 };
        var longitude = new TextBox { Text = longitudeText, Height = 34, Padding = new Thickness(9, 0, 8, 0), MaxLength = 40 };
        Controls["latitude"] = latitude;
        Controls["longitude"] = longitude;
        var latitudeNote = Ui.Text("", 11, Ui.Muted);
        var longitudeNote = Ui.Text("", 11, Ui.Muted);

        var label = Ui.Text("", 13, Ui.Ink);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        double lat = 0, lon = 0;
        bool ready = false;
        Action use = delegate
        {
            if (!ready) return;
            applied = true;
            Change(delegate
            {
                settings.City = "Custom";
                settings.Latitude = lat;
                settings.Longitude = lon;
                settings.TimeZoneId = null; // this PC's time zone
            });
        };
        var apply = Press("apply", label, use, Accent);
        apply.Height = 34;
        apply.Margin = new Thickness(0, 14, 0, 0);
        apply.MouseEnter += delegate { if (ready) apply.Background = AccentHover; };

        Action check = delegate
        {
            bool latOk = TryDegrees(latitudeText, 90, out lat), lonOk = TryDegrees(longitudeText, 180, out lon);
            Validate(latitude, latitudeNote, latitudeText, latOk, "Between \u221290 and 90, north is positive", "Enter a number from \u221290 to 90");
            Validate(longitude, longitudeNote, longitudeText, lonOk, "Between \u2212180 and 180, east is positive", "Enter a number from \u2212180 to 180");
            ready = latOk && lonOk;
            bool inUse = ready && settings.City == "Custom" && Math.Abs(settings.Latitude - lat) < 1e-6 && Math.Abs(settings.Longitude - lon) < 1e-6;
            label.Text = inUse ? (applied ? "\u2713  Saved" : "In use") : "Use these coordinates";
            apply.IsEnabled = ready && !inUse;
            apply.Background = ready && !inUse ? Accent : Ui.Raised;
            label.Foreground = ready && !inUse ? Brushes.White : inUse ? Ui.Ink : Ui.Muted;
            apply.Cursor = ready && !inUse ? Cursors.Hand : Cursors.Arrow;
        };
        // Popup's hover handlers would repaint the button with its first colour
        apply.MouseLeave += delegate { check(); };

        latitude.TextChanged += delegate
        {
            string a, b;
            if (TrySplit(latitude.Text, out a, out b))
            {
                longitude.Text = b;
                latitude.Text = a;
                return;
            }
            latitudeText = latitude.Text;
            applied = false;
            check();
        };
        longitude.TextChanged += delegate
        {
            longitudeText = longitude.Text;
            applied = false;
            check();
        };
        KeyEventHandler enter = delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; wantFocus = "latitude"; use(); } };
        latitude.KeyDown += enter;
        longitude.KeyDown += enter;
        check();

        var form = new StackPanel();
        form.Children.Add(Field("Latitude", latitude, latitudeNote));
        form.Children.Add(Field("Longitude", longitude, longitudeNote));
        form.Children.Add(apply);

        var zone = new StackPanel();
        zone.Children.Add(Ui.Text("Times use this PC's time zone", 12, Ui.Ink));
        zone.Children.Add(Trimmed(TimeZoneInfo.Local.DisplayName, 11, Ui.Muted));
        form.Children.Add(new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(0, 14, 0, 0), Child = zone });
        var tip = Ui.Text("Tip: paste both numbers copied from a map into Latitude.", 11, Ui.Muted);
        tip.Margin = new Thickness(0, 10, 0, 0);
        form.Children.Add(tip);
        return form;
    }

    static void Validate(TextBox box, TextBlock note, string text, bool ok, string help, string error)
    {
        bool wrong = !ok && text.Trim().Length > 0;
        box.Tag = wrong ? "error" : null;
        note.Text = wrong ? "\u26A0 " + error : help;
        note.Foreground = wrong ? Ui.Critical : Ui.Muted;
    }

    static UIElement Field(string name, TextBox box, TextBlock note)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var title = Ui.Text(name, 12, Ui.Ink);
        title.Margin = new Thickness(0, 0, 0, 4);
        stack.Children.Add(title);
        stack.Children.Add(box);
        note.Margin = new Thickness(0, 3, 0, 0);
        stack.Children.Add(note);
        return stack;
    }

    // ---- method and adjustments ----

    FrameworkElement MethodPage()
    {
        var city = Selected();
        var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        foreach (var method in PrayerTimes.Methods)
        {
            string key = method.Key;
            bool current = key == settings.Method;
            var line = new DockPanel();
            var check = Ui.Glyph("\uE73E", 12, current ? AccentText : Clear);
            check.Width = 22;
            check.TextAlignment = TextAlignment.Right;
            line.Children.Add(Ui.At(check, Dock.Right));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Text(method.Value, 13, Ui.Ink);
            name.TextWrapping = TextWrapping.Wrap;
            if (current) name.FontWeight = FontWeights.SemiBold;
            text.Children.Add(name);
            if (city != null && city.Method == key) text.Children.Add(Ui.Text("Usual in " + city.Name, 11, Ui.Muted));
            line.Children.Add(text);
            var row = Press("method:" + key, line, delegate { Change(delegate { settings.Method = key; }); Go(PrayerView.Settings); }, current ? Ui.Raised : Clear);
            row.MinHeight = 36;
            row.Padding = new Thickness(10, 6, 10, 6);
            row.Margin = new Thickness(0, 1, 0, 1);
            if (current) row.Loaded += delegate { row.BringIntoView(); };
            list.Children.Add(row);
        }
        var scroll = Scroller(list);
        scroll.Margin = new Thickness(0, 8, -8, 0);
        return Page(SubHeader("Calculation method"), null, scroll);
    }

    FrameworkElement AdjustPage()
    {
        var now = clock(settings);
        var times = PrayerTimes.For(settings, now.Date).Times;
        var rows = new UIElement[6];
        for (int i = 0; i < 6; i++)
        {
            int index = i;
            int value = settings.Adjust[i];
            rows[i] = Row(PrayerTimes.Names[i], "Today " + Time(times[i]), Stepper("adjust:" + i, Minutes(value), value > -MaxAdjust, value < MaxAdjust,
                delegate(int by) { Change(delegate { settings.Adjust[index] = Math.Max(-MaxAdjust, Math.Min(MaxAdjust, settings.Adjust[index] + by)); }); }), 46);
        }
        var body = new StackPanel();
        var intro = Ui.Text("Nudge a time to match your local mosque.", 12, Ui.Muted);
        intro.Margin = new Thickness(0, 6, 0, 10);
        body.Children.Add(intro);
        body.Children.Add(Card(rows));

        var foot = new DockPanel();
        if (Array.Exists(settings.Adjust, delegate(int a) { return a != 0; }))
            foot.Children.Add(Ui.At(Small("zero", "Set all to 0", delegate { wantFocus = "back"; Change(delegate { settings.Adjust = new int[6]; }); }), Dock.Right));
        foot.Children.Add(Ui.Text("Up to " + MaxAdjust + " minutes either way", 11, Ui.Muted));
        foot.Height = 22;
        return Page(SubHeader("Adjust minutes"), foot, Scroller(body));
    }

    // ---- controls ----

    Border Press(string id, UIElement child, Action run, Brush rest)
    {
        var button = Ui.Button(child, run, rest);
        button.Focusable = true;
        button.FocusVisualStyle = focusRing;
        button.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Space) return;
            e.Handled = true;
            if (!e.IsRepeat) run();
        };
        Controls[id] = button;
        Actions[id] = run;
        return button;
    }

    Border IconButton(string id, string glyph, double size, Action run)
    {
        var text = Ui.Glyph(glyph, size, Ui.Ink);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var button = Press(id, text, run, Clear);
        button.Width = 30;
        button.Height = 26;
        button.Padding = new Thickness(0);
        return button;
    }

    Border Small(string id, string text, Action run)
    {
        var button = Press(id, Ui.Text(text, 11, Ui.Ink), run, Ui.Raised);
        button.Padding = new Thickness(9, 3, 9, 4);
        return button;
    }

    static TextBlock Trimmed(string text, double size, Brush color)
    {
        var block = Ui.Text(text, size, color);
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    static ScrollViewer Scroller(UIElement content)
    {
        return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    static UIElement Section(string name)
    {
        var text = Ui.Text(name, 11, Ui.Muted);
        text.FontWeight = FontWeights.SemiBold;
        text.Margin = new Thickness(2, 9, 0, 4);
        return text;
    }

    static Border Card(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Background = Ui.Rule, Margin = new Thickness(12, 0, 12, 0), Opacity = 0.7 });
            stack.Children.Add(rows[i]);
        }
        return new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Child = stack };
    }

    static UIElement Row(string name, string detail, UIElement control, double height = 40)
    {
        var line = new DockPanel { Height = height, Margin = new Thickness(12, 0, 8, 0) };
        line.Children.Add(Ui.At(control, Dock.Right));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(name, 13, Ui.Ink));
        if (detail != null) text.Children.Add(Trimmed(detail, 11, Ui.Muted));
        line.Children.Add(text);
        return line;
    }

    // a row that leads to another view
    UIElement Link(string id, string name, string value, Action run)
    {
        var line = new DockPanel();
        var chevron = Ui.Glyph("\uE76C", 10, Ui.Muted);
        chevron.Margin = new Thickness(10, 0, 2, 0);
        line.Children.Add(Ui.At(chevron, Dock.Right));
        var text = new StackPanel();
        text.Children.Add(Ui.Text(name, 13, Ui.Ink));
        text.Children.Add(Trimmed(value, 11, Ui.Muted));
        line.Children.Add(text);
        var button = Press(id, line, run, Clear);
        button.Height = 40;
        button.CornerRadius = new CornerRadius(10);
        button.Padding = new Thickness(12, 3, 10, 3);
        return button;
    }

    Border Segments(string id, string[] names, int selected, double width, Action<int> pick)
    {
        var choices = new UIElement[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var text = Ui.Text(names[i], 12, i == selected ? Ui.Ink : Ui.Muted);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Press(id + ":" + i, text, delegate { if (index != selected) pick(index); }, i == selected ? Ui.Selected : Clear);
            button.CornerRadius = new CornerRadius(6);
            button.Padding = new Thickness(0, 2, 0, 3);
            choices[i] = button;
        }
        return new Border { Background = Ui.Surface, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Width = width, VerticalAlignment = VerticalAlignment.Center, Child = Ui.Columns(choices) };
    }

    Border Switch(string id, bool on, Action toggle)
    {
        var knob = new Ellipse { Width = 14, Height = 14, Fill = on ? Brushes.White : Ui.Muted, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
        var track = new Grid { Width = 40, Height = 20 };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = on ? Accent : Ui.Surface, BorderBrush = on ? Accent : Ui.Muted, BorderThickness = new Thickness(1) });
        track.Children.Add(knob);
        var state = Ui.Text(on ? "On" : "Off", 12, Ui.Muted);
        state.Margin = new Thickness(0, 0, 8, 1);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(state);
        line.Children.Add(track);
        var button = Press(id, line, toggle, Clear);
        button.Padding = new Thickness(6, 4, 4, 4);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    UIElement Stepper(string id, string value, bool down, bool up, Action<int> step)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(StepButton(id + ":-", "\u2212", down, delegate { step(-1); }));
        var text = Ui.Text(value, 12, Ui.Ink);
        text.Width = 58;
        text.TextAlignment = TextAlignment.Center;
        line.Children.Add(text);
        line.Children.Add(StepButton(id + ":+", "+", up, delegate { step(1); }));
        return line;
    }

    Border StepButton(string id, string sign, bool possible, Action run)
    {
        var text = Ui.Text(sign, 14, possible ? Ui.Ink : Ui.Selected);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.Margin = new Thickness(0, -2, 0, 0);
        var button = Press(id, text, delegate { if (possible) run(); }, Ui.Surface);
        button.Width = 28;
        button.Height = 24;
        button.Padding = new Thickness(0);
        button.IsEnabled = possible;
        return button;
    }

    // ---- styles ----

    const string Xmlns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

    const string FocusRing =
        "<Style " + Xmlns + "><Setter Property='Control.Template'><Setter.Value><ControlTemplate>" +
        "<Rectangle RadiusX='8' RadiusY='8' Stroke='#6FB1F7' StrokeThickness='1.5' SnapsToDevicePixels='True'/>" +
        "</ControlTemplate></Setter.Value></Setter></Style>";

    internal const string DarkTextBox =
        "<Style " + Xmlns + " TargetType='TextBox'>" +
        "<Setter Property='Foreground' Value='#EFEFEF'/><Setter Property='CaretBrush' Value='#EFEFEF'/><Setter Property='SelectionBrush' Value='#338CED'/>" +
        "<Setter Property='Background' Value='#27272A'/><Setter Property='BorderBrush' Value='#24FFFFFF'/>" +
        "<Setter Property='FontFamily' Value='Segoe UI'/><Setter Property='FontSize' Value='13'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>" +
        "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>" +
        "<Border x:Name='box' CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1'>" +
        "<ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/></Border>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#338CED'/></Trigger>" +
        "<Trigger Property='Tag' Value='error'><Setter TargetName='box' Property='BorderBrush' Value='#EB6263'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

    const string ThinScrollBar =
        "<Style " + Xmlns + " TargetType='ScrollBar'>" +
        "<Setter Property='Width' Value='5'/><Setter Property='MinWidth' Value='5'/>" +
        "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
        "<Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template>" +
        "<ControlTemplate TargetType='Thumb'><Border CornerRadius='2.5' Background='#55FFFFFF'/></ControlTemplate>" +
        "</Thumb.Template></Thumb></Track.Thumb></Track>" +
        "</ControlTemplate></Setter.Value></Setter></Style>";
}
