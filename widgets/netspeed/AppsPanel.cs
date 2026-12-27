// "Who is using my internet?": the panel behind a click on the speed pill, and the card shown while pointing at it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

class AppsPanel : Popup
{
    public const double Quiet = 1250;   // bytes per second, 0.01 Mb/s: less than this is only keeping in touch
    const double Notable = 12500;       // 0.1 Mb/s in all: below it there is nobody to point at
    const double ListHeight = 336;

    // one line of the list; it is kept and only its figures change, so nothing flickers under the pointer
    class Row
    {
        public AppUse Use;
        public Border Root, Detail, End;
        public TextBlock Value, Down, Up, Turn, EndText, Note, Lately;
        public StackPanel Parts;
        public DispatcherTimer Asked; // runs while End waits to be pressed again
        public DateTime Pressed;
        public bool Ending, Gone;
        public ColumnDefinition DownShare, UpShare, Rest;
    }

    readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
    readonly StackPanel list = new StackPanel();
    readonly Border hero = new Border { Height = 64, Margin = new Thickness(0, 12, 0, 0) };
    readonly Border tabs = new Border();
    readonly TextBlock caption = Ui.Text("", 11, Ui.Muted), total = Ui.Text("", 11, Ui.Muted), rest = Ui.Text("", 11, Ui.Muted);
    readonly Grid area;
    string open; // the app whose details are shown

    volatile bool today, closed;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    AppList now, day;
    bool dayComplete;

    // The apps of "Right now". One that was online stays in the list while the panel is open, as idle, in its place:
    // it is no use to see an app for a second and then lose it.
    readonly Dictionary<string, AppUse> met = new Dictionary<string, AppUse>();
    List<string> places = new List<string>();
    readonly Dictionary<string, DateTime> ended = new Dictionary<string, DateTime>();
    readonly ManualResetEvent first = new ManualResetEvent(false);
    AppList firstList;

    public AppsPanel(IntPtr anchor) : base(anchor, 402)
    {
        Title = "NetSpeedPill - apps";
        var page = new StackPanel { Margin = new Thickness(20, 14, 20, 14) };

        var head = new DockPanel();
        head.Children.Add(Ui.At(Ui.Button(Ui.Glyph("\uE8BB", 10, Ui.Ink), Dismiss, Brushes.Transparent), Dock.Right));
        head.Children.Add(Ui.Strong("Apps using the internet", 17));
        page.Children.Add(head);
        page.Children.Add(tabs);
        page.Children.Add(hero);

        var line = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        line.Children.Add(Ui.At(total, Dock.Right));
        line.Children.Add(caption);
        page.Children.Add(line);

        rest.TextWrapping = TextWrapping.Wrap;
        rest.Margin = new Thickness(8, 8, 8, 4);
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.Resources[typeof(ScrollBar)] = XamlReader.Parse(UsagePanel.ThinScrollBar);
        // a fixed height, so the window does not move while apps come and go
        area = new Grid { Height = ListHeight, Margin = new Thickness(-8, 0, -8, 0), Background = Brushes.Transparent };
        area.Children.Add(scroll);
        page.Children.Add(area);

        var foot = new DockPanel();
        var manager = Ui.Button(Ui.Text("Open", 11, Ui.Ink), delegate { Start("taskmgr.exe", null); }, Ui.Raised);
        manager.Padding = new Thickness(9, 3, 9, 4);
        foot.Children.Add(Ui.At(manager, Dock.Right));
        foot.Children.Add(Ui.Text("Some apps can only be ended in Task Manager", 11, Ui.Muted));
        page.Children.Add(new Border { BorderBrush = Ui.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = foot });

        Frame.Child = page;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.OriginalSource is TextBox) return; // the arrow keys move in the number being typed
            if (e.Key == Key.Left && today) Pick(false);
            if (e.Key == Key.Right && !today) Pick(true);
        };
        Closed += delegate { closed = true; wake.Set(); };
        Tabs();
        Draw();
    }

    // ---- readings, on a thread of their own ----

    public void Watch()
    {
        new Thread(Work) { IsBackground = true, Name = "apps" }.Start();
    }

    // The first question can be on its way before there is a panel, or even WPF.
    static Thread early;
    static AppMeter earlyMeter;
    static AppList earlyList;

    public static void AskEarly()
    {
        early = new Thread(delegate() { earlyMeter = new AppMeter(); earlyList = earlyMeter.Read(); }) { IsBackground = true };
        early.Start();
    }

    void Work()
    {
        AppMeter meter;
        AppList asked = null;
        if (early != null) { early.Join(); meter = earlyMeter; asked = earlyList; early = null; }
        else meter = new AppMeter();
        var whole = new DayMeter();
        double dayRead = -100;
        var clock = Stopwatch.StartNew();
        int count = 0;
        while (!closed)
        {
            // the speeds are kept up while the other list is shown, so they are there on the way back
            var live = asked ?? meter.Read();
            asked = null;
            if (count == 0) { firstList = live; first.Set(); }
            else Deliver(live, null, false);
            if (today && clock.Elapsed.TotalSeconds - dayRead > 5)
            {
                dayRead = clock.Elapsed.TotalSeconds;
                Deliver(null, whole.Read(), whole.Complete);
                if (!whole.Complete)
                {
                    whole.ReadOthers(delegate { return closed || !today; });
                    if (whole.Complete) Deliver(null, whole.Read(), true);
                }
            }
            // the first speeds come soon, after that every two seconds
            wake.WaitOne(count++ == 0 ? 1200 : 2000);
        }
    }

    // the window opens with the list in it, as long as that does not hold it up
    public void Ready()
    {
        if (first.WaitOne(300)) Show(firstList, null, false);
        else ThreadPool.QueueUserWorkItem(delegate { first.WaitOne(); Deliver(firstList, null, false); });
    }

    void Deliver(AppList live, AppList sum, bool complete)
    {
        if (closed) return;
        Dispatcher.BeginInvoke(new Action(delegate { Show(live, sum, complete); }));
    }

    public void Show(AppList live, AppList sum, bool complete)
    {
        if (live != null) { now = live; Remember(live); }
        if (sum != null) { day = sum; dayComplete = complete; }
        if ((live != null && !today) || (sum != null && today)) Draw();
    }

    void Remember(AppList live)
    {
        var fresh = new HashSet<string>();
        foreach (var use in live.Apps)
        {
            if (use.Total <= 0 && use.Speed <= 0) continue;
            DateTime when;
            if (ended.TryGetValue(use.App.Name, out when))
            {
                // what Windows still counts for it is from before, unless it goes on
                if ((DateTime.UtcNow - when).TotalSeconds < 8 || use.Speed < Quiet) continue;
                ended.Remove(use.App.Name);
            }
            met[use.App.Name] = use;
            fresh.Add(use.App.Name);
        }
        foreach (var use in met.Values)
            if (!fresh.Contains(use.App.Name)) use.Down = use.Up = use.Weight = 0;
    }

    // the busy ones by speed; the idle ones do not change places among themselves
    List<AppUse> Ordered()
    {
        var all = new List<AppUse>(met.Values);
        all.Sort(delegate(AppUse a, AppUse b)
        {
            int c = (b.Weight < Quiet ? 0 : b.Weight).CompareTo(a.Weight < Quiet ? 0 : a.Weight);
            if (c != 0) return c;
            int i = places.IndexOf(a.App.Name), j = places.IndexOf(b.App.Name);
            if (i != j) return i < 0 ? 1 : j < 0 ? -1 : i.CompareTo(j);
            c = b.Total.CompareTo(a.Total);
            return c != 0 ? c : string.CompareOrdinal(a.App.Name, b.App.Name);
        });
        places = all.ConvertAll<string>(delegate(AppUse use) { return use.App.Name; });
        return all;
    }

    public void Pick(bool wholeDay)
    {
        if (today == wholeDay) return;
        today = wholeDay;
        rows.Clear();
        open = null;
        Tabs();
        Draw();
        wake.Set();
    }

    // ---- drawing ----

    void Tabs()
    {
        var choices = new List<UIElement>();
        foreach (bool which in new[] { false, true })
        {
            bool pick = which;
            var text = Ui.Text(pick ? "Today" : "Right now", 12, today == pick ? Ui.Ink : Ui.Muted);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            choices.Add(Ui.Button(text, delegate { Pick(pick); }, today == pick ? Ui.Selected : Brushes.Transparent));
        }
        tabs.Child = new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Margin = new Thickness(0, 10, 0, 0), Child = Ui.Columns(choices.ToArray()) };
    }

    static double Amount(AppUse use, bool speeds) { return speeds ? use.Speed : use.Total; }

    void Draw()
    {
        var shown = today ? day : now;
        if (shown == null || shown.Failed || (shown.Offline && !today))
        {
            list.Children.Clear();
            rows.Clear();
            caption.Text = total.Text = "";
            if (shown == null) hero.Child = Headline(Tile("\uE895", 40), "Looking\u2026", today ? "Adding up today's data" : "Asking Windows who is online");
            else if (shown.Failed) hero.Child = Headline(Tile("\uE783", 40), "Not available", "Windows did not say which apps use the internet");
            else hero.Child = Headline(Tile("\uF384", 40), "Offline", "This PC has no internet connection now");
            return;
        }

        bool speeds = shown.Live; // otherwise amounts: of today, or of the last minute until there are speeds
        double all = 0;
        foreach (var use in shown.Apps) all += Amount(use, speeds);
        Headline(shown, speeds, all);

        var busy = new List<AppUse>();
        var calm = new List<string>();
        if (!today) busy = Ordered();
        else foreach (var use in shown.Apps)
        {
            if (use.Total >= 100 * 1024 || use.App.Name == open) busy.Add(use);
            else if (use.Total > 0) calm.Add(use.App.Name);
        }
        caption.Text = today ? (dayComplete ? "Since midnight, counted by Windows" : "Since midnight \u00B7 adding other networks\u2026") : speeds ? "Live speed" : "In the last minute";
        total.Inlines.Clear();
        Flow(total, speeds ? Mega(shown.Down) : Store.Size(shown.Received), speeds ? Mega(shown.Up) + " Mb/s" : Store.Size(shown.Sent));
        Arrange(busy, speeds);

        rest.Text = calm.Count == 0 ? "" : (busy.Count == 0 ? "" : "+ ") + calm.Count + (calm.Count == 1 ? " app" : " apps") + " with very little: " + Names(calm);
        list.Children.Remove(rest);
        if (calm.Count > 0) list.Children.Add(rest);
    }

    static string Names(List<string> names)
    {
        int some = Math.Min(4, names.Count);
        string text = string.Join(", ", names.GetRange(0, some).ToArray());
        return names.Count > some ? text + " and " + (names.Count - some) + " more" : text;
    }

    // the answer in a sentence
    void Headline(AppList shown, bool speeds, double all)
    {
        AppUse most = null;
        foreach (var use in shown.Apps) if (most == null || Amount(use, speeds) > Amount(most, speeds)) most = use;
        if (most == null || all <= 0 || (speeds && all < Notable))
        {
            hero.Child = Headline(Tile("\uE73E", 40), "All quiet", today ? "Nothing has used the internet today" : "No app is using much internet right now");
            return;
        }
        double share = Amount(most, speeds) / all * 100;
        string part = share >= 99.5 ? "nearly all" : share < 1 ? "under 1%" : share.ToString("0", Ui.En) + "%";
        string words = speeds ? "is taking " + part + " of your internet right now" : today ? "used " + part + " of today's " + Store.Size(all) : "used " + part + " of the last minute's " + Store.Size(all);
        hero.Child = Headline(Picture(most.App, 40), most.App.Name, words);
    }

    static UIElement Headline(FrameworkElement picture, string title, string words)
    {
        var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        picture.Margin = new Thickness(0, 0, 14, 0);
        line.Children.Add(Ui.At(picture, Dock.Left));
        var name = Ui.Strong(title, 20);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(name);
        stack.Children.Add(Ui.Text(words, 12, Ui.Muted));
        line.Children.Add(stack);
        return line;
    }

    // Puts the lines in order. While the pointer is over them or one is open they keep their places, so that a click
    // never lands on an app that has just moved there.
    void Arrange(List<AppUse> busy, bool speeds)
    {
        bool hold = area.IsMouseOver || open != null;
        double top = 1;
        var wanted = new HashSet<string>();
        foreach (var use in busy) { top = Math.Max(top, Amount(use, speeds)); wanted.Add(use.App.Name); }
        foreach (var name in new List<string>(rows.Keys))
            if (!wanted.Contains(name)) { list.Children.Remove(rows[name].Root); rows.Remove(name); }
        list.Children.Remove(rest);
        if (list.Children.Count != rows.Count) { list.Children.Clear(); rows.Clear(); } // the other list was shown before

        for (int i = 0; i < busy.Count; i++)
        {
            var use = busy[i];
            Row row;
            if (!rows.TryGetValue(use.App.Name, out row))
            {
                rows[use.App.Name] = row = Line(use.App);
                list.Children.Insert(hold ? list.Children.Count : Math.Min(i, list.Children.Count), row.Root);
            }
            else if (!hold && list.Children.IndexOf(row.Root) != i)
            {
                list.Children.Remove(row.Root);
                list.Children.Insert(i, row.Root);
            }
            row.Use = use;
            if (row.Gone) continue;
            bool idle = !today && use.Speed < Quiet;
            row.Value.Text = !idle ? speeds ? Store.Speed(use.Speed) : Store.Size(use.Total) : speeds ? "Idle" : "\u2026";
            row.Value.Foreground = idle ? Ui.Muted : Ui.Ink;
            row.Parts.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
            row.Lately.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
            row.Lately.Text = Store.Size(use.Total) + " lately";
            // the day's list also has apps that are long closed
            row.End.Visibility = AppEnd.Offered(use) && (!today || met.ContainsKey(use.App.Name)) ? Visibility.Visible : Visibility.Hidden;
            row.Down.Text = speeds ? Mega(use.Down) : Store.Size(use.Received);
            row.Up.Text = speeds ? Mega(use.Up) : Store.Size(use.Sent);
            double down = idle ? 0 : (speeds ? use.Down : use.Received) / top, up = idle ? 0 : (speeds ? use.Up : use.Sent) / top;
            row.DownShare.Width = new GridLength(down, GridUnitType.Star);
            row.UpShare.Width = new GridLength(up, GridUnitType.Star);
            row.Rest.Width = new GridLength(Math.Max(0, 1 - down - up), GridUnitType.Star);
        }
    }

    static string Mega(double bytesPerSecond) { return Store.Speed(bytesPerSecond).Replace(" Mb/s", ""); }

    static void Flow(TextBlock text, string down, string up)
    {
        text.Inlines.Add(new Run("\u2193 ") { Foreground = Ui.Download });
        text.Inlines.Add(new Run(down + "   "));
        text.Inlines.Add(new Run("\u2191 ") { Foreground = Ui.Upload });
        text.Inlines.Add(new Run(up));
    }

    Row Line(AppInfo app)
    {
        var row = new Row();
        var line = new DockPanel();
        var picture = Picture(app, 28);
        picture.Margin = new Thickness(0, 0, 11, 0);
        line.Children.Add(Ui.At(picture, Dock.Left));

        row.Turn = Ui.Glyph("\uE70D", 9, Ui.Muted);
        row.Turn.Margin = new Thickness(10, 0, 0, 0);
        line.Children.Add(Ui.At(row.Turn, Dock.Right));

        row.EndText = Ui.Text("End", 11, Ui.Ink);
        row.EndText.HorizontalAlignment = HorizontalAlignment.Center;
        row.End = Ui.Button(row.EndText, delegate { PressEnd(row); }, Ui.Selected);
        row.End.MouseEnter += delegate { row.End.Background = row.Asked != null ? Danger : Pointed; };
        row.End.MouseLeave += delegate { if (row.Asked != null) row.End.Background = Danger; };
        row.End.Width = 52;
        row.End.Padding = new Thickness(0, 4, 0, 5);
        row.End.Margin = new Thickness(12, 0, 0, 0);
        row.End.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(Ui.At(row.End, Dock.Right));

        row.Value = Ui.Strong("", 13);
        row.Value.HorizontalAlignment = HorizontalAlignment.Right;
        row.Down = Ui.Text("", 11, Ui.Muted);
        row.Up = Ui.Text("", 11, Ui.Muted);
        var parts = row.Parts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        parts.Children.Add(Ui.Text("\u2193 ", 11, Ui.Download));
        parts.Children.Add(row.Down);
        parts.Children.Add(Ui.Text("   \u2191 ", 11, Ui.Upload));
        parts.Children.Add(row.Up);
        var figures = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        figures.Children.Add(row.Value);
        figures.Children.Add(parts);
        row.Lately = Ui.Text("", 11, Ui.Muted);
        row.Lately.HorizontalAlignment = HorizontalAlignment.Right;
        figures.Children.Add(row.Lately);
        line.Children.Add(Ui.At(figures, Dock.Right));

        var name = Ui.Text(app.Name, 13, Ui.Ink);
        var maker = Ui.Text(app.Maker ?? app.About ?? "Maker not given", 11, Ui.Muted);
        name.TextTrimming = maker.TextTrimming = TextTrimming.CharacterEllipsis;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(maker);
        line.Children.Add(words);

        // how much of the busiest app's amount this is, split into what came down and what went up
        var bar = new Grid { Height = 3, Margin = new Thickness(39, 6, 0, 0), SnapsToDevicePixels = true };
        bar.ColumnDefinitions.Add(row.DownShare = new ColumnDefinition());
        bar.ColumnDefinitions.Add(row.UpShare = new ColumnDefinition());
        bar.ColumnDefinitions.Add(row.Rest = new ColumnDefinition());
        var track = new Border { Background = Ui.Raised, CornerRadius = new CornerRadius(1.5) };
        Grid.SetColumnSpan(track, 3);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = Ui.Download, CornerRadius = new CornerRadius(1.5) });
        var sent = new Border { Background = Ui.Upload, CornerRadius = new CornerRadius(1.5) };
        Grid.SetColumn(sent, 1);
        bar.Children.Add(sent);

        row.Detail = new Border { Visibility = Visibility.Collapsed };
        var stack = new StackPanel();
        stack.Children.Add(line);
        stack.Children.Add(bar);
        row.Note = Ui.Text("", 11, Ui.Muted);
        row.Note.TextWrapping = TextWrapping.Wrap;
        row.Note.Margin = new Thickness(39, 6, 0, 0);
        row.Note.Visibility = Visibility.Collapsed;
        stack.Children.Add(row.Note);
        stack.Children.Add(row.Detail);
        row.Root = new Border { Child = stack, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 7, 8, 7), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.Root.MouseEnter += delegate { if (open != app.Name) row.Root.Background = Ui.Hover; };
        row.Root.MouseLeave += delegate { if (open != app.Name) row.Root.Background = Brushes.Transparent; };
        row.Root.MouseLeftButtonUp += delegate { Turn(app.Name); };
        return row;
    }

    // opens an app's details, or closes them; one at a time
    public void Turn(string name)
    {
        string before = open;
        open = before == name ? null : name;
        Row row;
        if (before != null && rows.TryGetValue(before, out row))
        {
            row.Detail.Visibility = Visibility.Collapsed;
            row.Turn.Text = "\uE70D";
            row.Root.Background = row.Root.IsMouseOver ? Ui.Hover : Brushes.Transparent;
        }
        if (open == null || !rows.TryGetValue(open, out row)) return;
        row.Detail.Child = Details(row.Use); // anew each time, so that the figure of the month is not an old one
        row.Detail.Visibility = Visibility.Visible;
        row.Turn.Text = "\uE70E";
        row.Root.Background = Ui.Raised;
        row.Root.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(row.Root.BringIntoView));
    }

    // ---- ending an app ----

    static readonly Brush Danger = Ui.Frozen("#C93B3D"), Pointed = Ui.Frozen("#4C4C53");

    static void Say(Row row, string words)
    {
        row.Note.Text = words ?? "";
        row.Note.Visibility = words == null ? Visibility.Collapsed : Visibility.Visible;
    }

    static void Rest(Row row)
    {
        if (row.Asked != null) row.Asked.Stop();
        row.Asked = null;
        row.EndText.Text = "End";
        row.End.Background = row.End.IsMouseOver ? Pointed : Ui.Selected;
        Say(row, null);
    }

    // the first press asks, the second one ends it
    void PressEnd(Row row)
    {
        if (row.Ending || (DateTime.UtcNow - row.Pressed).TotalMilliseconds < 400) return; // a double click is not a yes
        row.Pressed = DateTime.UtcNow;
        if (row.Asked == null)
        {
            row.EndText.Text = "Sure?";
            row.End.Background = Danger;
            Say(row, "Press again to end it. Unsaved work in it is lost.");
            row.Asked = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            row.Asked.Tick += delegate { Rest(row); };
            row.Asked.Start();
            return;
        }
        Rest(row);
        row.Ending = true;
        row.EndText.Text = "Ending\u2026";
        var use = row.Use;
        ThreadPool.QueueUserWorkItem(delegate
        {
            EndResult result;
            try { result = AppEnd.End(use); }
            catch (Exception e) { Store.Log(e); result = EndResult.Refused; }
            if (!closed) Dispatcher.BeginInvoke(new Action(delegate { Ended(row, use, result); }));
        });
    }

    void Ended(Row row, AppUse use, EndResult result)
    {
        row.Ending = false;
        Rest(row);
        if (result == EndResult.Refused) Say(row, "Windows did not allow it: this one runs as a service or with administrator rights. Task Manager may be able to end it.");
        else if (result == EndResult.Back) Say(row, "It was ended, but something started it again right away.");
        else
        {
            ended[use.App.Name] = DateTime.UtcNow;
            row.End.Visibility = Visibility.Hidden;
            if (today) { met.Remove(use.App.Name); Say(row, result == EndResult.Ended ? "Ended." : "It is not running any more."); return; }
            // it says so and fades before the others move up
            row.Gone = true;
            row.Root.IsHitTestVisible = false;
            row.Value.Text = result == EndResult.Ended ? "Ended" : "Closed";
            row.Value.Foreground = Ui.Muted;
            row.Parts.Visibility = row.Lately.Visibility = Visibility.Collapsed;
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(700) };
            fade.Completed += delegate
            {
                if (open == use.App.Name) open = null;
                met.Remove(use.App.Name);
                Row same;
                if (rows.TryGetValue(use.App.Name, out same) && same == row) { list.Children.Remove(row.Root); rows.Remove(use.App.Name); }
                Draw();
            };
            row.Root.BeginAnimation(OpacityProperty, fade);
        }
    }

    static UIElement Details(AppUse use)
    {
        var app = use.App;
        var stack = new StackPanel { Margin = new Thickness(39, 8, 0, 2) };
        if (app.About != null)
        {
            var about = Ui.Text(app.About, 12, Ui.Ink);
            about.TextWrapping = TextWrapping.Wrap;
            about.Margin = new Thickness(0, 0, 0, 3);
            stack.Children.Add(about);
        }
        if (app.Path != null)
        {
            var path = Ui.Text(app.Path, 11, Ui.Muted);
            path.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(path);
        }
        if (!app.Lost && !AppEnd.Offered(use))
        {
            var why = Ui.Text("Windows or your protection needs it, so it has no End button.", 11, Ui.Muted);
            why.TextWrapping = TextWrapping.Wrap;
            why.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(why);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        // Windows keeps the folder of Store apps closed, so there is nothing to show for those
        bool program = app.Path != null && app.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (program && !app.Lost && app.Path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0)
            buttons.Children.Add(Small("Show in folder", delegate { Start("explorer.exe", "/select,\"" + app.Path + "\""); }));
        string file = program ? " " + Path.GetFileName(app.Path) : "";
        buttons.Children.Add(Small("Look it up online", delegate { Start("https://www.google.com/search?q=" + Uri.EscapeDataString("what is " + app.Name + file + " windows"), null); }));
        stack.Children.Add(buttons);
        stack.Children.Add(LimitOf(app.Name));
        return stack;
    }

    // The limit of one app, by the day, the week or the month. A card comes up beside the pill when it is passed.
    static UIElement LimitOf(string app)
    {
        AppLimit kept;
        Limits.Apps().TryGetValue(app, out kept);
        int set = kept == null ? 0 : kept.Megabytes;
        var period = kept == null ? Period.Month : kept.Period;
        var box = new TextBox { Text = set > 0 ? Limits.Gigabytes(set) : "", Width = 64, Height = 28, Padding = new Thickness(8, 0, 6, 0), MaxLength = 8, Margin = new Thickness(8, 0, 6, 0) };
        box.Style = (Style)XamlReader.Parse(PrayerPanel.DarkTextBox);
        AutomationProperties.SetName(box, "Data limit of " + app + " in GB, empty for none");
        var used = Ui.Text("", 11, Ui.Muted);
        used.TextWrapping = TextWrapping.Wrap;
        var answer = Ui.Text("", 11, Ui.Muted);
        used.Margin = new Thickness(0, 6, 0, 0);
        answer.Margin = new Thickness(0, 2, 0, 0);
        answer.Visibility = Visibility.Collapsed;
        answer.TextWrapping = TextWrapping.Wrap;

        long? bytes = null;
        Action figure = delegate
        {
            if (bytes == null) return;
            bool over = set > 0 && bytes >= set * (Limits.GB / 1024);
            used.Text = (over ? "\u26A0 " : "") + Store.Size(bytes.Value) + (set > 0 ? " of " + Limits.Gigabytes(set) + " GB" : "") + " " + Periods.This(period);
            used.Foreground = over ? Ui.Warning : Ui.Muted;
        };
        var all = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Cursor = Cursors.Arrow };
        Action count = delegate
        {
            var asked = period;
            bytes = null;
            used.Foreground = Ui.Muted;
            used.Text = "Counting " + Periods.This(asked) + ". The first time takes a moment\u2026";
            AppFigures.Ask(all.Dispatcher, asked, delegate(Dictionary<string, long> found)
            {
                if (asked != period) return; // another one was chosen meanwhile
                if (found == null) { used.Text = "Windows did not say what it used " + Periods.This(asked) + "."; return; }
                long got;
                found.TryGetValue(app, out got);
                bytes = got;
                figure();
            });
        };
        Action save = delegate
        {
            int mb = Limits.Megabytes(box.Text);
            bool saved = mb >= 0 && Limits.SetApp(app, mb, period);
            if (saved)
            {
                set = mb;
                box.Text = mb > 0 ? Limits.Gigabytes(mb) : "";
                figure();
            }
            answer.Text = mb < 0 ? "Type a number of GB, such as 5 or 0.5." : !saved ? "It could not be saved. Try again."
                : mb == 0 ? "No limit for this app." : "Saved. A card comes up when it is passed.";
            answer.Visibility = Visibility.Visible;
        };
        box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; save(); } };

        // a limit that is there already moves with the choice; else it is kept for Save
        var picker = new PeriodPicker(period, "The limit of " + app + " counts by", false, delegate(Period chosen)
        {
            period = chosen;
            if (set > 0 && Limits.SetApp(app, set, period)) { answer.Text = "Saved. A card comes up when it is passed."; answer.Visibility = Visibility.Visible; }
            count();
        }, delegate { });

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        picker.Button.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(picker.Button);
        var word = Ui.Text("limit", 12, Ui.Ink);
        word.Margin = new Thickness(8, 0, 0, 0);
        line.Children.Add(word);
        line.Children.Add(box);
        line.Children.Add(Ui.Text("GB", 12, Ui.Muted));
        var button = Small("Save", save);
        button.Margin = new Thickness(10, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(button);

        all.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; }; // a click in here does not close the app
        all.Children.Add(line);
        all.Children.Add(picker.List);
        all.Children.Add(used);
        all.Children.Add(answer);
        count();
        return all;
    }

    static Border Small(string text, Action run)
    {
        var button = Ui.Button(Ui.Text(text, 11, Ui.Ink), run, Ui.Selected);
        button.Padding = new Thickness(9, 3, 9, 4);
        button.Margin = new Thickness(0, 0, 6, 0);
        return button;
    }

    static void Start(string what, string with)
    {
        try { using (Process.Start(what, with ?? "")) { } }
        catch (Exception e) { Store.Log(e); } // also when the user says no to Windows' question
    }

    // ---- icons ----

    static readonly Dictionary<AppInfo, ImageSource> pictures = new Dictionary<AppInfo, ImageSource>();

    static FrameworkElement Picture(AppInfo app, double size)
    {
        if (app.Icon == null) return Tile(app.Glyph ?? app.Name.Substring(0, 1).ToUpperInvariant(), size);
        ImageSource source;
        if (!pictures.TryGetValue(app, out source))
        {
            var bytes = new MemoryStream();
            app.Icon.Save(bytes, ImageFormat.Png);
            bytes.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = bytes;
            image.EndInit();
            image.Freeze();
            pictures[app] = source = image;
        }
        var picture = new Image { Source = source, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        return picture;
    }

    // for what has no icon of its own: a symbol or the first letter
    static FrameworkElement Tile(string sign, double size)
    {
        bool symbol = sign[0] >= '\uE000' && sign[0] <= '\uF8FF';
        var text = symbol ? Ui.Glyph(sign, size * 0.45, Ui.Ink) : Ui.Strong(sign, size * 0.46);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26), Background = Ui.Selected, Child = text, VerticalAlignment = VerticalAlignment.Center };
    }
}

// What the apps have used, for the panel: asked beside it, one at a time, and good for a minute.
static class AppFigures
{
    static readonly UseMeter[] meters = new UseMeter[3];
    static readonly Dictionary<string, long>[] last = new Dictionary<string, long>[3];
    static readonly DateTime[] read = new DateTime[3];
    static readonly List<Action<Dictionary<string, long>>>[] waiting = new List<Action<Dictionary<string, long>>>[3];
    static readonly object turn = new object();

    // "done" is told on the panel's own thread, with null when Windows did not answer
    public static void Ask(Dispatcher ui, Period period, Action<Dictionary<string, long>> done)
    {
        int i = (int)period;
        if (waiting[i] != null) { waiting[i].Add(done); return; }
        if ((DateTime.UtcNow - read[i]).TotalSeconds < 60) { done(last[i]); return; }
        waiting[i] = new List<Action<Dictionary<string, long>>> { done };
        var meter = meters[i] ?? (meters[i] = new UseMeter(period));
        ThreadPool.QueueUserWorkItem(delegate
        {
            Dictionary<string, long> found = null;
            try { lock (turn) found = meter.Read(); }
            catch (Exception e) { Store.Log(e); }
            ui.BeginInvoke(new Action(delegate
            {
                var told = waiting[i];
                waiting[i] = null;
                last[i] = found;
                read[i] = DateTime.UtcNow;
                foreach (var one in told) one(found);
            }));
        });
    }
}
