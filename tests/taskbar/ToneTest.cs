// Does the text of the pills keep its colour while windows are maximized, minimized and restored, and does the plate under
// it come and go with the bar? Four made-up pills look at a made-up bar, each at moments of its own, with a clock that the
// test turns.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

static class ToneTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string kind, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int what, int value);
    [DllImport("user32.dll")] static extern void NotifyWinEvent(uint what, IntPtr window, int thing, int child);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Letter letter, IntPtr window, uint from, uint to, uint how);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Letter letter);
    [StructLayout(LayoutKind.Sequential)] struct Letter { public IntPtr Window; public uint What; public IntPtr W, L; public uint Time; public int X, Y; }

    static void Pump(Func<bool> until, int most)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Letter letter;
        while (clock.ElapsedMilliseconds < most && !until())
        {
            while (PeekMessage(out letter, IntPtr.Zero, 0, 0, 1)) DispatchMessage(ref letter);
            System.Threading.Thread.Sleep(2);
        }
    }

    // Maximizing the window in front makes no notice of its own. A window that is never shown only says it is maximized.
    static void Maximized()
    {
        IntPtr front = CreateWindowEx(0, "Static", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        BarWatch.Front = delegate { return front; };
        int looked = 0;
        using (new BarWatch(delegate { }, new BarTone(), delegate { looked++; return IntPtr.Zero; }, delegate { }))
        {
            Pump(delegate { return looked == 2; }, 3000);
            NotifyWinEvent(0x800B, front, 0, 0);
            Pump(delegate { return looked > 2; }, 300);
            Check(looked == 2, "a window that only moves is no reason to look at the bar");
            foreach (int style in new[] { 0x01000000, 0 })
            {
                looked = 0;
                SetWindowLong(front, -16, style);
                NotifyWinEvent(0x800B, front, 0, 0);
                Pump(delegate { return looked > 0; }, 250);
                Check(looked == 1, "a window that is " + (style == 0 ? "restored" : "maximized") + " is noticed at once");
                Pump(delegate { return looked > 1; }, 400);
                Check(looked == 2, "and looked at a second time soon");
                Pump(delegate { return looked > 3; }, 2500);
            }
        }
        DestroyWindow(front);
    }

    static int bad, done;
    static void Check(bool ok, string what) { done++; if (!ok) { bad++; Console.WriteLine("FAIL  " + what); } }

    const int Wide = 1920;
    static readonly Rectangle bar = new Rectangle(0, 1040, Wide, 40);
    static int time;
    static byte[] shown = new byte[Wide];
    static IntPtr tray; // a window that only gets messages stands in for the taskbar

    sealed class One
    {
        public readonly BarTone Tone = new BarTone();
        public Rectangle Box;
        public int Next, Drawn, Turned;
        public void Look()
        {
            bool light = Tone.Light;
            if (Tone.Read(tray, bar, Box, delegate { foreach (var p in pills) p.Next = time; })) Drawn++;
            if (Tone.Light != light) Turned++;
            Next = time + Tone.Pause;
        }
    }
    static List<One> pills;

    static void Fill(int from, int to, int light) { for (int x = from; x < to; x++) shown[x] = (byte)light; }
    static void Start(int light)
    {
        if (tray != IntPtr.Zero) DestroyWindow(tray);
        tray = CreateWindowEx(0, "Static", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Fill(0, Wide, light);
        pills = new List<One>();
        foreach (int x in new[] { 104, 300, 1231, 1365 }) pills.Add(new One { Box = new Rectangle(x, 1042, 130, 36), Next = time + pills.Count * 230 });
        Run(2000);
        foreach (var p in pills) p.Turned = p.Drawn = 0;
    }
    // a window has changed: all look soon, as BarWatch has them do
    static void Event() { foreach (var p in pills) { p.Next = time + 120; p.Tone.Stir(); } }
    static void Run(int ms)
    {
        for (int end = time + ms; time < end; time += 10)
            foreach (var p in pills) if (time >= p.Next) p.Look();
    }
    static bool All(bool light) { return pills.TrueForAll(delegate(One p) { return p.Tone.Light == light; }); }
    static bool Plates(bool there) { return pills.TrueForAll(delegate(One p) { return p.Tone.Need(!p.Tone.Light) > 0 == there; }); }
    static int Turns() { int n = 0; foreach (var p in pills) n += p.Turned; return n; }
    static int Drawn() { int n = 0; foreach (var p in pills) n += p.Drawn; return n; }

    static int Main()
    {
        Maximized();
        bool light = false; // what Windows is set to
        BarTone.Theme = delegate { return light; };
        BarTone.Look = delegate(int x, int y, int width) { return shown == null ? null : (byte[])shown.Clone(); };

        var style = new BarStyle();
        style.Read("weight=3");
        style.Read("size=2");
        Check(style.Back == "clear" && style.Size == 2 && style.Second(Color.White).A == 255, "old files start clear with a solid second line");
        foreach (var mode in new[] { "clear", "auto", "dark", "light" })
        {
            style.Read("back=" + mode);
            foreach (bool windows in new[] { true, false })
            {
                light = windows;
                var tone = new BarTone();
                Fill(0, Wide, windows ? 0 : 255);
                tone.Read(new IntPtr(1), bar, bar, null);
                bool onLight = mode == "light" || mode != "dark" && windows;
                Check(style.Ink(windows) == BarInk.Text(onLight), mode + " ink");
                Check(style.Opacity(tone) == (mode == "clear" ? 0 : onLight ? 63 : 57), mode + " plate");
                style.Read("colour=5941759");
                Check((style.Ink(windows).ToArgb() & 0xFFFFFF) == 5941759, "chosen colour stays on " + mode);
                style.Read("colour=");
            }
        }
        Check(style.Contrast == 0 && style.Outline == 0, "both controls start off");
        style.Read("outline=150"); style.Read("contrast=-10");
        Check(style.Contrast == 0 && style.Outline == 100, "opacity stays in range");
        style.Read("contrast=15"); style.Read("outline=30");
        Check(style.Opacity(new BarTone()) == 63, "contrast and outline leave the plate as it is");
        var saved = new List<string>();
        style.Read("letters=3"); style.Read("colour=0"); style.Write(saved);
        var restored = new BarStyle();
        foreach (var line in saved) restored.Read(line);
        Check(restored.Back == "light" && restored.Size == 2 && restored.Weight == 3 && restored.Colour.ToArgb() == Color.Black.ToArgb(), "four settings survive a save");
        Check(restored.Contrast == 15 && restored.Outline == 30, "contrast and outline survive a save");
        var fixedTone = new BarTone { Sample = false };
        var read = BarTone.Look;
        int requests = 0;
        BarTone.Look = delegate { requests++; return null; };
        fixedTone.Read(new IntPtr(1), bar, bar, null);
        Check(requests == 0, "a fixed background never asks for bar pixels");
        fixedTone.Sample = true;
        fixedTone.Read(new IntPtr(1), bar, bar, null);
        Check(requests == 1, "automatic resumes sampling");
        BarTone.Look = read;
        light = false;
        Start(60);
        Check(All(false) && Plates(false), "light text without a plate on a dark bar");
        // a white window shrinks into the see-through bar
        for (int again = 0; again < 6; again++)
        {
            Event();
            Fill(0, Wide, 250); Run(260);
            Fill(0, Wide, 60); Run(700 + again * 130);
        }
        Check(Drawn() == 0, "a white window that shrinks into the bar six times changes nothing: " + Drawn());
        // the user's own bar: 43 while a window is maximized, 161 when it is minimized
        Start(43);
        for (int again = 0; again < 5; again++)
        {
            Event();
            Fill(0, Wide, 161); Run(700);
            Check(Plates(true), "0.7 seconds after the bar has become light, all have a plate");
            Event();
            Fill(0, Wide, 43); Run(700);
            Check(Plates(false), "and 0.7 seconds after it has become dark, none has");
        }
        Check(Turns() == 0 && All(false), "the text never changed its colour: " + Turns());
        Check(Drawn() == 40, "each pill was drawn once for each change, not more: " + Drawn());
        for (int level = 0; level <= 255; level += 5)
        {
            Fill(0, Wide, level); Event(); Run(1000);
            int seen = 255 - pills[0].Tone.Need(true) * 255 / 100; // what is left of the bar under a black plate, of 255
            Check(All(false) && level * seen / 255 <= 118, "behind light text a bar of " + level + " comes to 110, about: " + level * seen / 255);
            int need = pills[0].Tone.Need(false), behind = level + (255 - level) * need / 100;
            Check(behind >= 152, "behind dark text a bar of " + level + " comes to 160, about: " + behind);
            // the user: "it doesnt look clear at all", with a plate of 50 on their bar of 161
            if (level == 160) Check(pills[0].Tone.Need(true) >= 28 && pills[0].Tone.Need(true) <= 33, "two thirds of the bar shine through the plate: " + pills[0].Tone.Need(true));
        }

        // Windows itself is set to light, or back to dark
        Start(60);
        light = true; Run(1600);
        Check(All(true) && Plates(true), "when Windows is set to light all text is dark within 1.6 seconds, on a light plate");
        Fill(0, Wide, 230); Run(3600);
        Check(All(true) && Plates(false), "and without a plate on a bar that is light");
        light = false;
        int apart = 0;
        for (int i = 0; i < 400; i++) { Run(10); if (!All(true) && !All(false)) apart++; }
        Check(All(false) && apart <= 1, "and all pills change in the same moment: " + apart * 10 + " ms apart");

        // a reading costs a millisecond of the processor, so a bar that stays the same is looked at less and less
        Start(60);
        Run(15000);
        int looked = 0;
        BarTone.Look = delegate(int x, int y, int width) { looked++; return shown == null ? null : (byte[])shown.Clone(); };
        Run(60000);
        Check(looked <= 84, "in a quiet minute each of four pills looks at most 21 times, together " + looked);
        Fill(0, Wide, 230); Run(3600);
        Check(Plates(true), "after a quiet minute another wallpaper still counts within 3.6 seconds");
        looked = 0;
        Run(5000);
        Check(looked >= 16, "and then they look every second again: " + looked);
        Run(60000);
        Event();
        Fill(0, Wide, 40); Run(1000);
        Check(Plates(false), "after a quiet minute a change of a window still counts within a second");

        // half of the bar is light: a plate where it is needed
        Start(60);
        Fill(0, 960, 200); Run(3000);
        Check(All(false), "on a bar with two halves all have the same text colour");
        Check(pills[0].Tone.Need(true) == 45 && pills[3].Tone.Need(true) == 0, "with a plate only where it is light: " + pills[0].Tone.Need(true) + ", " + pills[3].Tone.Need(true));
        int drawn = pills[0].Drawn;
        Run(20000);
        Check(pills[0].Drawn == drawn, "nothing is drawn again while nothing changes");
        // a wallpaper that moves a little
        Start(161);
        var random = new Random(4);
        for (int i = 0; i < 200; i++) { Fill(0, Wide, random.Next(154, 169)); Run(300); }
        Check(Drawn() == 0 && Turns() == 0, "a bar that changes only a little is never drawn again: " + Drawn());
        // the screen cannot be read while it is locked
        var kept = shown; shown = null;
        Run(5000);
        Check(All(false) && Plates(true) && Drawn() == 0, "a screen that cannot be read changes nothing");
        shown = kept;
        // one that comes later
        Fill(0, Wide, 161);
        var late = new One { Box = new Rectangle(700, 1042, 100, 36), Next = time };
        pills.Add(late); Run(20);
        Check(!late.Tone.Light && late.Tone.Need(true) == pills[0].Tone.Need(true), "a pill that starts later looks like the others at once");
        DestroyWindow(tray);

        // the line that is read lies above every pill, or a pill would read its own plate
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.5f })
            foreach (int high in new[] { 30, 40, 48, 60 })
            {
                int whole = (int)Math.Round(high * scale), pill = BarMap.HeightOn(whole, scale);
                Check((whole - pill) / 2 >= 2 && pill >= 20 * scale - 1, "a pill of " + pill + " on a bar of " + whole + " leaves the line free");
            }
        Console.WriteLine(bad == 0 ? "Text colour: " + done + " checks passed" : "Text colour: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
