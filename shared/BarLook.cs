// What keeps a pill readable on any taskbar, also one that is see-through: whether its text has to be dark or light,
// and a soft shade behind the text. On an ordinary taskbar the shade has the bar's own colour and is not seen.
using System;
using System.Drawing;
using System.Runtime.InteropServices;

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

    // Is the bar light where the pill lies? Read from the line just above the pill, so it follows the Windows theme, the
    // accent colour and whatever shows through. "before" is the last answer: a colour in between does not change it.
    public static bool IsLight(Rectangle bar, int x, int width, bool before)
    {
        int count = Math.Min(width, bar.Right - x);
        if (count < 1) return before;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits;
        var head = new Head { Size = 40, Width = count, Height = -1, Planes = 1, BitCount = 32 };
        IntPtr picture = CreateDIBSection(screen, ref head, 0, out bits, IntPtr.Zero, 0), old = SelectObject(memory, picture);
        bool done = picture != IntPtr.Zero && BitBlt(memory, 0, 0, count, 1, screen, x, bar.Top + 1, 0x00CC0020);
        double sum = 0;
        if (done)
        {
            GdiFlush();
            for (int i = 0; i < count; i++)
            {
                int c = Marshal.ReadInt32(bits, i * 4);
                sum += 0.114 * (c & 255) + 0.587 * (c >> 8 & 255) + 0.299 * (c >> 16 & 255);
            }
        }
        SelectObject(memory, old);
        DeleteObject(picture);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        if (!done) return before;
        double light = sum / count;
        return before ? light > 125 : light > 155;
    }

    static int[] pixels = new int[0], across = new int[0], shade = new int[0];

    // Lays a soft shade under everything on this picture that is more solid than "floor". Four bytes for each point,
    // colours already multiplied by their opacity.
    public static void Shade(IntPtr bits, int width, int height, float scale, bool lightText, int floor)
    {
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
            int a = (int)(c >> 24), under = Math.Min(most, shade[i] / all * 2) * (255 - a) / 255;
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
