// Draws the two pills of NetSpeedPill with sample values into PNG files, without putting anything on the screen.
using System; using System.Drawing; using System.Drawing.Imaging; using System.Reflection;
static class PreviewTool
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object o, Type t, string name, object value) { t.GetField(name, All).SetValue(o, value); }
    static void Shoot(DockPill pill, string file)
    {
        Set(pill, typeof(DockPill), "onTaskbar", true);
        Set(pill, typeof(DockPill), "onBar", true);
        Set(pill, typeof(DockPill), "bar", new Native.RECT { Top = 0, Bottom = 80, Right = 3840 });
        typeof(DockPill).GetMethod("Render", All).Invoke(pill, null);
        ((Bitmap)typeof(Layer).GetField("bitmap", All).GetValue(pill)).Save(file, ImageFormat.Png);
    }
    static void Main(string[] a)
    {
        Paint.Rescale(2);
        var net = new NetPill();
        Set(net, typeof(NetPill), "up", "\u2191 2.41 Mb/s"); Set(net, typeof(NetPill), "down", "\u2193 38.6 Mb/s");
        Set(net, typeof(NetPill), "label", "Wi-Fi today"); Set(net, typeof(NetPill), "total", "4.20 GB");
        Set(net, typeof(NetPill), "today", 4200L); Set(net, typeof(NetPill), "todayUp", 700L);
        Shoot(net, a[0] + "\\preview-speed.png");
        var p = new PrayerPill();
        Set(p, typeof(PrayerPill), "name", "Asr"); Set(p, typeof(PrayerPill), "time", "2:47 PM"); Set(p, typeof(PrayerPill), "left", "1h 12m");
        Set(p, typeof(PrayerPill), "coming", 3); Set(p, typeof(PrayerPill), "done", 0.6f);
        Shoot(p, a[0] + "\\preview-prayer.png");
    }
}
