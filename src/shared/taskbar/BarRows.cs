// How every pill is laid out on the taskbar, so that different pills side by side read as one: the two lines the letters
// stand on, the sizes and weights of letters, the ring with its line and its sign, and the room between them.
// A pill asks for the rows of its bar and draws with them. On the dock of Rusty Files the pills keep a look of their own.
// tests/taskbar/RowsTest.cs measures the drawn points of each pill against this.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

sealed class BarRows
{
    // Everything at a scaling of 100%.
    public const float Letters = 12;            // those of the clock of Windows, for everything a pill says
    const float RingSize = 32, LineSize = 1.5f, SignSize = 14, FigureSize = 10.5f, UnitSize = 8;
    const float PadSize = 8, GapSize = 9;
    const float NearPad = 6, NearGap = 7;       // for the pills that say the most: Prayer times and PulsePill
    public const int Light = 0, Regular = 1, Semi = 2, Bold = 3; // the weights that a user can choose
    public const int Quiet = 70;                // how solid the part of a ring is that only shows its way, of 255

    public readonly int Height;
    public readonly float Scale;
    public readonly int First, Second;          // the points that the letters of the two lines stand on, from the top
    public readonly int Ring;                   // from edge to edge
    public readonly float Line;                 // how thick rings, arrows and drawn signs are
    public readonly int Pad, Gap;               // at both ends, and between a ring and its words
    public readonly int Near, Close;            // the same two for the pills that say the most
    readonly float most;                        // the largest letters of which two lines fit

    static BarRows last;

    public static BarRows Of(int height, float scale)
    {
        var now = last;
        return now != null && now.Height == height && now.Scale == scale ? now : last = new BarRows(height, scale);
    }

    BarRows(int height, float scale)
    {
        Height = height;
        Scale = scale;
        most = (float)Math.Floor((height - 8 * scale) / 1.4f); // the capitals of both lines, 3 points above and below, and 2 between them
        // The same two lines whatever size of letters somebody has chosen: else one pill would stand higher than the next.
        // The capitals of the first and the feet of the second are equally far from the edges.
        // On the usual bar these are the lines of the clock.
        int capitals = (int)Math.Round(Fit(Letters) * 0.72f);
        int apart = (int)Math.Round(Math.Min(18.4f * scale, height - capitals - 6 * scale));
        // Descenders in "Maghrib" share the gap with the tall letters below.
        // Reserve at least one empty pixel between the two lines even on small taskbars.
        most = Math.Min(most, apart - 1);
        Second = (int)Math.Round((height - apart - capitals) / 2f) + capitals + apart;
        Second = Math.Min(Second, height - (int)Math.Ceiling(Fit(Letters) * 0.25f) - 1); // on a low bar a "y" needs its room below
        First = Second - apart;
        Ring = Math.Min((int)Math.Round(RingSize * scale), height - 2 * (int)Math.Round(scale));
        if ((height - Ring) % 2 != 0) Ring--; // or it cannot lie in the middle on whole points
        Line = LineSize * scale;
        Pad = Px(PadSize);
        Gap = Px(GapSize);
        Near = Px(NearPad);
        Close = Px(NearGap);
    }

    public int Px(float size) { return (int)Math.Round(size * Scale); }
    float Fit(float size) { return Math.Min(size * Scale, most * size / Math.Max(size, Letters)); }

    // ---- letters ----

    static readonly string[] families = { "Segoe UI Light", "Segoe UI", "Segoe UI Semibold", "Segoe UI" };
    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    // "part" is for letters that belong to larger ones, so that both shrink together on a low bar
    public Font Font(float size, int weight, float part = 1)
    {
        size = Math.Max(6, (float)Math.Round(Fit(size) * part)); // letters of Windows come in whole points
        string key = weight + "/" + size;
        Font font;
        if (fonts.TryGetValue(key, out font)) return font;
        return fonts[key] = new Font(families[weight], size, weight == Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    // Digits are all equally wide, so a number only moves when it gets another digit.
    public static int Wide(string text, Font font) { return BarText.Wide(text, font); }

    // Writes with the letters standing on this line. "style" is what the user chose for the letters.
    public void Write(Graphics g, string text, Font font, Color colour, float x, int stands, BarStyle style = null)
    {
        int contrast = style == null ? 0 : style.Contrast, outline = style == null ? 0 : style.Outline;
        BarText.Write(g, text, font, colour, (int)Math.Round(x), stands, contrast, outline, Math.Max(1, (int)Scale)); // two points from 200% on
    }

    public static Color Soft(Color ink) { return Color.FromArgb(BarInk.Second, ink); }

    // ---- the ring ----

    // A part of the ring, clockwise from the top: "from" and "part" go from 0 to 1. "left" is the ring's outer edge.
    public void Arc(Graphics g, float left, Color colour, float from, float part)
    {
        if (part <= 0) return;
        var circle = new RectangleF(left + Line / 2, (Height - Ring) / 2f + Line / 2, Ring - Line, Ring - Line);
        var before = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality; // or it lies half a point too high and too far left
        using (var pen = Pen(colour))
            if (part >= 1) g.DrawEllipse(pen, circle); else g.DrawArc(pen, circle, from * 360 - 90, part * 360);
        g.PixelOffsetMode = before;
    }

    // for the ring, arrows and drawn signs
    public Pen Pen(Color colour) { return new Pen(colour, Line) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; }

    // An amount in the ring, with its unit below. Both are centred by what is seen of them.
    public void Figure(Graphics g, string figure, string unit, Color ink, float left, BarStyle style = null)
    {
        float middle = left + Ring / 2f, size = FigureSize, part = Ring / (RingSize * Scale); // smaller on a low bar
        var font = Font(size * part, Regular);
        // it must not touch the ring where its upper corners are
        float room = Ring - 2 * Line - 5 * Scale * part;
        for (float smaller = size; Wide(figure, font) > room && smaller > 7; smaller -= 0.5f) font = Font(smaller * part, Regular);
        var tiny = Font(UnitSize * part, Regular);
        int high = (int)Math.Round(font.Size * 0.7f), low = (int)Math.Round(tiny.Size * 0.7f), between = Math.Max(2, Px(2.6f * part));
        int top = (int)Math.Round((Height - high - between - low) / 2f);
        Write(g, figure, font, ink, (float)Math.Floor(middle - Wide(figure, font) / 2f + 0.5f), top + high, style);
        Write(g, unit, tiny, Soft(ink), (float)Math.Floor(middle - Wide(unit, tiny) / 2f + 0.5f), top + high + between + low, style);
    }

    // ---- signs ----

    static readonly Dictionary<string, PointF> middles = new Dictionary<string, PointF>();

    // A sign of the icon font in the middle of the ring, "size" times as large as usual. It is filled as a shape, because
    // a letter only comes to lie on whole points. Its middle is half way between that of the circle around it and its centre of
    // weight: by the first alone a moon hangs to the lower right, by the second alone its tips come too near to the ring.
    public void Sign(Graphics g, string sign, Color colour, float left, float size)
    {
        size *= SignSize * Ring / RingSize; // a low bar has a smaller ring
        using (var family = new FontFamily("Segoe MDL2 Assets"))
        using (var path = new GraphicsPath())
        using (var brush = new SolidBrush(colour))
        {
            path.AddString(sign, family, 0, 100, PointF.Empty, StringFormat.GenericTypographic);
            PointF at;
            if (!middles.TryGetValue(sign, out at))
            {
                path.Flatten(null, 0.2f); // else its points are also those that steer its curves
                PointF round = Middle(path.PathPoints), weight = Weight(path);
                middles[sign] = at = new PointF((round.X + weight.X) / 2, (round.Y + weight.Y) / 2);
            }
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(left + Ring / 2f, Height / 2f);
            g.ScaleTransform(size / 100, size / 100);
            g.TranslateTransform(-at.X, -at.Y);
            g.FillPath(brush, path);
            g.Restore(state);
        }
    }

    // A paper plane, which the icon font only has as a dart. Its lines are as fine as those of the font's signs.
    static readonly PointF[] plane = { new PointF(22, 2), new PointF(15, 22), new PointF(11, 13), new PointF(2, 9) };

    public void Plane(Graphics g, Color colour, float left, float size)
    {
        size *= 0.72f * Ring / RingSize;
        var at = Middle(plane);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(left + Ring / 2f, Height / 2f);
        g.ScaleTransform(size, size);
        g.TranslateTransform(-at.X, -at.Y);
        using (var pen = new Pen(colour, 1.15f * Ring / RingSize / size) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var path = new GraphicsPath()) // one shape, or its lines would be brighter where they meet
        {
            path.AddPolygon(plane);
            path.StartFigure();
            path.AddLine(plane[0], plane[2]);
            g.DrawPath(pen, path);
        }
        g.Restore(state);
    }

    // The middle of the smallest circle around a shape. Put there, its farthest tips are equally far from the ring, which
    // is what "in the middle" means in a circle; the middle of its box is not, for a shape with a point, such as a plane.
    public static PointF Middle(PointF[] shape)
    {
        double x = shape[0].X, y = shape[0].Y;
        for (double step = 0.5; step > 0.0002; step *= 0.985) // towards the farthest point, in smaller and smaller steps
        {
            double most = -1, tx = x, ty = y;
            foreach (var p in shape)
            {
                double d = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
                if (d > most) { most = d; tx = p.X; ty = p.Y; }
            }
            x += (tx - x) * step;
            y += (ty - y) * step;
        }
        return new PointF((float)x, (float)y);
    }

    // Where a sign would balance on a needle, if it were cut out along its outlines.
    static PointF Weight(GraphicsPath flat)
    {
        PointF[] p = flat.PathPoints;
        byte[] kinds = flat.PathTypes;
        double x = 0, y = 0, all = 0;
        for (int start = 0, end; start < p.Length; start = end)
        {
            for (end = start + 1; end < p.Length && (kinds[end] & 7) != 0; ) end++; // 0 begins the next outline
            double area = 0, ax = 0, ay = 0;
            for (int i = start; i < end; i++)
            {
                PointF a = p[i], b = p[i + 1 < end ? i + 1 : start];
                double cross = (double)a.X * b.Y - (double)b.X * a.Y;
                area += cross / 2;
                ax += (a.X + b.X) * cross / 6;
                ay += (a.Y + b.Y) * cross / 6;
            }
            int way = area < 0 ? -1 : 1; // outlines inside others run the other way round
            all += area * way;
            x += ax * way;
            y += ay * way;
        }
        return new PointF((float)(x / all), (float)(y / all));
    }

    // a small dot that says how things are, before a word of the second line
    public int Dot { get { return Math.Max(4, Px(5)); } }

    public void DrawDot(Graphics g, Color colour, float x, int stands, Font beside)
    {
        float middle = stands - beside.Size * 0.25f; // half as high as its small letters
        var before = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var brush = new SolidBrush(colour)) g.FillEllipse(brush, x, (float)Math.Round(middle - Dot / 2f), Dot, Dot);
        g.PixelOffsetMode = before;
    }
}
