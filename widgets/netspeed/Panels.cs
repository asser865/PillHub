// The second process, which shows the panels: WPF is too heavy to live in the pills for good. A pill starts it when the
// pointer rests on the pill, so the panel is made out of sight and a click only has to show it. It ends when the panel
// has closed, or a few seconds after the pointer has gone away without a click.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

static class Panels
{
    public const int None = 0, Apps = 1, Usage = 2, Prayers = 3;

    // what the two processes tell each other
    public const uint Ready = 0x8010;   // to the pill, with the window that listens here; the answer is the panel wanted
    public const uint State = 0x8011;   // to the pill: which panel is open now
    public const uint Leaving = 0x8012; // to the pill: about to end; the answer is 1 if a panel was asked for meanwhile
    public const uint Show = 0x8013;    // from the pill: show this panel, or none

    // kept out of line: inside Main it would bring all of WPF into the pill
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run(IntPtr pill, int usual) { new PanelHost(pill, usual).Run(); }
}

class PanelHost
{
    const double Patience = 3, Longest = 60; // seconds a panel is kept ready: after the pointer has gone, and at most

    readonly IntPtr pill;
    readonly System.Diagnostics.Process owner; // the program the pill belongs to; null when it had ended already
    readonly int usual; // the panel behind a single click
    Application app;
    HwndSource ear;
    Popup ready, open;
    int which; // what is open
    DateTime since, near;

    public PanelHost(IntPtr pill, int usual)
    {
        this.pill = pill;
        this.usual = usual;
        uint id;
        Native.GetWindowThreadProcessId(pill, out id);
        try { if (id != 0) owner = System.Diagnostics.Process.GetProcessById((int)id); }
        catch (ArgumentException) { }
    }

    public void Run()
    {
        if (usual == Panels.Apps) AppsPanel.AskEarly(); // Windows answers while the rest starts
        // Small windows like these gain nothing from the graphics card, and starting it up takes longer than all of
        // their drawing. It saves 40 MB too.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
        {
            Store.Log(e.Exception);
            e.Handled = open is PrayerPanel;
        };
        app.Startup += delegate
        {
            ear = new HwndSource(new HwndSourceParameters("NetSpeedPill panels") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            ear.AddHook(Hear);
            int wanted = Tell(Panels.Ready, ear.Handle);
            if (wanted != Panels.None) Show(wanted);
            else Prepare();
            var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            watch.Tick += delegate { Wait(); };
            watch.Start();
        };
        app.Run();
    }

    int Tell(uint message, IntPtr what)
    {
        IntPtr answer;
        return Native.SendMessageTimeout(pill, message, what, IntPtr.Zero, 2, 2000, out answer) == IntPtr.Zero ? 0 : (int)answer.ToInt64();
    }

    IntPtr Hear(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == (int)Panels.Show) { handled = true; Show(w.ToInt32()); }
        else if (message == 0x10) { handled = true; app.Shutdown(); }
        return IntPtr.Zero;
    }

    void Prepare()
    {
        since = near = DateTime.UtcNow;
        ready = Make(usual);
        ready.Prepare();
    }

    void Show(int wanted)
    {
        if (wanted == Panels.None)
        {
            if (open != null) open.Dismiss();
            return;
        }
        if (open != null && which == wanted) { Tell(Panels.State, new IntPtr(which)); open.TakeFocus(); return; }
        var before = open;
        Popup panel;
        if (wanted == usual && ready != null) { panel = ready; ready = null; }
        else
        {
            if (ready != null) { ready.Close(); ready = null; }
            panel = Make(wanted);
        }
        open = panel;
        which = wanted;
        panel.Going = delegate
        {
            if (open != panel) return;
            open = null;
            Tell(Panels.State, IntPtr.Zero);
        };
        panel.Closed += delegate
        {
            if (open != null) return;
            // the next click may follow soon
            if (Near() && ready == null) Prepare();
            else if (ready == null) Leave();
        };
        Tell(Panels.State, new IntPtr(which));
        panel.Open(before);
    }

    void Wait()
    {
        if (owner == null || owner.HasExited) { app.Shutdown(); return; } // a panel does not outlive its pill
        if (open != null) return;
        if (Near()) near = DateTime.UtcNow;
        bool gone = !Native.IsWindow(pill);
        if (gone || (DateTime.UtcNow - near).TotalSeconds > Patience || (DateTime.UtcNow - since).TotalSeconds > Longest) Leave();
    }

    bool Near()
    {
        Native.POINT p;
        Native.RECT r;
        return Native.GetCursorPos(out p) && Native.GetWindowRect(pill, out r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    // if the pill has asked for a panel in this very moment, its message is on the way
    void Leave() { if (Tell(Panels.Leaving, IntPtr.Zero) == 0) app.Shutdown(); }

    Popup Make(int kind)
    {
        if (kind == Panels.Apps)
        {
            var apps = new AppsPanel(pill);
            apps.Watch();
            apps.Ready();
            return apps;
        }
        if (kind == Panels.Usage)
        {
            var usage = Store.Empty();
            Store.Load(usage);
            int limit = Store.ReadLimit();
            var panel = new UsagePanel(pill, usage, delegate { return limit; }, delegate(int gb) { limit = gb; Store.WriteLimit(gb); });
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += delegate { if (Store.Load(usage)) panel.Refresh(); };
            panel.Closed += delegate { timer.Stop(); };
            timer.Start();
            return panel;
        }
        var prayers = new PrayerPanel(pill, PrayerSettings.Load(), PrayerTimes.LocalNow);
        var second = new DispatcherTimer(DispatcherPriority.Normal);
        // once a second, just after the second changes, so the countdown never skips or stutters
        second.Tick += delegate
        {
            second.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond);
            prayers.Tick();
        };
        second.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond);
        prayers.Closed += delegate { second.Stop(); };
        second.Start();
        return prayers;
    }
}
