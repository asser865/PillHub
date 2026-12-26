// Can the text of a pill be read on a taskbar that is see-through? Draws it as the pills do, lays it over backgrounds
// from black to white and over a busy picture, and measures the contrast between the letters and what is right around them.
//   Readable.exe [picture to save]
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

static class Readable
{
    const int W = 190, H = 48;
    static double Lin(double v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
    static double Light(double r, double g, double b) { return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b); }

    static Bitmap Pill(bool lightText, int need)
    {
        var b = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        using (var big = new Font("Segoe UI Semibold", 17, GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", 14, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(lightText ? Color.White : Color.FromArgb(17, 18, 22)))
        {
            g.Clear(Color.FromArgb(1, 1, 1, 1)); // what a pill lays down to be clickable
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString("Asr 2:47 PM", big, ink, 6, 2);
            g.DrawString("in 1h 12m left", small, ink, 6, 24);
        }
        if (need > 0)
        {
            var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            BarLook.Shade(d.Scan0, W, H, 1.25f, lightText, 12, need);
            b.UnlockBits(d);
        }
        return b;
    }

    // what a pill finds out about a bar like this
    static BarTone Behind(Bitmap back)
    {
        var counts = new int[256];
        for (int x = 0; x < W; x++) counts[BarLook.Lightness(back.GetPixel(x, 1).ToArgb())]++;
        var tone = new BarTone();
        tone.Take(counts);
        return tone;
    }

    // the worst contrast in any part of the text, 24 points wide
    static double Contrast(Bitmap back, bool lightText, int need, Graphics show, int x, int y)
    {
        using (var pill = Pill(lightText, 0)) // where the letters are
        using (var seen = new Bitmap(W, H, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(seen))
            using (var over = Pill(lightText, need)) { g.DrawImageUnscaled(back, 0, 0); g.DrawImageUnscaled(over, 0, 0); }
            if (show != null) show.DrawImageUnscaled(seen, x, y);
            double worst = 99;
            for (int part = 0; part < W / 24; part++)
            {
                double ink = 0, near = 0; int inks = 0, nears = 0;
                for (int px = part * 24; px < part * 24 + 24; px++)
                    for (int py = 0; py < H; py++)
                    {
                        int a = pill.GetPixel(px, py).A;
                        var c = seen.GetPixel(px, py);
                        double l = Light(c.R, c.G, c.B);
                        if (a > 230) { ink += l; inks++; continue; }
                        if (a > 40) continue; // the soft edge of a letter
                        bool beside = false;
                        for (int i = -2; i <= 2 && !beside; i++) for (int j = -2; j <= 2; j++)
                            if (px + i >= 0 && px + i < W && py + j >= 0 && py + j < H && pill.GetPixel(px + i, py + j).A > 230) { beside = true; break; }
                        if (beside) { near += l; nears++; }
                    }
                if (inks < 12 || nears < 12) continue;
                ink /= inks; near /= nears;
                worst = Math.Min(worst, (Math.Max(ink, near) + 0.05) / (Math.Min(ink, near) + 0.05));
            }
            return worst;
        }
    }

    static int Main(string[] args)
    {
        int bad = 0, done = 0;
        using (var sheet = new Bitmap(W * 4, H * 3))
        using (var show = Graphics.FromImage(sheet))
        {
            double least = 99, plain = 99;
            for (int level = 0; level <= 255; level += 5)
                foreach (bool lightText in new[] { true, false })
                {
                    // white letters stay up to 155, dark ones down to 125 (see BarTone)
                    if (lightText ? level > 155 : level < 125) continue;
                    using (var back = new Bitmap(W, H))
                    {
                        using (var g = Graphics.FromImage(back)) g.Clear(Color.FromArgb(level, level, level));
                        int need = Behind(back).Need(lightText);
                        // a shade that nobody needs makes the letters look dirty
                        if ((lightText ? level <= 80 : level >= 185) && need > 0) { bad++; Console.WriteLine("FAIL  a shade at grey " + level + " where none is needed"); }
                        int at = level == 0 ? 0 : level == 75 ? 1 : level == 155 && lightText ? 2 : level == 255 ? 3 : -1;
                        double c = Contrast(back, lightText, need, at < 0 ? null : show, Math.Max(0, at) * W, 0);
                        if (at >= 0) Contrast(back, lightText, 0, show, at * W, H);
                        least = Math.Min(least, c);
                        plain = Math.Min(plain, Contrast(back, lightText, 0, null, 0, 0));
                        done++;
                        if (c < 4.5) { bad++; Console.WriteLine("FAIL  only " + c.ToString("0.0") + " at grey " + level + (lightText ? ", light text" : ", dark text")); }
                    }
                }
            Console.WriteLine("      even backgrounds: at least " + least.ToString("0.0") + " to 1 (without the shade " + plain.ToString("0.0") + ")");
            // a wallpaper with bright and dark spots
            for (int seed = 0; seed < 4; seed++)
                using (var back = new Bitmap(W, H))
                {
                    var random = new Random(seed);
                    using (var g = Graphics.FromImage(back))
                    {
                        g.Clear(Color.FromArgb(70, 90, 110));
                        for (int i = 0; i < 40; i++)
                            using (var b = new SolidBrush(Color.FromArgb(random.Next(60, 200), random.Next(210), random.Next(210), random.Next(210)))) g.FillEllipse(b, random.Next(-20, W), random.Next(-20, H), random.Next(10, 60), random.Next(10, 50));
                    }
                    var behind = Behind(back);
                    double found = Contrast(back, !behind.Light, behind.Need(!behind.Light), show, seed * W, H * 2);
                    done++;
                    Console.WriteLine("      busy picture " + (seed + 1) + ": at least " + found.ToString("0.0") + " to 1");
                    if (found < 3) { bad++; Console.WriteLine("FAIL  hard to read on it"); }
                }
            if (args.Length > 0) sheet.Save(args[0], ImageFormat.Png);
        }
        Console.WriteLine(bad == 0 ? "Readable: " + done + " checks passed" : "Readable: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
