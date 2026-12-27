// The hub's window: the pills at the left, as they look on the taskbar and on your own wallpaper; the chosen one opens into
// the sheet at the right with what can be set. Pages.cs has the pages, Layout.cs how they adapt, Look.cs the colours,
// Theme.xaml the controls.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

partial class HubWindow : Window
{
    // a line in the list, and the pill behind it
    class Row
    {
        public string Id, PartId;
        public ListBoxItem Item;
        public TextBlock Name, State, Lock;
        public CheckBox Switch;
        public Image Picture;
        public TextBlock Beside; // instead of a pill: where it is
        public bool Setting; // the switch is being set by the program, not by the user
    }

    enum Place { Pill, Appearance, More, Hub }

    readonly Hub hub;
    readonly List<Row> rows = new List<Row>();
    readonly ListBox list = new ListBox();
    readonly StackPanel head = new StackPanel(), body = new StackPanel(), foot = new StackPanel(), content = new StackPanel();
    readonly Grid all = new Grid(), cover = new Grid { Visibility = Visibility.Collapsed };
    readonly Border desk = new Border();
    readonly DockPanel left = new DockPanel(), title = new DockPanel();
    readonly Button updateAll, appearanceButton, moreButton, hubButton, grow;
    readonly ScrollViewer page;
    // the colours on the wallpaper are always the dark ones; what belongs to the sheet has those of the window
    readonly ResourceDictionary onDesk = new ResourceDictionary(), onSheet = new ResourceDictionary();
    readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }, tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
    readonly Dictionary<string, BitmapSource> pictures = new Dictionary<string, BitmapSource>();
    Place at = Place.Pill;

    static HubWindow() { Wheel.Take(); }

    public HubWindow(Hub hub)
    {
        this.hub = hub;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")) Resources = (ResourceDictionary)XamlReader.Load(s);
        Colour(Look.IsDark, Look.Accent);
        Title = "Pill Hub";
        MinWidth = 780;
        MinHeight = 540;
        Width = Math.Max(MinWidth, hub.Config.Width > 0 ? hub.Config.Width : 1120);
        Height = Math.Max(MinHeight, hub.Config.Height > 0 ? hub.Config.Height : 700);
        MaxHeight = Math.Max(MinHeight, SystemParameters.VirtualScreenHeight);
        if (Height > SystemParameters.WorkArea.Height) Height = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Page");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        AllowDrop = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
            Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });

        // ---- the desktop below everything ----
        all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        all.RowDefinitions.Add(new RowDefinition());
        all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(272) });
        all.ColumnDefinitions.Add(new ColumnDefinition());
        desk.Background = Look.Desk();
        desk.Child = new Border { Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0C, 0x0D, 0x10)) }; // white words can be read on any picture
        Grid.SetRowSpan(desk, 2);
        Grid.SetColumnSpan(desk, 2);
        all.Children.Add(desk);

        // ---- the name, and the window's own buttons ----
        title.Resources = left.Resources = onDesk;
        Grid.SetColumnSpan(title, 2);
        BitmapFrame largest;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
        {
            var sizes = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            largest = sizes[0];
            foreach (var one in sizes) if (one.PixelWidth <= 48 && one.PixelWidth > largest.PixelWidth) largest = one;
        }
        var sign = new Image { Source = largest, Width = 20, Height = 20, Margin = new Thickness(0, 0, 9, 0) };
        RenderOptions.SetBitmapScalingMode(sign, BitmapScalingMode.HighQuality);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0) };
        brand.Children.Add(sign);
        brand.Children.Add(Text("Pill Hub", 13, "Ink", false));
        var close = Caption("\uE8BB", "Close", Close);
        close.Tag = "close";
        grow = Caption("\uE922", "Maximize", delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
        title.Children.Add(To(brand, Dock.Left));
        title.Children.Add(To(close, Dock.Right));
        title.Children.Add(To(grow, Dock.Right));
        title.Children.Add(To(Caption("\uE921", "Minimize", delegate { WindowState = WindowState.Minimized; }), Dock.Right));
        title.LastChildFill = false;
        all.Children.Add(title);

        // ---- the pills ----
        Grid.SetRow(left, 1);
        var tools = new StackPanel { Margin = new Thickness(8, 8, 0, 12) };
        updateAll = Button("", "Main", delegate { hub.UpdateAll(); });
        updateAll.Margin = new Thickness(4, 0, 12, 10);
        appearanceButton = Button("", "Tool", delegate { Go(Place.Appearance); });
        moreButton = Button("", "Tool", delegate { Go(Place.More); });
        hubButton = Button("", "Tool", delegate { Go(Place.Hub); });
        tools.Children.Add(updateAll);
        tools.Children.Add(appearanceButton);
        tools.Children.Add(moreButton);
        tools.Children.Add(hubButton);
        left.Children.Add(To(tools, Dock.Bottom));
        list.Background = Brushes.Transparent;
        list.BorderThickness = new Thickness(0);
        list.Padding = new Thickness(0);
        list.Margin = new Thickness(8, 8, 0, 8);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Pills");
        list.SelectionChanged += delegate { if (list.SelectedItem != null) { at = Place.Pill; Refresh(); } };
        list.PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            var item = e.OriginalSource as ListBoxItem;
            if (e.Key != Key.Space || item == null) return;
            var box = ((Row)item.Tag).Switch;
            if (box.IsEnabled) box.IsChecked = box.IsChecked != true;
            e.Handled = true;
        };
        left.Children.Add(Scroll(list));
        all.Children.Add(left);

        // ---- the sheet ----
        head.Margin = new Thickness(0, 0, 0, 26);
        content.Children.Add(head);
        content.Children.Add(body);
        content.Children.Add(foot);
        page = Scroll(content);
        var sheet = new Border { Child = page, CornerRadius = new CornerRadius(8, 0, 0, 0) };
        sheet.SetResourceReference(Border.BackgroundProperty, "Page");
        Grid.SetRow(sheet, 1);
        Grid.SetColumn(sheet, 1);
        all.Children.Add(sheet);
        SizeChanged += delegate { Arrange(); };

        Grid.SetColumnSpan(cover, 2);
        Grid.SetRowSpan(cover, 2);
        cover.Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        all.Children.Add(cover);
        Content = all;

        save.Tick += delegate { Flush(); };
        tick.Tick += delegate { Refresh(); }; // a pill can also be moved, locked or closed from its own menu
        tick.Start();
        Action changed = delegate { Dispatcher.BeginInvoke(new Action(Refresh)); };
        hub.Changed += changed;
        UserPreferenceChangedEventHandler desktop = delegate(object s, UserPreferenceChangedEventArgs e) { Dispatcher.BeginInvoke(new Action(delegate { Colour(Look.IsDark, Look.Accent); desk.Background = Look.Desk(); })); };
        SystemEvents.UserPreferenceChanged += desktop;
        Closed += delegate
        {
            tick.Stop();
            hub.Changed -= changed;
            SystemEvents.UserPreferenceChanged -= desktop;
            Flush();
            if (hub.Config.Width == (int)RestoreBounds.Width && hub.Config.Height == (int)RestoreBounds.Height || RestoreBounds.IsEmpty) return;
            hub.Config.Width = (int)RestoreBounds.Width;
            hub.Config.Height = (int)RestoreBounds.Height;
            hub.Do(hub.Config.Save);
        };
        StateChanged += delegate
        {
            // nothing to keep up while nobody can see it; and Windows lets a maximized window reach a little over the screen
            tick.IsEnabled = WindowState != WindowState.Minimized;
            if (tick.IsEnabled) Refresh();
            all.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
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
            if (e.Key != Key.Escape || cover.Visibility != Visibility.Visible) return;
            Uncover();
            e.Handled = true;
        };
        Activated += delegate { Refresh(); };
        Refresh();
    }

    void Colour(bool dark, Color accent)
    {
        Look.Put(Resources, dark, accent);
        Look.Put(onSheet, dark, accent);
        Look.Put(onDesk, true, accent);
    }

    // ---- small helpers ----

    TextBlock Text(string text, double size, string color, bool strong)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        if (size >= 18) TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal); // large letters keep their true shapes
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    TextBlock Heading(string text)
    {
        var t = Text(text, 28, "Ink", false);
        t.FontWeight = FontWeight.FromOpenTypeWeight(350); // Semilight: a large size needs no weight to lead the page
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1);
        return t;
    }

    static TextBlock Sign(string glyph, double size)
    {
        return new TextBlock { Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };
    }

    void Arrange()
    {
        bool narrow = ActualWidth < 900 && WindowState != WindowState.Maximized;
        double side = narrow ? 26 : 40;
        content.Margin = new Thickness(side, narrow ? 16 : 26, side, 8);
        content.MaxWidth = Section.Most; // in a wide window it stands in the middle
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

    Button Caption(string glyph, string name, Action run)
    {
        var b = Button(glyph, "Caption", run);
        b.Height = 42;
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    // a line at the foot of the list: a sign, the words, and what waits there
    void Tool(Button b, string glyph, string words, string note, bool chosen)
    {
        string state = words + "|" + note + "|" + chosen;
        if ((string)b.Tag == state) return;
        b.Tag = state;
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var sign = Sign(glyph, 13);
        sign.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        sign.Margin = new Thickness(0, 1, 11, 0);
        line.Children.Add(sign);
        line.Children.Add(Text(words, 13, "Ink", false));
        if (note != null)
        {
            var n = Text(note, 12, "OnAccent", false);
            var tag = new Border { Child = n, CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(10, 1, 0, 0) };
            tag.SetResourceReference(Border.BackgroundProperty, "Accent");
            line.Children.Add(tag);
        }
        b.Content = line;
        AutomationProperties.SetName(b, words + (note == null ? "" : ", " + note));
        b.Resources = chosen ? onSheet : onDesk;
        b.Style = (Style)Resources[chosen ? "ToolOpen" : "Tool"];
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

    static Part PartOf(Widget w, string id) { return w.M.Parts.Find(delegate(Part p) { return p.Id == id; }); }

    // ---- keeping up ----

    void Go(Place place)
    {
        if (place != Place.Pill) { list.SelectedItem = null; }
        at = place;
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
        try
        {
            RefreshList();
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
        var here = new List<KeyValuePair<Widget, Part>>();
        foreach (var w in hub.Widgets) foreach (var p in w.M.Parts) here.Add(new KeyValuePair<Widget, Part>(w, p));
        bool same = here.Count == rows.Count;
        for (int i = 0; same && i < rows.Count; i++) same = rows[i].Id == here[i].Key.M.Id && rows[i].PartId == here[i].Value.Id;
        if (!same)
        {
            var before = Selected();
            rows.Clear();
            list.Items.Clear();
            foreach (var pair in here)
            {
                var row = MakeRow(pair.Key.M.Id, pair.Value.Id);
                rows.Add(row);
                list.Items.Add(row.Item);
                if (before != null && row.Id == before.Id && row.PartId == before.PartId && wanted == null) list.SelectedItem = row.Item;
            }
        }
        var there = OnBar.Read();
        foreach (var row in rows)
        {
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p), outside = w.Standalone != null, update = hub.UpdateFor(w) != null;
            row.Name.Text = p.Name;
            var window = OnBar.Of(there, w, p);
            var picture = p.Preview == null ? null : Picture(Path.Combine(w.Folder, p.Preview));
            row.Picture.Source = picture ?? IconOf(w, p);
            row.Picture.Height = picture == null ? 18 : 36; // as large as on a taskbar
            row.Beside.Visibility = picture == null ? Visibility.Visible : Visibility.Collapsed;
            row.Picture.Opacity = row.Beside.Opacity = on || outside ? 1 : 0.4;
            row.Lock.Visibility = window != null && window.Locked ? Visibility.Visible : Visibility.Collapsed;
            bool full = window != null && window.NoRoom;
            string word = w.Busy ?? (w.Problem != null ? "Needs your attention" : outside ? "Runs outside Pill Hub" : !on ? "Off" : !w.Running ? "Closed" : full ? "No room" : "On");
            bool ready = update && w.Busy == null && w.Problem == null && !outside;
            // the switch says on and off already; words come when there is more to say
            row.State.Text = ready ? "Update ready" : word == "On" || word == "Off" ? "" : word;
            row.State.Visibility = row.State.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            row.State.SetResourceReference(TextBlock.ForegroundProperty, w.Problem != null && w.Busy == null ? "Warn" : "Muted");
            row.Setting = true;
            row.Switch.IsChecked = on && !outside;
            row.Setting = false;
            row.Switch.IsEnabled = w.Busy == null;
            AutomationProperties.SetName(row.Switch, p.Name);
            AutomationProperties.SetName(row.Item, p.Name + ", " + word + (window != null && window.Locked ? ", locked" : "") + (ready ? ", update ready" : ""));
            var colours = row.Item.IsSelected ? onSheet : onDesk;
            if (row.Item.Resources != colours) row.Item.Resources = colours; // or everything in it is looked up again each time
        }
        if (wanted != null)
        {
            var names = wanted.Split('/');
            var row = rows.Find(delegate(Row r) { return r.Id == names[0] && (names.Length < 2 || r.PartId == names[1]); });
            if (row != null)
            {
                wanted = null;
                list.SelectedItem = row.Item;
                row.Item.BringIntoView();
            }
        }
        if (at == Place.Pill && list.SelectedItem == null && rows.Count > 0) list.SelectedIndex = 0;

        var updates = hub.Updates();
        updateAll.Visibility = updates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        updateAll.Content = updates.Count == 1 ? "Update " + updates[0].M.Name : "Update " + updates.Count + " pills";
        updateAll.IsEnabled = !updates.Exists(delegate(Widget w) { return w.Busy != null; });
        int more = hub.NewPills().Count;
        appearanceButton.Visibility = hub.Looks().Count > 0 ? Visibility.Visible : Visibility.Collapsed; // for pills on the taskbar
        Tool(appearanceButton, "\uE790", "Appearance", null, at == Place.Appearance);
        Tool(moreButton, "\uE710", "Get more pills", more == 0 ? null : more + " new", at == Place.More || at == Place.Pill && rows.Count == 0);
        Tool(hubButton, "\uE713", "Hub settings", hub.HubUpdate == null ? null : "update ready", at == Place.Hub);
    }

    Row MakeRow(string id, string part)
    {
        var row = new Row { Id = id, PartId = part, Name = Text("", 13, "Ink", false), State = Text("", 12, "Muted", false), Lock = Sign("\uE72E", 9), Beside = Text("beside the clock", 12, "SlotInk", false) };
        row.Name.TextTrimming = row.State.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Name.TextWrapping = row.State.TextWrapping = TextWrapping.NoWrap;
        row.Lock.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        row.Lock.Margin = new Thickness(6, 1, 0, 0);
        row.Lock.ToolTip = "Its position is locked";
        row.State.Margin = new Thickness(10, 0, 0, 0);
        row.Beside.Margin = new Thickness(9, 0, 0, 1);
        row.Picture = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapScalingMode(row.Picture, BitmapScalingMode.HighQuality);
        row.Switch = new CheckBox { Style = (Style)Resources["Switch"], Margin = new Thickness(12, 0, 0, 0) };

        var top = new DockPanel { Margin = new Thickness(2, 0, 0, 5), LastChildFill = false };
        top.Children.Add(To(row.State, Dock.Right));
        top.Children.Add(To(row.Name, Dock.Left));
        top.Children.Add(To(row.Lock, Dock.Left));
        var pill = new StackPanel { Orientation = Orientation.Horizontal };
        pill.Children.Add(row.Picture);
        pill.Children.Add(row.Beside);
        var slot = new Border { Child = pill, Height = 40, CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 0, 12, 0) };
        slot.SetResourceReference(Border.BackgroundProperty, "Slot");
        var line = new DockPanel();
        line.Children.Add(To(top, Dock.Top));
        line.Children.Add(To(row.Switch, Dock.Right));
        line.Children.Add(slot);
        row.Item = new ListBoxItem { Content = line, Style = (Style)Resources["Row"], Tag = row };
        OnTurn(row.Switch, delegate(bool on)
        {
            if (row.Setting) return;
            list.SelectedItem = row.Item;
            Turn(row, on);
        });
        return row;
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
        if (asked.Count > 0) AskSetup(w, p, asked);
    }

    Row Selected() { var item = list.SelectedItem as ListBoxItem; return item == null ? null : (Row)item.Tag; }
}
