// The hub's window. At the top a picture of the taskbar with your pills on it; under it the open pill at the left, with the
// names of its pages, and the page itself at the right. Pages.cs has the pages, Layout.cs how they adapt, Look.cs the
// colours, Glass.cs the light behind it all, Theme.xaml the controls.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

partial class HubWindow : Window
{
    // a pill: its place on the bar at the top, and its line in the list of all pills while that is open
    class Row
    {
        public string Id, PartId, Word;
        public ListBoxItem Item;
        public Image Picture;
        public Border Mark;     // on the bar: something is wrong
        public StackPanel Dots; // one for each pill of its stack
        public List<Row> Mates; // those of its stack with itself, from its first dot to its last; null: it is alone
        public OnBar Window;    // on the taskbar, as last seen; null: it is not there
        public bool Lies;       // it is switched on and has a place there
        public bool On, Free, Ready, Wrong; // as last seen: switched on, not busy, an update waits, it needs somebody
        public CheckBox Switch; // in the list of all pills
        public TextBlock State;
        public Button Open;
        public Border Ring;     // around the switch, in the guide
        public DateTime Missing; // it runs since then, and has no place on the bar
    }

    enum Place { Pill, All, Hub, Report }

    readonly Hub hub;
    readonly List<Row> rows = new List<Row>();
    readonly ListBox list = new ListBox(), tabs = new ListBox();
    readonly StackPanel head = new StackPanel(), body = new StackPanel(), content = new StackPanel();
    readonly Grid all = new Grid(), main = new Grid(), cover = new Grid { Visibility = Visibility.Collapsed };
    readonly DockPanel title = new DockPanel(), who = new DockPanel();
    readonly Border bar = new Border(), left = new Border(), right = new Border();
    readonly Glass glass = new Glass();
    readonly ToggleButton allButton, hubButton, addButton;
    readonly Button grow;
    readonly TextBlock clock, firstHere;
    readonly ScrollViewer page;
    readonly ResourceDictionary onBar = new ResourceDictionary(); // what lies under a pill is always dark
    readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }, tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
    readonly Dictionary<string, BitmapSource> pictures = new Dictionary<string, BitmapSource>();
    Place at = Place.Pill;

    static HubWindow() { Wheel.Take(); }

    public HubWindow(Hub hub)
    {
        this.hub = hub;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")) Resources = (ResourceDictionary)XamlReader.Load(s);
        Resources["TabHigh"] = 37.0; // see Fold
        Colour(Look.OfAll);
        Title = "Pill Hub";
        MinWidth = 780;
        MinHeight = 540;
        Width = Math.Max(MinWidth, hub.Config.Width > 0 ? hub.Config.Width : 1180);
        Height = Math.Max(MinHeight, hub.Config.Height > 0 ? hub.Config.Height : 750);
        MaxHeight = Math.Max(MinHeight, SystemParameters.VirtualScreenHeight);
        if (Height > SystemParameters.WorkArea.Height) Height = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        AllowDrop = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
            Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        ShapeWindow();

        all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) });
        all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // the band of the guide
        all.RowDefinitions.Add(new RowDefinition());
        Grid.SetRowSpan(glass, 4);
        all.Children.Add(glass);

        // ---- the name, the two lists, and the window's own buttons ----
        BitmapFrame largest;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
        {
            var sizes = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            largest = sizes[0];
            foreach (var one in sizes) if (one.PixelWidth <= 48 && one.PixelWidth > largest.PixelWidth) largest = one;
        }
        var sign = new Image { Source = largest, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) };
        RenderOptions.SetBitmapScalingMode(sign, BitmapScalingMode.HighQuality);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 0) };
        brand.Children.Add(sign);
        brand.Children.Add(Large("Pill Hub", 15));
        var close = Caption("\uE8BB", "Close", Close);
        close.Tag = "close";
        grow = Caption("\uE922", "Maximize", delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
        allButton = Toggle("Top", delegate { Go(Place.All); });
        hubButton = Toggle("Top", delegate { Go(Place.Hub); });
        hubButton.Margin = new Thickness(4, 0, 12, 0);
        title.LastChildFill = false;
        title.Children.Add(To(brand, Dock.Left));
        title.Children.Add(To(close, Dock.Right));
        title.Children.Add(To(grow, Dock.Right));
        title.Children.Add(To(Caption("\uE921", "Minimize", delegate { WindowState = WindowState.Minimized; }), Dock.Right));
        title.Children.Add(To(hubButton, Dock.Right));
        title.Children.Add(To(allButton, Dock.Right));
        all.Children.Add(title);

        // ---- the picture of the taskbar ----
        Grid.SetRow(bar, 1);
        bar.Height = 66;
        bar.MaxWidth = Most;
        bar.SetResourceReference(Border.BackgroundProperty, "BarGlass");
        bar.SetResourceReference(Border.BorderBrushProperty, "GlassEdge");
        glass.Behind(bar);
        var onIt = new DockPanel { Margin = new Thickness(20, 0, 20, 0), Resources = onBar };
        var start = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 H8 V8 H0 Z M10,0 H18 V8 H10 Z M0,10 H8 V18 H0 Z M10,10 H18 V18 H10 Z"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
        start.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Ink");
        clock = Text("", 12.5, "Ink", false);
        clock.FontFamily = Numbers;
        clock.TextAlignment = TextAlignment.Right;
        clock.LineHeight = 17;
        clock.Margin = new Thickness(18, 0, 0, 0);
        onIt.Children.Add(To(start, Dock.Left));
        onIt.Children.Add(To(clock, Dock.Right));
        list.Style = tabs.Style = null;
        foreach (var one in new[] { list, tabs })
        {
            one.Background = Brushes.Transparent;
            one.BorderThickness = one.Padding = new Thickness(0);
            one.FocusVisualStyle = null;
            ScrollViewer.SetHorizontalScrollBarVisibility(one, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(one, ScrollBarVisibility.Disabled);
        }
        // only the lines: the frame of Windows takes two more, which Fold does not count (seen at 100% scaling)
        tabs.Template = new ControlTemplate(typeof(ListBox)) { VisualTree = new FrameworkElementFactory(typeof(ItemsPresenter)) };
        list.ItemsPanel = Across();
        AutomationProperties.SetName(list, "Pills on the taskbar");
        AutomationProperties.SetName(tabs, "Pages");
        addButton = Toggle("AddPill", delegate { Go(Place.All); });
        addButton.Content = "\uE710";
        addButton.ToolTip = "Add a pill";
        addButton.Margin = new Thickness(6, 0, 0, 0); // not at the frame of the open pill
        AutomationProperties.SetName(addButton, "Add a pill");
        firstHere = Text("Your first pill appears here", 14, "Ink", false);
        var empty = new Border { Child = firstHere, Height = 46, CornerRadius = new CornerRadius(23), BorderThickness = new Thickness(1), Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 0, 10, 0) };
        empty.SetResourceReference(Border.BorderBrushProperty, "Edge");
        var pills = new StackPanel { Orientation = Orientation.Horizontal };
        pills.Children.Add(empty);
        pills.Children.Add(list);
        pills.Children.Add(addButton);
        onIt.Children.Add(new Viewbox { Child = pills, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8) }); // many pills are drawn smaller
        bar.Child = onIt;
        MakeBand();
        all.Children.Add(bar);
        all.Children.Add(band);
        list.SelectionChanged += delegate { if (list.SelectedItem != null) { if (!Listed) { at = Place.Pill; tab = null; } Refresh(); } };

        // ---- the open pill, and the page ----
        Grid.SetRow(main, 3);
        main.MaxWidth = Most;
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(306) });
        main.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var pane in new[] { left, right })
        {
            pane.SetResourceReference(Border.BackgroundProperty, "Glass");
            pane.SetResourceReference(Border.BorderBrushProperty, "GlassEdge");
            glass.Behind(pane);
            main.Children.Add(pane);
        }
        left.Child = who;
        who.SizeChanged += delegate { Fold(); };
        tabs.SelectionChanged += delegate
        {
            var item = tabs.SelectedItem as ListBoxItem;
            if (item == null || fillingTabs) return;
            tab = (string)item.Tag;
            if (at == Place.Report) at = Place.Hub;
            RefreshPage();
        };
        content.Children.Add(head);
        content.Children.Add(body);
        page = Scroll(content);
        right.Child = page;
        Grid.SetColumn(right, 1);
        all.Children.Add(main);
        SizeChanged += delegate { Arrange(); };

        MakeCarry();
        Grid.SetRowSpan(rim, 4);
        all.Children.Add(rim);
        Grid.SetRowSpan(cover, 4);
        cover.Background = new SolidColorBrush(Color.FromArgb(150, 5, 8, 14));
        all.Children.Add(cover);
        Content = all;

        save.Tick += delegate { Flush(); };
        tick.Tick += delegate { Refresh(); }; // a pill can also be moved, locked or closed from its own menu
        tick.Start();
        Action changed = delegate { Dispatcher.BeginInvoke(new Action(Refresh)); };
        hub.Changed += changed;
        UserPreferenceChangedEventHandler desktop = delegate(object s, UserPreferenceChangedEventArgs e) { Dispatcher.BeginInvoke(new Action(delegate { Colour(lamp); })); };
        SystemEvents.UserPreferenceChanged += desktop;
        Closed += delegate
        {
            tick.Stop();
            hub.Changed -= changed;
            SystemEvents.UserPreferenceChanged -= desktop;
            Flush();
            Still();
            LeavePills(true);
            if (hub.Config.Width == (int)RestoreBounds.Width && hub.Config.Height == (int)RestoreBounds.Height || RestoreBounds.IsEmpty) return;
            hub.Config.Width = (int)RestoreBounds.Width;
            hub.Config.Height = (int)RestoreBounds.Height;
            hub.Do(hub.Config.Save);
        };
        StateChanged += delegate
        {
            // nothing to keep up while nobody can see it
            tick.IsEnabled = WindowState != WindowState.Minimized;
            if (tick.IsEnabled) Refresh();
            Outline();
            grow.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            AutomationProperties.SetName(grow, WindowState == WindowState.Maximized ? "Restore" : "Maximize");
        };
        Drop += delegate(object s, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length == 1) AskToAdd(files[0]);
        };
        PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && hand != null) { Cancel(); e.Handled = true; return; }
            var combo = Keyboard.FocusedElement as ComboBox;
            if (e.Key != Key.Escape || Keyboard.FocusedElement is ComboBoxItem || combo != null && combo.IsDropDownOpen) return;
            if (cover.Visibility == Visibility.Visible) { if (leave != null) leave(); else Uncover(); }
            else if (step > 0) SkipGuide();
            else return;
            e.Handled = true;
        };
        Activated += delegate { Refresh(); };
        Arrange();
        Refresh();
    }

    public const double Most = 1290; // or a label would be far from its control
    Color lamp;
    bool dark;

    // the light is that of the open pill
    void Colour(Color lamp)
    {
        bool dark = Look.IsDark;
        if (lamp == this.lamp && dark == this.dark) return; // or everything is looked up again at each look
        this.lamp = lamp;
        this.dark = dark;
        Look.Put(Resources, dark, lamp);
        Look.Put(onBar, true, lamp);
        glass.Shine(dark, lamp, Look.Moves && IsLoaded);
        TintBand();
    }

    static ItemsPanelTemplate Across()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        return new ItemsPanelTemplate(panel);
    }

    // ---- small helpers ----

    TextBlock Text(string text, double size, string color, bool strong)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        if (size >= 18) TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal); // large letters keep their true shapes
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    static readonly FontFamily Numbers = new FontFamily("Bahnschrift, Segoe UI Semibold, Segoe UI"); // for names and numbers

    TextBlock Large(string text, double size)
    {
        var t = Text(text, size, "Ink", true);
        t.FontFamily = Numbers;
        return t;
    }

    TextBlock Heading(string text, double size, AutomationHeadingLevel level)
    {
        var t = Large(text, size);
        AutomationProperties.SetHeadingLevel(t, level);
        return t;
    }

    static TextBlock Sign(string glyph, double size)
    {
        return new TextBlock { Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };
    }

    void Arrange()
    {
        Outline();
        bool narrow = ActualWidth > 0 && ActualWidth < 960 && WindowState != WindowState.Maximized, low = ActualHeight > 0 && ActualHeight < 680 && WindowState != WindowState.Maximized;
        double side = narrow ? 14 : 20, between = narrow ? 12 : 18;
        bar.Margin = new Thickness(side, 2, side, 0);
        ArrangeBand(side);
        main.Margin = new Thickness(side, between, side, narrow ? 14 : 22);
        main.ColumnDefinitions[0].Width = new GridLength(at == Place.All ? 0 : narrow ? 246 : 306);
        left.Visibility = at == Place.All ? Visibility.Collapsed : Visibility.Visible;
        right.Margin = new Thickness(at == Place.All ? 0 : between, 0, 0, 0);
        who.Margin = new Thickness(narrow || low ? 14 : 21);
        content.Margin = new Thickness(narrow ? 20 : 32, narrow || low ? 18 : 26, narrow ? 20 : 32, 14);
    }

    // not Click: a screen reader turns a switch without clicking it
    static void OnTurn(CheckBox box, Action<bool> turned)
    {
        bool inside = false;
        RoutedEventHandler changed = delegate
        {
            if (inside) return;
            inside = true;
            try { turned(box.IsChecked == true); }
            finally { inside = false; }
        };
        box.Checked += changed;
        box.Unchecked += changed;
    }

    static T To<T>(T element, Dock side) where T : UIElement { DockPanel.SetDock(element, side); return element; }

    Button Button(string label, string style, Action run)
    {
        var b = new Button { Content = label, Style = (Style)Resources[style] };
        b.Click += delegate { run(); };
        return b;
    }

    // Goes to a page and stays down while that is open. A screen reader turns it without a click, so the turn is what counts.
    sealed class Way : ToggleButton
    {
        public Action Run;
        protected override void OnToggle() { IsChecked = true; Run(); }
    }

    ToggleButton Toggle(string style, Action run)
    {
        var b = new Way { Style = (Style)Resources[style], Run = run };
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    Button Caption(string glyph, string name, Action run)
    {
        var b = Button(glyph, "Caption", run);
        b.Height = 44;
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    // one of the two buttons at the top: a sign, the words, and what waits there
    void Tool(ToggleButton b, string glyph, string words, string note, bool chosen)
    {
        b.IsChecked = chosen;
        string state = words + "|" + note;
        if ((string)b.Tag == state) return;
        b.Tag = state;
        var line = Signed(glyph, words, 13.5);
        if (note != null) line.Children.Add(Badge(note));
        b.Content = line;
        AutomationProperties.SetName(b, words + (note == null ? "" : ", " + note));
    }

    // words with a sign before them, in the colour of the control they are on
    static StackPanel Signed(string glyph, string words, double size)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var sign = Sign(glyph, size + 1);
        sign.Margin = new Thickness(0, 1, 10, 0);
        line.Children.Add(sign);
        line.Children.Add(new TextBlock { Text = words, FontSize = size, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }

    Border Badge(string note)
    {
        var tag = new Border { Child = Text(note, 12, "OnAccent", true), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 0, 8, 2), Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        tag.SetResourceReference(Border.BackgroundProperty, "Accent");
        return tag;
    }

    ScrollViewer Scroll(UIElement content)
    {
        return new ScrollViewer { Style = (Style)Resources["Scroll"], Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    }

    // pictures are read whole, so that their files stay free for an update
    BitmapSource Picture(string file)
    {
        if (file == null || !File.Exists(file)) return null;
        string key = file + File.GetLastWriteTimeUtc(file).Ticks;
        BitmapSource p;
        if (!pictures.TryGetValue(key, out p)) pictures[key] = p = Decode(File.ReadAllBytes(file));
        return p;
    }

    static BitmapSource Decode(byte[] data)
    {
        try
        {
            var frame = BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch (NotSupportedException) { return null; }
        catch (FileFormatException) { return null; }
    }

    BitmapSource IconOf(Widget w, Part p)
    {
        string file = p.Icon ?? w.M.Icon;
        return file == null ? null : Picture(Path.Combine(w.Folder, file));
    }

    internal static OnBar WindowOf(List<OnBar> all, Widget w, Part p)
    {
        if (w.Proc == null || p == null) return null;
        int id = w.Proc.Id;
        return all.Find(delegate(OnBar b) { return b.Process == id && (p.Window == null || p.Window == b.Title); });
    }

    static Part PartOf(Widget w, string id) { return w.M.Parts.Find(delegate(Part p) { return p.Id == id; }); }

    // ---- keeping up ----

    void Go(Place place)
    {
        if (step > 0) { after = delegate { Go(place); }; return; } // the guide is over first
        if (place != Place.Pill) list.SelectedItem = null;
        at = place;
        tab = place == Place.Report ? "Help" : null;
        Refresh();
    }

    void Go(Place place, string page)
    {
        if (step > 0) { after = delegate { Go(place, page); }; return; }
        Go(place);
        tab = page;
        Refresh();
    }

    // opens the page of this pill: "netspeed", or "netspeed/prayer" for one of several
    public void ShowPill(string pill)
    {
        if (string.IsNullOrEmpty(pill)) return;
        wanted = pill;
        Refresh();
    }

    string wanted; // the pill to show as soon as it is in the list

    public void Refresh()
    {
        if (hand != null && hand.On) return; // nothing changes under a pill in the hand
        try
        {
            RefreshList();
            WatchGuide();
            // a setting may have been changed in the pill's own window meanwhile
            stale = pending.Count == 0 && readFor != null && readFor.Busy == null && !IsUsed() && Values() != read;
            RefreshPage();
        }
        catch (IOException e) { Log.Write(e); } // an update is exchanging the files; the next look finds them
    }

    // nothing is taken away from under the user's hands
    static bool IsUsed()
    {
        var box = Keyboard.FocusedElement as TextBox;
        return box != null && box.CanUndo || Keyboard.FocusedElement is ComboBoxItem || Mouse.LeftButton == MouseButtonState.Pressed;
    }

    void RefreshList()
    {
        // in the order they lie in on the taskbar
        var there = OnBar.Read();
        var here = new List<KeyValuePair<Widget, Part>>();
        foreach (var w in hub.Widgets) foreach (var p in w.M.Parts) here.Add(new KeyValuePair<Widget, Part>(w, p));
        var at0 = here.ConvertAll(delegate(KeyValuePair<Widget, Part> x) { var window = WindowOf(there, x.Key, x.Value); return window == null ? int.MaxValue : window.Left; });
        var order = new int[here.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, delegate(int a, int b) { return at0[a] != at0[b] ? at0[a].CompareTo(at0[b]) : a.CompareTo(b); });
        here = new List<KeyValuePair<Widget, Part>>(Array.ConvertAll(order, delegate(int i) { return here[i]; }));
        bool same = here.Count == rows.Count;
        for (int i = 0; same && i < rows.Count; i++) same = rows[i].Id == here[i].Key.M.Id && rows[i].PartId == here[i].Value.Id;
        if (!same)
        {
            var before = Selected();
            bool keys = list.IsKeyboardFocusWithin;
            string kept = tab;
            var known = new List<Row>(rows);
            rows.Clear();
            list.Items.Clear();
            foreach (var pair in here)
            {
                var row = known.Find(delegate(Row r) { return r.Id == pair.Key.M.Id && r.PartId == pair.Value.Id; }) ?? MakeRow(pair.Key.M.Id, pair.Value.Id);
                rows.Add(row);
                list.Items.Add(row.Item);
            }
            if (before != null && rows.Contains(before) && wanted == null) { list.SelectedItem = before.Item; tab = kept; if (keys) before.Item.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { if (before.Item.IsVisible) FocusItem(before); })); }
        }
        int seen = 0;
        foreach (var row in rows)
        {
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p) && w.Standalone == null, outside = w.Standalone != null, update = hub.UpdateFor(w) != null;
            var window = WindowOf(there, w, p);
            var picture = p.Preview == null ? null : Picture(Path.Combine(w.Folder, p.Preview));
            bool lies = on && p.Preview != null; // the others are a small icon beside the clock
            row.Picture.Source = picture ?? IconOf(w, p);
            row.Window = window;
            row.Lies = lies;
            if (lies) seen++;
            bool full = window != null && window.NoRoom, wrong = w.Busy == null && (w.Problem != null || full);
            row.Mark.Visibility = wrong ? Visibility.Visible : Visibility.Collapsed;
            row.Picture.Opacity = wrong || on && !w.Running && w.Busy == null ? 0.55 : 1;
            bool ready = update && w.Busy == null && w.Problem == null && !outside;
            row.Word = w.Busy ?? (w.Problem != null ? "Needs your attention" : outside ? "Runs outside Pill Hub" : !on ? "Off" : !w.Running ? "Closed" : full ? "No room" : "On");
            AutomationProperties.SetName(row.Item, p.Name + ", " + row.Word + (window != null && window.Locked ? ", locked" : "") + StackWords(row) + (ready ? ", update ready" : ""));
            AutomationProperties.SetHelpText(row.Item, "Ctrl and left or right moves it. Ctrl and down puts it onto the next pill, Ctrl and up takes it out of its stack.");
            row.Item.ToolTip = p.Name;
            row.On = on; row.Free = w.Busy == null; row.Ready = ready; row.Wrong = wrong;
            ShowSwitch(row);
            if (row.Item.IsSelected && whoSwitch != null) Set(whoSwitch, on, w.Busy == null);
        }
        ShowStacks();
        ((UIElement)firstHere.Parent).Visibility = seen == 0 ? Visibility.Visible : Visibility.Collapsed;
        clock.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture) + "\n" + DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
        if (wanted != null && step == 0)
        {
            var names = wanted.Split('/');
            var row = rows.Find(delegate(Row r) { return r.Id == names[0] && (names.Length < 2 || r.PartId == names[1]); });
            if (row != null)
            {
                wanted = null;
                list.SelectedItem = row.Item;
            }
        }
        if (at == Place.Pill && list.SelectedItem == null)
        {
            var first = rows.Find(delegate(Row r) { return r.Item.Visibility == Visibility.Visible; });
            if (first == null) at = Place.All; // nothing is switched on yet: this is where to begin
            else list.SelectedItem = first.Item;
        }

        int updates = hub.Updates().Count + (hub.HubUpdate == null ? 0 : 1), more = hub.NewPills().Count;
        Tool(allButton, "\uE71D", "All pills", more == 0 ? null : more + " new", at == Place.All);
        Tool(hubButton, "\uE713", "Settings", updates == 0 ? null : updates == 1 ? "Update" : updates + " updates", at == Place.Hub || at == Place.Report);
        addButton.IsChecked = at == Place.All;
    }

    // a switch shows what is, and is not turned by that
    void Set(CheckBox box, bool on, bool usable)
    {
        setting = true;
        box.IsChecked = on;
        setting = false;
        box.IsEnabled = usable;
    }

    bool setting; // a switch is being set by the program, not by the user

    Row MakeRow(string id, string part)
    {
        var row = new Row { Id = id, PartId = part };
        row.Picture = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Height = 36 }; // as large as on a taskbar
        RenderOptions.SetBitmapScalingMode(row.Picture, BitmapScalingMode.HighQuality);
        var sign = Text("!", 12, "OnAccent", true);
        sign.HorizontalAlignment = HorizontalAlignment.Center;
        row.Mark = new Border { Child = sign, Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -7, -12, 0) };
        row.Mark.SetResourceReference(Border.BackgroundProperty, "Warn");
        row.Dots = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, -3, 0), Background = Brushes.Transparent, Visibility = Visibility.Collapsed, ToolTip = "The next pill of this stack" };
        row.Dots.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { Next(row, 1); e.Handled = true; };
        Grid.SetColumn(row.Dots, 1);
        Grid.SetColumnSpan(row.Mark, 2);
        var both = new Grid();
        both.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        both.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        both.Children.Add(row.Picture);
        both.Children.Add(row.Dots);
        both.Children.Add(row.Mark);
        row.Item = new ListBoxItem { Content = both, Style = (Style)Resources["OnBar"], Tag = row };
        return row;
    }

    // Also right after the page is built: until the next look, a switch would say off for a pill that is on.
    void ShowSwitch(Row row)
    {
        if (row.Switch == null) return;
        Set(row.Switch, row.On, row.Free);
        // the switch says on and off already; words come when there is more to say
        row.State.Text = row.Ready ? "Update ready" : row.Word == "On" || row.Word == "Off" ? "" : row.Word;
        row.State.Visibility = row.State.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        row.State.SetResourceReference(TextBlock.ForegroundProperty, row.Wrong ? "Warn" : "AccentInk");
    }

    CheckBox SwitchOf(Row row, string name)
    {
        var box = new CheckBox { Style = (Style)Resources["Switch"] };
        AutomationProperties.SetName(box, name);
        OnTurn(box, delegate(bool on) { if (!setting) Turn(row, on); });
        return box;
    }

    void Turn(Row row, bool on)
    {
        var w = hub.Find(row.Id);
        var p = w == null ? null : PartOf(w, row.PartId);
        if (p == null) return;
        Flush();
        if (w.Standalone != null) { AskToMoveIn(w); Refresh(); return; }
        var asked = on ? Asked(w, p) : new List<Setting>(); // looked at before the pill starts and may write its file
        hub.Switch(w, p, on);
        if (on) latest = row;
        if (asked.Count == 1 && step > 0) { AskInBand(row, w, p, asked[0]); Refresh(); }
        else if (asked.Count > 0) AskSetup(w, p, asked);
    }

    Row Selected() { var item = list.SelectedItem as ListBoxItem; return item == null ? null : (Row)item.Tag; }
}
