// How settings are written, and how a pill hears of them. Nothing is started: this test itself plays the pill.
//   SettingsTest.exe <folder with "widgets">
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Text;
using System.Threading;

static class SettingsTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int bad, done;
    static void True(bool ok, string what) { done++; if (ok) return; bad++; Console.WriteLine("FAIL  " + what); }

    static void Alone(string file)
    {
        var there = Directory.GetFiles(Path.GetDirectoryName(file), Path.GetFileName(file) + "*");
        True(there.Length == 1, "nothing is left lying about: " + there.Length + " files, " + Path.GetFileName(there[there.Length - 1]));
    }

    static void Writing(string folder)
    {
        string file = Path.Combine(folder, "a.ini");
        SafeFile.Write(file, new[] { "a=1", "b=\u0645" });
        True(File.ReadAllText(file) == "a=1\r\nb=\u0645\r\n" && File.ReadAllBytes(file)[0] == 'a', "written as text without a mark at the start");

        // Somebody reads all the time while it is written: it is always whole, the old one or the new one.
        bool stop = false;
        int looks = 0, broken = 0;
        var reader = new Thread(delegate()
        {
            while (!Volatile.Read(ref stop))
            {
                string text;
                try { using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(s, Encoding.UTF8)) text = r.ReadToEnd(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                looks++;
                var lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length != 1 && lines.Length != 201 && lines.Length != 3 || lines.Length == 201 && lines[0] != lines[199]) broken++;
            }
        });
        reader.Start();
        for (int i = 0; i < 150; i++)
        {
            var lines = new string[200];
            for (int j = 0; j < lines.Length; j++) lines[j] = "value=" + i;
            SafeFile.Write(file, lines);
        }
        Volatile.Write(ref stop, true);
        reader.Join();
        True(looks > 20 && broken == 0, "never seen half written: " + broken + " of " + looks + " looks");
        True(File.ReadAllLines(file)[199] == "value=149", "the last one counts");

        // it cannot be written: the old one stays, and the caller hears of it
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            bool said = false;
            try { SafeFile.Write(file, new[] { "lost" }); }
            catch (IOException) { said = true; }
            True(said, "a file that is in use is reported");
        }
        True(File.ReadAllLines(file).Length == 200, "and it stays as it was");
        Alone(file);
    }

    // While a file is swapped, whoever wrote it still holds it for a moment, to rename it. A read in that moment has to
    // get what the file says: the default would be a wrong value on the page.
    static void Changing(string folder)
    {
        string file = Path.Combine(folder, "c.ini");
        File.WriteAllText(file, "outline=10\r\n");
        var setting = new Setting { File = "c.ini", Key = "outline", Default = "0" };
        using (new FileStream(file, FileMode.Open, FileSystemRights.ReadData | FileSystemRights.Delete, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None))
            True(SettingsFile.Read(folder, setting) == "10", "a file that is just changing places is read");
    }

    // The hub writes, the pill writes and the pill reads, all on the same file at the same moment.
    static void Together(string folder)
    {
        string file = Path.Combine(folder, "b.ini");
        SafeFile.Write(file, Full("start"));
        string trouble = null;
        int broken = 0, looks = 0, left = 2;
        ThreadStart hub = delegate
        {
            try { for (int i = 0; i < 100; i++) SettingsFile.Replace(file, Full("hub" + i)); }
            catch (Exception e) { trouble = "the hub: " + e.Message; }
            Interlocked.Decrement(ref left);
        };
        ThreadStart pill = delegate
        {
            try { for (int i = 0; i < 100; i++) SafeFile.Write(file, Full("pill" + i)); }
            catch (Exception e) { trouble = "the pill: " + e.Message; }
            Interlocked.Decrement(ref left);
        };
        ThreadStart reader = delegate
        {
            while (Volatile.Read(ref left) > 0)
            {
                string[] lines;
                try { lines = File.ReadAllLines(file); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                looks++;
                if (lines.Length != 200 || lines[0] != lines[199]) broken++;
                Thread.Sleep(1); // a pill reads now and then, not without a pause
            }
        };
        var all = new[] { new Thread(hub), new Thread(pill), new Thread(reader) };
        foreach (var t in all) t.Start();
        foreach (var t in all) t.Join();
        True(trouble == null, "hub and pill save at the same moment: " + trouble);
        True(looks > 5 && broken == 0, "and the file is always whole: " + broken + " of " + looks + " looks");
        Alone(file);
    }

    static string[] Full(string what)
    {
        var lines = new string[200];
        for (int i = 0; i < lines.Length; i++) lines[i] = "value=" + what;
        return lines;
    }

    static void Hearing(string root)
    {
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe")) { CatalogUrl = "http://localhost:1/none", RunKey = @"Software\PillHubSettingsTest", StartupFolder = Path.Combine(root, "none") };
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        var w = hub.Find("pulse");
        typeof(Widget).GetField("Proc", All).SetValue(w, Os.Watched.Open(Process.GetCurrentProcess().Id));
        var listens = typeof(Hub).GetMethod("Listens", All);
        True(!(bool)listens.Invoke(hub, new object[] { w }), "a pill that does not listen is known as such, and is started again as before");

        string name = (string)typeof(Hub).GetMethod("QuitName", All).Invoke(hub, new object[] { w });
        Environment.SetEnvironmentVariable("PILLHUB_QUIT", name);
        string file = Path.Combine(w.Folder, "settings.ini"), heard = null;
        int times = 0;
        var said = new AutoResetEvent(false);
        HubLink.Listen(delegate { heard = File.ReadAllText(file); times++; said.Set(); });
        True((bool)listens.Invoke(hub, new object[] { w }), "one that listens is found");

        var every = w.M.Settings.Find(delegate(Setting s) { return s.Key == "seconds"; });
        var watch = Stopwatch.StartNew();
        hub.Apply(w, new Dictionary<Setting, string> { { every, "5" } });
        True(said.WaitOne(3000) && heard.Contains("seconds=5"), "it hears of a change, and the new value is there already");
        Console.WriteLine("      a changed setting is with the pill after " + watch.ElapsedMilliseconds + " ms");
        hub.Apply(w, new Dictionary<Setting, string> { { every, "1" } });
        True(said.WaitOne(3000) && heard.Contains("seconds=1") && !heard.Contains("seconds=5"), "and of the next one");
        True(times == 2 && w.Running && w.Problem == null, "it was never closed for that");
        typeof(Widget).GetField("Proc", All).SetValue(w, null); // the test is not ended with the hub
        hub.End(false);
    }

    static void Appearance(string root, string template)
    {
        var hub = new Hub(root, Path.Combine(root, "PillHub.exe"));
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(hub, null);
        var pills = hub.Looks();
        True(pills.Count == 4 && !pills.Exists(p => p.Id == "interlude"), "the four taskbar pills have Appearance");
        var sample = Manifest.Parse(File.ReadAllText(template).Replace("__ID__", "sample"));
        foreach (var p in pills)
        {
            string fields = "";
            foreach (var s in p.Program.M.Settings)
            {
                if (s.Group != "Appearance" || s.Part != null && s.Part != p.Part.Id) continue;
                fields += s.Key + "/";
                var model = sample.Settings.Find(t => t.Group == "Appearance" && t.Key == s.Key);
                True(model != null && model.Label == s.Label && model.Default == s.Default && s.Kind == model.Kind &&
                    string.Join("|", s.Options.ConvertAll(o => o.Value + "=" + o.Label)) == string.Join("|", model.Options.ConvertAll(o => o.Value + "=" + o.Label)), "same choices and defaults for " + p.Id + " " + s.Key);
            }
            True(fields == "back/contrast/outline/size/letters/colour/", "same order on " + p.Id);
            True(SettingsFile.Read(p.Program.Folder, p.Fields["back"]) == "clear", "old file starts clear on " + p.Id);
        }
        string trouble = null;
        var mover = new Thread(delegate()
        {
            try
            {
                for (int i = 0; i < 30; i++)
                    foreach (var p in pills)
                        SafeFile.WritePosition(SettingsFile.PathOf(p.Program.Folder,p.Fields["size"]),
                            new List<string> { "locked=1", "taskbar=" + i, "size=0", "back=clear" }, true);
            }
            catch (Exception e) { trouble = e.Message; }
        });
        mover.Start();
        foreach (var w in hub.Widgets)
        {
            var batch = new Dictionary<Setting,string>();
            foreach (var p in pills.FindAll(q => q.Program == w))
            {
                batch[p.Fields["back"]] = "dark";
                batch[p.Fields["contrast"]] = "15";
                batch[p.Fields["outline"]] = "30";
                batch[p.Fields["size"]] = "3";
                batch[p.Fields["letters"]] = "2";
                batch[p.Fields["colour"]] = "15329771";
            }
            if (batch.Count > 0) hub.Apply(w, batch);
        }
        hub.Finish();
        mover.Join();
        True(trouble == null, "position and look can be saved at once " + trouble);
        foreach (var p in pills)
        {
            string path = SettingsFile.PathOf(p.Program.Folder,p.Fields["size"]);
            var content = File.ReadAllText(path);
            True(content.Contains("taskbar=29") && content.Contains("contrast=15") && content.Contains("outline=30") && content.Contains("back=dark") && content.Contains("size=3") && content.Contains("letters=2") && content.Contains("colour=15329771"), "both saves survive on " + p.Id);
            Alone(path);
        }
        hub.Config.Look = new[] { "netspeed/speed", "netspeed/prayer", "pulse", "removed" };
        hub.Config.Save();
        hub.End(false);
        var again = new Hub(root, Path.Combine(root, "PillHub.exe"));
        typeof(Hub).GetMethod("ReadWidgets", All).Invoke(again, null);
        True(string.Join(",",again.Config.Look) == "netspeed/speed,netspeed/prayer,pulse", "the list survives a restart and drops missing pills");
        again.End(false);
    }

    static int Main(string[] a)
    {
        string root = Path.Combine(a[0], "settings-test-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(root);
        foreach (string from in Directory.GetFiles(Path.Combine(a[0], "widgets"), "widget.json", SearchOption.AllDirectories))
        {
            string to = Path.Combine(root, from.Substring(a[0].Length + 1));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
        }
        Writing(root);
        Changing(root);
        Together(root);
        Hearing(root);
        Appearance(root, Path.Combine(a[0], "template.json"));
        Console.WriteLine(bad == 0 ? "Settings: " + done + " checks passed" : "Settings: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
