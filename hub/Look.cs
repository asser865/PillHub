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

    static Color Accent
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

    public static void Put(ResourceDictionary to) { Put(to, IsDark, Accent); }

    public static void Put(ResourceDictionary to, bool dark, Color accent)
    {
        Color page = dark ? C(0x1E1F22) : C(0xFAFAFB);
        accent = Visible(accent, page, dark);
        var black = C(0x101114);
        Set(to, "Page", page);
        Set(to, "Side", dark ? C(0x17181A) : C(0xEEEFF2));
        Set(to, "Raised", dark ? C(0x2F3136) : C(0xE3E5EA));
        Set(to, "Selected", dark ? C(0x2F3136) : C(0xDADDE3));
        Set(to, "Hover", dark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        Set(to, "Pressed", dark ? Color.FromArgb(50, 0, 0, 0) : Color.FromArgb(36, 0, 0, 0));
        Set(to, "Rule", dark ? C(0x34363B) : C(0xDCDEE3));
        Set(to, "Edge", dark ? C(0x80848C) : C(0x7F838B));
        Set(to, "Ink", dark ? C(0xF1F2F4) : C(0x191A1D));
        Set(to, "Muted", dark ? C(0xADB0B8) : C(0x575A62));
        Set(to, "Warn", dark ? C(0xFFB52E) : C(0x9A5B00));
        Set(to, "Accent", accent);
        Set(to, "OnAccent", Contrast(accent, black) >= Contrast(accent, Colors.White) ? black : Colors.White);
        Set(to, "Bright", Visible(accent, Colors.Black, true)); // on the picture of the taskbar, which is always dark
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
                picture.DecodePixelWidth = 960;
                picture.StreamSource = stream;
                picture.EndInit();
            }
            picture.Freeze();
            var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom };
            brush.Freeze();
            return brush;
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
