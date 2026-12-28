// How the guide looks: the band with its small moving pictures, the list of pills in its steps, and its first and last sheet.
// Guide.cs decides what is said.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

partial class HubWindow
{
    readonly Border band = new Border { Visibility = Visibility.Collapsed, MaxWidth = Most };
    readonly Grid lit = new Grid { Visibility = Visibility.Collapsed, IsHitTestVisible = false, MaxWidth = Most + 14 }; // around the bar, while something is to be dragged there
    readonly List<KeyValuePair<IAnimatable, DependencyProperty>> films = new List<KeyValuePair<IAnimatable, DependencyProperty>>();
    string bandState = "", bandWords = "";
    Color? bandLamp; // its own light, for a warning or the pill that asks

    void MakeBand()
    {
        foreach (var ring in new[] { new { Wide = 5.0, Round = 25.0, In = 0.0, Seen = 0.3 }, new { Wide = 2.0, Round = 20.0, In = 5.0, Seen = 1.0 } })
        {
            var line = new Border { BorderThickness = new Thickness(ring.Wide), CornerRadius = new CornerRadius(ring.Round), Margin = new Thickness(ring.In), Opacity = ring.Seen };
            line.SetResourceReference(Border.BorderBrushProperty, "Accent");
            lit.Children.Add(line);
        }
        Grid.SetRow(lit, 1);
        all.Children.Add(lit);
        Grid.SetRow(band, 2);
        band.MinHeight = 118;
        band.SetResourceReference(Border.BackgroundProperty, "Band");
        band.SetResourceReference(Border.BorderBrushProperty, "GlassEdge");
        glass.Behind(band);
    }

    void ArrangeBand(double side)
    {
        band.Margin = new Thickness(side, 14, side, 0);
        lit.Margin = new Thickness(side - 7, -5, side - 7, -7);
        if (step > 0 && bandState != "") ShowBand(Shown(), bandKind);
    }

    bool IsNarrow { get { return ActualWidth > 0 && ActualWidth < 960 && WindowState != WindowState.Maximized; } }
    string bandKind = "";

    // what stands in the band now
    class Moment
    {
        public string Title, Words, Label;
        public Action Run;
        public bool Main, Warn; // the large button; something is in the way
        public Question Asks;
    }

    void ShowBand(List<Row> shown, string kind)
    {
        bandKind = kind;
        bool open = step > 0;
        lit.Visibility = open && !stepDone && (step == Stack || step == Apart) ? Visibility.Visible : Visibility.Collapsed;
        main.Opacity = lit.Visibility == Visibility.Visible ? 0.45 : 1; // the page steps back
        foreach (var one in new[] { allButton, hubButton, addButton }) { one.IsEnabled = !open; one.Opacity = open ? 0.5 : 1; }
        if (!open)
        {
            band.Visibility = Visibility.Collapsed;
            band.Child = null;
            bandState = bandWords = "";
            Still();
            return;
        }
        var m = Now(shown, kind);
        bool narrow = IsNarrow;
        string state = step + "|" + stepDone + "|" + kind + "|" + narrow + "|" + m.Title + "|" + m.Words + "|" + m.Label + "|" + (m.Asks == null ? "" : m.Asks.Row.Id + m.Asks.Row.PartId);
        if (state == bandState) return;
        bandState = state;
        bool keys = band.IsKeyboardFocusWithin, asksNow = m.Asks != null && !bandWords.StartsWith(m.Title + "|");
        bandLamp = m.Warn ? Color.FromRgb(0xFF, 0xC0, 0x69) : m.Asks != null ? Look.LampOf(m.Asks.Row.Id + (m.Asks.Row.PartId.Length == 0 ? "" : "/" + m.Asks.Row.PartId), m.Asks.Part.Light) : (Color?)null;
        TintBand();
        Still();

        var grid = new Grid { Margin = new Thickness(13, 13, narrow ? 16 : 23, 13) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 132 : 196) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FrameworkElement film = m.Warn ? WarnSign() : m.Asks != null ? new Image { Source = m.Asks.Row.Picture.Source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Height = 40, Margin = new Thickness(10, 0, 10, 0) } : stepDone ? Tick() : Film(step);
        var box = new Border { Child = film, Height = 90, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(Border.BackgroundProperty, "Slot");
        grid.Children.Add(box);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(narrow ? 16 : 24, 0, narrow ? 14 : 24, 0) };
        var title = Heading(m.Title, narrow ? 19 : 22, AutomationHeadingLevel.Level1);
        var about = Text(m.Words, narrow ? 13 : 14, "Muted", false);
        about.LineHeight = narrow ? 18 : 20;
        about.MaxWidth = 640;
        about.HorizontalAlignment = HorizontalAlignment.Left;
        about.Margin = new Thickness(0, 4, 0, 11);
        foreach (var t in new[] { title, about }) AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        words.Children.Add(title);
        words.Children.Add(about);
        words.Children.Add(Marks());
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);

        var skip = Button("Skip the guide", "Plain", SkipGuide);
        skip.Background = skip.BorderBrush = Brushes.Transparent;
        Button go = m.Label == null ? null : Button(m.Label, m.Main ? "Main" : "Plain", m.Run);
        FrameworkElement editor = null;
        var ends = new StackPanel { Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (go != null && !(narrow && m.Asks == null)) go.Margin = new Thickness(narrow ? 0 : 8, narrow ? 8 : 0, 0, 0);
        if (m.Asks != null)
        {
            var q = m.Asks;
            editor = Editor(q.Setting, q.Answer, false, delegate(string v) { q.Answer = v; });
            editor.Width = narrow ? 196 : 230;
            AutomationProperties.SetName(editor, q.Setting.Label);
            var line = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
            go.Margin = new Thickness();
            line.Children.Add(To(skip, Dock.Left));
            line.Children.Add(To(go, Dock.Right));
            ends.Orientation = Orientation.Vertical;
            ends.Children.Add(editor);
            ends.Children.Add(line);
        }
        else if (narrow)
        {
            if (go != null) ends.Children.Add(go);
            if (!stepDone) ends.Children.Add(skip);
        }
        else
        {
            if (!stepDone) ends.Children.Add(skip);
            if (go != null) ends.Children.Add(go);
        }
        Grid.SetColumn(ends, 2);
        grid.Children.Add(ends);
        var region = new UserControl { Content = grid, IsTabStop = false, Focusable = false };
        AutomationProperties.SetName(region, "Guide");
        band.Child = region;
        band.Visibility = Visibility.Visible;

        if (asksNow) Later(delegate { if (editor.IsVisible && cover.Visibility != Visibility.Visible) editor.Focus(); }); // the answer is what the step waits for
        else if (keys) Later(delegate { var to = go ?? skip; if (to.IsVisible) to.Focus(); });
        string said = m.Title + "|" + m.Words;
        if (said == bandWords) return;
        bandWords = said;
        foreach (var t in new[] { title, about })
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(t);
            if (peer != null) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    Moment Now(List<Row> shown, string kind)
    {
        var says = Says[step - 1];
        if (stepDone) return new Moment { Title = says[2], Words = says[3], Label = After(step) > Own ? "Finish" : "Next", Main = true, Run = NextStep };
        if (questions.Count > 0)
        {
            var q = questions[0];
            return new Moment { Title = q.Part.SetupTitle, Words = q.Part.SetupText, Label = "Save", Main = true, Run = delegate { Answered(q); }, Asks = q };
        }
        var row = Troubled;
        if (kind == "failed" && row != null) return new Moment { Warn = true, Title = NameOf(row) + " did not start", Words = ProgramOf(row).Problem, Label = "Switch it off", Main = true, Run = delegate { Turn(row, false); } };
        if (kind == "own" && row != null)
        {
            var part = PartOf(row); // one that is set up in a window of its own says here what it needs
            bool says2 = part.SetupTitle != null && part.SetupKeys.Count == 0;
            return new Moment { Warn = true, Title = says2 ? part.SetupTitle : part.Name + " is not on the bar yet", Words = (says2 ? part.SetupText : "It may ask you something in a window of its own first.") + " For this guide, switch on another pill." };
        }
        if (kind == "room" && row != null)
        {
            var with = Partner(row, shown);
            var m = new Moment { Warn = true, Title = "Your taskbar has no free place", Words = NameOf(row) + " is on, but there is no room to show it. " + (with == null ? "Close an app, or switch it off, and go on with another one." : "Let it share a place with " + NameOf(with) + ".") };
            if (with != null) { m.Label = "Let them share"; m.Main = true; m.Run = delegate { LetShare(row, with); }; }
            return m;
        }
        if (kind == "locked") return new Moment { Warn = true, Title = "Your pills are locked", Words = "A locked pill stays where it is. Unlock them, and you can move them for this step.", Label = "Unlock them", Main = true, Run = delegate { foreach (var r in Shown()) if (r.Window != null && r.Window.Locked) r.Window.Lock(false); LookSoon(); } };
        if (kind == "stuck") return new Moment { Warn = true, Title = "There is no room beside the stack", Words = "To take a pill out, close an app first. You can also go on, and do it later in the same way.", Label = "Go on", Main = true, Run = NextStep };
        bool can = step <= Second ? ToSwitchOn() != null || rows.Exists(Waits) : step == Stack ? ToStack(shown) != null || rows.Exists(Waits) : step != Apart || ToTakeOut(shown) != null || rows.Exists(Waits);
        return new Moment { Title = says[0], Words = says[1], Label = can ? "Do it for me" : null, Run = DoStep };
    }

    // the light of the band is that of the page, unless it has something else to say
    void TintBand()
    {
        if (bandLamp == null || step == 0) { if (band.Resources.Count > 0) band.Resources = new ResourceDictionary(); return; }
        var own = new ResourceDictionary();
        Look.Put(own, Look.IsDark, bandLamp.Value);
        band.Resources = own;
    }

    FrameworkElement Marks()
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 1; i <= Own; i++)
        {
            bool passed = i < step || i == step && stepDone;
            var mark = new Border { Width = IsNarrow ? 24 : 30, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 5, 0), Opacity = passed ? 1 : i == step ? 0.7 : 0.24 };
            mark.SetResourceReference(Border.BackgroundProperty, passed ? "AccentInk" : "Ink");
            line.Children.Add(mark);
        }
        var all = new UserControl { Content = line, IsTabStop = false, Focusable = false };
        AutomationProperties.SetName(all, "Step " + step + " of " + Own);
        return all;
    }

    // ---- what the hand does, over and over ----

    void Still()
    {
        foreach (var one in films) one.Key.BeginAnimation(one.Value, null); // one without an end would go on unseen
        films.Clear();
    }

    // from place to place: a part of the time, and where it is then
    void Loop(IAnimatable what, DependencyProperty property, double seconds, params double[] at)
    {
        var way = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds), RepeatBehavior = RepeatBehavior.Forever };
        for (int i = 0; i < at.Length; i += 2) way.KeyFrames.Add(new SplineDoubleKeyFrame(at[i + 1], KeyTime.FromPercent(at[i]), new KeySpline(0.4, 0, 0.2, 1)));
        Go(what, property, way);
    }

    void Go(IAnimatable what, DependencyProperty property, AnimationTimeline way)
    {
        Timeline.SetDesiredFrameRate(way, 30);
        films.Add(new KeyValuePair<IAnimatable, DependencyProperty>(what, property));
        what.BeginAnimation(property, way);
    }

    static Color Rgb(int rgb) { return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }

    static readonly Brush Pale = new SolidColorBrush(Look.Pearl), Fainter = new SolidColorBrush(Color.FromArgb(0x80, 0xF8, 0xF6, 0xF2));

    static Border Drawn(double left, Color c)
    {
        var lines = new StackPanel { Margin = new Thickness(11, 9, 11, 0) };
        lines.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Pale });
        lines.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Fainter, Margin = new Thickness(1, 4, 1, 0) });
        var pill = new Border { Width = 66, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(c), Background = new SolidColorBrush(Look.Mix(Look.Night, c, 0.22)), Child = lines };
        Canvas.SetLeft(pill, left);
        Canvas.SetTop(pill, 29);
        return pill;
    }

    FrameworkElement Film(int of)
    {
        var show = new Canvas { Width = 194, Height = 90, IsHitTestVisible = false };
        bool moves = Look.Moves;
        var hand = new Path { Data = Geometry.Parse("M5,2.5 V18.5 L9.2,14.7 L11.9,21 L14.9,19.7 L12.2,13.5 H18 Z"), Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x15, 0x1D)), StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round };
        var handAt = new TranslateTransform();
        hand.RenderTransform = handAt;
        const double long1 = 3.4;
        if (of <= Second)
        {
            var knob = new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(moves ? Look.Pearl : Color.FromRgb(0x10, 0x15, 0x1D)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 0) };
            var slide = new TranslateTransform(moves ? 0 : 20, 0);
            knob.RenderTransform = slide;
            var filled = new Border { CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Rgb(0x8CCBFF)), Opacity = moves ? 0 : 1 };
            var track = new Grid { Width = 46, Height = 26 };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0xF8, 0xF6, 0xF2)) });
            track.Children.Add(filled);
            track.Children.Add(knob);
            Canvas.SetLeft(track, 24);
            Canvas.SetTop(track, 32);
            var pill = Drawn(100, Rgb(of == Second ? 0xFFCE85 : 0x8CCBFF));
            var rise = new TranslateTransform();
            pill.RenderTransform = rise;
            show.Children.Add(track);
            show.Children.Add(pill);
            Canvas.SetLeft(hand, 50);
            Canvas.SetTop(hand, 44);
            if (moves)
            {
                Loop(slide, TranslateTransform.XProperty, long1, 0, 0, 0.34, 0, 0.42, 20, 0.94, 20, 1, 0);
                Loop(filled, OpacityProperty, long1, 0, 0, 0.34, 0, 0.42, 1, 0.94, 1, 1, 0);
                Loop(pill, OpacityProperty, long1, 0, 0, 0.4, 0, 0.52, 1, 0.94, 1, 1, 0);
                Loop(rise, TranslateTransform.YProperty, long1, 0, 16, 0.4, 16, 0.52, 0, 1, 0);
                Loop(handAt, TranslateTransform.XProperty, long1, 0, 26, 0.26, 0, 0.42, 0, 0.7, 26, 1, 26);
                Loop(handAt, TranslateTransform.YProperty, long1, 0, 20, 0.26, 0, 0.42, 0, 0.7, 20, 1, 20);
            }
        }
        else if (of < Own)
        {
            var other = Drawn(106, Rgb(0xFFCE85));
            var way = new TranslateTransform(moves ? 0 : of == Stack ? -60 : 0, 0);
            other.RenderTransform = way;
            show.Children.Add(Drawn(24, Rgb(0x8CCBFF)));
            show.Children.Add(other);
            Canvas.SetLeft(hand, 130);
            Canvas.SetTop(hand, 48);
            hand.RenderTransform = way; // it holds the pill
            double from = of == Stack ? 0 : -76, to = of == Stack ? -76 : 0;
            if (moves) Loop(way, TranslateTransform.XProperty, long1, 0, from, 0.18, from, 0.55, to, 0.88, to, 1, from);
        }
        else
        {
            var pill = Drawn(62, Rgb(moves ? 0x8CCBFF : 0x7CE3BE));
            show.Children.Add(pill);
            hand = null;
            if (moves)
                foreach (bool edge in new[] { true, false })
                {
                    var way = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(4.4), RepeatBehavior = RepeatBehavior.Forever };
                    int[] colours = { 0x8CCBFF, 0x7CE3BE, 0xDDB0FF, 0x8CCBFF };
                    double[] stay = { 0, 0.24, 0.33, 0.57, 0.66, 0.9, 1, 1 };
                    for (int i = 0; i < stay.Length - 1; i++)
                    {
                        var c = Rgb(colours[i / 2]);
                        way.KeyFrames.Add(new LinearColorKeyFrame(edge ? c : Look.Mix(Look.Night, c, 0.22), KeyTime.FromPercent(stay[i])));
                    }
                    Go((SolidColorBrush)(edge ? pill.BorderBrush : pill.Background), SolidColorBrush.ColorProperty, way);
                }
        }
        if (hand != null) show.Children.Add(hand);
        return new Viewbox { Child = show, StretchDirection = StretchDirection.DownOnly };
    }

    // drawn once, when the step is done
    FrameworkElement Tick()
    {
        var both = new Grid { Width = 36, Height = 36, IsHitTestVisible = false };
        var ring = new Ellipse { StrokeThickness = 2.6, Margin = new Thickness(1.2), Opacity = 0.35 };
        var line = new Path { Data = Geometry.Parse("M11,18.5 L16,23.5 L25.5,12.5"), StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        foreach (Shape s in new Shape[] { ring, line }) { s.SetResourceReference(Shape.StrokeProperty, "Accent"); both.Children.Add(s); }
        if (Look.Moves)
        {
            const double length = 22 / 2.6; // the pattern of a line is counted in its own thickness
            line.StrokeDashArray = new DoubleCollection { length, length };
            var draw = new DoubleAnimation(length, 0, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(80), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            line.StrokeDashOffset = length;
            Go(line, Shape.StrokeDashOffsetProperty, draw);
        }
        return new Viewbox { Child = both, Width = 54, Height = 54 };
    }

    FrameworkElement WarnSign()
    {
        var sign = Sign("\uE7BA", 34);
        sign.HorizontalAlignment = HorizontalAlignment.Center;
        sign.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); // on the dark box
        return sign;
    }

    // ---- the page of the first steps ----

    // only what can lie on the taskbar, and nothing that leads away from here
    void GuidePage()
    {
        var those = InOrder();
        string state = "guide/" + string.Join(",", those.ConvertAll(delegate(Row r) { var w = ProgramOf(r); return r.Id + "-" + r.PartId + w.M.Version + w.Revision; }));
        if (shown == state) return;
        Clear(state);
        var lines = Group("All pills", null);
        foreach (var row in those)
        {
            var p = PartOf(row);
            row.State = Text("", 12.5, "AccentInk", true);
            row.Switch = SwitchOf(row, p.Name);
            row.Ring = new Border { Child = row.Switch, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(17), Padding = new Thickness(1), BorderBrush = Brushes.Transparent };
            ShowSwitch(row);
            Put(lines, PillLine(row.Picture.Source, p.Name, p.Description, row.State, row.Ring));
        }
        ((Border)lines.Children[0]).BorderThickness = new Thickness();
        ShowRings();
    }

    // around each switch that would finish the step
    void ShowRings()
    {
        foreach (var row in rows)
        {
            if (row.Ring == null) continue;
            if (Listed && step <= Second && !stepDone && questions.Count == 0 && !row.On) row.Ring.SetResourceReference(Border.BorderBrushProperty, "AccentEdge");
            else row.Ring.BorderBrush = Brushes.Transparent;
        }
    }

    // ---- the first sheet and the last ----

    void Sheet(List<Row> pills, string title, string text, FrameworkElement more, Button left, Button right)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var row in pills) strip.Children.Add(new Image { Source = row.Picture.Source, Height = 38, Margin = new Thickness(13, 0, 13, 0) });
        var tray = new Border { Child = new Viewbox { Child = strip, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12, 0, 12, 0) }, Width = 560, Height = 62, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromRgb(0x14, 0x1B, 0x27)), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var light = new Border { CornerRadius = new CornerRadius(17, 17, 0, 0) };
        light.SetResourceReference(Border.BackgroundProperty, "StageGlow");
        var picture = new Grid { Height = 138 };
        picture.Children.Add(new Border { CornerRadius = new CornerRadius(17, 17, 0, 0), Background = new SolidColorBrush(Look.Bar) });
        picture.Children.Add(light);
        picture.Children.Add(tray);

        var inside = new StackPanel { Margin = new Thickness(34, 24, 34, 26) };
        inside.Children.Add(Heading(title, 28, AutomationHeadingLevel.Level1));
        var words = Text(text, 14, "Muted", false);
        words.LineHeight = 21;
        words.Margin = new Thickness(0, 6, 0, 0);
        inside.Children.Add(words);
        if (more != null) inside.Children.Add(more);
        var line = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 22, 0, 0) };
        foreach (var b in new[] { left, right }) { b.Height = 42; b.FontSize = 14; }
        line.Children.Add(To(left, Dock.Left));
        line.Children.Add(To(right, Dock.Right));
        inside.Children.Add(line);
        var box = new StackPanel();
        box.Children.Add(picture);
        box.Children.Add(inside);
        Cover(box, right);
        var whole = (Border)cover.Children[0];
        whole.Width = 640;
        whole.Padding = new Thickness();
    }

    void GreetSheet(int on, int from)
    {
        bool own = on > 0;
        var those = InOrder();
        var seen = own ? rows.FindAll(delegate(Row r) { return r.Lies; }) : those;
        if (seen.Count > 3) seen = seen.GetRange(0, 3);
        string begins = from == Second ? "it starts with a second one" : from == Stack ? "it starts with stacking" : from == Apart ? "it starts with taking one out of its stack" : "it starts with how they look";
        Sheet(seen, own ? "The guide, with your own pills" : "Welcome to Pill Hub",
            own ? "You have " + Count(on) + (on == 1 ? " pill" : " pills") + " already, so " + begins + ". At the end you choose: keep what you changed, or put everything back as it is now."
                : "Pills are small helpers that live on your taskbar. " + (those.Count > 1 ? "Five" : "A few") + " short steps show you how to use them. You do them with real pills, and it takes about a minute.",
            null, Button(own ? "Not now" : "I will look around myself", "Plain", delegate { EndGuide(false); }), Button(own ? "Start" : "Show me", "Main", delegate { StartGuide(own, 0); }));
        leave = delegate { EndGuide(false); };
    }

    void EndSheet(bool all)
    {
        bool own = before != null;
        var table = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        var know = new[] { new[] { "Click a pill", "opens it, and shows more." }, new[] { "Right-click it", "opens its menu, with everything it can do." }, new[] { "The icon by the clock", "opens Pill Hub. This guide is there too, under Settings, Help." } };
        for (int i = 0; i < know.Length; i++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < 2; c++)
            {
                var t = Text(know[i][c], 14, c == 0 ? "Ink" : "Muted", c == 0);
                t.Margin = new Thickness(0, i == 0 ? 14 : 5, c == 0 ? 18 : 0, 5);
                Grid.SetRow(t, i);
                Grid.SetColumn(t, c);
                table.Children.Add(t);
            }
        }
        var more = new Border { Child = table, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 16, 0, 0) };
        table.Margin = new Thickness();
        more.SetResourceReference(Border.BorderBrushProperty, "Rule");
        var seen = rows.FindAll(delegate(Row r) { return r.Lies && r.Item.Visibility == Visibility.Visible; });
        if (seen.Count > 3) seen = seen.GetRange(0, 3);
        Sheet(seen, all ? "You know it all now" : "Keep what you changed?", all ? "Your pills are on your taskbar, ready to use." : "You moved or changed some of your pills in the guide. You can keep that, or have them as they were before.", all ? more : null,
            own ? Button("Put my pills back as they were", "Plain", delegate { EndGuide(true); }) : StarButton(), Button(own ? "Keep them like this" : "Done", "Main", delegate { EndGuide(false); }));
        leave = delegate { EndGuide(own); }; // nobody has said "keep them"
    }
}
