// The scaling of the screen changes while a pill runs, as it does with Remote Desktop: the pill must get the new size.
// Nothing is shown or moved. The real taskbar is only measured, and the scaling is pretended. Built once for each kind.
using System;
using System.Reflection;
using System.Runtime.InteropServices;

static class ScalingTest
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static int Main()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4)); // as the manifests of the pills say
#if PHONE
        const string Name = "PhoneSend";
        var find = typeof(PhoneSend.WindowsTaskbar);
        const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var bar = PhoneSend.WindowsTaskbar.Find();
        True(bar != null, "the taskbar is found");
        int made = bar.Height;
        // The taskbar has another height a moment later, and the pill is placed before it looks again.
        var field = find.GetField("box", All);
        object box = field.GetValue(bar);
        var bottom = box.GetType().GetField("Bottom", All);
        bottom.SetValue(box, (int)bottom.GetValue(box) - 12);
        field.SetValue(bar, box);
        True(bar.Height == made, "a bar keeps the height that the pill was drawn for, or nobody sees that it is outdated: " + made + " became " + bar.Height);
#else
#if KIT
        const string Name = "Kit";
        Func<float> follow = delegate { PillNative.Follow(); return PillNative.Px(100) / 100f; };
#else
        const string Name = "PulsePill";
        Func<float> follow = delegate
        {
            BarMap map;
            int w = Placement.Locate(3, false, out map).W;
            if (map == null || map.IsDock) return w / 163.9f;
            float should = BarApi.ScaleNow(); // on the taskbar the letters decide how wide it is
            return w == Design.WideOnBar(3, BarRows.Of(BarMap.HeightOn(map.Bar.Height, should), should)) ? should : 0;
        };
#endif
        float real = follow();
        True(Math.Abs(real - BarApi.ScaleNow()) < .01, "it has the size for this screen: " + real + " of " + BarApi.ScaleNow());
        foreach (uint dpi in new uint[] { 96, 120, 144, 192, 96 })
        {
            BarApi.DpiOf = delegate { return dpi; };
            float now = follow();
            True(Math.Abs(now - dpi / 96f) < .01, "at " + dpi * 100 / 96 + "% it is drawn for " + now * 100 + "%");
        }
#endif
        Console.WriteLine(bad == 0 ? "Scaling, " + Name + ": " + done + " checks passed" : "Scaling, " + Name + ": " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
