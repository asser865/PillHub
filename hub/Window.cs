// The hub's window: along the top the end of the taskbar with the pills as they lie there, below it the pills on the
// left and what is chosen on the right. Pages.cs has the pages, Look.cs the colours, Theme.xaml the controls.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        public TextBlock Name, State;
        public CheckBox Switch;
        public Image Icon;
        public bool Setting; // the switch is being set by the program, not by the user
        public FrameworkElement Picture; // on the taskbar above
    }

    enum Place { Pill, More, Hub }

    readonly Hub hub;
    readonly List<Row> rows = new List<Row>();
    readonly ListBox list = new ListBox();
    readonly StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel head = new StackPanel(), body = new StackPanel(), foot = new StackPanel(), content = new StackPanel();
    readonly Border stage = new Border(), mark = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Hidden, IsHitTestVisible = false };
    readonly TranslateTransform markPlace = new TranslateTransform();
    readonly Grid all = new Grid(), taskbar = new Grid { Height = 48, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Button updateAll, moreButton, hubButton, grow;
    readonly Grid cover = new Grid { Visibility = Visibility.Collapsed };
    readonly ScrollViewer page;
    readonly TextBlock clock;
    readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }, tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
    readonly Dictionary<string, BitmapSource> pictures = new Dictionary<string, BitmapSource>();
    string barState; // what the taskbar above shows; null: nothing yet
    Place at = Place.Pill;

    public HubWindow(Hub hub)
    {
        this.hub = hub;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")) Resources = (ResourceDictionary)XamlReader.Load(s);
        Look.Put(Resources);
        Title = "Pill Hub";
        MinWidth = 780;
        MinHeight = 540;
        Width = Math.Max(MinWidth, hub.Config.Width > 0 ? hub.Config.Width : 960);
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
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 88, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });

        all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(136) });
        all.RowDefinitions.Add(new RowDefinition());
        all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(284) });
        all.ColumnDefinitions.Add(new ColumnDefinition());

        // ---- the desktop's lower edge, along the top ----
        clock = new TextBlock { FontSize = 12, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 16, 0) };
        var strip = new DockPanel { ClipToBounds = true, LastChildFill = true, Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)) };
        strip.Children.Add(To(clock, Dock.Right));
        // smaller when there are more pills than fit
        strip.Children.Add(new Viewbox { Child = bar, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0) });
        taskbar.Children.Add(strip);
        mark.SetResourceReference(Border.BackgroundProperty, "Bright");
        mark.RenderTransform = markPlace;
        taskbar.Children.Add(mark);
        taskbar.SizeChanged += delegate { PutMark(false); };
        AutomationProperties.SetName(taskbar, "Your taskbar");

        var name = new TextBlock { Text = "Pill Hub", FontSize = 22, Foreground = Brushes.White, FontFamily = Display, FontWeight = FontWeights.SemiBold, Margin = new Thickness(24, 15, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(Caption("\uE921", "Minimize", delegate { WindowState = WindowState.Minimized; }));
        grow = Caption("\uE922", "Maximize", delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
        buttons.Children.Add(grow);
        var close = Caption("\uE8BB", "Close", Close);
        close.Tag = "close";
        buttons.Children.Add(close);
        var over = new Grid { ClipToBounds = true };
        // white words can be read on any wallpaper
        over.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0x40, 0, 0, 0), 90) });
        over.Children.Add(name);
        over.Children.Add(taskbar);
        over.Children.Add(buttons);
        stage.Child = over;
        stage.Background = Look.Wallpaper() ?? SystemColors.DesktopBrush;
        Grid.SetColumnSpan(stage, 2);
        all.Children.Add(stage);

        // ---- the pills, left ----
        var left = new DockPanel();
        left.SetResourceReference(Panel.BackgroundProperty, "Side");
        Grid.SetRow(left, 1);
        updateAll = Button("", "Main", delegate { hub.UpdateAll(); });
        updateAll.Margin = new Thickness(12, 14, 12, 0);
        left.Children.Add(To(updateAll, Dock.Top));
        var tools = new StackPanel { Margin = new Thickness(8, 8, 8, 10) };
        moreButton = Button("", "Quiet", delegate { Go(Place.More); });
        hubButton = Button("", "Quiet", delegate { Go(Place.Hub); });
        tools.Children.Add(moreButton);
        tools.Children.Add(hubButton);
        left.Children.Add(To(tools, Dock.Bottom));
        list.Background = Brushes.Transparent;
        list.BorderThickness = new Thickness(0);
        list.Padding = new Thickness(0);
        list.Margin = new Thickness(8, 12, 8, 0);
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

        // ---- the page, right ----
        content.Margin = new Thickness(32, 26, 32, 28);
        content.MaxWidth = 860;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(head);
        content.Children.Add(body);
        content.Children.Add(foot);
        page = Scroll(content);
        page.SizeChanged += delegate { Arrange(); };
        Grid.SetRow(page, 1);
        Grid.SetColumn(page, 1);
        all.Children.Add(page);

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
        UserPreferenceChangedEventHandler desktop = delegate(object s, UserPreferenceChangedEventArgs e) { Dispatcher.BeginInvoke(new Action(delegate { Look.Put(Resources); stage.Background = Look.Wallpaper() ?? SystemColors.DesktopBrush; })); };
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
        Activated += delegate
        {
            // a setting may have been changed in the pill's own window meanwhile
            if (pending.Count > 0 || readFor == null || readFor.Busy != null || Values() == read) return;
            shown = "";
            Refresh();
        };
        Refresh();
    }

    // ---- small helpers ----

    static readonly FontFamily Display = new FontFamily("Bahnschrift, Segoe UI"); // the lettering of gauges and signs, like the pills

    TextBlock Text(string text, double size, string color, bool strong)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    TextBlock Heading(string text)
    {
        var t = Text(text, 28, "Ink", true);
        t.FontFamily = Display;
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1);
        return t;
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
        var sign = Text(glyph, 15, "Muted", false);
        sign.FontFamily = new FontFamily("Segoe MDL2 Assets");
        sign.Margin = new Thickness(0, 1, 12, 0);
        line.Children.Add(sign);
        line.Children.Add(Text(words, 13, "Ink", false));
        if (note != null)
        {
            var n = Text(note, 12, "OnAccent", true);
            var tag = new Border { Child = n, CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(10, 1, 0, 0) };
            tag.SetResourceReference(Border.BackgroundProperty, "Accent");
            line.Children.Add(tag);
        }
        b.Content = line;
        AutomationProperties.SetName(b, words + (note == null ? "" : ", " + note));
        if (chosen) b.SetResourceReference(Control.BackgroundProperty, "Selected"); else b.Background = Brushes.Transparent;
    }

    static ScrollViewer Scroll(UIElement content)
    {
        return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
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
            RefreshBar();
            RefreshPage();
        }
        catch (IOException e) { Log.Write(e); } // an update is exchanging the files; the next look finds them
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
            barState = null;
            foreach (var pair in here)
            {
                var row = MakeRow(pair.Key.M.Id, pair.Value.Id);
                rows.Add(row);
                list.Items.Add(row.Item);
                if (before != null && row.Id == before.Id && row.PartId == before.PartId && wanted == null) list.SelectedItem = row.Item;
            }
        }
        foreach (var row in rows)
        {
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p), outside = w.Standalone != null, update = hub.UpdateFor(w) != null;
            row.Name.Text = p.Name;
            row.Icon.Source = IconOf(w, p);
            row.Icon.Opacity = on || outside ? 1 : 0.55;
            row.State.Text = w.Busy ?? (w.Problem != null ? "Needs your attention" : outside ? "Runs outside Pill Hub" : !on ? "Off" : w.Running ? "On" : "Closed");
            if (update && w.Busy == null && w.Problem == null && !outside) row.State.Text += ", update ready";
            row.State.SetResourceReference(TextBlock.ForegroundProperty, w.Problem != null && w.Busy == null ? "Warn" : "Muted");
            row.Setting = true;
            row.Switch.IsChecked = on && !outside;
            row.Setting = false;
            row.Switch.IsEnabled = w.Busy == null;
            AutomationProperties.SetName(row.Switch, p.Name);
            AutomationProperties.SetName(row.Item, p.Name + ", " + row.State.Text);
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
        Tool(moreButton, "\uE710", "Get more pills", more == 0 ? null : more + " new", at == Place.More || at == Place.Pill && rows.Count == 0);
        Tool(hubButton, "\uE713", "Hub settings", hub.HubUpdate == null ? null : "update ready", at == Place.Hub);
    }

    Row MakeRow(string id, string part)
    {
        var row = new Row { Id = id, PartId = part, Name = Text("", 14, "Ink", false), State = Text("", 12, "Muted", false) };
        row.Name.TextTrimming = row.State.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Name.TextWrapping = row.State.TextWrapping = TextWrapping.NoWrap;
        row.Icon = new Image { Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0) };
        RenderOptions.SetBitmapScalingMode(row.Icon, BitmapScalingMode.HighQuality);
        row.Switch = new CheckBox { Style = (Style)Resources["Switch"], Margin = new Thickness(8, 0, 0, 0) };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(row.Name);
        words.Children.Add(row.State);
        var line = new DockPanel();
        line.Children.Add(To(row.Icon, Dock.Left));
        line.Children.Add(To(row.Switch, Dock.Right));
        line.Children.Add(words);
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
        hub.Switch(w, p, on);
    }

    Row Selected() { var item = list.SelectedItem as ListBoxItem; return item == null ? null : (Row)item.Tag; }

    // ---- the taskbar: every pill that is on, in the order in which they lie there, and the chosen one faintly when it is off ----

    void RefreshBar()
    {
        clock.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture) + "\n" + DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
        var chosen = Selected();
        var there = OnBar.Read();
        string state = "";
        var items = new List<KeyValuePair<int, Border>>();
        foreach (var row in rows)
        {
            row.Picture = null;
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p) || w.Standalone != null, mine = row == chosen;
            if (!on && !mine) continue;
            var picture = p.Preview == null ? null : Picture(Path.Combine(w.Folder, p.Preview));
            bool small = picture == null; // no pill of its own: it lives beside the clock as an icon
            picture = picture ?? IconOf(w, p);
            if (picture == null) continue;
            var window = small ? null : OnBar.Of(there, w, p);
            bool locked = window != null && window.Locked;
            int order = small ? int.MaxValue : window == null ? int.MinValue : window.Left;
            var image = new Image { Source = picture, Height = small ? 18 : 36, Stretch = Stretch.Uniform, Opacity = on ? 1 : 0.4, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var inside = new Grid();
            inside.Children.Add(image);
            if (locked) inside.Children.Add(new TextBlock { Text = "\uE72E", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 9, Foreground = Brushes.White, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, -9, 0) });
            var frame = new Border { Child = inside, Padding = new Thickness(11, 0, 11, 0), Height = 48, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = p.Name + (!on ? ", off" : locked ? ", locked" : "") };
            var target = row.Item;
            frame.MouseLeftButtonUp += delegate { list.SelectedItem = target; };
            row.Picture = frame;
            state += order + row.Id + row.PartId + on + locked + w.M.Version + ";";
            int place = items.FindIndex(delegate(KeyValuePair<int, Border> i) { return i.Key > order; });
            items.Insert(place < 0 ? items.Count : place, new KeyValuePair<int, Border>(order, frame));
        }
        if (state != barState)
        {
            barState = state;
            bar.Children.Clear();
            foreach (var item in items) bar.Children.Add(item.Value);
            // the pictures that are shown now belong to the lines
            foreach (var row in rows) row.Item.Resources["picture"] = row.Picture;
        }
        PutMark(true);
    }

    // The line under the chosen pill, as Windows has it under the app in use. It moves over to the next one.
    string marked = "";
    void PutMark(bool move)
    {
        var chosen = Selected();
        var picture = chosen == null ? null : chosen.Item.Resources["picture"] as FrameworkElement;
        if (picture == null || !bar.Children.Contains(picture)) { mark.Visibility = Visibility.Hidden; marked = ""; return; }
        taskbar.UpdateLayout();
        if (picture.ActualWidth == 0 || !picture.IsDescendantOf(taskbar)) return;
        var box = picture.TransformToAncestor(taskbar).TransformBounds(new Rect(0, 0, picture.ActualWidth, picture.ActualHeight));
        string state = Math.Round(box.Left) + "|" + Math.Round(box.Width);
        if (state == marked) return;
        bool glide = move && marked != "" && Look.Moves;
        marked = state;
        mark.Visibility = Visibility.Visible;
        Slide(markPlace, TranslateTransform.XProperty, Math.Round(box.Left) + 9, glide);
        Slide(mark, WidthProperty, Math.Max(8, Math.Round(box.Width) - 18), glide);
    }

    static void Slide(IAnimatable what, DependencyProperty property, double to, bool glide)
    {
        if (glide)
        {
            what.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            return;
        }
        what.BeginAnimation(property, null);
        ((DependencyObject)what).SetValue(property, to);
    }
}
