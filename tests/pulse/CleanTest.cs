// Deep cleanup, tried in a folder of its own that looks like the AppData of somebody. Nothing outside that folder is cleaned:
// the real folders are never given to it for that. Built together with Tests.cs.
//   With the environment variable PILL_TIME it also makes several thousand files like those of caches there, and says how long cleaning them took.
//   With the environment variable PILL_SCAN it also looks through the real folders, which changes nothing, and says how long it took.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

static class CleanTest
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool CreateDirectory(string path, IntPtr security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string path, uint access, int share, IntPtr security, int creation, int flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetFileAttributes(string path);

    static Action<bool, string> True;
    static string root;

    static string Make(string relative, int size = 1000, double daysAgo = 0)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, new byte[size]);
        if (daysAgo > 0) Age(path, daysAgo);
        return path;
    }
    static void Age(string path, double days)
    {
        var then = DateTime.UtcNow.AddDays(-days);
        if (Directory.Exists(path)) { Directory.SetCreationTimeUtc(path, then); Directory.SetLastWriteTimeUtc(path, then); }
        else { File.SetCreationTimeUtc(path, then); File.SetLastWriteTimeUtc(path, then); }
    }
    static bool Is(string relative) { return File.Exists(Path.Combine(root, relative)) || Directory.Exists(Path.Combine(root, relative)); }

    static Cleanup Fresh()
    {
        return new Cleanup(new CleanPlaces { Local = root + @"\Local", Roaming = root + @"\Roaming", Low = root + @"\LocalLow", Temp = root + @"\Local\Temp", Bin = false, Guards = new List<string> { "Bitwall" } });
    }

    public static void Run(Action<bool, string> check)
    {
        True = check;
        Rules();
        root = Path.Combine(Path.GetTempPath(), "PillClean-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        try { Folders(); }
        finally { Directory.Delete(root, true); }
        Directory.CreateDirectory(root);
        try { ByItself(); }
        finally { Directory.Delete(root, true); }
        Threads();
        if (Environment.GetEnvironmentVariable("PILL_TIME") != null) for (int i = 0; i < 2; i++) Timed();
        if (Environment.GetEnvironmentVariable("PILL_SCAN") != null) RealScan();
    }

    static void Rules()
    {
        Func<string, bool> none = n => false, chromium = n => n == "Cache_Data", old = n => n == "index" || n == "data_0";
        True(CleanRules.IsCache(@"discord\Code Cache", "Code Cache", none), "a cache by its name");
        True(!CleanRules.IsCache(@"Notes\Cache", "Cache", none), "a folder that is only called Cache is not taken");
        True(CleanRules.IsCache(@"Notes\Cache", "Cache", chromium) && CleanRules.IsCache(@"Notes\Cache", "Cache", old), "one that looks inside like Chromium's is");
        True(!CleanRules.IsCache(@"Notes\CacheStorage", "CacheStorage", chromium), "what sites keep for offline use is not taken");
        True(CleanRules.IsCache(@"pip\cache", "cache", none) && !CleanRules.IsCache(@"Other\pip\cache", "cache", none), "copies of downloads only in their own place");
        True(CleanRules.IsCache(@"Packages\A_b\AC\INetCache", "INetCache", none) && !CleanRules.IsCache(@"Other\INetCache", "INetCache", none), "the web cache of Store apps");
        True(CleanRules.Skips(@"Google\Chrome\User Data\Default\IndexedDB", "IndexedDB") && CleanRules.Skips("Programs", "Programs") && !CleanRules.Skips(@"X\Programs", "Programs"), "places that are not looked into");
        True(CleanRules.App(@"Google\Chrome\User Data\Default\Cache") == @"Google\Chrome" && CleanRules.App(@"discord\Cache") == "discord", "whose it is");
        True(CleanRules.Title(@"Google\Chrome") == "Chrome" && CleanRules.Title("discord") == "Discord" && CleanRules.Title(@"Packages\5319275A.WhatsAppDesktop_cv1g1gvanyjgm") == "WhatsApp" && CleanRules.Title("ai.opencode.desktop") == "Opencode" && CleanRules.Title("Telegram Desktop") == "Telegram" && CleanRules.Title("npm-cache") == "Npm", "what it is called");
        var guards = new List<string> { "Guard", "AV" };
        True(CleanRules.IsGuard("com.guard.app", guards) && !CleanRules.IsGuard("travel", guards), "nothing of the antivirus is touched");
        True(CleanRules.Deepest(@"Packages\x") > CleanRules.Deepest(@"discord\x"), "below a maker it looks deeper");
        var names = new List<string> { "A", "B", "C", "D" };
        True(CleanRules.Names(names, 2) == "A, B and 2 more" && CleanRules.Names(names.GetRange(0, 2), 2) == "A and B" && CleanRules.Names(names.GetRange(0, 1), 2) == "A" && CleanRules.Names(new List<string>(), 2) == "", "a list of names");
        True(CleanRules.Size(0) == "0 MB" && CleanRules.Size(5000) == "under 1 MB" && CleanRules.Size(5L << 20) == "5 MB" && CleanRules.Size(3L << 30) == "3.0 GB", "a size in words");
    }

    // the cleaning that runs by itself: only Temp, only once enough of it can go, and only when it is due
    static void ByItself()
    {
        Make(@"Local\Temp\old.bin", 2 << 20, 3); Make(@"Local\Temp\gone\one.bin", 1 << 20, 3); Age(root + @"\Local\Temp\gone", 3);
        Make(@"Local\Temp\new.bin", 5 << 20);
        Make(@"Local\Temp\Bitwall\update.bin", 4 << 20, 3); Age(root + @"\Local\Temp\Bitwall", 3);
        Make(@"Local\Temp\bitwall-setup.log", 100, 3);
        string open = Make(@"Local\Temp\open.bin", 6 << 20, 3);
        Make(@"Local\npm-cache\_cacache\content\x", 1000, 3); Make(@"Local\notes.txt", 100, 30);

        using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string before = Everything();
            var c = Fresh();
            True(!c.CleanTemp(3L << 20 | 1) && c.Stage == Cleanup.Nothing && Everything() == before, "less than the number stays");
            True(c.Of(Cleanup.Temporary) == 3 << 20, "what is new, in use or of the antivirus does not count: " + c.Of(Cleanup.Temporary));
            True(c.CleanTemp(3L << 20) && c.Stage == Cleanup.Done && c.Freed == 3 << 20 && c.Left == 0, "once that much is there it goes: " + c.Freed);
        }
        True(!Is(@"Local\Temp\old.bin") && !Is(@"Local\Temp\gone"), "the old files are gone");
        foreach (string s in new[] { @"Local\Temp\new.bin", @"Local\Temp\open.bin", @"Local\Temp\Bitwall\update.bin", @"Local\Temp\bitwall-setup.log", @"Local\npm-cache\_cacache\content\x", @"Local\notes.txt" })
            True(Is(s), "stays: " + s);

        // when it runs: two minutes after the start, ten seconds after a change, then once an hour; never while off
        int runs = 0;
        var clock = new TempClean(delegate { Interlocked.Increment(ref runs); return Fresh(); });
        Action<double> at = delegate(double now) { clock.Tick(now, false); while (clock.Busy) Thread.Sleep(5); };
        clock.Set(0, 0);
        for (double t = 0; t < 8000; t += 500) at(t);
        True(runs == 0, "off, it never looks");
        clock = new TempClean(delegate { Interlocked.Increment(ref runs); return Fresh(); });
        clock.Set(500, 1000);
        at(1000); at(1119);
        True(runs == 0, "not in the first two minutes");
        at(1120);
        True(runs == 1, "then it looks");
        at(2000); at(4719);
        True(runs == 1, "not again within an hour");
        at(4720);
        True(runs == 2, "an hour later again: " + runs);
        clock.Set(600, 5000);
        at(5009);
        True(runs == 2, "a new number is not taken at once");
        at(5010);
        True(runs == 3, "but after ten seconds");
        clock.Set(600, 5020);
        at(5031);
        True(runs == 3, "the same number again changes nothing");
        clock.Tick(8610, true);
        True(runs == 3, "it waits while the panel cleans");
        at(8669);
        True(runs == 3, "for a minute");
        at(8670);
        True(runs == 4, "and then looks");
        clock.Set(0, 9000);
        at(20000);
        True(runs == 4 && clock.Limit == 0, "turned off again");
    }

    static void Folders()
    {
        // an app like many: its caches go, everything else stays
        Make(@"Roaming\talk\Cache\Cache_Data\index"); Make(@"Roaming\talk\Cache\Cache_Data\data_0"); Make(@"Roaming\talk\Cache\Cache_Data\f_000001", 2 << 20);
        Make(@"Roaming\talk\Code Cache\js\deep\er\a_0"); Make(@"Roaming\talk\GPUCache\data_1");
        string[] stay = { @"Roaming\talk\Cookies", @"Roaming\talk\Local Storage\leveldb\1.log", @"Roaming\talk\Service Worker\CacheStorage\x\index", @"Roaming\talk\IndexedDB\Cache\index", @"Roaming\talk\settings.json", @"Local\notes\Cache\my note.txt",
            @"Local\Google\Chrome\User Data\Default\History", @"Local\Google\Chrome\User Data\Default\Login Data", @"Local\Programs\tool\GPUCache\data_0", @"Local\Packages\Maker.Shot_x\TempState\picture.png", @"Local\Microsoft\Windows\Explorer\other.db", @"Roaming\Microsoft\Windows\Start Menu\GPUCache\a", @"Roaming\com.bitwall.app\GPUCache\data_0" };
        foreach (string s in stay) Make(s);
        Make(@"Local\Google\Chrome\User Data\Default\Cache\Cache_Data\data_0", 3 << 20); Make(@"Local\Google\Chrome\User Data\Default\Cache\Cache_Data\index");
        Make(@"Local\Packages\Maker.Mail_x\AC\INetCache\one\two.png", 1000);
        // one that is open now, and one that is opened after the look
        string held = Make(@"Roaming\busy\GPUCache\data_0"); Make(@"Roaming\busy\Code Cache\js\b_0", 2 << 20);
        string later = Make(@"Roaming\later\GPUCache\data_0", 1500);
        // a browser that says so only by its lock
        string locked = Make(@"Local\Vivaldi\User Data\lockfile"); Make(@"Local\Vivaldi\User Data\Default\Code Cache\js\c_0", 4 << 20);
        string fox = Make(@"Roaming\Mozilla\Firefox\Profiles\p.default\parent.lock"); Make(@"Local\Mozilla\Firefox\Profiles\p.default\cache2\entries\AA", 1 << 20);
        // Windows
        Make(@"Local\D3DSCache\a\b.val"); string shader = Make(@"Local\D3DSCache\a\c.val"); Make(@"Local\Microsoft\Windows\Explorer\thumbcache_96.db"); Make(@"LocalLow\Intel\ShaderCache\1");
        // Temp
        Make("Local\\Temp\\old [1] \u00e9.tmp", 100, 3); Make(@"Local\Temp\new.tmp", 100);
        Make(@"Local\Temp\gone\a\b.txt", 100, 3); Make(@"Local\Temp\gone\c.txt", 100, 3); Age(root + @"\Local\Temp\gone\a", 3); Age(root + @"\Local\Temp\gone", 3);
        Make(@"Local\Temp\mixed\old.txt", 100, 3); Make(@"Local\Temp\mixed\new.txt", 100); Age(root + @"\Local\Temp\mixed", 3);
        string inUse = Make(@"Local\Temp\used\part.dll", 100, 3); Make(@"Local\Temp\used\other.txt", 100, 3); Age(root + @"\Local\Temp\used", 3);
        // one that Windows does not let go
        string only = Make(@"Roaming\talk\GPUCache\readonly", 700); File.SetAttributes(only, FileAttributes.ReadOnly);
        // a path longer than 260 letters
        string far = root + @"\Roaming\talk\Code Cache";
        for (int i = 0; i < 6; i++) { far += "\\" + new string((char)('a' + i), 60); CreateDirectory(@"\\?\" + far, IntPtr.Zero); }
        far = @"\\?\" + far + @"\file";
        CloseHandle(CreateFile(far, 0x40000000, 0, IntPtr.Zero, 1, 0, IntPtr.Zero));
        True(GetFileAttributes(far) != -1, "the long path was made");
        // a folder that is really somewhere else: quick.ps1 makes it
        string link = Environment.GetEnvironmentVariable("PILL_LINK");
        bool linked = link != null && Directory.Exists(link);
        if (linked) Directory.Move(link, root + @"\Roaming\talk\GPUCache\elsewhere");
        else Console.WriteLine("      not tried: a link to another folder");

        var c = Fresh();
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (new FileStream(fox, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (new FileStream(inUse, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(shader, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string before = Everything();
            c.LookNow();
            True(before == Everything(), "looking changes nothing");
            True(c.Stage == Cleanup.Found, "it has looked");
            True(c.Of(Cleanup.Apps) == (2 << 20) + 2 * 1000 + 1000 + 1000 + 700 + 1000 + 1500, "size of the app caches: " + c.Of(Cleanup.Apps));
            True(c.Of(Cleanup.Browsers) == (3 << 20) + 1000, "size of the browser caches: " + c.Of(Cleanup.Browsers));
            True(c.Of(Cleanup.Windows) == 3000, "size of the caches of Windows: " + c.Of(Cleanup.Windows));
            True(c.Of(Cleanup.Temporary) == 300, "size of the temporary files: " + c.Of(Cleanup.Temporary));
            True(c.Of(Cleanup.Bin) == 0 && !c.Picked(Cleanup.Bin), "the Recycle Bin is not chosen by itself");
            True(string.Join(",", c.OpenNames.ToArray()) == "Vivaldi,Busy,Firefox", "the apps that are open: " + string.Join(",", c.OpenNames.ToArray()));
            True(string.Join(",", c.Names[0].ToArray()) == "Talk" && string.Join(",", c.Names[1].ToArray()) == "Chrome", "names of the others");

            True(!c.Ready, "in the first moment it cannot be started, for whoever wanted to press Stop");
            c.Clean();
            True(c.Stage == Cleanup.Found, "and it does not start");
            c.Pick(Cleanup.Browsers);
            True(c.Chosen == c.All - c.Of(Cleanup.Browsers), "what is not ticked does not count");
            using (new FileStream(later, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) c.CleanNow();
            True(c.Stage == Cleanup.Done, "it has cleaned");
            True(Is(@"Local\Google\Chrome\User Data\Default\Cache\Cache_Data\data_0"), "what was not ticked stays");
            True(c.Freed == (2 << 20) + 2 * 1000 + 1000 + 1000 + 1000 + 3000 + 300, "the size of what is gone: " + c.Freed);
            True(c.Left == 2, "files that stayed: " + c.Left); // the read-only one, and the one of Windows that is in use
        }
        True(!Is(@"Roaming\talk\Cache\Cache_Data") && Is(@"Roaming\talk\Cache") && !Is(@"Roaming\talk\Code Cache\js"), "the caches are empty, their folders stay");
        True(GetFileAttributes(far) == -1, "also a file with a very long path");
        foreach (string s in stay) True(Is(s), "stays: " + s);
        True(Is(@"Roaming\busy\GPUCache\data_0") && Is(@"Roaming\busy\Code Cache\js\b_0") && Is(@"Roaming\later\GPUCache\data_0") && Is(@"Local\Vivaldi\User Data\Default\Code Cache\js\c_0") && Is(@"Local\Mozilla\Firefox\Profiles\p.default\cache2\entries\AA"), "an open app keeps all its caches");
        True(!Is(@"Local\Temp\gone") && Is(@"Local\Temp\new.tmp") && Is(@"Local\Temp\mixed\old.txt") && Is(@"Local\Temp\used\other.txt"), "in Temp a folder goes as a whole or not at all");
        True(Directory.GetFiles(root + @"\Local\Temp", "old*").Length == 0, "a name with brackets and accents");
        if (linked)
        {
            True(File.Exists(root + @"\Roaming\talk\GPUCache\elsewhere\keep.txt"), "a link to another folder is not followed");
            Directory.Delete(root + @"\Roaming\talk\GPUCache\elsewhere"); // the link only
        }
        File.SetAttributes(only, FileAttributes.Normal);

        // by itself, as in the panel, and stopped
        c.Forget();
        c.Look();
        Wait(c);
        True(c.Stage == Cleanup.Found, "on its own thread");
        Thread.Sleep(1100);
        True(c.Ready == c.Chosen > 0, "a moment later it can");
        c.Look(); c.Stop();
        Wait(c);
        True(c.Stage == Cleanup.Nothing || c.Stage == Cleanup.Found, "it can be stopped");
        var guard = typeof(Cleanup).GetMethod("Mine", BindingFlags.Instance | BindingFlags.NonPublic);
        True(!(bool)guard.Invoke(c, new object[] { root + @"\Documents\x" }) && !(bool)guard.Invoke(c, new object[] { root + @"\Localized\x" }) && (bool)guard.Invoke(c, new object[] { root + @"\Local\x" }), "nothing outside those folders is ever deleted");
    }

    // several threads delete: they stop together, and what is not theirs to clean stays and ends it, without ending the pill
    static void Threads()
    {
        const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
        root = Path.Combine(Path.GetTempPath(), "PillClean-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            for (int i = 0; i < 1200; i++) Make(@"Local\npm-cache\_cacache\" + i % 40 + "\\" + i % 3 + "\\" + i, 10);
            var c = Fresh();
            c.LookNow();
            True(c.Of(Cleanup.Apps) == 12000, "many small files: " + c.Of(Cleanup.Apps));
            typeof(Cleanup).GetProperty("Finished").SetValue(c, DateTime.UtcNow.AddMinutes(-1), null);
            c.Clean();
            while (c.Working && c.Freed == 0) Thread.Sleep(0);
            c.Stop();
            Wait(c);
            int rest = Directory.GetFiles(root + @"\Local\npm-cache", "*", SearchOption.AllDirectories).Length;
            True(c.Stage == Cleanup.Done && c.Freed == (1200 - rest) * 10, "stopped half way, it says what is gone: " + c.Freed + " with " + rest + " files left");
            typeof(Cleanup).GetField("stop", inside).SetValue(c, false); // what a new start does
            c.LookNow();
            c.CleanNow();
            True(c.Left == 0 && c.Freed == rest * 10 && Directory.GetFileSystemEntries(root + @"\Local\npm-cache\_cacache").Length == 0, "the rest goes the next time, with its folders");

            // a fault of ours, on purpose: a folder that is not one of those
            for (int i = 0; i < 100; i++) Make(@"Documents\" + i + ".txt", 10);
            var parts = (System.Collections.IList)typeof(Cleanup).GetField("parts", inside).GetValue(c);
            var type = typeof(Cleanup).GetNestedType("Part", BindingFlags.NonPublic);
            object part = Activator.CreateInstance(type, true);
            type.GetField("Folder").SetValue(part, root + @"\Documents");
            parts.Add(part);
            bool refused = false;
            try { c.CleanNow(); }
            catch (InvalidOperationException) { refused = true; }
            True(refused && Directory.GetFiles(root + @"\Documents").Length == 100, "a folder that is not to be cleaned loses nothing, and it is said");
        }
        finally { Directory.Delete(root, true); }
    }

    static void Wait(Cleanup c) { for (int i = 0; i < 2000 && c.Working; i++) Thread.Sleep(5); }

    static string Everything()
    {
        var all = new List<string>();
        foreach (string f in Directory.GetFileSystemEntries(root + @"\Local", "*", SearchOption.AllDirectories)) all.Add(f + File.GetLastWriteTimeUtc(f).Ticks);
        return string.Join("|", all.ToArray());
    }

    // two kinds of caches: many files in one folder, like those of browsers, and few in each of many folders, like that of npm
    static void Timed()
    {
        root = Path.Combine(Path.GetTempPath(), "PillClean-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            int files = 0;
            Make(@"Roaming\talk\Cache\Cache_Data\index"); files++;
            for (int i = 0; i < 3000; i++, files++) File.WriteAllBytes(root + @"\Roaming\talk\Cache\Cache_Data\f_" + i.ToString("x6"), new byte[4000 + i % 7 * 3000]);
            for (int i = 0; i < 1500; i++, files++) Make(@"Local\npm-cache\_cacache\content\" + (i % 50).ToString("x2") + "\\" + i.ToString("x4") + "\\file", 3000);
            var c = Fresh();
            c.LookNow();
            Thread.Sleep(1100);
            var me = Process.GetCurrentProcess();
            double before = me.TotalProcessorTime.TotalSeconds;
            var t = Stopwatch.StartNew();
            c.Clean();
            while (c.Working) Thread.Sleep(2);
            double took = t.Elapsed.TotalSeconds;
            me.Refresh();
            Console.WriteLine("clean: " + files + " files in " + took.ToString("0.00") + " s, processor " + (me.TotalProcessorTime.TotalSeconds - before).ToString("0.00") + " s, " + (files / took).ToString("0") + " files a second, left " + c.Left);
            True(c.Left == 0 && Directory.GetFileSystemEntries(root + @"\Roaming\talk\Cache").Length == 0 && Directory.GetFileSystemEntries(root + @"\Local\npm-cache\_cacache").Length == 0, "nothing is left of them");
        }
        finally { Directory.Delete(root, true); }
    }

    static void RealScan()
    {
        var c = new Cleanup(CleanPlaces.OfUser());
        var t = Stopwatch.StartNew();
        c.Look();
        while (c.Working) Thread.Sleep(50);
        Console.WriteLine("scan: " + t.Elapsed.TotalSeconds.ToString("0.0") + " s, processor " + Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds.ToString("0.0") + " s, stage " + c.Stage);
        for (int i = 0; i < Cleanup.Kinds; i++) Console.WriteLine("scan: kind " + i + " " + CleanRules.Size(c.Of(i)));
        Console.WriteLine("scan: apps " + string.Join(", ", c.Names[0].ToArray()) + " | browsers " + string.Join(", ", c.Names[1].ToArray()));
        Console.WriteLine("scan: open " + CleanRules.Size(c.OpenSize) + " " + string.Join(", ", c.OpenNames.ToArray()));
    }

    // for the pictures: a state that nobody has to wait for
    public static Cleanup At(int stage, long[] mb, string[] apps, string[] browsers, string[] open, long openMb, long freedMb, int left)
    {
        var c = new Cleanup(new CleanPlaces());
        const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(Cleanup).GetField("stage", inside).SetValue(c, stage);
        var sizes = (long[])typeof(Cleanup).GetField("sizes", inside).GetValue(c);
        for (int i = 0; i < mb.Length; i++) sizes[i] = mb[i] << 20;
        typeof(Cleanup).GetField("freed", inside).SetValue(c, freedMb << 20);
        typeof(Cleanup).GetField("openSize", inside).SetValue(c, openMb << 20);
        typeof(Cleanup).GetField("left", inside).SetValue(c, left);
        typeof(Cleanup).GetProperty("BinCount").SetValue(c, mb[4] > 0 ? 342L : 0L, null);
        c.Names[0].AddRange(apps); c.Names[1].AddRange(browsers); c.OpenNames.AddRange(open);
        return c;
    }
}
