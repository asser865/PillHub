// What keeps a pill readable on any taskbar, also one that is see-through: whether its text has to be dark or light,
// and, only where the bar is too close to the text's colour, a soft shade behind the text.
using System;
using System.Drawing;
using System.Runtime.InteropServices;

// What lies behind one pill. Read from the line just above it, so it follows the Windows theme, the accent colour and
// whatever shows through.
sealed class BarTone
{
    public bool Light; // the text has to be dark
    int low = -1, high = -1; // the darkest and the lightest part, without single points

    // true when the pill has to be drawn again
    public bool Read(Rectangle bar, int x, int width)
    {
        return Take(BarLook.Line(x, bar.Top + 1, Math.Min(width, bar.Right - x)));
    }

    internal bool Take(int[] counts)
    {
        if (counts == null) return false;
        long all = 0, sum = 0;
        for (int i = 0; i < 256; i++) { all += counts[i]; sum += (long)counts[i] * i; }
        if (all == 0) return false;
        int dark = 0, bright = 255;
        for (long n = counts[0]; n * 20 <= all; n += counts[dark]) dark++;
        for (long n = counts[255]; n * 20 <= all; n += counts[bright]) bright--;
        bool wasLight = Light;
        int wasForLight = Need(true), wasForDark = Need(false);
        // a small difference, and an average in between, change nothing: the pill must not flicker
        Light = Light ? sum > 125 * all : sum > 155 * all;
        if (low < 0 || Math.Abs(dark - low) > 8) low = dark;
        if (high < 0 || Math.Abs(bright - high) > 8) high = bright;
        return Light != wasLight || Need(true) != wasForLight || Need(false) != wasForDark;
    }

    // How much shade the text needs, from 0 to 100, in five steps. None where it can be read without: a shade that is
    // not needed only makes a pill look dirty.
    public int Need(bool lightText)
    {
        if (low < 0) return 0;
        int need = lightText ? (high - 80) * 100 / 60 : (185 - low) * 100 / 50;
        return Math.Max(0, Math.Min(100, (need + 24) / 25 * 25));
    }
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

    // How light each point of a line of the screen is, counted by lightness from 0 to 255. Null when it cannot be read.
    internal static int[] Line(int x, int y, int width)
    {
        if (width < 1) return null;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits;
        var head = new Head { Size = 40, Width = width, Height = -1, Planes = 1, BitCount = 32 };
        IntPtr picture = CreateDIBSection(screen, ref head, 0, out bits, IntPtr.Zero, 0), old = SelectObject(memory, picture);
        int[] found = null;
        if (picture != IntPtr.Zero && BitBlt(memory, 0, 0, width, 1, screen, x, y, 0x00CC0020))
        {
            GdiFlush();
            found = new int[256];
            for (int i = 0; i < width; i++) found[Lightness(Marshal.ReadInt32(bits, i * 4))]++;
        }
        SelectObject(memory, old);
        DeleteObject(picture);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        return found;
    }

    internal static int Lightness(int c) { return (114 * (c & 255) + 587 * (c >> 8 & 255) + 299 * (c >> 16 & 255)) / 1000; }

    static int[] pixels = new int[0], across = new int[0], shade = new int[0];

    // Lays a soft shade under everything on this picture that is more solid than "floor". Four bytes for each point,
    // colours already multiplied by their opacity. "need" is how much of it, from 0 to 100: see BarTone.
    public static void Shade(IntPtr bits, int width, int height, float scale, bool lightText, int floor, int need)
    {
        if (need <= 0) return;
        int n = width * height, r = Math.Max(1, (int)Math.Round(1.6f * scale));
        if (bits == IntPtr.Zero || n == 0) return;
        if (pixels.Length < n) { pixels = new int[n]; across = new int[n]; shade = new int[n]; }
        Marshal.Copy(bits, pixels, 0, n);
        // blurred twice, along and down: about as round as a real shadow, and quick
        for (int y = 0; y < height; y++)
        {
            int sum = 0, row = y * width;
            for (int x = -r; x < width; x++)
            {
                if (x + r < width) sum += Solid(pixels[row + x + r], floor);
                if (x - r - 1 >= 0) sum -= Solid(pixels[row + x - r - 1], floor);
                if (x >= 0) across[row + x] = sum;
            }
        }
        int all = (2 * r + 1) * (2 * r + 1), most = lightText ? 120 : 130;
        for (int x = 0; x < width; x++)
        {
            int sum = 0;
            for (int y = -r; y < height; y++)
            {
                if (y + r < height) sum += across[(y + r) * width + x];
                if (y - r - 1 >= 0) sum -= across[(y - r - 1) * width + x];
                if (y >= 0) shade[y * width + x] = sum;
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (shade[i] == 0) continue;
            uint c = (uint)pixels[i];
            int a = (int)(c >> 24), under = Math.Min(most, shade[i] / all * 2) * need / 100 * (255 - a) / 255;
            if (under == 0) continue;
            uint colour = lightText ? 0u : (uint)(under * 0x010101);
            pixels[i] = (int)(c + ((uint)under << 24) + colour);
        }
        Marshal.Copy(pixels, 0, bits, n);
    }

    static int Solid(int pixel, int floor)
    {
        int a = (int)((uint)pixel >> 24);
        return a > floor ? a : 0;
    }
}
