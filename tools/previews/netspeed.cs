// Draws the two pills of NetSpeedPill with sample values into PNG files, without putting anything on the screen:
// as they look on the taskbar, or with "dock" as they look on the dock of Rusty Files (clear, and solid as while a window is maximized).
using System; using System.Drawing; using System.Drawing.Imaging; using System.Reflection;
static class PreviewTool
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object o, Type t, string name, object value) { var f = t.GetField(name, All); if (f != null) f.SetValue(o, value); }
    static void Shoot(DockPill pill, string file, string back)
    {
        Set(pill, typeof(DockPill), "onTaskbar", back == null);
        Set(pill, typeof(DockPill), "onBar", back == null);
        Set(pill, typeof(DockPill), "bar", new Native.RECT { Top = 0, Bottom = back == null ? 160 : 80, Right = 3840 });
        if (back == "solid") Set(pill, typeof(DockPill), "back", Paint.Surface);
        typeof(DockPill).GetMethod("Render", All).Invoke(pill, null);
        ((Bitmap)typeof(Layer).GetField("bitmap", All).GetValue(pill)).Save(file, ImageFormat.Png);
    }
    static NetPill Speed()
    {
        var net = new NetPill();
        Set(net, typeof(NetPill), "up", "\u2191 2.41 Mb/s"); Set(net, typeof(NetPill), "down", "\u2193 38.6 Mb/s");
        Set(net, typeof(NetPill), "label", "Wi-Fi today"); Set(net, typeof(NetPill), "total", "4.20 GB");
        Set(net, typeof(NetPill), "today", 4200L); Set(net, typeof(NetPill), "todayUp", 700L);
        return net;
    }
    static PrayerPill Prayer()
    {
        var p = new PrayerPill();
        Set(p, typeof(PrayerPill), "name", "Asr"); Set(p, typeof(PrayerPill), "time", "2:47 PM"); Set(p, typeof(PrayerPill), "left", "1h 12m");
        Set(p, typeof(PrayerPill), "coming", 3); Set(p, typeof(PrayerPill), "done", 0.6f);
        return p;
    }
    static void Main(string[] a)
    {
        Paint.Rescale(a.Length > 1 ? 2 : 4); // large enough for the stage of the hub's window
        if (a.Length > 1)
        {
            foreach (var back in new[] { "clear", "solid" })
            {
                Shoot(Speed(), a[0] + "\\netspeed-" + back + ".png", back);
                Shoot(Prayer(), a[0] + "\\prayer-" + back + ".png", back);
            }
            return;
        }
        Shoot(Speed(), a[0] + "\\preview-speed.png", null);
        Shoot(Prayer(), a[0] + "\\preview-prayer.png", null);
    }
}
