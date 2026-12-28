// What is left when something goes wrong: a program that is ended while it writes, damaged settings, a step to a new format
// that fails, pills that crash or hang, and the log that tells of it. The pills here are copies of this test, and only these are
// ended.   SafetyTest.exe <folder with "template.json">
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class SafetyTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr h, string name, IntPtr value);
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly object gate = new object();
    static int bad, done;
    static void True(bool ok, string what) { lock (gate) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); } }
    static string Me { get { return Assembly.GetExecutingAssembly().Location; } }

    static Process Child(string args) { return Process.Start(new ProcessStartInfo(Me, args) { UseShellExecute = false, CreateNoWindow = true }); }

    // ---- ended while it writes ----

    static string[] Lines(int n) { return Enumerable.Repeat("value=" + n, 300).ToArray(); }

    static void Cut(string root)
    {
        string file = Path.Combine(root, "cut.ini"), json = Path.Combine(root, "cut.json");
        SafeFile.Write(file, Lines(0));
        var config = new Config(json);
        config.Turn("pulse", true); config.Turn("netspeed", true);
        var r = new Random(7);
        int whole = 0, read = 0, cuts = 25, last = 0, moved = 0;
        for (int i = 0; i < cuts; i++)
        {
            using (var p = Child("--writes \"" + root + "\" " + (i + 1) * 1000000))
            {
                var wait = Stopwatch.StartNew(); // until it really writes
                while (wait.ElapsedMilliseconds < 5000 && !File.Exists(Path.Combine(root, "writes"))) Thread.Sleep(2);
                Thread.Sleep(r.Next(60));
                p.Kill();
                p.WaitForExit();
            }
            File.Delete(Path.Combine(root, "writes"));
            var lines = File.ReadAllLines(file);
            if (lines.Length == 300 && lines.All(l => l == lines[0])) whole++;
            int now = int.Parse(lines[0].Substring(6));
            if (now != last) moved++;
            last = now;
            var again = new Config(json);
            again.Load();
            if (again.IsOn("pulse") && again.IsOn("netspeed") && again.Mended == null) read++;
        }
        True(whole == cuts, "a pill's file is whole after each of " + cuts + " cuts: " + whole);
        True(read == cuts, "and so is hub.json: " + read);
        True(moved == cuts, "it was cut while it wrote: " + moved);

        // a cut at each step of the writing itself
        byte[] old = File.ReadAllBytes(json);
        foreach (int length in new[] { 0, 1, old.Length / 2, old.Length - 1, old.Length })
        {
            File.WriteAllBytes(json + ".new", old.Take(length).ToArray());
            var again = new Config(json);
            again.Load();
            True(again.IsOn("pulse") && again.Mended == null, "a half of " + length + " bytes beside it does no harm");
            again.Turn("cut" + length, true);
            var next = new Config(json);
            next.Load();
            True(next.IsOn("cut" + length) && !File.Exists(json + ".new"), "and the next change is saved");
        }
        File.Delete(json); // Windows was in the middle of an exchange of a version before
        var missing = new Config(json);
        missing.Load();
        True(missing.IsOn("pulse") && missing.Mended != null && File.Exists(json), "without the file the one from before counts");

        string half = file + ".99999.new";
        File.WriteAllText(half, "half");
        File.SetLastWriteTimeUtc(half, DateTime.UtcNow.AddMinutes(-5));
        SafeFile.Write(file, Lines(1));
        True(!File.Exists(half), "halves that were left are cleared away");
    }

    static void Writes(string root, int from) // the child; each one counts from another number, so that its writing is told from the last one's
    {
        var config = new Config(Path.Combine(root, "cut.json"));
        config.Load();
        for (int i = from; ; i++)
        {
            SafeFile.Write(Path.Combine(root, "cut.ini"), Lines(i));
            config.Turn("other", i % 2 == 0);
            if (i == from) File.WriteAllText(Path.Combine(root, "writes"), "");
        }
    }

    // ---- damaged ----

    static void Damaged(string root)
    {
        string file = Path.Combine(root, "damaged.json");
        var good = new Config(file) { AutoUpdate = true };
        good.Turn("pulse", true);
        good.Turn("netspeed", true);
        good.Save(); // so the one before says the same
        string whole = File.ReadAllText(file), before = File.ReadAllText(file + ".before");
        var damages = new Dictionary<string, string> { { "empty", "" }, { "cut short", whole.Substring(0, whole.Length / 2) }, { "only zeros", new string('\0', whole.Length) },
            { "no settings at all", "[1,2,3]" }, { "something else", "{\"a\":1}" }, { "garbage", "\uFFFD\u0001{{{\"" } };
        foreach (var d in damages)
        {
            File.WriteAllText(file, d.Value);
            File.WriteAllText(file + ".before", before);
            File.Delete(file + ".damaged");
            var c = new Config(file);
            c.Load();
            True(c.IsOn("pulse") && c.IsOn("netspeed") && c.AutoUpdate, "hub.json is " + d.Key + ": the settings are back");
            True(File.ReadAllText(file + ".damaged") == d.Value, d.Key + ": the damaged one is kept");
            True(c.Mended != null && c.Mended.Contains("again as they were"), d.Key + ": the user is told");
            var next = new Config(file);
            next.Load();
            True(next.IsOn("pulse") && next.Mended == null, d.Key + ": and next time all is well");
        }
        File.WriteAllText(file, "x");
        File.WriteAllText(file + ".before", "y");
        var lost = new Config(file);
        lost.Load();
        True(!lost.IsOn("pulse") && lost.Mended.Contains("could not be saved") && File.ReadAllText(file) == "x", "both damaged: it starts, says so, and leaves them alone");
        lost.Turn("pulse", true);
        var after = new Config(file);
        after.Load();
        True(after.IsOn("pulse") && after.Mended == null, "and works on");
    }

    // ---- another format ----

    static void Formats(string root)
    {
        string file = Path.Combine(root, "format.json");
        const string old = "{\"enabled\":[\"pulse\"],\"autoUpdate\":true,\"told\":\"\"}";
        File.WriteAllText(file, old);
        var steps = Config.Steps;
        try
        {
            Config.Steps = new Action<Dictionary<string, object>>[] { delegate(Dictionary<string, object> d) { d["enabled"] = new object[0]; throw new InvalidOperationException("test"); } };
            var c = new Config(file);
            c.Load();
            True(c.IsOn("pulse") && c.AutoUpdate && c.Mended == null, "a step that fails half way changes nothing");
            True(File.ReadAllText(file) == old, "and the file is as it was");
            c.Turn("netspeed", true);
            True(!File.ReadAllText(file).Contains("\"format\""), "it keeps its old format, so the step is tried again later");
        }
        finally { Config.Steps = steps; }
        var fine = new Config(file);
        fine.Load();
        fine.Turn("other", true);
        True(fine.IsOn("pulse") && fine.IsOn("netspeed") && File.ReadAllText(file).Contains("\"format\":1"), "when it works, the new format is written");

        File.WriteAllText(file, "{\"format\":7,\"enabled\":[\"pulse\"],\"groups\":{\"a\":[1,2]},\"autoUpdate\":true}");
        var older = new Config(file);
        older.Load();
        older.Turn("netspeed", true);
        string text = File.ReadAllText(file);
        True(older.IsOn("pulse") && text.Contains("\"format\":7") && text.Contains("\"groups\":{\"a\":[1,2]}") && text.Contains("netspeed"), "what a newer Pill Hub has written is not lost in an older one: " + text);
    }

    // ---- the log ----

    static void Journals(string root)
    {
        string file = Path.Combine(root, "journal.txt");
        Journal.Write(file, "1.2.3", "pulse", Journal.PillCrash, "first\r\nsecond\tthird\nfourth");
        var parts = Journal.Read(File.ReadAllText(file));
        True(parts != null && parts[1] == "1.2.3" && parts[2] == "" + Environment.OSVersion.Version.Build && parts[3] == "pulse" && parts[4] == "pill-crash" && parts[5] == "first | second third fourth", "a line has all its parts, whatever the text is");
        True(Journal.Read("2026-01-01T10:00:00  a line of a version before") == null, "a line of a version before is known as such");
        File.Delete(file);
        long largest = 0;
        var watch = Stopwatch.StartNew();
        int count; // the long run:  $env:SAFETY_LINES = 100000; .\tests\quick.ps1 -Only Safety -Seconds 1200
        if (!int.TryParse(Environment.GetEnvironmentVariable("SAFETY_LINES"), out count)) count = 5000;
        for (int i = 0; i < count; i++)
        {
            Journal.Write(file, "1.2.3", "hub", Journal.Note, "event " + i);
            if (i % 500 == 0) largest = Math.Max(largest, new FileInfo(file).Length);
        }
        var lines = File.ReadAllLines(file);
        True(largest <= Journal.Most, "over " + count + " lines the log stays small: " + largest);
        True(lines.Length > 500 && lines.All(l => Journal.Read(l) != null), "every line of it can be read by a program");
        True(lines[lines.Length - 1].EndsWith("event " + (count - 1)) && lines[lines.Length - 2].EndsWith("event " + (count - 2)), "and what came just before the end is there");
        Console.WriteLine("      a line of the log takes " + (watch.Elapsed.TotalMilliseconds / count).ToString("0.00") + " ms, and " + lines.Length + " of them are kept");
    }

    // ---- failures that are told apart ----

    static void MakePill(string root, string template, string id, string role, bool program)
    {
        string folder = Path.Combine(root, "widgets", id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "widget.json"), template.Replace("__ID__", id).Replace("__NAME__", "Test " + id).Replace("__EXE__", "Safety-" + id).Replace("\"exe\":", "\"args\": \"" + role + "\", \"exe\":"));
        if (program) File.Copy(Me, Path.Combine(folder, "Safety-" + id + ".exe"), true);
    }

    static void Failures(string root, string template)
    {
        MakePill(root, template, "crashes", "--crashes", true);
        MakePill(root, template, "hangs", "--hangs", true);
        MakePill(root, template, "healthy", "--healthy", true);
        MakePill(root, template, "missing", "--healthy", false);
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubSafetyTest", StartupFolder = Path.Combine(root, "none") };
        Func<string, MethodInfo> of = delegate(string name) { return typeof(Hub).GetMethod(name, All); };
        of("ReadWidgets").Invoke(hub, null);
        True(hub.Widgets.Count == 4, "the four pills of the test are there: " + hub.Widgets.Count);
        foreach (var w in hub.Widgets) { hub.Config.Turn(w.M.Id, true); of("StartNow").Invoke(hub, new object[] { w }); }
        var healthy = hub.Find("healthy");
        int was = healthy.Proc.Id, hung = hub.Find("hangs").Proc.Id;
        var watch = Stopwatch.StartNew();
        double noticed = 0;
        while (watch.Elapsed.TotalSeconds < 35 && (noticed == 0 || hub.Find("crashes").Problem == null))
        {
            of("WatchAll").Invoke(hub, null);
            var h = hub.Find("hangs");
            if (noticed == 0 && h.Proc != null && h.Proc.Id != hung) noticed = watch.Elapsed.TotalSeconds;
            Thread.Sleep(2000);
        }
        True(noticed > 0 && noticed < 30, "a pill that hangs is ended and started again within 30 seconds: " + noticed.ToString("0") + " s");
        True(hub.Find("crashes").Problem != null && hub.Find("crashes").Proc == null, "one that keeps crashing is left off after three tries");
        True(healthy.Proc != null && healthy.Proc.Id == was && !healthy.Proc.Ended(0), "the healthy one beside them went on all the time");
        True(hub.Find("missing").Problem != null, "one without its program says so");
        try { typeof(Hub).GetMethod("Download", All); hub.CheckNow(); hub.Finish(); } catch (Exception e) { True(false, "looking for updates: " + e); }

        // the hub itself: a copy that breaks
        using (var p = Child("--breaks \"" + root + "\"")) True(p.WaitForExit(15000) && p.ExitCode != 0, "a program that breaks ends");

        var kinds = File.ReadAllLines(Path.Combine(root, "log.txt")).Select(l => Journal.Read(l)).Where(l => l != null).ToList();
        Func<string, string, bool> told = delegate(string kind, string part) { return kinds.Exists(l => l[4] == kind && l[3] == part); };
        True(told("pill-crash", "crashes"), "the log tells of the crash of a pill");
        True(told("pill-hang", "hangs") && !told("pill-crash", "hangs"), "of one that hangs, and does not call it a crash");
        True(told("pill-start", "missing"), "of one that does not start");
        True(told("update", "updates"), "of updates that could not be looked for");
        True(told("app-crash", "hub"), "and of the end of the hub itself");
        True(!kinds.Exists(l => l[3] == "healthy"), "of the healthy one there is nothing to tell");
        foreach (var w in hub.Widgets) if (w.Proc != null) { w.Proc.Kill(); w.Proc.Ended(3000); }
        hub.End(false);
    }

    static int Pill(string role) // what a pill of the test does
    {
        if (role == "--crashes") { Thread.Sleep(300); return 3; }
        using (var f = new Form { Text = "Safety", ShowInTaskbar = false })
        {
            SetProp(f.Handle, "PillHub.Pill", new IntPtr(16)); // as a pill marks its window; it is never shown
            if (role == "--hangs") Thread.Sleep(60000);
            var end = new System.Windows.Forms.Timer { Interval = 60000 };
            end.Tick += delegate { Application.ExitThread(); };
            end.Start();
            Application.Run();
        }
        return 0;
    }

    [STAThread]
    static int Main(string[] a)
    {
        SetErrorMode(0x8003); // Windows shows no message about a program that breaks here
        if (a[0] == "--writes") { Writes(a[1], int.Parse(a[2])); return 0; }
        if (a[0] == "--breaks") { Log.File = Path.Combine(a[1], "log.txt"); Log.WatchApp(); throw new InvalidOperationException("This is the test."); }
        if (a[0].StartsWith("--")) return Pill(a[0]);
        string root = Path.Combine(a[0], "safety-test");
        Directory.CreateDirectory(root);
        string template = File.ReadAllText(Path.Combine(a[0], "template.json"));
        Log.File = Path.Combine(root, "log.txt");
        // they do not touch each other's files, so they need not wait for each other
        var all = new List<Thread>();
        foreach (Action one in new Action[] { delegate { Cut(root); }, delegate { Journals(root); }, delegate { Damaged(root); Formats(root); } })
        {
            var run = one;
            var t = new Thread(delegate() { try { run(); } catch (Exception e) { True(false, e.ToString()); } });
            t.Start();
            all.Add(t);
        }
        string own = Path.Combine(a[0], "safety-pills");
        Directory.CreateDirectory(own);
        try { Failures(own, template); } catch (Exception e) { True(false, e.ToString()); }
        foreach (var t in all) t.Join();
        Console.WriteLine("Safety: " + (bad == 0 ? done + " checks passed" : bad + " FAILED of " + done));
        return bad == 0 ? 0 : 1;
    }
}
