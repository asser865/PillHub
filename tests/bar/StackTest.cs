// Pills that share one place, on a taskbar of the test's own that lies off the screen: nothing is seen, the real taskbar and
// the user's pills are not touched, and no key or click is sent. The pills are plain windows with the placing of the real
// ones; two of them are drawn by Net speed and Prayer times.   StackTest.exe [folder for the pictures]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

static partial class StackTest
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string kind, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Msg m, IntPtr window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Msg m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Msg m);
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }

    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    const float Scale = 1.25f;
    const int Top = -6000, High = 50; // above the screen
    static IntPtr tray;

    // one pretend pill: what a pill does with its placing, and nothing else
    sealed class Pill
    {
        public readonly string Name;
        public readonly IntPtr Window;
        public readonly BarPlace Place = new BarPlace();
        public int Width, Saved;
        public bool Panel, Gone;
        public Pill(string name, int width, Func<bool, Bitmap> face)
        {
            Name = name;
            Width = width;
            // on Windows 11 the pills lie on top of the bar: tool windows above the screen, never activated
            Window = BarMap.Windows11 ? CreateWindowEx(0x80 | 0x08000000, "Static", name, 0x80000000, 0, Top, width, High, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)
                : CreateWindowEx(0, "Static", name, 0x50000000, 0, 0, width, High, tray, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (BarMap.Windows11) ShowWindow(Window, 8);
            Place.Look = Find;
            Place.Changed = delegate { Saved++; };
            Place.Open = delegate { return Panel; };
            Place.Face = face ?? delegate(bool light) { return Words(name, width, light); };
            Place.LightBar = delegate { return light; };
        }
        public void Find() { if (!Gone) Place.Find(Window, BarMap.OfTaskbar(Scale), Width); }
        public void Leave() { Place.Leave(); Gone = true; DestroyWindow(Window); }
    }
    static readonly List<Pill> pills = new List<Pill>();
    static bool light; // the pretend taskbar

    // messages and timers, as the loop of a pill would hand them out
    static void Pump(int milliseconds)
    {
        var time = Stopwatch.StartNew();
        do
        {
            Msg m;
            while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1))
            {
                var pill = pills.Find(delegate(Pill p) { return p.Window == m.Window && !p.Gone; });
                if (pill != null && pill.Place.Hear(m.Message, m.W, m.L)) continue;
                TranslateMessage(ref m);
                DispatchMessage(ref m);
            }
            System.Threading.Thread.Sleep(10);
        } while (time.ElapsedMilliseconds < milliseconds);
    }

    static void All() { foreach (var p in pills) p.Find(); Pump(150); }
    // Looked for at once and until it is so: what comes only for a moment would be over after a fixed wait on a busy PC.
    static bool Soon(Func<bool> so, int most = 4000)
    {
        for (var time = Stopwatch.StartNew(); !so(); Pump(15))
        {
            if (time.ElapsedMilliseconds > most) return false;
            foreach (var p in pills) p.Find();
        }
        return true;
    }
    static void Wide(int width) { BarApi.SetWindowPos(tray, IntPtr.Zero, 0, Top, width, High, 0x0004 | 0x0010); All(); }
    static int Seen() { int n = 0; foreach (var p in pills) if (!p.Gone && !p.Place.NoRoom) n++; return n; }
    static Pill Front() { return pills.Find(delegate(Pill p) { return !p.Gone && p.Place.Sharing > 1 && !p.Place.Behind; }); }
    static Pill Other() { return pills.Find(delegate(Pill p) { return !p.Gone && p.Place.Behind; }); }
    static List<Pill> Alone() { return pills.FindAll(delegate(Pill p) { return !p.Gone && p.Place.Sharing == 1; }); }

    static object Call(BarPlace place, string name, params object[] with)
    {
        return typeof(BarPlace).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(place, with);
    }
    static T Get<T>(BarPlace place, string name)
    {
        return (T)typeof(BarPlace).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(place);
    }
    static bool Shows(BarPlace place, string part) { var w = Get<BarPart>(place, part); return w != null && w.Visible; }

    static Bitmap Words(string text, int width, bool light)
    {
        var b = new Bitmap(width, 46, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        using (var font = new Font("Segoe UI", 15, GraphicsUnit.Pixel))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, font, light ? Brushes.Black : Brushes.White, 6, 12);
        }
        return b;
    }

    // Net speed and Prayer times as they draw themselves for the card
    static Func<bool, Bitmap> Real(DockPill pill)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        typeof(DockPill).GetField("onTaskbar", any).SetValue(pill, true);
        typeof(DockPill).GetField("bar", any).SetValue(pill, new Native.RECT { Right = 1920, Bottom = High });
        return (Func<bool, Bitmap>)Delegate.CreateDelegate(typeof(Func<bool, Bitmap>), pill, typeof(DockPill).GetMethod("OnCard", any));
    }
    static void Set(object o, string name, object value) { o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(o, value); }

    // what was put on the screen last, and where
    static readonly Dictionary<BarPart, KeyValuePair<Point, Bitmap>> drawn = new Dictionary<BarPart, KeyValuePair<Point, Bitmap>>();

    // the shared place as it looks: the bar, the pill that is seen with its dots, and the card above
    static Bitmap Picture(Pill front, bool light)
    {
        var card = drawn[Get<BarPart>(front.Place, "card")];
        int bar = High + 10, wide = card.Value.Width + 60, high = card.Value.Height + bar + 22, left = card.Key.X - 46;
        var picture = new Bitmap(wide, high);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(light ? Color.FromArgb(214, 224, 236) : Color.FromArgb(46, 56, 74));
            using (var back = new SolidBrush(light ? Color.FromArgb(233, 236, 244) : Color.FromArgb(31, 34, 44))) g.FillRectangle(back, 0, high - bar, wide, bar);
            using (var face = front.Place.Face(light)) g.DrawImage(face, front.Place.X - left, high - bar + 7, face.Width, face.Height);
            var dots = drawn[Get<BarPart>(front.Place, "dots")];
            g.DrawImage(dots.Value, dots.Key.X - left, high - bar + 7, dots.Value.Width, dots.Value.Height);
            foreach (var each in drawn) // the card and its rows, moved above the bar, where they are on a real one
                if (each.Key.Visible && each.Key != Get<BarPart>(front.Place, "dots"))
                    g.DrawImage(each.Value.Value, each.Value.Key.X - left, 10 + each.Value.Key.Y - card.Key.Y, each.Value.Value.Width, each.Value.Value.Height);
        }
        return picture;
    }

    static readonly NetPill net = new NetPill();
    static readonly PrayerPill prayer = new PrayerPill();

    [STAThread]
    static int Main(string[] args)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        Paint.Rescale(Scale);
#if MANY11 || ABOVE
        BarMap.Build = 22631;
#elif MANY
        BarMap.Build = 19045;
#endif
#if !MANY && !ABOVE
        if (BarMap.Windows11) { Console.WriteLine("Stacks: not run here, on Windows 11 the pills lie on top of the bar"); return 0; }
#endif
        Set(net, "up", "\u2191 " + Store.Speed(2.41e6 / 8)); Set(net, "down", "\u2193 " + Store.Speed(38.6e6 / 8)); Set(net, "total", "4.20 GB"); Set(net, "today", 4200L); Set(net, "todayUp", 700L); Set(net, "label", "Wi-Fi today");
        Set(prayer, "name", "Asr"); Set(prayer, "time", "2:47 PM"); Set(prayer, "left", "9m"); Set(prayer, "coming", 3); Set(prayer, "done", 0.93f); Set(prayer, "soon", true);
        BarPart.Drawn = delegate(BarPart part, Bitmap picture, Point at) { drawn[part] = new KeyValuePair<Point, Bitmap>(at, (Bitmap)picture.Clone()); };
        BarPlace.NewsFor = 800;

        // shown, but above the screen; a tool window, so that no button for it appears on the real taskbar, and shown
        // without being activated, or it would take the keyboard from whoever is typing
        tray = CreateWindowEx(0x80 | 0x08000000, "Static", "a taskbar of the test", 0x80000000, 0, Top, 1800, High, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ShowWindow(tray, 8);
        BarMap.Pretend = tray;
#if MANY || HAND
#if ABOVE
        AboveTheBar();
#elif MANY
        Many();
#else
        TakingOut(args.Length > 0 ? args[0] : null);
#endif
        DestroyWindow(tray);
        Console.WriteLine(Kind + ": " + (bad == 0 ? done + " checks passed" : bad + " FAILED of " + done));
        return bad == 0 ? 0 : 1;
    }

#if ABOVE
    // Net speed and Prayer times as they are on Windows 11
    static void AboveTheBar()
    {
        Above.Prepare();
        Above.Films(True);
        BarPlace.Pointer = delegate { return new BarApi.Spot(); };
        real.Add(new RealPill(net, "NetSpeedPill"));
        real.Add(new RealPill(prayer, "NetSpeedPill prayers"));
        foreach (var r in real) typeof(DockPill).GetMethod("ChooseHost", Any).Invoke(r.Pill, null);
        for (int stacked = 0; stacked < 2; stacked++)
        {
            if (stacked == 1)
                foreach (var r in real) { r.Place.Stack = 4711; r.Place.TaskbarHome = 30000; r.Place.Turn = r == real[0] ? 9 : 5; }
            Settled();
            True(real[0].Place.Sharing == 1 + stacked, "alone, then in a stack: " + real[0].Place.Sharing);
            for (int i = 0; i < 2; i++)
            {
                var it = real[i];
                if (stacked == 1 && i == 1) { real[0].Place.Flip(1); Settled(); True(it.Seen && !real[0].Seen, "turned to the other one"); }
                Above.Run(i == 0 ? "Net speed" : "Prayer times", True, tray, it.Place, delegate { return it.Window; }, Settled, Pump);
            }
        }
        foreach (var r in real) r.Place.Leave();
        True(real.TrueForAll(delegate(RealPill r) { return BarApi.OwnerOf(r.Window) == IntPtr.Zero; }), "one that has left is owned by nobody");
    }
#endif

    // the checks of the shared places themselves, which are a program of their own
    static int Shared(string[] args)
    {
#endif

        pills.Add(new Pill("Net speed", 190, Real(net)));
        pills.Add(new Pill("Prayer times", 200, Real(prayer)));
        pills.Add(new Pill("Clipboard", 180, null));
        All(); All();
        True(Seen() == 3 && Alone().Count == 3, "with room, each has its own place: " + Seen());

        // ---- a full bar ----
        Wide(850); All();
        True(Seen() == 2 && Alone().Count == 1 && Front() != null && Other() != null, "on a full bar two share one place: " + Seen() + " seen");
        var front = Front();
        var back = Other();
        True(front.Place.Sharing == 2 && back.Place.Sharing == 2 && back.Place.NoRoom && !front.Place.NoRoom, "one of them is seen");
        True(BarApi.Read(back.Window, BarMap.NoRoomMark, 0) == 0, "the hidden one does not say that there is no room");
        True(Shows(front.Place, "dots") && !Shows(back.Place, "dots"), "the one in front shows the dots");
        True(!front.Place.CanDrag == false, "the one in front can be dragged");

        // ---- nothing is done again while nothing changes ----
        int times = 0;
        var seen = BarPart.Drawn;
        BarPart.Drawn = delegate { times++; };
        All(); Pump(700); All();
        True(times == 0, "the dots are left alone while nothing changes: drawn " + times + " times");
        BarPart.Drawn = seen;

        // ---- hidden, as for a full-screen app on Windows 11 ----
        ShowWindow(front.Window, 0); Pump(600);
        True(!Shows(front.Place, "dots"), "the dots hide with their pill");
        ShowWindow(front.Window, 8); Pump(600);
        True(Shows(front.Place, "dots"), "and come back with it");

        // ---- turning ----
        front.Place.Flip(1); Pump(300); All();
        True(Front() == back && Other() == front, "a click on the dots turns to the other one");
        True(back.Saved > 0, "and it is kept");
        True(Shows(back.Place, "dots") && !Shows(front.Place, "dots"), "the dots go with it");
        back.Place.Hear(0x20A, new IntPtr(unchecked((long)0xFF880000)), IntPtr.Zero); Pump(300); All();
        True(Front() == front, "a notch of the wheel turns back");
        front.Place.Hear(0x20A, new IntPtr(120 << 16), IntPtr.Zero); Pump(300); All();
        True(Front() == back, "and the other way");
        back.Place.Flip(1); Pump(300); All();
        True(Front() == front, "round and round");

        // ---- a wheel spun fast ----
        Pump(500);
        var spun = Front();
        for (int i = 0; i < 6; i++) { Front().Place.Hear(0x20A, new IntPtr(120 << 16), IntPtr.Zero); Pump(30); }
        All();
        True(Front() != spun, "six fast notches turn one pill, not six");
        Pump(500);
        Front().Place.Hear(0x20A, new IntPtr(120 << 16), IntPtr.Zero); Pump(300); All();
        True(Front() == spun, "and after a rest the next notch turns again");
        front = Front(); back = Other();

        // ---- news ----
        back.Place.News();
        True(Soon(delegate { return Front() == back; }), "news comes forward");
        True(Soon(delegate { return Front() == front; }), "and goes back after its time");
        All();
        front.Panel = true; Pump(400); // the panel of the one in front is open
        back.Place.News(); Pump(500); All();
        True(Front() == front, "while a panel is open, news waits");
        front.Panel = false;
        True(Soon(delegate { return Front() == back; }), "and comes when it is closed");
        True(Soon(delegate { return Front() == front; }), "then goes back");
        All();
        back.Place.SetQuiet(true); back.Place.News(); Pump(500); All();
        True(Front() == front, "a quiet pill does not come by itself");
        back.Place.SetQuiet(false);
        back.Place.News();
        True(Soon(delegate { return Front() == back; }), "news of one that is not quiet any more comes");
        back.Place.Flip(1); Pump(300); All(); // the user chooses while news is in front
        var chosen = Front();
        Pump(1400); All();
        True(Front() == chosen, "what the user turns to stays");
        if (Front() != front) { front = Front(); back = Other(); }

        // ---- the card ----
        Call(front.Place, "OpenCard"); // the pointer of the test is elsewhere, so it soon goes again: on a busy PC before a fixed wait is over
        True(Soon(delegate { return Shows(front.Place, "card") && Shows(front.Place, "face") && Shows(back.Place, "face"); }), "the card shows all of the place");
        var real_pointer = BarPlace.Pointer;
        Func<Rectangle> area = delegate { return (Rectangle)typeof(BarPlace).GetField("cardArea", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(front.Place); };
        if (args.Length > 0)
            foreach (bool bright in new[] { false, true })
            {
                Call(front.Place, "CloseFaces", false);
                light = bright;
                front.Find(); // the dots in the colour of this bar
                Call(front.Place, "OpenCard");
                var there = area();
                BarPlace.Pointer = delegate { return new BarApi.Spot { X = there.X + 2, Y = there.Y + 2 }; }; // on its edge, so that it stays on a busy PC as well
                Pump(100);
                using (var picture = Picture(front, bright)) picture.Save(System.IO.Path.Combine(args[0], bright ? "stack-card-light.png" : "stack-card.png"));
                light = false;
                BarPlace.Pointer = real_pointer;
            }
        Pump(900);
        True(!Shows(front.Place, "card") && !Shows(back.Place, "face"), "it goes when the pointer is not on it");
        Call(front.Place, "OpenCard");
        var on = area();
        BarPlace.Pointer = delegate { return new BarApi.Spot { X = on.X + 12, Y = on.Y + 12 }; };
        Pump(100);
        var face = Get<BarPart>(back.Place, "face");
        if (face != null) face.Click();
        Pump(200); All();
        True(Front() == back, "a click on one in the card brings it forward");
        True(Shows(front.Place, "card"), "and the card stays for the next press");
        BarPlace.Pointer = real_pointer;
        Pump(900);
        True(!Shows(back.Place, "card") && !Shows(back.Place, "face") && !Shows(front.Place, "card") && !Shows(front.Place, "face"), "then the card goes, because the pointer is not on it");

        // ---- with room again ----
        Wide(1800); All();
        True(Seen() == 3 && Alone().Count == 3, "with room again they come apart: " + Seen());
        True(pills.TrueForAll(delegate(Pill p) { return !Shows(p.Place, "dots"); }), "and the dots go");

        // ---- by hand ----
        var held = pills[2];
        var onto = pills[0];
        held.Place.Grab(20);
        int to = onto.Place.X + onto.Width / 2 - held.Width / 2;
        held.Place.Drag(20 + to - held.Place.X, 4); Pump(100);
        held.Place.Drag(20 + to - held.Place.X, 4);
        True(held.Place.X == to, "the pill follows the hand: " + held.Place.X + " for " + to);
        True(!Shows(held.Place, "outline"), "passing over does nothing yet");
        Pump(900);
        True(Shows(held.Place, "outline"), "held over another, a ring says that it takes it");
        if (args.Length > 0)
        {
            var ring = Get<BarPart>(held.Place, "outline");
            if (ring != null && drawn.ContainsKey(ring)) drawn[ring].Value.Save(System.IO.Path.Combine(args[0], "stack-ring.png"));
        }
        held.Place.Drop(); held.Find(); Pump(300); All(); All();
        True(Seen() == 2 && held.Place.Sharing == 2 && onto.Place.Sharing == 2, "let go there, they share a place, also with room: " + Seen());
        True(held.Place.Stack != 0 && held.Place.Stack == onto.Place.Stack, "kept by both");
        True(!held.Place.Behind && onto.Place.Behind, "the one just put down is seen");
        True(!Shows(held.Place, "outline"), "the ring is gone");
        held.Place.TakeOut(); Pump(300); All(); All();
        True(Seen() == 3 && held.Place.Stack == 0 && onto.Place.Stack == 0, "taken out, each has its own place again: " + Seen());

        // ---- a drag that only passes ----
        held.Place.Grab(20);
        int beyond = onto.Place.X - held.Width - 40;
        held.Place.Drag(20 + beyond - held.Place.X, 4); Pump(800);
        True(!Shows(held.Place, "outline"), "beside a pill there is no ring");
        held.Place.Drop(); held.Find(); Pump(300); All();
        True(Seen() == 3 && held.Place.Stack == 0, "and it only moves");

        // ---- by hand, and let go of ----
        held.Place.Grab(20);
        int over = onto.Place.X + onto.Width / 2 - held.Width / 2;
        held.Place.Drag(20 + over - held.Place.X, 4); Pump(900);
        held.Place.Drop(); held.Find(); Pump(300); All(); All();
        True(held.Place.Sharing == 2 && !held.Place.Behind, "together again for the next check");
        var button = BarPlace.ButtonIsDown;
        bool down = true;
        int let = 0;
        BarPlace.ButtonIsDown = delegate { return down; };
        held.Place.LetGo = delegate { let++; held.Place.Drop(); };
        held.Place.Grab(20);
        held.Place.Drag(20 - 60, 4); Pump(600);
        True(held.Place.Held && let == 0, "it stays in the hand as long as the button is down");
        down = false; Pump(600);
        True(!held.Place.Held && let == 1, "and is put down when the button is up, also when nothing said so");
        held.Place.LetGo = null;
        BarPlace.ButtonIsDown = button;
        All();

        held.Place.Grab(20); // pressed and dragged at once
        held.Place.Drag(20 - 60, 4); Pump(100);
        True(held.Place.Stack != 0 && held.Place.Stack == onto.Place.Stack, "a plain drag takes the stack along");
        held.Place.Drop(); held.Find(); Pump(300); All(); All();

        // ---- held still, it comes out ----
        var pointer = BarPlace.Pointer;
        var pointed = new BarApi.Spot { X = 500, Y = Top + 10 };
        int holdFor = BarPlace.HoldFor, lifts = 0;
        BarPlace.HoldFor = 200;
        BarPlace.Pointer = delegate { return pointed; };
        BarPlace.ButtonIsDown = delegate { return down; };
        held.Place.Lifted = delegate { lifts++; };
        down = true; held.Place.Grab(20); down = false; Pump(500);
        True(lifts == 0 && held.Place.Stack != 0, "a click takes nothing out");
        down = true; held.Place.Grab(20); pointed.X += 200; Pump(500);
        True(lifts == 0 && held.Place.Stack != 0, "nor does a press when the pointer has gone elsewhere");
        held.Place.Grab(20); Pump(500);
        True(lifts == 1 && held.Place.Held, "held still, it comes out and is in the hand");
        var lifted = Get<BarPart>(held.Place, "outline");
        if (args.Length > 0 && lifted != null && drawn.ContainsKey(lifted))
        {
            var ring = drawn[lifted].Value;
            using (var picture = new Bitmap(ring.Width + 40, High + 10))
            {
                using (var g = Graphics.FromImage(picture))
                using (var inHand = held.Place.Face(false))
                {
                    g.Clear(Color.FromArgb(31, 34, 44));
                    g.DrawImage(ring, 20, 7, ring.Width, ring.Height);
                    g.DrawImage(inHand, 22, 7, inHand.Width, inHand.Height);
                }
                picture.Save(System.IO.Path.Combine(args[0], "stack-lifted.png"));
            }
        }
        onto.Find(); Pump(200);
        True(!onto.Place.Behind && onto.Place.Sharing == 1, "the one it leaves is seen at once");
        int free = onto.Place.X - held.Width - 60;
        held.Place.Drag(20 + free - held.Place.X, 4); Pump(100);
        held.Place.Drag(20 + free - held.Place.X, 4); Pump(400);
        True(held.Place.X == free, "and follows the hand: " + held.Place.X + " for " + free);
        down = false; held.Place.Drop(); held.Find(); Pump(300); All(); All();
        True(Seen() == 3 && held.Place.Sharing == 1 && onto.Place.Sharing == 1, "let go, each has its own place: " + Seen());
        True(held.Place.Stack == 0 && onto.Place.Stack == 0, "and neither says that it is in a stack");
        BarPlace.HoldFor = holdFor;
        BarPlace.Pointer = pointer;
        BarPlace.ButtonIsDown = button;
        held.Place.Lifted = null;

        // ---- one leaves ----
        Wide(850); All();
        front = Front(); back = Other();
        True(front != null && back != null, "a stack again");
        front.Leave(); Pump(400); All(); All();
        True(!back.Place.NoRoom && back.Place.Sharing == 1, "when the one in front goes, the other is seen");
        True(Count() == 0, "no dots are left behind: " + Count());

        foreach (var p in pills) if (!p.Gone) p.Leave();
        DestroyWindow(tray);

        // ---- the lines of the right-click menu ----
        True(Lines(false, false, false) == "", "a pill alone has no lines about sharing: " + Lines(false, false, false));
        True(Lines(true, false, true) == "Let news come forward+, Move to taskbar", "one for which there is no room: " + Lines(true, false, true));
        True(Lines(true, true, false) == "Let news come forward-, Move to taskbar", "one that can be taken out: " + Lines(true, true, false));
        Console.WriteLine(bad == 0 ? "Stacks: " + done + " checks passed" : "Stacks: " + bad + " FAILED of " + done);
        return bad == 0 ? 0 : 1;
    }

    static string Lines(bool shares, bool byHand, bool news) // "+" ticked, "-" not
    {
        var menu = new BarMenu();
        PillLines.Stack(menu, shares, byHand, news, delegate { }, delegate { });
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var lines = new List<string>();
        foreach (var item in (System.Collections.IEnumerable)typeof(BarMenu).GetField("items", any).GetValue(menu))
        {
            string label = (string)item.GetType().GetField("Label", any).GetValue(item);
            var on = (bool?)item.GetType().GetField("On", any).GetValue(item);
            if (label != null) lines.Add(label + (on == null ? "" : on.Value ? "+" : "-"));
        }
        return string.Join(", ", lines.ToArray());
    }

    static int Count() // small windows of pills in the pretend taskbar
    {
        int n = 0;
        for (IntPtr w = BarApi.FindWindowEx(tray, IntPtr.Zero, "PillHub.Part", null); w != IntPtr.Zero; w = BarApi.FindWindowEx(tray, w, "PillHub.Part", null)) n++;
        return n;
    }
}
