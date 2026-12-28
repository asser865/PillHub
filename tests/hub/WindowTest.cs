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

[assembly: System.Reflection.AssemblyVersion("1.6.0.0")] // the hub reads its own version here
static partial class WindowTest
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
        True(Look.LampOf("weather", null) == Look.LampOf("weather", "") && Look.LampOf("weather", "#8CCBFF") == Color.FromRgb(0x8C, 0xCB, 0xFF) && Look.LampOf("weather", "blue") == Look.LampOf("weather", null), "a pill that names no light always gets the same one");
        True(global::Line.Control(300) == 240 && global::Line.Control(544) == 272 && global::Line.Control(900) == 330, "the column of the controls grows with the page, up to a limit");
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
        Open(w, "All");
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
        Near(0, page.VerticalOffset, "another page starts at the top");
        OpenTab(w, "City and times");
        foreach (var combo in Find<ComboBox>(page))
        {
            int before = combo.SelectedIndex;
            combo.Focus(); Turn(combo, -120); Turn(combo, -120); Wait(0.2);
            True(combo.SelectedIndex == before, "the wheel does not change a setting");
        }
        True(((System.Collections.ICollection)Get(w, "pending")).Count == 0, "and nothing waits to be saved");
    }

    // A pill can have a colour that is not in the list, picked in the colour window of Windows. The page says so too.
    static void OwnColour(HubWindow w, ListBox list, string root)
    {
        list.SelectedIndex = 1; w.Refresh(); OpenTab(w, "Look");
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
    }

    // The ways to the pages, pressed as a mouse does it and as a screen reader does it.
    static void Ways(HubWindow w, ListBox list)
    {
        foreach (string how in new[] { "OnClick", "OnToggle" })
            foreach (var way in new[] { new { Button = "allButton", Shows = "All" }, new { Button = "hubButton", Shows = "Hub" }, new { Button = "addButton", Shows = "All" } })
            {
                list.SelectedIndex = 1; w.Refresh();
                var b = (System.Windows.Controls.Primitives.ToggleButton)Get(w, way.Button);
                True(b.IsChecked == false && Get(w, "at").ToString() == "Pill", "a pill is open before " + way.Button + ": " + Get(w, "at"));
                for (int i = 0; i < 2; i++) // the second time it stays there
                {
                    typeof(System.Windows.Controls.Primitives.ToggleButton).GetMethod(how, All).Invoke(b, null);
                    w.UpdateLayout();
                    True(Get(w, "at").ToString() == way.Shows, how + " on " + way.Button + " opens " + Get(w, "at"));
                    True(((System.Windows.Controls.Primitives.ToggleButton)Get(w, way.Button == "hubButton" ? "hubButton" : "allButton")).IsChecked == true, "and shows that it is open");
                }
            }
        list.SelectedIndex = 1;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    // Windows asks the window what lies at a spot of the title row: a button, or the frame that moves the window.
    static void TitleRow(HubWindow w, string when)
    {
        w.UpdateLayout();
        var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        var title = (DockPanel)Get(w, "title");
        int buttons = 0;
        foreach (var b in Find<System.Windows.Controls.Primitives.ButtonBase>(title))
        {
            buttons++;
            var at = b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
            int what = (int)SendMessage(handle, 0x84, IntPtr.Zero, new IntPtr(((int)at.Y & 0xFFFF) << 16 | (int)at.X & 0xFFFF));
            True(what == 1, when + ", the mouse reaches " + System.Windows.Automation.AutomationProperties.GetName(b) + b.Content + ": " + what);
        }
        True(buttons == 5, "five buttons in the title row: " + buttons);
        var free = title.PointToScreen(new Point(title.ActualWidth / 2, 20));
        int frame = (int)SendMessage(handle, 0x84, IntPtr.Zero, new IntPtr(((int)free.Y & 0xFFFF) << 16 | (int)free.X & 0xFFFF));
        True(frame == 2, "and the window can be moved beside them: " + frame);
    }

    // The switches are right as soon as the page is there, not at the next look two seconds later.
    static void Switches(HubWindow w, Hub hub)
    {
        foreach (bool on in new[] { true, false })
        {
            foreach (var x in hub.Widgets) hub.Config.Turn(x.M.Id, on);
            Open(w, "Hub"); Open(w, "All");
            var boxes = new List<CheckBox>(Find<CheckBox>((ScrollViewer)Get(w, "page")));
            True(boxes.Count == 5, "a switch for each pill: " + boxes.Count);
            foreach (var box in boxes) True(box.IsChecked == on, System.Windows.Automation.AutomationProperties.GetName(box) + " is switched " + (on ? "on" : "off") + " and shows it at once");
        }
    }

    // A screen reader fills in a box without going to it first; what the box shows has to be what is kept.
    static void Written(HubWindow w, Hub hub, ListBox list, string root)
    {
        list.SelectedIndex = 1; w.Refresh(); OpenTab(w, "Data limit");
        string file = Path.Combine(root, "widgets", "netspeed", "limit.txt");
        Func<string> kept = delegate { typeof(HubWindow).GetMethod("Flush", All).Invoke(w, null); typeof(Hub).GetMethod("Finish", All).Invoke(hub, null); return File.Exists(file) ? File.ReadAllText(file).Trim() : ""; };
        foreach (var box in Find<TextBox>((ScrollViewer)Get(w, "page")))
        {
            if (System.Windows.Automation.AutomationProperties.GetName(box) != "Limit") continue;
            Action<string> fill = delegate(string text) { box.Text = text; }; // all that UI Automation does
            fill("7"); True(kept() == "7", "a limit written by a screen reader is kept: " + kept());
            fill("-4"); True(kept() == box.Text && kept() != "-4", "one that cannot be is put right: " + kept() + ", shown " + box.Text);
            fill("0"); True(kept() == "0" && box.Text == "0", "and it is taken away again: " + kept());
            // by hand: whoever comes to it writes a new number, a 1 beside the old 0 would be 10
            Action<UIElement> press = delegate(UIElement on) { on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = on }); };
            Keyboard.ClearFocus();
            press(box); Wait(0.05);
            True(box.IsKeyboardFocused && box.SelectedText == "0", "a click marks the number: '" + box.SelectedText + "'" + (box.IsKeyboardFocused ? "" : ", and the keyboard is not there"));
            box.SelectedText = "1"; True(box.Text == "1", "so that a 1 is a 1: " + box.Text);
            box.Text = "0";
            string way = "";
            Button less = null;
            foreach (var b in Find<Button>((ScrollViewer)Get(w, "page"))) if (System.Windows.Automation.AutomationProperties.GetName(b) == "Limit, less") less = b;
            less.Focus();
            for (int i = 0; i < 3; i++) { var on = (UIElement)Keyboard.FocusedElement; way += System.Windows.Automation.AutomationProperties.GetName(on) + "; "; on.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); }
            True(way == "Limit, less; Limit; Limit, more; ", "the Tab key goes from left to right: " + way);
            Keyboard.ClearFocus();
            True(kept() == "0", "nothing else is saved meanwhile: " + kept());
            return;
        }
        True(false, "there is a box for the limit");
    }

    // A setting that does nothing until another one is changed is grey, and wakes up at once.
    static void Needs(HubWindow w, Hub hub, ListBox list)
    {
        list.SelectedIndex = 4; w.Refresh(); OpenTab(w, "Memory");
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
    // The left side: everything is inside it, nothing lies over something else, and the open page is seen among the others.
    static void Side(HubWindow w, string where)
    {
        var who = (DockPanel)Get(w, "who");
        if (!who.IsVisible) return;
        w.Dispatcher.Invoke(DispatcherPriority.Input, new Action(delegate { })); // it is brought into view after the layout
        w.UpdateLayout();
        double end = 0;
        var foot = who.Children.Count > 2 && DockPanel.GetDock(who.Children[who.Children.Count - 2]) == Dock.Bottom ? (FrameworkElement)who.Children[who.Children.Count - 2] : null;
        var order = new List<FrameworkElement>();
        foreach (FrameworkElement one in who.Children) if (one != foot && one.IsVisible) order.Add(one);
        if (foot != null) order.Add(foot);
        foreach (var one in order)
        {
            var box = one.TransformToAncestor(who).TransformBounds(new Rect(0, 0, one.ActualWidth, one.ActualHeight));
            True(box.Top >= end - 1 && box.Bottom <= who.ActualHeight + 1 && box.Right <= who.ActualWidth + 1, where + ": the left side fits: " + one.GetType().Name + " " + box + " after " + end + " of " + who.ActualWidth + "x" + who.ActualHeight);
            end = box.Bottom;
        }
        foreach (var text in Find<TextBlock>(who)) if (text.IsVisible) True(text.DesiredSize.Width <= who.ActualWidth + 1, where + ": and its words: " + text.Text);
        var tabs = (ListBox)Get(w, "tabs");
        var view = (ScrollViewer)tabs.Parent;
        if (!view.IsVisible) return; // in the guide
        var open = tabs.SelectedItem as FrameworkElement;
        True(open != null, where + ": a page is open");
        if (open == null) return;
        var at = open.TransformToAncestor(view).TransformBounds(new Rect(0, 0, open.ActualWidth, open.ActualHeight));
        True(at.Top >= -1 && at.Bottom <= view.ActualHeight + 1, where + ": the open page is seen on the left: " + at.Top + " to " + at.Bottom + " of " + view.ActualHeight);
        True(view.ScrollableHeight < 1, where + ": all pages are seen there without scrolling: " + view.ScrollableHeight + " too long");
    }

    // Windows lets no window become wider than the screen, so the widest one would be tested only where the screen is as wide.
    static void AnyWidth(HubWindow w)
    {
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(w).Handle).AddHook(delegate(IntPtr h, int m, IntPtr x, IntPtr y, ref bool handled)
        {
            if (m != 0x24) return IntPtr.Zero;
            System.Runtime.InteropServices.Marshal.WriteInt32(y, 32, 9000); // MINMAXINFO.ptMaxTrackSize
            System.Runtime.InteropServices.Marshal.WriteInt32(y, 36, 9000);
            return IntPtr.Zero;
        });
    }

    static void Fits(HubWindow w, string where)
    {
        w.UpdateLayout();
        var page = (ScrollViewer)Get(w, "page");
        var seen = new Rect(0, 0, page.ActualWidth, 1e6);
        foreach (var text in Find<TextBlock>(page))
        {
            if (!text.IsVisible || text.ActualWidth == 0) continue;
            var box = text.TransformToAncestor((Visual)page.Content).TransformBounds(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
            True(box.Left >= -1 && box.Right <= seen.Right + 1, where + ": inside the page: " + text.Text);
            for (var over = (DependencyObject)text; over != null && over != page; over = VisualTreeHelper.GetParent(over))
            {
                var element = over as FrameworkElement;
                var cut = element == null ? null : System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(element);
                if (cut == null) continue;
                var there = text.TransformToAncestor(element);
                var words = element == text ? new Rect(0, 0, text.DesiredSize.Width, 1) : there.TransformBounds(new Rect(0, 0, text.ActualWidth, text.ActualHeight));
                True(words.Right <= cut.Bounds.Right + 1.5 && words.Left >= cut.Bounds.Left - 1.5, where + ": not cut off: " + text.Text);
            }
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None) continue;
            double longest = 0; // measured as this screen draws it: letters are a little wider or narrower at another scaling
            foreach (var word in text.Text.Split(' ')) longest = Math.Max(longest, Measured(word, text));
            True(text.Text.Contains("\\") || longest <= text.ActualWidth * 1.02 + 1.5, where + ": no word is broken: " + text.Text + " (" + longest + " in " + text.ActualWidth + ", " + text.ActualHeight + " high, size " + text.FontSize + ")");
        }
        Side(w, where);
        // every page stands on the same edges
        var content = (FrameworkElement)Get(w, "content");
        True(content.ActualWidth <= HubWindow.Most, where + ": the page is not wider than " + HubWindow.Most);
        double left = double.NaN, right = double.NaN, start = double.NaN;
        foreach (var line in Find<Line>(page))
        {
            var box = line.TransformToAncestor(content).TransformBounds(new Rect(0, 0, line.ActualWidth, line.ActualHeight));
            if (double.IsNaN(left)) { left = box.Left; right = box.Right; }
            True(Math.Abs(left - box.Left) < 0.6 && Math.Abs(right - box.Right) < 0.6 && Math.Abs(right - content.ActualWidth) < 0.6, where + ": all lines begin and end together, and end with the page");
            True(line.ActualHeight >= 37.4, where + ": lines with a switch are as high as those with other controls: " + line.ActualHeight);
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
            if (!(control is Button || control is CheckBox || control is RadioButton || control is ComboBox || control is Slider) || !control.IsVisible) continue;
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

    // No input is sent to Windows.
    static void Press(Control button)
    {
        True(button.Focusable && button.IsTabStop && button.FocusVisualStyle != null, "can tab to " + button);
        // WPF takes no Space while whoever sits here holds a mouse button
        button.GetType().GetMethod("OnClick", All).Invoke(button, null);
        Wait(0.05);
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

    static void Open(HubWindow w, string place)
    {
        var go = new List<MethodInfo>(typeof(HubWindow).GetMethods(All)).Find(m => m.Name == "Go" && m.GetParameters().Length == 1);
        go.Invoke(w, new[] { Enum.Parse(go.GetParameters()[0].ParameterType, place) });
        w.UpdateLayout();
    }

    // the names of the pages at the left, as they are chosen with a click or the arrow keys
    static List<string> Tabs(HubWindow w) { return new List<string>(System.Linq.Enumerable.Select(System.Linq.Enumerable.Cast<ListBoxItem>(((ListBox)Get(w, "tabs")).Items), i => (string)i.Tag)); }
    static void OpenTab(HubWindow w, string name)
    {
        int at = Tabs(w).IndexOf(name);
        True(at >= 0, "there is a page " + name + " among " + string.Join(", ", Tabs(w)));
        ((ListBox)Get(w, "tabs")).SelectedIndex = at;
        w.UpdateLayout();
    }

    // every page of the window, as somebody would go through them
    static void Each(HubWindow w, ListBox list, Action<string> at)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            list.SelectedIndex = i; w.Refresh(); w.UpdateLayout();
            foreach (var name in Tabs(w)) { OpenTab(w, name); at("pill " + i + ", " + name); }
        }
        Open(w, "All"); at("all pills");
        Open(w, "Hub");
        foreach (var name in Tabs(w)) { OpenTab(w, name); at("settings, " + name); }
        Open(w, "Report"); at("report");
    }

    // the page is drawn anew after a choice, so the controls are looked up again after this
    static void Settle(HubWindow w) { Wait(.05); w.UpdateLayout(); }

    static void Appearance(ref HubWindow w, ref Hub hub, ref ListBox list)
    {
        // every pill has its pages in the same order
        for (int i = 0; i < list.Items.Count; i++)
        {
            list.SelectedIndex = i; w.Refresh(); w.UpdateLayout();
            var names = Tabs(w);
            string all = string.Join(", ", names);
            bool looks = names.Contains("Look");
            True(names[0] == "How it works" && (looks ? names[names.Count - 2] == "Look" && names[names.Count - 1] == "Taskbar" : names[names.Count - 1] == "About"), "the pages of pill " + i + " stand in the usual order: " + all);
            True(((ListBox)Get(w, "tabs")).SelectedIndex == 0, "and the first is open");
        }
        // one pill alone
        list.SelectedIndex = 1; w.Refresh(); OpenTab(w, "Look");
        Named<RadioButton>(w, "Dark").IsChecked = true;
        Named<Slider>(w, "Text outline").Value = 5;
        typeof(HubWindow).GetMethod("Flush", All).Invoke(w, null);
        hub.Finish(); Wait(.05);
        string one = ((string)Get(((ListBoxItem)list.Items[1]).Tag, "Id")) + "/" + (string)Get(((ListBoxItem)list.Items[1]).Tag, "PartId");
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == (p.Id == one ? "dark" : "clear") && SettingsFile.Read(p.Program.Folder,p.Fields["outline"]) == (p.Id == one ? "5" : "0"), "only that pill changed: " + p.Id + ", not " + one);

        // all of them: where they differ, nothing is shown as chosen, and nothing changes by itself
        Open(w, "Hub"); OpenTab(w, "Look");
        True(Named<RadioButton>(w, "Clear").IsChecked == false && Named<RadioButton>(w, "Dark").IsChecked == false, "pills that differ show no background");
        int mixed = 0;
        foreach (var t in Find<TextBlock>((ScrollViewer)Get(w, "page"))) if (t.Text == "Mixed") mixed++;
        True(mixed == 1, "and no number: " + mixed);
        True(((System.Collections.ICollection)Get(w, "pending")).Count == 0, "looking at it changes nothing");
        Named<RadioButton>(w, "XL").IsChecked = true; Settle(w);
        Named<Slider>(w, "Text contrast").Value = 5; Settle(w);
        Named<Slider>(w, "Text outline").Value = 10; Settle(w);
        Named<RadioButton>(w, "Dark").IsChecked = true; Settle(w);
        True(Named<Slider>(w, "Text outline").Value == 10 && Named<RadioButton>(w, "Dark").IsChecked == true, "one value again");
        typeof(HubWindow).GetMethod("Flush", All).Invoke(w, null);
        hub.Finish(); Wait(.05);
        foreach (var p in hub.Looks())
            True(SettingsFile.Read(p.Program.Folder,p.Fields["back"]) == "dark" && SettingsFile.Read(p.Program.Folder,p.Fields["size"]) == "3" &&
                SettingsFile.Read(p.Program.Folder,p.Fields["outline"]) == "10" &&
                SettingsFile.Read(p.Program.Folder,p.Fields["contrast"]) == "5", "all pills have it: " + p.Id);
        Reopen(ref w, ref hub, ref list);
        Open(w, "Hub"); OpenTab(w, "Look");
        True(Named<Slider>(w, "Text outline").Value == 10 && Named<RadioButton>(w, "XL").IsChecked == true, "also when the window is opened again");
    }

    // somebody new: nothing is on, so the window begins where the first pill is switched on, and the bar says what will come
    static void Beginning(HubWindow w, Hub hub, ListBox list, string pictures)
    {
        True(Get(w, "at").ToString() == "All", "a new user begins at the list of all pills");
        True(((UIElement)((FrameworkElement)Get(w, "firstHere")).Parent).IsVisible, "the bar shows where the first pill will be");
        w.UpdateLayout();
        int switches = new List<CheckBox>(Find<CheckBox>((ScrollViewer)Get(w, "page"))).Count;
        True(switches == 5, "each pill has its switch: " + switches);
        if (pictures != null) Save(w, Path.Combine(pictures, "hub-first.png"));
        foreach (var id in new[] { "netspeed", "phonesend", "pulse" }) hub.Config.Turn(id, true);
        w.Refresh(); w.UpdateLayout();
        int seen = 0;
        foreach (ListBoxItem item in list.Items) if (item.IsVisible) seen++;
        True(seen == 4 && !((UIElement)((FrameworkElement)Get(w, "firstHere")).Parent).IsVisible, "those that are on lie on the bar: " + seen);
        True(Get(w, "at").ToString() == "All", "and the list stays open");
        Fits(w, "all pills");
        for (w.Width = w.MinWidth; w.Width < 1200; w.Width += 140)
        {
            w.UpdateLayout();
            foreach (ListBoxItem item in list.Items)
                if (item.IsVisible) { var box = item.TransformToAncestor((Visual)Get(w, "bar")).TransformBounds(new Rect(item.RenderSize)); True(box.Left >= 0 && box.Right < ((FrameworkElement)Get(w, "bar")).ActualWidth - 90, "all lie on the bar at " + w.Width + ": " + box); }
        }
        w.Width = 1180; w.Height = 750;
        // the star only opens a page, and is found in the settings
        Open(w, "Hub");
        var star = new List<Button>(Find<Button>((DependencyObject)Get(w, "who"))).Find(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Star on GitHub");
        True(star != null && star.IsVisible && star.IsTabStop, "the settings offer a star on GitHub");
        list.SelectedIndex = 0; w.Refresh();
    }

    // pictures of the window as it is, dark and light, for somebody to look at
    // an update, a new pill, a copy outside, a fault and a question
    static void States(HubWindow w, Hub hub, ListBox list, string folder)
    {
        Action<string> keep = delegate(string name) { if (folder != null) Save(w, Path.Combine(folder, name)); };
        Look.Asked = true;
        w.Width = 1180; w.Height = 750;
        var before = new List<Widget>(hub.Widgets).FindAll(delegate(Widget x) { return !hub.Config.IsOn(x.M.Id); });
        foreach (var x in before) hub.Config.Turn(x.M.Id, true);
        Open(w, "All"); w.Refresh(); Fits(w, "every pill on");
        True(new List<CheckBox>(Find<CheckBox>((Visual)Get(w, "page"))).TrueForAll(delegate(CheckBox c) { return c.IsChecked == true; }), "with every pill on, every switch is on");
        keep("hub-all-on.png");
        foreach (var x in before) hub.Config.Turn(x.M.Id, false);
        hub.Offers = new List<Offer> { new Offer { Id = "pulse", Share = 100, Version = new Version(91, 0, 0), Notes = "Shows the temperature too." }, new Offer { Id = "coffee", Name = "Coffee timer", Description = "Counts down while it brews.", Share = 100, Version = new Version(1, 0, 0), IconData = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(hub.Root, "widgets", "pulse", "icon.png"))) } };
        typeof(Hub).GetField("HubOffers", All).SetValue(hub, new List<Offer> { new Offer { Id = "hub", Share = 100, Version = new Version(91, 0, 0), Notes = "" } });
        hub.Find("interlude").Standalone = @"C:\Users\You\Downloads\Interlude\Interlude.exe";
        hub.Find("phonesend").Problem = "Its program file is missing. Your antivirus may have removed it.";
        list.SelectedIndex = 0; w.Refresh(); Fits(w, "a copy outside"); keep("hub-outside.png");
        list.SelectedIndex = 3; w.Refresh(); Fits(w, "a fault"); keep("hub-problem.png");
        list.SelectedIndex = 4; w.Refresh(); Fits(w, "an update"); True(new List<TextBlock>(Find<TextBlock>((Visual)Get(w, "page"))).Exists(delegate(TextBlock t) { return t.Text == "PulsePill 91.0.0 is ready"; }), "the page of a pill tells of its update"); keep("hub-update.png");
        Open(w, "Hub"); Fits(w, "updates"); keep("hub-updates.png");
        Open(w, "All"); Fits(w, "a new pill"); True(new List<TextBlock>(Find<TextBlock>((Visual)Get(w, "page"))).Exists(delegate(TextBlock t) { return t.Text == "Coffee timer"; }), "a new pill is on the page of all pills"); keep("hub-new.png");
        typeof(HubWindow).GetMethod("AskToMoveIn", All).Invoke(w, new object[] { hub.Find("interlude") }); keep("hub-question.png");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Collapsed;
        hub.Offers = new List<Offer>(); typeof(Hub).GetField("HubOffers", All).SetValue(hub, new List<Offer>()); hub.Find("interlude").Standalone = null; hub.Find("phonesend").Problem = null;
        Look.Asked = null;
        w.Refresh();
    }

    static List<string> Words(HubWindow w)
    {
        w.UpdateLayout();
        var words = new List<string>();
        foreach (var t in Find<TextBlock>((Visual)Get(w, "page"))) if (t.IsVisible && t.Text != "") words.Add(t.Text);
        return words;
    }

    static Button Pressable(HubWindow w, string label)
    {
        foreach (var b in Find<Button>((Visual)Get(w, "page"))) if (b.IsVisible && (b.Content as string == label || System.Windows.Automation.AutomationProperties.GetName(b) == label)) return b;
        return null;
    }

    static List<Change> Brought(string version)
    {
        return new List<Change> { new Change { Version = new Version(version), New = new List<string> { "The ping beside the speed, also on the pill itself when there is room for it on your taskbar", "Limits for one evening", "A quieter pill while you play", "A sound of your own for the prayer reminder" },
            Fixed = new List<string> { "The numbers jumped when a cable was pulled", "A limit could be passed twice in one day", "The list of apps was empty after sleep" } } };
    }

    // Everything the page Updates can have to say, at every width.
    static void Updating(HubWindow w, Hub hub, string folder)
    {
        var own = typeof(Hub).GetField("HubOffers", All);
        var net = hub.Find("netspeed"); var pulse = hub.Find("pulse");
        var time = new DateTime(2026, 12, 28, 10, 15, 0);
        Action nothing = delegate
        {
            hub.Checking = false; hub.CheckProblem = null; hub.Checked = DateTime.MinValue; hub.Offers = new List<Offer>(); own.SetValue(hub, new List<Offer>());
            hub.HubUpdating = false; hub.HubPercent = 0; hub.HubProblem = null; hub.Unfinished = ""; hub.Done.Clear();
            foreach (var x in new[] { net, pulse }) { x.Busy = null; x.Problem = null; x.Percent = 0; x.NotUpdated = false; }
        };
        Action two = delegate
        {
            hub.Checked = time;
            hub.Offers = new List<Offer> { new Offer { Id = "netspeed", Share = 100, Version = new Version(91, 0, 0), Notes = "Shows the ping, and is quieter while you play.", Changes = Brought("91.0.0") }, new Offer { Id = "pulse", Share = 100, Version = new Version(91, 0, 0), Notes = "" } };
            own.SetValue(hub, new List<Offer> { new Offer { Id = "hub", Share = 100, Version = new Version(91, 0, 0), Notes = "Round corners, and pills that are dragged in the window." } });
        };
        // name, what is so, words that have to be there, buttons that have to be there
        var states = new List<Tuple<string, Action, string[], string[]>>
        {
            Tuple.Create("new", new Action(delegate { }), new[] { "Not checked yet" }, new[] { "Check now" }),
            Tuple.Create("looking", new Action(delegate { hub.Checking = true; }), new[] { "Looking for updates" }, new[] { "Looking" }),
            Tuple.Create("none", new Action(delegate { hub.Checked = time; }), new[] { "Everything is up to date" }, new[] { "Check now" }),
            Tuple.Create("offline", new Action(delegate { hub.Checked = time; hub.CheckProblem = "Could not reach the update page. Check your internet connection."; }), new[] { "Could not reach the update page. Check your internet connection." }, new[] { "Try again" }),
            Tuple.Create("ready", two, new[] { "3 updates are ready", "Pill Hub 91.0.0", "PulsePill 91.0.0", "New", "Fixed", "Limits for one evening", "The numbers jumped when a cable was pulled" }, new[] { "Update all", "Update PulsePill", "Update Pill Hub" }),
            Tuple.Create("working", new Action(delegate { two(); net.Busy = "Updating, 34%"; net.Percent = 34; hub.Unfinished = "netspeed,pulse,hub"; }), new[] { "34%", "Waiting" }, new[] { "Updating" }),
            Tuple.Create("installing", new Action(delegate { two(); net.Busy = "Updating, 100%"; net.Percent = 100; hub.HubUpdating = true; hub.HubPercent = 61; hub.Unfinished = "netspeed,hub"; }), new[] { "Installing", "61%" }, new[] { "Update PulsePill" }),
            Tuple.Create("failed", new Action(delegate { two(); net.NotUpdated = true; net.Problem = "The download failed. Check your internet connection and try again."; hub.HubProblem = "The download is damaged, so nothing was changed. Try again later."; }), new[] { "Not updated", "The download failed. Check your internet connection and try again.", "The download is damaged, so nothing was changed. Try again later." }, new[] { "Update all", "Try again" }),
            Tuple.Create("done", new Action(delegate { hub.Checked = time; hub.Done.Add(new NewsItem { Name = "NetSpeedPill 91.0.0", Notes = "Shows the ping, and is quieter while you play." }); hub.Done.Add(new NewsItem { Name = "Pill Hub 91.0.0" }); }), new[] { "Everything is up to date", "Just updated", "Pill Hub 91.0.0", "Your settings are as before." }, new[] { "Check now" }),
            Tuple.Create("done-new", new Action(delegate { hub.Checked = time; hub.Done.Add(NewsItem.Make("hub", "Pill Hub", new Version(1, 5, 2), new Version(1, 6, 0), Hub.Changes, null)); hub.Done.Add(NewsItem.Make("netspeed", "NetSpeedPill", new Version(1, 0, 0), new Version(91, 0, 0), Brought("91.0.0"), null)); }), new[] { "Just updated", "Pill Hub 1.6.0", "New", "Fixed", "Limits for one evening", "2 more under \"What is new\"" }, new string[0]),
            Tuple.Create("put-back", new Action(delegate { hub.Checked = time; hub.HubProblem = "The new Pill Hub does not run on this PC, so the version you had is back."; }), new[] { "The new Pill Hub does not run on this PC, so the version you had is back.", "Everything is up to date" }, new[] { "Report a problem" })
        };
        Look.Asked = true;
        foreach (double width in Widths)
        {
            w.Width = width; w.Height = width == Widths[0] ? w.MinHeight : 700;
            nothing(); Open(w, "Hub"); OpenTab(w, "Updates");
            foreach (var state in states)
            {
                nothing(); state.Item2(); w.Refresh();
                string where = "updates, " + state.Item1 + " at " + width;
                Fits(w, where);
                var words = Words(w);
                foreach (var need in state.Item3) True(words.Contains(need), where + ": it says " + need + ", not " + string.Join(" / ", words));
                foreach (var need in state.Item4) { var b = Pressable(w, need); True(b != null && b.IsTabStop && b.Focusable && b.FocusVisualStyle != null, where + ": there is a button " + need); }
                if (folder != null && (width == 780 || width == 1120)) Save(w, Path.Combine(folder, "updates " + state.Item1 + " " + width + ".png"));
            }
        }
        // the page What is new: what waits, then everything that is here
        foreach (double width in Widths)
        {
            w.Width = width; w.Height = width == Widths[0] ? w.MinHeight : 900;
            foreach (bool waits in new[] { false, true })
            {
                nothing(); if (waits) two();
                Open(w, "Hub"); OpenTab(w, "What is new"); w.Refresh();
                string where = "what is new at " + width + (waits ? ", with updates" : "");
                Fits(w, where);
                var words = Words(w);
                foreach (var need in new[] { "Pill Hub", "Net speed and Prayer times", "PulsePill", "PhoneSend", "Interlude", "1.6.0", "28 December 2026", "New", "Fixed" }) True(words.Contains(need), where + ": it says " + need);
                True(words.Contains("Ready to install") == waits && words.Contains("NetSpeedPill 91.0.0") == waits && Pressable(w, "Go to Updates") != null == waits, where + ": what waits is there only when something waits");
                True(!words.Exists(s => s.StartsWith("1.7.0")) || Hub.Version >= new Version(1, 7, 0), where + ": nothing that is still to come");
                if (folder != null && (width == 780 || width == 1120)) Save(w, Path.Combine(folder, "news " + (waits ? "waits " : "") + width + ".png"));
            }
        }
        Press(Pressable(w, "Go to Updates"));
        True(Words(w).Contains("3 updates are ready"), "and its button leads to them");
        nothing(); w.ShowUpdates();
        if (folder != null) { Look.Asked = false; foreach (int i in new[] { 5, 7 }) { w.Width = 1120; nothing(); states[i].Item2(); w.Refresh(); Save(w, Path.Combine(folder, "updates " + states[i].Item1 + " light.png")); } }

        // while an update is on its way the line stays, so that nothing jumps and the keyboard stays where it is
        nothing(); two(); w.Refresh();
        var button = Pressable(w, "Update PulsePill");
        pulse.Busy = "Updating, 5%"; pulse.Percent = 5; w.Refresh(); w.UpdateLayout();
        var bars = new List<ProgressBar>(Find<ProgressBar>((Visual)Get(w, "page"))).FindAll(b => b.IsVisible);
        True(bars.Count == 1 && bars[0].Value == 5 && !button.IsVisible, "the button gives its place to the bar");
        pulse.Busy = null; pulse.NotUpdated = true; pulse.Problem = "The download was interrupted. Try again."; w.Refresh(); w.UpdateLayout();
        True(Pressable(w, "Update PulsePill") == button && button.Content as string == "Try again", "and it is the same button afterwards");
        nothing();
        Look.Asked = null;
        w.Refresh();
    }

    // Help: all of it in one place, and each reached with the keyboard.
    static void Helping(HubWindow w)
    {
        w.Width = 1120; w.Height = 700;
        Open(w, "Hub"); OpenTab(w, "Help"); w.UpdateLayout();
        var buttons = new List<Button>(Find<Button>((Visual)Get(w, "page"))).FindAll(b => b.IsVisible);
        True(buttons.Count == 5, "guide, report, log, version and what is new: " + buttons.Count);
        double y = -1;
        foreach (var b in buttons)
        {
            double at = b.TransformToAncestor((Visual)((ScrollViewer)Get(w, "page")).Content).Transform(new Point()).Y;
            True(b.Focusable && (b.IsTabStop || !b.IsEnabled) && b.FocusVisualStyle != null && b.TabIndex == int.MaxValue && at > y, "Tab reaches " + b.Content + " after the one above it");
            y = at;
        }
        foreach (var need in new[] { "The guide", "Something does not work?", "What Pill Hub wrote down", "Pill Hub " + Hub.Version, "What is new" }) True(Words(w).Contains(need), "Help has " + need);
        // the log, the version and the page are not pressed: they would open programs and change the clipboard of whoever sits here
        Press(Pressable(w, "Start the guide"));
        True(((Grid)Get(w, "cover")).Visibility == Visibility.Visible && Says(w, "Welcome to Pill Hub"), "the guide opens from Help"); // no pill runs in this test; with pills: GuideTest.cs
        Press(w, "I will look around myself");
        Press(Pressable(w, "Report a problem"));
        True(Words(w).Contains("What happened?"), "and so does the report");
        Open(w, "Hub");
    }

    static void Pictures(HubWindow w, Hub hub, ListBox list, string folder)
    {
        foreach (bool dark in new[] { true, false })
        {
            Look.Asked = dark;
            string end = dark ? "-dark.png" : "-light.png";
            w.Width = 1180; w.Height = 750;
            Open(w, "All"); Save(w, Path.Combine(folder, "hub-all" + end));
            Each(w, list, delegate(string name)
            {
                if (name.EndsWith("How it works") || name.StartsWith("pill 1,") || name.StartsWith("settings")) Save(w, Path.Combine(folder, "hub " + name + end));
            });
            w.Width = w.MinWidth; w.Height = w.MinHeight;
            list.SelectedIndex = 1; w.Refresh(); OpenTab(w, "Look"); Save(w, Path.Combine(folder, "hub-small" + end));
        }
        foreach (bool dark in new[] { true, false })
        {
            Look.Asked = dark;
            var previews = new List<byte[]>();
            foreach (var file in Directory.GetFiles(Path.Combine(hub.Root, "widgets"), "preview*.png", SearchOption.AllDirectories)) previews.Add(File.ReadAllBytes(file));
            var setup = SetupWindow.ToInstall(null, new Version(1, 6, 0), true, previews);
            setup.WindowStartupLocation = WindowStartupLocation.Manual; setup.Left = -5000; setup.ShowInTaskbar = setup.ShowActivated = false;
            setup.Show(); setup.UpdateLayout();
            // not the wallpaper of whoever runs this: the picture is for the README
            foreach (var stage in Find<Border>(setup)) if (stage.Height == 120) stage.Background = new LinearGradientBrush(Color.FromRgb(0x18, 0x26, 0x3C), Color.FromRgb(0x4A, 0x6C, 0x92), 0);
            setup.UpdateLayout();
            Save(setup, Path.Combine(folder, "setup" + (dark ? "-dark.png" : "-light.png")));
            setup.Close();
        }
        // every settings page at every width that is checked, and those of the pills in the smallest window
        Look.Asked = true;
        foreach (double width in Widths)
        {
            w.Width = width; w.Height = width == Widths[0] ? w.MinHeight : 700;
            Each(w, list, delegate(string name) { if (name.StartsWith("settings") || width == Widths[0] && name.StartsWith("pill") && !name.EndsWith("How it works")) Save(w, Path.Combine(folder, "at " + width + " " + name + ".png")); });
        }
        Look.Asked = null;
        list.SelectedIndex = 0; w.Refresh();
    }

    static readonly double[] Widths = { 780, 960, 1120, 1536, 2560 };

    static IEnumerable<T> OnSheet<T>(HubWindow w) where T : DependencyObject { w.UpdateLayout(); return Find<T>((Grid)Get(w, "cover")); }
    static void Press(HubWindow w, string label)
    {
        foreach (var b in OnSheet<Button>(w)) if (b.Content as string == label) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(.05); return; }
        throw new Exception("No button " + label);
    }
    static bool Says(HubWindow w, string words) { foreach (var t in OnSheet<TextBlock>(w)) if (t.Text == words) return true; return false; }

    // the question of a pill that has to be told something, outside the guide
    static void AskedOnce(HubWindow w, Hub hub)
    {
        var cover = (Grid)Get(w, "cover");
        w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout();
        var program = hub.Find("netspeed");
        var part = program.M.Parts.Find(delegate(Part p) { return p.Id == "prayer"; });
        var asked = typeof(HubWindow).GetMethod("Asked", All);
        File.Delete(Path.Combine(program.Folder, "prayer.txt"));
        var list = (List<Setting>)asked.Invoke(w, new object[] { program, part });
        True(list.Count == 1 && list[0].Key == "City", "prayer times ask for the city when none was chosen");
        True(((List<Setting>)asked.Invoke(w, new object[] { program, program.M.Parts.Find(delegate(Part p) { return p.Id == "speed"; }) })).Count == 0, "net speed asks nothing");
        typeof(HubWindow).GetMethod("AskSetup", All).Invoke(w, new object[] { program, part, list });
        True(Says(w, "Which city are you in?"), "the question is up");
        foreach (var city in OnSheet<ComboBox>(w)) city.SelectedIndex = list[0].Options.FindIndex(delegate(Option o) { return o.Value == "London"; });
        Press(w, "Save");
        hub.Finish(); Wait(.1);
        True(cover.Visibility != Visibility.Visible && SettingsFile.Read(program.Folder, list[0]) == "London", "the city is saved: " + SettingsFile.Read(program.Folder, list[0]));
        True(((List<Setting>)asked.Invoke(w, new object[] { program, part })).Count == 0, "and not asked again");
    }

    static Color Of(ResourceDictionary d, string name) { return ((SolidColorBrush)d[name]).Color; }

    static Color On(Brush glass, Color below, double at)
    {
        var solid = glass as SolidColorBrush;
        if (solid != null) return Look.Over(solid.Color, below);
        var stops = ((LinearGradientBrush)glass).GradientStops;
        return Look.Over(stops[at < 0.5 ? 0 : stops.Count - 1].Color, below);
    }

    // Everything on glass is measured on the light itself: at the brightest and at the darkest point behind it, for every light.
    static void Colours()
    {
        double worst = 99;
        string where0 = "";
        foreach (bool dark in new[] { true, false })
            foreach (var named in new[] { Color.FromRgb(0x8C, 0xCB, 0xFF), Color.FromRgb(0xFF, 0xCE, 0x85), Color.FromRgb(0x7C, 0xE3, 0xBE), Color.FromRgb(0xFF, 0x9E, 0x8F), Color.FromRgb(0xDD, 0xB0, 0xFF), Color.FromRgb(0xB9, 0xC2, 0xFF), Colors.White, Color.FromRgb(0x10, 0x10, 0x14), Color.FromRgb(0xFF, 0xE6, 0) })
            {
                var d = new ResourceDictionary();
                var lamp = Look.LampOf("x", "#" + named.ToString().Substring(3)); // as a pill names it
                Look.Put(d, dark, lamp);
                var lights = Glass.Draw(dark, lamp);
                foreach (bool open in new[] { true, false })
                {
                    var points = open ? lights.OpenPoints : lights.SoftPoints;
                    Color most = Colors.Black, least = Colors.White;
                    for (int i = 0; i < points.Length / (open ? 14 : 1); i += 4) // beside the glass there are words only at the top
                    {
                        var c = Color.FromRgb(points[i + 2], points[i + 1], points[i]);
                        if (Look.Contrast(c, Colors.Black) > Look.Contrast(most, Colors.Black)) most = c;
                        if (Look.Contrast(c, Colors.Black) < Look.Contrast(least, Colors.Black)) least = c;
                    }
                    foreach (var light in new[] { most, least }) for (int corner = 0; corner < 2; corner++)
                    {
                        string where = (dark ? "dark" : "light") + " with " + lamp + (open ? ", beside the glass: " : ", on the glass: ");
                        var page = open ? light : On((Brush)d["Glass"], light, corner);
                        Action<string, Color, double> check = delegate(string text, Color below, double least0)
                        {
                            double c = Look.Contrast(text == "Edge" || text == "OnEdge" ? Look.Over(Of(d, text), below) : Of(d, text), below);
                            True(c >= least0, where + text + " " + c.ToString("0.0"));
                            if (least0 == 4.5 && c < worst) { worst = c; where0 = where + text; }
                        };
                        check("Ink", page, 4.5);
                        if (open) continue;
                        check("Muted", page, 4.5);
                        check("Edge", page, 3); // a switch that is off
                        True(Math.Max(Look.Contrast(Of(d, "Accent"), page), Look.Contrast(Look.Over(Of(d, "OnEdge"), page), page)) >= 3, where + "a switch that is on");
                        check("AccentInk", page, 3);
                        foreach (var on in new[] { "Raised", "Well", "Hover" }) check("Ink", On((Brush)d[on], page, 0), 4.5);
                        check("Muted", On((Brush)d["Well"], page, 0), 4.5); // the words that are not chosen
                        check("Warn", page, 4.5);
                        foreach (var on in new[] { "WarnBack", "AccentBack" }) check("Ink", On((Brush)d[on], page, 0), 4.5);
                        check("Press", page, 3);
                        var band = On((Brush)d["Band"], light, corner); // of the guide
                        check("Ink", band, 4.5);
                        check("Muted", band, 4.5);
                        check("AccentInk", band, 3);
                    }
                }
                foreach (var text in new[] { "Ink", "Muted" }) foreach (var on in new[] { "Page", "Panel" })
                    True(Look.Contrast(Of(d, text), Of(d, on)) >= 4.5, text + " on " + on);
                True(Look.Contrast(Of(d, "OnPress"), Of(d, "Press")) >= 4.5, "the main button");
            }
        Console.WriteLine("      the weakest words have a contrast of {0:0.0} ({1})", worst, where0);
    }

    // The light is drawn for each colour once; after that a page only stretches it. Without a graphics card, as the hub runs.
    // The corners of the window are round, also behind a question, and not when it fills the screen.
    static void Corners(HubWindow w)
    {
        w.Width = 1180; w.Height = 750; w.UpdateLayout(); Wait(0.3);
        Func<Visual, int, int, byte> seen = delegate(Visual what, int x, int y)
        {
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(what);
            var point = new byte[4];
            picture.CopyPixels(new Int32Rect(x < 0 ? picture.PixelWidth + x : x, y < 0 ? picture.PixelHeight + y : y, 1, 1), point, 4, 0);
            return point[3];
        };
        bool round = Environment.OSVersion.Version.Build < 22000; // Windows 11 does it by itself
        Action<string> check = delegate(string when)
        {
            foreach (int x in new[] { 1, -2 }) foreach (int y in new[] { 1, -2 }) Near(round ? 0 : 255, seen(w, x, y), when + ", the corner is " + (round ? "see-through" : "there"));
            foreach (int x in new[] { 8, -9 }) foreach (int y in new[] { 8, -9 }) Near(255, seen(w, x, y), when + ", and what is inside of it is not");
        };
        check("the window");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Visible; w.UpdateLayout();
        check("behind a question");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Collapsed;
        // how large it may get: as large as the screen without the taskbar
        if (round)
        {
            IntPtr sizes = System.Runtime.InteropServices.Marshal.AllocHGlobal(40);
            for (int i = 0; i < 10; i++) System.Runtime.InteropServices.Marshal.WriteInt32(sizes, i * 4, 0);
            object[] with = { new System.Windows.Interop.WindowInteropHelper(w).Handle, 0x24, IntPtr.Zero, sizes, false };
            typeof(HubWindow).GetMethod("Limit", All).Invoke(w, with);
            var area = SystemParameters.WorkArea;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
            {
                double scale = g.DpiX / 96;
                True(Math.Abs(System.Runtime.InteropServices.Marshal.ReadInt32(sizes, 8) - area.Width * scale) < 2 && Math.Abs(System.Runtime.InteropServices.Marshal.ReadInt32(sizes, 12) - area.Height * scale) < 3, "maximized, it leaves the taskbar free");
            }
            System.Runtime.InteropServices.Marshal.FreeHGlobal(sizes);
        }
    }

    static void Light(HubWindow w, ListBox list)
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) Glass.Draw(true, Color.FromRgb((byte)(i * 40), 200, 255));
        double one = t.Elapsed.TotalMilliseconds / 5;
        w.Width = 1180; w.Height = 750; w.UpdateLayout();
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(1180, 750, 96, 96, PixelFormats.Pbgra32);
        Func<Visual, double> draw = delegate(Visual what) { picture.Render(what); double best = 1e9; for (int i = 0; i < 10; i++) { t.Restart(); picture.Clear(); picture.Render(what); best = Math.Min(best, t.Elapsed.TotalMilliseconds); } return best; }; // the other tests run at the same time
        // a new size of the window: the ground is put together again
        var compose = typeof(Glass).GetMethod("Compose", BindingFlags.Static | BindingFlags.NonPublic);
        var places = Get(Get(w, "glass"), "places");
        var lights = Glass.Draw(true, Colors.White);
        Action<int, int, double> size = delegate(int wide, int high, double scale) { compose.Invoke(null, new object[] { lights, true, places, wide, high, scale, 12.0 }); };
        size(1180, 750, 1);
        t.Restart(); for (int i = 0; i < 5; i++) size(1180, 750, 1); double ground = t.Elapsed.TotalMilliseconds / 5;
        t.Restart(); size(3840, 2160, 2); double huge = t.Elapsed.TotalMilliseconds;
        Console.WriteLine("      the ground for a new size {0:0} ms, for a whole 4K screen {1:0} ms", ground, huge);
        double glass = draw((Visual)Get(w, "glass")), all = draw((Visual)w.Content);
        Console.WriteLine("      a new light {0:0} ms; the whole window drawn {1:0} ms, of it the light and the glass {2:0} ms", one, all, glass);
        True(all < 150, "the glass is quick");
    }

    // An open window looks every two seconds whether something has changed, so that look has to be cheap.
    static void Cost(HubWindow w, Hub hub, ListBox list)
    {
        foreach (var page in new[] { "a pill's page", "the look of all pills" })
        {
            if (page == "a pill's page") list.SelectedIndex = 0; else { Open(w, "Hub"); OpenTab(w, "Look"); }
            w.Refresh(); w.UpdateLayout();
            var t = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < 50; n++) { w.Refresh(); w.UpdateLayout(); }
            Console.WriteLine("      one look at the taskbar, on {0}: {1:0.00} ms", page, t.Elapsed.TotalMilliseconds / 50);
        }
        list.SelectedIndex = 0; w.Refresh(); w.UpdateLayout();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool SetProp(IntPtr h, string name, IntPtr value);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);

    // A pill in a stack can be moved to the taskbar from its page, also with the keyboard. This test plays the pill.
    static void Stacked(HubWindow w, Hub hub, ListBox list, string pictures)
    {
        int asked = 0;
        uint message = RegisterWindowMessage("PillHub.TakeOut");
        var pill = hub.Find("pulse");
        using (var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("PulsePill") { WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1, PositionX = -5000 }))
        {
            source.AddHook(delegate(IntPtr h, int m, IntPtr x, IntPtr y, ref bool handled) { if (m == message) asked++; return IntPtr.Zero; });
            SetProp(source.Handle, "PillHub.Pill", new IntPtr((1 << 24) + 16)); // as a pill writes it
            typeof(Widget).GetField("Proc", All).SetValue(pill, Os.Watched.Open(System.Diagnostics.Process.GetCurrentProcess().Id));
            hub.Config.Turn("pulse", true);
            list.SelectedIndex = 4;
            OpenTab(w, "Taskbar");
            w.Width = 960; w.Height = 700;
            w.Refresh(); w.UpdateLayout();
            Func<Button> move = delegate { foreach (var b in Find<Button>(w)) if ((b.Content as string) == "Move to taskbar") return b; return null; };
            True(move() == null, "a pill by itself has no such button");
            True(Get(((ListBoxItem)list.Items[0]).Tag, "Id") as string == "pulse", "the bar has the order of the taskbar");
            foreach (int state in new[] { 1, 2 })
            {
                SetProp(source.Handle, "PillHub.Shares", new IntPtr((1 << 24) + state));
                w.Refresh(); w.UpdateLayout();
                var button = move();
                True(button != null && button.IsEnabled == (state == 2), state == 2 ? "a pill in a stack can be moved to the taskbar" : "it is grey while there is no room");
                if (button == null) continue;
                Fits(w, "the page of a pill in a stack");
                if (state == 1) continue;
                if (pictures != null) Save(w, Path.Combine(pictures, "hub-move-to-taskbar.png"));
                True(button.Focusable && button.IsTabStop && button.Focus(), "the keyboard reaches it");
                Press(button);
                Wait(0.2);
                True(asked == 1, "and the pill is asked once: " + asked);
            }
        }
        typeof(Widget).GetField("Proc", All).SetValue(pill, null); // the test is not ended with the hub
        w.Refresh(); w.UpdateLayout();
    }

    // A pill that is only a window: it writes on it what a pill writes, and does what the hub asks, as Put in src/shared/taskbar/BarCarry.cs.
    sealed class Fake : IDisposable
    {
        public static readonly List<List<Fake>> Places = new List<List<Fake>>();
        public static bool Refuses; // there is no room
        public static int Asked;
        static readonly uint put = RegisterWindowMessage("PillHub.Put"), takeOut = RegisterWindowMessage("PillHub.TakeOut");
        public readonly string Name;
        public bool Locked;
        readonly System.Windows.Interop.HwndSource source;
        public Fake(string name)
        {
            Name = name;
            source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters(name) { WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1, PositionX = -9000, PositionY = -9000 });
            source.AddHook(delegate(IntPtr h, int m, IntPtr x, IntPtr y, ref bool handled)
            {
                if (m == takeOut) { Asked++; var from = Of(this); from.Remove(this); Places.Insert(Places.IndexOf(from) + 1, new List<Fake> { this }); Write(); }
                if (m != put) return IntPtr.Zero;
                Asked++;
                if (Refuses) return IntPtr.Zero;
                Fake other = null;
                foreach (var place in Places) foreach (var f in place) if (f.source.Handle == x) other = f;
                int how = (int)y & 3;
                var moves = ((int)y & 4) != 0 ? Of(this) : new List<Fake> { this };
                var to = Of(other);
                if (((int)y & 4) != 0) Places.Remove(moves); else Of(this).Remove(this);
                if (how == 3) to.AddRange(moves); else Places.Insert(Places.IndexOf(to) + (how == 2 ? 1 : 0), moves);
                Places.RemoveAll(delegate(List<Fake> l) { return l.Count == 0; });
                Write();
                return IntPtr.Zero;
            });
            Places.Add(new List<Fake> { this });
        }
        static List<Fake> Of(Fake f) { return Places.Find(delegate(List<Fake> l) { return l.Contains(f); }); }
        public static void Write()
        {
            for (int i = 0; i < Places.Count; i++)
                foreach (var f in Places[i])
                {
                    bool shares = Places[i].Count > 1;
                    int left = -9000 + i * 200;
                    SetWindowPos(f.source.Handle, IntPtr.Zero, left, -9000, 1, 1, 0x0004 | 0x0010);
                    SetProp(f.source.Handle, "PillHub.Pill", new IntPtr((1 << 24) + 16 + (f.Locked ? 1 : 0)));
                    SetProp(f.source.Handle, "PillHub.Shares", shares ? new IntPtr((1 << 24) + 2) : IntPtr.Zero);
                    SetProp(f.source.Handle, "PillHub.Place", shares ? new IntPtr((1 << 24) + left) : IntPtr.Zero);
                    SetProp(f.source.Handle, "PillHub.Front", shares ? new IntPtr((1 << 24) + (f == Places[i][Places[i].Count - 1] ? 1 : 0)) : IntPtr.Zero);
                }
        }
        public static string All { get { return string.Join(" ", Places.ConvertAll(delegate(List<Fake> l) { return string.Join("+", l.ConvertAll(delegate(Fake f) { return f.Name; })); })); } }
        public void Dispose() { source.Dispose(); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    // Dragging on the bar of the window, and the same with the keyboard.
    static void Dragged(HubWindow w, Hub hub, ListBox list, string pictures)
    {
        w.Width = 1180; w.Height = 750;
        var fakes = new List<Fake>();
        var widgets = new[] { hub.Find("netspeed"), hub.Find("pulse"), hub.Find("phonesend") };
        var names = new Dictionary<string, string> { { "netspeed/speed", "N" }, { "netspeed/prayer", "P" }, { "pulse/", "U" }, { "phonesend/", "S" } };
        var before = new Dictionary<Part, string>();
        foreach (var x in widgets)
        {
            typeof(Widget).GetField("Proc", All).SetValue(x, Os.Watched.Open(System.Diagnostics.Process.GetCurrentProcess().Id));
            if (!hub.Config.IsOn(x.M.Id)) hub.Config.Turn(x.M.Id, true);
            foreach (var part in x.M.Parts) { before[part] = part.Window; part.Window = names[x.M.Id + "/" + part.Id]; fakes.Add(new Fake(part.Window)); }
        }
        Fake.Write();
        w.Refresh(); w.UpdateLayout();
        Func<string, object> row = delegate(string name)
        {
            foreach (ListBoxItem item in list.Items) { string own; if (names.TryGetValue(Get(item.Tag, "Id") + "/" + Get(item.Tag, "PartId"), out own) && own == name) return item.Tag; }
            return null;
        };
        Func<string, ListBoxItem> itemOf = delegate(string name) { return (ListBoxItem)Get(row(name), "Item"); };
        Func<string> bar = delegate // as the window shows it: the pills that are seen, with the number of their stack
        {
            string s = "";
            foreach (ListBoxItem item in list.Items)
            {
                if (item.Visibility != Visibility.Visible) continue;
                string own; names.TryGetValue(Get(item.Tag, "Id") + "/" + Get(item.Tag, "PartId"), out own);
                var mates = Get(item.Tag, "Mates") as System.Collections.ICollection;
                s += (s == "" ? "" : " ") + own + (mates == null ? "" : "" + mates.Count);
                True((mates == null ? 0 : mates.Count) == ((StackPanel)Get(item.Tag, "Dots")).Children.Count, "a dot for each pill of a stack");
            }
            return s;
        };
        Action<string, object[]> call = delegate(string method, object[] with) { typeof(HubWindow).GetMethod(method, All).Invoke(w, with); };
        Func<string, Rect> box = delegate(string name) { w.UpdateLayout(); var i = itemOf(name); return i.TransformToVisual((Visual)Get(w, "all")).TransformBounds(new Rect(i.RenderSize)); };
        // carries a pill in steps to a part of another one: 0 its left edge, 1 its right one
        Action<string, bool, string, double, double> carry = delegate(string name, bool grip, string to, double part, double down)
        {
            var from = box(name); var goal = box(to);
            var at = new Point(from.Left + (grip ? 5 : from.Width / 2), from.Top + 20);
            var end = new Point(goal.Left + goal.Width * part, goal.Top + 20 + down);
            call("Take", new object[] { row(name), grip, at });
            for (int i = 1; i <= 5; i++) call("Carry", new object[] { new Point(at.X + (end.X - at.X) * i / 5, at.Y + (end.Y - at.Y) * i / 5) });
            w.UpdateLayout();
        };
        Action<string, string> letGo = delegate(string expected, string what) { call("LetGo", null); Wait(0.25); True(bar() == expected, what + ": " + bar() + ", not " + expected + "; " + Fake.All); };
        Func<string> said = delegate { return ((TextBlock)Get(w, "said")).Text; };

        True(Fake.All == "N P U S" && bar() == "N P U S", "the bar shows them as they lie on the taskbar: " + bar());
        var mark = itemOf("N").Template.FindName("Grip", itemOf("N")) as FrameworkElement;
        True(mark != null && mark.Opacity == 0, "a pill by itself shows its handle only when it is pointed at");
        call("Take", new object[] { row("N"), false, new Point(100, 80) });
        call("Carry", new object[] { new Point(103, 82) });
        letGo("N P U S", "a click moves nothing");
        True(Fake.Asked == 0, "and asks nothing");

        // the press itself, as Windows gives it: the list chooses the pill and takes the mouse, then the bar takes it from the list
        foreach (string name in new[] { "N", "U", "U" })
        {
            var pressed = itemOf(name);
            // windows of other programs, such as the tests beside this one, may take the mouse in that moment, and then it is let go
            for (int i = 0; i < 12 && Mouse.Captured != Get(w, "bar"); i++)
            {
                pressed.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent, Source = pressed });
                Wait(0.05);
            }
            True(Get(w, "hand") != null && Mouse.Captured == Get(w, "bar"), name + " is in the hand after a press" + (Get(w, "hand") == null ? ": it is not" : "") + ", the mouse is with " + (Mouse.Captured == null ? "nobody" : Mouse.Captured.GetType().Name));
            Mouse.Capture(null);
            True(Get(w, "hand") == null, "and goes back when another window takes the mouse");
        }

        carry("N", false, "U", 0.95, 0);
        True(said() == "Place it here", "it says what will happen: " + said());
        True(itemOf("N").Opacity < 0.5, "its old place is empty meanwhile");
        if (pictures != null) Save(w, Path.Combine(pictures, "hub-drag-place.png"));
        letGo("P U N S", "a pill goes between two others");
        carry("N", false, "P", 0.5, 0);
        True(said().StartsWith("Stack with "), "over the middle of another it says so: " + said());
        if (pictures != null) Save(w, Path.Combine(pictures, "hub-drag-stack.png"));
        letGo("N2 U S", "and makes a stack");
        True(mark.Opacity > 0.5 || ((FrameworkElement)itemOf("N").Template.FindName("Grip", itemOf("N"))).Opacity > 0.5, "a stack always shows its handle");
        list.SelectedItem = itemOf("N"); w.Refresh();
        OpenTab(w, "Taskbar"); w.UpdateLayout();
        Fits(w, "the place of a pill in a stack");
        var others = new List<Button>(Find<Button>((DependencyObject)Get(w, "body"))).FindAll(b => System.Windows.Automation.AutomationProperties.GetName(b).Contains("Prayer times"));
        True(others.Count == 1, "its page shows the others of the stack");
        if (pictures != null) Save(w, Path.Combine(pictures, "hub-stack.png"));
        Press(others[0]); Wait(0.05);
        True(bar() == "P2 U S" && (string)Get(w, "tab") == "Taskbar", "a click there opens the other one: " + bar());
        call("Next", new object[] { row("P"), 1 });
        True(bar() == "N2 U S", "and a click on the dots turns to the next: " + bar());

        carry("N", true, "S", 0.95, 0); letGo("U S N2", "the handle takes the whole stack");
        carry("N", false, "N", 0.5, 0); letGo("U S N2", "let go where it was, nothing changes");
        carry("N", false, "S", 0.5, 200);
        True(said() == "Let go to cancel", "away from the bar it says that nothing will happen: " + said());
        letGo("U S N2", "and nothing does");
        carry("N", false, "S", 0.5, 0); call("Cancel", null);
        True(bar() == "U S N2" && Get(w, "hand") == null, "Escape puts it back: " + bar());
        carry("N", false, "U", 0.05, 0); letGo("N U S P", "one leaves its stack, and the other is alone again");
        int asked = Fake.Asked;
        carry("N", false, "U", 0.1, 0); letGo("N U S P", "where it lies already");
        True(Fake.Asked == asked, "nothing is asked for");
        Fake.Refuses = true;
        carry("N", false, "P", 0.95, 0); call("LetGo", null); Wait(1.6);
        True(bar() == "N U S P" && said() == "There is no room there" && ((UIElement)Get(w, "word")).IsVisible, "the window says when there is no room: " + said());
        Fake.Refuses = false;
        fakes.Find(delegate(Fake f) { return f.Name == "U"; }).Locked = true; Fake.Write(); w.Refresh();
        carry("U", false, "N", 0.5, 0);
        True(said().StartsWith("It is locked"), "a locked one stays, and it says why: " + said());
        letGo("N U S P", "it is where it was");
        fakes.Find(delegate(Fake f) { return f.Name == "U"; }).Locked = false; Fake.Write(); w.Refresh();

        // the keyboard
        Action<string, Key, string, string> key = delegate(string name, Key k, string expected, string what)
        {
            list.SelectedItem = itemOf(name); w.Refresh();
            True((bool)typeof(HubWindow).GetMethod("Pressed", All).Invoke(w, new object[] { row(name), k, ModifierKeys.Control }), "the key is taken");
            Wait(0.25);
            True(bar() == expected, what + ": " + bar() + ", not " + expected + " (" + said() + ")");
        };
        key("N", Key.Right, "U N S P", "Ctrl and right");
        key("N", Key.Left, "N U S P", "Ctrl and left");
        key("N", Key.Left, "N U S P", "the first one stays");
        True(said() == "It is the first one", "and it says so: " + said());
        key("S", Key.Down, "N U S2", "Ctrl and down puts it onto the next");
        True(System.Windows.Automation.AutomationProperties.GetName(itemOf("S")).Contains("in a stack with Prayer times"), "a screen reader hears of the stack: " + System.Windows.Automation.AutomationProperties.GetName(itemOf("S")));
        key("S", Key.Left, "N S2 U", "the whole stack moves");
        True((bool)typeof(HubWindow).GetMethod("Pressed", All).Invoke(w, new object[] { row("S"), Key.Down, ModifierKeys.None }) && bar() == "N P2 U", "up and down turn through it: " + bar());
        key("P", Key.Up, "N S P U", "Ctrl and up takes it out");
        True(!(bool)typeof(HubWindow).GetMethod("Pressed", All).Invoke(w, new object[] { row("N"), Key.Right, ModifierKeys.None }), "the arrows alone still go from pill to pill");

        // the narrowest window, where many pills are drawn smaller
        w.Width = 780; w.UpdateLayout(); Wait(0.05);
        carry("U", false, "N", 0.5, 0); letGo("U2 S P", "in the smallest window too");

        foreach (var f in fakes) f.Dispose();
        foreach (var pair in before) pair.Key.Window = pair.Value;
        foreach (var x in widgets) typeof(Widget).GetField("Proc", All).SetValue(x, null);
        w.Refresh(); w.UpdateLayout();
    }

    // The internet is there and nobody answers: the slowest case. The window, a switch and the end keep their time.
    static void NoAnswer(HubWindow w, Hub hub)
    {
        var ear = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        ear.Start(); // it takes the call and says nothing
        hub.CatalogUrl = "http://localhost:" + ((System.Net.IPEndPoint)ear.LocalEndpoint).Port + "/catalog.json";
        hub.CheckNow();
        for (int i = 0; i < 40 && !hub.Checking; i++) Wait(0.05);
        True(hub.Checking, "it waits for the answer");
        var t = System.Diagnostics.Stopwatch.StartNew();
        double slowest = 0;
        foreach (var place in new[] { "All", "Hub", "Report", "Pill" })
        {
            t.Restart();
            Open(w, place);
            slowest = Math.Max(slowest, t.Elapsed.TotalMilliseconds);
        }
        True(slowest < 500, "a page opens in " + (int)slowest + " ms");
        t.Restart();
        bool auto = !hub.Config.AutoUpdate;
        using (var done = new System.Threading.ManualResetEvent(false))
        {
            hub.Do(delegate { hub.Config.AutoUpdate = auto; hub.Config.Save(); done.Set(); });
            True(done.WaitOne(2000), "a switch is kept");
        }
        double kept = t.Elapsed.TotalMilliseconds;
        True(kept < 1000, "after " + (int)kept + " ms");
        True(hub.Checking, "and it still waits");
        t.Restart();
        w.Close();
        hub.End(false);
        double end = t.Elapsed.TotalMilliseconds;
        True(end < 3000, "the end takes " + (int)end + " ms");
        Console.WriteLine("      while no server answers: a page {0:0} ms, a switch {1:0} ms, the end {2:0} ms", slowest, kept, end);
        ear.Stop();
    }

    // "Report a problem": reached from the Hub settings, all fields, the whole text, and the keyboard
    static void Reporting(HubWindow w, string pictures)
    {
        w.Width = 960; w.Height = 900;
        w.Refresh(); w.UpdateLayout();
        Open(w, "Hub"); OpenTab(w, "Help");
        Fits(w, "the page Help");
        Button way = null;
        foreach (var b in Find<Button>(w)) if ((b.Content as string) == "Report a problem") way = b;
        True(way != null && way.Focusable && way.IsTabStop, "the Hub settings lead to the report");
        if (way == null) return;
        Press(way);
        Wait(0.3);
        w.UpdateLayout();
        var boxes = new List<TextBox>(Find<TextBox>(w));
        var fields = boxes.FindAll(b => !b.IsReadOnly);
        var whole = boxes.Find(b => b.IsReadOnly);
        True(fields.Count == 3 && whole != null, "three questions and the whole text: " + boxes.Count);
        if (whole == null) return;
        foreach (var b in boxes) True(System.Windows.Automation.AutomationProperties.GetName(b).Length > 0 && b.IsTabStop, "each has a name for a screen reader and is reached with Tab");
        fields[0].Text = "The clock pill vanished"; fields[1].Text = "That it stays"; fields[2].Text = "I connected a second screen";
        True(whole.Text.Contains("The clock pill vanished") && whole.Text.Contains("That it stays") && whole.Text.Contains("I connected a second screen") && whole.Text.Contains("Report PH-"), "what is typed is in the text at once");
        True(whole.Text.Contains("Windows " + Environment.OSVersion.Version), "and the facts");
        w.UpdateLayout();
        Fits(w, "the report");
        True(whole.ActualHeight > 200 && whole.GetLastVisibleLineIndex() - whole.GetFirstVisibleLineIndex() > 8, "enough of it is seen to read it: " + whole.ActualHeight);
        if (pictures != null) Save(w, Path.Combine(pictures, "hub-report.png"));
        CheckBox facts = null;
        foreach (var c in Find<CheckBox>(w)) if (c.IsVisible && c.ActualWidth > 0 && !(c.DataContext is ListBoxItem) && System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("Facts")) facts = c;
        True(facts != null, "the switch for the facts has a name");
        if (facts != null)
        {
            facts.IsChecked = false;
            True(!whole.Text.Contains("Windows " + Environment.OSVersion.Version) && whole.Text.Contains("The clock pill vanished"), "switched off, they are not in it");
            if (pictures != null) { ((ScrollViewer)Find1<ScrollViewer>(w, whole)).ScrollToEnd(); w.UpdateLayout(); Save(w, Path.Combine(pictures, "hub-report-end.png")); }
        }
        w.Refresh(); w.UpdateLayout();
        True(new List<TextBox>(Find<TextBox>(w)).Exists(b => b.Text == "The clock pill vanished"), "a look at the taskbar does not take away what was typed");
        for (double width = w.MinWidth; width < 1300; width += 170) { w.Width = width; w.UpdateLayout(); Fits(w, "the report, " + width + " wide"); }
        Open(w, "All");
    }

    // the view that scrolls the page a control is on
    static DependencyObject Find1<T>(DependencyObject top, DependencyObject from) where T : DependencyObject
    {
        for (var p = VisualTreeHelper.GetParent(from); p != null; p = VisualTreeHelper.GetParent(p)) if (p is T) return p;
        return null;
    }

    static void Save(Window w, string file)
    {
        if (w is HubWindow) ((FrameworkElement)Get(w, "content")).BeginAnimation(UIElement.OpacityProperty, null); // not while the page fades in
        Wait(0.3); // a page fades in
        var all = (FrameworkElement)w.Content;
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var g = back.RenderOpen()) { g.DrawRectangle(w.Background, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight)); g.DrawRectangle(new VisualBrush(all) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, all.ActualWidth, all.ActualHeight)); }
        picture.Render(back);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
        using (var s = File.Create(file)) png.Save(s);
    }

    [STAThread] static int Main(string[] a)
    {
        AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true); // also while the PC is locked
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
#if !GUIDE
        Rules();
        Colours();
#endif
        string root = a[0];
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
#if GUIDE
        hub.End(false);
        Guide(root, a.Length > 1 && Environment.GetEnvironmentVariable("PILL_SHOW") == "1" ? a[1] : null);
        Console.WriteLine(bad == 0 ? "Guide: " + done + " checks passed" : "Guide: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
#else
        var w = new HubWindow(hub) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        var list = (ListBox)Get(w, "list");
        True(list.Items.Count == 5, "the five pills are in the list");
#if SIZES
        AnyWidth(w);
        foreach (var id in new[] { "netspeed", "phonesend", "pulse" }) hub.Config.Turn(id, true);
        foreach (double width in Widths)
        {
            w.Width = width; w.Height = width == Widths[0] ? w.MinHeight : 700; // the smallest window is also the lowest
            w.UpdateLayout();
            True(Math.Abs(w.ActualWidth - width) < 2, "the window is really " + width + " wide: " + w.ActualWidth);
            Each(w, list, delegate(string name) { Fits(w, name + " at " + width); });
        }
        // at every height the pages at the left take what is there, and not a pixel more
        w.Width = 1120;
        for (int pill = 0; pill < list.Items.Count; pill++)
        {
            w.Height = 700; list.SelectedIndex = pill; w.Refresh();
            for (int high = 680; high <= 780; high++) { w.Height = high; w.UpdateLayout(); Side(w, "pill " + pill + " in a window " + high + " high"); }
        }
        bool show = a.Length > 1 && Environment.GetEnvironmentVariable("PILL_SHOW") == "1";
        States(w, hub, list, show ? a[1] : null);
        Updating(w, hub, show ? a[1] : null);
        Helping(w);
        if (show) Pictures(w, hub, list, a[1]);
        w.Close();
        hub.End(false);
#else
        Beginning(w, hub, list, a.Length > 1 ? a[1] : null);
        Corners(w);
        Light(w, list);
        Scrolling(w, list);
        OwnColour(w, list, root);
        TitleRow(w, "at first");
        Switches(w, hub);
        TitleRow(w, "on another page");
        Ways(w, list);
        Written(w, hub, list, root);
        Needs(w, hub, list);
        Cost(w, hub, list);
        Stacked(w, hub, list, a.Length > 1 ? a[1] : null);
        Dragged(w, hub, list, a.Length > 1 ? a[1] : null);
        Reporting(w, a.Length > 1 ? a[1] : null);
        AskedOnce(w, hub);
        Appearance(ref w, ref hub, ref list);
        NoAnswer(w, hub);
#endif
        Console.WriteLine(bad == 0 ? "Window: " + done + " checks passed" : "Window: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
#endif
    }
}
