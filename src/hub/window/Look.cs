// The colours of the window: dark or light as Windows is, and one coloured light, that of the pill that is open. Glass.cs
// draws what shines through.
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

    internal static bool? Asked; // by a test, which looks at both
    public static bool IsDark { get { return Asked ?? Number(@"CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) == 0; } }

    // the light behind the glass while no pill is open: that of the settings, and of the list of all pills
    public static readonly Color OfHub = C(0xB9C2FF), OfAll = C(0x8CCBFF);
    static readonly int[] Lamps = { 0x8CCBFF, 0xFFCE85, 0x7CE3BE, 0xFF9E8F, 0xDDB0FF, 0xB9C2FF };

    // each pill has a light of its own; one that names none in its widget.json always gets the same
    public static Color LampOf(string pill, string named)
    {
        int rgb;
        Color c;
        if (named != null && named.Length == 7 && named[0] == '#' && int.TryParse(named.Substring(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out rgb)) c = C(rgb);
        else
        {
            int sum = 0;
            foreach (char letter in pill) sum = (sum * 31 + letter) & 0xFFFFFF;
            c = C(Lamps[sum % Lamps.Length]);
        }
        while (Contrast(c, Slate) < 7) c = Mix(c, Colors.White, 0.1); // a dark one would give no light
        return c;
    }

    // ---- contrast, as the accessibility rules measure it: 3 for shapes, 4.5 for text ----

    static double Light(byte part) { double c = part / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
    static double Light(Color c) { return 0.2126 * Light(c.R) + 0.7152 * Light(c.G) + 0.0722 * Light(c.B); }
    public static double Contrast(Color a, Color b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static Color Mix(Color a, Color b, double part)
    {
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));
    }

    // one see-through colour on another, as one
    public static Color Over(Color top, Color below)
    {
        double t = top.A / 255.0, b = below.A / 255.0 * (1 - t), all = t + b;
        if (all <= 0) return Colors.Transparent;
        return Color.FromArgb((byte)Math.Round(all * 255), (byte)Math.Round((top.R * t + below.R * b) / all), (byte)Math.Round((top.G * t + below.G * b) / all), (byte)Math.Round((top.B * t + below.B * b) / all));
    }

    static Color Thin(Color c, double part) { return Color.FromArgb((byte)Math.Round(255 * part), c.R, c.G, c.B); }

    public static readonly Color Pearl = C(0xF8F6F2), InkBlue = C(0x141A24), Night = C(0x0B1019), Bar = C(0x070B12), Slate = C(0x161B24);

    public static void Put(ResourceDictionary to) { Put(to, IsDark, OfHub); }

    // Ink and pearl, and one light: that of the pill that is open. What stands on glass is see-through itself.
    public static void Put(ResourceDictionary to, bool dark, Color lamp)
    {
        Color ink = dark ? Pearl : Slate, white = Colors.White;
        Set(to, "Page", dark ? C(0x141B27) : C(0xEEF1F5)); // where there is no glass
        Set(to, "Panel", dark ? C(0x1C2532) : C(0xFAFBFC)); // lies over the page: questions, lists that open, hints
        Set(to, "PanelEdge", dark ? Thin(white, 0.2) : Thin(Slate, 0.14));
        // A layer of ink under the glass, or small words could not be read where the light is brightest.
        var under = dark ? Thin(Night, 0.56) : Thin(C(0xF3F5F8), 0.3);
        Set(to, "Glass", Over(Thin(white, dark ? 0.10 : 0.55), under), Over(Thin(white, dark ? 0.04 : 0.36), under));
        // the band of the guide: the light falls in from the left
        var lit = new LinearGradientBrush(new GradientStopCollection { new GradientStop(dark ? Over(Thin(lamp, 0.17), Thin(Night, 0.76)) : Mix(white, lamp, 0.4), 0), new GradientStop(dark ? Over(Thin(white, 0.06), Thin(Night, 0.65)) : Thin(white, 0.69), 0.55) }, new Point(0, 0), new Point(1, 0.3));
        lit.Freeze();
        to["Band"] = lit;
        Set(to, "GlassEdge", Thin(white, dark ? 0.40 : 1), Thin(white, dark ? 0.08 : 0.5), Thin(white, dark ? 0.08 : 0.5), Thin(lamp, 0.55));
        Set(to, "BarGlass", Over(Thin(white, 0.05), Thin(Bar, dark ? 0.68 : 0.94)), Over(Thin(white, 0.03), Thin(Bar, dark ? 0.6 : 0.92)));
        Set(to, "Slot", dark ? Thin(Bar, 0.6) : C(0x161C27)); // under a pill: always dark, its text is white
        var glow = new RadialGradientBrush(Thin(lamp, 0.55), Thin(lamp, 0)) { Center = new Point(0.5, 1.2), GradientOrigin = new Point(0.5, 1.2), RadiusX = 0.75, RadiusY = 0.95 };
        glow.Freeze();
        to["StageGlow"] = glow;
        Set(to, "SlotInk", C(0xC6CCD6)); // words in there
        Set(to, "Raised", dark ? Thin(white, 0.11) : Thin(white, 0.62)); // buttons, and the chosen line of a list
        Set(to, "RaisedEdge", dark ? Thin(white, 0.08) : Thin(Slate, 0.12));
        Set(to, "Well", dark ? Thin(Bar, 0.35) : Thin(Slate, 0.07)); // what is typed or chosen in
        Set(to, "Hover", Thin(ink, dark ? 0.09 : 0.07));
        Set(to, "Pressed", dark ? Thin(Colors.Black, 0.2) : Thin(Colors.Black, 0.14));
        Set(to, "Rule", Thin(ink, dark ? 0.12 : 0.11));
        Set(to, "Edge", Thin(ink, 0.62));
        Set(to, "Ink", ink);
        Set(to, "Muted", dark ? C(0xC6CCD6) : C(0x48505D));
        Set(to, "Warn", dark ? C(0xFFC069) : C(0x7A4700));
        Set(to, "WarnBack", Thin(C(0xFFC069), dark ? 0.14 : 0.3));
        Set(to, "Press", dark ? Pearl : Slate);
        Set(to, "OnPress", dark ? InkBlue : white);
        Set(to, "Accent", lamp);
        Set(to, "OnAccent", C(0x10151D));
        Set(to, "AccentInk", dark ? lamp : Mix(lamp, Slate, 0.56)); // signs and lines in the colour of the light
        Set(to, "AccentBack", Thin(lamp, dark ? 0.15 : 0.3));
        Set(to, "AccentEdge", dark ? Thin(lamp, 0.6) : Mix(lamp, Slate, 0.4));
        Set(to, "Chosen", Thin(lamp, 0.2));
        Set(to, "OnEdge", dark ? lamp : Thin(Slate, 0.62)); // around a switch that is on
    }

    static Color C(int rgb) { return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }

    // several go from the upper left to the lower right
    static void Set(ResourceDictionary to, string name, params Color[] colours)
    {
        Brush brush;
        if (colours.Length == 1) brush = new SolidColorBrush(colours[0]);
        else
        {
            var stops = new GradientStopCollection();
            for (int i = 0; i < colours.Length; i++) stops.Add(new GradientStop(colours[i], i / (colours.Length - 1.0)));
            brush = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 1));
        }
        brush.Freeze();
        to[name] = brush;
    }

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

    static Brush Fill(BitmapSource picture)
    {
        var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom };
        brush.Freeze();
        return brush;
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
    public static bool Moves { get { return AskedMoves ?? SystemParameters.ClientAreaAnimation; } }
    internal static bool? AskedMoves;
}
