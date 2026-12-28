// The gesture that takes a pill out of its stack, in the windows of the other pills: PulsePill, PhoneSend (PHONE) and a pill made
// with the kit (KIT). Clicked once, pressed again and held, dragged along the bar, let go. The bar is one of the test, above the
// screen. PhoneSend runs without its program, so nothing is sent and no settings of the user are read.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class HandTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string kind, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    const int Top = -6000, High = 50;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static IntPtr tray, window, other;
    static BarPlace place, partner;
    static volatile bool down;
    static BarApi.Spot mouse;
    static int clicks;

    static void Pump(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do { Application.DoEvents(); System.Threading.Thread.Sleep(3); } while (watch.ElapsedMilliseconds < milliseconds);
    }
    static int Left { get { Rectangle box; BarApi.TryBox(window, out box); return box.Left; } }
    static bool Seen { get { return BarApi.IsWindowVisible(window); } }
#if PHONE
    static Action<uint, int> phone; // its window asks Windows which button is down, and that is the one of the real mouse
    static void Mouse(uint message) { phone(message, mouse.X - Left); }
#else
    static void Mouse(uint message) { SendMessage(window, message, new IntPtr(down ? 1 : 0), new IntPtr((mouse.Y - Top) << 16 | (mouse.X - Left) & 0xFFFF)); }
#endif
    static void Press(bool twice) { down = true; Mouse(twice ? 0x203u : 0x201u); }
    static Action unclick = delegate { }; // PulsePill would open its panel on the screen
    static void Release() { unclick(); down = false; Mouse(0x202); }
    static void Move(int x) { for (int i = 1, from = mouse.X; i <= 8; i++) { mouse.X = from + (x - from) * i / 8; Mouse(0x200); Pump(10); } }

    // the pill that shares the place: only a window with a place
    static void FindPartner()
    {
        partner.Find(other, BarMap.OfTaskbar(BarApi.ScaleNow()), 150);
        if (partner.NoRoom) { ShowWindow(other, 0); return; }
        BarApi.SetWindowPos(other, IntPtr.Zero, partner.X, BarMap.Windows11 ? Top : 0, 150, High, 0x0004 | 0x0010);
        ShowWindow(other, 8);
    }
    static Action look;
    static void Settled() { for (int i = 0; i < 3; i++) { look(); FindPartner(); Pump(110); } }
    static int Part(int x) { return (int)Math.Round(x * (double)BarPlace.Whole / BarApi.GetSystemMetrics(0)); }

    static void Together()
    {
        place.Stack = partner.Stack = 4711;
        place.TaskbarHome = partner.TaskbarHome = Part(300);
        place.Turn = 9;
        partner.Turn = 5;
        Settled();
        True(Seen && place.Sharing == 2 && !BarApi.IsWindowVisible(other), "it is in front of a stack of two: " + place.Sharing);
        mouse = new BarApi.Spot { X = Left + 40, Y = Top + 25 };
        Mouse(0x200);
    }

    static void Gesture(string how, bool twice, int pause)
    {
        Together();
        Press(false); Pump(60); Release();
        Pump(pause);
        Press(twice); Pump(80);
        Move(1000);
        int carried = Left;
        True(BarApi.IsWindowVisible(other), how + ": the one it leaves is seen while it is carried");
        int before = clicks;
        Release(); Settled();
        True(Math.Abs(carried - 960) <= 1, how + ": it follows the pointer: " + carried);
        True(Seen && place.Sharing == 1 && place.Stack == 0 && Math.Abs(Left - 960) <= 1, how + ": it lies by itself where it was let go: " + Left + ", " + place.Sharing);
        True(partner.Sharing == 1 && partner.Stack == 0 && Math.Abs(partner.X - 300) <= 1, how + ": the other one stays: " + partner.X);
        True(clicks == before, how + ": a drag is no click");
    }

    static void GivenUp()
    {
        Together();
        string before = place.Stack + "," + place.Turn + "," + place.TaskbarHome + "," + Left;
        Press(false); Pump(40); Release(); Pump(40);
        Press(true); Move(900);
        True(place.Held, "it is in the hand");
        var escaped = BarPlace.Escaped;
        bool pressed = true;
        BarPlace.Escaped = delegate { bool now = pressed; pressed = false; return now; };
        Pump(400); Settled();
        True(!place.Held && place.Sharing == 2 && place.Stack + "," + place.Turn + "," + place.TaskbarHome + "," + Left == before, "Escape puts it back: " + place.Stack + "," + place.Turn + "," + place.TaskbarHome + "," + Left + " for " + before);
        int was = clicks;
        Move(1000); Release(); Settled();
        True(place.Sharing == 2 && place.Stack == 4711 && clicks == was, "and nothing more happens until the button is up");
        BarPlace.Escaped = escaped;
        // by the line of the menu
        True(place.CanTakeOut && place.TakeOut(), "Move to taskbar");
        Settled();
        True(Seen && place.Sharing == 1 && partner.Sharing == 1 && Left > partner.X + 100, "it lies beside the other one: " + Left + ", " + partner.X);
    }

#if !PHONE
    // a settings file that cannot be read: the usual values, and the next save makes it whole
    static void Damaged()
    {
        string file = Path.Combine(Path.GetTempPath(), "PillDamaged-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ini");
        foreach (string text in new[] { "", "taskb", "stack=\r\ntaskbar=99999999999\r\nseconds=x\r\n", new string('\0', 200), "\uFFFD\u0001===\r\n=\r\nlocked" })
        {
            File.WriteAllText(file, text);
            string what = "with a damaged file (" + text.Length + ")";
#if KIT
            var settings = new PillSettings(file);
            True(settings.Number("taskbar", -1) == -1 && settings.Number("stack", 0) == 0 && !settings.On("locked", false), what + " it has the usual values");
            settings.Set("stack", "5");
            True(new PillSettings(file).Number("stack", 0) == 5, what + " the next save can be read");
#else
            var pulse = new Pulse(file);
            typeof(Pulse).GetMethod("LoadSettings", Any).Invoke(pulse, null);
            var at = (BarPlace)typeof(Pulse).GetField("place", Any).GetValue(pulse);
            True(at.TaskbarHome == -1 && at.Stack == 0 && !at.Locked, what + " it has the usual values");
            at.Stack = 5;
            pulse.Save();
            True(File.ReadAllText(file).Contains("stack=5"), what + " the next save can be read");
#endif
        }
        File.Delete(file);
    }
#endif

#if PHONE
    const string Name = "PhoneSend";
    sealed class Host : PhoneSend.IPillHost
    {
        public void PillClicked(Rectangle pill) { clicks++; }
        public void PillMenu(Rectangle pill) { }
        public void PillDropped(PhoneSend.Outgoing item) { }
        public void PillMoved(BarPlace spot) { }
        public void PillShows(bool shown) { }
    }
#endif

    [STAThread]
    static int Main()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
#if ABOVE
        BarMap.Build = 22631;
        Above.Prepare();
#else
        if (BarMap.Windows11) { Console.WriteLine(Name + " in the hand: not run on Windows 11, whose pills lie on top of the bar"); return 0; }
#endif
        tray = CreateWindowEx(0x80 | 0x08000000, "Static", "a taskbar of the test", 0x80000000, 0, Top, 1800, High, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ShowWindow(tray, 8);
        BarMap.Pretend = tray;
        BarPlace.ButtonIsDown = delegate { return down; };
        BarPlace.Pointer = delegate { return mouse; };
        BarPlace.Escaped = delegate { return false; };
        BarPlace.HoldFor = 60000; // the second press must do it, not the holding
        partner = new BarPlace();
        partner.Look = FindPartner;
        other = BarMap.Windows11 ? CreateWindowEx(0x80 | 0x08000000, "Static", "A partner", 0x80000000, 0, Top, 150, High, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)
            : CreateWindowEx(0, "Static", "A partner", 0x50000000, 0, 0, 150, High, tray, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var hear = new PartnerWindow(); // the messages of the partner
        hear.AssignHandle(other);
        FindPartner();
        Action close;
#if PHONE
        place = new BarPlace();
        var pill = new PhoneSend.Pill(new Host(), place);
        Func<string, object> get = delegate(string name) { return typeof(PhoneSend.Pill).GetField(name, Any).GetValue(pill); };
        Action<string> call = delegate(string name) { typeof(PhoneSend.Pill).GetMethod(name, Any).Invoke(pill, null); };
        // on this thread, without the rest of the program
        typeof(PhoneSend.Pill).GetField("post", Any).SetValue(pill, new Control());
        typeof(PhoneSend.Pill).GetField("motion", Any).SetValue(pill, Activator.CreateInstance(typeof(PhoneSend.Motion), Any, null, new object[] { Delegate.CreateDelegate(typeof(PhoneSend.Motion).GetConstructors(Any)[0].GetParameters()[0].ParameterType, pill, typeof(PhoneSend.Pill).GetMethod("Step", Any)) }, null));
        foreach (string timer in new[] { "look", "settle", "moodTimer", "tipTimer" }) typeof(PhoneSend.Pill).GetField(timer, Any).SetValue(pill, new System.Windows.Forms.Timer { Interval = 60000 });
        typeof(PhoneSend.Pill).GetField("tip", Any).SetValue(pill, new PhoneSend.PillTip());
        var frame = typeof(PhoneSend.Pill).GetField("frame", Any);
        object shown = frame.GetValue(pill);
        foreach (var words in new[] { "First", "OldFirst", "Second", "OldSecond" }) shown.GetType().GetField(words).SetValue(shown, "Phone");
        shown.GetType().GetField("Change").SetValue(shown, 1f);
        shown.GetType().GetField("Progress").SetValue(shown, -1f);
        frame.SetValue(pill, shown);
        typeof(PhoneSend.Pill).GetMethod("UseBar", Any).Invoke(pill, new object[] { PhoneSend.WindowsTaskbar.Find() });
        look = delegate { call("PlaceNow"); if (get("window") != null) window = ((Control)get("window")).Handle; };
        phone = delegate(uint message, int x)
        {
            string name = message == 0x200 ? "OnMouseMove" : message == 0x202 ? "OnMouseUp" : "OnMouseDown";
            var button = message == 0x200 && !down ? MouseButtons.None : MouseButtons.Left;
            typeof(PhoneSend.Pill).GetMethod(name, Any).Invoke(pill, new object[] { null, new MouseEventArgs(button, message == 0x203 ? 2 : 1, x, 25, 0) });
        };
        close = delegate { typeof(PhoneSend.Pill).GetMethod("UseBar", Any).Invoke(pill, new object[] { null }); call("DropWindow"); };
#elif KIT
        var pill = new MyPill();
        pill.Tick();
        var it = new PillWindow(pill);
        place = (BarPlace)typeof(PillWindow).GetField("place", Any).GetValue(it);
        place.Changed = delegate { }; // nothing is saved
        look = delegate { typeof(PillWindow).GetMethod("Locate", Any).Invoke(it, new object[] { true }); window = it.Handle; };
        close = delegate { place.Leave(); it.Destroy(); };
#else
        var pulse = new Pulse(Path.Combine(Path.GetTempPath(), "PillHand-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ini"));
        pulse.Panel = new Details(pulse);
        place = (BarPlace)typeof(Pulse).GetField("place", Any).GetValue(pulse);
        place.Changed = delegate { };
        place.LetGo = delegate { typeof(Pulse).GetField("down", Any).SetValue(pulse, false); typeof(Pulse).GetMethod("EndDrag", Any).Invoke(pulse, null); Native.ReleaseCapture(); };
        look = delegate { typeof(Pulse).GetMethod("Locate", Any).Invoke(pulse, new object[] { true }); window = pulse.Handle; };
        unclick = delegate { if ((bool)typeof(Pulse).GetField("down", Any).GetValue(pulse) && !(bool)typeof(Pulse).GetField("dragged", Any).GetValue(pulse)) { typeof(Pulse).GetField("down", Any).SetValue(pulse, false); clicks++; } };
        close = delegate { place.Leave(); pulse.Destroy(); };
#endif
        try
        {
            look();
            Settled();
            True(Seen && place.Sharing == 1, "it lies on the bar of the test");
#if ABOVE
            Above.Run(Name, True, tray, place, delegate { return window; }, Settled, Pump);
            Together();
            Above.Run(Name, True, tray, place, delegate { return window; }, Settled, Pump);
#endif
            Gesture("the second press comes quickly", true, 100);
            Gesture("the second press comes after 830 ms", false, 830);
            GivenUp();
#if !PHONE && !ABOVE
            Damaged();
#endif
        }
        finally { close(); partner.Leave(); hear.ReleaseHandle(); DestroyWindow(tray); }
        Console.WriteLine(Name + " in the hand: " + (bad == 0 ? done + " checks passed" : bad + " FAILED of " + done));
        return bad == 0 ? 0 : 1;
    }

#if KIT
    const string Name = "A pill of the kit";
#elif !PHONE
    const string Name = "PulsePill";
#endif

    sealed class PartnerWindow : NativeWindow
    {
        protected override void WndProc(ref Message m) { if (!partner.Hear((uint)m.Msg, m.WParam, m.LParam)) base.WndProc(ref m); }
    }
}
