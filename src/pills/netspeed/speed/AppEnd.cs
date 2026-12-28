// Ending an app from the list, only ever after the user has pressed End twice. It uses what .NET offers every program
// and the user's own rights: what Windows does not let the user end stays running, and Task Manager is there for it.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

enum EndResult { Ended, NotRunning, Refused, Back }

static class AppEnd
{
    // without these the desktop or the session is gone
    static readonly HashSet<string> Needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "svchost", "lsass", "csrss", "wininit", "winlogon", "services", "smss", "dwm", "explorer", "sihost", "fontdrvhost",
        "rustyfiles", "NetSpeedPill"
    };

    // whether the button is offered at all
    public static bool Offered(AppUse use) { return Files(use).Count > 0; }

    // what keeps the PC safe is never touched, not even when it is asked for
    static bool Protects(string words)
    {
        if (words == null) return false;
        foreach (var word in new[] { "defender", "antivirus", "security" })
            if (words.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    static List<string> Files(AppUse use)
    {
        var files = new List<string>();
        foreach (var part in use.Parts)
            foreach (var file in part.Programs)
            {
                if (Protects(file) || Protects(part.Maker)) return new List<string>();
                if (Needed.Contains(Path.GetFileNameWithoutExtension(file))) return new List<string>();
                files.Add(file);
            }
        return files;
    }

    // Takes up to a few seconds, so not for the thread that draws.
    public static EndResult End(AppUse use)
    {
        var files = Files(use);
        bool refused = false, any = false, done = false;
        // browsers and the like are many processes that start one another, so look again after each round
        for (int round = 0; round < 3; round++)
        {
            var running = Running(files, ref refused);
            if (running.Count == 0) break;
            any = true;
            foreach (var process in running)
            {
                try { process.Kill(); }
                catch (Win32Exception) { refused |= !Gone(process); }
                catch (InvalidOperationException) { } // it ended by itself just now
            }
            foreach (var process in running)
            {
                try { done |= process.WaitForExit(1500); }
                catch (Win32Exception) { }
                process.Dispose();
            }
            if (!done) break;
        }
        // an app may come with a service that stays: what counts is that the app itself is gone
        if (refused && !done) return EndResult.Refused;
        if (!any) return EndResult.NotRunning;
        Thread.Sleep(1200);
        var again = Running(files, ref refused);
        foreach (var process in again) process.Dispose();
        return again.Count > 0 ? EndResult.Back : EndResult.Ended;
    }

    static bool Gone(Process process)
    {
        try { return process.WaitForExit(500); }
        catch (Win32Exception) { return false; }
    }

    // The processes of exactly these program files. Others that only have the same name are left alone, and so are
    // services and other people's programs, which are not in this session: those count as refused.
    static List<Process> Running(List<string> files, ref bool refused)
    {
        var found = new List<Process>();
        int session;
        using (var me = Process.GetCurrentProcess()) session = me.SessionId;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files) names.Add(Path.GetFileNameWithoutExtension(file));
        foreach (var name in names)
            foreach (var process in Process.GetProcessesByName(name))
            {
                bool mine = false;
                try
                {
                    if (process.SessionId != session) refused = true;
                    else
                    {
                        string path = process.MainModule.FileName;
                        foreach (var file in files) mine |= string.Equals(path, file, StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (Win32Exception) { refused |= !Gone(process); } // it runs as administrator or protects itself
                catch (InvalidOperationException) { }                 // it ended just now
                if (mine) found.Add(process); else process.Dispose();
            }
        return found;
    }
}
