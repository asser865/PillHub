// Draws the PhoneSend pill into PNG files: as it looks on the taskbar, or with "dock" on the dock of Rusty Files.
using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Drawing.Text;
namespace PhoneSend
{
    static class PreviewTool
    {
        static void Shoot(string file, float scale, int height, bool dock, Color back)
        {
            using (var painter = new PillPainter(scale, height, false, dock))
            using (var b = new Bitmap(painter.Width, height, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var f = new PillPainter.Frame { Mood = PillMood.Ready, OldMood = PillMood.Ready, First = "Phone", Second = "Ready", OldFirst = "", OldSecond = "", Change = 1, Progress = -1, Ink = Color.White, Back = back };
                painter.Draw(g, f);
                b.Save(file, ImageFormat.Png);
            }
        }
        static void Main(string[] a)
        {
            if (a.Length == 1) { Shoot(a[0] + "\\preview.png", 4, 144, false, Color.Empty); return; }
            Shoot(a[0] + "\\phonesend-clear.png", 2, 86, true, Color.FromArgb(72, 7, 7, 9));
            Shoot(a[0] + "\\phonesend-solid.png", 2, 86, true, Color.FromArgb(28, 28, 30));
        }
    }
}
