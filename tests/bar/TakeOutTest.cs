// Taking one pill out of a stack with the mouse, as a hand does it: the presses and movements go through the real windows of
// Net speed and Prayer times. They lie on the taskbar of the test, above the screen. Part of StackTest.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

static partial class StackTest
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    // a real pill of the program NetSpeedPill, on the taskbar of the test
    sealed class RealPill
    {
        public readonly DockPill Pill;
        public readonly BarPlace Place;
        public IntPtr Window { get { return Pill.Handle; } }
        public RealPill(DockPill pill, string title)
        {
            Pill = pill;
            Place = (BarPlace)Field("place").GetValue(pill);
            typeof(Layer).GetMethod("Create", Any).Invoke(pill, new object[] { title, 0x08000000 });
            Field("tray").SetValue(pill, tray);
            Field("bar").SetValue(pill, new Native.RECT { Top = Top, Right = 1800, Bottom = Top + High });
            Field("onTaskbar").SetValue(pill, true);
            Field("started").SetValue(pill, true);
            Field("hidden").SetValue(pill, true); // until it has a place
            Field("panel").SetValue(pill, Process.GetCurrentProcess()); // so that no program is started for its panel
            typeof(DockPill).GetMethod("Render", Any).Invoke(pill, null);
        }
        static FieldInfo Field(string name) { return typeof(DockPill).GetField(name, Any); }
        public void Find() { typeof(DockPill).GetMethod("Settle", Any).Invoke(Pill, null); }
        public bool Seen { get { return BarApi.IsWindowVisible(Window); } }
        public int Left { get { Rectangle box; BarApi.TryBox(Window, out box); return box.Left; } }
        public int Wide { get { Rectangle box; BarApi.TryBox(Window, out box); return box.Width; } }
    }

    static List<RealPill> real = new List<RealPill>();
    static bool down;           // the button of the pretend mouse
    static BarApi.Spot mouse;   // and where it is
    static void Settled() { for (int i = 0; i < 3; i++) { foreach (var r in real) r.Find(); foreach (var p in pills) p.Find(); Pump(120); } }

    static void Mouse(RealPill on, uint message)
    {
        SendMessage(on.Window, message, new IntPtr(down ? 1 : 0), new IntPtr((mouse.Y - Top) << 16 | (mouse.X - on.Left) & 0xFFFF));
    }
    static void Press(RealPill on, bool twice) { down = true; Mouse(on, twice ? 0x203u : 0x201u); }
    static void Release(RealPill on) { down = false; Mouse(on, 0x202); }
    static void Move(RealPill on, int x) // in steps, as a hand does
    {
        for (int i = 1, from = mouse.X; i <= 8; i++) { mouse.X = from + (x - from) * i / 8; Mouse(on, 0x200); Pump(10); }
    }

    static void TakingOut(string pictures)
    {
        var button = BarPlace.ButtonIsDown;
        var pointer = BarPlace.Pointer;
        BarPlace.ButtonIsDown = delegate { return down; };
        BarPlace.Pointer = delegate { return mouse; };
        try
        {
            BarApi.SetWindowPos(tray, IntPtr.Zero, 0, Top, 1800, High, 0x0004 | 0x0010);
            foreach (string file in new[] { "position.txt", "prayer-position.txt" }) File.Delete(Path.Combine(Store.Folder, file));
            real.Add(new RealPill(net, "NetSpeedPill"));
            real.Add(new RealPill(prayer, "NetSpeedPill prayers"));
            pills.Add(new Pill("PulsePill", 150, null));
            Settled();
            True(real[0].Seen && real[1].Seen, "the real pills lie on the taskbar of the test");

#if PUT
            FromTheBarInTheHub();
#else
            Gesture("the second press comes quickly, as a double click", true, 100);
            Gesture("the second press comes after 830 ms, as the user's did", false, 830);
            GivenUp();
            Astray();
            Rows(pictures);
            WithoutTheMouse();
            MenuKeys();
            TwoOnly();
            Clicks();
            FromTheHub();
            Restart();
            DamagedFiles();
#endif
        }
        finally
        {
            BarPlace.ButtonIsDown = button;
            BarPlace.Pointer = pointer;
            foreach (var r in real) { r.Place.Leave(); r.Pill.Destroy(); }
            foreach (var p in pills) p.Leave();
        }
    }

    // all three in one stack at this place, with this one in front
    static void Together(int at, RealPill front)
    {
        foreach (var r in real) { r.Place.Stack = 4711; r.Place.TaskbarHome = (int)Math.Round(at * 100000.0 / BarApi.GetSystemMetrics(0)); r.Place.Turn = r == front ? 9 : 5; }
        foreach (var p in pills) { p.Place.Stack = 4711; p.Place.TaskbarHome = real[0].Place.TaskbarHome; p.Place.Turn = 4; }
        Settled();
    }

    // click it once, press again and hold, drag it along the bar, let go
    static void Gesture(string how, bool twice, int pause)
    {
        foreach (var it in real)
        {
            Together(300, it);
            var other = real[it == real[0] ? 1 : 0];
            string name = it == real[0] ? "Net speed" : "Prayer times";
            True(it.Seen && !other.Seen && it.Place.Sharing == 3, how + ": " + name + " is in front of a stack of three: " + it.Place.Sharing);
            mouse = new BarApi.Spot { X = it.Left + 40, Y = Top + 25 };
            Mouse(it, 0x200);
            Press(it, false); Pump(60); Release(it);
            Pump(pause);
            Press(it, twice); Pump(80);
            Move(it, 1100);
            int carried = it.Left;
            Release(it); Pump(300); Settled();
            True(Math.Abs(carried - 1060) <= 1, how + ": " + name + " follows the pointer: " + carried);
            True(it.Place.Sharing == 1 && it.Place.Stack == 0 && it.Seen, how + ": " + name + " is by itself: " + it.Place.Sharing);
            True(Math.Abs(it.Left - 1060) <= 1, how + ": " + name + " lies where it was let go: " + it.Left);
            True(other.Place.Sharing == 2 && pills[0].Place.Sharing == 2, how + ": the other two are still together: " + other.Place.Sharing);
            True(other.Seen && Math.Abs(other.Left - 300) <= 20, how + ": and stay where the stack was: " + other.Left);
        }
    }

#if MANY11
    const string Kind = "Taking out, many times, as on Windows 11";
#elif MANY
    const string Kind = "Taking out, many times";
#elif PUT
    const string Kind = "Moved from the hub's window";
#else
    const string Kind = "Taking out by hand";
#endif

    static string State() // all that is remembered, and what is seen
    {
        string s = "";
        foreach (var r in real) s += r.Place.Stack + "," + r.Place.Turn + "," + r.Place.TaskbarHome + "," + r.Seen + "," + r.Place.Sharing + "," + (r.Seen ? r.Left : 0) + ";";
        foreach (var p in pills) s += p.Place.Stack + "," + p.Place.Turn + "," + p.Place.TaskbarHome + "," + p.Place.NoRoom + "," + p.Place.Sharing + ";";
        return s;
    }
    static string Files()
    {
        string s = "";
        foreach (string file in new[] { "position.txt", "prayer-position.txt" }) s += File.ReadAllText(Path.Combine(Store.Folder, file));
        return s;
    }

    static void TakeInHand(RealPill it)
    {
        mouse = new BarApi.Spot { X = it.Left + 40, Y = Top + 25 };
        Press(it, false); Pump(40); Release(it); Pump(40);
        Press(it, true);
        Move(it, 900);
    }

    // Escape in the middle of it
    static void GivenUp()
    {
        Together(300, real[0]);
        typeof(DockPill).GetMethod("SavePosition", Any).Invoke(real[0].Pill, null);
        typeof(DockPill).GetMethod("SavePosition", Any).Invoke(real[1].Pill, null);
        string before = State(), files = Files();
        TakeInHand(real[0]);
        True(Shows(real[0].Place, "landing"), "a frame shows where it will lie");
        True(State() != before && real[1].Seen, "while it is carried the next one is seen");
        True(Files() == files, "nothing is saved while it is carried, so a program that ends now loses nothing");
        var escaped = BarPlace.Escaped;
        bool pressed = true;
        BarPlace.Escaped = delegate { bool now = pressed; pressed = false; return now; };
        Pump(400); Settled();
        True(!real[0].Place.Held && State() == before, "Escape puts everything back: " + State() + " for " + before);
        True(!Shows(real[0].Place, "landing") && !Shows(real[0].Place, "outline"), "and the frame goes");
        Mouse(real[0], 0x200); Move(real[0], 1000); Release(real[0]); Settled();
        True(State() == before, "what the hand does until the button is up counts for nothing");
        True(Files() == files, "and nothing was saved");
        BarPlace.Escaped = escaped;
    }

    // let go away from the taskbar, and where there is no room
    static void Astray()
    {
        Together(300, real[1]);
        string before = State();
        TakeInHand(real[1]);
        mouse.Y = Top - 400; Mouse(real[1], 0x200);
        True(!Shows(real[1].Place, "landing"), "away from the bar no frame promises a place");
        Release(real[1]); Settled();
        True(State() == before, "let go there, it goes back to its stack: " + State() + " for " + before);

        BarApi.SetWindowPos(tray, IntPtr.Zero, 0, Top, 560, High, 0x0004 | 0x0010); // the bar holds one place
        foreach (var r in real) r.Place.TaskbarHome = 500;
        pills[0].Place.TaskbarHome = 500;
        Settled();
        before = State();
        True(real[1].Place.Sharing == 3 && !real[1].Place.CanTakeOut, "on a full bar there is no place for it: " + before);
        mouse = new BarApi.Spot { X = real[1].Left + 40, Y = Top + 25 };
        Press(real[1], false); Release(real[1]); Pump(40); Press(real[1], true); Move(real[1], 200);
        True(real[1].Place.Held && !Shows(real[1].Place, "landing"), "it can be lifted there, and no frame promises a place");
        Release(real[1]); Settled();
        True(State() == before, "and it goes back: " + State() + " for " + before);
        True(!real[1].Place.TakeOut(), "the line of the menu does nothing then");
        Settled();
        True(State() == before, "and changes nothing");
        BarApi.SetWindowPos(tray, IntPtr.Zero, 0, Top, 1800, High, 0x0004 | 0x0010);
        Settled();
    }

    static IntPtr WindowOf(BarPart part) { return (IntPtr)typeof(BarPart).GetField("window", Any).GetValue(part); }
    static Rectangle BoxOf(BarPart part) { Rectangle box; BarApi.TryBox(WindowOf(part), out box); return box; }
    static void OnRow(BarPart row, uint message) { SendMessage(WindowOf(row), message, new IntPtr(down ? 1 : 0), IntPtr.Zero); }

    // the open card: a row is pressed and carried to the bar
    static void Rows(string pictures)
    {
        Together(300, real[0]);
        for (int turn = 0; turn < 2; turn++) // one that is behind, then the one that is in front
        {
            Together(300, real[0]);
            string before = State();
            var it = turn == 0 ? real[1] : real[0];
            mouse = new BarApi.Spot { X = real[0].Left + 20, Y = Top + 25 };
            Call(real[0].Place, "OpenCard"); Pump(60);
            var row = Get<BarPart>(it.Place, "face");
            True(row != null && row.Visible, "the card has a row for it");
            if (row == null) return;
            var box = BoxOf(row);
            if (pictures != null && turn == 0) SaveCard(real[0], Path.Combine(pictures, "stack-card-buttons.png"));

            mouse = new BarApi.Spot { X = box.X + 30, Y = box.Y + 20 };
            OnRow(row, 0x200);
            down = true; OnRow(row, 0x201);
            mouse.X += 2; OnRow(row, 0x200);
            True(State() == before, "a hand that shakes takes nothing");
            mouse.X += 60; mouse.Y -= 30; OnRow(row, 0x200); Pump(60);
            True(BoxOf(row).X == box.X + 62 && BoxOf(row).Y == box.Y - 30, "the row is in the hand: " + BoxOf(row));
            True(!it.Seen, "the pill itself is not seen twice");
            True(!Shows(it.Place, "landing"), "above the bar no frame promises a place");
            for (int i = 1; i <= 10; i++) { mouse.X = box.X + 92 + 80 * i; mouse.Y = box.Y + (Top + 25 - box.Y) * i / 10; OnRow(row, 0x200); Pump(10); }
            True(Shows(it.Place, "landing"), "on the bar the frame shows the place");
            var place = BoxOf(Get<BarPart>(it.Place, "landing"));
            Pump(700);
            True(Get<BarPart>(it.Place, "face") == row && row.Visible, "it stays in the hand when the card closes");
            True(Get<BarPart>(real[0].Place, "card") == null, "the card has closed");
            down = false; OnRow(row, 0x202); Pump(100); Settled();
            True(it.Seen && it.Place.Sharing == 1 && it.Place.Stack == 0, "let go, it lies by itself: " + it.Place.Sharing);
            True(it.Left == place.X, "exactly where the frame was: " + it.Left + " for " + place.X);
            var others = real[1 - real.IndexOf(it)];
            True(others.Place.Sharing == 2 && pills[0].Place.Sharing == 2 && others.Seen == pills[0].Place.NoRoom, "the other two are together");
            True(Get<BarPart>(it.Place, "face") == null && !Shows(it.Place, "landing"), "nothing is left on the screen");

            // and one that is let go beside the bar
            Together(300, real[0]);
            before = State();
            mouse = new BarApi.Spot { X = real[0].Left + 20, Y = Top + 25 };
            Call(real[0].Place, "OpenCard"); Pump(60);
            row = Get<BarPart>(it.Place, "face");
            box = BoxOf(row);
            mouse = new BarApi.Spot { X = box.X + 30, Y = box.Y + 20 };
            down = true; OnRow(row, 0x201);
            mouse.X += 200; mouse.Y = box.Bottom + 100; OnRow(row, 0x200); Pump(60); // the bar of the test is at the top, so its card is below it
            True(State() != before, "it is in the hand");
            down = false; OnRow(row, 0x202); Settled(); Pump(700); Settled();
            True(State() == before, "let go away from the bar, it is back in its stack: " + State() + " for " + before);
        }
        // the button of a row
        Together(300, real[0]);
        mouse = new BarApi.Spot { X = real[0].Left + 20, Y = Top + 25 };
        Call(real[0].Place, "OpenCard"); Pump(60);
        var with = Get<BarPart>(real[1].Place, "face");
        var lies = BoxOf(with);
        mouse = new BarApi.Spot { X = lies.Right - 18, Y = lies.Y + lies.Height / 2 };
        OnRow(with, 0x200);
        if (pictures != null) SaveCard(real[0], Path.Combine(pictures, "stack-card-pointed.png"));
        down = true; OnRow(with, 0x201); down = false; OnRow(with, 0x202); Pump(100); Settled();
        True(real[1].Place.Stack == 0 && real[1].Place.Sharing == 1 && real[1].Seen && real[0].Place.Sharing == 2, "its button moves a pill to the taskbar: " + State());
        True(Get<BarPart>(real[0].Place, "card") == null, "and the card closes");
    }

    static void SaveCard(RealPill front, string file)
    {
        var card = Get<BarPart>(front.Place, "card");
        var box = BoxOf(card);
        using (var picture = new Bitmap(box.Width + 20, box.Height + 20))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.Clear(Color.FromArgb(46, 56, 74));
                g.DrawImage(drawn[card].Value, 10, 10, box.Width, box.Height);
                foreach (var each in drawn)
                    if (each.Key.Visible && each.Key != card && box.Contains(each.Value.Key))
                        g.DrawImage(each.Value.Value, each.Value.Key.X - box.X + 10, each.Value.Key.Y - box.Y + 10, each.Value.Value.Width, each.Value.Value.Height);
            }
            picture.Save(file);
        }
    }

    // "Move to taskbar" of the menu
    static void WithoutTheMouse()
    {
        foreach (var it in real)
        {
            Together(300, it);
            True(it.Place.CanTakeOut, "the menu says that there is room");
            True(it.Place.TakeOut(), "Move to taskbar");
            Settled();
            var other = real[1 - real.IndexOf(it)];
            True(it.Seen && it.Place.Sharing == 1 && it.Place.Stack == 0 && other.Place.Sharing == 2, "it lies by itself, the others together: " + State());
            True(it.Left > other.Left, "beside the stack it came from: " + it.Left + ", " + other.Left);
        }
    }

    // the line in the right-click menu, with the keys only. The menu gets the keys as from Windows, but is not shown.
    static void MenuKeys()
    {
        foreach (var it in real)
        {
            Together(300, it);
            var menu = new BarMenu();
            var place = it.Place;
            PillLines.Place(menu, true, place.Locked, place.HasHome, place.SetLocked, place.Reset);
            PillLines.Stack(menu, place.Sharing > 1, place.CanTakeOut, !place.Quiet, delegate(bool on) { place.SetQuiet(!on); }, delegate { place.TakeOut(); });
            var items = (System.Collections.IList)typeof(BarMenu).GetField("items", Any).GetValue(menu);
            Func<string> chosen = delegate { int i = (int)typeof(BarMenu).GetField("hover", Any).GetValue(menu); return i < 0 ? "" : (string)items[i].GetType().GetField("Label", Any).GetValue(items[i]); };
            Action<int> key = delegate(int code) { typeof(BarMenu).GetMethod("Message", Any).Invoke(menu, new object[] { (uint)0x100, new IntPtr(code), IntPtr.Zero, IntPtr.Zero }); };
            for (int n = 0; n < items.Count && chosen() != "Move to taskbar"; n++) key(40);
            True(chosen() == "Move to taskbar", "the arrow keys reach the line: " + chosen());
            True(place.Sharing == 3, "and going there does nothing yet");
            key(13);
            Settled();
            True(it.Seen && place.Sharing == 1 && place.Stack == 0, "Enter moves it to the taskbar: " + State());
        }
    }

    // a stack of two comes apart as a whole
    static void TwoOnly()
    {
        Together(300, real[0]);
        pills[0].Place.Stack = 0; pills[0].Place.TaskbarHome = 60000; Settled();
        True(real[0].Place.Sharing == 2, "two in a stack");
        int was = real[0].Place.TaskbarHome;
        TakeInHand(real[0]); Release(real[0]); Settled();
        True(real[0].Place.Stack == 0 && real[1].Place.Stack == 0, "neither is in a stack any more");
        True(real[1].Seen && real[1].Place.Sharing == 1 && !Shows(real[1].Place, "dots") && !Shows(real[0].Place, "dots"), "both are seen, without dots");
        True(real[1].Place.TaskbarHome == was, "the one left keeps the place of the stack");
        True(!real[0].Place.TakeOut(), "one that is alone cannot be taken out");
    }

    // clicks still do what they did
    static void Clicks()
    {
        Together(300, real[0]);
        string before = State();
        mouse = new BarApi.Spot { X = real[0].Left + 40, Y = Top + 25 };
        Press(real[0], false); Pump(30); Release(real[0]); Pump(300);
        var opened = typeof(DockPill).GetField("panelWanted", Any);
        True((int)opened.GetValue(real[0].Pill) == Panels.Apps, "a click opens the apps");
        opened.SetValue(real[0].Pill, Panels.None);
        Press(real[0], false); Pump(30); Release(real[0]); Pump(60); Press(real[0], true); Pump(30);
        True((int)opened.GetValue(real[0].Pill) == Panels.None, "a double click waits for the button");
        Release(real[0]); Pump(30);
        True((int)opened.GetValue(real[0].Pill) == Panels.Usage, "and then opens the usage");
        opened.SetValue(real[0].Pill, Panels.None);
        Settled();
        True(State() == before, "neither takes it out of its stack");

        Pump(3200); // a click long ago is forgotten when the pointer has left
        mouse.X = 1500; Pump(3400);
        mouse.X = real[0].Left + 40;
        Press(real[0], false); Move(real[0], 900); Release(real[0]); Settled();
        True(real[0].Place.Sharing == 3 && real[0].Place.Stack == 4711, "a first press that is dragged at once carries the whole stack: " + real[0].Place.Sharing);
    }

    // both programs end and start again
    static void Restart()
    {
        Together(300, real[1]);
        foreach (var each in real) typeof(DockPill).GetMethod("SavePosition", Any).Invoke(each.Pill, null);
        TakeInHand(real[1]); Release(real[1]); Settled();
        string before = State();
        foreach (var r in real) { r.Place.Leave(); r.Pill.Destroy(); }
        real.Clear();
        foreach (var fresh in new DockPill[] { new NetPill(), new PrayerPill() })
        {
            typeof(DockPill).GetMethod("LoadPosition", Any).Invoke(fresh, null);
            real.Add(new RealPill(fresh, fresh is NetPill ? "NetSpeedPill" : "NetSpeedPill prayers"));
        }
        Settled();
        True(real[1].Place.Sharing == 1 && real[1].Place.Stack == 0 && real[0].Place.Sharing == 2 && real[0].Place.Stack == 4711, "after a restart it is still by itself and the rest together: " + State());
        for (int i = 0; i < 2; i++) True(State().Split(';')[i].Split(',')[2] == before.Split(';')[i].Split(',')[2], "at the same home: " + State() + " for " + before);
    }

    // the hub reads two marks and sends one message
    static void FromTheHub()
    {
        Together(300, real[1]);
        True(BarApi.Read(real[1].Window, BarMap.SharesMark, 0) == 2 && BarApi.Read(real[0].Window, BarMap.SharesMark, 0) == 2, "the hub can see that they share a place, and that there is room");
        SendMessage(real[0].Window, BarApi.RegisterWindowMessage("PillHub.TakeOut"), IntPtr.Zero, IntPtr.Zero); // the one behind
        Settled();
        True(real[0].Seen && real[0].Place.Sharing == 1 && real[0].Place.Stack == 0 && real[1].Place.Sharing == 2, "the hub can move one to the taskbar, also one that is behind: " + State());
        True(BarApi.Read(real[0].Window, BarMap.SharesMark, 0) == 0, "and sees that it is by itself now");
        GivenBack();
    }

    // After the guide the hub puts the pills back where they were: moved ones, ones that nobody ever moved, stacks and locks.
    static void GivenBack()
    {
        var kept = OnBar.Pretend;
        OnBar.Pretend = tray;
        var ways = new Dictionary<string, Action>
        {
            { "both by themselves", delegate { Home(real[0], 20000, 0, 0); Home(real[1], 50000, 0, 0); } },
            { "in a stack", delegate { Together(300, real[1]); } },
            { "one that was never moved", delegate { Home(real[0], -1, 0, 0); Home(real[1], 50000, 0, 0); } },
            { "a locked one", delegate { Home(real[0], 20000, 0, 0); Home(real[1], 50000, 0, 0); Settled(); real[1].Place.SetLocked(true); } }
        };
        foreach (var way in ways)
        {
            foreach (var r in real) r.Place.SetLocked(false);
            way.Value();
            Settled();
            string was = State();
            var at = new List<OnBar.Place>();
            foreach (var r in real) at.Add(Told(r.Window).Lies);
            foreach (bool locked in new[] { false, true }) // also when they are locked somewhere else meanwhile
            {
                foreach (var r in real) r.Place.SetLocked(false);
                Home(real[0], 80000, 99, 1); Home(real[1], 80000, 99, 2);
                Settled();
                if (locked) foreach (var r in real) r.Place.SetLocked(true);
                Settled();
                True(State() != was && !Told(real[0].Window).Is(at[0]), way.Key + ": they lie somewhere else now: " + State());
                for (int i = 0; i < 12 && !(Told(real[0].Window).Is(at[0]) && Told(real[1].Window).Is(at[1])); i++)
                {
                    for (int k = 0; k < 2; k++) if (!Told(real[k].Window).Is(at[k])) Told(real[k].Window).Return(at[k]);
                    Settled();
                }
                True(State() == was, way.Key + (locked ? ", locked meanwhile" : "") + ": given back: " + was + " -> " + State());
            }
        }
        foreach (var r in real) r.Place.SetLocked(false);
        Together(300, real[1]);
        OnBar.Pretend = kept;
    }

    // A home is a part of the screen, and the hub knows it in whole pixels: so it is one that lies on a pixel, on any screen.
    static int OnPixel(int home) { double wide = BarApi.GetSystemMetrics(0); return home < 0 ? home : (int)Math.Round(Math.Round(home * wide / 100000) * 100000 / wide); }
    static void Home(RealPill r, int home, int stack, int turn) { r.Place.TaskbarHome = OnPixel(home); r.Place.Stack = stack; r.Place.Turn = turn; }

    static OnBar Told(IntPtr window) // what the hub reads of it
    {
        return OnBar.Read().Find(delegate(OnBar b) { return (IntPtr)typeof(OnBar).GetField("window", Any).GetValue(b) == window; });
    }

    // the places from left to right, each with those that lie there
    static string Places()
    {
        foreach (var p in pills) BarApi.SetWindowPos(p.Window, IntPtr.Zero, p.Place.X, 0, p.Width, High, 0x0004 | 0x0010); // a stand-in does not move its window itself
        var there = OnBar.Read();
        there.RemoveAll(delegate(OnBar b) { return b.Process != Process.GetCurrentProcess().Id; });
        string s = "";
        for (int i = 0; i < there.Count; i++) s += (i == 0 ? "" : there[i].With(there[i - 1]) ? "+" : " ") + (there[i].Title.Contains("prayers") ? "P" : there[i].Title.Contains("Net") ? "N" : there[i].Title.Substring(0, 1).Replace("P", "U"));
        return s;
    }

    // Dragged on the bar of the hub's window: beside another pill, onto it, out of a stack, and a whole stack at once.
    static void FromTheBarInTheHub()
    {
        OnBar.Pretend = tray;
        Action<IntPtr, IntPtr, int, string, string> put = delegate(IntPtr one, IntPtr other, int how, string leads, string what)
        {
            string before = Places();
            Told(one).Put(Told(other), how);
            Settled();
            True(Places() == leads, what + ": " + before + " -> " + Places() + ", not " + leads + "; " + State());
        };
        IntPtr n = real[0].Window, p = real[1].Window, u = pills[0].Window;
        foreach (var r in real) { r.Place.Stack = r.Place.Turn = 0; }
        pills[0].Place.Stack = pills[0].Place.Turn = 0;
        real[0].Place.TaskbarHome = 20000; real[1].Place.TaskbarHome = 40000; pills[0].Place.TaskbarHome = 60000;
        Settled();
        True(Places() == "N P U", "they lie side by side: " + Places());
        put(n, u, OnBar.After, "P U N", "to the end");
        put(n, p, OnBar.Before, "N P U", "to the start");
        put(u, p, OnBar.Before, "N U P", "between two others");
        put(u, n, OnBar.After, "N U P", "where it is already");
        put(u, p, OnBar.Onto, "N P+U", "onto another one");
        var told = Told(u);
        True(told.Shares && told.Fits && told.Front && !Told(p).Front, "the hub sees which one is in front, and that there is room beside it");
        put(n, p, OnBar.Before | OnBar.Whole, "N P+U", "one alone, asked for with its stack");
        put(p, n, OnBar.Before | OnBar.Whole, "P+U N", "the whole stack");
        put(p, u, OnBar.Onto, "P+U N", "onto its own stack changes nothing");
        put(n, u, OnBar.Onto, "N+P+U", "a third one");
        put(p, n, OnBar.After, "N+U P", "one leaves its stack to the right");
        put(u, p, OnBar.After, "N P U", "and another beside a third one");
        put(u, n, OnBar.Onto, "N+U P", "onto one farther away");
        put(u, n, OnBar.Before, "U N P", "it leaves to the left, and one alone is no stack");
        True(Told(n).Front && !Told(n).Shares && real[0].Place.Stack == 0, "and nothing of it is left");
        real[1].Place.SetLocked(true); Settled();
        put(p, u, OnBar.Before, "U N P", "a locked one stays");
        put(n, p, OnBar.After, "U P N", "others go around it");
        put(n, p, OnBar.Onto, "U N+P", "or onto it");
        put(n, u, OnBar.Before, "U N+P", "and then they are locked with it");
        real[1].Place.SetLocked(false); Settled();

        // whatever is asked for: it is done, or nothing changes; and nobody is lost
        var random = new Random(7);
        IntPtr[] all = { n, p, u };
        int done = 0;
        for (int i = 0; i < 60; i++)
        {
            IntPtr one = all[random.Next(3)], other = all[random.Next(3)];
            int how = random.Next(1, 4) | (random.Next(2) == 0 ? OnBar.Whole : 0);
            if (one == other) continue;
            string was = Places(), state = State();
            Told(one).Put(Told(other), how);
            for (int k = 0; k < 3; k++) { foreach (var r in real) r.Find(); foreach (var x in pills) x.Find(); Pump(15); }
            Pump(160);
            string now = Places();
            if (State() != state) done++;
            OnBar a = Told(one), b = Told(other);
            True(now.Replace(" ", "").Replace("+", "").Length == 3, "all three are there: " + now);
            if (was != now) True((how & 3) == OnBar.Onto ? a.With(b) : (how & 3) == OnBar.Before ? a.Left < b.Left : a.Left > b.Left, "it lies where it was put: " + was + " -> " + now + " by " + how);
        }
        True(done > 15, "many of them were possible: " + done);
        OnBar.Pretend = IntPtr.Zero;
    }

    // a place that cannot be read is no reason to stay away
    static void DamagedFiles()
    {
        foreach (string text in new[] { "", "taskb", "stack=\r\nturn=x\r\ntaskbar=99999999999\r\n", new string('\0', 200), "\uFFFD\u0001\u0002===\r\n=\r\nweight=-4\r\ndock=-7" })
        {
            foreach (string file in new[] { "position.txt", "prayer-position.txt" }) File.WriteAllText(Path.Combine(Store.Folder, file), text);
            foreach (var r in real)
            {
                r.Place.Stack = r.Place.Turn = 0; r.Place.TaskbarHome = -1; // as a program that has just started
                typeof(DockPill).GetMethod("LoadPosition", Any).Invoke(r.Pill, null);
            }
            Settled();
            True(real[0].Seen && real[1].Seen && real[0].Place.TaskbarHome == -1 && real[0].Place.Stack == 0, "with a damaged file it takes its usual place: " + State());
            typeof(DockPill).GetMethod("SavePosition", Any).Invoke(real[0].Pill, null);
            True(File.ReadAllText(Path.Combine(Store.Folder, "position.txt")).Contains("stack=0"), "and the next save makes it whole");
        }
    }
}
