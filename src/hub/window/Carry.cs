// The bar at the top of the window: pills are dragged along it, onto each other and out of a stack, with the mouse or with
// Ctrl and the arrow keys. The window only asks; the pill itself finds its place on the real taskbar (Put in
// src/shared/taskbar/BarCarry.cs), and the bar here shows what came of it.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

partial class HubWindow
{
    // what is in the hand
    class Hand
    {
        public Row Row, Target;
        public bool Whole, On;  // the whole stack; and it has left its place
        public int How;         // where it would go: beside the target or onto it; 0: nowhere
        public Point From, Grip;
        public string Why;      // it cannot be moved
    }

    const double Shake = 6, Stray = 34; // a hand that shakes while it clicks; and how far beside the bar still counts

    readonly Canvas air = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
    readonly Border flying = new Border { BorderThickness = new Thickness(1.5), Opacity = 0.9, Visibility = Visibility.Collapsed };
    readonly Border onto = new Border { BorderThickness = new Thickness(2), BorderBrush = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Visibility = Visibility.Collapsed };
    readonly Border here = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Brushes.White, Visibility = Visibility.Collapsed };
    readonly Border word = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(12, 5, 12, 7), Visibility = Visibility.Collapsed };
    readonly DispatcherTimer wordEnds = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
    TextBlock said;
    Hand hand;

    void MakeCarry()
    {
        air.Resources = onBar;
        Grid.SetRowSpan(air, 4);
        flying.SetResourceReference(Border.BackgroundProperty, "Panel");
        flying.SetResourceReference(Border.BorderBrushProperty, "Accent");
        flying.Child = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapScalingMode(flying.Child, BitmapScalingMode.HighQuality);
        said = Text("", 13, "Ink", false);
        said.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        word.Child = said;
        word.SetResourceReference(Border.BackgroundProperty, "Panel");
        word.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
        foreach (var part in new[] { flying, onto, here, word }) air.Children.Add(part);
        all.Children.Add(air);
        wordEnds.Tick += delegate { wordEnds.Stop(); word.Visibility = Visibility.Collapsed; Hints(true); };

        list.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(delegate(object s, MouseButtonEventArgs e)
        {
            var row = RowAt(e.OriginalSource as DependencyObject);
            if (row == null) return;
            Take(row, IsGrip(e.OriginalSource as DependencyObject), e.GetPosition(all));
            Mouse.Capture(bar); // not the list: it would choose every pill that the pointer comes over
        }), true);
        bar.MouseMove += delegate(object s, MouseEventArgs e) { if (hand != null && e.LeftButton == MouseButtonState.Pressed) Carry(e.GetPosition(all)); };
        bar.MouseLeftButtonUp += delegate { if (hand != null) LetGo(); };
        bar.LostMouseCapture += delegate { if (hand != null) Cancel(); }; // another window came
        list.PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            var row = RowAt(Keyboard.FocusedElement as DependencyObject);
            if (row != null && hand == null) e.Handled = Pressed(row, e.Key, Keyboard.Modifiers);
        };
        list.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
        {
            var row = RowAt(e.OriginalSource as DependencyObject);
            if (row == null || row.Mates == null || hand != null) return;
            Next(row, e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };
    }

    static Row RowAt(DependencyObject at)
    {
        while (at != null && !(at is ListBoxItem)) at = at is Visual ? VisualTreeHelper.GetParent(at) : null;
        return at == null ? null : ((ListBoxItem)at).Tag as Row;
    }

    static bool IsGrip(DependencyObject at)
    {
        for (; at is Visual && !(at is ListBoxItem); at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement && ((FrameworkElement)at).Name == "Grip") return true;
        return false;
    }

    // ---- stacks: one of them is seen, with a dot for each ----

    // which pills share a place, and which of them the bar shows: the open one, else the one that is seen on the taskbar
    void ShowStacks()
    {
        foreach (var row in rows)
        {
            var mates = row.Window == null || !row.Window.Shares || !row.Lies ? null : rows.FindAll(delegate(Row r) { return r.Lies && r.Window != null && r.Window.With(row.Window); });
            row.Mates = mates == null || mates.Count < 2 ? null : mates;
        }
        foreach (var row in rows)
        {
            var seen = row;
            if (row.Mates != null) seen = row.Mates.Find(delegate(Row r) { return r.Item.IsSelected; }) ?? row.Mates.Find(delegate(Row r) { return r.Window.Front; }) ?? row.Mates[0];
            row.Item.Visibility = row.Lies && seen == row ? Visibility.Visible : Visibility.Collapsed;
            Dot(row, row.Mates == null ? 0 : row.Mates.Count, row.Mates == null ? 0 : row.Mates.IndexOf(row));
        }
    }

    string StackWords(Row row)
    {
        if (row.Mates == null) return "";
        return ", in a stack with " + string.Join(", ", row.Mates.FindAll(delegate(Row r) { return r != row; }).ConvertAll(NameOf));
    }

    void Dot(Row row, int count, int on)
    {
        if (count < 2) count = 0;
        string state = count + "/" + on;
        if ((string)row.Dots.Tag == state) return;
        row.Dots.Tag = state;
        row.Dots.Children.Clear();
        row.Dots.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < count; i++)
        {
            var dot = new Ellipse { Width = 5, Height = 5, Margin = new Thickness(0, 1.5, 0, 1.5), Opacity = i == on ? 1 : 0.4 };
            dot.SetResourceReference(Shape.FillProperty, "Ink");
            row.Dots.Children.Add(dot);
        }
        AutomationProperties.SetItemStatus(row.Item, count == 0 ? "" : "Stack"); // the style shows the handle of the whole stack then
    }

    // turns to the next pill of the stack, here only: the taskbar keeps the one it shows
    void Next(Row row, int step)
    {
        int i = row.Mates.IndexOf(row), n = row.Mates.Count;
        bool keys = list.IsKeyboardFocusWithin;
        var next = row.Mates[((i + step) % n + n) % n];
        string kept = tab;
        list.SelectedItem = next.Item;
        if (kept == Bar) { tab = Bar; Refresh(); }
        if (keys) FocusItem(next);
    }

    static void FocusItem(Row row)
    {
        row.Item.UpdateLayout();
        row.Item.Focus();
    }

    // ---- the mouse ----

    List<Row> Seen() { return rows.FindAll(delegate(Row r) { return r.Item.Visibility == Visibility.Visible; }); }

    Rect BoxOf(FrameworkElement e) { return e.TransformToVisual(all).TransformBounds(new Rect(e.RenderSize)); }

    void Take(Row row, bool grip, Point at)
    {
        var box = BoxOf(row.Item);
        hand = new Hand { Row = row, Whole = grip || row.Mates == null, From = at, Grip = new Point(at.X - box.X, at.Y - box.Y), Why = WhyNot(row) };
    }

    // why this one cannot be moved from here; null: it can
    static string WhyNot(Row row)
    {
        if (row.Window == null || row.Window.NoRoom) return row.Window == null ? "It is not running now" : "It has no room on the taskbar now";
        if (!row.Window.Moves) return "Update this pill to move it here";
        return row.Window.Locked || row.Mates != null && row.Mates.Exists(delegate(Row r) { return r.Window.Locked; }) ? "It is locked. Unlock it on its page Taskbar" : null;
    }

    void Carry(Point at)
    {
        if (!hand.On)
        {
            if ((at - hand.From).Length < Shake) return;
            Lift();
        }
        Canvas.SetLeft(flying, at.X - hand.Grip.X);
        Canvas.SetTop(flying, at.Y - hand.Grip.Y);
        hand.Target = null;
        hand.How = 0;
        onto.Visibility = here.Visibility = Visibility.Collapsed;
        var strip = BoxOf(bar);
        if (hand.Why == null && at.Y > strip.Top - Stray && at.Y < strip.Bottom + Stray) Aim(at.X);
        Words(hand.Why ?? (hand.How == 0 ? "Let go to cancel" : hand.How == OnBar.Onto ? "Stack with " + NameOf(hand.Target) : "Place it here"), new Point(at.X - hand.Grip.X, at.Y - hand.Grip.Y + flying.Height + 8));
    }

    void Lift()
    {
        hand.On = true;
        var box = BoxOf(hand.Row.Item);
        double part = box.Height / Math.Max(1, hand.Row.Item.ActualHeight); // many pills are drawn smaller
        var picture = (Image)flying.Child;
        picture.Source = hand.Row.Picture.Source;
        picture.Height = hand.Row.Picture.ActualHeight * part;
        flying.Height = box.Height;
        flying.Padding = new Thickness(13 * part, 0, 13 * part, 0);
        flying.CornerRadius = new CornerRadius(box.Height / 2);
        flying.Visibility = Visibility.Visible;
        hand.Grip.X = Math.Max(0, hand.Grip.X - GripWide * part);
        bar.Cursor = Cursors.SizeAll;
        if (hand.Whole) { hand.Row.Item.Opacity = 0.25; return; }
        // the others stay behind, one of them seen
        var left = hand.Row.Mates.FindAll(delegate(Row r) { return r != hand.Row; });
        hand.Row.Item.Visibility = Visibility.Collapsed;
        left[0].Item.Visibility = Visibility.Visible;
        Dot(left[0], left.Count, 0);
        list.UpdateLayout();
    }

    const double GripWide = 14; // as in Theme.xaml

    void Aim(double x)
    {
        var there = Seen();
        int mine = there.IndexOf(hand.Row);
        for (int i = 0; i < there.Count; i++)
        {
            if (hand.Whole && i == mine) continue;
            var box = BoxOf(there[i].Item);
            bool mates = there[i].Mates != null && there[i].Mates.Contains(hand.Row);
            if (x > box.Left + box.Width * 0.24 && x < box.Left + box.Width * 0.76)
            {
                if (mates) return; // back where it came from
                Aimed(there[i], OnBar.Onto, box);
                return;
            }
            if (x >= box.Left + box.Width / 2) continue;
            if (!hand.Whole || i != mine + 1) Aimed(there[i], OnBar.Before, box); // else it lies there already
            return;
        }
        int last = there.Count - 1;
        if (hand.Whole && mine == last || last < 0) return;
        Aimed(there[last], OnBar.After, BoxOf(there[last].Item));
    }

    void Aimed(Row target, int how, Rect box)
    {
        hand.Target = target;
        hand.How = how;
        var shown = how == OnBar.Onto ? onto : here;
        shown.Visibility = Visibility.Visible;
        double over = how == OnBar.Onto ? 3 : 6; // it looks out from under the pill in the hand
        shown.Height = box.Height + over * 2;
        Canvas.SetTop(shown, box.Top - over);
        if (how == OnBar.Onto)
        {
            onto.Width = box.Width - GripWide * box.Height / Math.Max(1, target.Item.ActualHeight) + over * 2;
            onto.CornerRadius = new CornerRadius(box.Height / 2 + over);
            Canvas.SetLeft(onto, box.Right + over - onto.Width);
        }
        else Canvas.SetLeft(here, how == OnBar.Before ? box.Left - 1 : box.Right + 3);
    }

    void LetGo()
    {
        var was = hand;
        Cancel();
        if (was.On && was.How != 0) Move(was.Row, was.Target, was.How | (was.Whole ? OnBar.Whole : 0), null);
    }

    // it goes back, and nothing has changed
    void Cancel()
    {
        var was = hand;
        hand = null;
        if (Mouse.Captured == bar) Mouse.Capture(null);
        if (was == null || !was.On) return;
        bar.Cursor = null;
        was.Row.Item.Opacity = 1;
        flying.Visibility = onto.Visibility = here.Visibility = word.Visibility = Visibility.Collapsed;
        Hints(true);
        ShowStacks();
        Refresh();
    }

    // ---- the keyboard ----

    bool Pressed(Row row, Key key, ModifierKeys with)
    {
        if (with == ModifierKeys.None && row.Mates != null && (key == Key.Up || key == Key.Down)) { Next(row, key == Key.Down ? 1 : -1); return true; }
        if (with != ModifierKeys.Control || key != Key.Left && key != Key.Right && key != Key.Up && key != Key.Down) return false;
        string why = WhyNot(row);
        var there = Seen();
        int i = there.IndexOf(row);
        if (why != null) Tell(row, why);
        else if (key == Key.Up)
        {
            if (row.Mates == null) Tell(row, "It is in no stack");
            else if (!row.Window.Fits) Tell(row, "There is no room beside the stack");
            else { row.Window.TakeOut(); Check(row, row.Mates.Find(delegate(Row r) { return r != row; }), 0, "Out of the stack", 0); }
        }
        else if (key == Key.Down)
        {
            var to = i + 1 < there.Count ? there[i + 1] : i > 0 ? there[i - 1] : null;
            if (to == null) Tell(row, "There is no other pill"); else Move(row, to, OnBar.Onto, "In a stack with " + NameOf(to));
        }
        else
        {
            int to = key == Key.Left ? i - 1 : i + 1;
            if (to < 0 || to >= there.Count) Tell(row, key == Key.Left ? "It is the first one" : "It is the last one");
            else Move(row, there[to], (key == Key.Left ? OnBar.Before : OnBar.After) | OnBar.Whole, (key == Key.Left ? "Before " : "After ") + NameOf(there[to]));
        }
        return true;
    }

    // ---- asking, and looking what came of it ----

    void Move(Row row, Row to, int how, string done)
    {
        if (row.Window == null || to.Window == null) return;
        row.Window.Put(to.Window, how);
        Check(row, to, how & 3, done, 0);
    }

    void Check(Row row, Row to, int how, string done, int tries)
    {
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(tries == 0 ? 60 : 120) };
        soon.Tick += delegate
        {
            soon.Stop();
            if (!IsLoaded || hand != null) return;
            Refresh();
            OnBar a = row.Window, b = to.Window;
            bool good = a != null && b != null && (how == OnBar.Onto ? a.With(b) : !a.With(b) && (how == 0 || (how == OnBar.Before ? a.Left < b.Left : a.Left > b.Left)));
            if (good) { if (done != null) Tell(row, done); }
            else if (tries < 7) Check(row, to, how, done, tries + 1);
            else Tell(row, "There is no room there");
        };
        soon.Start();
    }

    string NameOf(Row row)
    {
        var w = hub.Find(row.Id);
        var p = w == null ? null : PartOf(w, row.PartId);
        return p == null ? row.Id : p.Name;
    }

    // a few words under a pill for a moment, also for a screen reader
    void Tell(Row row, string text)
    {
        var shown = row.Item.Visibility == Visibility.Visible || row.Mates == null ? row : row.Mates.Find(delegate(Row r) { return r.Item.Visibility == Visibility.Visible; }) ?? row;
        shown.Item.UpdateLayout();
        var box = BoxOf(shown.Item);
        Words(text, new Point(box.Left + GripWide, box.Bottom + 8));
        wordEnds.Stop();
        wordEnds.Start();
        var peer = UIElementAutomationPeer.CreatePeerForElement(said);
        if (peer != null) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // the name of the pill under the pointer would lie on the words
    void Hints(bool on) { foreach (var row in rows) ToolTipService.SetIsEnabled(row.Item, on); }

    void Words(string text, Point at)
    {
        wordEnds.Stop();
        Hints(false);
        said.Text = text;
        word.Visibility = Visibility.Visible;
        word.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(word, Math.Max(8, Math.Min(at.X, all.ActualWidth - word.DesiredSize.Width - 8)));
        Canvas.SetTop(word, Math.Max(8, Math.Min(at.Y, all.ActualHeight - word.DesiredSize.Height - 8)));
    }
}
