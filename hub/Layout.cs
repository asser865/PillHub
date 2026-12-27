// How the page adapts to the size of the window, and how the wheel moves it.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

// Every page stands on the same few edges, whatever pill it is about: the name of a section, its settings beside it, and
// their controls in one column that ends where the page ends. In a narrow window the name stands above its settings.
class Section : Panel
{
    public const double Most = 920;                 // a page is never wider, or a label would be far from its control
    const double Least = 640, Between = 32, Below = 14; // Least: with less room the name goes on top

    // how wide the column of the names is, or 0 when they stand on top
    public static double Names(double all) { return all < Least ? 0 : Math.Round(Math.Min(228, Math.Max(180, all * 0.25))); }

    readonly TextBlock name;
    readonly StackPanel lines;

    public Section(UIElement words, TextBlock name, StackPanel lines)
    {
        this.name = name;
        this.lines = lines;
        Children.Add(words);
        Children.Add(lines);
    }

    protected override Size MeasureOverride(Size room)
    {
        double names = Names(room.Width);
        Children[0].Measure(new Size(names == 0 ? room.Width : names, double.PositiveInfinity));
        lines.Measure(new Size(names == 0 ? room.Width : room.Width - names - Between, double.PositiveInfinity));
        double words = Children[0].DesiredSize.Height, all = lines.DesiredSize.Height;
        return new Size(room.Width, names == 0 ? words + Below + all : Math.Max(words + 10, all + 2)); // room to move them by, see below
    }

    protected override Size ArrangeOverride(Size size)
    {
        double names = Names(size.Width), words = Children[0].DesiredSize.Height;
        if (names == 0)
        {
            Children[0].Arrange(new Rect(0, 0, size.Width, words));
            lines.Arrange(new Rect(0, words + Below, size.Width, lines.DesiredSize.Height));
            return size;
        }
        double x = names + Between, down = 0;
        lines.Arrange(new Rect(x, 0, size.Width - x, lines.DesiredSize.Height));
        // the name stands on the same line as the first words beside it, though its letters are larger
        var label = lines.Children.Count == 0 ? null : First(lines.Children[0]);
        if (label != null) down = Math.Round(label.TransformToAncestor(lines).Transform(new Point()).Y + label.BaselineOffset - name.BaselineOffset);
        if (down < 0) lines.Arrange(new Rect(x, -down, size.Width - x, lines.DesiredSize.Height));
        Children[0].Arrange(new Rect(0, Math.Max(0, down), names, words));
        return size;
    }

    // the first words that are not those of a button
    static TextBlock First(DependencyObject of)
    {
        if (of is TextBlock) return (TextBlock)of;
        if (of is Control) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
        {
            var found = First(VisualTreeHelper.GetChild(of, i));
            if (found != null) return found;
        }
        return null;
    }
}

// A setting: its words, and its control. What has several parts fills the column of the controls, so that they all begin and
// end together; a switch or a button stands at its end.
class Line : Panel
{
    const double Between = 24, Least = 32; // as high as a button, also with a switch, so that all lines are equally far apart
    readonly bool fills;

    public static double Control(double all) { return Math.Round(Math.Min(300, Math.Max(240, all * 0.5))); }

    public Line(UIElement words, UIElement control, bool fills)
    {
        this.fills = fills;
        Children.Add(words);
        if (control != null) Children.Add(control);
    }

    // A setting that does nothing now stays where it is, but grey: nothing on the page jumps when another one is changed.
    public void Use(bool now)
    {
        Children[0].Opacity = now ? 1 : 0.5;
        if (Children.Count < 2) return;
        Children[1].IsEnabled = now;
        Children[1].Opacity = now || Children[1] is CheckBox ? 1 : 0.5; // a switch does that itself
    }

    protected override Size MeasureOverride(Size room)
    {
        double height = Least, left = room.Width;
        if (Children.Count > 1)
        {
            Children[1].Measure(new Size(fills ? Control(room.Width) : room.Width, double.PositiveInfinity));
            height = Math.Max(Least, Children[1].DesiredSize.Height);
            left -= (fills ? Control(room.Width) : Children[1].DesiredSize.Width) + Between;
        }
        Children[0].Measure(new Size(Math.Max(0, left), double.PositiveInfinity));
        return new Size(room.Width, Math.Max(height, Children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        double wide = 0;
        if (Children.Count > 1)
        {
            wide = fills ? Control(size.Width) : Children[1].DesiredSize.Width;
            Children[1].Arrange(new Rect(size.Width - wide, (size.Height - Children[1].DesiredSize.Height) / 2, wide, Children[1].DesiredSize.Height));
            wide += Between;
        }
        Children[0].Arrange(new Rect(0, (size.Height - Children[0].DesiredSize.Height) / 2, Math.Max(0, size.Width - wide), Children[0].DesiredSize.Height));
        return size;
    }
}

// Several of a kind beside each other, from the left edge to the right one: words share the room between them, dots keep
// their size and stand equally far apart.
class Share : Panel
{
    readonly bool dots;
    public Share(bool dots) { this.dots = dots; }

    protected override Size MeasureOverride(Size room)
    {
        double wide = 0, high = 0;
        foreach (UIElement child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            wide += child.DesiredSize.Width;
            high = Math.Max(high, child.DesiredSize.Height);
        }
        return new Size(double.IsInfinity(room.Width) ? wide : room.Width, high);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double wide = 0, most = 0, x = 0;
        int n = Children.Count;
        foreach (UIElement child in Children) { wide += child.DesiredSize.Width; most = Math.Max(most, child.DesiredSize.Width); }
        bool equal = !dots && most * n <= size.Width; // else a long word gets more than a short one
        double rest = (size.Width - wide) / (dots ? Math.Max(1, n - 1) : n);
        foreach (UIElement child in Children)
        {
            double w = dots ? child.DesiredSize.Width : equal ? size.Width / n : child.DesiredSize.Width + rest;
            double from = Math.Round(x), to = Math.Round(x + w); // one ends where the next begins
            child.Arrange(new Rect(from, 0, Math.Max(0, to - from), size.Height));
            x += w + (dots ? rest : 0);
        }
        return size;
    }
}

// WPF moves three lines for every message of the wheel, however small the turn. A touchpad sends dozens of them for one
// stroke, so the page flew away. Here the way is as long as the turn, and as Windows is set to.
static class Wheel
{
    public const double PerLine = 20;
    const int Notch = 120, Glide = 120; // the glide in milliseconds

    // "lines": what Windows is set to; less than 0 means a whole page
    public static double Way(int turned, int lines, double page)
    {
        double notch = lines < 0 ? page * 0.9 : Math.Min(lines * PerLine, page * 0.9);
        return -turned / (double)Notch * notch;
    }

    static readonly DependencyProperty Offset = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(Wheel), new PropertyMetadata(0.0, delegate(DependencyObject o, DependencyPropertyChangedEventArgs e) { ((ScrollViewer)o).ScrollToVerticalOffset((double)e.NewValue); }));
    static readonly DependencyProperty Aim = DependencyProperty.RegisterAttached("Aim", typeof(double), typeof(Wheel), new PropertyMetadata(double.NaN)); // where a glide ends
    static readonly DependencyProperty Current = DependencyProperty.RegisterAttached("Current", typeof(object), typeof(Wheel)); // the glide
    static readonly DependencyProperty Rest = DependencyProperty.RegisterAttached("Rest", typeof(double), typeof(Wheel), new PropertyMetadata(0.0)); // of a line, in lists that move by whole lines

    // for every scrolling thing of this program, also the lists that open
    public static void Take() { EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(Turned)); }

    static void Turned(object sender, MouseWheelEventArgs e)
    {
        var view = (ScrollViewer)sender;
        var on = e.OriginalSource as Visual;
        if (e.Handled || on == null || !view.IsAncestorOf(on) || view.TemplatedParent is TextBox) return; // an open list lies above the page, and is not a part of it
        e.Handled = true; // also when it cannot go further: a turn never changes the setting under the pointer
        if (view.ScrollableHeight <= 0 || SystemParameters.WheelScrollLines == 0) return;
        if (view.CanContentScroll)
        {
            double lines = Way(e.Delta, SystemParameters.WheelScrollLines, view.ViewportHeight * PerLine) / PerLine + (double)view.GetValue(Rest), whole = Math.Truncate(lines);
            view.SetValue(Rest, lines - whole);
            view.ScrollToVerticalOffset(view.VerticalOffset + whole);
            return;
        }
        double aim = (double)view.GetValue(Aim), now = view.VerticalOffset;
        double to = Math.Max(0, Math.Min(view.ScrollableHeight, (double.IsNaN(aim) ? now : aim) + Way(e.Delta, SystemParameters.WheelScrollLines, view.ViewportHeight)));
        if (to == aim) return; // it is on its way there
        if (e.Delta % Notch != 0 || !Look.Moves) // a touchpad glides by itself
        {
            Stop(view);
            // several can come before the page is drawn again, and each has to go on from where the last one ends
            view.SetValue(Aim, to);
            view.ScrollToVerticalOffset(to);
            view.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { if (view.GetValue(Current) == null && (double)view.GetValue(Aim) == to) view.SetValue(Aim, double.NaN); }));
            return;
        }
        var glide = new DoubleAnimation(now, to, TimeSpan.FromMilliseconds(Glide)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        glide.Completed += delegate { if (view.GetValue(Current) == glide) Stop(view); }; // not when another one has taken over
        view.SetValue(Aim, to);
        view.SetValue(Current, glide);
        view.BeginAnimation(Offset, glide);
    }

    // the page is moved by something else now
    public static void Stop(ScrollViewer view)
    {
        view.SetValue(Aim, double.NaN);
        if (view.GetValue(Current) == null) return;
        double now = (double)view.GetValue(Offset); // where the glide is; the page itself follows when it is drawn
        view.SetValue(Current, null);
        view.BeginAnimation(Offset, null);
        view.SetValue(Offset, now);
    }
}
