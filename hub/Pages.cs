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
    readonly Dictionary<Widget, Dictionary<Setting, string>> pending = new Dictionary<Widget, Dictionary<Setting, string>>();
    Widget readFor;
    Part readPart;
    string read; // the settings on the page, as they were read
    string shown = "", headState = "";
    bool stale; // the settings of the page were changed somewhere else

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
        if (at == Place.Appearance) { AppearancePage(); return; }
        var row = Selected();
        var w = row == null ? null : hub.Find(row.Id);
        var part = w == null ? null : PartOf(w, row.PartId);
        if (at == Place.More || part == null) { MorePage(); return; }

        string key = w.M.Id + "/" + part.Id + "/" + w.M.Version + "/" + w.Revision;
        if (key != shown || stale)
        {
            stale = false;
            Clear(key);
            BuildSettings(w, part);
            BuildFoot(w);
        }
        var update = hub.UpdateFor(w);
        var window = OnBar.Of(OnBar.Read(), w, part);
        string state = key + (w.Busy != null) + "|" + w.Problem + "|" + w.Standalone + "|" + (update == null ? "" : update.Version + w.Busy) + "|" + w.Running + (window != null && window.NoRoom);
        if (state == headState) return;
        headState = state;
        head.Children.Clear();
        Button open = null;
        if (w.M.OpenLabel != null)
        {
            open = Button(w.M.OpenLabel, "Plain", delegate { hub.OpenOwnWindow(w); });
            open.IsEnabled = w.Running && w.Busy == null;
            if (!w.Running) open.ToolTip = "Switch it on first";
            ToolTipService.SetShowOnDisabled(open, true);
        }
        Introduce(part.Name, part.Description, open);

        if (w.Busy != null && update == null) return;
        if (w.Busy == null && w.Standalone != null)
            Banner(true, "A copy outside Pill Hub is in use", "It is in " + Path.GetDirectoryName(w.Standalone) + ". Move it in to switch, change and update it here. Its settings come along.", "Move it in", delegate { AskToMoveIn(w); });
        else if (w.Busy == null && w.Problem != null)
            Banner(true, w.Problem, null, File.Exists(w.Exe) ? "Start it again" : null, delegate { hub.Restart(w); });
        else if (w.Busy == null && w.Running && window != null && window.NoRoom)
            Banner(true, "There is no room for it on the taskbar", "It comes back by itself when there is. Close an app, or switch off another pill.", null, null);
        if (update != null)
            Banner(false, "Version " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + w.M.Version + ".", w.Busy ?? "Update", delegate { Flush(); hub.Update(w); }).IsEnabled = w.Busy == null;
    }

    // The top of every page: what it is about, and what that is good for. The words are for somebody who sees it for the first time.
    void Introduce(string name, string about, Button open)
    {
        var top = new DockPanel { LastChildFill = true, MinHeight = 38 };
        if (open != null)
        {
            open.VerticalAlignment = VerticalAlignment.Center;
            open.Margin = new Thickness(20, 4, 0, 0);
            top.Children.Add(To(open, Dock.Right));
        }
        top.Children.Add(Heading(name));
        head.Children.Add(top);
        var words = Text(about, 16, "Ink", false);
        words.Margin = new Thickness(0, 8, 0, 0);
        words.MaxWidth = 660;
        words.LineHeight = 24;
        words.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children.Add(words);
    }

    // "netspeed/speed/1.3.0/0" -> "netspeed/speed", "more/..." -> "more"
    static string Page(string key)
    {
        var parts = key.Split('/');
        return parts.Length != 4 || parts[0] == "more" || parts[0] == "hub" || parts[0] == "appearance" ? parts[0] : parts[0] + "/" + parts[1];
    }

    void Clear(string key)
    {
        Flush();
        bool other = Page(key) != Page(shown); // the same one stays where it is, also when it is built anew
        readFor = null;
        shown = key;
        headState = "";
        head.Children.Clear();
        body.Children.Clear();
        foot.Children.Clear();
        if (!other) return;
        Wheel.Stop(page);
        page.ScrollToTop();
        if (Look.Moves && IsLoaded) content.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(130)));
    }

    Button Banner(bool warn, string title, string text, string action, Action run)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(title, 14, "Ink", false));
        if (text != null) { var t = Text(text, 13, "Muted", false); t.Margin = new Thickness(0, 3, 0, 0); words.Children.Add(t); }
        var line = new DockPanel();
        var sign = Sign(warn ? "\uE7BA" : "\uE896", 16);
        sign.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warn" : "Accent");
        sign.Margin = new Thickness(0, 0, 16, 0);
        line.Children.Add(To(sign, Dock.Left));
        var button = Button(action ?? "", "Main", run);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(16, 0, 0, 0);
        if (action != null) line.Children.Add(To(button, Dock.Right));
        line.Children.Add(words);
        var box = new Border { Child = line, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 12, 13), Margin = new Thickness(0, 22, 0, 0) };
        box.SetResourceReference(Border.BackgroundProperty, "Panel");
        box.SetResourceReference(Border.BorderBrushProperty, warn ? "Warn" : "PanelEdge");
        head.Children.Add(box);
        return button;
    }

    // ---- sections: the name and what it is for, and beside it a line for each setting ----

    StackPanel Group(string name, string about) { return Group(name, about, body); }

    StackPanel Group(string name, string about, StackPanel where)
    {
        var words = new StackPanel();
        var title = Text(name, 16, "Ink", false);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        words.Children.Add(title);
        if (!string.IsNullOrEmpty(about)) { var t = Text(about, 12, "Muted", false); t.LineHeight = 17; t.Margin = new Thickness(0, 4, 0, 0); words.Children.Add(t); }
        var lines = new StackPanel();
        var box = new Border { Child = new Section(words, title, lines), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 22, 0, 12) };
        box.SetResourceReference(Border.BorderBrushProperty, "Rule");
        where.Children.Add(box);
        return lines;
    }

    // one more line, with a hairline to the one before
    static void Put(StackPanel lines, UIElement what)
    {
        bool first = lines.Children.Count == 0;
        var box = new Border { Child = what, Padding = new Thickness(0, first ? 0 : 11, 0, 11), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        box.SetResourceReference(Border.BorderBrushProperty, "Rule");
        lines.Children.Add(box);
    }

    // what the parts of the pill mean and what a click does, before anything can be set
    void HowItWorks(List<Option> uses, string hint)
    {
        if (uses.Count == 0 && hint == null) return;
        var lines = Group("How it works", null);
        foreach (var use in uses)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var what = Text(use.Value, 14, "Ink", false);
            what.Width = 104;
            what.LineHeight = 20;
            var does = Text(use.Label, 14, "Muted", false);
            what.VerticalAlignment = does.VerticalAlignment = VerticalAlignment.Top;
            does.LineHeight = 20;
            row.Children.Add(To(what, Dock.Left));
            row.Children.Add(does);
            lines.Children.Add(new Border { Child = row });
        }
        if (hint == null) return;
        var note = Text(hint, 14, "Muted", false);
        note.LineHeight = 20;
        note.Margin = new Thickness(0, 0, 0, 10);
        lines.Children.Add(new Border { Child = note });
    }

    string Values()
    {
        string all = "";
        foreach (var s in readFor.M.Settings)
            if (Shows(s, readPart)) all += SettingsFile.Read(readFor.Folder, s) + "\n";
        return all;
    }

    // on the page of this pill; how it looks is on the page Appearance, with that of the other pills
    static bool Shows(Setting s, Part part) { return (s.Part == null || s.Part == part.Id) && !PillLook.Includes(s); }

    void BuildSettings(Widget w, Part part)
    {
        readFor = w;
        readPart = part;
        read = Values();
        lineOf.Clear();
        HowItWorks(part.Uses, w.M.Hint);
        string name = null, about;
        StackPanel lines = null;
        foreach (var s in w.M.Settings)
        {
            if (!Shows(s, part)) continue;
            if (s.Group != name || lines == null)
            {
                name = s.Group;
                lines = Group(name == "" ? "Settings" : name, w.M.Groups.TryGetValue(name, out about) ? about : null);
            }
            var setting = s;
            Put(lines, lineOf[s] = Line(s.Label, s.Help, Editor(s, ValueOf(w, s), false, v => Change(w, setting, v)), s.Kind != "toggle"));
        }
        UseLines(w);
    }

    readonly Dictionary<Setting, Line> lineOf = new Dictionary<Setting, Line>(); // on the page now

    // which settings do something, now that another one may have been changed
    void UseLines(Widget w)
    {
        foreach (var pair in lineOf)
        {
            if (pair.Key.Needs == null) continue;
            var other = w.M.Settings.Find(delegate(Setting s) { return s.Key == pair.Key.Needs && s.Part == pair.Key.Part; });
            if (other == null) continue;
            string now = ValueOf(w, other);
            pair.Value.Use(pair.Key.NeedsOneOf.Exists(delegate(string v) { return string.Equals(v, now, StringComparison.OrdinalIgnoreCase); }));
        }
    }

    // "fills": the control has several parts, and is as wide as the column of the controls
    Line Line(string label, string help, FrameworkElement control, bool fills)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Text(label, 14, "Ink", false);
        words.Children.Add(name);
        if (help != null) { var h = Text(help, 12, "Muted", false); h.LineHeight = 17; h.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(h); }
        if (control != null && !(control is Button)) AutomationProperties.SetName(control, label); // a button says itself what it does
        if (control != null && help != null) AutomationProperties.SetHelpText(control, help);
        return new Line(words, control, fills);
    }

    // do all these words fit beside each other in the narrowest column? else they become a list
    bool FitBeside(List<Option> options)
    {
        double wide = 4;
        foreach (var o in options)
        {
            var t = Text(o.Label, 13, "Ink", false);
            t.TextWrapping = TextWrapping.NoWrap;
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            wide += t.DesiredSize.Width + 12;
        }
        return wide <= narrowest;
    }

    static readonly double narrowest = global::Line.Control(0);

    void Change(Widget w, Setting s, string value)
    {
        QueueValue(w, s, value);
        UseLines(w);
        save.Stop();
        save.Start();
    }

    // several quick changes are saved together, so the pill restarts only once
    void Flush()
    {
        save.Stop();
        if (pending.Count == 0) return;
        foreach (var entry in pending)
        {
            var batch = entry.Value;
            foreach (var change in batch) saving[change.Key] = change.Value;
            hub.Apply(entry.Key, batch);
            hub.Do(delegate { Later(delegate
            {
                foreach (var change in batch)
                {
                    string value;
                    if (saving.TryGetValue(change.Key, out value) && value == change.Value) saving.Remove(change.Key);
                }
            }); });
        }
        pending.Clear();
    }

    static bool IsColour(string value, out int rgb) // "#RRGGBB", or one number
    {
        return value.StartsWith("#")
            ? int.TryParse(value.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)
            : int.TryParse(value, out rgb);
    }

    // the words beside each other, in one field
    Border Segments(Share line)
    {
        var box = new Border { Child = line, CornerRadius = new CornerRadius(6), Height = 32, Padding = new Thickness(2) };
        box.SetResourceReference(Border.BackgroundProperty, "Raised");
        return box;
    }

    // "mixed": the pills that the control is for have different values, so it shows none. "now" is then the first one's.
    FrameworkElement Editor(Setting s, string now, bool mixed, Action<string> change)
    {
        switch (s.Kind)
        {
            case "toggle":
            {
                string off = s.Options[0].Value, on = s.Options[1].Value;
                var box = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = !mixed && string.Equals(now, on, StringComparison.OrdinalIgnoreCase) };
                OnTurn(box, delegate(bool turned) { change(turned ? on : off); });
                return box;
            }
            case "choice":
            {
                if (s.Options.Count > 5 || !FitBeside(s.Options))
                {
                    var combo = new ComboBox { IsTextSearchEnabled = true };
                    foreach (var o in s.Options) combo.Items.Add(o.Label);
                    combo.SelectedIndex = mixed ? -1 : s.Options.FindIndex(delegate(Option o) { return string.Equals(o.Value, now, StringComparison.OrdinalIgnoreCase); });
                    combo.SelectionChanged += delegate { if (combo.SelectedIndex >= 0) change(s.Options[combo.SelectedIndex].Value); };
                    return combo;
                }
                var line = new Share(false);
                foreach (var o in s.Options)
                {
                    string value = o.Value;
                    var one = new RadioButton { Content = o.Label, Style = (Style)Resources["Segment"], IsChecked = !mixed && string.Equals(value, now, StringComparison.OrdinalIgnoreCase) };
                    AutomationProperties.SetName(one, o.Label);
                    one.Checked += delegate { change(value); };
                    line.Children.Add(one);
                }
                return Segments(line);
            }
            case "color":
            {
                var line = new Share(true);
                int rgb;
                var dots = new List<Option>(s.Options);
                // one that was picked in the pill itself, so that the page never looks as if nothing was chosen
                if (!mixed && !dots.Exists(delegate(Option o) { return o.Value == now; }) && IsColour(now, out rgb)) dots.Add(new Option { Value = now, Label = "Your own colour" });
                foreach (var o in dots)
                {
                    string value = o.Value;
                    bool colour = IsColour(value, out rgb);
                    var one = new RadioButton { Style = (Style)Resources["Swatch"], ToolTip = o.Label, IsChecked = !mixed && value == now };
                    if (colour) one.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
                    else
                    {
                        one.SetResourceReference(Control.BackgroundProperty, "Raised");
                        one.Content = Text("A", 12, "Ink", false);
                    }
                    AutomationProperties.SetName(one, o.Label);
                    one.Checked += delegate { change(value); };
                    line.Children.Add(one);
                }
                return line;
            }
            case "number":
            {
                int value;
                if (!int.TryParse(now, out value)) int.TryParse(s.Default, out value);
                var box = new TextBox { Text = mixed ? "Mixed" : value.ToString(CultureInfo.InvariantCulture), Style = (Style)Resources["Bare"], MinWidth = 40, TextAlignment = TextAlignment.Center, MaxLength = 7 };
                AutomationProperties.SetName(box, s.Label);
                Action<int> set = delegate(int n)
                {
                    n = Math.Max(s.Min, Math.Min(s.Max, n));
                    box.Text = n.ToString(CultureInfo.InvariantCulture);
                    bool differs = n != value || mixed;
                    value = n;
                    mixed = false;
                    if (differs) change(box.Text);
                };
                Action typed = delegate
                {
                    int n;
                    if (int.TryParse(box.Text, out n)) set(n);
                    else if (mixed) box.Text = "Mixed";
                    else set(value);
                };
                box.LostKeyboardFocus += delegate { typed(); };
                box.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) typed(); };
                var less = Button("\uE738", "Step", delegate { typed(); set(value - s.Step); });
                var plus = Button("\uE710", "Step", delegate { typed(); set(value + s.Step); });
                AutomationProperties.SetName(less, s.Label + ", less");
                AutomationProperties.SetName(plus, s.Label + ", more");
                // one control: less, the number with its unit, more
                var line = new DockPanel();
                line.Children.Add(To(less, Dock.Left));
                line.Children.Add(To(plus, Dock.Right));
                if (s.Unit.Length > 0 && !mixed) // they meet in the middle, so that they are read together
                {
                    var middle = new Grid();
                    middle.ColumnDefinitions.Add(new ColumnDefinition());
                    middle.ColumnDefinitions.Add(new ColumnDefinition());
                    var unit = Text(s.Unit, 13, "Muted", false);
                    unit.Margin = new Thickness(s.Unit == "%" ? -3 : 1, 0, 0, 0);
                    Grid.SetColumn(unit, 1);
                    box.TextAlignment = TextAlignment.Right;
                    middle.Children.Add(box);
                    middle.Children.Add(unit);
                    line.Children.Add(middle);
                }
                else line.Children.Add(box);
                return new ContentControl { Content = line, Style = (Style)Resources["Field"], Focusable = false, IsTabStop = false };
            }
            default:
            {
                var box = new TextBox { Text = now };
                box.TextChanged += delegate { change(box.Text); };
                return box;
            }
        }
    }

    void BuildFoot(Widget w)
    {
        string names = string.Join(" and ", w.M.Parts.ConvertAll(delegate(Part p) { return p.Name; }));
        var remove = Button("Remove", "Plain", delegate
        {
            string also = w.M.Parts.Count > 1 ? " It holds " + names + "." : "";
            Ask("Remove " + w.M.Name + "?", "The program goes away." + also + " Your settings and history stay on this PC, so adding it again brings them back.", "Remove", delegate { pending.Clear(); hub.Remove(w); });
        });
        AutomationProperties.SetName(remove, "Remove " + w.M.Name);
        Put(Group("About", null, foot), Line(w.M.Name + " " + w.M.Version, (w.M.Parts.Count > 1 ? "One program for " + names + ". " : "") + "Your settings stay on this PC when you remove it.", remove, false));
    }

    // ---- more pills ----

    void MorePage()
    {
        var offers = hub.NewPills();
        string state = "more/" + hub.Adding + "/" + hub.Checking + hub.CheckProblem + string.Join(",", offers.ConvertAll(delegate(Offer o) { return o.Id + o.Version; })) + rows.Count;
        if (shown == state) return;
        Clear(state);
        Introduce(rows.Count == 0 ? "No pills yet" : "Get more pills", rows.Count == 0 ? "Pills are small tools that live on your taskbar. Add one, and it appears there at once." : "Pills are small tools that live on your taskbar. A new one appears there as soon as it is added.", null);

        var lines = Group("Ready to add", "From Pill Hub's own list.");
        foreach (var o in offers)
        {
            var offer = o;
            var icon = new Image { Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            if (o.IconData != null)
                try { icon.Source = Decode(Convert.FromBase64String(o.IconData)); }
                catch (FormatException) { }
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Text(o.Name, 14, "Ink", false));
            words.Children.Add(Text(o.Description, 12, "Muted", false));
            var add = Button(hub.Adding == o.Id ? "Adding" : "Add", "Main", delegate
            {
                hub.Add(offer, delegate(string why) { Later(delegate { wanted = null; Say("The pill was not added", why); }); });
                wanted = offer.Id; // show it as soon as it is there
            });
            add.IsEnabled = hub.Adding == null;
            add.VerticalAlignment = VerticalAlignment.Center;
            add.Margin = new Thickness(12, 0, 0, 0);
            AutomationProperties.SetName(add, "Add " + o.Name);
            var line = new DockPanel();
            line.Children.Add(To(icon, Dock.Left));
            line.Children.Add(To(add, Dock.Right));
            line.Children.Add(words);
            Put(lines, line);
        }
        if (offers.Count == 0)
        {
            var check = Button("Check now", "Plain", hub.CheckNow);
            check.IsEnabled = !hub.Checking;
            Put(lines, Line(hub.Checking ? "Looking for new pills" : hub.CheckProblem ?? (rows.Count == 0 ? "Nothing was found yet" : "You have every pill there is"), hub.CheckProblem == null ? "New ones show up here." : null, check, false));
        }

        var file = Group("From a file", "Only add a pill if you trust the person who made it.");
        Put(file, Line("Add a .pill file", "You can also drop it anywhere on this window.", Button("Choose a file", "Plain", ChooseFile), false));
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
        Introduce("Hub settings", "What counts for all your pills together: where they lie on the taskbar, how they are kept up to date, and whether they start with Windows.", null);
        if (hub.HubProblem != null) Banner(true, hub.HubProblem, null, null, null);
        if (update != null)
            Banner(false, "Pill Hub " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + Hub.Version + ". Your pills keep running.", hub.HubUpdating ? "Updating" : "Update", delegate { Flush(); hub.UpdateHub(); }).IsEnabled = !hub.HubUpdating;

        var bar = Group("On the taskbar", "Drag a pill left or right to move it.");
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        var lockAll = Button("Lock all", "Plain", delegate { OnBar.LockAll(true); LookSoon(); });
        var freeAll = Button("Unlock all", "Plain", delegate { OnBar.LockAll(false); LookSoon(); });
        lockAll.IsEnabled = locked < there.Count;
        freeAll.IsEnabled = locked > 0;
        freeAll.Margin = new Thickness(8, 0, 0, 0);
        both.Children.Add(lockAll);
        both.Children.Add(freeAll);
        Put(bar, Line("Position of the pills", there.Count == 0 ? "No pill is on the taskbar now." : (locked == 0 ? "None is locked" : locked == there.Count ? "All are locked" : locked + " of " + there.Count + " are locked")
            + ". A locked pill cannot be dragged away by accident.", both, false));

        var updates = Group("Updates", "Your settings stay when a pill is updated.");
        string last = hub.Checking ? "Checking" : hub.CheckProblem ?? (hub.Checked == DateTime.MinValue ? "Not checked yet." : hub.Updates().Count + (update == null ? 0 : 1) == 0
            ? "Everything is up to date. Checked at " + hub.Checked.ToString("t", CultureInfo.CurrentCulture) + "." : "Updates are ready.");
        var check = Button("Check now", "Plain", hub.CheckNow);
        check.IsEnabled = !hub.Checking;
        Put(updates, Line("Updates and new pills", last, check, false));
        var auto = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = hub.Config.AutoUpdate };
        OnTurn(auto, delegate(bool on) { hub.Config.AutoUpdate = on; hub.Do(hub.Config.Save); });
        Put(updates, Line("Install pill updates automatically", "Otherwise you get a notice and choose when.", auto, false));

        var pc = Group("This PC", null);
        var start = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = hub.StartsWithWindows };
        OnTurn(start, delegate(bool on)
        {
            try { hub.StartsWithWindows = on; }
            catch (UnauthorizedAccessException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            catch (System.Security.SecurityException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            start.IsChecked = hub.StartsWithWindows;
        });
        Put(pc, Line("Start with Windows", "Your pills are there when you sign in.", start, false));
        Put(pc, Line("The short tour", "How to place, stack and open your pills.", Button("Show", "Plain", ShowTour), false));
        Put(Group("About", null, foot), Line("Pill Hub " + Hub.Version, hub.Root, Button("Open folder", "Plain", delegate { using (Process.Start("explorer.exe", "\"" + hub.Root + "\"")) { } }), false));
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
        var top = Text(title, 20, "Ink", false);
        box.Children.Add(top);
        var words = Text(text, 13, "Muted", false);
        words.LineHeight = 19;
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
        Cover(box, first);
    }

    // a sheet over the window, with the keyboard on one of its controls
    void Cover(UIElement box, IInputElement first)
    {
        cover.Children.Clear();
        var sheet = new Border { Child = box, Width = 460, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(26, 22, 22, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sheet.SetResourceReference(Border.BackgroundProperty, "Panel");
        sheet.SetResourceReference(Border.BorderBrushProperty, "Rule");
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
        if (touring) { touring = false; hub.Config.Toured = true; hub.Do(hub.Config.Save); }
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
        try { m = Hub.Look(file); }
        catch (HubException e) { Say("The pill was not added", e.Message); return; }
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
