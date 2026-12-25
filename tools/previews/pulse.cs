using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Drawing.Text;
static class PreviewTool
{
    static void Main(string[] a)
    {
        Paint.Scale = 2;
        using (var b = new Bitmap(296, 80, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var s = new Sample(); s.Readings[0] = 12; s.Readings[1] = 54; s.Readings[2] = 8;
            new Design(g).Pill(s, 148, 40, true, false, false, false);
            b.Save(a[0] + "\\preview.png", ImageFormat.Png);
        }
    }
}
