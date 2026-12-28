// Pill Hub: one place for all pills. Build with build.ps1 (uses the C# compiler that ships with Windows).
//
// In the background there is only an icon by the clock. The window needs WPF, which is heavy, so when it closes the
// hub starts itself afresh without it and lets the running pills be: the new copy finds them again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")] // without it no modern encryption

static class Program
{
    public const string Catalog = "https://github.com/asser865/PillHub/releases/download/store/catalog.json";

    [STAThread]
    static int Main(string[] args)
    {
        string root = null, catalog = null, open = null, pill = null, trial = null, goOn = "", takenBack = null;
        Version faulty = null;
        bool background = false, uninstall = false, quiet = false;
        int after = 0;
        for (int i = 0; i < args.Length; i++)
        {
            string next = i + 1 < args.Length ? args[i + 1] : null;
            if (args[i] == "--background") background = true;
            else if (args[i] == "--after" && next != null) { int.TryParse(next, out after); i++; }
            else if (args[i] == "--root" && next != null) { root = next; i++; }       // for trying things out
            else if (args[i] == "--catalog" && next != null) { catalog = next; i++; } // the same
            else if (args[i] == "--trial" && next != null) { trial = next; i++; }     // the same, for an installed copy
            else if (args[i] == "--uninstall") uninstall = true;
            else if (args[i] == "--quiet") quiet = true;
            else if (args[i] == "--show" && next != null) { pill = next; i++; } // open the window at this pill
            else if (args[i] == "--go-on" && next != null) { goOn = next; i++; } // updates that the copy before did not finish
            else if (args[i] == "--taken-back") takenBack = "The new Pill Hub does not run on this PC, so the version you had is back.";
            else if (args[i] == "--faulty" && next != null) { faulty = Manifest.ReadVersion(next); i++; }
            else if (args[i].EndsWith(".pill", StringComparison.OrdinalIgnoreCase)) open = Path.GetFullPath(args[i]);
        }
        Os.SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); // only allowed before the first control
        string exe = Assembly.GetExecutingAssembly().Location;
        root = root ?? Path.GetDirectoryName(exe);
        var site = Site.At(trial);
        if (uninstall) return Uninstall(site, root, quiet);

        Log.File = Path.Combine(root, "log.txt");
        var newVersion = new Trial(exe, Hub.Version, null);
        if (!newVersion.Enter(args)) return 0; // the version from before has taken over
        EventWaitHandle begun;
        if (after != 0 && EventWaitHandle.TryOpenExisting(App.BegunName(after), out begun)) using (begun) begun.Set();
        Log.WatchApp();
        AppDomain.CurrentDomain.UnhandledException += delegate { newVersion.Crashed(); }; // before this line the copy that it follows looks after it
        using (var before = Os.Watched.Open(after)) // the copy that this one follows
            if (before != null) before.Ended(20000);

        if (!CanWrite(root))
        {
            MessageBox.Show("Pill Hub cannot save anything in this folder:\n" + root + "\n\nIf you opened it inside the ZIP, extract the ZIP first. Otherwise move the folder somewhere of your own, such as Documents.", "Pill Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        var hub = new Hub(root, exe) { Trial = newVersion, Faulty = faulty, CatalogUrl = catalog ?? Catalog, Site = site, Unfinished = goOn, HubProblem = takenBack };
        if (trial != null) hub.RunKey = site.RunKey;
        bool first;
        using (new Mutex(true, @"Local\PillHub." + hub.Key, out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PillHub.Show." + hub.Key))
        using (var quit = Installed.QuitSign(root))
        {
            if (pill != null) hub.AskToShow(pill);
            if (!first)
            {
                newVersion.NotCounted();
                if (open != null) hub.AskToShow(open);
                Os.AllowSetForegroundWindow(-1);
                show.Set();
                return 0;
            }
            // a \ before the closing " would take its meaning away
            string same = "--root \"" + (hub.Root.EndsWith("\\") ? hub.Root + "\\" : hub.Root) + "\"" + (catalog == null ? "" : " --catalog \"" + catalog + "\"") + site.Args;
            hub.SameArgs = same;
            new App(hub, show, quit, same).Run(!background, open);
        }
        return 0;
    }

    // asked for by Windows' own list of apps
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Uninstall(Site site, string root, bool quiet)
    {
        if (!Installed.IsHere(site, root))
        {
            if (!quiet) MessageBox.Show("This copy of Pill Hub was not installed, only put in a folder. Choose \"Quit and close all pills\" at its icon by the clock, then delete the folder:\n" + root, "Pill Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
        if (quiet)
            try { Installed.TakeAway(site, false); return 0; }
            catch (HubException) { return 1; }
            catch (IOException) { return 1; }
            catch (UnauthorizedAccessException) { return 1; }

        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var pictures = new List<byte[]>();
        string widgets = Path.Combine(root, "widgets");
        if (Directory.Exists(widgets))
            foreach (var file in Directory.GetFiles(widgets, "preview*.png", SearchOption.AllDirectories)) pictures.Add(File.ReadAllBytes(file));
        var w = SetupWindow.ToRemove(pictures);
        w.Asked += delegate(bool settingsToo)
        {
            w.Work("Removing", delegate { Installed.TakeAway(site, settingsToo); }, delegate { w.Finish("Pill Hub is removed", settingsToo ? "Your settings and history are deleted too." : "Your settings and history are still here, for the next time."); });
        };
        new System.Windows.Application().Run(w);
        return 0;
    }

    static bool CanWrite(string folder)
    {
        // Windows opens a program inside a ZIP from a temporary folder, without the files beside it
        if (!Directory.Exists(Path.Combine(folder, "widgets"))
            && folder.StartsWith(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
        string probe = Path.Combine(folder, ".write-test");
        try
        {
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

// Brings calls from other threads to the main one. A Control would not do: Windows Forms destroys its window when the
// background's message loop ends, which is when the hub's window opens.
class MainThread : NativeWindow
{
    const int Call = 0x8001;
    static readonly IntPtr OnlyMessages = new IntPtr(-3);
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> calls = new System.Collections.Concurrent.ConcurrentQueue<Action>();
    readonly IntPtr window;

    public MainThread()
    {
        CreateHandle(new CreateParams { Parent = OnlyMessages });
        window = Handle;
    }

    public void Do(Action action)
    {
        calls.Enqueue(action);
        Os.PostMessage(window, Call, IntPtr.Zero, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        Action action;
        if (m.Msg != Call) base.WndProc(ref m);
        else if (calls.TryDequeue(out action)) action();
    }
}

class App
{
    readonly Hub hub;
    readonly EventWaitHandle show, quit;
    readonly string sameArgs;
    readonly MainThread main = new MainThread();
    readonly NotifyIcon icon = new NotifyIcon();
    const string ReportSign = "?report"; // asked for in place of a pill; no pill can have this name
    bool wantWindow, quitting, again;
    bool showNews; // the page with the updates is asked for, by the card
    object window;

    public App(Hub hub, EventWaitHandle show, EventWaitHandle quit, string sameArgs)
    {
        this.hub = hub;
        this.show = show;
        this.quit = quit;
        this.sameArgs = sameArgs;
    }

    void OnMain(Action action) { main.Do(action); }

    public void Run(bool openWindow, string file)
    {
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write(e.Exception); };

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico")) icon.Icon = new Icon(stream, SystemInformation.SmallIconSize);
        icon.Text = "Pill Hub";
        icon.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) OpenWindow(); else if (e.Button == MouseButtons.Right) OpenMenu(); };
        icon.BalloonTipClicked += delegate { OpenWindow(); };
        BarMenu.Failed = Log.Write;
        icon.Visible = true;

        hub.Notice += delegate(string title, string text) { OnMain(delegate { icon.ShowBalloonTip(8000, title, text, ToolTipIcon.None); }); };
        Icon mark;
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico")) mark = new Icon(stream, 32, 32);
        var card = new UpdateCard(mark, delegate
        {
            showNews = true;
            hub.UpdateAll();
            if (hub.HubUpdate != null) hub.UpdateHub();
            OpenWindow(); // where it shows how far it is
        }, delegate(News news)
        {
            hub.Seen(news.Told);
            if (news.Installed.Count > 0) hub.SawNews();
        }, delegate { showNews = true; OpenWindow(); });
        hub.Fresh += delegate(News news) { OnMain(delegate { card.Say(news); }); };
        hub.Replaced += delegate { updated = true; OnMain(delegate { Leave(true); }); };
        var ear = ThreadPool.RegisterWaitForSingleObject(show, delegate { OnMain(OpenWindow); }, null, -1, false);
        var end = ThreadPool.RegisterWaitForSingleObject(quit, delegate { OnMain(delegate { Leave(false); }); }, null, -1, true); // the installer asks
        SystemEvents.SessionEnding += delegate { hub.SigningOut(); hub.Trial.Fine(); };
        if (hub.HubProblem != null) icon.ShowBalloonTip(8000, "Pill Hub was put back", hub.HubProblem, ToolTipIcon.None);
        else if (hub.Config.Mended != null) icon.ShowBalloonTip(8000, "Pill Hub", hub.Config.Mended, ToolTipIcon.None);
        hub.Begin();
        var passed = new System.Threading.Timer(delegate { hub.Do(hub.Trial.Passed); }, null, Trial.Proven, Timeout.Infinite);

        wantWindow = openWindow || file != null;
        if (!wantWindow) Application.Run();
        if (wantWindow && !quitting)
        {
            RunWindow(file);
            // from here on a fresh copy does the work, without the weight of the window
            again |= !quitting;
        }

        passed.Dispose();
        hub.Trial.Fine(); // it ends because it was asked to
        ear.Unregister(null);
        end.Unregister(null);
        card.Drop(); // one that was not closed comes again from the next copy
        mark.Dispose();
        icon.Visible = false;
        icon.Dispose();
        main.DestroyHandle();
        var rest = new List<string>(hub.Unfinished.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
        if (updated) rest.Remove("hub"); // done, and one that is taken back must not be tried again at once
        string goOn = string.Join(",", rest);
        hub.End(quitting && !again);
        if (!again) return;
        string next = sameArgs + (reopen ? "" : " --background") + (goOn.Length == 0 ? "" : " --go-on " + goOn) + " --after " + Process.GetCurrentProcess().Id;
        if (!Begins(next, updated) && updated && Trial.PutOldBack(hub.Exe)) Begins(next + Trial.TakenBack(hub.Newer), false);
    }

    public static string BegunName(int before) { return @"Local\PillHub.Begun." + before; }

    // Starts the next copy. It says when it has begun and then waits until this one has ended, so a new version that ends
    // before that does not work here.
    bool Begins(string args, bool lookAfterIt)
    {
        using (var begun = new EventWaitHandle(false, EventResetMode.ManualReset, BegunName(Process.GetCurrentProcess().Id)))
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(hub.Exe, args) { UseShellExecute = false }))
                    for (int i = 0; lookAfterIt && i < 300; i++) // a scanner may look at a new program for a while first
                    {
                        if (begun.WaitOne(0)) return true;
                        if (p.WaitForExit(50)) return false;
                    }
                return true;
            }
            catch (System.ComponentModel.Win32Exception e) { Log.Write(e); return false; }
    }

    bool updated; // the program file is a new one

    bool reopen; // the window was open when the hub was updated

    // kept out of line: inside Run it would load all of WPF from the start
    [MethodImpl(MethodImplOptions.NoInlining)]
    void RunWindow(string file)
    {
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; // saves 40 MB
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) { Log.Write(e.Exception); e.Handled = true; };
        var w = new HubWindow(hub);
        window = w;
        w.Loaded += delegate { ShowWhatWasAsked(w); };
        if (file == null && !hub.Config.Toured) w.Loaded += delegate { w.Welcome(); };
        if (file != null) w.Loaded += delegate { w.AskToAdd(file); };
        app.Run(w);
        window = null;
    }

    void OpenWindow()
    {
        if (window != null) { Raise(); return; }
        if (wantWindow) return;
        wantWindow = true;
        Application.ExitThread();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Raise()
    {
        var w = (HubWindow)window;
        if (w.WindowState == System.Windows.WindowState.Minimized) w.WindowState = System.Windows.WindowState.Normal;
        ShowWhatWasAsked(w);
        w.Activate();
    }

    // by a second copy of the hub: a pill's page, or a file with a new pill
    [MethodImpl(MethodImplOptions.NoInlining)]
    void ShowWhatWasAsked(HubWindow w)
    {
        bool news = showNews;
        showNews = false;
        string what = hub.WhatToShow();
        if (what != null && what.EndsWith(".pill", StringComparison.OrdinalIgnoreCase)) w.AskToAdd(what);
        else if (what == ReportSign) w.ShowReport();
        else if (what == null && news) w.ShowUpdates();
        else w.ShowPill(what);
    }

    void Leave(bool comeBack)
    {
        quitting = true;
        again = comeBack;
        reopen = comeBack && window != null;
        if (window != null) CloseWindow();
        else Application.ExitThread();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void CloseWindow() { ((HubWindow)window).Close(); }

    void OpenMenu()
    {
        var menu = new BarMenu();
        var pictures = new List<Image>();
        menu.Add("\uE80F", "Open Pill Hub", "or click the icon", OpenWindow);
        int updates = hub.Updates().Count;
        if (updates > 0) menu.Add("\uE896", updates == 1 ? "Install 1 update" : "Install " + updates + " updates", null, delegate { hub.UpdateAll(); });
        menu.Separator();
        foreach (var w in hub.Widgets)
            foreach (var p in w.M.Parts)
            {
                var widget = w;
                var part = p;
                bool on = hub.IsOn(w, p) && w.Standalone == null;
                var picture = Picture(w, p.Icon ?? w.M.Icon);
                if (picture != null) pictures.Add(picture);
                menu.Add(picture, p.Name, w.Busy ?? (w.Problem != null ? "needs your attention" : null), on, delegate
                {
                    if (widget.Busy != null) return;
                    if (widget.Standalone != null) OpenWindow(); // it asks there whether to move it in
                    else hub.Switch(widget, part, !on);
                });
            }
        menu.Separator();
        menu.Add("\uE939", "Report a problem", null, delegate { hub.AskToShow(ReportSign); OpenWindow(); });
        menu.Add("\uE8BB", "Quit", "closes all pills", delegate { Leave(false); });
        menu.Closed = delegate { foreach (var picture in pictures) picture.Dispose(); };
        menu.OpenAtPointer();
    }

    // read whole, so that its file stays free for an update
    static Image Picture(Widget w, string file)
    {
        if (file == null || !File.Exists(Path.Combine(w.Folder, file))) return null;
        try { using (var stream = new MemoryStream(File.ReadAllBytes(Path.Combine(w.Folder, file)))) using (var read = Image.FromStream(stream)) return new Bitmap(read); }
        catch (ArgumentException) { return null; } // no picture
        catch (IOException) { return null; } // an update is exchanging it
    }
}
