// Opens the hub's window off the screen with the real pills, and saves pictures of its pages.
using System; using System.Collections.Generic; using System.IO; using System.Reflection; using System.Windows; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading;
static class Shots
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object Get(object o, string f) { return o.GetType().GetField(f, All).GetValue(o); }
    static void Wait(double s)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(s) };
        t.Tick += delegate { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }
    static void Save(Window w, string file)
    {
        Wait(0.4);
        var e = (FrameworkElement)w.Content;
        var r = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual();
        using (var c = v.RenderOpen()) { c.DrawRectangle(w.Background, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); c.DrawRectangle(new VisualBrush(e) { Viewbox = new Rect(0, 0, e.ActualWidth, e.ActualHeight), ViewboxUnits = BrushMappingMode.Absolute }, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        r.Render(v);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(file)) p.Save(s);
    }
    static void Colour(Window w, bool dark, byte red, byte green, byte blue) { w.GetType().GetMethod("Colour", All).Invoke(w, new object[] { dark, Color.FromRgb(red, green, blue) }); }
    static void Go(Window w, int place)
    {
        var m = w.GetType().GetMethod("Go", All);
        m.Invoke(w, new[] { Enum.ToObject(m.GetParameters()[0].ParameterType, place) });
    }
    static void Small(SetupWindow w, string problem, string file)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -5000; w.ShowInTaskbar = w.ShowActivated = false;
        ((Border)Get(w, "stage")).Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x5C, 0x7A), Color.FromRgb(0xC9, 0x8F, 0x6B), 75);
        Look.Put(w.Resources, true, Color.FromRgb(0x00, 0xB7, 0xC3));
        if (problem != null) { var t = (TextBlock)Get(w, "problem"); t.Text = problem; t.Visibility = Visibility.Visible; }
        w.Show(); w.UpdateLayout();
        w.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        Save(w, file);
        w.Close();
    }

    [STAThread] static void Main(string[] a)
    {
        // while the PC is locked there is no screen, and the pictures would be empty
        AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true);
        string root = a[0], to = a[1];
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; // as the hub draws
        // nothing is started or looked up on this PC: every pill only looks switched on
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        foreach (var id in new[] { "netspeed", "phonesend" }) hub.Config.Turn(id, true);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var w = new HubWindow(hub) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        // neither the wallpaper nor the folders of whoever takes them
        ((Border)Get(w, "desk")).Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x5C, 0x7A), Color.FromRgb(0xC9, 0x8F, 0x6B), 75);
        foreach (var id in new[] { "netspeed", "phonesend" }) typeof(Widget).GetField("Proc", All).SetValue(hub.Find(id), Os.Watched.Open(System.Diagnostics.Process.GetCurrentProcess().Id));
        Colour(w, true, 0x00, 0xB7, 0xC3); // the same on every PC
        w.Refresh();
        var list = (ListBox)Get(w, "list");
        if (a.Length > 2) // every page from its top to its end, in windows of three widths
        {
            w.MaxHeight = 3000;
            foreach (int width in new[] { 780, 1120, 1920 })
            {
                w.Width = width; w.Height = width == 780 ? 1300 : 1000;
                for (int i = 0; i < list.Items.Count; i++) { list.SelectedIndex = i; w.Refresh(); Save(w, to + "\\" + new[] { "interlude", "net-speed", "prayer-times", "phonesend", "pulsepill" }[i] + "-" + width + ".png"); }
                Go(w, 1); Save(w, to + "\\appearance-" + width + ".png");
                Go(w, 3); Save(w, to + "\\hub-settings-" + width + ".png");
            }
            w.Close();
            hub.End(false);
            return;
        }
        for (int i = 0; i < list.Items.Count; i++) { list.SelectedIndex = i; w.Refresh(); Save(w, to + "\\" + new[] { "interlude", "net-speed", "prayer-times", "phonesend", "pulsepill" }[i] + ".png"); }
        // the page Appearance: for all pills, for chosen ones that differ, light, and as small as the window gets
        Go(w, 1); Save(w, to + "\\appearance.png");
        var own = Path.Combine(root, "widgets", "netspeed", "position.txt");
        File.WriteAllText(own, "back=dark\r\noutline=50\r\n");
        hub.Config.Look = new[] { "netspeed/speed", "netspeed/prayer" };
        w.Refresh(); Save(w, to + "\\appearance-choose.png");
        Colour(w, false, 0x00, 0x67, 0xC0);
        w.Refresh(); Save(w, to + "\\appearance-light.png");
        Colour(w, true, 0, 183, 195);
        File.Delete(own);
        hub.Config.Look = new string[0];
        w.Width = w.MinWidth; w.Height = w.MinHeight; w.Refresh(); Save(w, to + "\\appearance-narrow.png");
        w.Width = 1120; w.Height = 700;
        // an update, a new pill, a copy outside and a fault
        hub.Offers = new List<Offer> { new Offer { Id = "pulse", Version = new Version(1, 9, 0), Notes = "Shows the temperature too." }, new Offer { Id = "coffee", Name = "Coffee timer", Description = "Counts down while it brews.", Version = new Version(1, 0, 0), IconData = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root, "widgets", "pulse", "icon.png"))) } };
        hub.HubOffer = new Offer { Id = "hub", Version = new Version(1, 9, 0), Notes = "" };
        hub.Find("interlude").Standalone = @"C:\Users\You\Downloads\Interlude\Interlude.exe";
        hub.Find("phonesend").Problem = "Its program file is missing. Your antivirus may have removed it.";
        list.SelectedIndex = 0; w.Refresh(); Save(w, to + "\\outside-copy.png");
        list.SelectedIndex = 3; w.Refresh(); Save(w, to + "\\problem.png");
        list.SelectedIndex = 4; w.Refresh(); Save(w, to + "\\update.png");
        w.GetType().GetMethod("AskToMoveIn", All).Invoke(w, new object[] { hub.Find("interlude") });
        Save(w, to + "\\question.png");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Collapsed;
        Go(w, 2); Save(w, to + "\\get-more-pills.png");
        typeof(Hub).GetField("Root", All).SetValue(hub, @"C:\Users\You\Documents\PillHub");
        Go(w, 3); Save(w, to + "\\hub-settings.png");
        typeof(Hub).GetField("Root", All).SetValue(hub, root);
        // the other colours, and as small as it gets
        list.SelectedIndex = 2;
        Colour(w, false, 0xFF, 0xE6, 0x00);
        w.Refresh(); Save(w, to + "\\light-odd-accent.png");
        Colour(w, false, 0x00, 0x67, 0xC0);
        w.Refresh(); Save(w, to + "\\light.png");
        Colour(w, true, 0x00, 0xB7, 0xC3);
        // as large as a maximized window on a screen of 1920 points at 125%
        w.Width = 1536; w.Height = 824; list.SelectedIndex = 0; w.Refresh(); Save(w, to + "\\wide.png");
        w.Width = w.MinWidth; w.Height = w.MinHeight;
        list.SelectedIndex = 1; w.Refresh(); Save(w, to + "\\narrow.png");
        // the tour for somebody new, and the question of a pill that has to be told something
        hub.Widgets.Find(delegate(Widget x) { return x.M.Id == "interlude"; }).Standalone = null;
        for (int step = 0; step < 4; step++)
        {
            w.GetType().GetMethod("ShowStep", All).Invoke(w, new object[] { step });
            Save(w, to + "\\tour-" + (step + 1) + ".png");
        }
        var prayers = hub.Find("netspeed");
        var prayer = prayers.M.Parts.Find(delegate(Part p) { return p.Id == "prayer"; });
        w.GetType().GetMethod("AskSetup", All).Invoke(w, new object[] { prayers, prayer, w.GetType().GetMethod("Asked", All).Invoke(w, new object[] { prayers, prayer }) });
        Save(w, to + "\\setup-prayer.png");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Collapsed;

        // nothing installed, nothing offered
        hub.Widgets = new List<Widget>(); hub.Offers = new List<Offer>(); hub.HubOffer = null;
        w.Refresh(); Save(w, to + "\\no-pills.png");

        // the installer, and removing
        var pills = new List<byte[]>();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "widgets"), "preview*.png", SearchOption.AllDirectories)) pills.Add(File.ReadAllBytes(file));
        Small(SetupWindow.ToInstall(null, new Version(1, 2, 0), true, pills), null, to + "\\install.png");
        Small(SetupWindow.ToInstall(new Version(1, 2, 0), new Version(1, 3, 0), false, pills), "PulsePill is still running. Close it, then try again.", to + "\\install-problem.png");
        Small(SetupWindow.ToRemove(pills), null, to + "\\remove.png");
        w.Close();
        hub.End(false);
    }
}
