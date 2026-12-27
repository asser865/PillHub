// The hub's window: how it adapts to its size, how the wheel moves it, and whether everything on it can be read.
// The window stands off the screen, with copies of the real pills; nothing is started or looked up on this PC.
//   WindowTest.exe <folder with "widgets">
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

static class WindowTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }
    static void Near(double expected, double got, string what) { True(Math.Abs(expected - got) < 0.6, what + ": expected " + expected.ToString("0.#") + ", got " + got.ToString("0.#")); }
    static object Get(object o, string f) { return o.GetType().GetField(f, All).GetValue(o); }
    static void Wait(double s)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(s) };
        t.Tick += delegate { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var one in Find<T>(child)) yield return one;
        }
    }

    // ---- only arithmetic ----

    static void Rules()
    {
        True(Section.Names(500) == 0 && Section.Names(768) == 192 && Section.Names(Section.Most) == 228, "the names of the sections stand on top in a narrow window, and at the left in others");
        True(global::Line.Control(300) == 240 && global::Line.Control(544) == 272 && global::Line.Control(900) == 300, "the column of the controls grows with the page, up to a limit");
        Near(60, Wheel.Way(-120, 3, 600), "one notch down is three lines");
        Near(-60, Wheel.Way(120, 3, 600), "one notch up as well");
        Near(540, Wheel.Way(-120, -1, 600), "a page when Windows is set to that");
        Near(100, Wheel.Way(-120, 5, 600), "five lines when Windows is set to that");
        Near(90, Wheel.Way(-120, 20, 100), "never more than what is seen");
        double all = 0;
        for (int i = 0; i < 40; i++) all += Wheel.Way(-3, 3, 600);
        Near(60, all, "forty small parts of a touchpad are one notch, not forty");
    }

    // ---- the real window ----

    static void Turn(UIElement on, int delta)
    {
        on.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = on });
    }

    static void Scrolling(HubWindow w, ListBox list)
    {
        w.Width = w.MinWidth; w.Height = w.MinHeight;
        list.SelectedIndex = 0; w.Refresh(); w.UpdateLayout();
        var page = (ScrollViewer)Get(w, "page");
        var inside = (UIElement)((StackPanel)Get(w, "content")).Children[1];
        double lines = SystemParameters.WheelScrollLines, notch = Wheel.Way(-120, SystemParameters.WheelScrollLines, page.ViewportHeight);
        True(page.ScrollableHeight > 100, "the page is longer than a small window");
        for (int i = 0; i < 10; i++) Turn(inside, -3);
        w.UpdateLayout();
        Near(notch / 4, page.VerticalOffset, "a touchpad moves the page by what the fingers did, at once");
        Turn(inside, -120);
        Wait(0.4);
        Near(notch * 1.25, page.VerticalOffset, "a notch moves it by a notch");
        Turn(inside, -120); Wait(0.03); Turn(inside, -120); Wait(0.4);
        Near(Math.Min(page.ScrollableHeight, notch * 3.25), page.VerticalOffset, "two quick notches are two, not more");
        for (int i = 0; i < 40; i++) Turn(inside, -120);
        Wait(0.4);
        Near(page.ScrollableHeight, page.VerticalOffset, "it stops at the end");
        Turn(inside, 120); Wait(0.4);
        Near(page.ScrollableHeight - notch, page.VerticalOffset, "and comes back at once, without the turns that went nowhere");
        w.Refresh(); Wait(0.1);
        Near(page.ScrollableHeight - notch, page.VerticalOffset, "looking again leaves the page where it is");
        list.SelectedIndex = 2; w.Refresh(); w.UpdateLayout();
        Near(0, page.VerticalOffset, "another pill starts at the top");
        foreach (var combo in Find<ComboBox>(page))
        {
            int before = combo.SelectedIndex;
            combo.Focus(); Turn(combo, -120); Turn(combo, -120); Wait(0.2);
            True(combo.SelectedIndex == before, "the wheel does not change a setting");
        }
        True(((System.Collections.ICollection)Get(w, "pending")).Count == 0, "and nothing waits to be saved");
    }

    // A pill can have a colour that is not in the list, picked in the colour window of Windows. The page says so too.
    static void OwnColour(HubWindow w, Hub hub, string root)
    {
        hub.Config.Look = new[] { "netspeed/speed" }; // as if only Net speed were chosen
        OpenAppearance(w);
        string file = Path.Combine(root, "widgets", "netspeed", "position.txt");
        foreach (var one in new[] { new { Saved = "15329771", Dots = 9, Name = "Your own colour" }, new { Saved = "5941759", Dots = 8, Name = "Blue" }, new { Saved = "", Dots = 8, Name = "Automatic" }, new { Saved = "nonsense", Dots = 8, Name = "" } })
        {
            File.WriteAllText(file, one.Saved == "" ? "size=1\r\n" : "colour=" + one.Saved + "\r\n");
            w.Refresh(); w.UpdateLayout();
            int dots = 0;
            string chosen = "";
            foreach (var dot in Find<RadioButton>((ScrollViewer)Get(w, "page")))
            {
                if (dot.Style != w.Resources["Swatch"]) continue;
                dots++;
                if (dot.IsChecked == true) chosen += System.Windows.Automation.AutomationProperties.GetName(dot);
                if (dot.IsChecked == true && one.Dots == 9) True(((SolidColorBrush)dot.Background).Color == Color.FromRgb(0xE9, 0xE9, 0xEB), "the dot has that colour");
            }
            True(dots == one.Dots && chosen == one.Name, "colour \"" + one.Saved + "\": " + dots + " dots, chosen \"" + chosen + "\"");
        }
        True(((System.Collections.ICollection)Get(w, "pending")).Count == 0, "looking at it saves nothing");
        File.Delete(file);
        hub.Config.Look = new string[0];
    }

    // A setting that does nothing until another one is changed is grey, and wakes up at once.
    static void Needs(HubWindow w, Hub hub, ListBox list)
    {
        list.SelectedIndex = 4; w.Refresh(); w.UpdateLayout();
        var page = (ScrollViewer)Get(w, "page");
        CheckBox auto = null;
        foreach (var box in Find<CheckBox>(page)) if (System.Windows.Automation.AutomationProperties.GetName(box) == "Auto Boost") auto = box;
        Func<bool> awake = delegate
        {
            foreach (var box in Find<TextBox>(page)) if (System.Windows.Automation.AutomationProperties.GetName(box) == "Boost when RAM reaches") return box.IsEnabled;
            throw new Exception("no field for the limit");
        };
        True(auto != null && auto.IsChecked == false && !awake(), "the limit of Auto Boost is grey while that is off");
        auto.IsChecked = true;
        True(awake(), "it can be used as soon as Auto Boost is on");
        auto.IsChecked = false;
        True(!awake(), "and is grey again when it is off");
        ((System.Collections.IDictionary)Get(w, "pending")).Clear(); // nothing is saved here
        ((DispatcherTimer)Get(w, "save")).Stop();
    }

    static double Measured(string words, TextBlock text)
    {
        return new FormattedText(words, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize, Brushes.Black, null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(text).PixelsPerDip).Width;
    }

    // everything lies inside the page, and no words are cut
    static void Fits(HubWindow w, string where)
    {
        var page = (ScrollViewer)Get(w, "page");
        var seen = new Rect(0, 0, page.ActualWidth, 1e6);
        foreach (var text in Find<TextBlock>(page))
        {
            if (!text.IsVisible || text.ActualWidth == 0) continue;
            var box = text.TransformToAncestor((Visual)page.Content).TransformBounds(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
            True(box.Left >= -1 && box.Right <= seen.Right + 1, where + ": inside the page: " + text.Text);
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None) continue;
            double longest = 0; // measured as this screen draws it: letters are a little wider or narrower at another scaling
            foreach (var word in text.Text.Split(' ')) longest = Math.Max(longest, Measured(word, text));
            True(text.Text.Contains("\\") || longest <= text.ActualWidth * 1.02 + 1.5, where + ": no word is broken: " + text.Text + " (" + longest + " in " + text.ActualWidth + ", " + text.ActualHeight + " high, size " + text.FontSize + ")");
        }
        // every page stands on the same edges
        var content = (FrameworkElement)Get(w, "content");
        True(content.ActualWidth <= Section.Most + 1, where + ": the page is not wider than " + Section.Most);
        double left = double.NaN, right = double.NaN, start = double.NaN;
        foreach (var line in Find<Line>(page))
        {
            var box = line.TransformToAncestor(content).TransformBounds(new Rect(0, 0, line.ActualWidth, line.ActualHeight));
            if (double.IsNaN(left)) { left = box.Left; right = box.Right; }
            True(Math.Abs(left - box.Left) < 0.6 && Math.Abs(right - box.Right) < 0.6 && Math.Abs(right - content.ActualWidth) < 0.6, where + ": all lines begin and end together, and end with the page");
            True(line.ActualHeight >= 31.4, where + ": lines with a switch are as high as those with other controls: " + line.ActualHeight);
            if (line.Children.Count < 2) continue;
            var control = (FrameworkElement)line.Children[1];
            var at = control.TransformToAncestor(content).TransformBounds(new Rect(0, 0, control.ActualWidth, control.ActualHeight));
            True(Math.Abs(at.Right - right) < 0.6, where + ": every control ends with the page");
            if (!(bool)Get(line, "fills")) continue;
            if (double.IsNaN(start)) start = at.Left;
            True(Math.Abs(at.Left - start) < 0.6, where + ": the controls begin together");
        }
        foreach (var share in Find<Share>(page))
        {
            double end = 0; // Windows rounds the place and the width of each to whole points of the screen
            foreach (FrameworkElement one in share.Children)
            {
                double x = one.TransformToAncestor(share).Transform(new Point()).X;
                True(x >= end - 1.1, where + ": the choices do not lie over each other");
                end = x + one.ActualWidth;
            }
            True(end <= share.ActualWidth + 1.1, where + ": and none reaches out of its box");
        }
        var boxes = new List<Rect>();
        foreach (FrameworkElement group in ((Panel)Get(w, "body")).Children) boxes.Add(group.TransformToAncestor((Visual)page.Content).TransformBounds(new Rect(0, 0, group.ActualWidth, group.ActualHeight)));
        for (int i = 0; i < boxes.Count; i++) for (int j = 0; j < i; j++) { var both = Rect.Intersect(boxes[i], boxes[j]); True(both.IsEmpty || both.Width < 1 || both.Height < 1, where + ": groups do not lie over each other"); }
        foreach (var control in Find<Control>(page))
        {
            if (!(control is Button || control is CheckBox || control is RadioButton || control is ComboBox) || !control.IsVisible) continue;
            True(control.ActualHeight >= 22 && control.ActualWidth >= 22, where + ": large enough to press: " + control.GetType().Name + " " + control.ActualWidth + " x " + control.ActualHeight);
            True(System.Windows.Automation.AutomationProperties.GetName(control) != "" || control is ContentControl && ((ContentControl)control).Content is string, where + ": a screen reader knows its name: " + control.GetType().Name);
        }
    }

    static T Named<T>(HubWindow window, string name) where T : Control
    {
        foreach (var control in Find<T>((ScrollViewer)Get(window, "page")))
            if (System.Windows.Automation.AutomationProperties.GetName(control) == name) return control;
        throw new Exception("Missing " + name);
    }

    // Exercise WPF keyboard handling inside this off-screen window. No input is sent to Windows.
    static void Space(Control button)
    {
        True(button.Focusable && button.IsTabStop && button.FocusVisualStyle != null, "can tab to " + button);
        foreach (var ev in new[] { Keyboard.KeyDownEvent, Keyboard.KeyUpEvent })
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(button), Environment.TickCount, Key.Space) { RoutedEvent = ev, Source = button });
    }

    static void Reopen(ref HubWindow w, ref Hub hub, ref ListBox list)
    {
        var root = hub.Root;
        w.Close();
        hub.End(false);
        hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        w = new HubWindow(hub) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        list = (ListBox)Get(w, "list");
    }

    static void OpenAppearance(HubWindow w)
    {
        var go = typeof(HubWindow).GetMethod("Go", All);
        go.Invoke(w, new[] { Enum.Parse(go.GetParameters()[0].ParameterType, "Appearance") });
        w.UpdateLayout();
    }

    // the page is drawn anew after a choice, so the controls are looked up again after this
    static void Settle(HubWindow w) { Wait(.05); w.UpdateLayout(); }

    static void Appearance(ref HubWindow w, ref Hub hub, ref ListBox list)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            list.SelectedIndex = i; w.Refresh(); w.UpdateLayout();
            foreach (var text in Find<TextBlock>((ScrollViewer)Get(w, "page")))
                True(text.Text != "Appearance" && text.Text != "Text outline" && text.Text != "Text contrast", "no section about the look on the page of pill " + i + ": " + text.Text);
        }
        OpenAppearance(w);
        True(Named<RadioButton>(w, "All pills").IsChecked == true && Named<RadioButton>(w, "Clear").IsChecked == true, "all pills and clear at first");
        Space(Named<RadioButton>(w, "Choose"));
        Settle(w);
        True(Named<RadioButton>(w, "Choose").IsChecked == true, "Space opens Choose");
        foreach (int width in new[] {780,960,1120,1536,2560})
        {
            w.Width = width; w.UpdateLayout();
            Fits(w, "choosing pills at " + width);
            var items = new List<Rect>();
            foreach (var name in new[] {"Net speed", "Prayer times", "PhoneSend", "PulsePill"})
            {
                var box = Named<CheckBox>(w, name);
                var bounds = box.TransformToAncestor(w).TransformBounds(new Rect(box.RenderSize));
                True(box.IsVisible && bounds.Width >= 106 && bounds.Right <= w.ActualWidth, "room for " + name);
                foreach (var other in items) True(Rect.Intersect(bounds,other).Width < 1 || Rect.Intersect(bounds,other).Height < 1, "no overlapping choices");
                items.Add(bounds);
            }
        }
        Space(Named<CheckBox>(w, "PhoneSend")); Settle(w);
        Named<RadioButton>(w, "Dark").IsChecked = true; Settle(w);
        Space(Named<Button>(w, "Text outline, more")); Settle(w);
        hub.Finish(); Wait(.05);
        True(hub.Config.Look.Length == 3, "three chosen pills");
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == (p.Id == "phonesend" ? "clear" : "dark")
                && SettingsFile.Read(p.Program.Folder,p.Fields["outline"]) == (p.Id == "phonesend" ? "0" : "5"), "only chosen pills changed: " + p.Id);

        Reopen(ref w, ref hub, ref list);
        OpenAppearance(w);
        True(Named<RadioButton>(w, "Choose").IsChecked == true && Named<CheckBox>(w, "PhoneSend").IsChecked == false && Named<CheckBox>(w, "PulsePill").IsChecked == true, "the choice of pills is remembered");
        // all of them again: where they differ, nothing is shown as chosen, and nothing changes by itself
        Named<RadioButton>(w, "All pills").IsChecked = true; Settle(w);
        True(Named<RadioButton>(w, "Clear").IsChecked == false && Named<RadioButton>(w, "Dark").IsChecked == false, "pills that differ show no background");
        True(Named<TextBox>(w, "Text outline").Text == "Mixed", "and no number: " + Named<TextBox>(w, "Text outline").Text);
        hub.Finish(); Wait(.05);
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == (p.Id == "phonesend" ? "clear" : "dark"), "choosing All pills alone changes nothing: " + p.Id);
        Named<RadioButton>(w, "XL").IsChecked = true; Settle(w);
        Space(Named<Button>(w, "Text contrast, more")); Settle(w);
        Space(Named<Button>(w, "Text outline, more")); Settle(w); // from that of the first one
        Named<RadioButton>(w, "Dark").IsChecked = true; Settle(w);
        True(Named<TextBox>(w, "Text outline").Text == "10", "one number again");
        hub.Finish(); Wait(.05);
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == "dark" && SettingsFile.Read(p.Program.Folder,p.Fields["size"]) == "3" &&
                SettingsFile.Read(p.Program.Folder,p.Fields["outline"]) == "10" &&
                SettingsFile.Read(p.Program.Folder,p.Fields["contrast"]) == "5", "all pills have it: " + p.Id);
        var reload = new Config(Path.Combine(hub.Root,"hub.json"));
        reload.Load();
        True(reload.Look.Length == 0, "All pills names none, so that a pill added later is one of them");

        // one pill stays chosen
        Named<RadioButton>(w, "Choose").IsChecked = true; Settle(w);
        foreach (var name in new[] {"Net speed", "Prayer times", "PhoneSend"}) { Named<CheckBox>(w, name).IsChecked = false; Settle(w); }
        True(!Named<CheckBox>(w, "PulsePill").IsEnabled && hub.Config.Look.Length == 1, "the last one cannot be taken away");
        Named<RadioButton>(w, "Clear").IsChecked = true; Settle(w);
        hub.Finish(); Wait(.05);
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == (p.Id == "pulse" ? "clear" : "dark"), "one pill alone: " + p.Id);
        reload = new Config(Path.Combine(hub.Root,"hub.json"));
        reload.Load();
        True(reload.Look.Length == 1, "and that is remembered");
    }

    static IEnumerable<T> OnSheet<T>(HubWindow w) where T : DependencyObject { w.UpdateLayout(); return Find<T>((Grid)Get(w, "cover")); }
    static void Press(HubWindow w, string label)
    {
        foreach (var b in OnSheet<Button>(w)) if (b.Content as string == label) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(.05); return; }
        throw new Exception("No button " + label);
    }
    static bool Says(HubWindow w, string words) { foreach (var t in OnSheet<TextBlock>(w)) if (t.Text == words) return true; return false; }

    // the tour for somebody new, and the question of a pill that has to be told something
    static void FirstTime(HubWindow w, Hub hub)
    {
        var cover = (Grid)Get(w, "cover");
        w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout();
        True(!hub.Config.Toured, "a new user has not seen the tour");
        w.ShowTour();
        for (int step = 1; step <= 4; step++)
        {
            True(cover.Visibility == Visibility.Visible && Says(w, step + " of 4"), "step " + step + " of the tour");
            var sheet = (FrameworkElement)cover.Children[0];
            True(sheet.ActualHeight > 100 && sheet.ActualHeight <= w.ActualHeight, "it fits the smallest window: " + sheet.ActualHeight + " of " + w.ActualHeight);
            if (step < 4) Press(w, "Next");
        }
        True(!hub.Config.Toured, "not seen to the end yet");
        Press(w, "Back");
        True(Says(w, "3 of 4"), "back goes back");
        Press(w, "Next"); Press(w, "Done");
        True(cover.Visibility != Visibility.Visible && hub.Config.Toured, "done: it is gone and kept as seen");
        hub.Finish(); Wait(.05);
        var kept = new Config(Path.Combine(hub.Root, "hub.json")); kept.Load();
        True(kept.Toured, "also after a restart");

        var program = hub.Find("netspeed");
        var part = program.M.Parts.Find(delegate(Part p) { return p.Id == "prayer"; });
        var asked = typeof(HubWindow).GetMethod("Asked", All);
        File.Delete(Path.Combine(program.Folder, "prayer.txt"));
        var list = (List<Setting>)asked.Invoke(w, new object[] { program, part });
        True(list.Count == 1 && list[0].Key == "City", "prayer times ask for the city when none was chosen");
        True(((List<Setting>)asked.Invoke(w, new object[] { program, program.M.Parts.Find(delegate(Part p) { return p.Id == "speed"; }) })).Count == 0, "net speed asks nothing");
        typeof(HubWindow).GetMethod("AskSetup", All).Invoke(w, new object[] { program, part, list });
        True(Says(w, "Where are you?"), "the question is up");
        foreach (var city in OnSheet<ComboBox>(w)) city.SelectedIndex = list[0].Options.FindIndex(delegate(Option o) { return o.Value == "London"; });
        Press(w, "Save");
        hub.Finish(); Wait(.1);
        True(cover.Visibility != Visibility.Visible && SettingsFile.Read(program.Folder, list[0]) == "London", "the city is saved: " + SettingsFile.Read(program.Folder, list[0]));
        True(((List<Setting>)asked.Invoke(w, new object[] { program, part })).Count == 0, "and not asked again");
    }

    static Color Of(ResourceDictionary d, string name) { return ((SolidColorBrush)d[name]).Color; }

    static void Colours()
    {
        foreach (bool dark in new[] { true, false })
            foreach (var accent in new[] { Color.FromRgb(0, 0xB7, 0xC3), Color.FromRgb(0xFF, 0xE6, 0), Color.FromRgb(0x33, 0x8C, 0xED), Color.FromRgb(0x10, 0x10, 0x14), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE8, 0x11, 0x23), Color.FromRgb(0x74, 0x4D, 0xA9) })
            {
                var d = new ResourceDictionary();
                Look.Put(d, dark, accent);
                string where = (dark ? "dark" : "light") + " with " + accent + ": ";
                foreach (var on in new[] { "Page", "Panel", "Raised" }) foreach (var text in new[] { "Ink", "Muted" })
                    True(Look.Contrast(Of(d, text), Of(d, on)) >= 4.5, where + text + " on " + on + " " + Look.Contrast(Of(d, text), Of(d, on)).ToString("0.0"));
                True(Look.Contrast(Of(d, "Warn"), Of(d, "Page")) >= 4.5, where + "a warning");
                True(Look.Contrast(Of(d, "OnAccent"), Of(d, "Accent")) >= 4.5, where + "the main button " + Look.Contrast(Of(d, "OnAccent"), Of(d, "Accent")).ToString("0.0"));
                True(Look.Contrast(Of(d, "Accent"), Of(d, "Page")) >= 3, where + "a switch that is on " + Look.Contrast(Of(d, "Accent"), Of(d, "Page")).ToString("0.0"));
                True(Look.Contrast(Of(d, "Edge"), Of(d, "Page")) >= 3, where + "a switch that is off " + Look.Contrast(Of(d, "Edge"), Of(d, "Page")).ToString("0.0"));
            }
        // over the wallpaper: the worst is a white one
        var onDesk = new ResourceDictionary();
        Look.Put(onDesk, true, Color.FromRgb(0x33, 0x8C, 0xED));
        const double veil = 0xCC / 255.0;
        byte r = (byte)(255 * (1 - veil) + 0x0C * veil), g = (byte)(255 * (1 - veil) + 0x0D * veil), b = (byte)(255 * (1 - veil) + 0x10 * veil);
        var worst = Color.FromRgb(r, g, b);
        foreach (var text in new[] { "Ink", "Muted", "Warn" }) True(Look.Contrast(Of(onDesk, text), worst) >= 4.5, text + " over a white wallpaper " + Look.Contrast(Of(onDesk, text), worst).ToString("0.0"));
    }

    // An open window looks every two seconds whether something has changed, so that look has to be cheap.
    static void Cost(HubWindow w, Hub hub, ListBox list)
    {
        foreach (var page in new[] { "a pill's page", "the page Appearance" })
        {
            if (page == "a pill's page") list.SelectedIndex = 0; else OpenAppearance(w);
            w.Refresh(); w.UpdateLayout();
            var t = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < 50; n++) { w.Refresh(); w.UpdateLayout(); }
            Console.WriteLine("      one look at the taskbar, on {0}: {1:0.00} ms", page, t.Elapsed.TotalMilliseconds / 50);
        }
        list.SelectedIndex = 0; w.Refresh(); w.UpdateLayout();
    }

    [STAThread] static int Main(string[] a)
    {
        AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true); // also while the PC is locked
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Rules();
        Colours();
        string root = a[0];
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var w = new HubWindow(hub) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        var list = (ListBox)Get(w, "list");
        True(list.Items.Count == 5, "the five pills are in the list");
        Scrolling(w, list);
        OwnColour(w, hub, root);
        Needs(w, hub, list);
        Cost(w, hub, list);
        var go = typeof(HubWindow).GetMethod("Go", All);
        foreach (double width in new double[] { 780, 960, 1120, 1536, 2560 })
        {
            w.Width = width; w.Height = 700;
            for (int i = 0; i < list.Items.Count; i++) { list.SelectedIndex = i; w.Refresh(); w.UpdateLayout(); Fits(w, "pill " + i + " at " + width); }
            for (int i = 1; i < 4; i++) { go.Invoke(w, new[] { Enum.ToObject(go.GetParameters()[0].ParameterType, i) }); w.UpdateLayout(); Fits(w, "page " + i + " at " + width); }
        }
        FirstTime(w, hub);
        Appearance(ref w, ref hub, ref list);
        w.Close();
        hub.End(false);
        Console.WriteLine(bad == 0 ? "Window: " + done + " checks passed" : "Window: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
