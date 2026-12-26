// The hub itself, without any window: which pills there are, switching them, their settings.
// Everything that takes time runs on one worker thread, one thing after the other.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

partial class Hub
{
    public readonly string Root, Exe, Key;
    public readonly Config Config;
    public Site Site = Site.At(null); // where the installer would have put it
    public string SameArgs = ""; // how this copy was started, for one that is to find it
    public volatile List<Widget> Widgets = new List<Widget>(); // replaced as a whole, never changed in place
    public event Action Changed;                               // raised on the worker

    readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
    readonly Thread worker;
    Timer watch, daily;
    int watching;
    volatile bool leaving;

    string WidgetsFolder { get { return Path.Combine(Root, "widgets"); } }
    string CacheFolder { get { return Path.Combine(Root, "cache"); } }

    public Hub(string root, string exe)
    {
        Root = Path.GetFullPath(root).TrimEnd('\\');
        Exe = exe;
        Key = Installed.KeyOf(Root);
        Log.File = Path.Combine(Root, "log.txt");
        Config = new Config(Path.Combine(Root, "hub.json"));
        Config.Load();
        worker = new Thread(Work) { IsBackground = true, Name = "work" };
        worker.SetApartmentState(ApartmentState.STA); // shortcuts are read with a shell object
        worker.Start();
    }

    void Work()
    {
        foreach (var action in work.GetConsumingEnumerable())
            try { action(); }
            catch (Exception e) { Log.Write(e); }
    }

    public void Do(Action action) { if (!work.IsAddingCompleted) work.Add(action); }

    // runs what was asked for so far, then this; for the tests and for leaving
    public void Finish()
    {
        using (var done = new ManualResetEvent(false))
        {
            Do(delegate { done.Set(); });
            done.WaitOne();
        }
    }

    void Tell() { var c = Changed; if (c != null) c(); }

    // ---- what is installed ----

    public Widget Find(string id) { return Widgets.Find(delegate(Widget w) { return w.M.Id == id; }); }

    void ReadWidgets()
    {
        var found = new List<Widget>();
        Directory.CreateDirectory(WidgetsFolder);
        foreach (var folder in Directory.GetDirectories(WidgetsFolder))
        {
            if (Path.GetFileName(folder).StartsWith(".") || !File.Exists(Path.Combine(folder, "widget.json"))) continue;
            try
            {
                var m = Manifest.Read(folder);
                if (m.Id != Path.GetFileName(folder)) throw new HubException("The folder of " + m.Name + " has to be called \"" + m.Id + "\".");
                var w = Find(m.Id) ?? new Widget();
                w.M = m;
                w.Folder = folder;
                found.Add(w);
            }
            catch (HubException e) { Log.Write(folder + ": " + e.Message); }
            catch (IOException e) { Log.Write(e); }
        }
        found.Sort(delegate(Widget a, Widget b) { return string.Compare(a.M.Name, b.M.Name, StringComparison.CurrentCultureIgnoreCase); });
        Widgets = found;
    }

    public void Begin()
    {
        Do(delegate
        {
            CleanUp();
            Installed.NoteVersion(Site, Root, Version);
            ReadWidgets();
            LoadCachedCatalog();
            Tell();
            foreach (var w in Widgets)
            {
                if (Config.Enabled.Contains(w.M.Id)) Guard(w, "Starting", delegate(Widget x) { StartNow(x); });
                else w.Standalone = FindStandalone(w);
            }
            Tell();
        });
        watch = new Timer(delegate
        {
            if (Interlocked.Exchange(ref watching, 1) == 0) Do(delegate { try { WatchAll(); } finally { watching = 0; } });
        }, null, 2000, 2000);
        daily = new Timer(delegate { Do(delegate { Check(false); }); }, null, 8000, 6 * 3600 * 1000);
    }

    // Ends the hub. The pills stay when another copy of the hub is about to take over.
    public void End(bool stopPills)
    {
        leaving = true;
        if (watch != null) watch.Dispose();
        if (daily != null) daily.Dispose();
        if (stopPills) Do(delegate { foreach (var w in Widgets) StopNow(w); });
        Finish();
        work.CompleteAdding();
    }

    // ---- "show me the settings of this pill", asked by a second copy of the hub that a pill's menu starts ----

    string ShowFile { get { return Path.Combine(CacheFolder, "show.txt"); } }

    public void AskToShow(string pill)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllText(ShowFile, pill);
        }
        catch (IOException e) { Log.Write(e); }
        catch (UnauthorizedAccessException e) { Log.Write(e); }
    }

    // "netspeed/prayer", once; null when nothing was asked for
    public string WhatToShow()
    {
        try
        {
            if (!File.Exists(ShowFile)) return null;
            string pill = File.ReadAllText(ShowFile).Trim();
            File.Delete(ShowFile);
            return pill;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void SigningOut() { leaving = true; }

    // shows what is being done to a pill, and turns a failure into words
    void Guard(Widget w, string busy, Action<Widget> action)
    {
        w.Busy = busy;
        Tell();
        try { action(w); }
        catch (HubException e) { w.Problem = e.Message; Log.Write(w.M.Name + ": " + e.Message); }
        catch (IOException e) { w.Problem = "A file could not be changed: " + e.Message; Log.Write(e); }
        catch (UnauthorizedAccessException e) { w.Problem = "Windows or your antivirus refused a change: " + e.Message; Log.Write(e); }
        finally { w.Busy = null; }
        Tell();
    }

    // ---- switching pills ----

    public bool IsOn(Widget w, Part p) { return Config.Enabled.Contains(w.M.Id) && !w.Hidden(p); }

    public void Switch(Widget w, Part part, bool on)
    {
        Do(delegate
        {
            Guard(w, on ? "Starting" : "Closing", delegate
            {
                bool any = false; // is another pill of the same program on?
                foreach (var p in w.M.Parts) if (p != part && IsOn(w, p)) any = true;
                bool wasOn = Config.Enabled.Contains(w.M.Id);
                if (on)
                {
                    w.Faults.Clear();
                    if (w.M.Parts.Count > 1) StopNow(w); // it reads at its start which of them to show
                    foreach (var p in w.M.Parts)
                        if (p.Flag != null && (p == part || !wasOn)) w.Hide(p, p != part);
                    Config.Enabled.Add(w.M.Id);
                    Config.Save();
                    StartNow(w);
                }
                else
                {
                    StopNow(w);
                    w.Problem = null;
                    if (any)
                    {
                        w.Hide(part, true);
                        StartNow(w);
                        return;
                    }
                    Config.Enabled.Remove(w.M.Id);
                    Config.Save();
                }
            });
        });
    }

    // the copy that runs outside the hub moves in and is switched on
    public void BringIn(Widget w)
    {
        Do(delegate
        {
            Guard(w, "Moving in", delegate
            {
                MoveIn(w);
                foreach (var p in w.M.Parts) if (p.Flag != null && !w.M.Data.Contains(p.Flag)) w.Hide(p, false);
                Config.Enabled.Add(w.M.Id);
                Config.Save();
                StartNow(w);
            });
        });
    }

    public void Restart(Widget w)
    {
        Do(delegate
        {
            w.Faults.Clear();
            Guard(w, "Starting", delegate { StopNow(w); StartNow(w); });
        });
    }

    public void OpenOwnWindow(Widget w)
    {
        Os.AllowSetForegroundWindow(-1);
        Do(delegate
        {
            if (w.Proc == null || !File.Exists(w.Exe)) return;
            Launch(w, w.M.OpenArgs ?? "");
        });
    }

    // ---- settings ----

    // The pills read their settings when they start and write them when they close, so a change goes in between.
    public void Apply(Widget w, Dictionary<Setting, string> values)
    {
        Do(delegate
        {
            Guard(w, "Saving", delegate
            {
                Adopt(w);
                bool running = w.Proc != null;
                if (running) StopNow(w);
                try { foreach (var v in values) SettingsFile.Write(w.Folder, v.Key, v.Value); }
                finally { if (running) StartNow(w); }
            });
        });
    }

    // ---- starting with Windows ----

    const string RunName = "PillHub";

    public bool StartsWithWindows
    {
        get
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && Os.Same(ProgramOf(key.GetValue(RunName) as string), Exe);
        }
        set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) key.SetValue(RunName, "\"" + Exe + "\" --background" + Site.Args);
                else key.DeleteValue(RunName, false);
            // Task Manager keeps an off switch of its own
            using (var approved = Registry.CurrentUser.OpenSubKey(RunKey.Replace(@"CurrentVersion\Run", @"CurrentVersion\Explorer\StartupApproved\Run"), true))
                if (approved != null && RunKey.EndsWith(@"CurrentVersion\Run")) approved.DeleteValue(RunName, false);
        }
    }
}
