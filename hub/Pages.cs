// What the right side of the window shows: a pill with its settings, where to get more pills, and the hub's own settings.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

partial class HubWindow
{
    readonly Dictionary<Setting, string> pending = new Dictionary<Setting, string>();
    Widget pendingFor, readFor;
    Part readPart;
    string read; // the settings on the page, as they were read
    string shown = "", headState = "";

    void RefreshPage()
    {
        // a page that is built anew gives the keyboard back to the control that had it
        var had = Keyboard.FocusedElement as FrameworkElement;
        string name = had != null && had.IsDescendantOf(content) ? AutomationProperties.GetName(had) + (had is Button ? "" + ((Button)had).Content : "") : null, before = shown;
        ShowPage();
        if (string.IsNullOrEmpty(name) || had.IsDescendantOf(content) || before.Split('/')[0] != shown.Split('/')[0]) return;
        content.UpdateLayout();
        FocusOn(content, name);
    }

    static bool FocusOn(DependencyObject parent, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            var control = child as Control;
            if (control != null && control.Focusable && AutomationProperties.GetName(control) + (control is Button ? "" + ((Button)control).Content : "") == name && control.Focus()) return true;
            if (FocusOn(child, name)) return true;
        }
        return false;
    }

    void ShowPage()
    {
        if (at == Place.Hub) { HubPage(); return; }
        var row = Selected();
        var w = row == null ? null : hub.Find(row.Id);
        var part = w == null ? null : PartOf(w, row.PartId);
        if (at == Place.More || part == null) { MorePage(); return; }

        string key = w.M.Id + "/" + part.Id + "/" + w.M.Version + "/" + w.Revision;
        if (key != shown)
        {
            Clear(key);
            BuildSettings(w, part);
            BuildFoot(w);
            Arrange();
        }
        var update = hub.UpdateFor(w);
        string state = key + (w.Busy != null) + "|" + w.Problem + "|" + w.Standalone + "|" + (update == null ? "" : update.Version + w.Busy) + "|" + w.Running;
        if (state == headState) return;
        headState = state;
        head.Children.Clear();
        var top = new DockPanel();
        if (w.M.OpenLabel != null)
        {
            var open = Button(w.M.OpenLabel, "Plain", delegate { hub.OpenOwnWindow(w); });
            open.IsEnabled = w.Running && w.Busy == null;
            open.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(To(open, Dock.Right));
        }
        top.Children.Add(Heading(part.Name));
        head.Children.Add(top);
        About(part.Description);

        if (w.Busy != null && update == null) return;
        if (w.Busy == null && w.Standalone != null)
            Banner("A copy outside Pill Hub is in use", "It is in " + Path.GetDirectoryName(w.Standalone) + ". Move it in to switch, change and update it here. Its settings come along.", "Move it in", delegate { AskToMoveIn(w); });
        else if (w.Busy == null && w.Problem != null)
            Banner(w.Problem, null, File.Exists(w.Exe) ? "Start it again" : null, delegate { hub.Restart(w); });
        if (update != null)
            Banner("Version " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + w.M.Version + ".", w.Busy ?? "Update", delegate { Flush(); hub.Update(w); }).IsEnabled = w.Busy == null;
    }

    void About(string words)
    {
        var about = Text(words, 14, "Muted", false);
        about.Margin = new Thickness(0, 6, 0, 0);
        about.MaxWidth = 560;
        about.LineHeight = 21;
        about.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children.Add(about);
    }

    void Clear(string key)
    {
        Flush();
        bool other = key.Split('/')[0] != shown.Split('/')[0] || at == Place.Pill;
        readFor = null;
        shown = key;
        headState = "";
        head.Children.Clear();
        body.Children.Clear();
        foot.Children.Clear();
        body.Margin = new Thickness(0, 10, 0, 0);
        if (!other) return;
        page.ScrollToTop();
        if (Look.Moves && IsLoaded) content.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(130)));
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
        if (action != null) line.Children.Add(To(button, Dock.Right));
        line.Children.Add(words);
        var box = new Border { Child = line, CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 13, 14, 14), Margin = new Thickness(0, 16, 0, 0) };
        box.SetResourceReference(Border.BackgroundProperty, "Raised");
        head.Children.Add(box);
        return button;
    }

    // ---- settings in groups: the name of the group at the left, what belongs to it at the right ----

    StackPanel Group(string name)
    {
        var lines = new StackPanel();
        var title = Text(name, 14, "Ink", true);
        title.VerticalAlignment = VerticalAlignment.Top;
        title.Margin = new Thickness(0, 0, 16, 0);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        var grid = new Grid { Tag = title };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(title);
        grid.Children.Add(lines);
        var box = new Border { Child = grid, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 20, 0, 0) };
        box.Margin = new Thickness(0, 8, 0, 0);
        box.SetResourceReference(Border.BorderBrushProperty, "Rule");
        body.Children.Add(box);
        return lines;
    }

    // in a narrow window the names of the groups go above
    void Arrange()
    {
        bool narrow = page.ActualWidth > 0 && page.ActualWidth < 600;
        foreach (var child in body.Children)
        {
            var box = child as Border;
            var grid = box == null ? null : box.Child as Grid;
            if (grid == null) continue;
            grid.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(158);
            grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            var lines = (FrameworkElement)grid.Children[1];
            Grid.SetColumn(lines, narrow ? 0 : 1);
            Grid.SetRow(lines, narrow ? 1 : 0);
            lines.Margin = new Thickness(0, narrow ? 14 : 0, 0, 0);
        }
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
        string name = null;
        StackPanel lines = null;
        foreach (var s in w.M.Settings)
        {
            if (s.Part != null && s.Part != part.Id) continue;
            if (s.Group != name || lines == null) lines = Group((name = s.Group) == "" ? "Settings" : name);
            lines.Children.Add(Line(s.Label, s.Help, Editor(w, s), s.Kind == "text"));
        }
        if (w.M.Hint != null)
        {
            if (lines == null) lines = Group("Settings");
            var hint = Text(w.M.Hint, 13, "Muted", false);
            hint.Margin = new Thickness(0, 0, 0, 18);
            hint.LineHeight = 19;
            lines.Children.Add(hint);
        }
        if (part.Quick.Count > 0)
        {
            var quick = Text(string.Join("\n", part.Quick), 13, "Ink", false);
            quick.LineHeight = 21;
            var where = Text("These are on the " + (part.Preview == null ? "icon beside the clock" : "pill") + " itself. Right-click it for:", 13, "Muted", false);
            where.Margin = new Thickness(0, 0, 0, 5);
            var both = Group("Right-click");
            both.Children.Add(where);
            quick.Margin = new Thickness(0, 0, 0, 16);
            both.Children.Add(quick);
        }
    }

    // a label with its control at the right, or below it when that needs the room
    UIElement Line(string label, string help, FrameworkElement control, bool wide)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(label, 14, "Ink", false));
        if (help != null) { var h = Text(help, 12, "Muted", false); h.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(h); }
        if (!(control is Button)) AutomationProperties.SetName(control, label); // a button says itself what it does
        if (help != null) AutomationProperties.SetHelpText(control, help);
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 18), MinHeight = 24 };
        if (!wide) control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = wide ? new Thickness(0, 8, 0, 0) : new Thickness(20, 0, 0, 0);
        line.Children.Add(To(control, wide ? Dock.Bottom : Dock.Right));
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
                var box = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = string.Equals(now, on, StringComparison.OrdinalIgnoreCase) };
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
                    var one = new RadioButton { Content = o.Label, Style = (Style)Resources["Segment"], IsChecked = string.Equals(value, now, StringComparison.OrdinalIgnoreCase) };
                    one.Checked += delegate { Change(w, s, value); };
                    line.Children.Add(one);
                }
                var box = new Border { Child = line, CornerRadius = new CornerRadius(6), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right };
                box.SetResourceReference(Border.BackgroundProperty, "Raised");
                return box;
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
                    var one = new RadioButton { Style = (Style)Resources["Swatch"], ToolTip = o.Label, IsChecked = value == now };
                    if (colour) one.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
                    else
                    {
                        one.SetResourceReference(Control.BackgroundProperty, "Raised");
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
        var line = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var remove = Button("Remove " + w.M.Name, "Plain", delegate
        {
            string also = w.M.Parts.Count > 1 ? " It holds " + string.Join(" and ", w.M.Parts.ConvertAll(delegate(Part p) { return p.Name; })) + "." : "";
            Ask("Remove " + w.M.Name + "?", "The program goes away." + also + " Your settings and history stay on this PC, so adding it again brings them back.", "Remove", delegate { pending.Clear(); hub.Remove(w); });
        });
        line.Children.Add(To(remove, Dock.Right));
        line.Children.Add(Text("Version " + w.M.Version, 12, "Muted", false));
        var box = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 0) };
        box.SetResourceReference(Border.BorderBrushProperty, "Rule");
        foot.Children.Add(box);
    }

    // ---- more pills ----

    void MorePage()
    {
        var offers = hub.NewPills();
        string state = "more/" + hub.Adding + "/" + hub.Checking + hub.CheckProblem + string.Join(",", offers.ConvertAll(delegate(Offer o) { return o.Id + o.Version; })) + rows.Count;
        if (shown == state) return;
        Clear(state);
        head.Children.Add(Heading(rows.Count == 0 ? "No pills yet" : "Get more pills"));
        About(rows.Count == 0 ? "Add one, and it appears on your taskbar." : "A new pill is switched on as soon as it is here.");

        var lines = Group("Ready to add");
        foreach (var o in offers)
        {
            var offer = o;
            var icon = new Image { Width = 36, Height = 36, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            if (o.IconData != null)
                try { icon.Source = Decode(Convert.FromBase64String(o.IconData)); }
                catch (FormatException) { }
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Text(o.Name, 14, "Ink", true));
            words.Children.Add(Text(o.Description, 13, "Muted", false));
            var add = Button(hub.Adding == o.Id ? "Adding" : "Add", "Main", delegate
            {
                hub.Add(offer, delegate(string why) { Later(delegate { wanted = null; Say("The pill was not added", why); }); });
                wanted = offer.Id; // show it as soon as it is there
            });
            add.IsEnabled = hub.Adding == null;
            add.VerticalAlignment = VerticalAlignment.Center;
            add.Margin = new Thickness(12, 0, 0, 0);
            AutomationProperties.SetName(add, "Add " + o.Name);
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
            line.Children.Add(To(icon, Dock.Left));
            line.Children.Add(To(add, Dock.Right));
            line.Children.Add(words);
            lines.Children.Add(line);
        }
        if (offers.Count == 0)
        {
            var check = Button("Check now", "Plain", hub.CheckNow);
            check.IsEnabled = !hub.Checking;
            lines.Children.Add(Line(hub.Checking ? "Looking for new pills" : hub.CheckProblem ?? (rows.Count == 0 ? "Nothing was found yet" : "You have every pill there is"), hub.CheckProblem == null ? "New ones show up here." : null, check, false));
        }

        var file = Group("From a file");
        file.Children.Add(Line("Add a .pill file", "You can also drop it anywhere on this window.", Button("Choose a file", "Plain", ChooseFile), false));
        Arrange();
    }

    // ---- the hub's own settings ----

    void HubPage()
    {
        var update = hub.HubUpdate;
        var there = OnBar.Read();
        int locked = there.FindAll(delegate(OnBar p) { return p.Locked; }).Count;
        string state = "hub/" + hub.Checking + hub.CheckProblem + hub.Checked + hub.HubUpdating + hub.HubProblem + (update == null ? "" : update.Version.ToString()) + locked + "of" + there.Count;
        if (shown == state) return;
        Clear(state);
        head.Children.Add(Heading("Hub settings"));
        if (hub.HubProblem != null) Banner(hub.HubProblem, null, null, null);
        if (update != null)
            Banner("Pill Hub " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + Hub.Version + ". Your pills keep running.", hub.HubUpdating ? "Updating" : "Update", delegate { Flush(); hub.UpdateHub(); }).IsEnabled = !hub.HubUpdating;

        var bar = Group("On the taskbar");
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        var lockAll = Button("Lock all", "Plain", delegate { OnBar.LockAll(true); LookSoon(); });
        var freeAll = Button("Unlock all", "Plain", delegate { OnBar.LockAll(false); LookSoon(); });
        lockAll.IsEnabled = locked < there.Count;
        freeAll.IsEnabled = locked > 0;
        freeAll.Margin = new Thickness(8, 0, 0, 0);
        both.Children.Add(lockAll);
        both.Children.Add(freeAll);
        bar.Children.Add(Line("Position of the pills", there.Count == 0 ? "No pill is on the taskbar now." : (locked == 0 ? "None is locked" : locked == there.Count ? "All are locked" : locked + " of " + there.Count + " are locked")
            + ". Drag a pill left or right to move it, right-click it to lock only that one.", both, false));

        var updates = Group("Updates");
        string last = hub.Checking ? "Checking" : hub.CheckProblem ?? (hub.Checked == DateTime.MinValue ? "Not checked yet." : hub.Updates().Count + (update == null ? 0 : 1) == 0
            ? "Everything is up to date. Checked at " + hub.Checked.ToString("t", CultureInfo.CurrentCulture) + "." : "Updates are ready.");
        var check = Button("Check now", "Plain", hub.CheckNow);
        check.IsEnabled = !hub.Checking;
        updates.Children.Add(Line("Updates and new pills", last, check, false));
        var auto = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = hub.Config.AutoUpdate };
        OnTurn(auto, delegate(bool on) { hub.Config.AutoUpdate = on; hub.Do(hub.Config.Save); });
        updates.Children.Add(Line("Install pill updates automatically", "Otherwise you get a notice and choose when.", auto, false));

        var pc = Group("This PC");
        var start = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = hub.StartsWithWindows };
        OnTurn(start, delegate(bool on)
        {
            try { hub.StartsWithWindows = on; }
            catch (UnauthorizedAccessException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            catch (System.Security.SecurityException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            start.IsChecked = hub.StartsWithWindows;
        });
        pc.Children.Add(Line("Start with Windows", "Your pills are there when you sign in.", start, false));
        pc.Children.Add(Line("Pill Hub folder", hub.Root, Button("Open folder", "Plain", delegate { using (Process.Start("explorer.exe", "\"" + hub.Root + "\"")) { } }), false));
        var version = Text("Pill Hub " + Hub.Version, 12, "Muted", false);
        version.Margin = new Thickness(0, 10, 0, 0);
        foot.Children.Add(version);
        Arrange();
    }

    // the pills answer in a moment
    void LookSoon()
    {
        var soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        soon.Tick += delegate { soon.Stop(); Refresh(); };
        soon.Start();
    }

    // ---- questions ----

    void Later(Action action) { Dispatcher.BeginInvoke(action); }

    void Say(string title, string text) { Ask(title, text, null, null); }

    void Ask(string title, string text, string yes, Action run)
    {
        var box = new StackPanel();
        var top = Text(title, 20, "Ink", true);
        top.FontFamily = Display;
        box.Children.Add(top);
        var words = Text(text, 14, "Muted", false);
        words.Margin = new Thickness(0, 8, 0, 20);
        box.Children.Add(words);
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var no = Button(yes == null ? "Close" : "Cancel", "Plain", delegate { Uncover(); });
        line.Children.Add(no);
        Button first = no;
        if (yes != null)
        {
            first = Button(yes, "Main", delegate { Uncover(); run(); });
            first.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(first);
        }
        box.Children.Add(line);
        cover.Children.Clear();
        var sheet = new Border { Child = box, Width = 460, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(26, 22, 22, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sheet.SetResourceReference(Border.BackgroundProperty, "Page");
        sheet.SetResourceReference(Border.BorderBrushProperty, "Edge");
        cover.Children.Add(sheet);
        KeyboardNavigation.SetTabNavigation(cover, KeyboardNavigationMode.Cycle);
        cover.Visibility = Visibility.Visible;
        if (askedFrom == null) askedFrom = Keyboard.FocusedElement;
        first.Focus();
    }

    IInputElement askedFrom; // the keyboard returns there

    void Uncover()
    {
        cover.Visibility = Visibility.Collapsed;
        if (askedFrom != null) Keyboard.Focus(askedFrom);
        askedFrom = null;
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
                Later(delegate { ShowPill(w.M.Id); });
            });
        });
    }
}
