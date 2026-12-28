// Downloads that break off or are not what they should be, and an installation that is cut at every step. A server of the test
// answers on this PC only; no pill is started.   UpdateTest.exe <folder>
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

[assembly: AssemblyVersion("1.6.0.0")] // the hub reads its own version here
static class UpdateTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static string Refused(Action a)
    {
        try { a(); return null; }
        catch (TargetInvocationException e) { if (e.InnerException is HubException) return e.InnerException.Message; throw; }
        catch (HubException e) { return e.Message; }
    }

    static string address;
    static volatile byte[] answer = new byte[0]; // all of it, with its head
    static void Serve()
    {
        var ear = new TcpListener(IPAddress.Loopback, 0);
        ear.Start();
        address = "http://localhost:" + ((IPEndPoint)ear.LocalEndpoint).Port + "/";
        new Thread(delegate()
        {
            while (true)
                try { using (var c = ear.AcceptTcpClient()) { var s = c.GetStream(); s.Read(new byte[4096], 0, 4096); var a = answer; s.Write(a, 0, a.Length); } }
                catch (IOException) { } // the hub hung up
        }) { IsBackground = true }.Start();
    }
    static byte[] Http(string head, byte[] body) { return Encoding.ASCII.GetBytes("HTTP/1.1 " + head + "\r\nConnection: close\r\n\r\n").Concat(body).ToArray(); }
    static byte[] Whole(byte[] body) { return Http("200 OK\r\nContent-Length: " + body.Length, body); }

    static string Info(string version) { return "{\"id\":\"sample\",\"name\":\"Sample\",\"version\":\"" + version + "\",\"exe\":\"Sample.exe\",\"data\":[\"settings.ini\"]}"; }

    static byte[] Package(string version, params string[] more) // names of further files
    {
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var name in new[] { "widget.json", "Sample.exe", "picture.png" }.Concat(more))
                using (var s = zip.CreateEntry(name).Open())
                {
                    var text = Encoding.UTF8.GetBytes(name == "widget.json" ? Info(version) : name + " of " + version);
                    s.Write(text, 0, text.Length);
                }
        return to.ToArray();
    }

    static string Sum(byte[] data) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""); }

    static Hub NewHub(string root)
    {
        Directory.CreateDirectory(root);
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = address + "catalog.json", RunKey = @"Software\PillHubUpdateTest", StartupFolder = Path.Combine(root, "none") };
        Method("ReadWidgets").Invoke(hub, null);
        return hub;
    }
    static MethodInfo Method(string name) { return typeof(Hub).GetMethod(name, All, null, name == "Install" ? new[] { typeof(byte[]), typeof(Offer) } : name == "Fetch" ? new[] { typeof(Offer), typeof(Action<int>) } : name == "Look" ? new[] { typeof(byte[]) } : Type.EmptyTypes, null); }

    // ---- what comes from the internet ----

    static void Downloads(string root)
    {
        var hub = NewHub(root);
        var good = Package("2.0.0");
        var offer = new Offer { Id = "sample", Name = "Sample", Url = address + "sample.pill", Sha256 = Sum(good), Version = new Version(2, 0, 0), Size = good.Length };
        Func<string> fetch = delegate { return Refused(delegate { var got = (byte[])Method("Fetch").Invoke(hub, new object[] { offer, null }); if (!got.SequenceEqual(good)) throw new Exception("not what was sent"); }); };
        answer = Whole(good);
        True(fetch() == null, "a whole download is taken");
        // cut at the start, in the middle and just before the end
        foreach (int length in new[] { 0, 1, good.Length / 2, good.Length - 1 })
        {
            answer = Http("200 OK\r\nContent-Length: " + good.Length, good.Take(length).ToArray());
            string why = fetch();
            True(why != null && why.Contains("again"), "cut after " + length + " of " + good.Length + " bytes it is refused: " + why);
            answer = Http("200 OK", good.Take(length).ToArray()); // a server that does not say how much it is
            why = fetch();
            True(why != null && why.Contains("again"), "also when nobody said how much it should be: " + why);
        }
        answer = Whole(good);
        True(fetch() == null, "and the next try works");
        var changed = (byte[])good.Clone();
        changed[good.Length / 2] ^= 1;
        answer = Whole(changed);
        True((fetch() ?? "").Contains("damaged"), "one bit is different: refused");
        answer = Whole(good.Concat(new byte[1000]).ToArray());
        True((fetch() ?? "").Contains("larger"), "longer than it should be: refused");
        answer = Http("404 Not Found\r\nContent-Length: 0", new byte[0]);
        True(fetch() != null, "not there: refused");
        True(!Directory.Exists(Path.Combine(root, "cache", "new")) && Directory.GetFileSystemEntries(Path.Combine(root, "widgets")).Length == 0, "nothing of all that is left on the disk");

        // the list itself
        Func<string, string, Offer> read = delegate(string url, string sha) { return Offer.Read(Js.Parse("{\"id\":\"sample\",\"version\":\"2.0.0\",\"url\":\"" + url + "\",\"sha256\":\"" + sha + "\"}"), new Uri("https://example.com/list/catalog.json")); };
        string sum = new string('a', 64);
        True(read("sample.pill", sum) != null && read("sample.pill", sum).Url == "https://example.com/list/sample.pill", "an address beside the list is good");
        True(read("http://example.com/sample.pill", sum) == null, "one without encryption is left out");
        True(read("file:///C:/Windows/notepad.exe", sum) == null, "a file of this PC is left out");
        True(read("sample.pill", "") == null && read("sample.pill", "abc") == null, "one without a whole checksum is left out");

        // the package
        var install = Method("Install");
        foreach (var other in new[] { new { Offer = new Offer { Id = "sample", Version = new Version(3, 0, 0) }, What = "another version" }, new { Offer = new Offer { Id = "pulse", Version = new Version(2, 0, 0) }, What = "another pill" } })
            True((Refused(delegate { install.Invoke(hub, new object[] { good, other.Offer }); }) ?? "").Contains("not the pill it should be"), other.What + " than the list says is refused");
        foreach (string name in new[] { "..\\outside.txt", "../outside.txt", "C:\\outside.txt", "/outside.txt", "settings.ini", "SAMPLE.EXE" })
            True(Refused(delegate { Hub.Look(Package("2.0.0", name)); }) != null, "a package with a file \"" + name + "\" is refused");
        True(Directory.GetFileSystemEntries(Path.Combine(root, "widgets")).Length == 0, "and nothing is installed");
        hub.End(false);
    }

    // What is new is said after every update, however it came, until the user has seen it, and then no more.
    static void WhatIsNew(string root)
    {
        Func<string, string[], string[], string> change = (v, fresh, right) => "{\"version\":\"" + v + "\",\"new\":[" + string.Join(",", fresh.Select(s => "\"" + s + "\"")) + "],\"fixed\":[" + string.Join(",", right.Select(s => "\"" + s + "\"")) + "]}";
        string changes = "\"changes\":[" + change("1.1.0", new[] { "A sound" }, new[] { "It stopped" }) + "," + change("2.0.0", new[] { "A clock", "A sound" }, new string[0]) + "," + change("1.0.0", new[] { "First" }, new string[0]) + "," + change("3.0.0", new[] { "Later" }, new string[0]) + "]";
        Action<string, string> put = delegate(string where, string version)
        {
            string folder = Path.Combine(where, "widgets", "sample");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Sample.exe"), "1");
            File.WriteAllText(Path.Combine(folder, "widget.json"), Info(version).TrimEnd().TrimEnd('}') + "," + changes + "}");
        };
        News said = null;
        Func<Action<Hub>, Hub> start = first =>
        {
            said = null;
            var h = NewHub(root);
            if (File.Exists(Path.Combine(root, "hub.json"))) h.Config.Load();
            h.Fresh += delegate(News n) { said = n; };
            if (first != null) first(h);
            typeof(Hub).GetMethod("OnWorker", All).Invoke(h, new object[] { (Action)delegate { typeof(Hub).GetMethod("WhatCame", All).Invoke(h, null); } });
            return h;
        };
        put(root, "1.0.0");
        start(null).End(false);
        True(said == null, "somebody new is not told about news");
        start(null).End(false);
        True(said == null, "and nothing when nothing came");

        put(root, "2.0.0"); // as after the installer, or a copy of the hub before this one
        for (int i = 0; i < 2; i++)
        {
            start(null).End(false);
            True(said != null && said.Installed.Count == 1 && said.Installed[0].Name == "Sample 2.0.0", "a new version is told at every start until it was seen");
            True(said != null && string.Join("|", said.Installed[0].New) == "A clock|A sound" && string.Join("|", said.Installed[0].Fixed) == "It stopped", "with all that came since the one before, each once, and nothing that is still to come");
        }
        var hub = start(null);
        hub.SawNews(); hub.Finish(); hub.End(false);
        start(null).End(false);
        True(said == null, "once seen it is not told again");
        put(root, "1.1.0"); start(null).End(false);
        True(said == null, "nor after an older version was put back");
        put(root, "2.0.0"); start(null).End(false);
        True(said != null && string.Join("|", said.Installed[0].New) == "A clock|A sound" && said.Installed[0].Fixed.Count == 0, "but when it comes again");

        // the hub itself, from a version that did not keep what was seen
        string file = Path.Combine(root, "hub.json"), exe = Path.Combine(root, "PillHub.exe");
        File.WriteAllText(file, "{\"enabled\":[]}");
        File.WriteAllText(Trial.OldOf(exe), "old");
        start(null).End(false);
        True(said != null && said.Installed.Count == 1 && said.Installed[0].Name == "Pill Hub " + Hub.Version, "a new Pill Hub is told");
        File.WriteAllText(file, "{\"enabled\":[]}");
        start(h => h.Faulty = new Version(99, 0, 0)).End(false);
        True(said == null, "but not when the one from before is back");
        File.Delete(Trial.OldOf(exe));

        // what waits says it too
        hub = start(h => h.SawNews());
        typeof(Hub).GetMethod("Take", All).Invoke(hub, new object[] { "{\"widgets\":[" + Entry("sample", "3.0.0", "," + changes) + "]}" });
        var waits = hub.NewsFor(hub.Find("sample"));
        True(waits != null && string.Join("|", waits.New) == "Later" && waits.Fixed.Count == 0, "an update that waits says what it brings, not what is here already");
        hub.End(false);

        // a pill from before 1.7.0 has no list of its own
        File.WriteAllText(Path.Combine(root, "widgets", "sample", "widget.json"), Info("2.0.0"));
        hub = start(null);
        True(hub.ChangesOf(hub.Find("sample")).Count == 0, "without a list there is none");
        typeof(Hub).GetMethod("Take", All).Invoke(hub, new object[] { "{\"widgets\":[" + Entry("sample", "2.0.0", "," + changes) + "]}" });
        True(hub.ChangesOf(hub.Find("sample")).Count == 4 && hub.Updates().Count == 0, "then the one online is taken, and it is no update");
        hub.End(false);

        List<string> one, two;
        var six = Enumerable.Range(1, 6).Select(i => "n" + i).ToList(); var three = new List<string> { "f1", "f2", "f3" };
        True(NewsItem.Some(six, three, 5, out one, out two) == 4 && one.Count == 3 && two.Count == 2, "without room for all there is some of both");
        True(NewsItem.Some(new List<string>(), three, 5, out one, out two) == 0 && two.Count == 3 && NewsItem.Some(six, new List<string>(), 5, out one, out two) == 1 && one.Count == 5, "and no room is wasted");
        True(NewsItem.Some(six, three, int.MaxValue, out one, out two) == 0 && one.Count == 6 && two.Count == 3, "or all of it");

        // the real texts: each version of what is here has them, and they fit on a card
        True(Hub.Changes.Exists(c => c.Version == new Version(1, 6, 0)), "the hub has its own list");
        foreach (var c in Hub.Changes) foreach (var s in c.New.Concat(c.Fixed)) True(s.Length <= 120 && !s.EndsWith("."), "short, without a full stop: " + s);
    }

    // What the page Updates is told on the way: how far it is, that it did not work and why, that it can be tried again, and that it is done.
    static void Told(string root)
    {
        string folder = Path.Combine(root, "widgets", "sample");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "widget.json"), Info("1.0.0"));
        File.WriteAllText(Path.Combine(folder, "Sample.exe"), "1");
        File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
        var hub = NewHub(root);
        var big = Package("2.0.0", Enumerable.Range(0, 1500).Select(i => "part" + i + ".txt").ToArray()); // comes in several pieces
        hub.Offers = new List<Offer> { new Offer { Id = "sample", Name = "Sample", Url = address + "sample.pill", Sha256 = Sum(big), Version = new Version(2, 0, 0), Size = big.Length, Share = 100, Notes = "It is new." } };
        var w = hub.Find("sample");
        var seen = new List<int>(); bool waited = false;
        hub.Changed += delegate { var now = hub.Find("sample"); if (now == null) return; waited |= hub.Waits("sample"); if (now.Busy != null && now.Busy.StartsWith("Updating,") && (seen.Count == 0 || seen[seen.Count - 1] != now.Percent)) seen.Add(now.Percent); };
        Action end = delegate { for (int i = 0; i < 400 && hub.Waits("sample"); i++) Thread.Sleep(20); hub.Finish(); };
        answer = Http("200 OK\r\nContent-Length: " + big.Length, big.Take(big.Length / 2).ToArray());
        hub.Update(w); end();
        True(waited && !hub.Waits("sample"), "it waits until its turn is over");
        True(w.NotUpdated && w.Problem != null && w.Problem.Contains("again") && w.Busy == null && hub.Done.Count == 0, "a download that breaks off is told: " + w.Problem);
        True(File.ReadAllText(Path.Combine(folder, "Sample.exe")) == "1", "and the pill is as it was");
        seen.Clear();
        answer = Whole(big);
        hub.Update(w); end();
        w = hub.Find("sample");
        True(seen.Count > 1 && seen[seen.Count - 1] == 100 && seen.SequenceEqual(seen.OrderBy(p => p)), "it tells how far it is, up to 100: " + string.Join(" ", seen));
        True(!w.NotUpdated && w.Problem == null && w.M.Version == new Version(2, 0, 0) && hub.Updates().Count == 0, "the second try works: " + w.Problem);
        True(hub.Done.Count == 1 && hub.Done[0].Name == "Sample 2.0.0" && hub.Done[0].Notes == "It is new.", "and it is told that it is done");
        True(File.ReadAllText(Path.Combine(folder, "settings.ini")) == "mine", "the settings are as before");
        hub.End(false);
    }

    // ---- cut while the files are exchanged ----

    static readonly string[] Old = { "widget.json", "Sample.exe", "picture.png", "gone.txt" }, New = { "widget.json", "Sample.exe", "picture.png", "added.txt" };

    static void Cuts(string root)
    {
        // The steps of Install, in its order: the undo list, each old file away, each new one in. After each of them the PC goes off.
        int steps = 1 + Old.Length + New.Length;
        for (int cut = 0; cut <= steps; cut++)
        {
            string top = Path.Combine(root, "cut" + cut), folder = Path.Combine(top, "widgets", "sample"), cache = Path.Combine(top, "cache"), kept = Path.Combine(cache, "old"), staged = Path.Combine(cache, "new");
            foreach (var d in new[] { folder, kept, staged }) Directory.CreateDirectory(d);
            foreach (var f in Old) File.WriteAllText(Path.Combine(folder, f), f == "widget.json" ? Info("1.0.0") : "1");
            foreach (var f in New) File.WriteAllText(Path.Combine(staged, f), f == "widget.json" ? Info("2.0.0") : "2");
            File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
            int step = 0;
            if (step++ < cut) File.WriteAllLines(Path.Combine(cache, "undo.txt"), new[] { "sample" }.Concat(Old.Select(f => "-" + f)).Concat(New.Select(f => "+" + f)));
            foreach (var f in Old) if (step++ < cut) File.Move(Path.Combine(folder, f), Path.Combine(kept, f));
            foreach (var f in New) if (step++ < cut) File.Move(Path.Combine(staged, f), Path.Combine(folder, f));

            var hub = NewHub(top); // the next start
            Method("Recover").Invoke(hub, null);
            var w = hub.Find("sample");
            string what = "cut after step " + cut + " of " + steps + ": ";
            True(w != null && w.M.Version == new Version(1, 0, 0), what + "the version from before is there");
            True(Old.Skip(1).All(f => File.Exists(Path.Combine(folder, f)) && File.ReadAllText(Path.Combine(folder, f)) == "1") && !File.Exists(Path.Combine(folder, "added.txt")), what + "with all its files and no other");
            True(File.ReadAllText(Path.Combine(folder, "settings.ini")) == "mine", what + "and the settings of the user");
            True(!File.Exists(Path.Combine(cache, "undo.txt")), what + "nothing is left to take back");
            hub.End(false);
        }
    }

    // ---- who is offered what ----

    static string Entry(string id, string version, string more) { return "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"" + version + "\",\"url\":\"a.pill\",\"sha256\":\"" + new string('a', 64) + "\"" + more + "}"; }

    static void Channels(string root)
    {
        string folder = Path.Combine(root, "widgets", "sample");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "widget.json"), Info("1.0.0"));
        File.WriteAllText(Path.Combine(folder, "Sample.exe"), "1");
        var hub = NewHub(root);
        Action<string, string> take = delegate(string all, string next) { typeof(Hub).GetMethod("Take", All).Invoke(hub, new object[] { "{" + all + (next == null ? "" : ",\"next\":{" + next + "}") + "}" }); };
        Func<string> offered = delegate { var o = hub.UpdateFor(hub.Find("sample")); return (o == null ? "none" : o.Version.ToString()) + "/" + (hub.HubUpdate == null ? "none" : hub.HubUpdate.Version.ToString()) + "/" + string.Join(",", hub.NewPills().Select(n => n.Id + n.Version)); };
        string all1 = "\"widgets\":[" + Entry("sample", "2.0.0", "") + "," + Entry("other", "1.0.0", "") + "],\"hub\":" + Entry("hub", "90.0.0", "");
        Func<string, string> next1 = delegate(string more) { return "\"widgets\":[" + Entry("sample", "3.0.0", more) + "," + Entry("other", "2.0.0", more) + "," + Entry("early", "0.1.0", more) + "],\"hub\":" + Entry("hub", "91.0.0", more); };

        const string Stable = "2.0.0/90.0.0/other1.0.0", Newer = "3.0.0/91.0.0/other2.0.0,early0.1.0";
        take(all1, null);
        True(offered() == Stable, "what is for all: " + offered());
        take(all1, next1(",\"preview\":true"));
        True(offered() == Stable, "a preview is not offered to who did not ask for previews: " + offered());
        hub.Config.Previews = true;
        True(offered() == Newer, "and it is to who did: " + offered());
        hub.Config.Previews = false;
        True(offered() == Stable, "back to stable at once: " + offered());
        File.WriteAllText(Path.Combine(folder, "widget.json"), Info("3.0.0")); // the preview had been installed
        Method("ReadWidgets").Invoke(hub, null);
        True(offered().StartsWith("none/"), "who had a preview keeps it and is not taken back to an older version: " + offered());
        take(all1.Replace("2.0.0", "3.1.0"), null);
        True(offered().StartsWith("3.1.0/"), "until a newer one is for all: " + offered());
        File.WriteAllText(Path.Combine(folder, "widget.json"), Info("1.0.0"));
        Method("ReadWidgets").Invoke(hub, null);

        take(all1, next1(",\"share\":0"));
        True(offered() == Stable, "to 0 of 100: " + offered());
        take(all1, next1(",\"share\":100"));
        True(offered() == Newer, "to 100 of 100: " + offered());
        take(all1, next1(",\"share\":100,\"paused\":true"));
        True(offered() == Stable, "paused: nobody: " + offered());
        hub.Config.Previews = true;
        take(all1, next1(",\"preview\":true,\"paused\":true"));
        True(offered() == Stable, "a paused preview: nobody: " + offered());
        hub.Config.Previews = false;

        // the choice and the side stay
        hub.Config.Previews = true;
        hub.Config.Save();
        var again = new Config(Path.Combine(root, "hub.json"));
        again.Load();
        True(again.Previews && again.Installation == hub.Config.Installation && again.Installation.Length == 32, "both are kept in hub.json");
        True(new Config(Path.Combine(root, "x.json")).Installation != hub.Config.Installation, "each installation has its own number");

        // 10,000 installations, always the same ones, so that the result is too
        foreach (int share in new[] { 10, 50, 100 })
            foreach (var o in new[] { new Offer { Id = "hub", Version = new Version(91, 0, 0) }, new Offer { Id = "sample", Version = new Version(3, 0, 0) } })
            {
                int got = Enumerable.Range(0, 10000).Count(n => Hub.SideOf("installation" + n, o) < share);
                True(Math.Abs(got - share * 100) <= (share == 100 ? 0 : 150), share + " of 100: " + got + " of 10,000 (" + o.Id + ")");
                Console.WriteLine("  " + share + " of 100: " + got + " of 10,000 installations are offered " + o.Id + " " + o.Version);
            }
        var first = new Offer { Id = "hub", Version = new Version(91, 0, 0) }; var second = new Offer { Id = "hub", Version = new Version(92, 0, 0) };
        True(Enumerable.Range(0, 1000).All(n => Hub.SideOf("i" + n, first) == Hub.SideOf("i" + n, first)), "the same side each time");
        int both = Enumerable.Range(0, 10000).Count(n => Hub.SideOf("i" + n, first) < 10 && Hub.SideOf("i" + n, second) < 10);
        True(both > 50 && both < 160, "the next version begins with others: " + both + " of 10,000 are in both tenths");
        hub.End(false);
    }

    // ---- a new version of the hub that does not run ----

    // Two files stand for the two programs, and "started" for Windows. No program is started or renamed.
    static void FaultyHub(string root)
    {
        string exe = Path.Combine(root, "PillHub.exe");
        Directory.CreateDirectory(root);
        Log.File = Path.Combine(root, "log.txt");
        var bad1 = new Version(2, 0, 0);
        string started = null;
        Action<string, string> start = delegate(string program, string told) { started = File.ReadAllText(program) + "|" + told; };
        Action fresh = delegate { foreach (var f in Directory.GetFiles(root, "PillHub*")) File.Delete(f); File.WriteAllText(exe, "new"); File.WriteAllText(Trial.OldOf(exe), "old"); started = null; };
        var told1 = new[] { "--root", "C:\\a folder\\", "--background", "--after", "12" };

        fresh();
        for (int n = 1; n <= Trial.Most; n++)
        {
            var t = new Trial(exe, bad1, start);
            True(t.Enter(told1), "start " + n + " of a new version goes on");
            started = null;
            t.Crashed();
            True(started != null && started.StartsWith("new|--root \"C:\\a folder\\\\\" --background --after ") && !started.Contains("--after 12"), "after its crash it is started again as it was: " + started);
        }
        started = null;
        var last = new Trial(exe, bad1, start);
        True(!last.Enter(told1) && File.ReadAllText(exe) == "old" && !File.Exists(Trial.OldOf(exe)), "after three crashes the version from before is in its place");
        True(started != null && started.StartsWith("old|") && started.Contains("--background --taken-back --faulty 2.0.0 --after "), "and is started: " + started);
        True(File.ReadAllText(Log.File).Contains("\tupdate\t"), "the log says it");
        True(new Trial(exe, new Version(1, 0, 0), start).Enter(told1) && !File.Exists(Trial.CountOf(exe)), "the version from before is not on trial");

        // the version from before knows which one was faulty
        var hub = NewHub(root);
        hub.Faulty = bad1;
        typeof(Hub).GetMethod("CleanUp", All).Invoke(hub, null);
        True(!File.Exists(Trial.BadOf(exe)), "the faulty program is deleted");
        True(new[] { "2.0.0" }.All(v => (bool)typeof(Hub).GetMethod("HasFailed", All).Invoke(hub, new object[] { "hub", new Version(v) })), "and it is remembered");
        hub.Config.Failed = "hub90.0.0";
        typeof(Hub).GetMethod("Take", All).Invoke(hub, new object[] { "{\"widgets\":[],\"hub\":" + Entry("hub", "90.0.0", "") + "}" });
        True(hub.HubUpdate == null, "a faulty version is not offered again");
        typeof(Hub).GetMethod("Take", All).Invoke(hub, new object[] { "{\"widgets\":[],\"hub\":" + Entry("hub", "90.0.1", "") + "}" });
        True(hub.HubUpdate != null, "the one after it is");
        hub.End(false);
        Log.File = Path.Combine(root, "log.txt");

        // starts that are not crashes
        fresh();
        for (int n = 0; n < 10; n++)
        {
            var t = new Trial(exe, bad1, start);
            True(t.Enter(told1), "a version that ends when it is asked to goes on");
            var second = new Trial(exe, bad1, start);
            second.Enter(told1);
            second.NotCounted();
            t.Fine();
        }
        var good = new Trial(exe, bad1, start);
        good.Enter(told1);
        good.Passed();
        True(!File.Exists(Trial.OldOf(exe)) && !File.Exists(Trial.CountOf(exe)) && File.ReadAllText(exe) == "new" && started == null, "after two minutes it is the version that counts");
        good.Crashed();
        True(started == null, "a crash long after that starts nothing");

        // ended from outside at each start (no time to do anything), and a new version in between
        fresh();
        for (int n = 1; n <= Trial.Most; n++) True(new Trial(exe, bad1, start).Enter(told1), "ended by force, start " + n);
        True(new Trial(exe, new Version(2, 0, 1), start).Enter(told1), "another version starts to count from the beginning");
        fresh();
        for (int n = 1; n <= Trial.Most; n++) new Trial(exe, bad1, start).Enter(told1);
        using (new FileStream(Trial.OldOf(exe), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = new Trial(exe, bad1, start);
            started = null;
            True(held.Enter(told1) && File.ReadAllText(exe) == "new", "when the one from before is in use, the new one tries once more");
            held.Crashed();
            True(started == null, "but does not go round in circles");
        }
        True(!new Trial(exe, bad1, start).Enter(told1) && File.ReadAllText(exe) == "old", "and the next start brings the one from before back");
    }

    // looking for updates by itself, and switched off. The first look comes 8 seconds after the start.
    static void ByItself(string root)
    {
        answer = Whole(Encoding.UTF8.GetBytes("{\"widgets\":[]}"));
        var hubs = new[] { true, false }.Select(on =>
        {
            var hub = NewHub(Path.Combine(root, "looks" + on));
            hub.Config.Looks = on;
            hub.Config.Save();
            var kept = new Config(Path.Combine(hub.Root, "hub.json"));
            kept.Load();
            True(kept.Looks == on, "the switch is kept: " + on);
            hub.Begin();
            return hub;
        }).ToArray();
        Thread.Sleep(11000);
        True(hubs[0].Checked != DateTime.MinValue && hubs[0].CheckProblem == null, "it looks by itself after the start: " + hubs[0].CheckProblem);
        True(hubs[1].Checked == DateTime.MinValue && !hubs[1].Checking, "switched off, it does not");
        hubs[1].CheckNow();
        hubs[1].Finish();
        True(hubs[1].Checked != DateTime.MinValue, "\"Check now\" still does");
        foreach (var hub in hubs) hub.End(false);
    }

    static int Main(string[] a)
    {
        string root = Path.Combine(a[0], "update-test");
        Serve();
        Downloads(Path.Combine(root, "downloads"));
        WhatIsNew(Path.Combine(root, "news"));
        Told(Path.Combine(root, "told"));
        Cuts(root);
        ByItself(root);
        Channels(Path.Combine(root, "channels"));
        FaultyHub(Path.Combine(root, "faulty"));
        Console.WriteLine("Updates: " + (bad == 0 ? done + " checks passed" : bad + " FAILED of " + done));
        return bad == 0 ? 0 : 1;
    }
}
