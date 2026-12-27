// The hub itself, without any window: which pills there are, switching them, their settings.
// Everything that changes something runs on one worker thread, one thing after the other. Downloads have a thread of
// their own, so that a slow connection never keeps a switch waiting.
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

    readonly BlockingCollection<Action> work = new BlockingCollection<Action>(), loads = new BlockingCollection<Action>();
    Timer watch, daily;
    int watching;
    volatile bool leaving;
    DateTime signingOut; // when Windows last said so; the user can still cancel it

    string WidgetsFolder { get { return Path.Combine(Root, "widgets"); } }
    string CacheFolder { get { return Path.Combine(Root, "cache"); } }

    public Hub(string root, string exe)
    {
        Root = Path.GetFullPath(root).TrimEnd('\\');
        if (Root.EndsWith(":")) Root += "\\"; // the top of a drive
        Exe = exe;
        Key = Installed.KeyOf(Root);
        Log.File = Path.Combine(Root, "log.txt");
        Config = new Config(Path.Combine(Root, "hub.json"));
        Config.Load();
        var worker = new Thread(delegate() { Work(work); }) { IsBackground = true, Name = "work" };
        worker.SetApartmentState(ApartmentState.STA); // shortcuts are read with a shell object
        worker.Start();
        new Thread(delegate() { Work(loads); }) { IsBackground = true, Name = "downloads" }.Start();
    }

    static void Work(BlockingCollection<Action> jobs)
    {
        foreach (var action in jobs.GetConsumingEnumerable())
            try { action(); }
            catch (Exception e) { Log.Write(e); }
    }

    static bool Put(BlockingCollection<Action> jobs, Action action)
    {
        try { jobs.Add(action); return true; }
        catch (InvalidOperationException) { return false; } // the hub is closing
    }

    public void Do(Action action) { Put(work, action); }

    // for what waits for the internet
    void Load(Action action) { Put(loads, action); }

    // Has the worker do something and waits for it. Its problems come back to the one who asked.
    void OnWorker(Action action)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo problem = null;
        using (var done = new ManualResetEvent(false))
        {
            bool taken = !leaving && Put(work, delegate
            {
                try { action(); }
                catch (Exception e) { problem = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
                finally { done.Set(); }
            });
            if (!taken) throw new HubException("Pill Hub is closing.");
            done.WaitOne();
        }
        if (problem != null) problem.Throw();
    }

    static void Wait(BlockingCollection<Action> jobs)
    {
        using (var done = new ManualResetEvent(false))
            if (Put(jobs, delegate { done.Set(); })) done.WaitOne();
    }

    // waits until everything that was asked for is done, downloads too; for the tests
    public void Finish() { Wait(loads); Wait(work); }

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
            catch (UnauthorizedAccessException e) { Log.Write(e); }
        }
        found.Sort(delegate(Widget a, Widget b) { return string.Compare(a.M.Name, b.M.Name, StringComparison.CurrentCultureIgnoreCase); });
        Widgets = found;
        var kept = Looks().FindAll(p => Array.IndexOf(Config.Look, p.Id) >= 0).ConvertAll(p => p.Id);
        if (kept.Count != Config.Look.Length)
        {
            Config.Look = kept.ToArray();
            Config.Save();
        }
    }

    public void Begin()
    {
        Do(delegate
        {
            CleanUp();
            Installed.NoteVersion(Site, Root, Version);
            PutBack(); // the hub may have been ended in the middle of an update
            ReadWidgets();
            LoadCachedCatalog();
            Tell();
            foreach (var w in Widgets)
            {
                if (Config.IsOn(w.M.Id)) Guard(w, "Starting", delegate(Widget x) { StartNow(x); });
                else Guard(w, null, delegate(Widget x) { x.Standalone = FindStandalone(x); });
            }
        });
        if (unfinished.Count > 0) foreach (var id in Unfinished.Split(',')) Resume(id);
        watch = new Timer(delegate
        {
            if (Interlocked.Exchange(ref watching, 1) == 0) Do(delegate { try { WatchAll(); } finally { watching = 0; } });
        }, null, 2000, 2000);
        daily = new Timer(delegate { Load(delegate { Check(false); }); }, null, 8000, 6 * 3600 * 1000);
    }

    // Ends the hub. The pills stay when another copy of the hub is about to take over. A download is not waited for.
    public void End(bool stopPills)
    {
        leaving = true;
        StopLoading();
        if (watch != null) watch.Dispose();
        if (daily != null) daily.Dispose();
        if (stopPills) Do(delegate { foreach (var w in Widgets) StopNow(w); });
        Wait(work);
        work.CompleteAdding();
        loads.CompleteAdding();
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

    public void SigningOut() { signingOut = DateTime.UtcNow; }

    bool IsLeaving { get { return leaving || (DateTime.UtcNow - signingOut).TotalSeconds < 60; } }

    // shows what is being done to a pill, and turns a failure into words
    void Guard(Widget w, string busy, Action<Widget> action)
    {
        w.Busy = busy;
        Tell();
        try { action(w); }
        catch (HubException e) { w.Problem = e.Message; Log.Write(w.M.Name + ": " + e.Message); }
        catch (IOException e) { w.Problem = "A file could not be changed: " + e.Message; Log.Write(e); }
        catch (UnauthorizedAccessException e) { w.Problem = "Windows or your antivirus refused a change: " + e.Message; Log.Write(e); }
        catch (Exception e) { w.Problem = "Something unexpected happened. What it was is in log.txt in the Pill Hub folder."; Log.Write(e); } // the other pills go on
        finally { w.Busy = null; }
        Tell();
    }

    // ---- switching pills ----

    public bool IsOn(Widget w, Part p) { return Config.IsOn(w.M.Id) && !w.Hidden(p); }

    public void Switch(Widget w, Part part, bool on)
    {
        Do(delegate
        {
            Guard(w, on ? "Starting" : "Closing", delegate
            {
                bool any = false; // is another pill of the same program on?
                foreach (var p in w.M.Parts) if (p != part && IsOn(w, p)) any = true;
                bool wasOn = Config.IsOn(w.M.Id);
                if (on)
                {
                    w.Faults.Clear();
                    if (w.M.Parts.Count > 1) StopNow(w); // it reads at its start which of them to show
                    foreach (var p in w.M.Parts)
                        if (p.Flag != null && (p == part || !wasOn)) w.Hide(p, p != part);
                    Config.Turn(w.M.Id, true);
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
                    Config.Turn(w.M.Id, false);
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
                Config.Turn(w.M.Id, true);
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
            if (!Widgets.Contains(w)) return;
            Guard(w, "Saving", delegate
            {
                Adopt(w);
                bool running = w.Proc != null;
                bool listens = running && Listens(w); // or it is closed first, so that it cannot write over the new values
                if (running && !listens) StopNow(w);
                try { SettingsFile.WriteAll(w.Folder, values); }
                finally { if (running && !listens) StartNow(w); }
                if (listens) TellSettings(w);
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
