// The report of a problem, what is taken out of it, and who may use which pill. Nothing is sent, and no pill is started.
//   SupportTest.exe <folder>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

static class SupportTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    // ---- what is taken out ----

    static string Clean(string s) { return Report.Clean(s, "Maria Lund", "LUND-PC", @"C:\Users\Maria Lund"); }

    static void Cleaning()
    {
        // made up, one or more of each kind: the text, and what may not be left of it
        var secrets = new[,]
        {
            { @"at C:\Users\Maria Lund\AppData\Local\PillHub\log.txt", "Lund" },
            { @"at c:\users\maria lund\Desktop", "lund" },
            { @"D:\Users\Someone Else\notes.txt", "Someone" },
            { @"C:/Users/other/notes.txt", "other" },
            { "Maria Lund is signed in", "Maria" },
            { "on LUND-PC", "LUND" },
            { "from maria.lund+test@mail.example.com now", "maria" },
            { "GET https://api.example.com/bot123/send?chat=77&text=hello", "hello" },
            { "GET https://api.example.com/v1/users/maria", "users" },
            { @"cannot open \\server01\private\list.txt", "server01" },
            { "bot 123456789:AAE-abcdefghijklmnopqrstuvwxyz012345", "abcdefgh" },
            { "token=abc123 next", "abc123" },
            { "\"password\": \"hunter2\"", "hunter2" },
            { "Authorization: Bearer xyz9", "xyz9" },
            { "id 0123456789abcdef0123456789abcdef", "0123456789abcdef" },
            { "from 192.168.1.23:8080", "192.168" },
            { "from 84.12.7.200.", "84.12" },
            { "from fe80:0:0:1:2:3:4:5 now", "fe80" },
            { "from fe80:12ab::9f now", "12ab" },
            { "to (10.0.0.12)", "10.0.0" },
            { "from ::1 and fe80::1%5", "::1" },
            { "adapter 00-1A-2B-3C-4D-5E", "1A-2B" },
            { "call +49 151 2345 6789", "2345" },
        };
        for (int i = 0; i < secrets.GetLength(0); i++)
        {
            string got = Clean(secrets[i, 0]);
            True(got.IndexOf(secrets[i, 1], StringComparison.OrdinalIgnoreCase) < 0, "taken out of \"" + secrets[i, 0] + "\": " + got);
        }
        // and what a report is for stays
        foreach (var good in new[]
        {
            "Pill Hub 1.5.2+4675658", "Windows 10.0.19045.0, 64 bit, .NET 4.0.30319.42000", "2026-12-28T10:11:12",
            "System.IO.IOException: The process cannot access the file.", "   at Hub.StartNow(Widget w)", "   at System.Collections.Generic.List`1.get_Item(Int32 index)",
            "NetSpeedPill 1.7.2 ended with code 0xC0000005, fault 2 in ten minutes", "PulsePill did not answer for 15 seconds"
        })
            True(Clean(good) == good, "stays as it is: \"" + good + "\" -> \"" + Clean(good) + "\"");
        True(Clean("https://github.com/x/y") == "https://github.com/[...]", "of an address the server stays");
        True(Report.Clean("a b", null, "", "") == "a b", "a PC without names is no problem");
    }

    static void Reports(string root)
    {
        Directory.CreateDirectory(root);
        Log.File = null;
        var hub = NewHub(root);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        for (int i = 0; i < 100; i++) Log.Write("line " + i + ".");
        try { Broken(); } catch (Exception e) { Log.Write(e); }
        Log.Write(Journal.PillCrash, "pulse", "PulsePill ended in " + home + @"\somewhere");
        string facts = Report.Facts(hub);
        True(facts.StartsWith("Pill Hub " + Report.Build) && facts.Contains("Windows " + Environment.OSVersion.Version), "the facts begin with the exact version and Windows: " + facts.Substring(0, 80));
        True(facts.Contains("SupportTest.Broken"), "a fault names the method it happened in");
        True(facts.Contains("pill-crash") && facts.Contains("line 99.") && !facts.Contains("line 1."), "the last lines of the log are there, not all of it");
        True(facts.IndexOf(home, StringComparison.OrdinalIgnoreCase) < 0 && !Regex.IsMatch(facts, @"(?i)(?<!\w)" + Regex.Escape(Environment.UserName) + @"(?!\w)"), "without the folder and the name of the user");

        string with = Report.Write("PH-1", "It vanished", "", "I clicked", facts), without = Report.Write("PH-1", "It vanished", "", "I clicked", null);
        True(with.Contains(facts) && with.Contains("It vanished") && with.Contains("I clicked") && !with.Contains("What I expected"), "all of it is in the text, and an empty answer is left out");
        True(!without.Contains("Windows") && !without.Contains("line 99") && without.Contains("It vanished"), "without the facts when the user does not want them");

        var numbers = new HashSet<string>(Enumerable.Range(0, 5000).Select(n => Report.NewNumber()));
        True(numbers.Count == 5000 && numbers.All(n => Regex.IsMatch(n, "^PH-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$")), "5,000 numbers, each only once and easy to read out: " + numbers.First());

        hub.End(false);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Broken() { throw new InvalidOperationException("on purpose"); }

    static Hub NewHub(string root)
    {
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubSupportTest", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        return hub;
    }

    // ---- plans ----

    class Service : IPlans
    {
        public Plan Plan; public bool Down;
        public Plan Current() { if (Down) throw new IOException("the service does not answer"); return Plan; }
    }

    static readonly Manifest Paid = new Manifest { Id = "paid", Name = "Paid", Paid = true }, Free = new Manifest { Id = "free", Name = "Free" };

    static void Plans()
    {
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var now = start;
        var service = new Service();
        var access = new Access(service, () => now);
        Func<bool> may = () => access.Of(Paid).Yes;
        Action<PlanState, int, int> plan = (state, ends, confirmed) => service.Plan = new Plan { State = state, Ends = start.AddDays(ends), Confirmed = start.AddDays(confirmed) };

        True(Access.Everything.Of(Paid).Yes && Access.Everything.Of(Free).Yes, "as it is today: no plans, everything runs");
        True(!may() && access.Of(Paid).Why.Contains("could not be checked"), "nothing known yet: " + access.Of(Paid).Why);
        plan(PlanState.Free, 0, 0);
        True(!may() && access.Of(Paid).Why.Contains("paid plan"), "free: " + access.Of(Paid).Why);
        plan(PlanState.Active, 30, 0);
        True(may(), "active");
        now = start.AddDays(20); plan(PlanState.Cancelled, 30, 20);
        True(may(), "cancelled: until the end of the paid time");
        now = start.AddDays(31);
        True(!may(), "and not after it");
        plan(PlanState.Expired, 30, 31);
        True(!may() && access.Of(Paid).Why.Contains("ended") && access.Of(Paid).Why.Contains("kept"), "expired: " + access.Of(Paid).Why);
        plan(PlanState.Active, 61, 32); now = start.AddDays(32);
        True(may(), "renewed: at once");

        // offline: the last thing that is known gets old
        plan(PlanState.Active, 30, 5); now = start.AddDays(29);
        True(may(), "offline within the paid time");
        now = start.AddDays(43);
        True(may(), "offline 13 days after it: a renewal could not be heard of");
        now = start.AddDays(45);
        True(!may(), "offline 15 days after it: no longer");
        plan(PlanState.Active, 30, 5); now = start.AddDays(-400);
        True(may(), "a clock that was set back closes nothing");
        plan(PlanState.Expired, 30, 31); now = start.AddDays(1);
        True(!may(), "and opens nothing");

        // outage: the service answers with an error
        plan(PlanState.Active, 30, 0); now = start.AddDays(10);
        may();
        service.Down = true;
        True(may(), "outage: the last answer counts");
        now = start.AddDays(50);
        True(!may(), "but not for ever");
        True(!new Access(service, () => now).Of(Paid).Yes, "an outage at the very first start opens nothing");
        True(new Access(service, () => now).Of(Free).Yes, "and a free pill never asks");
        service.Down = false;
        plan(PlanState.Active, 90, 50);
        True(may(), "when it is back, so is the plan");
    }

    // ---- a paid pill on the taskbar, and the plan ends ----

    static string All1(string root) { return string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("log.txt")).OrderBy(f => f).Select(f => f + "|" + BitConverter.ToString(File.ReadAllBytes(f)))); }

    static void Layout(string root)
    {
        string folder = Path.Combine(root, "widgets", "paid");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "widget.json"), "{\"id\":\"paid\",\"name\":\"Paid\",\"version\":\"1.0.0\",\"exe\":\"Paid.exe\",\"paid\":true}"); // without its program, so nothing starts
        File.WriteAllText(Path.Combine(folder, "settings.ini"), "place=140\nstack=7\nturn=2\ncolour=blue");
        var hub = NewHub(root);
        var service = new Service { Plan = new Plan { State = PlanState.Active } };
        hub.Access = new Access(service, null);
        hub.Config.Turn("paid", true);
        var w = hub.Find("paid");
        Action look = delegate { hub.PlanChanged(); hub.Finish(); };
        look();
        True(w.Problem.Contains("program file is missing"), "with a plan it is started (and there is no program in this test): " + w.Problem);
        string before = All1(root);
        foreach (var state in new[] { PlanState.Expired, PlanState.Active, PlanState.Free, PlanState.Active })
        {
            service.Plan = new Plan { State = state };
            look();
            True(w.Problem.Contains("program file is missing") == (state == PlanState.Active), state + ": " + w.Problem);
            True(hub.Config.IsOn("paid") && All1(root) == before, state + ": it stays switched on, and no file has changed");
        }
        hub.End(false);
    }

    // the pills and the window do not know of plans
    static void Apart(string source)
    {
        var words = new Regex(@"\b(Plan|IPlans|PlanState)\b");
        foreach (var folder in new[] { "pills", "pill-kit", "shared", "hub" })
            foreach (var file in Directory.GetFiles(Path.Combine(source, folder), "*.cs", SearchOption.AllDirectories))
                if (Path.GetFileName(file) != "Access.cs") True(!words.IsMatch(File.ReadAllText(file)), Path.GetFileName(file) + " does not name a plan");
        int asks = Directory.GetFiles(Path.Combine(source, "hub"), "*.cs", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "Access.cs").Sum(f => Regex.Matches(File.ReadAllText(f), @"Access\.Of\(").Count);
        True(asks == 2, "Access.Of is asked at the start of a pill and when the plan changes, and nowhere else: " + asks);
    }

    static int Main(string[] a)
    {
        string root = Path.Combine(a[0], "support-test");
        Cleaning();
        Reports(Path.Combine(root, "report"));
        Plans();
        Layout(Path.Combine(root, "layout"));
        Apart(a[1]);
        Console.WriteLine("Support: " + (bad == 0 ? done + " checks passed" : bad + " FAILED of " + done));
        return bad == 0 ? 0 : 1;
    }
}
