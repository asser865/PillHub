// The guide: each of its steps done in each way, skipped, without room, with a question, and with the user's own pills that are
// put back at the end. The pills are stand-ins: windows off the screen that write and hear what a pill does (src/shared/taskbar/BarPlace.cs).
// Nothing is started. Part of WindowTest; built with GUIDE, and with SIZES for the pictures and the five widths.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

static partial class WindowTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    // One pill on a taskbar with this many places. Beside each other by their homes; those with the same stack share one.
    sealed class Stand : IDisposable
    {
        public static readonly List<Stand> There = new List<Stand>();
        public static int Rooms = 9, Asked, Newest = 100;
        public static readonly Dictionary<string, Stand> Files = new Dictionary<string, Stand>(); // what each remembers while it is off
        public readonly string Name;
        public int Home = -1, Stack, Turn;
        public bool Locked, Lost; // Lost: no place for it
        readonly HwndSource source;
        static readonly uint put = RegisterWindowMessage("PillHub.Put"), takeOut = RegisterWindowMessage("PillHub.TakeOut"), home = RegisterWindowMessage("PillHub.NewHome"), stack = RegisterWindowMessage("PillHub.Stack"), locks = RegisterWindowMessage("PillHub.Lock");

        public Stand(string name)
        {
            Name = name;
            Stand was;
            if (Files.TryGetValue(name, out was)) { Home = was.Home; Stack = was.Stack; Turn = was.Turn; Locked = was.Locked; }
            Files[name] = this;
            source = new HwndSource(new HwndSourceParameters(name) { WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1, PositionX = -9000, PositionY = -9000 });
            source.AddHook(delegate(IntPtr h, int m, IntPtr x, IntPtr y, ref bool handled) { if (m >= 0xC000) Hear((uint)m, x, unchecked((int)y.ToInt64())); return IntPtr.Zero; });
            There.Add(this);
        }

        public int At { get { return Home >= 0 ? Home : 50000 + 1000 * Array.IndexOf(new[] { "N", "U", "P", "S" }, Name); } } // never moved: at the end
        List<Stand> Mates { get { return Stack == 0 ? new List<Stand> { this } : There.FindAll(s => s.Stack == Stack); } }

        void Hear(uint m, IntPtr x, int y)
        {
            if (m == home) Home = unchecked((int)x.ToInt64());
            else if (m == stack) { Stack = (int)x; Turn = y; }
            else if (m == locks) { if (x != IntPtr.Zero) Home = At; Locked = x != IntPtr.Zero; }
            else if (m == takeOut) { Asked++; Leave(1); }
            else if (m == put)
            {
                Asked++;
                var other = There.Find(s => s.source.Handle == x);
                if (Locked || other == null) return;
                if ((y & 3) == 3) Onto(other); else if ((y & 4) == 0 || Stack == 0) { Leave(0); Home = other.At + ((y & 3) == 1 ? -1 : 1); }
            }
            else return;
            Write();
        }

        // as a hand on the real taskbar does it
        public void Onto(Stand other)
        {
            if (other.Stack == 0) { other.Stack = ++Newest; other.Turn = 1; other.Home = other.At; }
            Stack = other.Stack;
            Home = other.Home;
            Turn = Mates.Max(s => s.Turn) + 1;
        }

        public void Leave(int by)
        {
            var left = Mates;
            if (left.Count > 1 && Places().Count >= Rooms) return; // no room beside it
            Home = At + by;
            Stack = Turn = 0;
            left.Remove(this);
            if (left.Count == 1) left[0].Stack = left[0].Turn = 0;
        }

        static List<List<Stand>> Places()
        {
            var places = new List<List<Stand>>();
            foreach (var s in There.OrderBy(s => s.At).ThenBy(s => s.Name))
            {
                var mine = s.Stack == 0 ? null : places.Find(p => p[0].Stack == s.Stack);
                if (mine == null) places.Add(new List<Stand> { s }); else mine.Add(s);
            }
            return places;
        }

        // On a full bar the last one shares by itself with another, unless that is locked: then it has no place.
        public static void Write()
        {
            var places = Places();
            foreach (var s in There) s.Lost = false;
            var tight = new HashSet<Stand>();
            while (places.Count > Rooms)
            {
                var last = places[places.Count - 1];
                places.Remove(last);
                var to = places.FindLast(p => !p.Exists(s => s.Locked));
                if (to == null) { foreach (var s in last) s.Lost = true; continue; }
                to.AddRange(last);
                foreach (var s in to) tight.Add(s);
            }
            bool room = places.Count < Rooms;
            Action<Stand, string, int?> mark = delegate(Stand s, string name, int? v) { SetProp(s.source.Handle, "PillHub." + name, v == null ? IntPtr.Zero : new IntPtr((1 << 24) + v.Value)); };
            foreach (var s in There)
            {
                int i = places.FindIndex(p => p.Contains(s)), left = -9000 + Math.Max(i, 0) * 200;
                bool shares = i >= 0 && places[i].Count > 1;
                SetWindowPos(s.source.Handle, IntPtr.Zero, left, -9000, 1, 1, 0x0004 | 0x0010);
                mark(s, "Pill", 16 + 32 + (s.Locked ? 1 : 0) + (s.Home < 0 ? 2 : 0));
                mark(s, "Home", Math.Max(0, s.Home));
                mark(s, "Stack", s.Stack);
                mark(s, "Turn", s.Turn);
                mark(s, "Shares", shares ? room ? 2 : 1 : (int?)null);
                mark(s, "Place", shares ? left : (int?)null);
                mark(s, "Front", shares ? s == places[i][places[i].Count - 1] ? 1 : 0 : (int?)null);
                mark(s, "NoRoom", s.Lost ? 1 : (int?)null);
            }
        }

        public static string All
        {
            get
            {
                Write();
                return string.Join(" ", There.OrderBy(s => s.Name).Select(s => s.Name + (s.Home < 0 ? "auto" : "" + s.Home) + "/" + s.Stack + "/" + s.Turn + (s.Locked ? "L" : "")));
            }
        }

        public void Dispose() { There.Remove(this); source.Dispose(); }
    }

    static HubWindow gw;
    static Hub gh;
    static string groot;
    static Widget silent, broken; // it runs and shows no pill yet; it does not start

    static readonly Dictionary<string, string> Signs1 = new Dictionary<string, string> { { "netspeed/speed", "N" }, { "netspeed/prayer", "P" }, { "pulse/", "U" }, { "phonesend/", "S" } };

    // a new window over a new hub, with these pills on
    static void Fresh(string on, Action before = null, bool keep = false)
    {
        if (gw != null) gw.Close();
        if (gh != null) gh.End(false);
        Wait(.02);
        foreach (var s in Stand.There.ToArray()) s.Dispose();
        if (!keep)
        {
            Stand.Files.Clear();
            foreach (var f in Directory.GetFiles(groot, "hub.json*")) File.Delete(f);
            foreach (var folder in Directory.GetDirectories(Path.Combine(groot, "widgets"))) foreach (var s in Manifest.Read(folder).Settings) if (!s.File.StartsWith("%")) File.Delete(SettingsFile.PathOf(folder, s));
        }
        Stand.Rooms = 9;
        Stand.Asked = 0;
        silent = broken = null;
        gh = new Hub(groot, Path.Combine(groot, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(groot, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(gh, null);
        var hub = gh;
        foreach (var w in gh.Widgets) foreach (var p in w.M.Parts) { string name; if (Signs1.TryGetValue(w.M.Id + "/" + p.Id, out name)) p.Window = name; }
        gh.Pretend = delegate(Widget w, bool runs)
        {
            var parts = w.M.Parts.FindAll(p => p.Preview != null);
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                foreach (var p in parts) foreach (var s in Stand.There.FindAll(x => x.Name == p.Window)) s.Dispose();
                if (runs && w != silent) foreach (var p in parts) if (hub.IsOn(w, p)) new Stand(p.Window);
                Stand.Write();
            }));
            if (runs && w == broken) { w.Problem = "Windows did not start it."; return null; }
            return runs ? Os.Watched.Open(System.Diagnostics.Process.GetCurrentProcess().Id) : null;
        };
        foreach (char one in on)
        {
            var pill = Signs1.First(x => x.Value == "" + one).Key.Split('/');
            var w = gh.Find(pill[0]);
            gh.Switch(w, w.M.Parts.Find(p => p.Id == pill[1]), true);
        }
        Until(delegate { Worked(); return Stand.There.Count == on.Length; }, "the pills are on");
        if (before != null) { before(); Stand.Write(); }
        gw = new HubWindow(gh) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        gw.Show();
        gw.Width = 1180; gw.Height = 750;
        gw.UpdateLayout();
    }

    // The worker has done all that it was asked for. The stand-ins answer meanwhile, as pills in their own programs do.
    static void Worked()
    {
        bool done = false;
        gh.Do(delegate { done = true; });
        for (var end = DateTime.UtcNow.AddSeconds(8); !done && DateTime.UtcNow < end; ) Wait(.02);
    }

    static string LookFile(string name, string key, out Setting field)
    {
        string id = Signs1.First(x => x.Value == name).Key.TrimEnd('/');
        var look = gh.Looks().Find(l => l.Id == id);
        field = look.Fields[key];
        return SettingsFile.PathOf(look.Program.Folder, field);
    }

    static void GiveLook(string name, string key, string value) // as in the menu of the pill
    {
        Setting field;
        File.AppendAllText(LookFile(name, key, out field), field.Key + "=" + value + "\r\n");
    }

    static Stand Of(string name) { return Stand.There.Find(s => s.Name == name); }
    static int StepNow { get { return (int)Get(gw, "step"); } }
    static bool IsDone { get { return (bool)Get(gw, "stepDone"); } }
    static IEnumerable<T> InBand<T>() where T : DependencyObject { gw.UpdateLayout(); return Find<T>((Border)Get(gw, "band")).ToList(); }
    static string Title1 { get { gw.UpdateLayout(); return string.Join(" | ", InBand<TextBlock>().Where(t => t.FontSize >= 18 && t.FontSize < 30 && t.FontFamily.Source.Contains("Bahnschrift")).Select(t => t.Text)); } }
    static bool BandSays(string part) { return InBand<TextBlock>().Any(t => t.Text.Contains(part)); }
    static Button InBand1(string label) { return InBand<Button>().FirstOrDefault(b => b.Content as string == label && b.IsVisible); }
    static object Row1(string name) { foreach (ListBoxItem i in ((ListBox)Get(gw, "list")).Items) { string own; if (Signs1.TryGetValue(Get(i.Tag, "Id") + "/" + Get(i.Tag, "PartId"), out own) && own == name) return i.Tag; } return null; }
    static object Call(string method, params object[] with) { return typeof(HubWindow).GetMethods(All).First(m => m.Name == method && m.GetParameters().Length == with.Length).Invoke(gw, with); }
    static string Toured { get { var c = new Config(Path.Combine(groot, "hub.json")); Worked(); c.Load(); return c.Toured ? "seen" : "not seen"; } }
    static bool Covered { get { return ((Grid)Get(gw, "cover")).Visibility == Visibility.Visible; } }

    static bool Until(Func<bool> so, string what, double most = 4)
    {
        var end = DateTime.UtcNow.AddSeconds(most);
        while (!so() && DateTime.UtcNow < end) Wait(.03);
        bool good = so();
        True(good, what + (gw == null ? "" : " (step " + StepNow + (IsDone ? ", done" : "") + ", " + Title1 + "; " + Stand.All + ")"));
        return good;
    }

    static void Click(string label)
    {
        var b = InBand1(label);
        True(b != null, "the band has \"" + label + "\" (" + Title1 + ")");
        if (b != null) Press(b);
    }

    static void Done1(int step, string title)
    {
        Until(delegate { return StepNow == step && IsDone && Title1 == title; }, "step " + step + " is done: " + title);
        True(InBand1("Skip the guide") == null && InBand1("Do it for me") == null, "and there is only one way on");
    }

    static void AtStep(int step, string title)
    {
        Until(delegate { return StepNow == step && !IsDone && Title1 == title; }, "step " + step + " waits: " + title);
        True(InBand<UserControl>().Any(m => AutomationProperties.GetName(m) == "Step " + step + " of 5"), "and says which of the five it is");
    }

    static CheckBox SwitchOf1(string name) { return Get(Row1(name), "Switch") as CheckBox; }
    static void Toggle1(string name) { var b = SwitchOf1(name); b.IsChecked = b.IsChecked != true; } // as a screen reader does it

    static void Escape()
    {
        gw.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(gw), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Wait(.05);
    }

    static void Begin1(string welcome, string start)
    {
        gw.ShowGuide();
        True(Covered && Says(gw, welcome), "it begins with: " + welcome);
        Press(gw, start);
        Until(delegate { return StepNow > 0; }, "the guide is open");
    }

    static void Keys1(string name, Key k) { True((bool)Call("Pressed", Row1(name), k, ModifierKeys.Control), "the key is taken"); }

    static void Drag1(string name, string to, double part)
    {
        Func<string, Rect> box = delegate(string n) { gw.UpdateLayout(); var i = (ListBoxItem)Get(Row1(n), "Item"); return i.TransformToVisual((Visual)Get(gw, "all")).TransformBounds(new Rect(i.RenderSize)); };
        var from = box(name); var goal = box(to);
        var at = new Point(from.Left + from.Width / 2, from.Top + 20);
        Call("Take", Row1(name), false, at);
        for (int i = 1; i <= 4; i++) Call("Carry", new Point(at.X + (goal.Left + goal.Width * part - at.X) * i / 4, at.Y));
        Call("LetGo");
    }

    // ---- a new user, step by step ----

    // the switch, the mouse and the page
    static void ByHand()
    {
        Fresh("");
        gw.Welcome();
        True(Covered && Says(gw, "Welcome to Pill Hub") && StepNow == 0, "a new user is welcomed");
        Press(gw, "Show me");
        AtStep(1, "Switch on a pill you like");
        True(!((UIElement)Get(gw, "allButton")).IsEnabled && !((UIElement)Get(gw, "hubButton")).IsEnabled, "nothing leads away from it");
        True(((Border)Get(Row1("N"), "Ring")).BorderBrush != Brushes.Transparent && ((UIElement)Get(gw, "lit")).Visibility != Visibility.Visible, "the switches are marked, not the bar");
        True(SwitchOf1("N") != null && SwitchOf1("S") != null && Row1("I") == null && !Words(gw).Contains("Have a .pill file?"), "the page has the pills, and nothing else");
        Toggle1("N");
        Done1(1, "There it is");
        True(gh.Config.IsOn("netspeed") && Of("N") != null && Of("P") == null, "and it is really on");
        Toggle1("N");
        AtStep(1, "Switch on a pill you like");
        Toggle1("N");
        Done1(1, "There it is");
        Click("Next");
        AtStep(2, "Now add a second one");
        Toggle1("U");
        Done1(2, "Two pills, two places");
        Click("Next");
        AtStep(3, "Drag one pill onto the other");
        True(((UIElement)Get(gw, "lit")).Visibility == Visibility.Visible && ((UIElement)Get(gw, "main")).Opacity < .5, "the bar is lit, and the page steps back");
        Drag1("N", "U", 1.05); Wait(.3);
        True(!IsDone && Of("N").Stack == 0, "beside it is not onto it");
        Drag1("N", "U", .5);
        Done1(3, "That is a stack");
        True(Of("N").Stack != 0 && Of("N").Stack == Of("U").Stack && ((UIElement)Get(gw, "main")).Opacity == 1, "they really share a place");
        Click("Next");
        AtStep(4, "Take one out again");
        var front = ((ListBox)Get(gw, "list")).Items.Cast<ListBoxItem>().First(i => i.Visibility == Visibility.Visible);
        string held = Signs1[Get(front.Tag, "Id") + "/" + Get(front.Tag, "PartId")];
        Drag1(held, held, 1.4);
        Done1(4, "Each has its own place again");
        True(Of("N").Stack == 0 && Of("U").Stack == 0, "both lie by themselves");
        Click("Next");
        AtStep(5, "Make it yours");
        var open = ((ListBoxItem)((ListBox)Get(gw, "list")).SelectedItem).Tag;
        string held1 = Signs1[Get(open, "Id") + "/" + Get(open, "PartId")];
        True(Get(gw, "at").ToString() == "Pill" && (string)Get(gw, "tab") == "Look", "the page Look of the first pill is open");
        True(!((ListBox)Get(gw, "tabs")).IsVisible && Find<Image>((DependencyObject)Get(gw, "who")).Any(i => i.IsVisible), "at the left is only the pill");
        Wait(.6);
        True(!IsDone, "looking at it does not count");
        Find<RadioButton>((ScrollViewer)Get(gw, "page")).First(r => AutomationProperties.GetName(r) == "Green").IsChecked = true;
        Done1(5, "That is your pill now");
        True(InBand1("Finish") != null && Toured == "not seen", "the last one finishes, and until then nothing is kept as seen");
        Click("Finish");
        True(Covered && StepNow == 0 && Says(gw, "You know it all now") && Says(gw, "Click a pill") && Says(gw, "Right-click it") && Says(gw, "The icon by the clock"), "three things to remember");
        True(OnSheet<Button>(gw).Any(b => AutomationProperties.GetName(b) == "Star on GitHub"), "and the star");
        Press(gw, "Done");
        True(!Covered && Toured == "seen" && ((UIElement)Get(gw, "allButton")).IsEnabled && ((ListBox)Get(gw, "tabs")).IsVisible, "done: it is gone, kept as seen, and the window is as always");
        True(((DispatcherTimer)Get(gw, "tick")).Interval.TotalSeconds == 2, "it looks as seldom as before");
        var first = gh.Looks().Find(l => l.Id == Signs1.First(x => x.Value == held1).Key.TrimEnd('/'));
        True(SettingsFile.Read(first.Program.Folder, first.Fields["colour"]) == "5036411", "the colour is saved, for the first pill");
    }

    static void ByKeyboard()
    {
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        Until(delegate { return FocusManager.GetFocusedElement(gw) == SwitchOf1("N"); }, "the keyboard is on the first switch");
        Toggle1("N"); Done1(1, "There it is"); Click("Next"); AtStep(2, "Now add a second one");
        Until(delegate { return FocusManager.GetFocusedElement(gw) is CheckBox && ((CheckBox)FocusManager.GetFocusedElement(gw)).IsChecked != true; }, "and on the next one that is off");
        Toggle1("U"); Done1(2, "Two pills, two places"); Click("Next"); AtStep(3, "Drag one pill onto the other");
        Until(delegate { return FocusManager.GetFocusedElement(gw) is ListBoxItem; }, "then on a pill of the bar");
        Keys1("N", Key.Down); Done1(3, "That is a stack"); Click("Next"); AtStep(4, "Take one out again");
        var on = Until(delegate { return FocusManager.GetFocusedElement(gw) is ListBoxItem; }, "and on the stack") ? ((ListBoxItem)FocusManager.GetFocusedElement(gw)).Tag : Row1("N");
        True((bool)Call("Pressed", on, Key.Up, ModifierKeys.Control), "Ctrl and up");
        Done1(4, "Each has its own place again"); Click("Next"); AtStep(5, "Make it yours");
        Until(delegate { return FocusManager.GetFocusedElement(gw) is RadioButton; }, "and on the first colour");
        foreach (var b in InBand<Button>()) True(b.IsTabStop && b.FocusVisualStyle != null, "Tab reaches " + b.Content);
        foreach (var c in InBand<UserControl>()) True(AutomationProperties.GetName(c) != "", "the parts of the band have names");
        True(InBand<UserControl>().Any(c => AutomationProperties.GetName(c) == "Guide") && InBand<TextBlock>().Count(t => AutomationProperties.GetLiveSetting(t) == AutomationLiveSetting.Polite) == 2, "a screen reader finds it, and hears new words");
        Escape();
        True(StepNow == 0 && !Covered && Toured == "seen", "Escape ends it");
    }

    static void ByItself()
    {
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        var done = new[] { "There it is", "Two pills, two places", "That is a stack", "Each has its own place again", "That is your pill now" };
        for (int s = 1; s <= 5; s++)
        {
            Until(delegate { return StepNow == s && !IsDone; }, "step " + s);
            Click("Do it for me");
            Done1(s, done[s - 1]);
            if (s == 1) True(Of("N") != null && Of("P") == null, "first the one that asks nothing");
            if (s == 2) True(Of("U") != null, "and the next one");
            if (s == 3) True(Of("N").Stack != 0 && Of("N").Stack == Of("U").Stack, "it really stacks them");
            if (s == 4) True(Of("N").Stack == 0 && Of("U").Stack == 0, "and takes one out");
            Click(s < 5 ? "Next" : "Finish");
        }
        Press(gw, "Done");
        True(Toured == "seen", "seen to the end");
    }

    // nothing is done in the window: the pills are moved on the real taskbar, by their own menus and with the mouse
    static void OnTheTaskbar()
    {
        Fresh("NU");
        Begin1("The guide, with your own pills", "Start");
        AtStep(3, "Drag one pill onto the other");
        Of("N").Onto(Of("U")); Stand.Write();
        Done1(3, "That is a stack");
        Of("N").Leave(1); Stand.Write();
        AtStep(3, "Drag one pill onto the other");
        Of("N").Onto(Of("U")); Stand.Write();
        Done1(3, "That is a stack");
        Click("Next");
        AtStep(4, "Take one out again");
        Of("U").Leave(1); Stand.Write();
        Done1(4, "Each has its own place again");
        Click("Next");
        AtStep(5, "Make it yours");
        GiveLook("U", "size", "3");
        Done1(5, "That is your pill now");
        Escape();
        Press(gw, "Keep them like this");
    }

    // ---- leaving it ----

    static void Skipping()
    {
        Fresh("");
        gw.Welcome();
        Press(gw, "I will look around myself");
        True(!Covered && StepNow == 0 && Toured == "seen", "somebody who looks around alone is not asked again");
        Fresh("");
        gw.Welcome();
        Escape();
        True(!Covered && StepNow == 0 && Toured == "seen", "and Escape says the same");
        for (int until = 1; until <= 5; until++)
        {
            Fresh("");
            Begin1("Welcome to Pill Hub", "Show me");
            for (int s = 1; s < until; s++)
            {
                Until(delegate { return StepNow == s; }, "step " + s);
                Click("Do it for me");
                Until(delegate { return IsDone; }, "step " + s + " is done");
                Click("Next");
            }
            Until(delegate { return StepNow == until; }, "step " + until);
            Wait(.05);
            string was = Stand.All;
            if (until % 2 == 0) Escape(); else Click("Skip the guide");
            True(StepNow == 0 && !Covered && ((UIElement)Get(gw, "band")).Visibility != Visibility.Visible, "it is skipped at step " + until);
            True(Toured == "seen" && Stand.All == was, "kept as seen, and the pills stay as they are");
            True(((UIElement)Get(gw, "main")).Opacity == 1 && ((UIElement)Get(gw, "lit")).Visibility != Visibility.Visible && ((UIElement)Get(gw, "addButton")).IsEnabled, "nothing of it is left on the window");
        }
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        Click("Do it for me"); Until(delegate { return IsDone; }, "one pill is on");
        gw.Close();
        True(Toured == "not seen" && Of("N") != null, "a window that is closed in the middle: the pill stays, and the guide comes again");
        gw = null;
    }

    // ---- what can be in the way ----

    static void City()
    {
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        Toggle1("P");
        Until(delegate { return Title1 == "Which city are you in?" && Of("P") != null; }, "the pill is on, and asks in the band");
        True(!Covered && !IsDone && InBand1("Next") == null && InBand1("Skip the guide") != null, "the step waits for the answer, without a sheet over it");
        Wait(.7);
        True(!IsDone, "also after a while");
        Toggle1("P");
        AtStep(1, "Switch on a pill you like");
        Toggle1("P");
        Until(delegate { return Title1 == "Which city are you in?"; }, "it asks again");
        var combo = InBand<ComboBox>().First();
        True(AutomationProperties.GetName(combo) != "", "the list has a name");
        var setting = gh.Find("netspeed").M.Settings.Find(s => s.Key == "City");
        combo.SelectedIndex = setting.Options.FindIndex(o => o.Value == "London");
        Click("Save");
        Done1(1, "There it is");
        Worked();
        True(SettingsFile.Read(gh.Find("netspeed").Folder, setting) == "London", "and the city is saved");
        Escape();
    }

    static void NoRoom()
    {
        Fresh("");
        Stand.Rooms = 1;
        Begin1("Welcome to Pill Hub", "Show me");
        Click("Do it for me"); Done1(1, "There it is"); Click("Next"); AtStep(2, "Now add a second one");
        Click("Do it for me");
        Until(delegate { return Title1 == "Your taskbar has no free place"; }, "it says that there is no room");
        True(BandSays("PulsePill is on, but there is no room to show it. Let it share a place with Net speed.") && !IsDone, "and names both");
        Click("Let them share");
        Done1(3, "That is a stack");
        Click("Next");
        Until(delegate { return StepNow == 4 && Title1 == "There is no room beside the stack"; }, "none can be taken out now");
        Click("Go on");
        AtStep(5, "Make it yours");
        Escape();

        // nobody to share with: the first one is locked
        Fresh("N", delegate { Of("N").Locked = true; Of("N").Home = 100; Stand.Rooms = 1; });
        Begin1("The guide, with your own pills", "Start");
        AtStep(2, "Now add a second one");
        Toggle1("U");
        Until(delegate { return Title1 == "Your taskbar has no free place"; }, "a pill without any place");
        True(InBand1("Let them share") == null && BandSays("Close an app"), "it says what helps");
        Stand.Rooms = 2; Stand.Write();
        Done1(2, "Two pills, two places");
        Escape();
        Press(gw, "Put my pills back as they were");
        Until(delegate { Worked(); return Of("U") == null; }, "the new one is off again");
    }

    static void OtherTroubles()
    {
        // PhoneSend asks for the phone in a window of its own, and has no pill until then
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        silent = gh.Find("phonesend");
        Toggle1("S");
        Until(delegate { return Title1 == "PhoneSend needs your phone first"; }, "it says why nothing is on the bar", 8);
        True(!IsDone && BandSays("For this guide, switch on another pill.") && !Covered, "and how to go on");
        Toggle1("N");
        Done1(1, "There it is");
        Click("Next"); AtStep2(2);
        Click("Skip the guide");
        True(gh.Config.IsOn("phonesend"), "PhoneSend stays on");

        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        broken = gh.Find("pulse");
        Toggle1("U");
        Until(delegate { return Title1 == "PulsePill did not start"; }, "a pill that does not start");
        True(BandSays("Windows did not start it."), "with the reason");
        Click("Switch it off");
        AtStep(1, "Switch on a pill you like");
        Escape();

        Fresh("NU", delegate { Of("N").Locked = Of("U").Locked = true; Of("N").Home = 100; Of("U").Home = 200; });
        string was = Stand.All;
        Begin1("The guide, with your own pills", "Start");
        Until(delegate { return Title1 == "Your pills are locked"; }, "locked pills cannot be moved");
        Click("Unlock them");
        AtStep(3, "Drag one pill onto the other");
        Click("Do it for me");
        Done1(3, "That is a stack");
        Toggle2("U");
        AtStep(2, "Now add a second one");
        Escape();
        Press(gw, "Put my pills back as they were");
        Until(delegate { Worked(); return Stand.All == was; }, "and at the end they are locked where they were: " + was);
    }

    static void AtStep2(int step) { Until(delegate { return StepNow == step && !IsDone; }, "step " + step); }
    static void Toggle2(string name) { Call("Turn", Row1(name), false); } // the switch is not on the page of every step

    // ---- the user's own pills ----

    static string Everything() // all that is to be put back
    {
        Worked();
        string s = Stand.All + " on:" + string.Join(",", gh.Widgets.SelectMany(w => w.M.Parts.Where(p => gh.IsOn(w, p)).Select(p => w.M.Id + "/" + p.Id)));
        foreach (var look in gh.Looks()) foreach (var f in look.Fields.Values) s += " " + SettingsFile.Read(look.Program.Folder, f);
        return s;
    }

    static void Mine() // three pills: one that was moved, two in a stack with a look of their own, one never moved
    {
        Of("U").Home = 3000; Of("P").Onto(Of("U")); Of("P").Locked = Of("U").Locked = false;
        GiveLook("U", "colour", "5941759");
        GiveLook("N", "size", "2");
    }

    static void Change1() // everything that can be changed in the guide
    {
        AtStep(3, "Drag one pill onto the other");
        Click("Do it for me"); Done1(3, "That is a stack"); Click("Next");
        AtStep(4, "Take one out again");
        Click("Do it for me"); Done1(4, "Each has its own place again"); Click("Next");
        AtStep(5, "Make it yours");
        Click("Do it for me"); Done1(5, "That is your pill now");
        Until(delegate { Worked(); return Of("U") != null && Of("N") != null; }, "a program that got another look is back");
        Of("U").Home = 9; Of("N").Locked = true; Stand.Write();
        Toggle2("P");
        Until(delegate { Worked(); return Of("P") == null; }, "one is switched off as well");
        gh.Switch(gh.Find("phonesend"), gh.Find("phonesend").M.Parts[0], true);
        Until(delegate { Worked(); return Of("S") != null; }, "and another one on");
    }

    static void Again()
    {
        Fresh("NUP", Mine);
        string was = Everything();
        gw.ShowGuide();
        True(Says(gw, "You have three pills already, so it starts with stacking. At the end you choose: keep what you changed, or put everything back as it is now."), "it says how it goes");
        Press(gw, "Start");
        Until(delegate { return StepNow == 3; }, "it begins with stacking");
        Change1();
        True(Everything() != was, "much is different now");
        Click("Finish");
        True(Says(gw, "You know it all now"), "the end");
        Press(gw, "Put my pills back as they were");
        Until(delegate { return Everything() == was; }, "order, stacks, look, and which are on: all as before: " + was, 8);
        Worked();
        True(gh.Config.Guide == null && !File.ReadAllText(Path.Combine(groot, "hub.json")).Contains("\"guide\"") && Toured == "seen", "and nothing of it is remembered any more");

        Fresh("NUP", Mine);
        Begin1("The guide, with your own pills", "Start");
        Change1();
        Click("Finish");
        string now = Everything();
        Press(gw, "Keep them like this");
        Wait(.5);
        True(Everything() == now && gh.Config.Guide == null, "or they are kept as they are now");

        Fresh("NU");
        Begin1("The guide, with your own pills", "Start");
        AtStep(3, "Drag one pill onto the other");
        Escape();
        True(!Covered && StepNow == 0, "whoever changed nothing is asked nothing");
        Begin1("The guide, with your own pills", "Start");
        AtStep(3, "Drag one pill onto the other");
        was = Everything();
        Click("Do it for me"); Done1(3, "That is a stack"); Click("Next"); AtStep(4, "Take one out again");
        Click("Skip the guide");
        True(Covered && Says(gw, "Keep what you changed?"), "whoever did is asked");
        Escape();
        Until(delegate { return Everything() == was; }, "and Escape there changes it back");
    }

    static void InTheMiddle()
    {
        Fresh("NUP", Mine);
        string was = Everything();
        Begin1("The guide, with your own pills", "Start");
        Change1();
        gw.Close();
        Until(delegate { return Everything() == was; }, "the window was closed in the middle, and the pills are as before", 8);
        gw = null;

        // the hub is ended by force: the next one finds what is in hub.json
        Fresh("NUP", Mine);
        was = Everything();
        Begin1("The guide, with your own pills", "Start");
        Change1();
        string then = Everything(), file = File.ReadAllText(Path.Combine(groot, "hub.json"));
        gw.Close(); gw = null;
        Until(delegate { return Everything() == was; }, "as before", 8);
        var old = then.Split(' ');
        Of("U").Home = 9; Of("U").Stack = Of("P").Stack = Of("U").Turn = Of("P").Turn = 0; Of("N").Locked = true; Of("N").Home = 77; Stand.Write();
        Worked();
        gh.End(false); gh = null;
        Wait(.05);
        File.WriteAllText(Path.Combine(groot, "hub.json"), file);
        Fresh("", null, true);
        True(gh.Config.Guide != null, "it is still written down");
        typeof(Hub).GetMethod("Do", All).Invoke(gh, new object[] { new Action(delegate { foreach (var w in gh.Widgets) if (gh.Config.IsOn(w.M.Id)) typeof(Hub).GetMethod("StartNow", All).Invoke(gh, new object[] { w }); }) });
        Until(delegate { Worked(); return Stand.There.Count > 2; }, "the pills run again");
        gh.Do(delegate { typeof(Hub).GetMethod("AfterGuide", All).Invoke(gh, null); });
        Until(delegate { return Everything() == was; }, "and the next start puts them back: " + was, 8);
        True(gh.Config.Guide == null, "once");
    }

    // where it begins, with what there is
    static void Beginnings()
    {
        Fresh("N");
        gw.ShowGuide();
        True(OnSheet<TextBlock>(gw).Any(t => t.Text.StartsWith("You have one pill already, so it starts with a second one.")), "one pill is on");
        Press(gw, "Start");
        AtStep(2, "Now add a second one");
        Escape();
        Fresh("NUPS");
        Begin1("The guide, with your own pills", "Start");
        AtStep(3, "Drag one pill onto the other");
        Escape();
        Fresh("NU", delegate { Of("N").Onto(Of("U")); });
        gw.ShowGuide();
        True(OnSheet<TextBlock>(gw).Any(t => t.Text.Contains("so it starts with taking one out of its stack")), "both are in a stack");
        Press(gw, "Start");
        AtStep(4, "Take one out again");
        Of("U").Leave(1); Stand.Write();
        Done1(4, "Each has its own place again");
        Escape();
        Press(gw, "Put my pills back as they were");
        Until(delegate { Worked(); return Of("N").Stack != 0 && Of("N").Stack == Of("U").Stack; }, "the stack is there again");
        // somebody asks for a page meanwhile, from the icon beside the clock
        Begin1("The guide, with your own pills", "Start");
        AtStep(4, "Take one out again");
        gw.ShowReport();
        True(StepNow == 4 && Get(gw, "at").ToString() == "All", "the guide stays open");
        Escape();
        Until(delegate { return Get(gw, "at").ToString() == "Report"; }, "and the page comes after it");
    }

    static void Quiet()
    {
        Look.AskedMoves = false;
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        for (int s = 1; s <= 5; s++)
        {
            Until(delegate { return StepNow == s && !IsDone; }, "step " + s);
            True(((System.Collections.ICollection)Get(gw, "films")).Count == 0, "Windows shows no animations: a still picture in step " + s);
            Click("Do it for me"); Until(delegate { return IsDone; }, "done");
            True(((System.Collections.ICollection)Get(gw, "films")).Count == 0, "and the tick stands still too");
            if (s < 5) Click("Next");
        }
        Look.AskedMoves = true;
        Fresh("");
        Begin1("Welcome to Pill Hub", "Show me");
        True(((System.Collections.ICollection)Get(gw, "films")).Count > 0, "else it moves");
        Escape();
        True(((System.Collections.ICollection)Get(gw, "films")).Count == 0, "and nothing moves unseen afterwards");
        Look.AskedMoves = null;
    }

    // ---- how it looks ----

    // all words of it are inside, whole, and not on top of something else
    static void Room1(FrameworkElement of, string where)
    {
        gw.UpdateLayout();
        var parts = new List<KeyValuePair<string, Rect>>();
        foreach (var t in Find<FrameworkElement>(of).Where(x => x is TextBlock || x is Button || x is ComboBox))
        {
            if (!t.IsVisible || t is TextBlock && (((TextBlock)t).Text == "" || Find1<Button>(of, t) != null || Find1<ComboBox>(of, t) != null)) continue;
            var box = t.TransformToAncestor(of).TransformBounds(new Rect(t.RenderSize));
            string name = t is TextBlock ? ((TextBlock)t).Text : t is Button ? "" + ((Button)t).Content : "the list";
            True(box.Left >= 0 && box.Top >= 0 && box.Right <= of.ActualWidth + .6 && box.Bottom <= of.ActualHeight + .6, where + ": inside: " + name + " " + box + " of " + of.RenderSize);
            var text = t as TextBlock;
            if (text != null)
            {
                True(LayoutInformation.GetLayoutClip(text) == null && text.DesiredSize.Height - text.Margin.Top - text.Margin.Bottom <= text.ActualHeight + 1, where + ": not cut off: " + name);
                if (text.TextWrapping != TextWrapping.NoWrap) foreach (var word in text.Text.Split(' ')) True(Measured(word, text) <= text.ActualWidth * 1.02 + 1.5, where + ": no word is broken: " + word);
            }
            foreach (var other in parts) { var both = Rect.Intersect(box, other.Value); True(both.IsEmpty || both.Width < 1 || both.Height < 1, where + ": \"" + name + "\" is not on \"" + other.Key + "\""); }
            parts.Add(new KeyValuePair<string, Rect>(name, box));
        }
        True(parts.Count > 1, where + ": there is something to read");
    }

    static void GuideLooks(string folder)
    {
        Fresh("");
        AnyWidth(gw);
        Look.AskedMoves = true;
        Action<string> look = delegate(string name)
        {
            for (int d = 0; d < 2; d++)
            {
                Look.Asked = d == 0;
                foreach (double width in Widths)
                {
                    gw.Width = width; gw.Height = width == Widths[0] ? gw.MinHeight : 700;
                    gw.Refresh(); gw.UpdateLayout();
                    string where = name + " at " + width + (d == 0 ? ", dark" : ", light");
                    if (Covered) { var sheet = (FrameworkElement)((Grid)Get(gw, "cover")).Children[0]; Room1(sheet, where); True(sheet.ActualHeight <= gw.ActualHeight - 8 && sheet.ActualWidth <= gw.ActualWidth - 8, where + ": the sheet fits"); }
                    else
                    {
                        var band = (FrameworkElement)Get(gw, "band");
                        Room1(band, where);
                        True(band.ActualHeight < 160, where + ": the band leaves room for the page: " + band.ActualHeight);
                        Fits(gw, where);
                    }
                    if (folder != null && (d == 0 ? width == 780 || width == 2560 : width == 1120)) Save(gw, Path.Combine(folder, "guide " + name + " " + width + (d == 0 ? " dark" : " light") + ".png"));
                }
            }
            Look.Asked = true;
            gw.Width = 1180; gw.Height = 700; gw.Refresh();
            if (folder != null) Save(gw, Path.Combine(folder, "guide " + name + ".png"));
        };
        gw.ShowGuide(); look("0 welcome"); Press(gw, "Show me");
        AtStep(1, "Switch on a pill you like"); look("1 switch on");
        Toggle1("P"); Until(delegate { return Title1 == "Which city are you in?"; }, "the city"); look("1 city");
        Toggle1("P"); AtStep(1, "Switch on a pill you like");
        Toggle1("N"); Done1(1, "There it is"); look("1 done"); Click("Next");
        AtStep(2, "Now add a second one"); look("2 second one");
        Stand.Rooms = 1; Toggle1("U"); Until(delegate { return Title1 == "Your taskbar has no free place"; }, "no room"); look("2 no room");
        Stand.Rooms = 9; Stand.Write(); Done1(2, "Two pills, two places"); look("2 done"); Click("Next");
        AtStep(3, "Drag one pill onto the other"); look("3 stack");
        Keys1("N", Key.Down); Done1(3, "That is a stack"); ((UIElement)Get(gw, "word")).Visibility = Visibility.Collapsed; look("3 done"); Click("Next");
        AtStep(4, "Take one out again"); look("4 take out");
        Click("Do it for me"); Done1(4, "Each has its own place again"); look("4 done"); Click("Next");
        AtStep(5, "Make it yours"); look("5 make it yours");
        Click("Do it for me"); Done1(5, "That is your pill now"); look("5 done"); Click("Finish");
        look("6 end"); Press(gw, "Done");
        gw.ShowGuide(); look("7 again"); Press(gw, "Start");
        AtStep(3, "Drag one pill onto the other"); Click("Do it for me"); Done1(3, "That is a stack"); Click("Next"); AtStep(4, "Take one out again");
        Click("Skip the guide"); look("8 keep or not"); Press(gw, "Put my pills back as they were");
        Look.Asked = null; Look.AskedMoves = null;
    }

    static void Guide(string root, string folder)
    {
        groot = root;
        foreach (var exe in Directory.GetFiles(Path.Combine(root, "widgets"), "*.exe", SearchOption.AllDirectories)) File.Delete(exe); // so that none can start
        string only = Environment.GetEnvironmentVariable("PILL_GUIDE");
#if LOOKS
        GuideLooks(folder);
#else
#if MINE
        var tests = new Action[] { Again, InTheMiddle, Beginnings, OtherTroubles };
#else
        var tests = new Action[] { ByHand, ByKeyboard, ByItself, OnTheTaskbar, Skipping, City, NoRoom, Quiet };
#endif
        foreach (var test in tests)
        {
            if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), test.Method.Name) < 0) continue;
            int was = bad;
            try { test(); }
            catch (Exception e) { bad++; Console.WriteLine("FAIL  " + test.Method.Name + " ended: " + e); }
            if (bad > was) Console.WriteLine("      in " + test.Method.Name);
        }
#endif
        if (gw != null) gw.Close();
        if (gh != null) gh.End(false);
        foreach (var s in Stand.There.ToArray()) s.Dispose();
    }
}
