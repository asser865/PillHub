// The colours of the window. They come from the desktop it stands on: dark or light as Windows is, with its accent colour
// and its wallpaper, so that the hub looks like a part of the taskbar it is about.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

static class Look
{
    static int Number(string key, string name, int usual)
    {
        object found = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\" + key, name, null);
        return found is int ? (int)found : usual;
    }

    public static bool IsDark { get { return Number(@"CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) == 0; } }

    public static Color Accent
    {
        get
        {
            int bgr = Number("DWM", "AccentColor", unchecked((int)0xFFED8C33)); // red is the lowest byte
            return Color.FromRgb((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
        }
    }

    // ---- contrast, as the accessibility rules measure it: 3 for shapes, 4.5 for text ----

    static double Light(byte part) { double c = part / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
    static double Light(Color c) { return 0.2126 * Light(c.R) + 0.7152 * Light(c.G) + 0.0722 * Light(c.B); }
    public static double Contrast(Color a, Color b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static Color Mix(Color a, Color b, double part)
    {
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));
    }

    // any accent colour is allowed in Windows, also one that could not be seen on this page: it is moved until it can
    public static Color Visible(Color accent, Color page, bool dark)
    {
        for (double part = 0; part < 1; part += 0.05)
        {
            var c = Mix(accent, dark ? Colors.White : Colors.Black, part);
            if (Contrast(c, page) >= 3.2) return c;
        }
        return dark ? Colors.White : Colors.Black;
    }

    const double Breath = 0.03;

    public static void Put(ResourceDictionary to) { Put(to, IsDark, Accent); }

    public static void Put(ResourceDictionary to, bool dark, Color accent)
    {
        // every grey has a little of the accent in it, so that the window belongs to this desktop
        Color own = accent, page = Mix(dark ? C(0x272A2F) : C(0xF8F9FA), own, Breath), panel = dark ? Mix(C(0x31353B), own, Breath) : Colors.White;
        accent = Visible(accent, dark ? panel : page, dark);
        var black = C(0x101114);
        Set(to, "Page", page);
        Set(to, "Slot", dark ? Color.FromArgb(0x5C, 0, 0, 0) : C(0x24262B)); // under a pill: always dark, its text is white
        Set(to, "SlotInk", C(0xC9CCD2)); // words in there
        Set(to, "Panel", panel); // under notices and questions
        Set(to, "PanelEdge", dark ? panel : Mix(C(0xE2E4E9), own, Breath));
        Set(to, "Raised", Mix(dark ? C(0x3A3E45) : C(0xE6E8ED), own, Breath)); // buttons and fields
        Set(to, "Tile", dark ? Mix(C(0x585D66), own, Breath) : Colors.White); // the chosen one of several
        Set(to, "Selected", Mix(dark ? C(0x4A4F57) : C(0xDADDE3), own, Breath));
        Set(to, "Hover", dark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        Set(to, "Pressed", dark ? Color.FromArgb(50, 0, 0, 0) : Color.FromArgb(36, 0, 0, 0));
        Set(to, "Rule", Mix(dark ? C(0x3D4148) : C(0xE2E4E9), own, Breath));
        Set(to, "Edge", dark ? C(0x8C9099) : C(0x7F838B));
        Set(to, "Ink", dark ? C(0xF2F3F5) : C(0x17181B));
        Set(to, "Muted", dark ? C(0xB6BAC2) : C(0x565A63));
        Set(to, "Warn", dark ? C(0xFFB52E) : C(0x8F5400));
        Set(to, "Accent", accent);
        Set(to, "OnAccent", Contrast(accent, black) >= Contrast(accent, Colors.White) ? black : Colors.White);
    }

    static Color C(int rgb) { return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }

    static void Set(ResourceDictionary to, string name, Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        to[name] = brush;
    }

    // The copy of the wallpaper that Windows itself shows, no larger than needed. Null without one.
    public static Brush Wallpaper()
    {
        var picture = ReadWallpaper(1200);
        return picture == null ? null : Fill(picture);
    }

    // The same, soft as behind glass, or the plain colour of the desktop. It is read as a very small picture, so it takes
    // almost no memory.
    public static Brush Desk()
    {
        var picture = ReadWallpaper(160);
        return picture == null ? (Brush)SystemColors.DesktopBrush : Fill(Soften(picture, 5));
    }

    static Brush Fill(BitmapSource picture)
    {
        var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom };
        brush.Freeze();
        return brush;
    }

    // each point becomes the middle of those around it, twice in each direction
    static BitmapSource Soften(BitmapSource picture, int reach)
    {
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        int w = plain.PixelWidth, h = plain.PixelHeight;
        byte[] from = new byte[w * h * 4], to = new byte[w * h * 4];
        plain.CopyPixels(from, w * 4, 0);
        for (int pass = 0; pass < 4; pass++)
        {
            bool across = pass % 2 == 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int part = 0; part < 3; part++)
                    {
                        int sum = 0;
                        for (int d = -reach; d <= reach; d++)
                        {
                            int sx = across ? Math.Max(0, Math.Min(w - 1, x + d)) : x, sy = across ? y : Math.Max(0, Math.Min(h - 1, y + d));
                            sum += from[(sy * w + sx) * 4 + part];
                        }
                        to[(y * w + x) * 4 + part] = (byte)(sum / (2 * reach + 1));
                    }
            var other = from; from = to; to = other;
        }
        var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, from, w * 4);
        soft.Freeze();
        return soft;
    }

    static BitmapSource ReadWallpaper(int width)
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        try
        {
            var chosen = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
            if (string.IsNullOrEmpty(chosen) || !File.Exists(file)) return null; // a plain colour
            var picture = new BitmapImage();
            using (var stream = new MemoryStream(File.ReadAllBytes(file)))
            {
                picture.BeginInit();
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.DecodePixelWidth = width;
                picture.StreamSource = stream;
                picture.EndInit();
            }
            picture.Freeze();
            return picture;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (FileFormatException) { return null; }
        catch (ArgumentException) { return null; }
    }

    // Windows can be told to show no animations
    public static bool Moves { get { return SystemParameters.ClientAreaAnimation; } }
}
