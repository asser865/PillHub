// Starting, stopping and watching the pills. Every pill is a program of its own, so a fault in one cannot touch
// the others or the hub, and one can be updated while the rest keeps running.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// An installed widget and what it is doing.
class Widget
{
    public Manifest M;
    public string Folder;
    public Os.Watched Proc;
    public string Busy;       // "Starting", "Updating"... while something is being done to it
    public string Problem;    // what the user should know
    public string Standalone; // another copy of the same program, outside the hub, that has to make way
    public int Revision;      // goes up when the settings were exchanged as a whole
    public DateTime Closed;   // when it ended by itself without a fault
    public readonly List<DateTime> Faults = new List<DateTime>();
    public EventWaitHandle Quit;

    public string Exe { get { return Path.Combine(Folder, M.Exe); } }
    public bool Running { get { return Proc != null; } }

    public bool Hidden(Part p) { return p.Flag != null && File.Exists(Path.Combine(Folder, p.Flag)); }

    public void Hide(Part p, bool hide)
    {
        string file = Path.Combine(Folder, p.Flag);
        if (hide) File.WriteAllText(file, "switched off in Pill Hub");
        else File.Delete(file);
    }
}

partial class Hub
{
    const int Patience = 6000; // milliseconds a pill gets to close by itself

    // ---- starting and stopping; all of this runs on the worker ----

    EventWaitHandle QuitSignal(Widget w)
    {
        if (w.Quit == null) w.Quit = new EventWaitHandle(false, EventResetMode.ManualReset, QuitName(w));
        return w.Quit;
    }

    string QuitName(Widget w) { return Installed.QuitName(Root, w.M.Id); }

    void StartNow(Widget w)
    {
        w.Problem = null;
        w.Closed = DateTime.MinValue;
        if (Adopt(w)) return;
        w.Standalone = FindStandalone(w);
        if (w.Standalone != null) return; // the window offers to move it in
        if (Environment.OSVersion.Version.Build < w.M.MinWindows)
        {
            w.Problem = "This pill needs a newer version of Windows.";
            return;
        }
        if (!File.Exists(w.Exe))
        {
            w.Problem = "Its program file is missing. Your antivirus may have removed it.";
            return;
        }
        QuitSignal(w).Reset();
        try { w.Proc = Os.Watched.Open(Launch(w, w.M.Args)); }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Write(e);
            w.Problem = "Windows did not start it: " + e.Message;
            return;
        }
        if (w.Proc == null) w.Problem = "It closed right after it started.";
    }

    int Launch(Widget w, string args)
    {
        var start = new ProcessStartInfo(w.Exe, args) { UseShellExecute = false, WorkingDirectory = w.Folder };
        start.EnvironmentVariables["PILLHUB"] = "1";
        start.EnvironmentVariables["PILLHUB_QUIT"] = QuitName(w);
        start.EnvironmentVariables["PILLHUB_EXE"] = Exe; // with these its menu opens its settings here
        start.EnvironmentVariables["PILLHUB_ARGS"] = SameArgs;
        using (var p = Process.Start(start)) return p.Id;
    }

    // a pill that is already running, from before the hub was started or updated
    bool Adopt(Widget w)
    {
        if (w.Proc != null) return true;
        w.Proc = Os.Watched.Open(Os.Find(w.Exe));
        if (w.Proc != null) QuitSignal(w);
        return w.Proc != null;
    }

    // Asks a running pill to read its settings again. False when it cannot: then it has to be started again.
    bool Listens(Widget w)
    {
        EventWaitHandle told;
        if (!EventWaitHandle.TryOpenExisting(QuitName(w) + ".settings", out told)) return false;
        told.Dispose();
        return true;
    }

    void TellSettings(Widget w)
    {
        EventWaitHandle told;
        if (!EventWaitHandle.TryOpenExisting(QuitName(w) + ".settings", out told)) return; // it has just ended; WatchAll sees to it
        using (told) told.Set();
    }

    void StopNow(Widget w)
    {
        Adopt(w);
        if (w.Proc == null) return;
        QuitSignal(w).Set();
        Os.AskToClose(w.M, w.Exe);
        if (!w.Proc.Ended(Patience)) Log.Write(w.M.Name + " did not close by itself and was ended.");
        w.Proc.Dispose();
        w.Proc = null;
        EndAll(w.Exe);
    }

    // what is left, such as a helper of the pill: its file could not be replaced otherwise
    static void EndAll(string exe)
    {
        for (int i = 0; i < 20; i++)
        {
            int id = Os.Find(exe);
            if (id == 0) return;
            using (var p = Os.Watched.Open(id))
            {
                if (p == null) return;
                if (p.Ended(i == 0 ? 1200 : 50)) continue;
                p.Kill();
                p.Ended(2000);
            }
        }
    }

    // every two seconds: what has ended, and why?
    void WatchAll()
    {
        bool changed = false;
        if (File.Exists(UndoFile)) Recover();
        foreach (var w in Widgets.ToArray())
        {
            if (w.Busy != null) continue;
            if (w.Proc == null)
            {
                if (Config.IsOn(w.M.Id) && w.Problem == null && w.Standalone == null && w.Closed == DateTime.MinValue && Adopt(w)) changed = true;
                // Closed by the user from the pill's own menu, so its switch goes off too. Not at once: when the user
                // signs out the pills close as well, and they should be there again next time.
                if (w.Closed != DateTime.MinValue && !IsLeaving && (DateTime.UtcNow - w.Closed).TotalSeconds > 5)
                {
                    w.Closed = DateTime.MinValue;
                    Config.Turn(w.M.Id, false);
                    changed = true;
                }
                continue;
            }
            if (!w.Proc.Ended(0)) continue;
            int code = w.Proc.Code;
            w.Proc.Dispose();
            w.Proc = null;
            changed = true;
            if (code == 0) { w.Closed = DateTime.UtcNow; continue; }
            if (IsLeaving) continue; // Windows ends everything now, and nothing can start any more

            Log.Write(w.M.Name + " ended with code " + code);
            w.Faults.RemoveAll(delegate(DateTime t) { return (DateTime.UtcNow - t).TotalMinutes > 10; });
            w.Faults.Add(DateTime.UtcNow);
            EndAll(w.Exe); // a helper that it left behind would be taken for the pill itself
            if (w.Faults.Count <= 3 && Config.IsOn(w.M.Id)) StartNow(w);
            else w.Problem = "It keeps closing unexpectedly, so it was left off.";
        }
        if (changed) Tell();
    }

    // ---- copies outside the hub ----

    public string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public string StartupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    // the program in a "Start with Windows" command
    static string ProgramOf(string command)
    {
        command = (command ?? "").Trim();
        if (command.Length == 0) return null;
        int end = command[0] == '"' ? command.IndexOf('"', 1) : command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) + 4;
        if (end <= 3) return null;
        return command[0] == '"' ? command.Substring(1, end - 1) : command.Substring(0, end);
    }

    bool IsForeign(Widget w, string path)
    {
        return path != null && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
            && string.Equals(Path.GetFileName(path), Path.GetFileName(w.M.Exe), StringComparison.OrdinalIgnoreCase) && !Os.Same(path, w.Exe);
    }

    string FindStandalone(Widget w)
    {
        foreach (var p in Os.Running(w.M.Process))
            if (IsForeign(w, p.Value)) return p.Value;
        foreach (var entry in RunEntries(w)) if (File.Exists(entry.Value)) return entry.Value;
        foreach (var link in StartupLinks(w)) if (File.Exists(link.Value)) return link.Value;
        return null;
    }

    List<KeyValuePair<string, string>> RunEntries(Widget w)
    {
        var found = new List<KeyValuePair<string, string>>();
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            if (key != null)
                foreach (var name in key.GetValueNames())
                {
                    string program = ProgramOf(key.GetValue(name) as string);
                    if (IsForeign(w, program)) found.Add(new KeyValuePair<string, string>(name, program));
                }
        return found;
    }

    List<KeyValuePair<string, string>> StartupLinks(Widget w)
    {
        var found = new List<KeyValuePair<string, string>>();
        if (!Directory.Exists(StartupFolder)) return found;
        foreach (var file in Directory.GetFiles(StartupFolder, "*.lnk"))
        {
            // only links that carry the pill's name are opened
            if (Path.GetFileName(file).IndexOf(w.M.Process, StringComparison.OrdinalIgnoreCase) < 0) continue;
            string target = null;
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                target = shell.CreateShortcut(file).TargetPath;
            }
            catch (COMException e) { Log.Write(e); }
            if (IsForeign(w, target)) found.Add(new KeyValuePair<string, string>(file, target));
        }
        return found;
    }

    // Closes the other copy, brings its settings and history over, and takes it off "Start with Windows".
    // Its own folder stays as it is.
    void MoveIn(Widget w)
    {
        string old = FindStandalone(w);
        if (old == null) { w.Standalone = null; return; }
        Log.Write("Moving " + w.M.Name + " in from " + old);
        int id = Os.Find(old);
        using (var p = Os.Watched.Open(id))
            if (p != null)
            {
                Os.AskToClose(w.M, old);
                p.Ended(w.M.QuitArgs == null && w.M.QuitWindow == null ? 0 : Patience);
            }
        EndAll(old);
        if (Os.Find(old) != 0) throw new HubException("The other copy could not be closed. Close it yourself, then try again.");

        string from = Path.GetDirectoryName(old);
        foreach (var name in w.M.Data)
        {
            string source = Path.Combine(from, name), target = Path.Combine(w.Folder, name);
            if (!File.Exists(source)) continue;
            if (File.Exists(target)) File.Copy(target, target + ".before", true);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target, true);
        }
        w.Revision++;

        foreach (var entry in RunEntries(w))
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                Log.Write("Removed from Start with Windows: " + entry.Key + " = " + key.GetValue(entry.Key));
                key.DeleteValue(entry.Key, false);
            }
        foreach (var link in StartupLinks(w))
        {
            string kept = Path.Combine(Root, "moved");
            Directory.CreateDirectory(kept);
            string to = Path.Combine(kept, Path.GetFileName(link.Key));
            File.Delete(to);
            File.Move(link.Key, to); // kept, in case the user wants it back
            Log.Write("Moved the startup shortcut " + link.Key + " to " + to);
        }
        w.Standalone = null;
    }
}
