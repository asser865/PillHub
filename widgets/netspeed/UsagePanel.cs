// The usage panel of NetSpeedPill, and what all panels have in common. The panels are the only part that uses WPF.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

static class Ui
{
    public static readonly Brush Surface = Frozen("#1C1C1E");
    public static readonly Brush Raised = Frozen("#27272A");
    public static readonly Brush Selected = Frozen("#3A3A3F");
    public static readonly Brush Hover = Frozen("#17FFFFFF");
    public static readonly Brush Rule = Frozen("#24FFFFFF");
    public static readonly Brush Ink = Frozen("#EFEFEF");
    public static readonly Brush Muted = Frozen("#9C9C9C");
    public static readonly Brush Download = Frozen("#338CED"); // the two chart colours, checked for colour-blind safety
    public static readonly Brush Upload = Frozen("#E76624");
    public static readonly Brush Warning = Frozen("#FBB315");
    public static readonly Brush Critical = Frozen("#EB6263");
    public static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public static TextBlock Text(string text, double size, Brush color)
    {
        return new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
    }

    public static TextBlock Strong(string text, double size)
    {
        var t = Text(text, size, Ink);
        t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    public static TextBlock Glyph(string code, double size, Brush color)
    {
        var t = Text(code, size, color);
        t.FontFamily = new FontFamily("Segoe MDL2 Assets");
        return t;
    }

    // a clickable area with a hover highlight
    public static Border Button(UIElement child, Action run, Brush rest)
    {
        var button = new Border { Child = child, CornerRadius = new CornerRadius(8), Background = rest, Cursor = Cursors.Hand, Padding = new Thickness(10, 5, 10, 5) };
        button.MouseEnter += delegate { button.Background = rest == Selected ? Selected : Hover; };
        button.MouseLeave += delegate { button.Background = rest; };
        button.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; run(); };
        return button;
    }

    public static T At<T>(T element, Dock side) where T : UIElement
    {
        DockPanel.SetDock(element, side);
        return element;
    }

    // equal-width columns
    public static Grid Columns(params UIElement[] items)
    {
        var grid = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(items[i], i);
            grid.Children.Add(items[i]);
        }
        return grid;
    }
}

// A dark rounded window above the pill that closes on Esc or when the user clicks elsewhere.
class Popup : Window
{
    readonly IntPtr anchor;
    protected readonly Border Frame;
    IntPtr handle;
    bool closing, gone, drawn;
    protected bool Opened;       // it is on the screen, not just being kept ready
    public Action Going;         // told once, when it begins to close
    DateTime opened;

    readonly double fullWidth;
    bool shrunk;

    public Popup(IntPtr anchor, double width)
    {
        this.anchor = anchor;
        fullWidth = width;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false; // it takes the focus itself, once it is opened
        Topmost = true;
        UseLayoutRounding = true;
        Width = width;
        SizeToContent = SizeToContent.Height;
        Left = -10000;
        Top = -10000;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Frame = new Border { Background = Ui.Surface, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16) };
        Content = Frame;

        Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
        {
            if (gone || !Moving || !Opened)
            {
                if (!closing && Opened && Going != null) Going();
                closing = true;
                return;
            }
            e.Cancel = true; // it closes for good once it has faded out
            if (!closing) Leave();
        };
        Deactivated += delegate
        {
            if (closing || !Opened) return;
            // right after opening, focus can bounce back to the window underneath: take it again instead of vanishing
            if ((DateTime.UtcNow - opened).TotalMilliseconds < 400) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(TakeFocus));
            else Dispatcher.BeginInvoke(new Action(Dismiss));
        };
        Closed += delegate { if (replaced != null) replaced.Vanish(); };
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape && !closing) Close(); };
        // the real window is resized a moment after WPF reports the new size, so move it afterwards
        SizeChanged += delegate { Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Settle)); };
    }

    // makes and draws the window beyond the edge of the screen, so that opening it takes no time
    public void Prepare()
    {
        Opacity = 0;
        Show();
        handle = new WindowInteropHelper(this).Handle;
        Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x80); // not in Alt+Tab
    }

    // before: the panel whose place it takes, if one is open
    public void Open(Popup before)
    {
        if (handle == IntPtr.Zero) Prepare();
        Opened = true;
        opened = DateTime.UtcNow;
        replaced = before;
        if (before != null) before.closing = true;
        Settle();
        TakeFocus();
        if (drawn) Arrive();
    }

    Popup replaced;

    void Vanish()
    {
        gone = true;
        Close();
    }

    // ---- coming and going ----

    // people can switch such movement off in Windows
    static bool Moving { get { return SystemParameters.ClientAreaAnimation; } }

    // Grows out of the pill while it fades in. It begins once everything is drawn, or the first frames would be lost
    // to that, and moves a picture of the panel, so nothing is laid out or drawn again on the way. Afterwards nothing
    // is left running.
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        drawn = true;
        if (Opened) Arrive();
    }

    void Arrive()
    {
        if (closing) return;
        if (!Moving)
        {
            Opacity = 1;
            if (replaced != null) replaced.Vanish();
            return;
        }
        if (replaced != null)
        {
            // one panel turns into the other: the old one stays behind the new one until that covers it
            var cover = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130));
            cover.Completed += delegate
            {
                if (replaced != null) replaced.Vanish();
                replaced = null;
            };
            BeginAnimation(OpacityProperty, cover);
            return;
        }
        Frame.CacheMode = new BitmapCache();
        var size = Origin();
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var grow = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease };
        grow.Completed += delegate
        {
            if (closing) return;
            Frame.RenderTransform = null;
            Frame.CacheMode = null; // sharp text again, and its memory back
        };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    // and back into it, quicker
    void Leave()
    {
        closing = true;
        if (Going != null) Going();
        IsHitTestVisible = false;
        Frame.CacheMode = new BitmapCache();
        var size = Origin();
        var time = TimeSpan.FromMilliseconds(120);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(0, time);
        fade.Completed += delegate { Vanish(); };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.97, time) { EasingFunction = ease });
        size.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.97, time) { EasingFunction = ease });
        BeginAnimation(OpacityProperty, fade);
    }

    // the point it grows from: the edge next to the pill, at the pill's middle
    ScaleTransform Origin()
    {
        Native.RECT pill, me;
        Native.GetWindowRect(anchor, out pill);
        Native.GetWindowRect(handle, out me);
        double wide = Math.Max(1, me.Right - me.Left), x = ((pill.Left + pill.Right) / 2.0 - me.Left) / wide;
        Frame.RenderTransformOrigin = new Point(Math.Max(0, Math.Min(1, x)), me.Top < pill.Top ? 1 : 0);
        var size = new ScaleTransform(1, 1);
        Frame.RenderTransform = size;
        return size;
    }

    public void Dismiss() { if (!closing) Close(); }

    public void TakeFocus()
    {
        if (closing) return;
        Activate();
        Native.SetForegroundWindow(handle);
    }

    // a panel taller than a small screen is drawn smaller, so none of it is out of reach
    void Shrink(int height)
    {
        int room = Desk.Area().Bottom - Desk.Area().Top - 16;
        if (shrunk || height <= room || height <= 0) return;
        shrunk = true;
        double by = (double)room / height;
        Frame.LayoutTransform = new ScaleTransform(by, by);
        Width = fullWidth * by;
    }

    // sit just above the pill, right edges aligned, inside the screen
    void Settle()
    {
        if (!Opened) return;
        Native.RECT pill, me;
        Native.GetWindowRect(anchor, out pill);
        Native.GetWindowRect(handle, out me);
        int w = me.Right - me.Left, h = me.Bottom - me.Top;
        Shrink(h);
        var at = Desk.Beside(pill, pill.Right - w, w, h, 12);
        Native.SetWindowPos(handle, new IntPtr(-1), at.X, at.Y, 0, 0, 0x0001 | 0x0010);
    }
}

class UsagePanel : Popup
{
    const double GB = 1024.0 * 1024 * 1024;
    const double ChartWidth = 360, ChartHeight = 112, AxisWidth = 40;

    readonly SortedDictionary<string, long[]> usage; // "yyyy-MM-dd|Wi-Fi" -> { downloaded, uploaded }
    readonly Func<int> getLimit;
    readonly Action<int> setLimit;
    DateTime month = FirstOfMonth(DateTime.Now);
    string filter = "All";
    bool table;
    int hovered;
    string exported;

    public UsagePanel(IntPtr anchor, SortedDictionary<string, long[]> usage, Func<int> getLimit, Action<int> setLimit) : base(anchor, 402)
    {
        Title = "NetSpeedPill - usage";
        this.usage = usage;
        this.getLimit = getLimit;
        this.setLimit = setLimit;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Left) Step(-1);
            if (e.Key == Key.Right) Step(1);
        };
        Build();
    }

    static DateTime FirstOfMonth(DateTime d) { return new DateTime(d.Year, d.Month, 1); }

    DateTime FirstMonth
    {
        get
        {
            foreach (var key in usage.Keys)
                return FirstOfMonth(DateTime.ParseExact(key.Substring(0, 10), "yyyy-MM-dd", Ui.En));
            return FirstOfMonth(DateTime.Now);
        }
    }

    bool IsCurrent { get { return month == FirstOfMonth(DateTime.Now); } }

    // live update while the panel is open; the table is left alone so it doesn't jump while being scrolled
    public void Refresh() { if (IsCurrent && !table && !choosing) Build(); }

    void Step(int by)
    {
        var next = month.AddMonths(by);
        if (next < FirstMonth || next > FirstOfMonth(DateTime.Now)) return;
        month = next;
        choosing = false;
        hovered = 0;
        exported = null;
        Build();
    }

    // bytes per day of one month: [day, 0] downloaded, [day, 1] uploaded
    long[,] Days(DateTime which, string kind)
    {
        var v = new long[32, 2];
        string prefix = which.ToString("yyyy-MM", Ui.En);
        foreach (var pair in usage)
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (kind != "All" && !pair.Key.EndsWith("|" + kind, StringComparison.Ordinal)) continue;
            int day = int.Parse(pair.Key.Substring(8, 2), Ui.En);
            v[day, 0] += pair.Value[0];
            v[day, 1] += pair.Value[1];
        }
        return v;
    }

    static long Sum(long[,] v, int column, int through)
    {
        long total = 0;
        for (int d = 1; d <= through; d++) total += v[d, column];
        return total;
    }

    static string Size(double bytes) { return Store.Size(bytes); }

    void Build()
    {
        var now = DateTime.Now;
        var days = Days(month, filter);
        int length = DateTime.DaysInMonth(month.Year, month.Month);
        int elapsed = IsCurrent ? now.Day : length;
        long received = Sum(days, 0, length), sent = Sum(days, 1, length), all = received + sent;
        int busiest = 1;
        for (int d = 2; d <= length; d++)
            if (days[d, 0] + days[d, 1] > days[busiest, 0] + days[busiest, 1]) busiest = d;

        var page = new StackPanel { Margin = new Thickness(20, 14, 20, 12) };
        page.Children.Add(Header());
        page.Children.Add(Filters());

        var hero = Ui.Strong(Size(all), 34);
        hero.Margin = new Thickness(0, 10, 0, 0);
        page.Children.Add(hero);
        page.Children.Add(Ui.Text(Comparison(all, elapsed), 12, Ui.Muted));

        var first = Ui.Columns(Tile("Download", Size(received), Ui.Download), Tile("Upload", Size(sent), Ui.Upload));
        first.Margin = new Thickness(-4, 10, -4, 0);
        page.Children.Add(first);
        var busy = all == 0 ? "-" : Size(days[busiest, 0] + days[busiest, 1]) + "  on  " + month.AddDays(busiest - 1).ToString("ddd d", Ui.En);
        var second = Ui.Columns(
            Tile("Daily average", Size((double)all / elapsed), null),
            IsCurrent ? Tile("Projected by " + month.AddDays(length - 1).ToString("d MMM", Ui.En), Size((double)all / elapsed * length), null) : Tile("Busiest day", busy, null));
        second.Margin = new Thickness(-4, 0, -4, 0);
        page.Children.Add(second);

        page.Children.Add(ChartHeader());
        page.Children.Add(table ? Table(days, elapsed) : Chart(days, length, elapsed, busiest));

        if (filter == "All") page.Children.Add(Connections(length));
        page.Children.Add(Limit(length, elapsed));
        if (IsCurrent) page.Children.Add(AppLimitList());
        page.Children.Add(Footer());
        Frame.Child = page;
    }

    UIElement Header()
    {
        var head = new DockPanel();
        head.Children.Add(Ui.At(Ui.Button(Ui.Glyph("\uE8BB", 10, Ui.Ink), Dismiss, Brushes.Transparent), Dock.Right));
        head.Children.Add(Ui.At(Arrow("\uE76C", 1, month < FirstOfMonth(DateTime.Now)), Dock.Right));
        head.Children.Add(Ui.At(Arrow("\uE76B", -1, month > FirstMonth), Dock.Right));
        if (!IsCurrent)
            head.Children.Add(Ui.At(Ui.Button(Ui.Text("This month", 11, Ui.Ink), delegate { month = FirstOfMonth(DateTime.Now); hovered = 0; Build(); }, Ui.Raised), Dock.Right));
        head.Children.Add(Ui.Strong(month.ToString("MMMM yyyy", Ui.En), 17));
        return head;
    }

    UIElement Arrow(string glyph, int by, bool possible)
    {
        var button = Ui.Button(Ui.Glyph(glyph, 11, possible ? Ui.Ink : Ui.Selected), delegate { Step(by); }, Brushes.Transparent);
        button.IsEnabled = possible;
        return button;
    }

    UIElement Filters()
    {
        var choices = new List<UIElement>();
        foreach (var name in new[] { "All", "Wi-Fi", "Ethernet" })
        {
            string pick = name;
            var text = Ui.Text(pick == "All" ? "All connections" : pick, 12, filter == pick ? Ui.Ink : Ui.Muted);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            choices.Add(Ui.Button(text, delegate { filter = pick; Build(); }, filter == pick ? Ui.Selected : Brushes.Transparent));
        }
        return new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Margin = new Thickness(0, 10, 0, 0), Child = Ui.Columns(choices.ToArray()) };
    }

    // for the running month: against the same days of the month before
    string Comparison(long all, int elapsed)
    {
        var before = month.AddMonths(-1);
        int until = IsCurrent ? Math.Min(elapsed, DateTime.DaysInMonth(before.Year, before.Month)) : DateTime.DaysInMonth(before.Year, before.Month);
        var v = Days(before, filter);
        long then = Sum(v, 0, until) + Sum(v, 1, until);
        string span = IsCurrent ? "1-" + until + " " + before.ToString("MMM", Ui.En) : before.ToString("MMMM", Ui.En);
        int recorded = Recorded(before, until);
        if (recorded == 0) return "No usage recorded for " + span + " to compare with";
        // a percentage against a mostly unrecorded stretch would be wildly wrong
        if (recorded < until * 0.8) return "No fair comparison: only " + recorded + " of " + until + " days recorded in " + span;
        if (then == 0) return "No " + filter + " usage in " + span + " to compare with";
        double change = (all - then) * 100.0 / then;
        string word = Math.Abs(change) < 1 ? "About the same as" : (change > 0 ? "\u25B2 " : "\u25BC ") + Math.Abs(change).ToString("0", Ui.En) + "% " + (change > 0 ? "more than" : "less than");
        return word + " " + span + " (" + Size(then) + ")";
    }

    // how many of the first days of a month have any record at all
    int Recorded(DateTime which, int through)
    {
        var v = Days(which, "All");
        int count = 0;
        for (int d = 1; d <= through; d++) if (v[d, 0] + v[d, 1] > 0) count++;
        return count;
    }

    static UIElement Tile(string name, string value, Brush key)
    {
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        if (key != null) top.Children.Add(Swatch(key));
        top.Children.Add(Ui.Text(name, 11, Ui.Muted));
        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(Ui.Strong(value, 15));
        return new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(4), Child = stack };
    }

    static Border Swatch(Brush color)
    {
        return new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = color, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    UIElement ChartHeader()
    {
        var head = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
        head.Children.Add(Ui.At(View("Table", true), Dock.Right));
        head.Children.Add(Ui.At(View("Chart", false), Dock.Right));
        var title = Ui.Strong("Day by day", 13);
        title.Margin = new Thickness(0, 0, 14, 0);
        head.Children.Add(Ui.At(title, Dock.Left));
        var legend = new StackPanel { Orientation = Orientation.Horizontal };
        legend.Children.Add(Swatch(Ui.Download));
        legend.Children.Add(Ui.Text("Download   ", 11, Ui.Muted));
        legend.Children.Add(Swatch(Ui.Upload));
        legend.Children.Add(Ui.Text("Upload", 11, Ui.Muted));
        head.Children.Add(legend);
        return head;
    }

    UIElement View(string name, bool asTable)
    {
        var button = Ui.Button(Ui.Text(name, 11, table == asTable ? Ui.Ink : Ui.Muted), delegate { table = asTable; Build(); }, table == asTable ? Ui.Selected : Brushes.Transparent);
        button.Padding = new Thickness(8, 2, 8, 3);
        return button;
    }

    // the top of the value axis: a round number at or above the biggest day
    static double Ceiling(double biggest, out double unit, out string name)
    {
        unit = biggest >= GB ? GB : GB / 1024;
        name = biggest >= GB ? "GB" : "MB";
        foreach (var step in new[] { 1, 2, 4, 6, 8, 10, 20, 40, 60, 80, 100, 200, 400, 600, 800, 1000, 1200 })
            if (step * unit >= biggest) return step * unit;
        return biggest;
    }

    UIElement Chart(long[,] days, int length, int elapsed, int busiest)
    {
        double unit;
        string name;
        double top = Ceiling(Math.Max(1, days[busiest, 0] + days[busiest, 1]), out unit, out name);
        var canvas = new Canvas { Width = ChartWidth, Height = ChartHeight + 20, ClipToBounds = false };

        foreach (var share in new[] { 0.0, 0.5, 1.0 })
        {
            double y = 6 + (ChartHeight - 6) * (1 - share);
            Put(canvas, new Border { Width = ChartWidth - AxisWidth, Height = 1, Background = Ui.Rule }, AxisWidth, y);
            var mark = Ui.Text((top * share / unit).ToString("0.#", Ui.En) + (share > 0 ? " " + name : ""), 10, Ui.Muted);
            mark.Width = AxisWidth - 6;
            mark.TextAlignment = TextAlignment.Right;
            Put(canvas, mark, 0, y - 7);
        }

        double slot = (ChartWidth - AxisWidth) / length, bar = Math.Max(3, slot - 3);
        var readout = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Height = 18 };
        var bands = new Border[length + 1];
        for (int d = 1; d <= length; d++)
        {
            int day = d;
            double x = AxisWidth + (d - 1) * slot;
            var band = new Border { Width = slot, Height = ChartHeight, Background = Brushes.Transparent, CornerRadius = new CornerRadius(3) };
            bands[d] = band;
            Put(canvas, band, x, 0);

            double down = days[d, 0] / top * (ChartHeight - 6), up = days[d, 1] / top * (ChartHeight - 6);
            double gap = down >= 2 && up >= 2 ? 2 : 0;
            if (down + up > 0 && down + up < 2) down = 2; // a day with a little traffic still shows
            if (down > 0)
                Put(canvas, new Border { Width = bar, Height = down, Background = Ui.Download, CornerRadius = new CornerRadius(up >= 1 ? 0 : 3, up >= 1 ? 0 : 3, 0, 0), IsHitTestVisible = false }, x + (slot - bar) / 2, ChartHeight - down);
            if (up >= 1)
                Put(canvas, new Border { Width = bar, Height = Math.Max(1, up - gap), Background = Ui.Upload, CornerRadius = new CornerRadius(3, 3, 0, 0), IsHitTestVisible = false }, x + (slot - bar) / 2, ChartHeight - down - up);

            bool today = IsCurrent && d == DateTime.Now.Day;
            if (d == 1 || d % 5 == 0 || today)
            {
                if (!today && IsCurrent && d % 5 == 0 && Math.Abs(d - DateTime.Now.Day) < 3) { } // too close to the "today" label
                else
                {
                    var tick = Ui.Text(d.ToString(Ui.En), 10, today ? Ui.Ink : Ui.Muted);
                    tick.FontWeight = today ? FontWeights.Bold : FontWeights.Normal;
                    tick.Width = 24;
                    tick.TextAlignment = TextAlignment.Center;
                    Put(canvas, tick, x + slot / 2 - 12, ChartHeight + 4);
                }
            }

            band.MouseEnter += delegate
            {
                hovered = day;
                band.Background = Ui.Hover;
                Describe(readout, days, day, false);
            };
            band.MouseLeave += delegate
            {
                hovered = 0;
                band.Background = Brushes.Transparent;
                Describe(readout, days, busiest, true);
            };
        }
        if (hovered > 0 && hovered <= length)
        {
            bands[hovered].Background = Ui.Hover;
            Describe(readout, days, hovered, false);
        }
        else Describe(readout, days, busiest, true);

        var stack = new StackPanel();
        stack.Children.Add(canvas);
        stack.Children.Add(readout);
        return new Border { Height = 156, Child = stack };
    }

    void Describe(DockPanel line, long[,] days, int day, bool isBusiest)
    {
        line.Children.Clear();
        long down = days[day, 0], up = days[day, 1];
        if (down + up == 0 && isBusiest)
        {
            line.Children.Add(Ui.Text("Nothing recorded in this month", 11, Ui.Muted));
            return;
        }
        line.Children.Add(Ui.At(Ui.Strong(Size(down + up), 12), Dock.Right));
        line.Children.Add(Ui.Text((isBusiest ? "Busiest: " : "") + month.AddDays(day - 1).ToString("ddd d MMM", Ui.En) + "     \u2193 " + Size(down) + "    \u2191 " + Size(up), 11, Ui.Muted));
    }

    static void Put(Canvas canvas, UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    UIElement Table(long[,] days, int elapsed)
    {
        var rows = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        for (int d = elapsed; d >= 1; d--)
        {
            var row = Cells(month.AddDays(d - 1).ToString("ddd d", Ui.En), Size(days[d, 0]), Size(days[d, 1]), Size(days[d, 0] + days[d, 1]), Ui.Ink);
            row.Margin = new Thickness(0, 3, 0, 0);
            rows.Children.Add(row);
        }
        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 138 };
        scroll.Resources[typeof(ScrollBar)] = XamlReader.Parse(ThinScrollBar);
        var stack = new StackPanel();
        var head = Cells("Day", "Download", "Upload", "Total", Ui.Muted);
        head.Margin = new Thickness(0, 0, 10, 0);
        stack.Children.Add(head);
        stack.Children.Add(scroll);
        return new Border { Height = 156, Child = stack };
    }

    static Grid Cells(string a, string b, string c, string d, Brush color)
    {
        var cells = new[] { Ui.Text(a, 12, color), Ui.Text(b, 12, color), Ui.Text(c, 12, color), Ui.Text(d, 12, color) };
        for (int i = 1; i < 4; i++) cells[i].TextAlignment = TextAlignment.Right;
        return Ui.Columns(cells);
    }

    UIElement Connections(int length)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        long wifi = 0, wired = 0;
        var a = Days(month, "Wi-Fi");
        var b = Days(month, "Ethernet");
        wifi = Sum(a, 0, length) + Sum(a, 1, length);
        wired = Sum(b, 0, length) + Sum(b, 1, length);
        stack.Children.Add(Share("\uE701", "Wi-Fi", wifi, wifi + wired));
        stack.Children.Add(Share("\uE839", "Ethernet", wired, wifi + wired));
        return stack;
    }

    static UIElement Share(string glyph, string name, long bytes, long all)
    {
        var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var icon = Ui.Glyph(glyph, 12, Ui.Muted);
        icon.Width = 22;
        line.Children.Add(Ui.At(icon, Dock.Left));
        var label = Ui.Text(name, 12, Ui.Ink);
        label.Width = 62;
        line.Children.Add(Ui.At(label, Dock.Left));
        var value = Ui.Text(Size(bytes), 12, Ui.Ink);
        value.Width = 70;
        value.TextAlignment = TextAlignment.Right;
        line.Children.Add(Ui.At(value, Dock.Right));
        line.Children.Add(Bar(all == 0 ? 0 : (double)bytes / all, Ui.Muted));
        return line;
    }

    static FrameworkElement Bar(double share, Brush color)
    {
        share = Math.Max(0, Math.Min(1, share));
        var grid = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
        var track = new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(3) };
        Grid.SetColumnSpan(track, 2);
        grid.Children.Add(track);
        if (share > 0) grid.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(3) });
        return grid;
    }

    bool choosing; // the list of day, week and month is down

    // an optional data cap for a day, a week or a month, counted over all connections
    UIElement Limit(int length, int elapsed)
    {
        int limit = getLimit();
        var period = Limits.AllPeriod();
        int step = period == Period.Day ? 1 : period == Period.Week ? 5 : 10;
        var v = Days(month, "All");
        long inMonth = Sum(v, 0, length) + Sum(v, 1, length);
        // a day or a week can only be shown for the one that runs now
        bool known = period == Period.Month || IsCurrent;
        long used = period == Period.Month ? inMonth : known ? Since(Periods.First(period, DateTime.Today)) : 0;

        var picker = new PeriodPicker(period, "The limit counts by", choosing,
            delegate(Period chosen) { Limits.SetAllPeriod(chosen); Build(); }, delegate(bool open) { choosing = open; });
        picker.Button.Margin = new Thickness(0, 0, 8, 0);
        var head = new DockPanel();
        head.Children.Add(Ui.At(picker.Button, Dock.Left));
        if (limit > 0)
        {
            head.Children.Add(Ui.At(Small("Off", delegate { setLimit(0); Build(); }), Dock.Right));
            head.Children.Add(Ui.At(Small("+", delegate { setLimit(limit + step); Build(); }), Dock.Right));
            head.Children.Add(Ui.At(Small("\u2212", delegate { setLimit(Math.Max(step, limit - step)); Build(); }), Dock.Right));
            head.Children.Add(Ui.Strong("limit: " + limit + " GB", 12));
        }
        else
        {
            double days = period == Period.Day ? 1 : period == Period.Week ? 7 : length;
            int suggestion = (int)Math.Max(step, Math.Ceiling(inMonth / GB / elapsed * days / step) * step);
            head.Children.Add(Ui.At(Small("Set a limit", delegate { setLimit(suggestion); Build(); }), Dock.Right));
            head.Children.Add(Ui.Text("No data limit", 12, Ui.Muted));
        }

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(picker.List);
        if (limit > 0 && known)
        {
            double share = used / GB / limit;
            Brush color = share >= 1 ? Ui.Critical : share >= 0.8 ? Ui.Warning : Ui.Download;
            var bar = Bar(share, color);
            bar.Margin = new Thickness(0, 6, 0, 4);
            stack.Children.Add(bar);
            string left = share >= 1 ? "\u26A0 Over the limit by " + Size(used - limit * GB) : (share >= 0.8 ? "\u26A0 " : "") + Size(limit * GB - used) + " left";
            string state = (share * 100).ToString("0", Ui.En) + "% used" + (period == Period.Month ? "" : " " + Periods.This(period)) + "  \u00B7  " + left;
            if (period == Period.Month && IsCurrent && share < 1 && used / GB / elapsed * length > limit) state += "  \u00B7  on course to pass it";
            stack.Children.Add(Ui.Text(state, 11, share >= 0.8 ? color : Ui.Muted));
        }
        return new Border { BorderBrush = Ui.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = stack };
    }

    // everything moved from that day on
    long Since(DateTime first)
    {
        string from = first.ToString("yyyy-MM-dd", Ui.En);
        long total = 0;
        foreach (var pair in usage)
            if (string.CompareOrdinal(pair.Key, from) >= 0) total += pair.Value[0] + pair.Value[1];
        return total;
    }

    // the apps with a limit of their own, and how far each has come this month
    UIElement AppLimitList()
    {
        var limits = Limits.Apps();
        var stack = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (limits.Count == 0)
        {
            stack.Children.Add(Ui.Text("For a limit on one app, click the pill and open the app.", 11, Ui.Muted));
            return stack;
        }
        stack.Children.Add(Ui.Strong("App limits", 12));
        var lines = new StackPanel();
        var figures = new Dictionary<string, TextBlock>();
        foreach (var pair in limits)
        {
            string app = pair.Key;
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var off = Small("Off", delegate { Limits.SetApp(app, 0); Build(); });
            AutomationProperties.SetName(off, "Turn off the limit of " + app);
            line.Children.Add(Ui.At(off, Dock.Right));
            var figure = figures[app] = Ui.Text("of " + Limits.Gigabytes(pair.Value.Megabytes) + " GB " + Periods.This(pair.Value.Period), 11, Ui.Muted);
            figure.Margin = new Thickness(10, 0, 4, 0);
            line.Children.Add(Ui.At(figure, Dock.Right));
            var name = Ui.Text(app, 12, Ui.Ink);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(name);
            lines.Children.Add(line);
        }
        stack.Children.Add(new ScrollViewer { Content = lines, MaxHeight = 112, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var asked = new List<Period>();
        foreach (var pair in limits) if (!asked.Contains(pair.Value.Period)) asked.Add(pair.Value.Period);
        foreach (var each in asked)
        {
            var period = each;
            AppFigures.Ask(Dispatcher, period, delegate(Dictionary<string, long> found)
            {
                if (found == null) return; // the limits stand, without what was used
                foreach (var pair in limits)
                {
                    if (pair.Value.Period != period) continue;
                    long used;
                    found.TryGetValue(pair.Key, out used);
                    bool over = used >= pair.Value.Megabytes * (Limits.GB / 1024);
                    figures[pair.Key].Text = (over ? "\u26A0 " : "") + Store.Size(used) + " of " + Limits.Gigabytes(pair.Value.Megabytes) + " GB " + Periods.This(period);
                    figures[pair.Key].Foreground = over ? Ui.Warning : Ui.Muted;
                }
            });
        }
        return stack;
    }

    static Border Small(string text, Action run)
    {
        var button = Ui.Button(Ui.Text(text, 11, Ui.Ink), run, Ui.Raised);
        button.Padding = new Thickness(9, 2, 9, 3);
        button.Margin = new Thickness(4, 0, 0, 0);
        return button;
    }

    UIElement Footer()
    {
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (exported == null) foot.Children.Add(Ui.At(Small("Export month (CSV)", Export), Dock.Right));
        else foot.Children.Add(Ui.At(Small("Show file", delegate { Process.Start("explorer.exe", "/select,\"" + exported + "\""); }), Dock.Right));
        foot.Children.Add(Ui.Text(exported == null ? "History since " + FirstMonth.ToString("MMM yyyy", Ui.En) : "Saved to Documents\\NetSpeedPill", 11, Ui.Muted));
        return foot;
    }

    void Export()
    {
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NetSpeedPill");
            Directory.CreateDirectory(folder);
            string prefix = month.ToString("yyyy-MM", Ui.En);
            string file = Path.Combine(folder, "usage-" + prefix + ".csv");
            var lines = new List<string> { "date,adapter,downloaded_bytes,uploaded_bytes" };
            foreach (var pair in usage)
                if (pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                    lines.Add(pair.Key.Replace('|', ',') + "," + pair.Value[0] + "," + pair.Value[1]);
            File.WriteAllLines(file, lines);
            exported = file;
        }
        catch (IOException) { exported = null; }
        catch (UnauthorizedAccessException) { exported = null; }
        Build();
    }

    public const string ThinScrollBar =
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
        "<Setter Property='Width' Value='5'/><Setter Property='MinWidth' Value='5'/>" +
        "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
        "<Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template>" +
        "<ControlTemplate TargetType='Thumb'><Border CornerRadius='2.5' Background='#55FFFFFF'/></ControlTemplate>" +
        "</Thumb.Template></Thumb></Track.Thumb></Track>" +
        "</ControlTemplate></Setter.Value></Setter></Style>";
}
