using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Drawing.Text;
namespace PhoneSend
{
    static class PreviewTool
    {
        static void Main(string[] a)
        {
            using (var painter = new PillPainter(2, 72, false, false))
            using (var b = new Bitmap(painter.Width, 72, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var f = new PillPainter.Frame { Mood = PillMood.Ready, OldMood = PillMood.Ready, First = "Phone", Second = "Ready", OldFirst = "", OldSecond = "", Change = 1, Progress = -1, Ink = Color.White };
                painter.Draw(g, f);
                b.Save(a[0] + "\\preview.png", ImageFormat.Png);
            }
        }
    }
}
