// The first starts of a new version of the hub. The version from before stays beside it as PillHub.exe.old until the new one
// has run for two minutes. When it ends by itself before that, three times, the one from before takes its place again. This
// needs neither the window nor the settings nor the internet, so it also works when one of those is what fails.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

class Trial
{
    public const int Most = 3;
    public const int Proven = 120000; // milliseconds

    readonly string exe;
    readonly Version version;
    readonly Action<string, string> start; // a program and what it is told; the tests put their own here
    int count; // starts that were not good yet, with this one
    bool on;   // a new version that still has to show that it runs
    string[] args;

    public Trial(string exe, Version version, Action<string, string> start)
    {
        this.exe = exe;
        this.version = version;
        this.start = start ?? delegate(string program, string told) { using (Process.Start(new ProcessStartInfo(program, told) { UseShellExecute = false })) { } };
    }

    public static string OldOf(string exe) { return exe + ".old"; }
    public static string BadOf(string exe) { return exe + ".bad"; }     // the faulty one, until it has ended and can be deleted
    public static string CountOf(string exe) { return exe + ".starts"; } // "1.6.0 2": how often it was started

    // The first thing the hub does. False: the version from before has been started, and this one has to end.
    public bool Enter(string[] args)
    {
        this.args = args;
        if (!File.Exists(OldOf(exe))) return true;
        on = true;
        count = Read() + 1;
        if (count > Most && TakeBack()) return false;
        Write(count);
        return true;
    }

    // it ended by itself: again at once, so that nobody has to start it three times by hand
    public void Crashed()
    {
        if (!on || count > Most) return; // the version from before could not be brought back, and trying on would never end
        on = false;
        try { start(exe, Told() + " --after " + Process.GetCurrentProcess().Id); }
        catch (Exception e) { Log.Write(e); }
    }

    public void Stop() { on = false; }

    // it ran, or it ended because it was asked to
    public void Fine() { if (on) Write(count = 0); }

    // a second copy only passes a wish on to the first
    public void NotCounted() { if (on) { on = false; Write(count - 1); } }

    // two minutes are over
    public void Passed()
    {
        if (!on) return;
        on = false;
        Forget(exe);
    }

    // also after the installer has put a version there
    public static void Forget(string exe) { foreach (var file in new[] { OldOf(exe), CountOf(exe), BadOf(exe) }) Delete(file); }

    public static void DropBad(string exe) { Delete(BadOf(exe)); }

    // Exchanges the two programs. A program that runs can be renamed, not deleted.
    public static bool PutOldBack(string exe)
    {
        try
        {
            File.Delete(BadOf(exe));
            File.Move(exe, BadOf(exe));
            try { File.Move(OldOf(exe), exe); }
            catch (Exception) { File.Move(BadOf(exe), exe); throw; }
            Delete(CountOf(exe));
            return true;
        }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.ToString()); }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.ToString()); }
        return false;
    }

    // what the version from before is told: it says it to the user and does not offer the faulty one again
    public static string TakenBack(Version bad) { return " --taken-back --faulty " + bad; }

    bool TakeBack()
    {
        if (!PutOldBack(exe)) return false;
        on = false;
        Log.Write(Journal.Update, "updates", "Pill Hub " + version + " ended by itself " + Most + " times, so the version from before is back.");
        try { start(exe, Told() + TakenBack(version) + " --after " + Process.GetCurrentProcess().Id); }
        catch (Exception e) { Log.Write(e); } // it is in its place, so the next start is its own
        return true;
    }

    // what this copy was told, except whom it followed
    string Told()
    {
        var said = new List<string>();
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--after") i++;
            else said.Add(args[i].IndexOf(' ') < 0 && args[i].Length > 0 ? args[i] : "\"" + args[i] + (args[i].EndsWith("\\") ? "\\" : "") + "\"");
        return string.Join(" ", said);
    }

    int Read()
    {
        try
        {
            if (!File.Exists(CountOf(exe))) return 0;
            var part = File.ReadAllText(CountOf(exe)).Trim().Split(' ');
            int n;
            return part.Length == 2 && part[0] == version.ToString() && int.TryParse(part[1], out n) && n > 0 ? n : 0;
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    void Write(int n)
    {
        try { File.WriteAllText(CountOf(exe), version + " " + n); }
        catch (IOException e) { Log.Write(e); }
        catch (UnauthorizedAccessException e) { Log.Write(e); }
    }

    static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { } // the copy before this one is still closing; next time
        catch (UnauthorizedAccessException) { }
    }
}
