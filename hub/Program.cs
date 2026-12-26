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
        string root = null, catalog = null, open = null, pill = null, trial = null;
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

        using (var before = Os.Watched.Open(after)) // the copy that this one follows
            if (before != null) before.Ended(20000);

        if (!CanWrite(root))
        {
            MessageBox.Show("Pill Hub cannot save anything in this folder:\n" + root + "\n\nIf you opened it inside the ZIP, extract the ZIP first. Otherwise move the folder somewhere of your own, such as Documents.", "Pill Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        var hub = new Hub(root, exe) { CatalogUrl = catalog ?? Catalog, Site = site };
        if (trial != null) hub.RunKey = site.RunKey;
        bool first;
        using (new Mutex(true, @"Local\PillHub." + hub.Key, out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PillHub.Show." + hub.Key))
        using (var quit = Installed.QuitSign(root))
        {
            if (pill != null) hub.AskToShow(pill);
            if (!first)
            {
                Os.AllowSetForegroundWindow(-1);
                show.Set();
                return 0;
            }
            string same = "--root \"" + root + "\"" + (catalog == null ? "" : " --catalog \"" + catalog + "\"") + site.Args;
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

class App
{
    readonly Hub hub;
    readonly EventWaitHandle show, quit;
    readonly string sameArgs;
    readonly Control main = new Control(); // brings calls from other threads to this one
    readonly NotifyIcon icon = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    bool wantWindow, quitting, again;
    object window;

    public App(Hub hub, EventWaitHandle show, EventWaitHandle quit, string sameArgs)
    {
        this.hub = hub;
        this.show = show;
        this.quit = quit;
        this.sameArgs = sameArgs;
    }

    void OnMain(Action action)
    {
        try { main.BeginInvoke(action); }
        catch (InvalidOperationException) { } // closing
    }

    public void Run(bool openWindow, string file)
    {
        IntPtr made = main.Handle;
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write(e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log.Write("" + e.ExceptionObject); };

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico")) icon.Icon = new Icon(stream, SystemInformation.SmallIconSize);
        icon.Text = "Pill Hub";
        icon.ContextMenuStrip = menu;
        icon.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) OpenWindow(); };
        icon.BalloonTipClicked += delegate { OpenWindow(); };
        menu.Opening += delegate { FillMenu(); };
        FillMenu(); // an empty menu does not open the first time
        icon.Visible = true;

        hub.Notice += delegate(string title, string text) { OnMain(delegate { icon.ShowBalloonTip(8000, title, text, ToolTipIcon.None); }); };
        hub.Replaced += delegate { OnMain(delegate { Leave(true); }); };
        var ear = ThreadPool.RegisterWaitForSingleObject(show, delegate { OnMain(OpenWindow); }, null, -1, false);
        var end = ThreadPool.RegisterWaitForSingleObject(quit, delegate { OnMain(delegate { Leave(false); }); }, null, -1, true); // the installer asks
        SystemEvents.SessionEnding += delegate { hub.SigningOut(); };
        hub.Begin();

        wantWindow = openWindow || file != null;
        if (!wantWindow) Application.Run();
        if (wantWindow && !quitting)
        {
            RunWindow(file);
            // from here on a fresh copy does the work, without the weight of the window
            again |= !quitting;
        }

        ear.Unregister(null);
        end.Unregister(null);
        icon.Visible = false;
        icon.Dispose();
        hub.End(quitting && !again);
        if (again) using (Process.Start(new ProcessStartInfo(hub.Exe, sameArgs + (reopen ? "" : " --background") + " --after " + Process.GetCurrentProcess().Id) { UseShellExecute = false })) { }
    }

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
        w.ShowPill(hub.WhatToShow());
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
        w.ShowPill(hub.WhatToShow());
        w.Activate();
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

    void FillMenu()
    {
        menu.Items.Clear();
        var open = menu.Items.Add("Open Pill Hub", null, delegate { OpenWindow(); });
        open.Font = new Font(menu.Font, FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var w in hub.Widgets)
            foreach (var p in w.M.Parts)
            {
                var widget = w;
                var part = p;
                bool on = hub.IsOn(w, p) && w.Standalone == null;
                var item = new ToolStripMenuItem(p.Name) { Checked = on, Enabled = w.Busy == null };
                item.Click += delegate
                {
                    if (widget.Standalone != null) OpenWindow(); // it asks there whether to move it in
                    else hub.Switch(widget, part, !on);
                };
                menu.Items.Add(item);
            }
        int updates = hub.Updates().Count;
        if (updates > 0) menu.Items.Add(updates == 1 ? "Install 1 update" : "Install " + updates + " updates", null, delegate { hub.UpdateAll(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit and close all pills", null, delegate { Leave(false); });
    }
}
