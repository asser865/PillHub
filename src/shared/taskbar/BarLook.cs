// What keeps a pill readable on any taskbar, also one that is see-through: whether its text is dark or light, and, only
// where the bar is too close to the text's colour, a quiet plate behind the pill.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Text is as light or dark as the clock of Windows: its own setting for the taskbar decides, never what lies behind. So no
// window and no wallpaper changes it, and all pills are alike. What does follow the bar is the plate behind each pill. The
// line along the bar's upper edge is free of pills, so it shows the theme, the accent colour and whatever shines through.
// Another plate counts only when a second reading says the same: a window that shrinks into a see-through bar is no new bar.
sealed class BarTone
{
    public bool Light { get; private set; } // the taskbar of Windows is a light one, so text is dark
    public bool Unsure { get; private set; } // read again in a moment
    // Milliseconds until the next reading. One costs about a millisecond of the processor on a real screen, so a bar that
    // has stayed the same for ten readings is looked at less often.
    public int Pause { get { return Unsure ? 250 : calm < 10 ? 1000 : 3000; } }
    public void Stir() { calm = 0; } // a window has changed
    int calm;
    int low = -1, high = -1; // the darkest and the lightest part, without single points
    int nextLow = -1, nextHigh = -1;

    internal static Func<int, int, int, byte[]> Look = BarLook.Line;   // only the tests set these two
    internal static Func<bool> Theme = BarLook.WindowsIsLight;

    bool sample = true;
    public bool Sample
    {
        get { return sample; }
        set
        {
            if (sample == value) return;
            sample = value;
            low = high = -1;
            Unsure = false;
            calm = 0;
            BarWatch.SamplingChanged(this);
        }
    }
    public BarTone() { Light = Theme(); }

    // Looks at the bar. True when the pill has to be drawn again. "told" is called when all pills have to look now.
    public bool Read(IntPtr tray, Rectangle bar, Rectangle pill, Action told)
    {
        Unsure = false;
        if (tray == IntPtr.Zero || bar.Width < 1) return false;
        bool wasLight = Light;
        int wasForLight = Need(true), wasForDark = Need(false);
        Light = Theme();
        if (Light != wasLight && told != null) told();
        byte[] line = Sample ? Look(bar.Left, bar.Top + 1, bar.Width) : null; // null for example while the screen is locked
        if (line != null) Around(line, Math.Max(0, pill.Left - bar.Left), Math.Min(line.Length, pill.Right - bar.Left));
        bool news = Light != wasLight || Need(true) != wasForLight || Need(false) != wasForDark;
        calm = news || Unsure ? 0 : Math.Min(calm + 1, 10);
        return news;
    }

    static readonly int[] counts = new int[256];

    // the darkest and the lightest part behind this pill
    void Around(byte[] line, int from, int to)
    {
        int all = to - from;
        if (all < 1) return;
        Array.Clear(counts, 0, 256);
        for (int i = from; i < to; i++) counts[line[i]]++;
        int dark = 0, bright = 255;
        for (long n = counts[0]; n * 20 <= all; n += counts[dark]) dark++;
        for (long n = counts[255]; n * 20 <= all; n += counts[bright]) bright--;
        if (low < 0) { low = nextLow = dark; high = nextHigh = bright; return; }
        if (Near(dark, low) && Near(bright, high)) { nextLow = low; nextHigh = high; return; }
        if (Near(dark, nextLow) && Near(bright, nextHigh)) { low = nextLow = dark; high = nextHigh = bright; return; }
        nextLow = dark;
        nextHigh = bright;
        Unsure = true;
    }

    static bool Near(int a, int b) { return Math.Abs(a - b) <= 8; }

    // How solid the plate has to be, in percent, for the bar behind it to come to 110 for light text, or to 160 for
    // dark text: what BarInk needs. None where the bar is that dark, or that light, already. Not more either: the user wants
    // the bar to shine through.
    public int Need(bool lightText)
    {
        if (low < 0) return 0;
        double need = lightText ? 1 - 110.0 / Math.Max(110, high) : (160.0 - Math.Min(160, low)) / (255 - Math.Min(160, low));
        return (int)Math.Ceiling(need * 100);
    }
}

// The colours of text on the taskbar, for every pill. The first of a pair is for bars up to a lightness of 110, the second for
// those from 160; in between a plate helps. There text has at least 4.5 to 1, the second line 3.5 and the colours, which are
// for signs and short names, 3. tests/taskbar/Readable.cs measures all of them.
static class BarInk
{
    public const int Second = 220; // how solid the second line of a pill is, of 255

    static Color Of(bool onLight, int light, int dark) { return Color.FromArgb(unchecked((int)0xFF000000) | (onLight ? dark : light)); }
    public static Color Text(bool onLight) { return Of(onLight, 0xF5F6FA, 0x111216); }
    public static Color Blue(bool onLight) { return Of(onLight, 0xA0D8FF, 0x04487A); }
    public static Color Green(bool onLight) { return Of(onLight, 0x7CE9C8, 0x00503D); }
    public static Color Purple(bool onLight) { return Of(onLight, 0xDFCFFF, 0x56248A); }
    public static Color Red(bool onLight) { return Of(onLight, 0xFFBDB6, 0x8E1218); }
    public static Color Orange(bool onLight) { return Of(onLight, 0xFFC778, 0x6E3800); }
}

static class BarLook
{
    [StructLayout(LayoutKind.Sequential)]
    struct Head
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, Used, Important;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr context);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr context, ref Head head, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();

    // How light each point of a line of the screen is, from 0 to 255. Null when it cannot be read.
    internal static byte[] Line(int x, int y, int width)
    {
        if (width < 1) return null;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits;
        var head = new Head { Size = 40, Width = width, Height = -1, Planes = 1, BitCount = 32 };
        IntPtr picture = CreateDIBSection(screen, ref head, 0, out bits, IntPtr.Zero, 0), old = SelectObject(memory, picture);
        byte[] found = null;
        if (picture != IntPtr.Zero && BitBlt(memory, 0, 0, width, 1, screen, x, y, 0x00CC0020))
        {
            GdiFlush();
            if (row.Length < width) row = new int[width];
            Marshal.Copy(bits, row, 0, width);
            if (light.Length != width) light = new byte[width];
            found = light;
            for (int i = 0; i < width; i++) found[i] = (byte)Lightness(row[i]);
        }
        SelectObject(memory, old);
        DeleteObject(picture);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        return found;
    }

    static int[] row = new int[0];
    static byte[] light = new byte[0]; // the answer, good until the next question

    internal static int Lightness(int c) { return (114 * (c & 255) + 587 * (c >> 8 & 255) + 299 * (c >> 16 & 255)) / 1000; }

    // The plate behind a pill, in the shape of the light that comes under the pointer. "need": see BarTone. No shade is laid
    // around the letters by itself: that made them look dirty. An outline round them is only there when the user asks for it.
    public static void Plate(Graphics g, float width, float height, float radius, bool lightText, int need)
    {
        if (need <= 0) return;
        var before = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality; // or its edges lie between two points
        float d = 2 * radius;
        using (var path = new GraphicsPath())
        using (var brush = new SolidBrush(Color.FromArgb((need * 255 + 99) / 100, lightText ? Color.Black : Color.White)))
        {
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(width - d, 0, d, d, 270, 90);
            path.AddArc(width - d, height - d, d, d, 0, 90);
            path.AddArc(0, height - d, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
        g.PixelOffsetMode = before;
    }

    static RegistryKey personal;

    // the setting that the clock and the icons of the taskbar follow
    internal static bool WindowsIsLight()
    {
        try
        {
            if (personal == null) personal = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object value = personal == null ? null : personal.GetValue("SystemUsesLightTheme");
            return value is int && (int)value != 0; // before version 1903 of Windows 10 it is missing, and the taskbar dark
        }
        catch (IOException) // the key was made anew, so it is opened again the next time
        {
            personal.Dispose();
            personal = null;
            return false;
        }
    }
}
