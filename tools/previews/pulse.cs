// Draws PulsePill into PNG files: as it looks on the taskbar, or with "dock" on the dock of Rusty Files.
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Drawing.Text; using System.Reflection;
static class PreviewTool
{
    static void Shoot(string file, int width, int height, bool bar, bool glass)
    {
        using (var b = new Bitmap(width * 2, height * 2, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var s = new Sample(); s.Readings[0] = 12; s.Readings[1] = 54; s.Readings[2] = 8;
            var draw = typeof(Design).GetMethod("Pill");
            // before version 1.3 the pill always showed all three
            object[] with = draw.GetParameters()[1].ParameterType == typeof(int[]) ? new object[] { s, new[] { 0, 1, 2 }, (float)width, (float)height, bar, false, glass, false } : new object[] { s, (float)width, (float)height, bar, false, glass, false };
            draw.Invoke(new Design(g), with);
            b.Save(file, ImageFormat.Png);
        }
    }
    static void Main(string[] a)
    {
        Paint.Scale = 2;
        if (a.Length == 1) { Shoot(a[0] + "\\preview.png", 148, 40, true, false); return; }
        Shoot(a[0] + "\\pulse-clear.png", 164, 43, false, true);
        Shoot(a[0] + "\\pulse-solid.png", 164, 43, false, false);
    }
}
