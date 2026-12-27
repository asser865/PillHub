// Is each prayer's sign in the middle of its ring on the dock? Draws the real prayer pill for all six times, at every scaling
// that Windows offers, and measures the room left of, right of, above and below the sign. RowsTest does it for the taskbar.
//   SignTest.exe [picture to save]
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;

static class SignTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object o, Type t, string name, object value)
    {
        var f = t.GetField(name, All);
        if (f == null) throw new Exception("no field " + name);
        f.SetValue(o, value);
    }

    static Bitmap Draw(PrayerPill p, int coming, bool soon)
    {
        Set(p, typeof(PrayerPill), "name", "X"); Set(p, typeof(PrayerPill), "time", "1"); Set(p, typeof(PrayerPill), "left", "1m");
        Set(p, typeof(PrayerPill), "coming", coming); Set(p, typeof(PrayerPill), "done", 0f); Set(p, typeof(PrayerPill), "soon", soon);
        Set(p, typeof(DockPill), "onTaskbar", false);
        Set(p, typeof(DockPill), "bar", new Native.RECT { Top = 0, Bottom = Paint.Px(40), Right = 1920 });
        Set(p, typeof(DockPill), "back", Color.FromArgb(1, 0, 0, 0));
        Set(p, typeof(DockPill), "slot", 0);
        typeof(DockPill).GetMethod("Render", All).Invoke(p, null);
        return new Bitmap((Bitmap)typeof(Layer).GetField("bitmap", All).GetValue(p));
    }

    static int Main(string[] args)
    {
        int bad = 0, done = 0;
        double worst = 0;
        using (var sheet = new Bitmap(1500, 520))
        using (var show = Graphics.FromImage(sheet))
        {
            show.Clear(Color.FromArgb(35, 69, 73));
            int down = 6;
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.5f })
            {
                Paint.Rescale(scale);
                int across = 6;
                foreach (bool soon in new[] { true, false })
                    for (int coming = 0; coming < 6; coming++)
                        using (var pill = new Disposable())
                        using (var seen = Draw(pill.Pill, coming, soon))
                        {
                            float size = (float)typeof(PrayerPill).GetField("ring", All).GetValue(pill.Pill);
                            size = Math.Min(size, seen.Height - Paint.Px(6));
                            int first = Math.Max(0, (seen.Height - Paint.Px(28)) / 2); // the ring lies in the round end of the island
                            float middleX = first + size / 2, middleY = seen.Height / 2f, room = size / 2 - 3.2f * scale;
                            double left = 99, right = -99, top = 99, bottom = -99;
                            for (int y = 0; y < seen.Height; y++)
                                for (int x = 0; x < Math.Min(seen.Width, first + size); x++)
                                {
                                    double dx = x + 0.5 - middleX, dy = y + 0.5 - middleY;
                                    int a = seen.GetPixel(x, y).A;
                                    if (dx * dx + dy * dy > room * room || a < 26) continue;
                                    // a point that is only partly covered counts for its part
                                    double part = 1 - Math.Min(1, a / 230.0);
                                    left = Math.Min(left, dx - 0.5 + part); right = Math.Max(right, dx + 0.5 - part);
                                    top = Math.Min(top, dy - 0.5 + part); bottom = Math.Max(bottom, dy + 0.5 - part);
                                }
                            double off = Math.Max(Math.Abs(left + right) / 2, Math.Abs(top + bottom) / 2);
                            worst = Math.Max(worst, off);
                            done++;
                            if (off > 0.5 || right < left)
                            {
                                bad++;
                                Console.WriteLine("FAIL  sign " + coming + " on the dock at " + scale * 100 + "%: " + ((left + right) / 2).ToString("0.00") + " to the right, " + ((top + bottom) / 2).ToString("0.00") + " too low");
                            }
                            if (coming == 0 || coming == 2) { show.DrawImageUnscaled(seen, across, down); across += Paint.Px(95); }
                        }
                down += Paint.Px(40) + 6;
            }
            if (args.Length > 0) sheet.Save(args[0], ImageFormat.Png);
        }
        Console.WriteLine("      the sign that is farthest off the middle: " + worst.ToString("0.00") + " of a point");
        Console.WriteLine(bad == 0 ? "Signs: " + done + " checks passed" : "Signs: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }

    sealed class Disposable : IDisposable { public readonly PrayerPill Pill = new PrayerPill(); public void Dispose() { } }
}
