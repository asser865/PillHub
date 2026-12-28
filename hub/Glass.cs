// What the window stands on: bands of light on ink, and behind each pane of glass the same light, soft. WPF cannot blur what
// lies behind a control, and its blur of a control is slow without a graphics card. So the light is drawn once, small, for
// each colour, and softened there, and stretched once for each size of the window.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

class Glass : Grid
{
    // one colour of the light: the picture for the open places, and the one for behind the glass
    public class Lights
    {
        public byte[] OpenPoints, SoftPoints; // blue, green, red, nothing
    }

    public const int Wide = 393, High = 240, Whole = 1180; // a third of the window as it was designed

    readonly List<FrameworkElement> panes = new List<FrameworkElement>();
    readonly Dictionary<string, Lights> known = new Dictionary<string, Lights>();
    Rect[] places = new Rect[0];
    double corner; // of the window itself; 0: it has none
    bool dark;
    Color lamp;
    Layer now;

    public Glass() { IsHitTestVisible = false; }

    // a pane is a Border with round corners; its own colours are see-through
    public void Behind(Border pane)
    {
        panes.Add(pane);
        pane.CornerRadius = new CornerRadius(Round);
        pane.BorderThickness = new Thickness(1);
        pane.LayoutUpdated += delegate { Follow(); };
    }

    public double Corner
    {
        set
        {
            if (value == corner) return;
            corner = value;
            foreach (Layer layer in Children) layer.InvalidateVisual();
        }
    }

    void Follow()
    {
        var next = new List<Rect>();
        foreach (var pane in panes)
            if (pane.IsVisible && pane.ActualWidth > 0 && pane.IsDescendantOf(Around)) next.Add(pane.TransformToVisual(this).TransformBounds(new Rect(pane.RenderSize)));
        bool same = next.Count == places.Length;
        for (int i = 0; same && i < places.Length; i++) same = places[i] == next[i];
        if (same) return;
        places = next.ToArray();
        foreach (Layer layer in Children) layer.InvalidateVisual();
    }

    DependencyObject Around { get { return VisualTreeHelper.GetParent(this) ?? this; } }

    public void Shine(bool dark, Color lamp, bool moves)
    {
        if (now != null && dark == this.dark && lamp == this.lamp) return;
        this.dark = dark;
        this.lamp = lamp;
        Lights lights;
        string key = lamp + (dark ? "d" : "l");
        if (!known.TryGetValue(key, out lights)) known[key] = lights = Draw(dark, lamp);
        var before = now;
        now = new Layer(this, lights, dark);
        Children.Add(now);
        if (before == null) return;
        var over = now;
        Action done = delegate { while (Children.Count > 1 && Children[0] != over) Children.RemoveAt(0); };
        if (!moves) { done(); return; }
        var come = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        come.Completed += delegate { over.BeginAnimation(OpacityProperty, null); done(); };
        over.BeginAnimation(OpacityProperty, come);
    }

    // The whole ground of the window as one picture, point for point as large as on the screen: drawing it is only copying.
    class Layer : FrameworkElement
    {
        readonly Glass of;
        readonly Lights lights;
        readonly bool dark;
        BitmapSource picture;
        Rect[] made;
        double madeCorner;

        public Layer(Glass of, Lights lights, bool dark)
        {
            this.of = of;
            this.lights = lights;
            this.dark = dark;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        protected override void OnRender(DrawingContext g)
        {
            if (RenderSize.Width < 1 || RenderSize.Height < 1) return;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int wide = (int)Math.Ceiling(RenderSize.Width * scale), high = (int)Math.Ceiling(RenderSize.Height * scale);
            if (picture == null || made != of.places || madeCorner != of.corner || picture.PixelWidth != wide || picture.PixelHeight != high) picture = Compose(lights, dark, of.places, wide, high, scale, of.corner);
            made = of.places;
            madeCorner = of.corner;
            g.DrawImage(picture, new Rect(0, 0, wide / scale, high / scale));
        }
    }

    const double Round = 18, Reach = 26, Lower = 7; // the corners, and the shadow: how far it goes, and how much lower it lies

    // The small pictures are stretched here, with the panes and their shadows. A fine pattern of less than one step of colour
    // keeps the slow changes of a dark picture smooth.
    static readonly int[] Fine = { 0, 128, 32, 160, 192, 64, 224, 96, 48, 176, 16, 144, 240, 112, 208, 80 };

    static BitmapSource Compose(Lights lights, bool dark, Rect[] places, int wide, int high, double scale, double round)
    {
        double size = Math.Max((double)wide / Wide, (double)high / High), left = (wide - Wide * size) / 2, top = (high - High * size) / 2;
        var from = new int[wide];
        var part = new int[wide];
        for (int x = 0; x < wide; x++)
        {
            double at = Math.Max(0, Math.Min(Wide - 1.001, (x + 0.5 - left) / size - 0.5));
            from[x] = (int)at * 3;
            part[x] = (int)((at - (int)at) * 256);
        }
        var all = new byte[wide * high * 4];
        double strength = dark ? 0.27 : 0.10;
        System.Threading.Tasks.Parallel.For(0, high, delegate(int y)
        {
            double at = Math.Max(0, Math.Min(High - 1.001, (y + 0.5 - top) / size - 0.5));
            int row = (int)at * Wide * 4, below = row + Wide * 4, down = (int)((at - (int)at) * 256);
            var open = new int[Wide * 3];
            var soft = new int[Wide * 3];
            for (int x = 0, n = 0; x < Wide; x++)
                for (int c = 0; c < 3; c++, n++)
                {
                    open[n] = lights.OpenPoints[row + x * 4 + c] * (256 - down) + lights.OpenPoints[below + x * 4 + c] * down;
                    soft[n] = lights.SoftPoints[row + x * 4 + c] * (256 - down) + lights.SoftPoints[below + x * 4 + c] * down;
                }
            var pane = new float[wide]; // how much of each point is glass
            var shade = new float[wide];
            foreach (var place in places)
            {
                double l = place.Left * scale, r = place.Right * scale, t = place.Top * scale, b = place.Bottom * scale, corner = Round * scale, reach = Reach * scale, lower = Lower * scale;
                if (y < t - reach || y > b + reach + lower) continue;
                bool within = y > t + corner && y < b - corner;
                for (int x = Math.Max(0, (int)(l - reach)); x < Math.Min(wide, (int)(r + reach) + 1); x++)
                {
                    if (within && x > l + 1 && x < r - 2) { pane[x] = 1; continue; }
                    double far = Far(x + 0.5, y + 0.5, l, t, r, b, corner);
                    if (far < 0.5) pane[x] = (float)Math.Max(pane[x], Math.Min(1, 0.5 - far));
                    if (far < -0.5) continue;
                    double under = 1 - Math.Max(0, Far(x + 0.5, y + 0.5 - lower, l, t, r, b, corner)) / reach;
                    if (under > 0) shade[x] = (float)Math.Max(shade[x], strength * under * under);
                }
            }
            int to = y * wide * 4;
            for (int x = 0; x < wide; x++, to += 4)
            {
                int f = from[x], p = part[x], fine = Fine[(y & 3) * 4 + (x & 3)] << 8;
                float glass = pane[x];
                for (int c = 0; c < 3; c++)
                {
                    if (glass >= 1) { all[to + c] = (byte)Math.Min(255, (soft[f + c] * (256 - p) + soft[f + c + 3] * p + fine) >> 16); continue; }
                    float value = (open[f + c] * (256 - p) + open[f + c + 3] * p) * (1 - shade[x]);
                    if (glass > 0) value += ((soft[f + c] * (256 - p) + soft[f + c + 3] * p) - value) * glass;
                    all[to + c] = (byte)Math.Min(255, ((int)value + fine) >> 16);
                }
                all[to + 3] = 255;
            }
            if (round <= 0 || y > round * scale + 1 && y < high - round * scale - 1) return;
            int end = Math.Min(wide / 2, (int)(round * scale) + 2); // the corners of the window
            for (int i = 0; i < end * 2; i++)
            {
                int x = i < end ? i : wide - 1 - (i - end), at4 = (y * wide + x) * 4;
                double seen = Math.Max(0, Math.Min(1, 0.5 - Far(x + 0.5, y + 0.5, 0, 0, wide, high, round * scale)));
                for (int c = 0; c < 4; c++) all[at4 + c] = (byte)(all[at4 + c] * seen);
            }
        });
        var picture = BitmapSource.Create(wide, high, 96, 96, round > 0 ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, all, wide * 4);
        picture.Freeze();
        return picture;
    }

    // how far a point is from the edge of a pane; less than 0 inside
    static double Far(double x, double y, double left, double top, double right, double bottom, double corner)
    {
        double across = Math.Abs(x - (left + right) / 2) - (right - left) / 2 + corner, down = Math.Abs(y - (top + bottom) / 2) - (bottom - top) / 2 + corner;
        double a = Math.Max(across, 0), d = Math.Max(down, 0);
        return Math.Sqrt(a * a + d * d) + Math.Min(Math.Max(across, down), 0) - corner;
    }

    // ---- the light itself ----

    static Color Thin(Color c, double part) { return Color.FromArgb((byte)(255 * part), c.R, c.G, c.B); }

    public static Lights Draw(bool dark, Color lamp)
    {
        Color night = dark ? Look.Night : Color.FromRgb(0xF0, 0xF2, 0xF5);
        Color from = dark ? Color.FromRgb(0x14, 0x1A, 0x24) : Color.FromRgb(0xE6, 0xEA, 0xF0), to = dark ? Color.FromRgb(0x0F, 0x16, 0x21) : Color.FromRgb(0xDD, 0xE3, 0xEA);
        Color near = Look.Mix(night, lamp, dark ? 0.46 : 0.52), far = Look.Mix(dark ? Color.FromRgb(0x10, 0x17, 0x22) : Color.FromRgb(0xE8, 0xEC, 0xF1), lamp, dark ? 0.24 : 0.28);
        var drawing = new DrawingVisual();
        using (var g = drawing.RenderOpen())
        {
            double part = (double)Wide / Whole;
            g.PushTransform(new ScaleTransform(part, part));
            var all = new Rect(0, 0, Whole, High / part + 1);
            g.DrawRectangle(new LinearGradientBrush(new GradientStopCollection { new GradientStop(from, 0), new GradientStop(night, 0.48), new GradientStop(to, 1) }, new Point(0, 0), new Point(1, 1)), null, all);
            Glow(g, lamp, 0.34, new Point(1010, 60), 480, 350);
            Glow(g, near, 0.8, new Point(140, 700), 490, 320);
            var broad = new LinearGradientBrush(new GradientStopCollection { new GradientStop(far, 0), new GradientStop(near, 0.62), new GradientStop(lamp, 1) }, new Point(0, 1), new Point(1, 0)) { Opacity = 0.38 };
            g.DrawGeometry(broad, null, Geometry.Parse("M-80,640 C210,640 330,700 560,520 S900,60 1290,70 V210 C960,190 850,560 620,690 S160,790 -80,760 Z"));
            var narrow = new LinearGradientBrush(Thin(near, 0.1), near, new Point(0, 0), new Point(1, 1)) { Opacity = 0.75 };
            g.DrawGeometry(narrow, null, Geometry.Parse("M-80,600 C200,610 330,640 520,480 S850,10 1290,10 V40 C880,50 760,420 560,560 S180,670 -80,660 Z"));
        }
        var picture = new RenderTargetBitmap(Wide, High, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        var points = new byte[Wide * High * 4];
        picture.CopyPixels(points, Wide * 4, 0);
        Soften(points, 1);
        var lights = new Lights { OpenPoints = (byte[])points.Clone() };
        Soften(points, 11);
        Strengthen(points, 1.4);
        lights.SoftPoints = points;
        return lights;
    }

    static void Glow(DrawingContext g, Color c, double strength, Point at, double x, double y)
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i <= 8; i++) { double r = i / 8.0; stops.Add(new GradientStop(Thin(c, strength * (Math.Exp(-3.2 * r * r) - Math.Exp(-3.2)) / (1 - Math.Exp(-3.2))), r)); }
        g.DrawEllipse(new RadialGradientBrush(stops), null, at, x, y);
    }

    // each point becomes the middle of those around it, twice in each direction
    static void Soften(byte[] points, int reach)
    {
        var other = new byte[points.Length];
        for (int pass = 0; pass < 4; pass++)
        {
            bool across = pass % 2 == 0;
            int lines = across ? High : Wide, length = across ? Wide : High, step = across ? 4 : Wide * 4, next = across ? Wide * 4 : 4;
            for (int line = 0; line < lines; line++)
                for (int part = 0; part < 3; part++)
                {
                    int start = line * next + part, sum = 0;
                    for (int d = -reach; d <= reach; d++) sum += points[start + Math.Max(0, Math.Min(length - 1, d)) * step];
                    for (int i = 0; i < length; i++)
                    {
                        other[start + i * step] = (byte)((sum + reach) / (2 * reach + 1));
                        sum += points[start + Math.Min(length - 1, i + reach + 1) * step] - points[start + Math.Max(0, i - reach) * step];
                    }
                }
            Buffer.BlockCopy(other, 0, points, 0, points.Length);
        }
    }

    // glass makes colours a little stronger
    static void Strengthen(byte[] points, double much)
    {
        for (int i = 0; i < points.Length; i += 4)
        {
            double grey = 0.0722 * points[i] + 0.7152 * points[i + 1] + 0.2126 * points[i + 2];
            for (int part = 0; part < 3; part++) points[i + part] = (byte)Math.Max(0, Math.Min(255, grey + (points[i + part] - grey) * much));
        }
    }
}
