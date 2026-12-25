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
        Wait(0.35);
        var e = (FrameworkElement)w.Content;
        var r = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual();
        using (var c = v.RenderOpen()) { c.DrawRectangle(w.Background, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); c.DrawRectangle(new VisualBrush(e), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        r.Render(v);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(file)) p.Save(s);
    }
    [STAThread] static void Main(string[] a)
    {
        string root = a[0], to = a[1];
        // nothing is started or looked up on this PC: every pill only looks switched on
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubShots", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        foreach (var id in new[] { "netspeed", "phonesend" }) hub.Config.Enabled.Add(id);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var w = new HubWindow(hub) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        var list = (ListBox)Get(w, "list");
        for (int i = 0; i < list.Items.Count; i++) { list.SelectedIndex = i; w.Refresh(); Save(w, to + "\\page" + i + ".png"); }
        // an update, a new pill, a copy outside and a fault
        hub.Offers = new List<Offer> { new Offer { Id = "pulse", Version = new Version(1, 3, 0), Notes = "Shows the temperature too." }, new Offer { Id = "coffee", Name = "Coffee timer", Description = "Counts down while it brews.", Version = new Version(1, 0, 0), IconData = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root, "widgets", "pulse", "icon.png"))) } };
        hub.HubOffer = new Offer { Id = "hub", Version = new Version(1, 1, 0), Notes = "" };
        hub.Find("interlude").Standalone = @"C:\Users\You\Downloads\Interlude\Interlude.exe";
        hub.Find("phonesend").Problem = "Its program file is missing. Your antivirus may have removed it.";
        for (int i = 0; i < list.Items.Count; i++) { list.SelectedIndex = i; w.Refresh(); Save(w, to + "\\state" + i + ".png"); }
        w.GetType().GetMethod("AskToMoveIn", All).Invoke(w, new object[] { hub.Find("interlude") });
        Save(w, to + "\\ask.png");
        ((Grid)Get(w, "cover")).Visibility = Visibility.Collapsed;
        list.SelectedItem = null;
        w.GetType().GetField("onSettings", All).SetValue(w, true);
        w.Refresh(); Save(w, to + "\\settings.png");
        w.Close();
        hub.End(false);
    }
}
