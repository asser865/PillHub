// The hub's window: the pills on the left, the chosen one on the right, and above it the taskbar as it will look.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

class HubWindow : Window
{
    // a line in the list, and the pill behind it
    class Row
    {
        public string Id, PartId;
        public ListBoxItem Item;
        public TextBlock Name, State;
        public Ellipse2 Dot;
        public CheckBox Switch;
        public Image Icon;
        public bool Setting; // the switch is being set by the program, not by the user
    }

    // the small mark that says an update or a problem waits
    class Ellipse2 : Border
    {
        public Ellipse2() { Width = Height = 8; CornerRadius = new CornerRadius(4); Margin = new Thickness(0, 0, 10, 0); VerticalAlignment = VerticalAlignment.Center; }
    }

    readonly Hub hub;
    readonly ResourceDictionary theme;
    readonly List<Row> rows = new List<Row>();
    readonly ListBox list = new ListBox();
    readonly StackPanel more = new StackPanel(), bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel head = new StackPanel(), body = new StackPanel(), foot = new StackPanel();
    readonly Button updateAll, settingsButton;
    readonly Grid cover = new Grid { Visibility = Visibility.Collapsed };
    readonly ScrollViewer page;
    readonly TextBlock clock;
    readonly Dictionary<Setting, string> pending = new Dictionary<Setting, string>();
    readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
    readonly Dictionary<string, BitmapSource> pictures = new Dictionary<string, BitmapSource>();
    Widget pendingFor, readFor;
    Part readPart;
    string read; // the settings on the page, as they were read
    string shown = "", headState = "", moreState = "", barState = "";
    bool onSettings;

    public HubWindow(Hub hub)
    {
        this.hub = hub;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")) theme = (ResourceDictionary)XamlReader.Load(s);
        Resources = theme;
        Title = "Pill Hub";
        Width = 900;
        Height = 640;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = B("Page");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        Foreground = B("Ink");
        UseLayoutRounding = true;
        AllowDrop = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
            Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });

        var all = new Grid();
        all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        all.ColumnDefinitions.Add(new ColumnDefinition());

        // ---- left ----
        var left = new DockPanel { Background = B("Side") };
        var title = Text("Pill Hub", 17, "Ink", true);
        title.Margin = new Thickness(20, 13, 0, 14);
        left.Children.Add(At(title, Dock.Top));
        updateAll = Button("", "Main", delegate { hub.UpdateAll(); });
        updateAll.Margin = new Thickness(12, 0, 12, 10);
        left.Children.Add(At(updateAll, Dock.Top));
        var tools = new StackPanel { Margin = new Thickness(8, 8, 8, 10) };
        tools.Children.Add(Button("Add a pill from a file", "Quiet", ChooseFile));
        settingsButton = Button("Hub settings", "Quiet", delegate { list.SelectedItem = null; onSettings = true; Refresh(); });
        tools.Children.Add(settingsButton);
        left.Children.Add(At(tools, Dock.Bottom));
        list.Background = Brushes.Transparent;
        list.BorderThickness = new Thickness(0);
        list.Padding = new Thickness(0);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Pills");
        list.SelectionChanged += delegate { if (list.SelectedItem != null) { onSettings = false; Refresh(); } };
        var both = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
        both.Children.Add(list);
        both.Children.Add(more);
        left.Children.Add(Scroll(both));
        all.Children.Add(left);

        // ---- right ----
        var right = new DockPanel();
        Grid.SetColumn(right, 1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Height = 40 };
        buttons.Children.Add(Caption("\uE921", "Minimize", delegate { WindowState = WindowState.Minimized; }));
        buttons.Children.Add(Caption("\uE8BB", "Close", Close));
        right.Children.Add(At(buttons, Dock.Top));

        clock = Text("", 12, "Ink", false);
        clock.TextAlignment = TextAlignment.Center;
        clock.LineHeight = 16;
        clock.Margin = new Thickness(14, 0, 14, 0);
        var strip = new DockPanel { Height = 44, ClipToBounds = true, LastChildFill = true };
        strip.Children.Add(At(clock, Dock.Right));
        // smaller when there are more pills than fit
        strip.Children.Add(new Viewbox { Child = bar, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right });
        var taskbar = new Border { Child = strip, Background = Brushes.Black, CornerRadius = new CornerRadius(6), Margin = new Thickness(28, 0, 28, 0) };
        AutomationProperties.SetName(taskbar, "How your taskbar looks");
        right.Children.Add(At(taskbar, Dock.Top));

        var content = new StackPanel { Margin = new Thickness(28, 22, 28, 28) };
        content.Children.Add(head);
        content.Children.Add(body);
        content.Children.Add(foot);
        page = Scroll(content);
        right.Children.Add(page);
        all.Children.Add(right);

        Grid.SetColumnSpan(cover, 2);
        cover.Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        all.Children.Add(cover);
        Content = all;

        save.Tick += delegate { Flush(); };
        var second = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        second.Tick += delegate { Refresh(); }; // a pill can also be hidden from its own menu
        second.Start();
        Action changed = delegate { Dispatcher.BeginInvoke(new Action(Refresh)); };
        hub.Changed += changed;
        Closed += delegate { second.Stop(); hub.Changed -= changed; Flush(); };
        Drop += delegate(object s, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length == 1) AskToAdd(files[0]);
        };
        PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (cover.Visibility == Visibility.Visible) { cover.Visibility = Visibility.Collapsed; e.Handled = true; }
        };
        Activated += delegate
        {
            // a setting may have been changed in the pill's own menu meanwhile
            if (pending.Count > 0 || readFor == null || readFor.Busy != null || Values() == read) return;
            shown = "";
            Refresh();
        };
        Refresh();
    }

    // ---- small helpers ----

    Brush B(string name) { return (Brush)theme[name]; }

    TextBlock Text(string text, double size, string color, bool strong)
    {
        return new TextBlock { Text = text, FontSize = size, Foreground = B(color), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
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

    static T At<T>(T element, Dock side) where T : UIElement { DockPanel.SetDock(element, side); return element; }

    Button Button(string label, string style, Action run)
    {
        var b = new Button { Content = label, Style = (Style)theme[style] };
        b.Click += delegate { run(); };
        return b;
    }

    Button Caption(string glyph, string name, Action run)
    {
        var b = Button(glyph, "Quiet", run);
        b.FontFamily = new FontFamily("Segoe MDL2 Assets");
        b.FontSize = 10;
        b.Width = 44;
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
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

    public void Refresh()
    {
        try
        {
            RefreshList();
            RefreshMore();
            RefreshBar();
            RefreshPage();
        }
        catch (IOException e) { Log.Write(e); } // an update is exchanging the files; the next look finds them
    }

    void RefreshList()
    {
        var wanted = new List<KeyValuePair<Widget, Part>>();
        foreach (var w in hub.Widgets) foreach (var p in w.M.Parts) wanted.Add(new KeyValuePair<Widget, Part>(w, p));
        bool same = wanted.Count == rows.Count;
        for (int i = 0; same && i < rows.Count; i++) same = rows[i].Id == wanted[i].Key.M.Id && rows[i].PartId == wanted[i].Value.Id;
        if (!same)
        {
            var before = Selected();
            string id = before == null ? null : before.Id, part = before == null ? null : before.PartId;
            rows.Clear();
            list.Items.Clear();
            foreach (var pair in wanted)
            {
                var row = MakeRow(pair.Key.M.Id, pair.Value.Id);
                rows.Add(row);
                list.Items.Add(row.Item);
                if (row.Id == id && row.PartId == part && justAdded == null) list.SelectedItem = row.Item;
                if (row.Id == justAdded) { justAdded = null; id = null; list.SelectedItem = row.Item; } // show what was added
            }
        }
        foreach (var row in rows)
        {
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p), outside = w.Standalone != null;
            row.Name.Text = p.Name;
            row.Icon.Source = IconOf(w, p);
            row.State.Text = w.Busy ?? (w.Problem != null ? "Needs your attention" : outside ? "Runs outside Pill Hub" : !on ? "Off" : w.Running ? "On" : "Closed");
            bool update = hub.UpdateFor(w) != null;
            if (update && w.Busy == null && w.Problem == null && !outside) row.State.Text += ", update ready";
            row.Dot.Visibility = w.Problem != null || update || outside ? Visibility.Visible : Visibility.Collapsed;
            row.Dot.Background = B(w.Problem != null ? "Warn" : "On");
            row.Setting = true;
            row.Switch.IsChecked = on && !outside;
            row.Setting = false;
            row.Switch.IsEnabled = w.Busy == null;
            AutomationProperties.SetName(row.Switch, p.Name);
            AutomationProperties.SetName(row.Item, p.Name + ", " + row.State.Text);
        }
        if (list.SelectedItem == null && !onSettings && list.Items.Count > 0) list.SelectedIndex = 0;

        var updates = hub.Updates();
        updateAll.Visibility = updates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        updateAll.Content = updates.Count == 1 ? "Update " + updates[0].M.Name : "Update " + updates.Count + " pills";
        updateAll.IsEnabled = !updates.Exists(delegate(Widget w) { return w.Busy != null; });
        settingsButton.Background = onSettings ? B("Selected") : Brushes.Transparent;
        settingsButton.Content = hub.HubUpdate != null ? "Hub settings, update ready" : "Hub settings";
    }

    Row MakeRow(string id, string part)
    {
        var row = new Row { Id = id, PartId = part, Name = Text("", 14, "Ink", false), State = Text("", 12, "Muted", false), Dot = new Ellipse2() };
        row.Name.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Name.TextWrapping = TextWrapping.NoWrap;
        row.Icon = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 0, 12, 0) };
        RenderOptions.SetBitmapScalingMode(row.Icon, BitmapScalingMode.HighQuality);
        row.Switch = new CheckBox { Style = (Style)theme["Switch"] };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(row.Name);
        words.Children.Add(row.State);
        var line = new DockPanel();
        line.Children.Add(At(row.Icon, Dock.Left));
        line.Children.Add(At(row.Switch, Dock.Right));
        line.Children.Add(At(row.Dot, Dock.Right));
        line.Children.Add(words);
        row.Item = new ListBoxItem { Content = line, Style = (Style)theme["Row"], Tag = row };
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

    string justAdded;

    // pills in the catalog that are not here yet
    void RefreshMore()
    {
        var offers = hub.NewPills();
        string state = hub.Adding + "/" + string.Join(",", offers.ConvertAll(delegate(Offer o) { return o.Id + o.Version; }));
        if (state == moreState) return;
        moreState = state;
        more.Children.Clear();
        if (offers.Count == 0) return;
        var title = Text("More pills", 13, "Muted", false);
        title.Margin = new Thickness(12, 18, 0, 6);
        more.Children.Add(title);
        foreach (var o in offers)
        {
            var offer = o;
            var icon = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 0, 12, 0) };
            if (o.IconData != null)
                try { icon.Source = Decode(Convert.FromBase64String(o.IconData)); }
                catch (FormatException) { }
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Text(o.Name, 14, "Ink", false));
            words.Children.Add(Text(o.Description, 12, "Muted", false));
            var add = Button(hub.Adding == o.Id ? "Adding" : "Add", "Plain", delegate { justAdded = offer.Id; hub.Add(offer, delegate(string why) { Later(delegate { Say("The pill was not added", why); }); }); });
            add.IsEnabled = hub.Adding == null;
            add.VerticalAlignment = VerticalAlignment.Center;
            add.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(add, "Add " + o.Name);
            var line = new DockPanel { Margin = new Thickness(10, 8, 10, 8) };
            line.Children.Add(At(icon, Dock.Left));
            line.Children.Add(At(add, Dock.Right));
            line.Children.Add(words);
            more.Children.Add(line);
        }
    }

    // the taskbar: every pill that is on, and the chosen one faintly when it is off
    void RefreshBar()
    {
        clock.Text = DateTime.Now.ToString("t", CultureInfo.CurrentCulture) + "\n" + DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
        var chosen = Selected();
        string state = "";
        var items = new List<UIElement>();
        foreach (var row in rows)
        {
            var w = hub.Find(row.Id);
            var p = w == null ? null : PartOf(w, row.PartId);
            if (p == null) continue;
            bool on = hub.IsOn(w, p) || w.Standalone != null, mine = row == chosen;
            if (!on && !mine) continue;
            var picture = p.Preview == null ? null : Picture(Path.Combine(w.Folder, p.Preview));
            bool small = picture == null; // no pill of its own: it lives beside the clock as an icon
            picture = picture ?? IconOf(w, p);
            if (picture == null) continue;
            state += row.Id + row.PartId + on + mine + w.M.Version + ";";
            var image = new Image { Source = picture, Height = small ? 18 : 34, Stretch = Stretch.Uniform, Opacity = !on ? 0.35 : 1, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var frame = new Border { Child = image, Padding = new Thickness(8, 0, 8, 0), Height = 38, CornerRadius = new CornerRadius(5), Background = mine ? B("Selected") : Brushes.Transparent, Margin = new Thickness(1, 0, 1, 0), Cursor = Cursors.Hand, ToolTip = p.Name + (on ? "" : " (off)") };
            var target = row.Item;
            frame.MouseLeftButtonUp += delegate { list.SelectedItem = target; };
            if (small) items.Add(frame); else items.Insert(0, frame);
        }
        if (state == barState) return;
        barState = state;
        bar.Children.Clear();
        foreach (var item in items) bar.Children.Add(item);
    }

    // ---- the page ----

    void RefreshPage()
    {
        if (onSettings) { SettingsPage(); return; }
        var row = Selected();
        var w = row == null ? null : hub.Find(row.Id);
        var part = w == null ? null : PartOf(w, row.PartId);
        if (part == null)
        {
            if (shown == "none") return;
            Clear("none");
            head.Children.Add(Text("No pills yet", 24, "Ink", true));
            var hint = Text("Add one from a file, or check for new pills in the hub settings.", 14, "Muted", false);
            hint.Margin = new Thickness(0, 6, 0, 0);
            head.Children.Add(hint);
            return;
        }

        string key = w.M.Id + "/" + part.Id + "/" + w.M.Version + "/" + w.Revision;
        if (key != shown)
        {
            Clear(key);
            BuildSettings(w, part);
            BuildFoot(w);
        }
        var update = hub.UpdateFor(w);
        string state = key + w.Busy + "|" + w.Problem + "|" + w.Standalone + "|" + (update == null ? "" : update.Version.ToString()) + "|" + w.Running;
        if (state == headState) return;
        headState = state;
        head.Children.Clear();
        var top = new DockPanel();
        if (w.M.OpenLabel != null)
        {
            var open = Button(w.M.OpenLabel, "Plain", delegate { hub.OpenOwnWindow(w); });
            open.IsEnabled = w.Running && w.Busy == null;
            open.VerticalAlignment = VerticalAlignment.Top;
            top.Children.Add(At(open, Dock.Right));
        }
        top.Children.Add(Text(part.Name, 24, "Ink", true));
        head.Children.Add(top);
        var about = Text(part.Description, 14, "Muted", false);
        about.Margin = new Thickness(0, 6, 60, 0);
        about.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children.Add(about);

        if (w.Busy != null) { }
        else if (w.Standalone != null)
            Banner("A copy outside Pill Hub is in use", "It is in " + Path.GetDirectoryName(w.Standalone) + ". Move it in to switch, change and update it here. Its settings come along.", "Move it in", delegate { AskToMoveIn(w); });
        else if (w.Problem != null)
            Banner(w.Problem, null, File.Exists(w.Exe) ? "Start it again" : null, delegate { hub.Restart(w); });
        if (update != null)
            Banner("Version " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + w.M.Version + ".", w.Busy ?? "Update", delegate { Flush(); hub.Update(w); }).IsEnabled = w.Busy == null;
    }

    void Clear(string key)
    {
        Flush();
        readFor = null;
        shown = key;
        headState = "";
        head.Children.Clear();
        body.Children.Clear();
        foot.Children.Clear();
        page.ScrollToTop();
    }

    Button Banner(string title, string text, string action, Action run)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(title, 14, "Ink", true));
        if (text != null) { var t = Text(text, 13, "Muted", false); t.Margin = new Thickness(0, 3, 0, 0); words.Children.Add(t); }
        var line = new DockPanel();
        var button = Button(action ?? "", "Main", run);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(16, 0, 0, 0);
        if (action != null) line.Children.Add(At(button, Dock.Right));
        line.Children.Add(words);
        head.Children.Add(new Border { Child = line, Background = B("Raised"), CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 13, 14, 13), Margin = new Thickness(0, 16, 0, 0) });
        return button;
    }

    string Values()
    {
        string all = "";
        foreach (var s in readFor.M.Settings)
            if (s.Part == null || s.Part == readPart.Id) all += SettingsFile.Read(readFor.Folder, s) + "\n";
        return all;
    }

    void BuildSettings(Widget w, Part part)
    {
        readFor = w;
        readPart = part;
        read = Values();
        body.Margin = new Thickness(0, 22, 0, 0);
        foreach (var s in w.M.Settings)
            if (s.Part == null || s.Part == part.Id) body.Children.Add(Line(s.Label, s.Help, Editor(w, s), s.Kind == "text"));
        if (w.M.Hint != null)
        {
            var hint = Text(w.M.Hint, 13, "Muted", false);
            hint.Margin = new Thickness(0, 6, 0, 0);
            body.Children.Add(hint);
        }
    }

    // a label with its control at the right, or below it when that needs the room
    UIElement Line(string label, string help, FrameworkElement control, bool wide)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(label, 14, "Ink", false));
        if (help != null) { var h = Text(help, 12, "Muted", false); h.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(h); }
        if (!(control is Button)) AutomationProperties.SetName(control, label); // a button says itself what it does
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (!wide) control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = wide ? new Thickness(0, 8, 0, 0) : new Thickness(20, 0, 0, 0);
        line.Children.Add(At(control, wide ? Dock.Bottom : Dock.Right));
        line.Children.Add(words);
        return line;
    }

    void Change(Widget w, Setting s, string value)
    {
        if (pendingFor != w) Flush();
        pendingFor = w;
        pending[s] = value;
        save.Stop();
        save.Start();
    }

    // several quick changes are saved together, so the pill restarts only once
    void Flush()
    {
        save.Stop();
        if (pending.Count == 0) return;
        hub.Apply(pendingFor, new Dictionary<Setting, string>(pending));
        pending.Clear();
    }

    FrameworkElement Editor(Widget w, Setting s)
    {
        string now = SettingsFile.Read(w.Folder, s);
        switch (s.Kind)
        {
            case "toggle":
            {
                string off = s.Options[0].Value, on = s.Options[1].Value;
                var box = new CheckBox { Style = (Style)theme["Switch"], IsChecked = string.Equals(now, on, StringComparison.OrdinalIgnoreCase) };
                OnTurn(box, delegate(bool turned) { Change(w, s, turned ? on : off); });
                return box;
            }
            case "choice":
            {
                int letters = 0;
                foreach (var o in s.Options) letters += o.Label.Length + 3;
                if (s.Options.Count > 5 || letters > 40)
                {
                    var combo = new ComboBox { Width = 230, IsTextSearchEnabled = true };
                    foreach (var o in s.Options) combo.Items.Add(o.Label);
                    combo.SelectedIndex = s.Options.FindIndex(delegate(Option o) { return string.Equals(o.Value, now, StringComparison.OrdinalIgnoreCase); });
                    combo.SelectionChanged += delegate { if (combo.SelectedIndex >= 0) Change(w, s, s.Options[combo.SelectedIndex].Value); };
                    return combo;
                }
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var o in s.Options)
                {
                    string value = o.Value;
                    var one = new RadioButton { Content = o.Label, Style = (Style)theme["Segment"], IsChecked = string.Equals(value, now, StringComparison.OrdinalIgnoreCase) };
                    one.Checked += delegate { Change(w, s, value); };
                    line.Children.Add(one);
                }
                return new Border { Child = line, Background = B("Raised"), CornerRadius = new CornerRadius(7), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right };
            }
            case "color":
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var o in s.Options)
                {
                    string value = o.Value;
                    int rgb;
                    bool colour = value.StartsWith("#") // "#RRGGBB", or one number
                        ? int.TryParse(value.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)
                        : int.TryParse(value, out rgb);
                    var one = new RadioButton { Style = (Style)theme["Swatch"], ToolTip = o.Label, IsChecked = value == now };
                    if (colour) one.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
                    else
                    {
                        one.Background = B("Raised");
                        one.Content = Text("A", 12, "Ink", true);
                    }
                    AutomationProperties.SetName(one, o.Label);
                    one.Checked += delegate { Change(w, s, value); };
                    line.Children.Add(one);
                }
                return line;
            }
            case "number":
            {
                int value;
                if (!int.TryParse(now, out value)) int.TryParse(s.Default, out value);
                var box = new TextBox { Text = value.ToString(CultureInfo.InvariantCulture), Width = 62, TextAlignment = TextAlignment.Center, MaxLength = 7 };
                AutomationProperties.SetName(box, s.Label);
                Action<int> set = delegate(int n)
                {
                    n = Math.Max(s.Min, Math.Min(s.Max, n));
                    box.Text = n.ToString(CultureInfo.InvariantCulture);
                    if (n != value) Change(w, s, box.Text);
                    value = n;
                };
                Action typed = delegate { int n; set(int.TryParse(box.Text, out n) ? n : value); };
                box.LostKeyboardFocus += delegate { typed(); };
                box.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) typed(); };
                var less = Button("\u2212", "Plain", delegate { typed(); set(value - s.Step); });
                var plus = Button("+", "Plain", delegate { typed(); set(value + s.Step); });
                AutomationProperties.SetName(less, s.Label + ", less");
                AutomationProperties.SetName(plus, s.Label + ", more");
                box.Margin = new Thickness(4, 0, 4, 0);
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(less);
                line.Children.Add(box);
                line.Children.Add(plus);
                if (s.Unit.Length > 0) { var unit = Text(s.Unit, 13, "Muted", false); unit.Margin = new Thickness(8, 0, 0, 0); line.Children.Add(unit); }
                return line;
            }
            default:
            {
                var box = new TextBox { Text = now };
                box.TextChanged += delegate { Change(w, s, box.Text); };
                return box;
            }
        }
    }

    void BuildFoot(Widget w)
    {
        var line = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var remove = Button("Remove " + w.M.Name, "Plain", delegate
        {
            string also = w.M.Parts.Count > 1 ? " It holds " + string.Join(" and ", w.M.Parts.ConvertAll(delegate(Part p) { return p.Name; })) + "." : "";
            Ask("Remove " + w.M.Name + "?", "The program goes away." + also + " Your settings and history stay on this PC, so adding it again brings them back.", "Remove", delegate { pending.Clear(); hub.Remove(w); });
        });
        line.Children.Add(At(remove, Dock.Right));
        line.Children.Add(Text("Version " + w.M.Version, 12, "Muted", false));
        foot.Children.Add(line);
    }

    // ---- the hub's own settings ----

    void SettingsPage()
    {
        var update = hub.HubUpdate;
        string state = "hub" + hub.Checking + hub.CheckProblem + hub.Checked + hub.HubUpdating + hub.HubProblem + (update == null ? "" : update.Version.ToString());
        if (shown == state) return;
        Clear(state);
        body.Margin = new Thickness(0, 22, 0, 0);
        head.Children.Add(Text("Hub settings", 24, "Ink", true));
        if (hub.HubProblem != null) Banner(hub.HubProblem, null, null, null);
        if (update != null)
            Banner("Pill Hub " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + Hub.Version + ". Your pills keep running.", hub.HubUpdating ? "Updating" : "Update", delegate { Flush(); hub.UpdateHub(); }).IsEnabled = !hub.HubUpdating;

        var start = new CheckBox { Style = (Style)theme["Switch"], IsChecked = hub.StartsWithWindows };
        OnTurn(start, delegate(bool on)
        {
            try { hub.StartsWithWindows = on; }
            catch (UnauthorizedAccessException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            catch (System.Security.SecurityException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            start.IsChecked = hub.StartsWithWindows;
        });
        body.Children.Add(Line("Start with Windows", "Your pills are there when you sign in.", start, false));
        var auto = new CheckBox { Style = (Style)theme["Switch"], IsChecked = hub.Config.AutoUpdate };
        OnTurn(auto, delegate(bool on) { hub.Config.AutoUpdate = on; hub.Do(hub.Config.Save); });
        body.Children.Add(Line("Install pill updates automatically", "Otherwise you get a notice and choose when.", auto, false));
        string last = hub.Checking ? "Checking" : hub.CheckProblem ?? (hub.Checked == DateTime.MinValue ? "Not checked yet." : hub.Updates().Count + (update == null ? 0 : 1) == 0
            ? "Everything is up to date. Checked at " + hub.Checked.ToString("t", CultureInfo.CurrentCulture) + "." : "Updates are ready.");
        var check = Button("Check now", "Plain", hub.CheckNow);
        check.IsEnabled = !hub.Checking;
        body.Children.Add(Line("Updates and new pills", last, check, false));
        body.Children.Add(Line("Pill Hub folder", hub.Root, Button("Open folder", "Plain", delegate { using (Process.Start("explorer.exe", "\"" + hub.Root + "\"")) { } }), false));
        foot.Children.Add(Text("Pill Hub " + Hub.Version, 12, "Muted", false));
    }

    // ---- questions ----

    void Later(Action action) { Dispatcher.BeginInvoke(action); }

    void Say(string title, string text) { Ask(title, text, null, null); }

    void Ask(string title, string text, string yes, Action run)
    {
        var box = new StackPanel();
        box.Children.Add(Text(title, 17, "Ink", true));
        var words = Text(text, 14, "Muted", false);
        words.Margin = new Thickness(0, 8, 0, 20);
        box.Children.Add(words);
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var no = Button(yes == null ? "Close" : "Cancel", "Plain", delegate { cover.Visibility = Visibility.Collapsed; });
        line.Children.Add(no);
        Button first = no;
        if (yes != null)
        {
            first = Button(yes, "Main", delegate { cover.Visibility = Visibility.Collapsed; run(); });
            first.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(first);
        }
        box.Children.Add(line);
        cover.Children.Clear();
        cover.Children.Add(new Border { Child = box, Width = 440, Background = B("Raised"), CornerRadius = new CornerRadius(12), Padding = new Thickness(24, 20, 20, 18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        KeyboardNavigation.SetTabNavigation(cover, KeyboardNavigationMode.Cycle);
        cover.Visibility = Visibility.Visible;
        first.Focus();
    }

    void AskToMoveIn(Widget w)
    {
        Ask("Move " + w.M.Name + " into Pill Hub?", "The copy in " + Path.GetDirectoryName(w.Standalone) + " closes, and Pill Hub starts it from now on. Your settings and history are copied. The old folder stays as it is.",
            "Move it in", delegate { hub.BringIn(w); });
    }

    void ChooseFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Pills (*.pill)|*.pill", Title = "Add a pill" };
        if (dialog.ShowDialog(this) == true) AskToAdd(dialog.FileName);
    }

    public void AskToAdd(string file)
    {
        Manifest m;
        try { m = Hub.Look(File.ReadAllBytes(file)); }
        catch (HubException e) { Say("The pill was not added", e.Message); return; }
        catch (IOException e) { Say("The pill was not added", e.Message); return; }
        catch (UnauthorizedAccessException e) { Say("The pill was not added", e.Message); return; }
        var here = hub.Find(m.Id);
        string text = "A pill is a program that runs on this PC. Only add it if you trust the person who made it.";
        if (here != null) text = "You have version " + here.M.Version + ", and this is " + m.Version + ". Your settings stay. " + text;
        Ask((here == null ? "Add " : "Replace ") + m.Name + "?", text, here == null ? "Add" : "Replace", delegate
        {
            hub.AddFile(file, delegate(string why) { Later(delegate { Say("The pill was not added", why); }); }, delegate(Widget w)
            {
                Later(delegate
                {
                    Refresh();
                    var row = rows.Find(delegate(Row r) { return r.Id == w.M.Id; });
                    if (row != null) list.SelectedItem = row.Item;
                });
            });
        });
    }
}
