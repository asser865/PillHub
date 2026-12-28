// What the window shows under the bar: the open pill with its pages, all pills, and the settings of the hub itself. Every pill
// has its pages in the same order: how it works, its own settings, how it looks, its place on the taskbar.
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
using System.Windows.Media.Imaging;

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
        if (string.IsNullOrEmpty(name) || had.IsDescendantOf(content) || Page(before) != Page(shown)) return;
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

    // what is at the left: the name of a page, its sign, and the words of a badge
    class Tab { public string Name, Sign, Note; }

    string tab, whoIs = "", whoTabs = ""; // the open page, and what the left side was made for
    bool fillingTabs;
    CheckBox whoSwitch;
    Border stage;
    TextBlock whoAbout;
    Image stagePicture;
    Button whoOpen;

    void ShowPage()
    {
        var row = Selected();
        var w = at != Place.Pill || row == null ? null : hub.Find(row.Id);
        var part = w == null ? null : PartOf(w, row.PartId);
        if (at == Place.Pill && part == null) at = Place.All;
        Colour(at == Place.All ? Look.OfAll : at == Place.Pill ? Look.LampOf(part.Id.Length == 0 ? w.M.Id : w.M.Id + "/" + part.Id, part.Light) : Look.OfHub);
        if ((left.Visibility == Visibility.Visible) == (at == Place.All)) Arrange();
        if (at == Place.All) { if (Listed) GuidePage(); else AllPage(); return; }
        if (at != Place.Pill)
        {
            HubSide();
            if (at == Place.Report) ReportPage(); else HubPage();
            return;
        }
        PillSide(row, w, part);
        var window = WindowOf(OnBar.Read(), w, part);
        string key = w.M.Id + "/" + part.Id + "/" + w.M.Version + "/" + w.Revision + "/" + tab;
        if (tab == Bar) key += "/" + (window == null) + (window != null && window.Shares) + (window != null && window.Fits) + (window != null && window.Locked) + (row.Mates == null ? "" : string.Join("+", row.Mates.ConvertAll(NameOf)));
        if (key != shown || stale)
        {
            stale = false;
            Clear(key);
            BuildPage(row, w, part, window);
        }
        var update = hub.UpdateFor(w);
        string state = key + (w.Busy != null) + "|" + w.Problem + "|" + w.Standalone + "|" + (update == null ? "" : update.Version + w.Busy) + "|" + w.Running + (window != null && window.NoRoom);
        if (state == headState) return;
        headState = state;
        head.Children.Clear();
        if (w.Busy != null && update == null) return;
        if (w.Busy == null && w.Standalone != null)
            Banner(true, "A copy outside Pill Hub is in use", "It is in " + Path.GetDirectoryName(w.Standalone) + ". Move it in to switch, change and update it here. Its settings come along.", "Move it in", delegate { AskToMoveIn(w); });
        else if (w.Busy == null && w.Problem != null)
            Banner(true, w.Problem, null, File.Exists(w.Exe) ? "Start it again" : null, delegate { hub.Restart(w); });
        else if (w.Busy == null && w.Running && window != null && window.NoRoom)
            Banner(true, "There is no room for it on the taskbar", "It comes back by itself when there is. Close an app, or switch off another pill.", null, null);
        if (update != null)
            Banner(false, w.M.Name + " " + update.Version + " is ready", update.Notes.Length > 0 ? update.Notes : "You have " + w.M.Version + ".", w.Busy ?? "Update", delegate { Flush(); hub.Update(w); }).IsEnabled = w.Busy == null;
    }

    // ---- the left side ----

    const string First = "How it works", LookTab = "Look", Bar = "Taskbar", About = "About"; // the pages that every pill has

    // The names of the pages. The open one stays open while the pill is the same.
    void Fill(List<Tab> pages)
    {
        if (!pages.Exists(delegate(Tab t) { return t.Name == tab; })) tab = pages[0].Name;
        string state = tab;
        foreach (var t in pages) state += "|" + t.Name + t.Note;
        if (state == whoTabs) return;
        whoTabs = state;
        fillingTabs = true;
        for (int i = 0; i < pages.Count; i++)
        {
            if (i == tabs.Items.Count) tabs.Items.Add(new ListBoxItem { Style = (Style)Resources["Tab"] });
            var item = (ListBoxItem)tabs.Items[i];
            string looks = pages[i].Name + "|" + pages[i].Note;
            if ((string)item.Tag != pages[i].Name || AutomationProperties.GetName(item) != looks.TrimEnd('|').Replace("|", ", "))
            {
                var line = Signed(pages[i].Sign, pages[i].Name, 13.5);
                ((TextBlock)line.Children[0]).Style = (Style)Resources["TabSign"];
                if (pages[i].Note != null) line.Children.Add(Badge(pages[i].Note));
                item.Content = line;
                item.Tag = pages[i].Name;
                AutomationProperties.SetName(item, looks.TrimEnd('|').Replace("|", ", "));
            }
        }
        while (tabs.Items.Count > pages.Count) tabs.Items.RemoveAt(tabs.Items.Count - 1);
        tabs.SelectedIndex = pages.FindIndex(delegate(Tab t) { return t.Name == tab; });
        fillingTabs = false;
        Fold();
    }

    static List<Tab> PagesOf(Widget w, Part part)
    {
        var pages = new List<Tab>();
        if (part.Uses.Count > 0 || w.M.Hint != null) pages.Add(new Tab { Name = First, Sign = "\uE946" });
        bool looks = false;
        foreach (var s in w.M.Settings)
        {
            if (s.Part != null && s.Part != part.Id) continue;
            if (PillLook.Includes(s)) { looks = true; continue; }
            string name = GroupOf(s), sign;
            if (name != Bar && !pages.Exists(delegate(Tab t) { return t.Name == name; })) pages.Add(new Tab { Name = name, Sign = w.M.Signs.TryGetValue(s.Group, out sign) ? sign : "\uE713" });
        }
        if (looks) pages.Add(new Tab { Name = LookTab, Sign = "\uE790" });
        pages.Add(part.Preview == null ? new Tab { Name = About, Sign = "\uE8EC" } : new Tab { Name = Bar, Sign = "\uE759" });
        return pages;
    }

    static string GroupOf(Setting s) { return s.Group == "" || s.Group == First || s.Group == LookTab || s.Group == About ? "Settings" : s.Group; }

    void Side(string what)
    {
        whoIs = what;
        whoTabs = "";
        whoSwitch = null;
        whoOpen = null;
        stage = null;
        whoAbout = null;
        tabs.SelectedIndex = -1;
        var view = tabs.Parent as ScrollViewer;
        if (view != null) view.Content = null; // it is used again in the new one
        who.Children.Clear();
    }

    void EndSide(UIElement foot)
    {
        if (foot != null) who.Children.Add(To(foot, Dock.Bottom));
        var line = new Border { Child = Scroll(tabs), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 8), Margin = new Thickness(0, 12, 0, 0) };
        line.SetResourceReference(Border.BorderBrushProperty, "Rule");
        who.Children.Add(line);
        if (step == Own) // the guide is about the page beside it
        {
            line.Visibility = Visibility.Collapsed;
            if (foot != null) foot.Visibility = Visibility.Collapsed;
        }
        Arrange();
    }

    const double High = 98, Low = 56; // of the picture of the pill

    // The pages come first. In a low window the picture gives way to them, since the pill is on the bar above as well, then
    // the sentence about it, and then they stand closer together. Only what is still too long has to be scrolled.
    void Fold()
    {
        double rest = who.ActualHeight, wide = who.ActualWidth;
        if (rest <= 0 || who.Children.Count == 0) return; // it comes again when it has a size
        for (int i = 0; i < who.Children.Count - 1; i++) // the last one holds the pages
        {
            var child = (FrameworkElement)who.Children[i];
            if (child == stage || child == whoAbout) continue;
            child.Measure(new Size(wide, double.PositiveInfinity));
            rest -= child.DesiredSize.Height;
        }
        var box = (Border)who.Children[who.Children.Count - 1];
        bool pages = box.Visibility == Visibility.Visible;
        if (pages) rest -= box.Margin.Top + box.BorderThickness.Top + box.Padding.Top + box.Padding.Bottom;
        double about = 0, wanted = pages ? tabs.Items.Count * 39 : 0;
        if (whoAbout != null)
        {
            whoAbout.Visibility = Visibility.Visible;
            whoAbout.Measure(new Size(wide, double.PositiveInfinity));
            about = whoAbout.DesiredSize.Height;
            if (rest - about < wanted) { whoAbout.Visibility = Visibility.Collapsed; about = 0; }
        }
        double picture = stage == null ? 0 : rest - about - wanted - stage.Margin.Bottom;
        if (stage != null)
        {
            stage.Visibility = picture < Low || whoAbout != null && about == 0 ? Visibility.Collapsed : Visibility.Visible;
            stage.Height = Math.Max(Low, Math.Min(High, Math.Floor(picture)));
        }
        double high = rest < wanted ? 32 : 37;
        if (!high.Equals(Resources["TabHigh"])) Resources["TabHigh"] = high;
        ShowTab();
    }

    // the open one is always seen
    void ShowTab()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(delegate
        {
            var item = tabs.SelectedItem as FrameworkElement;
            if (item != null && item.IsVisible) item.BringIntoView();
        }));
    }

    TextBlock AboutIt(string words)
    {
        var t = Text(words, 13.5, "Muted", false);
        t.LineHeight = 19;
        t.Margin = new Thickness(0, 5, 0, 0);
        return t;
    }

    void PillSide(Row row, Widget w, Part part)
    {
        string what = w.M.Id + "/" + part.Id + "/" + w.M.Version + "/" + w.Revision;
        if (what != whoIs)
        {
            Side(what);
            stagePicture = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(14, 8, 14, 8), MaxHeight = part.Preview == null ? 40 : 48, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(stagePicture, BitmapScalingMode.HighQuality);
            // the light of the pill comes from below it
            var glow = new Border { CornerRadius = new CornerRadius(14) };
            glow.SetResourceReference(Border.BackgroundProperty, "StageGlow");
            var both = new Grid();
            both.Children.Add(glow);
            both.Children.Add(stagePicture);
            stage = new Border { Child = both, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 0, 14) };
            stage.SetResourceReference(Border.BackgroundProperty, "Slot");
            who.Children.Add(To(stage, Dock.Top));
            who.Children.Add(To(Heading(part.Name, 26, AutomationHeadingLevel.Level1), Dock.Top));
            who.Children.Add(To(whoAbout = AboutIt(part.Description), Dock.Top));
            var line = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            whoSwitch = SwitchOf(row, part.Name);
            line.Children.Add(To(Text(part.Preview == null ? "Switched on" : "On the taskbar", 14, "Ink", false), Dock.Left));
            line.Children.Add(To(whoSwitch, Dock.Right));
            who.Children.Add(To(line, Dock.Top));
            Set(whoSwitch, hub.IsOn(w, part) && w.Standalone == null, w.Busy == null);
            if (w.M.OpenLabel != null)
            {
                whoOpen = Button(w.M.OpenLabel, "Main", delegate { hub.OpenOwnWindow(w); });
                whoOpen.Height = 42;
                whoOpen.FontSize = 14;
                ToolTipService.SetShowOnDisabled(whoOpen, true);
            }
            EndSide(whoOpen);
        }
        if (whoOpen != null)
        {
            whoOpen.IsEnabled = w.Running && w.Busy == null;
            whoOpen.ToolTip = w.Running ? null : "Switch it on first";
        }
        stagePicture.Source = row.Picture.Source;
        stagePicture.Opacity = hub.IsOn(w, part) || w.Standalone != null ? 1 : 0.5;
        Fill(PagesOf(w, part));
    }

    void HubSide()
    {
        if (whoIs != "hub")
        {
            Side("hub");
            who.Children.Add(To(Heading("Settings", 26, AutomationHeadingLevel.Level1), Dock.Top));
            who.Children.Add(To(whoAbout = AboutIt("For Pill Hub and all pills together."), Dock.Top));
            EndSide(Star());
        }
        int updates = hub.Updates().Count + (hub.HubUpdate == null ? 0 : 1);
        var pages = new List<Tab> { new Tab { Name = "Updates", Sign = "\uE896", Note = updates == 0 ? null : "" + updates } };
        pages.Add(new Tab { Name = NewsTab, Sign = "\uE781" });
        if (hub.Looks().Count > 0) pages.Add(new Tab { Name = LookTab, Sign = "\uE790" });
        pages.Add(new Tab { Name = "This PC", Sign = "\uE7F8" });
        pages.Add(new Tab { Name = "Help", Sign = "\uE897" });
        Fill(pages);
    }

    // Asks for a star, and only opens the page: the star itself is given there, by the user.
    FrameworkElement Star()
    {
        var both = new StackPanel();
        var words = Text("Do you like Pill Hub? A star on GitHub helps other people find it. It is free, and needs a GitHub account.", 12.5, "Muted", false);
        words.LineHeight = 17;
        words.Margin = new Thickness(0, 0, 0, 12);
        both.Children.Add(words);
        both.Children.Add(StarButton());
        return both;
    }

    Button StarButton()
    {
        var b = Button("", "Plain", delegate { Open(Installed.Page); });
        b.Content = Signed("\uE734", "Star on GitHub", 14);
        b.Height = 42;
        b.ToolTip = "Opens the page of Pill Hub in your browser. Press Star there.";
        AutomationProperties.SetName(b, "Star on GitHub");
        return b;
    }

    // a page on the internet, in the user's own browser
    void Open(string address)
    {
        try { using (Process.Start(address)) { } }
        catch (System.ComponentModel.Win32Exception) { Say("The page did not open", "Its address is " + address); }
    }

    // The page without what changes on it: "netspeed/speed/1.3.0/0/Look" -> "netspeed/speed/Look", "hub/Updates/..." -> "hub/Updates"
    static string Page(string key)
    {
        var parts = key.Split('/');
        return parts[0] == "all" || parts[0] == "guide" || parts[0] == "report" || parts.Length < 2 ? parts[0] : parts[0] == "hub" || parts.Length < 5 ? parts[0] + "/" + parts[1] : parts[0] + "/" + parts[1] + "/" + parts[4];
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
        foreach (var row in rows) { row.Switch = null; row.State = null; row.Open = null; row.Ring = null; }
        if (!other) return;
        Wheel.Stop(page);
        page.ScrollToTop();
        if (Look.Moves && IsLoaded) content.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(130)));
    }

    Button Banner(bool warn, string title, string text, string action, Action run)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(title, 14, "Ink", true));
        if (text != null) { var t = Text(text, 12.5, "Ink", false); t.LineHeight = 17; t.Margin = new Thickness(0, 3, 0, 0); words.Children.Add(t); }
        var line = new DockPanel();
        var sign = Sign(warn ? "\uE7BA" : "\uE896", 20);
        sign.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warn" : "AccentInk");
        sign.Margin = new Thickness(0, 0, 16, 0);
        line.Children.Add(To(sign, Dock.Left));
        var button = Button(action ?? "", "Main", run);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(16, 0, 0, 0);
        if (action != null) line.Children.Add(To(button, Dock.Right));
        line.Children.Add(words);
        var box = new Border { Child = line, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(16, 13, 14, 14), Margin = new Thickness(0, 0, 0, 20) };
        box.SetResourceReference(Border.BackgroundProperty, warn ? "WarnBack" : "AccentBack");
        box.SetResourceReference(Border.BorderBrushProperty, warn ? "Warn" : "AccentEdge");
        head.Children.Add(box);
        return button;
    }

    // ---- a page: its name, what it is for, and a line for each setting ----

    StackPanel Group(string name, string about)
    {
        var all = new StackPanel { Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 26, 0, 0) };
        all.Children.Add(Heading(name, 20, AutomationHeadingLevel.Level2));
        if (!string.IsNullOrEmpty(about)) { var t = Text(about, 13.5, "Muted", false); t.LineHeight = 19; t.Margin = new Thickness(0, 3, 0, 0); all.Children.Add(t); }
        var lines = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        all.Children.Add(lines);
        body.Children.Add(all);
        return lines;
    }

    // one more line, with a hairline above it
    static void Put(StackPanel lines, UIElement what)
    {
        var box = new Border { Child = what, Padding = new Thickness(0, 12, 0, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        box.SetResourceReference(Border.BorderBrushProperty, "Rule");
        lines.Children.Add(box);
    }

    // what the parts of the pill mean and what a click does, before anything can be set
    void HowItWorks(List<Option> uses, string hint)
    {
        var lines = Group(First, "What it shows, and what a click does.");
        foreach (var use in uses)
        {
            var row = new DockPanel();
            var what = Text(use.Value, 14, "Ink", true);
            what.Width = 118;
            what.LineHeight = 20;
            var does = Text(use.Label, 14, "Muted", false);
            what.VerticalAlignment = does.VerticalAlignment = VerticalAlignment.Top;
            does.LineHeight = 20;
            row.Children.Add(To(what, Dock.Left));
            row.Children.Add(does);
            Put(lines, row);
        }
        if (hint == null) return;
        var note = Text(hint, 14, "Muted", false);
        note.LineHeight = 20;
        Put(lines, note);
    }

    string Values()
    {
        string all = "";
        foreach (var s in readFor.M.Settings)
            if (Shows(s, readPart)) all += SettingsFile.Read(readFor.Folder, s) + "\n";
        return all;
    }

    // is this setting on the page that is open?
    bool Shows(Setting s, Part part) { return (s.Part == null || s.Part == part.Id) && (PillLook.Includes(s) ? tab == LookTab : tab == GroupOf(s)); }

    void BuildPage(Row row, Widget w, Part part, OnBar window)
    {
        readFor = w;
        readPart = part;
        read = Values();
        lineOf.Clear();
        if (tab == First) { HowItWorks(part.Uses, w.M.Hint); return; }
        if (tab == LookTab)
        {
            var lines = Group(LookTab, "How it looks on the taskbar. A change shows there at once.");
            foreach (string key in LookOrder)
                foreach (var s in w.M.Settings) if (s.Key == key && Shows(s, part)) AddSetting(lines, w, s);
            return;
        }
        string about;
        var page = Group(tab == Bar ? "Place on the taskbar" : tab == About ? About : tab, tab == Bar ? "Drag the pill on the bar above, or on your taskbar. With the keyboard: Ctrl and an arrow key." : tab != About && w.M.Groups.TryGetValue(tab, out about) ? about : null);
        if (tab == Bar) BuildPlace(page, row, window);
        foreach (var s in w.M.Settings) if (Shows(s, part)) AddSetting(page, w, s);
        if (tab == Bar || tab == About) BuildRemove(page, w);
        UseLines(w);
    }

    void AddSetting(StackPanel lines, Widget w, Setting s)
    {
        Put(lines, lineOf[s] = Line(s.Label, s.Help, Editor(s, ValueOf(w, s), false, v => Change(w, s, v)), s.Kind != "toggle"));
    }

    void BuildPlace(StackPanel lines, Row row, OnBar window)
    {
        if (window != null && window.Shares)
        {
            var move = Button("Move to taskbar", "Plain", delegate { window.TakeOut(); LookSoon(); });
            move.IsEnabled = window.Fits;
            var names = row.Mates == null ? new List<string>() : row.Mates.FindAll(delegate(Row r) { return r != row; }).ConvertAll(NameOf);
            string others = names.Count == 0 ? "other pills" : names.Count == 1 ? names[0] : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
            Put(lines, Line("In a stack with " + others, window.Fits ? "They share one place. Turn the wheel over it to change." : "There is no room for it beside the stack now. Close an app, or switch off another pill.", move, false));
            if (row.Mates != null) lines.Children.Add(Mates(row));
        }
        var box = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = window != null && window.Locked, IsEnabled = window != null };
        OnTurn(box, delegate(bool on) { window.Lock(on); LookSoon(); });
        Put(lines, Line("Lock position", window == null ? "It is not on the taskbar now." : "It cannot be dragged away by accident.", box, false));
    }

    // all pills of the stack; one opens with a click
    FrameworkElement Mates(Row row)
    {
        var strip = new WrapPanel();
        foreach (var mate in row.Mates)
        {
            var one = mate;
            var open = Button(null, "Mate", delegate { list.SelectedItem = one.Item; tab = Bar; Refresh(); });
            open.Content = new Image { Source = mate.Picture.Source, Height = 34, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            RenderOptions.SetBitmapScalingMode((Image)open.Content, BitmapScalingMode.HighQuality);
            open.Tag = mate == row ? "open" : null;
            open.ToolTip = NameOf(mate);
            AutomationProperties.SetName(open, mate == row ? NameOf(mate) + ", open" : "Open " + NameOf(mate));
            strip.Children.Add(open);
        }
        var box = new Border { Child = strip, CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(0, 2, 0, 14), Resources = onBar };
        box.SetResourceReference(Border.BackgroundProperty, "BarGlass");
        return box;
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
        if (help != null) { var h = Text(help, 12.5, "Muted", false); h.LineHeight = 17; h.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(h); }
        if (control != null && !(control is Button)) AutomationProperties.SetName(control, label); // a button says itself what it does
        if (control != null && help != null) AutomationProperties.SetHelpText(control, help);
        return new Line(words, control, fills);
    }

    // do all these words fit beside each other in the narrowest column? else they become a list
    bool FitBeside(List<Option> options)
    {
        double wide = 6;
        foreach (var o in options)
        {
            var t = Text(o.Label, 13, "Ink", true); // the chosen one is bold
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
        var box = new Border { Child = line, CornerRadius = new CornerRadius(12), Height = 38, Padding = new Thickness(3) };
        box.SetResourceReference(Border.BackgroundProperty, "Well");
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
                if (s.Unit == "%" && s.Min == 0 && s.Max == 100) return HowMuch(s, now, mixed, change);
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
                // whoever comes to it writes a new number: a 1 beside the old 0 would be 10
                box.GotKeyboardFocus += delegate { box.SelectAll(); };
                box.PreviewMouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (!box.IsKeyboardFocused) { box.Focus(); e.Handled = true; } };
                box.TextChanged += delegate { if (!box.IsKeyboardFocused) typed(); }; // a screen reader writes without going there
                box.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) typed(); };
                var less = Button("\uE738", "Step", delegate { typed(); set(value - s.Step); });
                var plus = Button("\uE710", "Step", delegate { typed(); set(value + s.Step); });
                AutomationProperties.SetName(less, s.Label + ", less");
                AutomationProperties.SetName(plus, s.Label + ", more");
                // one control: less, the number with its unit, more; the Tab key goes the same way
                var line = new DockPanel();
                KeyboardNavigation.SetTabNavigation(line, KeyboardNavigationMode.Local);
                KeyboardNavigation.SetTabIndex(less, 0);
                KeyboardNavigation.SetTabIndex(box, 1);
                KeyboardNavigation.SetTabIndex(plus, 2);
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

    // from nothing to all of it: a knob on a line, and the number beside it
    FrameworkElement HowMuch(Setting s, string now, bool mixed, Action<string> change)
    {
        int value;
        if (!int.TryParse(now, out value)) int.TryParse(s.Default, out value);
        var knob = new Slider { Minimum = s.Min, Maximum = s.Max, Value = value, TickFrequency = s.Step, IsSnapToTickEnabled = true, SmallChange = s.Step, LargeChange = s.Step * 2, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(knob, s.Label);
        var number = Text(mixed ? "Mixed" : value + "%", 14, "Ink", false);
        number.FontFamily = Numbers;
        number.TextWrapping = TextWrapping.NoWrap;
        number.Width = 52;
        number.TextAlignment = TextAlignment.Right;
        knob.ValueChanged += delegate
        {
            int n = (int)Math.Round(knob.Value);
            number.Text = n + "%";
            change(n.ToString(CultureInfo.InvariantCulture));
        };
        var line = new DockPanel();
        line.Children.Add(To(number, Dock.Right));
        line.Children.Add(knob);
        return line;
    }

    void BuildRemove(StackPanel lines, Widget w)
    {
        string names = string.Join(" and ", w.M.Parts.ConvertAll(delegate(Part p) { return p.Name; }));
        var remove = Button("Remove", "Plain", delegate
        {
            string also = w.M.Parts.Count > 1 ? " It holds " + names + "." : "";
            Ask("Remove " + w.M.Name + "?", "The program goes away." + also + " Your settings and history stay on this PC, so adding it again brings them back.", "Remove", delegate { pending.Clear(); hub.Remove(w); });
        });
        AutomationProperties.SetName(remove, "Remove " + w.M.Name);
        Put(lines, Line("Remove " + w.M.Name, "Version " + w.M.Version + (w.M.Parts.Count > 1 ? ", one program for " + names : "") + ". Your settings stay on this PC.", remove, false));
    }

    // ---- all pills: those that are here, and those that can be added ----

    void AllPage()
    {
        var offers = hub.NewPills();
        bool none = !rows.Exists(delegate(Row r) { var w = hub.Find(r.Id); var p = w == null ? null : PartOf(w, r.PartId); return p != null && (hub.IsOn(w, p) || w.Standalone != null); });
        string state = "all/" + none + hub.Adding + "/" + hub.Checking + hub.CheckProblem + string.Join(",", offers.ConvertAll(delegate(Offer o) { return o.Id + o.Version; })) + string.Join(",", rows.ConvertAll(delegate(Row r) { var w = hub.Find(r.Id); return r.Id + r.PartId + (w == null ? "" : "" + w.M.Version + w.Revision); }));
        if (shown == state) { foreach (var row in rows) ShowOpen(row); return; }
        Clear(state);

        var lines = Group(rows.Count == 0 ? "No pills yet" : none ? "Put your first pill on the taskbar" : "All pills", rows.Count == 0 ? "Pills are small tools that live on your taskbar. Add one, and it appears there at once."
            : none ? "Switch one on. It appears on the bar above and on your real taskbar. You can take it off again at any time." : "Switch on what you want to see. It appears on the bar above and on your real taskbar.");
        // the same order at every look, wherever they lie on the taskbar
        foreach (var w in hub.Widgets)
            foreach (var p in w.M.Parts)
            {
                string part = p.Id;
                var row = rows.Find(delegate(Row r) { return r.Id == w.M.Id && r.PartId == part; });
                if (row == null) continue;
                row.State = Text("", 12.5, "AccentInk", true);
                row.Switch = SwitchOf(row, p.Name);
                row.Open = Button("Settings", "Plain", delegate { list.SelectedItem = row.Item; });
                AutomationProperties.SetName(row.Open, "Settings of " + p.Name);
                row.Open.Margin = new Thickness(0, 0, 18, 0);
                row.Open.VerticalAlignment = VerticalAlignment.Center;
                var end = new StackPanel { Orientation = Orientation.Horizontal };
                end.Children.Add(row.Open);
                end.Children.Add(row.Switch);
                ShowOpen(row);
                ShowSwitch(row);
                Put(lines, PillLine(row.Picture.Source, p.Name, p.Description, row.State, end));
            }
        foreach (var o in offers)
        {
            var offer = o;
            BitmapSource icon = null;
            if (o.IconData != null)
                try { icon = Decode(Convert.FromBase64String(o.IconData)); }
                catch (FormatException) { }
            var add = Button(hub.Adding == o.Id ? "Adding" : "Add", "Main", delegate
            {
                hub.Add(offer, delegate(string why) { Later(delegate { wanted = null; Say("The pill was not added", why); }); });
                wanted = offer.Id; // show it as soon as it is there
            });
            add.IsEnabled = hub.Adding == null;
            AutomationProperties.SetName(add, "Add " + o.Name);
            var note = Text("New", 12.5, "AccentInk", true);
            Put(lines, PillLine(icon, o.Name, o.Description, note, add));
        }
        if (offers.Count == 0)
        {
            var check = Button(hub.Checking ? "Looking" : "Check now", "Plain", hub.CheckNow);
            check.IsEnabled = !hub.Checking;
            Put(lines, Line(hub.Checking ? "Looking for new pills" : hub.CheckProblem ?? (rows.Count == 0 ? "Nothing was found yet" : "You have every pill there is"), hub.CheckProblem == null ? "New ones show up here." : "The pills above are already on this PC.", check, false));
        }
        Put(lines, Line("Have a .pill file?", "Drop it anywhere on this window, or choose it. Only add a pill if you trust the person who made it.", Button("Choose a file", "Plain", ChooseFile), false));
    }

    // its own pages are worth a visit once it is on
    void ShowOpen(Row row)
    {
        if (row.Open == null) return;
        var w = hub.Find(row.Id);
        var p = w == null ? null : PartOf(w, row.PartId);
        row.Open.Visibility = p != null && (hub.IsOn(w, p) || w.Standalone != null || w.Problem != null) ? Visibility.Visible : Visibility.Hidden;
    }

    // a pill as it looks on the taskbar, its name and what it is for, and what can be done with it
    DockPanel PillLine(ImageSource picture, string name, string about, TextBlock state, FrameworkElement end)
    {
        bool narrow = ActualWidth > 0 && ActualWidth < 960;
        var image = new Image { Source = picture, Height = picture != null && picture.Width > picture.Height * 1.5 ? 36 : 28, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var hold = new Border { Child = image, Width = narrow ? 168 : 210, Height = 52, CornerRadius = new CornerRadius(26), Margin = new Thickness(0, 0, narrow ? 14 : 22, 0) };
        hold.SetResourceReference(Border.BackgroundProperty, "Slot");
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = new WrapPanel(); // in a narrow window the state goes under the name
        var title = Text(name, 14, "Ink", true);
        title.Margin = new Thickness(0, 0, 12, 0);
        top.Children.Add(title);
        state.Margin = new Thickness(0, 1, 0, 0);
        top.Children.Add(state);
        words.Children.Add(top);
        var t = Text(about, 12.5, "Muted", false);
        t.Margin = new Thickness(0, 2, 0, 0);
        words.Children.Add(t);
        end.VerticalAlignment = VerticalAlignment.Center;
        end.Margin = new Thickness(18, 0, 0, 0);
        var line = new DockPanel();
        line.Children.Add(To(hold, Dock.Left));
        line.Children.Add(To(end, Dock.Right));
        line.Children.Add(words);
        return line;
    }

    // ---- the settings of the hub itself ----

    void HubPage()
    {
        if (tab == "Updates") UpdatesPage();
        else if (tab == NewsTab) NewsPage();
        else if (tab == LookTab) LookPage();
        else if (tab == "This PC") PcPage();
        else HelpPage();
    }

    CheckBox Choice(bool now, Action<bool> turned)
    {
        var box = new CheckBox { Style = (Style)Resources["Switch"], IsChecked = now };
        OnTurn(box, turned);
        return box;
    }

    void PcPage()
    {
        var there = OnBar.Read();
        int locked = there.FindAll(delegate(OnBar p) { return p.Locked; }).Count;
        string state = "hub/This PC/" + locked + "of" + there.Count;
        if (shown == state) return;
        Clear(state);
        var lines = Group("This PC", "How Pill Hub behaves here.");
        CheckBox start = null;
        start = Choice(hub.StartsWithWindows, delegate(bool on)
        {
            try { hub.StartsWithWindows = on; }
            catch (UnauthorizedAccessException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            catch (System.Security.SecurityException) { Say("Start with Windows was not changed", "Windows or your antivirus refused it."); }
            start.IsChecked = hub.StartsWithWindows;
        });
        Put(lines, Line("Start with Windows", "Your pills are there when you sign in.", start, false));
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        var lockAll = Button("Lock all", "Plain", delegate { OnBar.LockAll(true); LookSoon(); });
        var freeAll = Button("Unlock all", "Plain", delegate { OnBar.LockAll(false); LookSoon(); });
        lockAll.IsEnabled = locked < there.Count;
        freeAll.IsEnabled = locked > 0;
        freeAll.Margin = new Thickness(8, 0, 0, 0);
        both.Children.Add(lockAll);
        both.Children.Add(freeAll);
        Put(lines, Line("Position of all pills", there.Count == 0 ? "No pill is on the taskbar now." : (locked == 0 ? "None is locked" : locked == there.Count ? "All are locked" : locked + " of " + there.Count + " are locked")
            + ". A locked pill cannot be dragged away by accident.", both, false));
        Put(lines, Line("Pill Hub folder", hub.Root, Button("Open folder", "Plain", delegate { using (Process.Start("explorer.exe", "\"" + hub.Root + "\"")) { } }), false));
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
        box.Children.Add(Heading(title, 21, AutomationHeadingLevel.Level1));
        var words = Text(text, 13.5, "Muted", false);
        words.LineHeight = 20;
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
        leave = null;
        var sheet = new Border { Child = box, Width = 480, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(28, 24, 28, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sheet.SetResourceReference(Border.BackgroundProperty, "Panel");
        sheet.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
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
        leave = null;
        if (sheet != null) { sheet(); return; } // a question came over a sheet of the guide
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
