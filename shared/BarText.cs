// Letters as Windows writes them on its own taskbar: the same engine, asked in the same way as the clock asks it. What .NET
// draws by itself is fainter and wider apart, which is seen at once beside the clock.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static class BarText
{
    [StructLayout(LayoutKind.Sequential)]
    struct Head
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, Used, Important;
    }
    [StructLayout(LayoutKind.Sequential)] struct Extent { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Metric
    {
        public int Height, Ascent, Descent, InternalLeading, ExternalLeading, AveCharWidth, MaxCharWidth, Weight, Overhang, AspectX, AspectY;
        public char First, Last, Default, Break;
        public byte Italic, Underlined, StruckOut, PitchAndFamily, Letters;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct How // DTTOPTS
    {
        public int Size, Flags, Colour, Border, Shadow, ShadowType, OffsetX, OffsetY, BorderSize, FontProp, ColourProp, State, Overlay, Glow;
        public IntPtr Callback, Param;
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr context, ref Head head, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint pitch, string family);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextMetrics(IntPtr context, out Metric metric);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32(IntPtr context, string text, int length, out Extent size);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool TextOut(IntPtr context, int x, int y, string text, int length);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr context, uint colour);
    [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr context, int mode);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenThemeData(IntPtr window, string kinds);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int DrawThemeTextEx(IntPtr theme, IntPtr context, int part, int state, string text, int length, int format, ref Box room, ref How how);

    sealed class Face { public IntPtr Handle; public int Height, Ascent; }

    const int Edge = 2; // a letter may reach a little out of its own room
    static readonly Dictionary<Font, Face> faces = new Dictionary<Font, Face>(); // BarRows makes a handful of fonts and keeps them
    static IntPtr context, theme, picture, bits;
    static int wide, high; // of the picture that the words are drawn into, one after the other
    static int[] points;
    static GCHandle held;
    static Bitmap copy;

    static Face Of(Font font)
    {
        if (context == IntPtr.Zero)
        {
            context = CreateCompatibleDC(IntPtr.Zero);
            theme = OpenThemeData(IntPtr.Zero, "TextStyle");
            SetTextColor(context, 0xFFFFFF);
            SetBkMode(context, 1); // nothing behind the letters
        }
        Face face;
        if (!faces.TryGetValue(font, out face))
        {
            face = new Face { Handle = CreateFont(-(int)Math.Round(font.Size), 0, 0, 0, font.Bold ? 700 : 400, 0, 0, 0, 1, 0, 0, 0, 0, font.Name) };
            SelectObject(context, face.Handle);
            Metric metric;
            GetTextMetrics(context, out metric);
            face.Height = metric.Height;
            face.Ascent = metric.Ascent;
            faces[font] = face;
        }
        SelectObject(context, face.Handle);
        return face;
    }

    // Always whole points. The digits of Segoe UI are all equally wide.
    public static int Wide(string text, Font font)
    {
        Of(font);
        Extent size;
        return text.Length > 0 && GetTextExtentPoint32(context, text, text.Length, out size) ? size.Width : 0;
    }

    // Short labels and units recur on almost every frame. Reuse their exact
    // premultiplied pixels. Bound both the word count and the retained buffer size.
    sealed class Word
    {
        public string Text;
        public Font Font;
        public int Colour, Contrast, Outline, Thick, Width, Height, Ascent;
        public int[] Pixels;
    }
    static readonly Word[] recent = new Word[16];
    static int next;

    // Stronger letters, "contrast" from 0 to 100: nearer to white when they are light ones, or to black when dark, and less
    // faint. White and black letters go all the way, a colour only a part of it, so that it stays that colour.
    internal static Color Stronger(Color c, int contrast)
    {
        if (contrast <= 0) return c;
        int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B)), to = IsLight(c) ? 255 : 0;
        float part = contrast / 100f * (most - least < 32 && (to == 255 ? least > 200 : most < 60) ? 1 : 0.4f);
        // multiplied, so that a word which fades in or out still does so evenly
        int solid = Math.Min(255, (int)Math.Round(c.A * (1 + contrast / 100f * (255 - BarInk.Second) / BarInk.Second)));
        return Color.FromArgb(solid, Toward(c.R, to, part), Toward(c.G, to, part), Toward(c.B, to, part));
    }

    static int Toward(int from, int to, float part) { return (int)Math.Round(from + (to - from) * part); }
    static bool IsLight(Color c) { return c.R * 299 + c.G * 587 + c.B * 114 >= 128000; }

    // "stands": the line that the letters stand on, in points from the top. "g" must not be turned or enlarged.
    // "contrast" and "outline" from 0 to 100 are what the user chose for the letters; "thick" is the width of that outline.
    public static void Write(Graphics g, string text, Font font, Color colour, int x, int stands, int contrast = 0, int outline = 0, int thick = 1)
    {
        if (text.Length == 0 || colour.A == 0) return;
        colour = Stronger(colour, contrast);
        int rgb = colour.ToArgb();
        if (outline <= 0) outline = thick = 0;
        foreach (var saved in recent)
        {
            if (saved == null || saved.Font != font || saved.Colour != rgb || saved.Contrast != contrast || saved.Outline != outline || saved.Thick != thick || saved.Text != text) continue;
            for (int row = 0; row < saved.Height; row++)
                Array.Copy(saved.Pixels, row * saved.Width, points, row * wide, saved.Width);
            Put(g, x - Edge - saved.Thick, stands - saved.Ascent - saved.Thick, saved.Width, saved.Height);
            return;
        }
        int side = Edge + thick; // an outline needs its room around the letters
        int width = Wide(text, font) + 2 * side;
        if (width == 2 * side) return;
        var face = Of(font);
        int height = face.Height + 2 * thick;
        Room(width, height);
        int used = wide * height; // the lines of this word
        Array.Clear(points, 0, used);
        Marshal.Copy(points, 0, bits, used);
        var how = new How { Size = Marshal.SizeOf(typeof(How)), Flags = 0x2001, Colour = colour.R | colour.G << 8 | colour.B << 16 }; // with transparency, and a colour
        var room = new Box { Left = side, Top = thick, Right = width, Bottom = thick + face.Height };
        // Without the themes of Windows, white letters on black tell just as well how solid each point is.
        bool themed = theme != IntPtr.Zero && DrawThemeTextEx(theme, context, 0, 0, text, text.Length, 0x920, ref room, ref how) == 0; // one line, no "&", not cut off
        if (!themed) TextOut(context, side, thick, text, text.Length);
        GdiFlush();
        Marshal.Copy(bits, points, 0, used);
        for (int i = 0; i < used; i++)
        {
            int point = points[i];
            if (point == 0) continue;
            int cover = themed ? point >> 24 & 255 : point >> 8 & 255;
            cover += contrast * cover * (255 - cover) / 25500; // with contrast the soft edge of a letter counts for more
            int solid = cover * colour.A / 255;
            points[i] = solid << 24 | colour.R * solid / 255 << 16 | colour.G * solid / 255 << 8 | colour.B * solid / 255;
        }
        if (thick > 0) Outline(width, height, IsLight(colour) ? 0 : 255, outline, thick);
        int count = width * height;
        if (text.Length <= 16 && count <= 4096)
        {
            Word saved = recent[next] ?? (recent[next] = new Word());
            next = (next + 1) % recent.Length;
            saved.Text = text; saved.Font = font; saved.Colour = rgb; saved.Contrast = contrast; saved.Outline = outline; saved.Thick = thick;
            saved.Width = width; saved.Height = height; saved.Ascent = face.Ascent;
            if (saved.Pixels == null || saved.Pixels.Length < count) saved.Pixels = new int[count];
            for (int row = 0; row < height; row++)
                Array.Copy(points, row * wide, saved.Pixels, row * width, width);
        }
        Put(g, x - side, stands - face.Ascent - thick, width, height);
    }

    static int[] spread = new int[0], before = new int[0];

    // A thin edge round each letter: every point beside one takes black or white ("shade"), as solid as the letter next to it,
    // and the letter lies on top. "strength" from 0 to 100.
    static void Outline(int width, int height, int shade, int strength, int thick)
    {
        int count = width * height;
        if (spread.Length < count) { spread = new int[count]; before = new int[count]; }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                spread[y * width + x] = points[y * wide + x] >> 24 & 255;
        for (int step = 0; step < thick; step++)
        {
            Array.Copy(spread, before, count);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x, most = before[i];
                    if (x > 0) most = Math.Max(most, before[i - 1]);
                    if (x < width - 1) most = Math.Max(most, before[i + 1]);
                    if (y > 0) most = Math.Max(most, before[i - width]);
                    if (y < height - 1) most = Math.Max(most, before[i + width]);
                    spread[i] = most;
                }
        }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int point = points[y * wide + x], own = point >> 24 & 255;
                int under = spread[y * width + x] * strength / 100 * (255 - own) / 255; // what shows of the edge below the letter
                if (under == 0) continue;
                int lit = shade * under / 255; // premultiplied, as the letters are
                points[y * wide + x] = own + under << 24 | (point >> 16 & 255) + lit << 16 | (point >> 8 & 255) + lit << 8 | (point & 255) + lit;
            }
    }

    static void Put(Graphics g, int left, int top, int width, int height)
    {
        var offset = g.PixelOffsetMode;
        var smooth = g.InterpolationMode;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.InterpolationMode = InterpolationMode.NearestNeighbor; // point for point
        g.DrawImage(copy, new Rectangle(left, top, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
        g.PixelOffsetMode = offset;
        g.InterpolationMode = smooth;
    }

    static void Room(int width, int height)
    {
        if (width <= wide && height <= high) return;
        wide = Math.Max(wide, width);
        high = Math.Max(high, height);
        var head = new Head { Size = 40, Width = wide, Height = -high, Planes = 1, BitCount = 32 };
        IntPtr now = CreateDIBSection(context, ref head, 0, out bits, IntPtr.Zero, 0);
        if (now == IntPtr.Zero) throw new OutOfMemoryException("no picture for the letters");
        SelectObject(context, now);
        if (picture != IntPtr.Zero) DeleteObject(picture);
        picture = now;
        if (copy != null) { copy.Dispose(); held.Free(); }
        points = new int[wide * high];
        held = GCHandle.Alloc(points, GCHandleType.Pinned);
        copy = new Bitmap(wide, high, wide * 4, PixelFormat.Format32bppPArgb, held.AddrOfPinnedObject());
    }
}
