// PulsePill's own tests: the rules of Boost and Auto Boost, the lists of apps, and pictures of the panel in every state.
// Nothing is shown on the screen, and no other program is touched: only the memory of this test itself is taken back.
//   Tests.exe [folder for the pictures]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

static class PulseTests
{
    static int bad, done;
    static void Same(object expected, object got, string what)
    {
        done++;
        if (Equals(expected, got)) return;
        bad++;
        Console.WriteLine("FAIL  " + what + ": expected " + expected + ", got " + got);
    }
    static void True(bool ok, string what) { Same(true, ok, what); }

    // ---- Boost ----

    static readonly HashSet<string> awake = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Apps\Front\front.exe", @"C:\Apps\Music\music.exe" };
    static readonly List<string> security = new List<string> { @"C:\Program Files\Guard" };
    static bool Takes(string path, long mb = 100, long used = 0, bool soundIsKnown = true)
    {
        return BoostRules.Takes(new Resting { Path = path, Size = mb * 1048576, Before = 1000, After = 1000 + used }, awake, soundIsKnown, @"C:\Windows", security);
    }

    static void BoostTests()
    {
        True(Takes(@"C:\Apps\Any\any.exe"), "a resting app of any name gives memory back");
        True(!Takes(@"C:\apps\front\FRONT.exe"), "the app in front is left alone, however its path is written");
        True(!Takes(@"C:\Apps\Music\music.exe"), "one that plays sound is left alone");
        True(!Takes(@"C:\Windows\explorer.exe"), "parts of Windows are left alone");
        True(Takes(@"C:\WindowsApps\x.exe"), "but not everything whose folder begins like that");
        True(!Takes(@"C:\Program Files\Guard\Agent\agent.exe"), "nothing of the antivirus is touched");
        True(Takes(@"C:\Program Files\Guardian\x.exe"), "one with a name like it is no antivirus");
        True(!Takes(@"C:\Apps\Any\any.exe", 8), "a small one is not worth it");
        True(!Takes(@"C:\Apps\Any\any.exe", 100, 400000), "one that works is left alone");
        True(Takes(@"C:\Apps\Any\any.exe", 100, 150000), "a little activity is rest");
        True(!Takes(@"C:\Apps\Any\any.exe", 100, 150000, false) && Takes(@"C:\Apps\Any\any.exe", 100, 0, false), "when nobody knows what plays, only one that does nothing at all is taken");
        True(!Takes(null) && !Takes(""), "one that Windows says nothing about is left alone");
        True(!Takes(@"C:\Apps\Any\any.exe", 100, -500), "a reading that cannot be is not trusted");

        var roots = new[] { @"C:\Program Files", @"C:\Program Files (x86)" };
        Same(@"C:\Program Files\Maker", BoostRules.MakersFolder(@"C:\Program Files\Maker\Product\ui.exe", roots), "the whole folder of the maker is protected");
        Same(@"C:\Guard", BoostRules.MakersFolder(@"C:\Guard\ui.exe", roots), "also in another place");
        Same(null, BoostRules.MakersFolder("windowsdefender://", roots), "an address is no folder");
        Same(null, BoostRules.MakersFolder(@"C:\ui.exe", roots), "a whole drive is never protected");

        Same(300.0, BoostRules.Gain(new double[] { 1000, 1005, 1000, 1002, 1000 }, new double[] { 1300, 1290, 1300, 1310, 1300 }), "the gain is the difference that was measured");
        Same(0.0, BoostRules.Gain(new double[] { 1000, 1050, 990, 1000, 1010 }, new double[] { 1080, 1090, 1070, 1085, 1080 }), "what comes and goes by itself is no gain");
        Same(0.0, BoostRules.Gain(new double[] { 1000, 1000, 1000, 1000, 1000 }, new double[] { 900, 900, 900, 900, 900 }), "less is no gain");
        True(double.IsNaN(BoostRules.Gain(new double[] { 1, double.NaN, 1, 1, 1 }, new double[] { 2, 2, 2, 2, 2 })), "without a reading there is no result");
        Same("812 MB more free, from 14 apps", BoostRules.Say(812, 14), "said as it was measured");
        Same("1.5 GB more free, from 1 app", BoostRules.Say(1536, 1), "one app");
        Same("No gain: the apps need what they hold.", BoostRules.Say(0, 5), "no gain is said too");
        Same("Nothing to free: no large app rests.", BoostRules.Say(0, 0), "nobody rests");
        True(BoostRules.Say(500, 0).StartsWith("Nothing"), "memory that others freed meanwhile is not claimed");
        True(BoostRules.Say(double.NaN, 3).Contains("could not be measured"), "an unknown result is called that");

        foreach (double gain in new[] { double.NaN, 0, 812, 12000 })
            foreach (int apps in new[] { 0, 1, 88 }) True(PanelLook.Fits("At 11:45 PM: " + BoostRules.Say(gain, apps)), "fits: " + BoostRules.Say(gain, apps));
        foreach (string note in new[] { "Boost has just run. Try again in a few seconds.", "Windows asks for your permission\u2026", "The file cache was not emptied (1223).", "File cache: 12.4 GB before, 812 MB now" }) True(PanelLook.Fits(note), "fits: " + note);

        var folders = Boost.SecurityFolders();
        Console.WriteLine("      protected on this PC: " + (folders.Count == 0 ? "nothing is registered" : folders.Count + " folders"));
        foreach (var f in folders) True(f.Length > 3 && !f.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase), "a protected folder is one program's, not all: " + f);
        True(Sound.Playing() != null, "Windows says which apps play sound");
    }

    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);

    // the way Boost gets memory back, tried on this program alone
    static void OwnMemory()
    {
        const int mb = 400;
        IntPtr held = Marshal.AllocHGlobal(new IntPtr(mb * 1048576L));
        for (long i = 0; i < mb * 1048576L; i += 4096) Marshal.WriteByte(new IntPtr(held.ToInt64() + i), 1);
        using (var me = Process.GetCurrentProcess())
        {
            long holds = me.WorkingSet64;
            True(EmptyWorkingSet(me.Handle), "Windows does it");
            me.Refresh();
            Console.WriteLine("      this test held " + holds / 1048576 + " MB, and " + me.WorkingSet64 / 1048576 + " MB afterwards");
            True(me.WorkingSet64 < holds / 4, "the memory is given back");
            Same((byte)1, Marshal.ReadByte(new IntPtr(held.ToInt64() + 200 * 1048576L)), "and nothing in it is lost");
        }
        Marshal.FreeHGlobal(held);
    }

    // ---- Auto Boost ----

    // What the pill spends every few seconds for ever, so that a change to it shows here.
    static void Cost()
    {
        using (var metrics = new Metrics())
        {
            metrics.Read(); // the first one opens the counters
            var self = Process.GetCurrentProcess();
            double before = self.TotalProcessorTime.TotalMilliseconds;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) metrics.Read();
            double took = clock.Elapsed.TotalMilliseconds / 40;
            self.Refresh();
            Console.WriteLine("      one reading of processor, memory and graphics: {0:0.00} ms, {1:0.00} ms of it on the processor", took, (self.TotalProcessorTime.TotalMilliseconds - before) / 40);
            BarMap map;
            clock.Restart();
            for (int i = 0; i < 40; i++) Placement.Locate(3, false, out map);
            Console.WriteLine("      one look for its place on the taskbar: {0:0.00} ms", clock.Elapsed.TotalMilliseconds / 40);
            foreach (int outline in new[] { 0, 15 })
            {
                var style = new BarStyle { Outline = outline };
                var values = new Sample { Readings = new double[] { 0, 0, 0 } };
                using (var b = new Bitmap(190, 50, PixelFormat.Format32bppPArgb))
                using (var g = Graphics.FromImage(b))
                {
                    clock.Restart();
                    for (int i = 0; i < 200; i++)
                    {
                        values.Readings[0] = i % 100; values.Readings[1] = (i * 7) % 100; values.Readings[2] = (i * 3) % 100;
                        new Design(g).PillOnBar(values, new[] { 0, 1, 2 }, BarRows.Of(45, 1.25f), false, false, style);
                    }
                    Console.WriteLine("      one drawing with outline {0}: {1:0.00} ms", outline, clock.Elapsed.TotalMilliseconds / 200);
                }
            }
        }
    }

    // What an hour on the taskbar creates is cleared up on the way. By itself .NET waits for as much as the processor's cache holds.
    static void AnHour()
    {
        Func<double> mb = delegate { using (var p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 / 1048576.0; };
        var metrics = new Metrics();
        Action round = delegate
        {
            metrics.Read();
            using (var b = new Bitmap(190, 50, PixelFormat.Format32bppPArgb)) using (var g = Graphics.FromImage(b)) new Design(g).PillOnBar(metrics.Current, new[] { 0, 1, 2 }, BarRows.Of(45, 1.25f), false, false);
        };
        AppDomain.MonitoringIsEnabled = true;
        BarMap map;
        round(); Placement.Locate(3, false, out map); BarWatch.ClearUp();
        double start = mb(), most = 0;
        int swept = GC.CollectionCount(0);
        long made = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
        for (int second = 0; second < 3600; second += 2)
        {
            round();
            if (second % 5 < 2) { Placement.Locate(3, false, out map); BarWatch.ClearUp(); }
            if (second % 60 == 0) most = Math.Max(most, mb() - start);
        }
        swept = GC.CollectionCount(0) - swept;
        GC.Collect(); // or the count is not up to date
        made = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - made;
        metrics.Dispose();
        Console.WriteLine("      an hour creates " + made / 1024 + " KB, is swept " + swept + " times, and takes " + most.ToString("0.0") + " MB more");
        True(most < 4, "the memory does not grow while it runs");
        True(swept < 30, "and it is not swept all the time");
    }

    static void AutoTests()
    {
        const long minute = 60000;
        var a = new AutoBoost();
        True(!a.Due(99, 0), "off at first");
        a.Configure(true, 85);
        True(!a.Due(84.9, 0) && a.Due(85, 0), "it starts when the threshold is reached");
        True(!a.Due(double.NaN, 0) && !a.Due(-1, 0) && !a.Due(120, 0), "never without a real reading");
        a.Started(0);
        True(!a.Due(95, minute), "not again while one runs");
        a.Finished(500, 4000);
        True(!a.Due(95, 4 * minute) && a.Due(95, 6 * minute), "memory that stays full is tried again after five minutes when it helped");
        a.Started(6 * minute);
        a.Finished(0, 6 * minute);
        True(!a.Due(95, 30 * minute) && a.Due(95, 37 * minute), "and after half an hour when there was nothing to get");
        a.Started(40 * minute);
        a.Finished(0, 40 * minute);
        True(!a.Due(80, 41 * minute) && !a.Due(90, 42 * minute) && a.Due(90, 47 * minute), "when memory was free in between, five minutes are enough");
        a.Configure(true, 200);
        Same(99, a.Threshold, "the threshold has a most");
        a.Configure(true, 0);
        Same(50, a.Threshold, "and a least");
        a.Started(100 * minute);
        a.Configure(true, 60);
        True(a.Due(70, 100 * minute), "another threshold counts at once");
        a.Configure(false, 60);
        True(!a.Due(99, 200 * minute), "switched off it never starts");
    }

    // ---- settings, read again while it runs ----

    static object Of(Pulse p, string field) { return typeof(Pulse).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(p); }

    static void SettingsTests()
    {
        string file = Path.GetTempFileName();
        File.WriteAllLines(file, new[] { "seconds=5", "cpu=0", "ram=1", "gpu=0", "autoBoost=1", "threshold=70", "locked=1", "taskbar=2000" });
        var p = new Pulse(file);
        p.LoadSettings();
        True((int)Of(p, "rate") == 5 && string.Join(",", (int[])Of(p, "parts")) == "1" && p.Auto.Enabled && p.Auto.Threshold == 70, "the settings are read");
        File.WriteAllLines(file, new[] { "seconds=2", "cpu=1", "ram=1", "gpu=0", "autoBoost=0", "threshold=90", "locked=1", "taskbar=2000" });
        p.LoadSettings();
        True((int)Of(p, "rate") == 2 && string.Join(",", (int[])Of(p, "parts")) == "0,1" && !p.Auto.Enabled && p.Auto.Threshold == 90, "and read again, also back to the usual values");
        File.WriteAllLines(file, new[] { "cpu=0", "ram=0", "gpu=0" });
        p.LoadSettings();
        Same("0,1,2", string.Join(",", (int[])Of(p, "parts")), "with everything switched off it shows all");
        p.Save();
        True(File.ReadAllLines(file).Length >= 9 && Array.IndexOf(File.ReadAllLines(file), "taskbar=2000") >= 0 && Array.IndexOf(File.ReadAllLines(file), "locked=1") >= 0, "its place is kept");
        p.Metrics.Dispose();
        File.Delete(file);
    }

    // ---- apps ----

    static Running R(string name, double value) { return new Running { Name = name, Value = value }; }
    static AppLoad Of(List<AppLoad> all, string name) { return all.Find(delegate(AppLoad a) { return a.Name == name; }); }

    static void AppTests()
    {
        var ids = new List<Running> { R("web", 10), R("web#1", 11), R("notes", 12), R("Idle", 0), R("_Total", 0), R("my#app", 13) };
        var cpu = new List<Running> { R("web", 40), R("web#1", 120), R("notes", 8), R("Idle", 600), R("_Total", 800), R("my#app", 4) };
        var all = AppLoads.ByName(ids, cpu, 8);
        Same(3, all.Count, "programs of one app are counted together; idle time and the total are no apps");
        Same(20.0, Of(all, "web").Value, "in percent of the whole processor");
        Same(11, Of(all, "web").Id, "the one that uses the most stands for the app");
        True(Of(all, "my#app") != null, "a name with such a sign in it stays whole");
        Same(null, AppLoads.ByName(ids, cpu.GetRange(0, 4), 8), "lists that do not fit together give nothing");
        cpu[2] = R("other", 8);
        Same(null, AppLoads.ByName(ids, cpu, 8), "and no value goes to a wrong app");

        var gpu = new List<Running> {
            R("pid_10_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 10), R("pid_11_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 15), R("pid_11_luid_0x0_0x1_phys_0_eng_3_engtype_VideoDecode", 20),
            R("pid_12_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 0), R("pid_99_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 50), R("something else", 5) };
        all = AppLoads.ByEngine(ids, gpu);
        Same(1, all.Count, "only apps that use the graphics, and that still run");
        Same(25.0, Of(all, "web").Value, "the busiest part of the card counts, over all programs of the app");

        Same("0.4%", AppLoads.Say(0, 0.44), "small"); Same("12%", AppLoads.Say(0, 12.2), "large"); Same("10%", AppLoads.Say(0, 9.96), "in between");
        Same("340 MB", AppLoads.Say(1, 340.0 * 1048576), "megabytes"); Same("1.2 GB", AppLoads.Say(1, 1229.0 * 1048576), "gigabytes");
        Same("Maker.App_hash", AppInfo.FamilyOf(@"C:\Program Files\WindowsApps\Maker.App_1.2.3.0_x64__hash\App\app.exe"), "an app of the Store is known by its package");
        Same(null, AppInfo.FamilyOf(@"C:\Program Files\App\app.exe"), "an ordinary one is not");
    }

    // with the real counters of this PC; only read
    static void RealApps()
    {
        using (var me = Process.GetCurrentProcess())
            for (int kind = 0; kind < 3; kind++)
            {
                var open = Stopwatch.StartNew();
                using (var loads = new AppLoads(kind))
                {
                    open.Stop();
                    double most = 0;
                    TimeSpan start = me.TotalProcessorTime;
                    for (int i = 0; i < 3; i++)
                    {
                        if (kind != 1 || i > 0) Thread.Sleep(400);
                        for (var busy = Stopwatch.StartNew(); kind == 0 && busy.ElapsedMilliseconds < 200; ) { }
                        var t = Stopwatch.StartNew();
                        loads.Read();
                        if (i > 0) most = Math.Max(most, t.Elapsed.TotalMilliseconds);
                    }
                    True(!loads.Failed && loads.Top != null, "there are numbers of " + kind);
                    if (loads.Top == null) continue;
                    if (kind == 0) True(loads.Top.Count > 0, "somebody uses the processor"); // on a quiet PC they may be fewer than five
                    if (kind == 1) Same(AppLoads.Shown, loads.Top.Count, "the list is full");
                    for (int i = 1; i < loads.Top.Count; i++) True(loads.Top[i - 1].Weight >= loads.Top[i].Weight, "the largest is first");
                    foreach (var app in loads.Top) True(app.Title.Length > 0 && app.Value > 0 && (kind == 1 || app.Value <= 100), "each has a name and a value that can be: " + app.Name + " is " + app.Title + ", " + app.Value);
                    int pictures = loads.Top.FindAll(delegate(AppLoad a) { return a.Icon != null || a.Glyph != null; }).Count;
                    Console.WriteLine("      " + new[] { "processor", "memory", "graphics" }[kind] + ": opened in " + open.ElapsedMilliseconds + " ms, a look takes " + most.ToString("0") + " ms, " + pictures + " of " + loads.Top.Count + " with a picture, " + loads.Others + " others");
                }
            }
    }

    // ---- pictures ----

    static AppLoad App(string title, double value, string file) { return new AppLoad { Name = title, Title = title, Value = value, Icon = file == null ? null : AppInfo.OfFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), file)).Icon }; }

    static Metrics Minute(bool readings)
    {
        var m = new Metrics();
        for (int i = 0; i <= 30; i++)
        {
            var s = new Sample { Time = 100000 + i * 2000, Total = 15.9, Available = 6.6 - i * 0.01, Cache = 5230, Engine = "3D" };
            if (readings)
            {
                s.Readings[0] = 14 + 9 * Math.Sin(i * 0.9) + (i == 17 ? 48 : 0);
                s.Readings[1] = 57 + i * 0.1;
                s.Readings[2] = i < 12 ? 3 : 22 + 6 * Math.Sin(i * 1.7);
            }
            else { s.Total = s.Available = 0; s.Cache = -1; s.Engine = ""; }
            m.History.Add(s);
            m.Current = s;
        }
        return m;
    }

    static void Shoot(string folder, string name, PanelState s, float scale)
    {
        Paint.Scale = scale;
        var look = new PanelLook(s);
        int w = look.PixelsWide, h = look.PixelsHigh;
        using (var picture = new Bitmap(w + 40, h + 40))
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(35, 69, 73));
            using (var panel = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var p = Graphics.FromImage(panel))
            {
                p.SmoothingMode = SmoothingMode.AntiAlias;
                p.PixelOffsetMode = PixelOffsetMode.HighQuality;
                p.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                look.Draw(p);
                g.DrawImageUnscaled(panel, 20, 20);
            }
            if (folder != null) picture.Save(Path.Combine(folder, "pulse-" + name + ".png"), ImageFormat.Png);
        }
        // everything that can be pressed is inside, apart from the others, and large enough
        for (int i = 0; i < look.Order.Count; i++)
        {
            var found = new Dictionary<int, int>();
            for (float y = 0; y < look.Height; y += 1) for (float x = 0; x < PanelLook.Width; x += 2) { int at = look.At(x, y); int n; found.TryGetValue(at, out n); found[at] = n + 1; }
            True(found.ContainsKey(look.Order[i]) && found[look.Order[i]] * 2 >= 24 * 24, "part " + look.Order[i] + " of " + name + " can be hit");
        }
    }

    static TempClean Tidy(int mb)
    {
        var clean = new TempClean(delegate { return null; });
        clean.Set(mb, 0);
        return clean;
    }

    static void Pictures(string folder)
    {
        var off = new AutoBoost(); var on = new AutoBoost(); on.Configure(true, 85);
        var m = Minute(true);
        TempClean never = Tidy(0), often = Tidy(500);
        Shoot(folder, "closed", new PanelState { Temp = never, Metrics = m, Auto = off }, 1.25f);
        var list = new AppLoads(1) { Top = new List<AppLoad> { App("Google Chrome", 1.9e9, "explorer.exe"), App("Visual Studio Code", 8.1e8, "notepad.exe"), App("A program with a name that is far too long for one line of this list", 3.2e8, "regedit.exe"), App("Services of Windows", 2.9e8, null), App("Notes", 1.1e8, null) }, Others = 87 };
        Shoot(folder, "memory", new PanelState { Temp = often, Metrics = m, Auto = on, Open = 1, Loads = list, Hover = PanelLook.Ram, Note = "812 MB more free, from 14 apps" }, 1.25f);
        list.Dispose();
        Shoot(folder, "measuring", new PanelState { Temp = never, Metrics = m, Auto = off, Open = 2, Working = true, Note = "Measuring\u2026", Focus = PanelLook.Gpu }, 1.25f);
        Shoot(folder, "nothing", new PanelState { Temp = often, Metrics = Minute(false), Auto = on, Focus = PanelLook.BoostNow, Note = "At 11:45 PM: No gain: the apps need what they hold." }, 1.25f);
        Shoot(folder, "large", new PanelState { Temp = often, Metrics = m, Auto = on, Hover = PanelLook.More }, 2f);
        // a low screen: all of it has to be on it
        Shoot(folder, "low", new PanelState { Temp = often, Metrics = m, Auto = on, Open = 0, Room = 712 }, 1.25f);
        True(new PanelLook(new PanelState { Temp = never, Metrics = m, Auto = on, Open = 0, Room = 712 }).PixelsHigh <= 712, "it fits on a low screen"); // at the scaling just used
        // Deep cleanup
        string[] apps = { "Discord", "Notion", "Spotify", "Teams" }, browsers = { "Chrome", "Edge" }, none = { };
        long[] sizes = { 1240, 860, 412, 236, 1630 };
        Shoot(folder, "clean-looking", new PanelState { Temp = never, Metrics = m, Auto = off, Cleans = true, Cleanup = CleanTest.At(Cleanup.Looking, new long[] { 0, 0, 412, 236, 1630 }, none, none, none, 0, 0, 0) }, 1.25f);
        Shoot(folder, "clean-found", new PanelState { Temp = never, Metrics = m, Auto = off, Cleans = true, Cleanup = CleanTest.At(Cleanup.Found, sizes, apps, browsers, new[] { "Claude", "Visual Studio Code", "WhatsApp" }, 1430, 0, 0), Hover = PanelLook.Kind + 1 }, 1.25f);
        Shoot(folder, "clean-little", new PanelState { Temp = never, Metrics = m, Auto = off, Cleans = true, Cleanup = CleanTest.At(Cleanup.Found, new long[] { 12, 0, 0, 3, 0 }, new[] { "A program with a name that is far too long for this line", "Another one with a long name" }, none, none, 0, 0, 0), Focus = PanelLook.Go }, 1.25f);
        Shoot(folder, "clean-done", new PanelState { Temp = never, Metrics = m, Auto = off, Cleans = true, Cleanup = CleanTest.At(Cleanup.Done, sizes, apps, browsers, none, 0, 2748, 14) }, 1.25f);
        Shoot(folder, "clean-large", new PanelState { Temp = never, Metrics = m, Auto = off, Cleans = true, Cleanup = CleanTest.At(Cleanup.Cleaning, sizes, apps, browsers, none, 0, 912, 0) }, 2f);
    }

    // A pill that is not seen must not draw: inside the taskbar, Windows shows what a hidden window draws all the same.
    static void Unseen()
    {
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Paint.Scale = 1.25f;
        var pulse = new Pulse(Path.Combine(Path.GetTempPath(), "PillUnseen-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ini"));
        typeof(Layer).GetMethod("Create", inside).Invoke(pulse, new object[] { "PulsePill unseen", 0x08000000 });
        pulse.Slot = new Slot { W = 150, H = 40 };
        object place = typeof(Pulse).GetField("place", inside).GetValue(pulse);
        var hidden = typeof(BarPlace).GetProperty("NoRoom").GetSetMethod(true);
        var draw = typeof(Pulse).GetMethod("Draw", inside);
        Native.RECT box;
        hidden.Invoke(place, new object[] { true });
        draw.Invoke(pulse, null);
        Native.GetWindowRect(pulse.Handle, out box);
        Same(0, box.Right - box.Left, "a pill that is not seen puts nothing on the screen");
        hidden.Invoke(place, new object[] { false });
        draw.Invoke(pulse, null);
        Native.GetWindowRect(pulse.Handle, out box);
        Same(150, box.Right - box.Left, "and one that is seen does");
        pulse.Destroy();
    }

    // The window of the panel, never shown: a click in the middle of each part, in the points of the screen, does what the part is for.
    static void Clicks()
    {
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Paint.Scale = 1.25f;
        string file = Path.Combine(Path.GetTempPath(), "PillClicks-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ini");
        var pulse = new Pulse(file);
        var panel = pulse.Panel = new Details(pulse);
        var state = (PanelState)typeof(Details).GetField("state", inside).GetValue(panel);
        typeof(PanelState).GetField("Cleanup").SetValue(state, new Cleanup(new CleanPlaces())); // it has nowhere to look
        var message = typeof(Details).GetMethod("Message", inside);
        Func<int, PanelLook> press = delegate(int part)
        {
            panel.Render();
            var look = (PanelLook)typeof(Details).GetField("look", inside).GetValue(panel);
            var areas = (Dictionary<int, RectangleF>)typeof(PanelLook).GetField("areas", inside).GetValue(look);
            RectangleF r = areas[part];
            float times = Paint.Scale * look.Larger;
            var at = new IntPtr((int)((r.Top + r.Height / 2) * times) << 16 | (int)((r.Left + r.Width / 2) * times));
            foreach (uint m in new uint[] { 0x200, 0x201, 0x202 }) message.Invoke(panel, new object[] { m, IntPtr.Zero, at, IntPtr.Zero });
            return look;
        };
        panel.Render();
        press(PanelLook.Ram);
        Same(1, state.Open, "a click on RAM opens its list");
        Same(PanelLook.Ram, state.Hover, "and it is lit");
        press(PanelLook.Ram);
        Same(-1, state.Open, "a second click closes it");
        press(PanelLook.Auto);
        True(pulse.Auto.Enabled, "the switch of Auto Boost");
        press(PanelLook.TempAuto);
        Same(500, pulse.Temp.Limit, "the switch of the automatic cleaning, at its first size");
        press(PanelLook.TempBigger);
        Same(1024, pulse.Temp.Limit, "one size more");
        press(PanelLook.TempSmaller);
        press(PanelLook.TempSmaller);
        Same(250, pulse.Temp.Limit, "and less");
        press(PanelLook.TempAuto);
        Same(0, pulse.Temp.Limit, "off again");
        True(File.ReadAllText(file).Contains("tempLimit=0") && File.ReadAllText(file).Contains("tempSize=250"), "both are saved");
        press(PanelLook.TempAuto);
        Same(250, pulse.Temp.Limit, "on again, at the size from before");
        state.Cleans = true; // the way there shows the window, so it is not pressed here
        press(PanelLook.Go);
        True(!state.Cleanup.Settled, "a second click right after it does not stop it");
        for (int i = 0; i < 400 && state.Cleanup.Working; i++) Thread.Sleep(5);
        Same(Cleanup.Found, state.Cleanup.Stage, "Scan looks");
        press(PanelLook.Back);
        True(!state.Cleans, "the arrow leads back");
        True(!panel.Visible, "nothing was shown");
        panel.Destroy();
        pulse.Metrics.Dispose();
        File.Delete(file);
    }

    // ---- the right-click menu: its words must not depend on what was drawn before ----

    static byte[] MenuPicture(string file)
    {
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var menu = new BarMenu();
        menu.Add("\uE9D9", "Open panel", "or click the pill", delegate { });
        menu.Add("\uE945", "Boost now", "frees memory of resting apps", delegate { });
        menu.Add("\uE7F4", "Task Manager", null, delegate { });
        typeof(BarMenu).GetMethod("Layout", inside).Invoke(menu, null); // it has no window, so nothing is shown
        int w = (int)typeof(BarMenu).GetField("width", inside).GetValue(menu), h = (int)typeof(BarMenu).GetField("height", inside).GetValue(menu);
        using (var picture = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        using (var bytes = new MemoryStream())
        {
            using (var g = Graphics.FromImage(picture)) typeof(BarMenu).GetMethod("Draw", inside).Invoke(menu, new object[] { g });
            if (file != null) picture.Save(file, ImageFormat.Png);
            picture.Save(bytes, ImageFormat.Bmp);
            return bytes.ToArray();
        }
    }

    static void MenuTests(string folder)
    {
        // .NET hands out one and the same format to the whole program, so a change to it changes it for everybody
        var common = StringFormat.GenericTypographic;
        Same(StringAlignment.Near, common.Alignment, "nothing has changed the common format yet");
        var fresh = MenuPicture(null);
        using (var metrics = new Metrics())
        using (var b = new Bitmap(190, 50, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(b)) new Design(g).PillOnBar(metrics.Current, new[] { 0, 1, 2 }, BarRows.Of(45, 1.25f), false, false);
        Same(StringAlignment.Near, StringFormat.GenericTypographic.Alignment, "the pill leaves the common format of .NET alone");
        True(System.Linq.Enumerable.SequenceEqual(fresh, MenuPicture(folder == null ? null : Path.Combine(folder, "pulse-menu.png"))), "the menu looks the same after the pill was drawn");
        try
        {
            common.Alignment = common.LineAlignment = StringAlignment.Center;
            True(System.Linq.Enumerable.SequenceEqual(fresh, MenuPicture(null)), "the menu looks the same when a pill has changed the common format");
        }
        finally { common.Alignment = common.LineAlignment = StringAlignment.Near; }
    }

    static int Main(string[] args)
    {
        MenuTests(args.Length > 0 ? args[0] : null); // first, before anything else is drawn
        BoostTests();
        Cost();
        AnHour();
        OwnMemory();
        AutoTests();
        SettingsTests();
        AppTests();
        CleanTest.Run(True);
        Clicks();
        Unseen();
        RealApps();
        Pictures(args.Length > 0 ? args[0] : null);
        Console.WriteLine(bad == 0 ? "PulsePill: " + done + " checks passed" : "PulsePill: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
