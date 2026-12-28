// Tests of the hub without its window: a pretend pill, a pretend update page on this PC, folders and a registry key of their own.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

static class Tests
{
    static string work, bin, site;
    static int failed, passed;
    static HttpListener server;
    static string Catalog = "";
    static string TestKey, Exe, Address; // each group of tests has its own, so that they can run side by side

    static void Is(bool ok, string what)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
    }

    static bool Soon(Func<bool> what, int ms)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Thread.Sleep(50)) if (what()) return true;
        return what();
    }

    static string Throws(Action a) { try { a(); return null; } catch (HubException e) { return e.Message; } }

    const string Info = @"{""id"":""fake"",""name"":""Fake"",""version"":""VER"",""exe"":""EXE"",""quitArgs"":""--quit"",""data"":[""history.csv"",""settings.ini"",""notes.txt""],""files"":[FILES],""settings"":[{""key"":""size"",""label"":""Size"",""type"":""choice"",""default"":""1"",""options"":[""1"",""2""]}]PARTS}";

    static byte[] Package(string version, string build, params string[] extra) { return PackageOf(version, build, "", extra); }

    static byte[] PackageOf(string version, string build, string parts, params string[] extra)
    {
        string files = "\"widget.json\",\"" + Exe + "\"";
        foreach (var e in extra) files += ",\"" + e.Replace("\\", "\\\\") + "\"";
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
        {
            Put(zip, "widget.json", Encoding.UTF8.GetBytes(Info.Replace("VER", version).Replace("EXE", Exe).Replace("FILES", files).Replace("PARTS", parts)));
            Put(zip, Exe, File.ReadAllBytes(Path.Combine(bin, build)));
            foreach (var e in extra) Put(zip, e, Encoding.UTF8.GetBytes("from " + version));
        }
        return to.ToArray();
    }

    static void Put(ZipArchive zip, string name, byte[] data) { using (var s = zip.CreateEntry(name).Open()) s.Write(data, 0, data.Length); }

    static string Offer(string id, string version, byte[] package, string sha)
    {
        string file = id + "-" + version + ".pill";
        File.WriteAllBytes(Path.Combine(site, file), package);
        if (sha == null) using (var s = SHA256.Create()) sha = BitConverter.ToString(s.ComputeHash(package)).Replace("-", "").ToLowerInvariant();
        return "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"" + version + "\",\"url\":\"" + file + "\",\"sha256\":\"" + sha + "\"}";
    }

    static void Publish(params string[] offers) { Catalog = "{\"widgets\":[" + string.Join(",", offers) + "]}"; }

    static Hub NewHub(string name)
    {
        string root = Path.Combine(work, name);
        Directory.CreateDirectory(root);
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = Address + "catalog.json", RunKey = TestKey, StartupFolder = Path.Combine(work, "startup") };
        hub.Begin();
        hub.Finish();
        return hub;
    }

    static Widget Install(Hub hub, byte[] package)
    {
        string file = Path.Combine(work, "in.pill");
        File.WriteAllBytes(file, package);
        Widget got = null;
        string why = null;
        hub.AddFile(file, delegate(string w) { why = w; }, delegate(Widget w) { got = w; });
        hub.Finish();
        if (why != null) throw new HubException(why);
        return got;
    }

    static string Notes(Widget w)
    {
        string f = Path.Combine(w.Folder, "notes.txt");
        if (!File.Exists(f)) return "";
        using (var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return r.ReadToEnd(); // the pill may be writing
    }

    static void Serve()
    {
        server = new HttpListener();
        server.Prefixes.Add(Address);
        server.Start();
        new Thread(delegate()
        {
            while (true)
            {
                HttpListenerContext c;
                try { c = server.GetContext(); } catch (Exception) { return; }
                string name = Path.GetFileName(c.Request.Url.LocalPath), file = Path.Combine(site, name);
                byte[] data = name == "catalog.json" ? Encoding.UTF8.GetBytes(Catalog) : File.Exists(file) ? File.ReadAllBytes(file) : null;
                if (data == null) c.Response.StatusCode = 404;
                else c.Response.OutputStream.Write(data, 0, data.Length);
                c.Response.Close();
            }
        }) { IsBackground = true }.Start();
    }

    static int Main(string[] args)
    {
        string group = args[3];
        bin = args[0];
        work = Path.Combine(args[1], group);
        site = Path.Combine(work, "site");
        TestKey = @"Software\PillHubTest" + group;
        Exe = "Fake" + group + ".exe";
        Directory.CreateDirectory(site);
        Directory.CreateDirectory(Path.Combine(work, "startup"));
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        for (int port = 8941; server == null; port++)
        {
            Address = "http://localhost:" + port + "/";
            try { Serve(); }
            catch (HttpListenerException) { server = null; if (port > 8980) throw; }
        }
        Console.WriteLine(group);
        try
        {
            switch (group)
            {
                case "Files": Descriptions(); RealPills(args[2]); SettingsFiles(); break;
                case "Switching": Switching(); break;
                case "Updates": Updates(); break;
                case "Faults": Faults(); break;
                case "Parts": Parts(); break;
                case "Moving": MovingIn(); break;
                case "Hub": HubItself(); break;
                case "Internet": BadConnections(); break;
                case "Undo": TakingBack(); break;
                case "Damage": DamagedFiles(); OddEntries(); break;
                default: throw new ArgumentException("There is no group " + group);
            }
        }
        catch (Exception e) { failed++; Console.WriteLine(e); }
        finally
        {
            foreach (var p in Os.Running(Path.GetFileNameWithoutExtension(Exe))) if (p.Value.StartsWith(work, StringComparison.OrdinalIgnoreCase)) using (var w = Os.Watched.Open(p.Key)) if (w != null) w.Kill();
            Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
            server.Close();
        }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Descriptions()
    {
        string good = Info.Replace("VER", "1.2").Replace("EXE", "Fake.exe").Replace("FILES", "").Replace("PARTS", "");
        Is(Manifest.Parse(good).Version == new Version(1, 2, 0), "a version without a third number");
        Is(Throws(delegate { Manifest.Parse(good.Replace("\"id\":\"fake\"", "\"id\":\"../x\"")); }) != null, "an id cannot name another folder");
        Is(Throws(delegate { Manifest.Parse(good.Replace("Fake.exe", "..\\\\Fake.exe")); }) != null, "the program has to be inside the folder");
        Is(Throws(delegate { Manifest.Parse(good.Replace("\"type\":\"choice\"", "\"type\":\"choice\",\"file\":\"C:/x.ini\"")); }) != null, "settings cannot point just anywhere");
        Is(Throws(delegate { Manifest.Parse(good.Replace("\"type\":\"choice\"", "\"type\":\"choice\",\"file\":\"%APPDATA%/../x.ini\"")); }) != null, "nor out of the application data");
        foreach (var bad in new[] { "[1", "", "{\"id\":\"\\uZZ12\"}", "{\"id\":1e99999}", "{\"id\":--1}", "{\"id\":{\"id\":{\"id\":" }) Is(Throws(delegate { Manifest.Parse(bad); }) != null, "damaged JSON is refused in words: " + bad);
        foreach (var bad in new[] { "../a", "a/../b", "\\a", "C:a", "a//b", "" }) Is(!Manifest.IsInside(bad), "unsafe name \"" + bad + "\"");
        Is(Manifest.IsInside("a/b.txt"), "a safe name");
    }

    static void RealPills(string widgets)
    {
        foreach (var folder in Directory.GetDirectories(widgets))
        {
            var m = Manifest.Read(folder);
            bool all = File.Exists(Path.Combine(folder, m.Exe));
            foreach (var f in m.Files) all &= File.Exists(Path.Combine(folder, f));
            foreach (var p in m.Parts) all &= p.Preview == null || m.Files.Contains(p.Preview);
            Is(all && m.Files.Contains("widget.json") && m.Files.Contains(m.Exe), m.Name + ": every file it names is there");
            foreach (var s in m.Settings)
                if (s.Options.Count > 0 && !s.Options.Exists(delegate(Option o) { return o.Value == s.Default; })) Is(false, m.Name + ": the default of " + s.Label + " is one of its choices");
        }
    }

    static void SettingsFiles()
    {
        string folder = Path.Combine(work, "settings");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "a.ini");
        File.WriteAllText(file, "; size=9 is a remark\r\nSize = 1\r\nother=x=y\r\nMethod=Egypt\r\n");
        var s = new Setting { Key = "size", File = "a.ini", Style = "ini", Default = "5", Kind = "choice" };
        Is(SettingsFile.Read(folder, s) == "1", "reads a value, whatever the capitals");
        s.Clears.Add("method");
        SettingsFile.Write(folder, s, "2\nevil=1");
        string now = File.ReadAllText(file);
        Is(now.Contains("; size=9") && now.Contains("other=x=y") && SettingsFile.Read(folder, s) == "2 evil=1", "writes one line and leaves the rest");
        Is(!now.Contains("Method"), "forgets what depends on it");
        var colour = new Setting { Key = "colour", File = "a.ini", Style = "ini", Default = "", Kind = "color" };
        SettingsFile.Write(folder, colour, "255");
        SettingsFile.Write(folder, colour, "");
        Is(!File.ReadAllText(file).Contains("colour"), "an automatic colour has no line");
        var whole = new Setting { File = "limit.txt", Style = "text", Default = "0" };
        Is(SettingsFile.Read(folder, whole) == "0", "a missing file means the usual value");
        SettingsFile.Write(folder, whole, "250");
        Is(File.ReadAllText(Path.Combine(folder, "limit.txt")).Trim() == "250", "a file that is one value");
    }

    static void Switching()
    {
        var hub = NewHub("switching");
        var w = Install(hub, Package("1.0.0", "v1.exe"));
        Is(w != null && hub.IsOn(w, w.M.Parts[0]) && w.Running, "a pill that is added starts right away");
        hub.Switch(w, w.M.Parts[0], false); hub.Finish();
        Is(!hub.IsOn(w, w.M.Parts[0]) && !w.Running, "switched off, it closes");
        hub.Switch(w, w.M.Parts[0], true); hub.Finish();
        Is(w.Running && Soon(delegate { return Notes(w).Contains("started 1 hub=1"); }, 5000), "switched on, it runs and knows about the hub");
        hub.Apply(w, new Dictionary<Setting, string> { { w.M.Settings[0], "2" } }); hub.Finish();
        Is(w.Running && File.ReadAllText(Path.Combine(w.Folder, "settings.ini")).Contains("size=2"), "a setting is saved and the pill runs again");
        Is(Notes(w).Contains("closed"), "it was closed politely");

        hub.End(false);
        Is(Os.Find(w.Exe) != 0, "the pill stays when the hub makes way for a fresh copy");
        hub = NewHub("switching");
        w = hub.Find("fake");
        Is(w.Running, "which finds it again");
        int id = Os.Find(w.Exe);
        hub.Switch(w, w.M.Parts[0], false); hub.Finish();
        Is(!w.Running && Os.Find(w.Exe) == 0, "switched off, it is gone");
        hub.Switch(w, w.M.Parts[0], true); hub.Finish();
        Soon(delegate { return Os.Find(w.Exe) != 0; }, 3000);
        Thread.Sleep(500);
        File.WriteAllText(Path.Combine(w.Folder, "leave"), "");
        Is(Soon(delegate { return !hub.IsOn(w, w.M.Parts[0]); }, 15000), "closed from its own menu, its switch goes off");
        File.WriteAllText(Path.Combine(w.Folder, "history.csv"), "mine");
        hub.Remove(w); hub.Finish();
        Is(hub.Find("fake") == null && !File.Exists(w.Exe) && File.Exists(Path.Combine(w.Folder, "history.csv")), "removed, its history stays");
        w = Install(hub, Package("1.0.0", "v1.exe"));
        Is(w != null && File.ReadAllText(Path.Combine(w.Folder, "history.csv")) == "mine", "and is there again after adding it");
        hub.End(true);
    }

    static void Updates()
    {
        var hub = NewHub("updates");
        var w = Install(hub, Package("1.0.0", "v1.exe", "old.txt", "both.txt"));
        hub.Switch(w, w.M.Parts[0], true); hub.Finish();
        Soon(delegate { return Notes(w).Contains("started 1"); }, 5000);
        File.WriteAllText(Path.Combine(w.Folder, "history.csv"), "mine");
        string notice = null;
        hub.Notice += delegate(string a, string b) { notice = b; };

        Publish(Offer("fake", "1.0.0", Package("1.0.0", "v1.exe"), null));
        hub.CheckNow(); hub.Finish();
        Is(hub.CheckProblem == null && hub.Updates().Count == 0, "the same version is no update");

        var two = Package("1.1.0", "v2.exe", "both.txt", "new\\deep.txt");
        Publish(Offer("fake", "1.1.0", two, new string('0', 64)));
        hub.CheckNow(); hub.Update(w); hub.Finish();
        Is(w.Problem != null && w.M.Version.Minor == 0 && w.Running, "a damaged download changes nothing: " + w.Problem);

        Publish(Offer("fake", "1.1.0", two, null), Offer("other", "1.0.0", Package("1.0.0", "v1.exe"), null));
        hub.CheckNow(); hub.Finish();
        Is(hub.Updates().Count == 1 && hub.NewPills().Count == 1, "an update and a new pill are found");
        hub.UpdateAll(); hub.Finish();
        w = hub.Find("fake");
        Is(w.M.Version == new Version(1, 1, 0) && w.Running && Soon(delegate { return Notes(w).Contains("started 2"); }, 5000), "the new version runs");
        Is(File.ReadAllText(Path.Combine(w.Folder, "history.csv")) == "mine", "the user's history is untouched");
        Is(!File.Exists(Path.Combine(w.Folder, "old.txt")) && File.ReadAllText(Path.Combine(w.Folder, "both.txt")) == "from 1.1.0" && File.Exists(Path.Combine(w.Folder, "new", "deep.txt")), "old files are gone, new ones are there");
        string why = null;
        hub.Add(hub.NewPills()[0], delegate(string s) { why = s; }); hub.Finish();
        Is(why != null && hub.Find("other") == null, "a package that is another pill than promised is refused");

        Publish(Offer("fake", "2.0.0", Package("2.0.0", "broken.exe", "both.txt"), null));
        hub.CheckNow(); hub.Update(w); hub.Finish();
        w = hub.Find("fake");
        Is(w.M.Version == new Version(1, 1, 0) && w.Running && w.Problem != null, "a new version that does not run is taken back: " + w.Problem);
        Is(File.ReadAllText(Path.Combine(w.Folder, "both.txt")) == "from 1.1.0" && File.Exists(Path.Combine(w.Folder, "new", "deep.txt")), "with all its files");

        string unsafeName = Throws(delegate { Install(hub, Package("3.0.0", "v2.exe", "..\\..\\evil.txt")); });
        Is(unsafeName != null && !File.Exists(Path.Combine(work, "updates", "evil.txt")), "a package cannot write outside its folder");
        Is(Throws(delegate { Install(hub, Package("3.0.0", "v2.exe", "history.csv")); }) != null, "nor over the user's history");
        Is(Throws(delegate { Install(hub, Encoding.ASCII.GetBytes("nonsense")); }) != null, "a file that is no package");

        hub.Config.AutoUpdate = true;
        Publish(Offer("fake", "1.2.0", Package("1.2.0", "v1.exe"), null));
        hub.CheckNow(); hub.Finish();
        Is(hub.Find("fake").M.Version == new Version(1, 2, 0), "updates install by themselves when the user wants that");
        Is(notice == "Fake.", "and say so: " + notice);
        var broken = Offer("fake", "2.1.0", Package("2.1.0", "broken.exe"), null);
        Publish(broken);
        hub.CheckNow(); hub.Finish();
        bool back = hub.Find("fake").M.Version == new Version(1, 2, 0) && hub.Find("fake").Running;
        notice = null;
        int starts = Notes(hub.Find("fake")).Split(new[] { "started" }, StringSplitOptions.None).Length;
        hub.CheckNow(); hub.Finish();
        Is(back && notice == null && Notes(hub.Find("fake")).Split(new[] { "started" }, StringSplitOptions.None).Length == starts, "one that does not run here is not tried again by itself");
        Publish(Offer("fake", "2.2.0", Package("2.1.9", "v2.exe"), null));
        hub.CheckNow(); hub.Finish();
        Is(hub.Find("fake").M.Version == new Version(1, 2, 0), "nor is a package of another version than promised put in");
        Catalog = "<html>";
        hub.CheckNow(); hub.Finish();
        Is(hub.CheckProblem != null && hub.Find("fake").Running, "a damaged catalog does no harm");
        hub.End(true);
        Is(Os.Find(Path.Combine(work, "updates", "widgets", "fake", Exe)) == 0, "quitting the hub closes its pills");
    }

    static void Faults()
    {
        var hub = NewHub("faults");
        var w = Install(hub, Package("1.0.0", "v1.exe"));
        File.WriteAllText(Path.Combine(w.Folder, "crash"), "");
        hub.Switch(w, w.M.Parts[0], true);
        Is(Soon(delegate { return w.Problem != null; }, 20000), "a pill that keeps crashing is left alone: " + w.Problem);
        int tries = Notes(w).Split(new[] { "crashed" }, StringSplitOptions.None).Length - 1;
        Is(tries == 4, "after " + tries + " tries");
        File.Delete(Path.Combine(w.Folder, "crash"));
        hub.Restart(w); hub.Finish();
        Is(w.Running && w.Problem == null, "the user can start it again");
        hub.Switch(w, w.M.Parts[0], false); hub.Finish();
        File.Delete(w.Exe);
        hub.Switch(w, w.M.Parts[0], true); hub.Finish();
        Is(w.Problem != null && w.Problem.Contains("antivirus"), "a missing program is explained");
        hub.End(true);
    }

    static void Parts()
    {
        var hub = NewHub("parts");
        var w = Install(hub, PackageOf("1.0.0", "v1.exe", @",""pills"":[{""id"":""a"",""name"":""A"",""hiddenBy"":""no-a.txt""},{""id"":""b"",""name"":""B"",""hiddenBy"":""no-b.txt""}]"));
        Part a = w.M.Parts[0], b = w.M.Parts[1];
        Is(hub.IsOn(w, b) && hub.IsOn(w, a), "an added program shows all its pills");
        hub.Switch(w, b, false); hub.Switch(w, a, false); hub.Finish();
        hub.Switch(w, b, true); hub.Finish();
        Is(hub.IsOn(w, b) && !hub.IsOn(w, a) && w.Running, "only the one that was switched on");
        hub.Switch(w, a, true); hub.Finish();
        Is(hub.IsOn(w, b) && hub.IsOn(w, a), "then both");
        hub.Switch(w, b, false); hub.Finish();
        Is(!hub.IsOn(w, b) && hub.IsOn(w, a) && w.Running, "the other one stays");
        hub.Switch(w, a, false); hub.Finish();
        Is(!hub.IsOn(w, a) && !w.Running, "without any the program ends");
        hub.End(true);
    }

    static void MovingIn()
    {
        string old = Path.Combine(work, "elsewhere");
        Directory.CreateDirectory(old);
        string exe = Path.Combine(old, Exe);
        File.Copy(Path.Combine(bin, "v1.exe"), exe, true);
        File.WriteAllText(Path.Combine(old, "history.csv"), "years of it");
        using (var key = Registry.CurrentUser.CreateSubKey(TestKey)) { key.SetValue("Fake", "\"" + exe + "\" --background"); key.SetValue("Someone else", "\"C:\\Other\\Other.exe\""); }
        Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + Path.Combine(work, "startup", Exe + ".lnk") + "');$s.TargetPath='" + exe + "';$s.Save()\"") { UseShellExecute = false }).WaitForExit();
        using (Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })) { }
        Soon(delegate { return Os.Find(exe) != 0; }, 3000);

        var hub = NewHub("moving");
        var w = Install(hub, Package("1.0.0", "v1.exe"));
        Is(w.Standalone != null, "the other copy is noticed");
        hub.Switch(w, w.M.Parts[0], true); hub.Finish();
        Is(!w.Running && Os.Find(exe) != 0, "and not disturbed without being asked");
        hub.BringIn(w); hub.Finish();
        Is(w.Running && Os.Find(exe) == 0 && w.Problem == null, "moved in: the old one is closed, the new one runs");
        Is(File.ReadAllText(Path.Combine(w.Folder, "history.csv")) == "years of it" && File.Exists(Path.Combine(old, "history.csv")), "the history came along, the old folder is as it was");
        Is(File.ReadAllText(Path.Combine(old, "notes.txt")).Contains("closed"), "it was closed politely");
        using (var key = Registry.CurrentUser.OpenSubKey(TestKey)) Is(key.GetValue("Fake") == null && key.GetValue("Someone else") != null, "it no longer starts with Windows, others still do");
        Is(!File.Exists(Path.Combine(work, "startup", Exe + ".lnk")) && File.Exists(Path.Combine(work, "moving", "moved", Exe + ".lnk")), "its startup shortcut is put aside");
        hub.End(true);
    }

    // a server that answers as the test wants; gives back its address
    static string Raw(Action<Stream> answer)
    {
        var ear = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        ear.Start();
        new Thread(delegate()
        {
            while (true)
            {
                var c = ear.AcceptTcpClient();
                new Thread(delegate()
                {
                    try { using (c) { var s = c.GetStream(); s.Read(new byte[4096], 0, 4096); answer(s); } }
                    catch (IOException) { } // the hub hung up
                }) { IsBackground = true }.Start();
            }
        }) { IsBackground = true }.Start();
        return "http://localhost:" + ((IPEndPoint)ear.LocalEndpoint).Port + "/catalog.json";
    }

    static void Send(Stream s, string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); }

    static void BadConnections()
    {
        var hub = NewHub("internet");
        var w = Install(hub, Package("1.0.0", "v1.exe"));
        string silent = Raw(delegate(Stream s) { Thread.Sleep(60000); });
        string slow = Raw(delegate(Stream s) { Send(s, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\n"); while (true) { s.WriteByte(32); Thread.Sleep(500); } });
        foreach (var address in new[] { silent, slow })
        {
            string what = address == silent ? "a server that never answers" : "one that is very slow";
            hub.CatalogUrl = address;
            hub.CheckNow();
            Is(Soon(delegate { return hub.Checking; }, 3000), what);
            Thread.Sleep(300);
            bool on = hub.IsOn(w, w.M.Parts[0]);
            var t = Stopwatch.StartNew();
            hub.Switch(w, w.M.Parts[0], !on);
            Is(Soon(delegate { return w.Running == !on && hub.IsOn(w, w.M.Parts[0]) == !on; }, 5000), "keeps no switch waiting: " + t.ElapsedMilliseconds + " ms");
            t.Restart();
            hub.End(true);
            Is(t.ElapsedMilliseconds < 3000, "nor the end of the hub: " + t.ElapsedMilliseconds + " ms");
            hub = NewHub("internet");
            w = hub.Find("fake");
        }
        foreach (var answer in new[] { "HTTP/1.1 200 OK\r\nContent-Length: 5000\r\n\r\n{\"widgets\":[", "HTTP/1.1 500 No\r\nContent-Length: 0\r\n\r\n", "HTTP/1.1 302 Found\r\nLocation: http://localhost:1/x\r\nContent-Length: 0\r\n\r\n", "nonsense\r\n\r\n", "" })
        {
            string say = answer;
            hub.CatalogUrl = Raw(delegate(Stream s) { Send(s, say); });
            hub.CheckNow(); hub.Finish();
            Is(hub.CheckProblem != null && Soon(delegate { return !hub.Checking; }, 5000), "a broken answer is explained: " + hub.CheckProblem);
        }
        hub.End(true);
    }

    static void TakingBack()
    {
        var hub = NewHub("undo");
        var w = Install(hub, Package("1.0.0", "v1.exe", "both.txt", "zlast.txt"));
        string both = Path.Combine(w.Folder, "both.txt"), undo = Path.Combine(work, "undo", "cache", "undo.txt");
        // like a virus scanner that looks at the new file while the hub wants to take it away again
        new Thread(delegate()
        {
            while (true)
            {
                try { if (File.Exists(both) && File.ReadAllText(both) == "from 2.0.0") { using (new FileStream(both, FileMode.Open, FileAccess.Read, FileShare.Read)) Thread.Sleep(7000); return; } }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(5);
            }
        }) { IsBackground = true }.Start();
        string why = Throws(delegate { Install(hub, Package("2.0.0", "broken.exe", "both.txt", "zlast.txt")); });
        Is(why != null && File.Exists(undo), "an update that cannot be taken back at once is remembered: " + why);
        Is(Soon(delegate { w = hub.Find("fake"); return w != null && w.Running && !File.Exists(undo); }, 15000), "and taken back as soon as the file is free");
        Is(w != null && w.M.Version == new Version(1, 0, 0) && File.ReadAllText(both) == "from 1.0.0" && File.ReadAllText(Path.Combine(w.Folder, "zlast.txt")) == "from 1.0.0", "with all its files");
        hub.End(true);

        // the state on the disk when the power goes in the middle of an update
        string old = Path.Combine(work, "undo", "cache", "old");
        Directory.CreateDirectory(old);
        File.Move(w.Exe, Path.Combine(old, Exe));
        File.Move(both, Path.Combine(old, "both.txt"));
        File.WriteAllText(both, "from 2.0.0");
        File.WriteAllText(Path.Combine(w.Folder, "new.txt"), "from 2.0.0");
        File.WriteAllLines(undo, new[] { "fake", "-" + Exe, "-both.txt", "-zlast.txt", "+both.txt", "+new.txt", "+" + Exe });
        hub = NewHub("undo");
        w = hub.Find("fake");
        Is(w != null && w.Running && File.ReadAllText(both) == "from 1.0.0" && File.Exists(Path.Combine(w.Folder, "zlast.txt")) && !File.Exists(Path.Combine(w.Folder, "new.txt")) && !File.Exists(undo),
            "after a power cut in the middle of an update, the version from before is there and runs");
        hub.End(true);
    }

    static void DamagedFiles()
    {
        foreach (var bad in new[] { "", "\0\0\0\0\0\0\0\0", "{\"enabled\":[\"fa", "[1,2]", "null", new string('[', 5000) })
        {
            string file = Path.Combine(work, "c" + (uint)bad.GetHashCode() + ".json");
            var c = new Config(file);
            c.Turn("fake", true); c.Turn("other", true);
            File.WriteAllText(file, bad);
            c = new Config(file);
            c.Load();
            Is(c.IsOn("fake") && File.ReadAllText(file).Contains("fake"), "a damaged hub.json is mended from the one before: " + bad.Substring(0, Math.Min(bad.Length, 12)).Replace("\0", "\\0"));
        }
        string held = Path.Combine(work, "held.json");
        new Config(held).Turn("fake", true);
        string was = File.ReadAllText(held);
        var kept = new Config(held);
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) kept.Load();
        Is(File.ReadAllText(held) == was, "one that another program holds does not end the hub, and stays as it is");
        kept.Load();
        Is(kept.IsOn("fake"), "and counts again later");

        var good = Package("1.0.0", "v1.exe", "both.txt");
        var r = new Random(1);
        string odd = null;
        for (int i = 0; i < 400; i++)
        {
            var bad = (byte[])good.Clone();
            for (int n = r.Next(1, 6); n > 0; n--) bad[r.Next(bad.Length)] = (byte)r.Next(256);
            if (r.Next(4) == 0) Array.Resize(ref bad, r.Next(bad.Length));
            try { Hub.Look(bad); }
            catch (HubException) { }
            catch (Exception e) { odd = e.GetType().Name; }
        }
        Is(odd == null, "400 damaged packages are refused in words, or read " + odd);
        Is(new Hub("Q:\\", "Q:\\PillHub.exe").Root == "Q:\\", "the top of a drive is a folder too");
    }

    // what other programs have written under "Start with Windows" must not keep a pill from starting
    static void OddEntries()
    {
        var hub = NewHub("odd");
        Install(hub, Package("1.0.0", "v1.exe"));
        hub.End(true);
        foreach (var bad in new[] { "   ", "\"", "\"\"", "C:\\a:b\\" + Exe, "\"C:\\x|y\\" + Exe + "\"", new string('a', 5000) + "\\" + Exe, Exe })
        {
            using (var k = Registry.CurrentUser.CreateSubKey(TestKey)) k.SetValue("Someone", bad);
            hub = NewHub("odd");
            Is(hub.Find("fake").Running, "starts beside the entry " + bad.Substring(0, Math.Min(bad.Length, 25)));
            hub.End(true);
        }
    }

    static void HubItself()
    {
        var hub = NewHub("hub");
        Is(!hub.StartsWithWindows, "does not start with Windows by itself");
        hub.StartsWithWindows = true;
        Is(hub.StartsWithWindows, "does when asked");
        hub.StartsWithWindows = false;
        Is(!hub.StartsWithWindows, "and stops again");
        File.WriteAllText(hub.Exe, "old");
        var fresh = File.ReadAllBytes(Path.Combine(bin, "hub9.exe"));
        string offer = Offer("hub", "9.0.0", fresh, null);
        Catalog = "{\"hub\":" + offer + ",\"widgets\":[]}";
        bool replaced = false;
        hub.Replaced += delegate { replaced = true; };
        hub.CheckNow(); hub.UpdateHub(); hub.Finish();
        Is(replaced && new FileInfo(hub.Exe).Length == fresh.Length, "updates its own program " + hub.HubProblem);
        Is(!Hub.IsSafe(new Uri("http://example.com/x")) && Hub.IsSafe(new Uri("https://example.com/x")), "downloads only over an encrypted connection");
        hub.End(true);
    }
}
