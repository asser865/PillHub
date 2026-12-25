// Which apps are using the internet, and how much.
//
// Windows itself counts the data of every app, for its "Data usage" page in Settings, and hands the figures to any
// program that asks. So this file only reads: it needs no administrator rights, looks into no other program and
// starts nothing (ending one is in AppEnd.cs). A question about the last few minutes takes about ten milliseconds.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Networking.Connectivity;

// one app in the list
class AppUse
{
    public AppInfo App;
    public readonly List<AppInfo> Parts = new List<AppInfo>(); // the programs it consists of, usually just that one
    public double Down, Up;     // bytes per second
    public double Weight;       // the speed over a longer while, for an order that does not jump about
    public long Received, Sent; // bytes, in the stretch of time the list is about
    public double Speed { get { return Down + Up; } }
    public long Total { get { return Received + Sent; } }
}

class AppList
{
    public List<AppUse> Apps = new List<AppUse>(); // the busiest first
    public bool Live;    // speeds are known; until the second reading there are only amounts
    public bool Offline, Failed;

    public double Down { get { double all = 0; foreach (var a in Apps) all += a.Down; return all; } }
    public double Up { get { double all = 0; foreach (var a in Apps) all += a.Up; return all; } }
    public long Received { get { long all = 0; foreach (var a in Apps) all += a.Received; return all; } }
    public long Sent { get { long all = 0; foreach (var a in Apps) all += a.Sent; return all; } }

    // An app may be several programs, or one whose folder changes with each update: those become one entry.
    public static AppList From(Dictionary<string, long[]> bytes, Dictionary<string, AppSpeed> speeds)
    {
        var list = new AppList { Live = speeds != null };
        var apps = new Dictionary<string, AppUse>();
        var lost = new List<AppUse>();
        foreach (var pair in bytes)
        {
            var info = AppInfo.Of(pair.Key);
            AppUse use;
            if (!apps.TryGetValue(info.Name, out use))
            {
                apps[info.Name] = use = new AppUse { App = info };
                if (info.Lost) lost.Add(use);
            }
            if (!use.Parts.Contains(info)) use.Parts.Add(info);
            use.Received += pair.Value[0];
            use.Sent += pair.Value[1];
            AppSpeed speed;
            if (speeds == null || !speeds.TryGetValue(pair.Key, out speed)) continue;
            use.Down += speed.Down;
            use.Up += speed.Up;
            use.Weight += speed.Weight;
        }
        // a version that an update has replaced counts with the one that is there now
        foreach (var old in lost)
        {
            string file = Path.GetFileName(old.App.Path);
            foreach (var other in apps.Values)
            {
                if (other.App.Lost || other.App.Path == null || !string.Equals(Path.GetFileName(other.App.Path), file, StringComparison.OrdinalIgnoreCase)) continue;
                other.Received += old.Received;
                other.Sent += old.Sent;
                other.Down += old.Down;
                other.Up += old.Up;
                other.Weight += old.Weight;
                apps.Remove(old.App.Name);
                break;
            }
        }
        list.Apps.AddRange(apps.Values);
        list.Apps.Sort(delegate(AppUse a, AppUse b)
        {
            int c = b.Weight.CompareTo(a.Weight);
            if (c == 0) c = b.Total.CompareTo(a.Total);
            return c != 0 ? c : string.CompareOrdinal(a.App.Name, b.App.Name);
        });
        return list;
    }
}

// the speed of one program over its last two readings, because downloads arrive in bursts
class AppSpeed
{
    double down, up, seconds; // the reading before
    public double Down, Up, Weight;

    public void Add(double received, double sent, double time)
    {
        Down = (received + down) / (time + seconds);
        Up = (sent + up) / (time + seconds);
        Weight = seconds == 0 ? Down + Up : Weight + (Down + Up - Weight) * 0.35;
        down = received;
        up = sent;
        seconds = time;
    }
}

// Asks Windows for the figures. To be used from one background thread at a time.
class AppMeter
{
    // Speeds come from two answers about a stretch with the same beginning. The beginning moves up now and then,
    // because Windows takes much longer to answer about more than a few minutes.
    static readonly TimeSpan Before = TimeSpan.FromMinutes(1), Longest = TimeSpan.FromMinutes(4);
    const double Stale = 12; // seconds after which the last reading says nothing about now

    string network;
    DateTimeOffset from;
    Dictionary<string, long[]> last; // what Windows calls the app -> { received, sent }
    readonly Stopwatch since = new Stopwatch();
    readonly Meter wire = new Meter(); // what really went through the network adapter, to check the answers against
    AppList shown;
    readonly Dictionary<string, AppSpeed> speeds = new Dictionary<string, AppSpeed>();

    // The first reading gives the amounts of the last minute or so, each later one the speeds since the one before.
    public AppList Read()
    {
        try { return ReadNow(); }
        catch (Exception e) // also a Windows that does not know these questions yet
        {
            Store.Log(e);
            last = null;
            return new AppList { Failed = true };
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    AppList ReadNow()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        if (profile == null) { last = null; return new AppList { Offline = true }; }
        string name = profile.ProfileName + "|" + (profile.NetworkAdapter == null ? "" : profile.NetworkAdapter.NetworkAdapterId.ToString());
        if (name != network || since.Elapsed.TotalSeconds > Stale) last = null;
        network = name;

        var now = DateTimeOffset.Now;
        if (last == null)
        {
            from = now - Before;
            speeds.Clear();
        }
        var seen = Ask(profile, from, now);
        double seconds = since.Elapsed.TotalSeconds;
        since.Restart();
        long through = 0;
        var active = new List<string>(2);
        wire.Read(delegate(string kind, long received, long sent) { through += received + sent; }, active);

        AppList list;
        if (last != null && shown != null && Rearranged(last, seen, active.Count > 0 ? through : (long?)null)) list = shown;
        else if (last == null) list = AppList.From(seen, null);
        else
        {
            var moved = new Dictionary<string, long[]>();
            foreach (var pair in seen)
            {
                long[] had;
                long received = pair.Value[0], sent = pair.Value[1];
                if (last.TryGetValue(pair.Key, out had)) { received = Math.Max(0, received - had[0]); sent = Math.Max(0, sent - had[1]); }
                moved[pair.Key] = new[] { received, sent };
            }
            // one that Windows no longer mentions has been quiet for a while
            foreach (var id in new List<string>(speeds.Keys)) if (!moved.ContainsKey(id)) speeds.Remove(id);
            foreach (var pair in moved)
            {
                AppSpeed speed;
                if (!speeds.TryGetValue(pair.Key, out speed)) speeds[pair.Key] = speed = new AppSpeed();
                speed.Add(pair.Value[0], pair.Value[1], seconds);
            }
            list = AppList.From(seen, speeds); // the amounts stay those of the last minutes
        }

        last = seen;
        if (now - from > Longest)
        {
            from = now - Before;
            last = Ask(profile, from, now);
        }
        return shown = list;
    }

    // Now and then Windows files its counts away, and amounts disappear from its answers or come back in one
    // piece. That is bookkeeping, not traffic: such a reading is left out instead of shown as a speed.
    static bool Rearranged(Dictionary<string, long[]> last, Dictionary<string, long[]> seen, long? through)
    {
        long more = 0;
        foreach (var pair in seen)
        {
            long[] had;
            long change = pair.Value[0] + pair.Value[1];
            if (last.TryGetValue(pair.Key, out had)) change -= had[0] + had[1];
            if (change < 0) return true;
            more += change;
        }
        foreach (var id in last.Keys) if (!seen.ContainsKey(id)) return true;
        return through.HasValue && more > 2 * through.Value + 1000000;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Dictionary<string, long[]> Ask(ConnectionProfile profile, DateTimeOffset from, DateTimeOffset now)
    {
        var found = new Dictionary<string, long[]>();
        // the end lies a little ahead, or the minute that is running would be left out
        var question = profile.GetAttributedNetworkUsageAsync(from, now.AddMinutes(1), new NetworkUsageStates());
        for (int i = 0; question.Status == AsyncStatus.Started; i++)
        {
            if (i > 2000) { question.Cancel(); throw new TimeoutException("Windows did not answer about the data usage"); }
            Thread.Sleep(5);
        }
        if (question.Status == AsyncStatus.Error) throw question.ErrorCode;
        foreach (var row in question.GetResults())
        {
            string id = row.AttributionId ?? "";
            long[] sum;
            if (!found.TryGetValue(id, out sum)) found[id] = sum = new long[2];
            sum[0] += (long)row.BytesReceived;
            sum[1] += (long)row.BytesSent;
        }
        question.Close();
        return found;
    }
}

// Everything since midnight, on every network this PC was on. Each network has to be asked about separately and takes
// a quarter of a second, so the one in use comes first and the others, which no longer change, are asked once.
class DayMeter
{
    Dictionary<string, long[]> others;
    string network;
    DateTime day;

    public bool Complete { get { return others != null; } }

    public AppList Read()
    {
        try { return ReadNow(); }
        catch (Exception e)
        {
            Store.Log(e);
            return new AppList { Failed = true };
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    AppList ReadNow()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        string name = profile == null ? "" : profile.ProfileName;
        if (name != network || day != DateTime.Today) others = null;
        network = name;
        day = DateTime.Today;
        var sum = profile == null ? new Dictionary<string, long[]>() : AppMeter.Ask(profile, new DateTimeOffset(day), DateTimeOffset.Now);
        if (others != null) Merge(sum, others);
        return AppList.From(sum, null);
    }

    // takes several seconds; stopped says that nobody waits for it any more
    public void ReadOthers(Func<bool> stopped)
    {
        try { Sweep(stopped); }
        catch (Exception e)
        {
            Store.Log(e);
            others = new Dictionary<string, long[]>(); // what is in use now is shown, and it is not tried over and over
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Sweep(Func<bool> stopped)
    {
        var sum = new Dictionary<string, long[]>();
        foreach (var profile in NetworkInformation.GetConnectionProfiles())
        {
            if (stopped()) return;
            if (profile.ProfileName != network) Merge(sum, AppMeter.Ask(profile, new DateTimeOffset(day), DateTimeOffset.Now));
        }
        others = sum;
    }

    static void Merge(Dictionary<string, long[]> into, Dictionary<string, long[]> more)
    {
        foreach (var pair in more)
        {
            long[] sum;
            if (!into.TryGetValue(pair.Key, out sum)) into[pair.Key] = sum = new long[2];
            sum[0] += pair.Value[0];
            sum[1] += pair.Value[1];
        }
    }
}

// What an app is called, who made it, where it is and what its icon looks like.
class AppInfo
{
    public string Name;
    public string About;   // what it is, in a few words, or null when its name says it all
    public string Maker;
    public string Path;    // the program file, or the folder of a Store app; null for Windows' own services
    public bool Lost;      // the program file is no longer there
    public string[] Programs = new string[0]; // the files it runs from, as far as they are known
    public Bitmap Icon;    // 48 pixels or so, or null
    public string Glyph;   // drawn when there is no icon; null means the first letter of the name

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int QueryDosDevice(string drive, StringBuilder target, int size);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr large, IntPtr small, uint size);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string source, StringBuilder text, int size, IntPtr reserved);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    static readonly Dictionary<string, AppInfo> known = new Dictionary<string, AppInfo>();

    // Windows names an app by its file ("\device\harddiskvolume3\program files\..."), by its Store package
    // ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0"), as "System", or not at all when it is one of its own services.
    public static AppInfo Of(string id)
    {
        lock (known)
        {
            AppInfo info;
            if (known.TryGetValue(id, out info)) return info;
            try
            {
                info = id.Length == 0 ? Services() : id == "System" ? Core() : id.StartsWith(@"\", StringComparison.Ordinal) ? Program(id) : Package(id);
            }
            catch (Exception e)
            {
                Store.Log(e);
                info = new AppInfo { Name = Tidy(id), About = "Nothing more is known about it" };
            }
            return known[id] = info;
        }
    }

    static AppInfo Services()
    {
        return new AppInfo
        {
            Name = "Windows services",
            About = "Windows Update, Store updates and other background work of Windows and its services",
            Maker = "Microsoft",
            Glyph = "\uE895"
        };
    }

    static AppInfo Core()
    {
        return new AppInfo { Name = "Windows system", About = "The core of Windows: file sharing, drivers and network upkeep", Maker = "Microsoft", Glyph = "\uE770" };
    }

    // ---- ordinary programs ----

    static AppInfo Program(string id)
    {
        string path = OnDrive(id);
        string file = System.IO.Path.GetFileNameWithoutExtension(path);
        var info = new AppInfo { Name = file, Path = path };
        if (!File.Exists(path))
        {
            info.About = "A program that has since been removed or updated";
            info.Lost = true;
            return info;
        }
        info.Path = path = Spelled(path);
        info.Programs = new[] { path };
        info.Name = file = System.IO.Path.GetFileNameWithoutExtension(path);
        var version = FileVersionInfo.GetVersionInfo(path);
        string description = Clean(version.FileDescription), product = Clean(version.ProductName);
        info.Maker = Clean(version.CompanyName);
        bool windows = path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase);
        // "Host Process" or "Helper" says less than the product it belongs to
        string name = description == null || Vague(description) ? product ?? description : description;
        if (name != null && name.Length <= 48 && !(windows && product == name && name.Contains("Windows"))) info.Name = name;
        if (file.Equals("curl", StringComparison.OrdinalIgnoreCase)) info.Name = "curl"; // it calls itself "The curl executable"
        info.About = Explain(file.ToLowerInvariant()) ?? (windows ? "A part of Windows" : product != null && product != info.Name ? "Part of " + product : description != info.Name ? description : null);
        info.Icon = FromFile(path);
        return info;
    }

    static bool Vague(string words)
    {
        switch (words.ToLowerInvariant())
        {
            case "application": case "helper": case "launcher": case "service": case "host process": case "background process": case "network service": case "network process": case "connect client": case "updater": return true;
            default: return false;
        }
    }

    // the ones people ask about, whose own description does not help
    static string Explain(string file)
    {
        switch (file)
        {
            case "msedgewebview2": return "Shows web content inside other apps, such as Teams, Outlook and Widgets";
            case "backgroundtransferhost": return "Downloads for Store apps while they are in the background";
            case "nvcontainer": case "nvdisplay.container": return "NVIDIA's helper for driver updates, settings and the overlay";
            case "lsass": return "Checks sign-ins and certificates for Windows";
            case "svchost": return "Runs the background services of Windows";
            case "explorer": return "The Windows desktop, taskbar and folders";
            case "searchapp": case "searchhost": return "Windows Search and its web results";
            case "smartscreen": return "Checks downloads and websites for Windows";
            case "sdxhelper": case "officeclicktorun": return "Keeps Microsoft Office up to date";
            case "curl": return "Downloads files for scripts and other programs";
            default: return null;
        }
    }

    // "\device\harddiskvolume3\folder\file.exe" -> "C:\folder\file.exe"
    static string OnDrive(string id)
    {
        foreach (var drive in Environment.GetLogicalDrives())
        {
            var target = new StringBuilder(500);
            string letter = drive.TrimEnd('\\');
            if (QueryDosDevice(letter, target, target.Capacity) == 0) continue;
            string device = target + "\\";
            if (id.StartsWith(device, StringComparison.OrdinalIgnoreCase)) return letter + "\\" + id.Substring(device.Length);
        }
        return id;
    }

    // Windows reports paths in small letters; this gives them back as they are written on the disk
    static string Spelled(string path)
    {
        try
        {
            string done = path.Substring(0, 3).ToUpperInvariant();
            foreach (var part in path.Substring(3).Split('\\'))
            {
                var match = Directory.GetFileSystemEntries(done, part);
                done = match.Length == 1 ? match[0] : System.IO.Path.Combine(done, part);
            }
            return done;
        }
        catch (Exception) { return path; } // a folder that may not be listed
    }

    static Bitmap FromFile(string path)
    {
        IntPtr icon;
        if (SHDefExtractIcon(path, 0, 0, out icon, IntPtr.Zero, 48) != 0 || icon == IntPtr.Zero) return null;
        try { using (var made = System.Drawing.Icon.FromHandle(icon)) return made.ToBitmap(); }
        finally { DestroyIcon(icon); }
    }

    // ---- Store apps ----

    const string Packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    static AppInfo Package(string family)
    {
        var info = new AppInfo { Name = Tidy(family), About = "An app from the Microsoft Store" };
        int cut = family.LastIndexOf('_');
        if (cut < 0) return info;
        string start = family.Substring(0, cut) + "_", end = "_" + family.Substring(cut + 1);
        using (var all = Registry.CurrentUser.OpenSubKey(Packages))
        {
            if (all == null) return info;
            string root = null, title = null;
            foreach (var full in all.GetSubKeyNames())
            {
                if (!full.StartsWith(start, StringComparison.OrdinalIgnoreCase) || !full.EndsWith(end, StringComparison.OrdinalIgnoreCase)) continue;
                using (var key = all.OpenSubKey(full))
                {
                    string folder = key == null ? null : key.GetValue("PackageRootFolder") as string;
                    if (folder == null || !Directory.Exists(folder)) continue;
                    // language and size extras share the family; the app itself is the one that has a program
                    string manifest = System.IO.Path.Combine(folder, "AppxManifest.xml");
                    if (root != null && !HasApplication(manifest)) continue;
                    root = folder;
                    title = Resolve(key.GetValue("DisplayName") as string);
                }
            }
            if (title != null && title != family.Substring(0, cut)) info.Name = Short(title);
            if (root == null) return info;
            info.Path = root;
            if (root.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)) info.About = "A part of Windows";
            Read(System.IO.Path.Combine(root, "AppxManifest.xml"), root, info);
        }
        return info;
    }

    // "Spotify - Music and Podcasts" -> "Spotify"
    static string Short(string title)
    {
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        return dash > 2 ? title.Substring(0, dash) : title;
    }

    static XmlDocument Manifest(string file)
    {
        var xml = new XmlDocument { XmlResolver = null };
        xml.Load(file);
        return xml;
    }

    static bool HasApplication(string manifest)
    {
        try { return Manifest(manifest).GetElementsByTagName("Application").Count > 0; }
        catch (Exception) { return false; }
    }

    static void Read(string manifest, string root, AppInfo info)
    {
        try
        {
            var xml = Manifest(manifest);
            var maker = xml.GetElementsByTagName("PublisherDisplayName");
            if (maker.Count > 0 && !maker[0].InnerText.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) info.Maker = Clean(maker[0].InnerText);
            else if (info.Name.StartsWith("Microsoft", StringComparison.Ordinal)) info.Maker = "Microsoft";
            info.Programs = Runs(xml, root);
            string logo = null;
            foreach (XmlElement element in xml.GetElementsByTagName("*"))
                if (element.LocalName == "VisualElements" && element.HasAttribute("Square44x44Logo")) { logo = element.GetAttribute("Square44x44Logo"); break; }
            if (logo != null) info.Icon = Logo(System.IO.Path.Combine(root, logo));
        }
        catch (Exception) { } // the letter tile and the name will do
    }

    // the programs the manifest names and the others beside them, for it may name only a launcher
    static string[] Runs(XmlDocument xml, string root)
    {
        var programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XmlElement element in xml.GetElementsByTagName("Application"))
        {
            string file = element.GetAttribute("Executable").Replace('/', '\\');
            if (file.Length == 0) continue;
            file = System.IO.Path.Combine(root, file);
            programs.Add(file);
            folders.Add(System.IO.Path.GetDirectoryName(file));
        }
        foreach (var folder in folders)
        {
            try { programs.UnionWith(Directory.GetFiles(folder, "*.exe")); }
            catch (Exception) { } // a folder that may not be listed
        }
        var all = new string[programs.Count];
        programs.CopyTo(all);
        return all;
    }

    // the manifest says "Assets\Logo.png", on the disk are "Logo.scale-200.png", "Logo.targetsize-48_altform-unplated.png" ...
    static Bitmap Logo(string file)
    {
        string folder = System.IO.Path.GetDirectoryName(file), name = System.IO.Path.GetFileNameWithoutExtension(file);
        string best = null;
        int most = int.MinValue;
        foreach (var candidate in Directory.GetFiles(folder, name + "*.png"))
        {
            string traits = System.IO.Path.GetFileNameWithoutExtension(candidate).Substring(name.Length).ToLowerInvariant();
            if (traits.Length > 0 && traits[0] != '.') continue; // another picture whose name begins the same
            if (traits.Contains("contrast") || traits.Contains("lightunplated")) continue;
            int size = After(traits, "targetsize-"), scale = After(traits, "scale-");
            int pixels = size > 0 ? size : scale > 0 ? 44 * scale / 100 : 44;
            // the nearest to 48 pixels, rather too large than too small, and best without a coloured plate
            int points = -(pixels >= 48 ? pixels - 48 : (48 - pixels) * 4) + (traits.Contains("unplated") ? 40 : 0);
            if (points > most) { most = points; best = candidate; }
        }
        if (best == null) return null;
        using (var stream = File.OpenRead(best))
        using (var picture = Image.FromStream(stream)) return new Bitmap(picture, 48, 48);
    }

    static int After(string text, string word)
    {
        int at = text.IndexOf(word, StringComparison.Ordinal), value = 0;
        if (at < 0) return 0;
        for (at += word.Length; at < text.Length && char.IsDigit(text[at]); at++) value = value * 10 + (text[at] - '0');
        return value;
    }

    // "@{package?ms-resource://...}" -> the name in the language of this PC
    static string Resolve(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (name[0] != '@') return name.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase) ? null : Clean(name);
        var text = new StringBuilder(260);
        return SHLoadIndirectString(name, text, text.Capacity, IntPtr.Zero) == 0 ? Clean(text.ToString()) : null;
    }

    // "Microsoft.YourPhone_8wekyb3d8bbwe" -> "YourPhone"
    static string Tidy(string id)
    {
        int cut = id.LastIndexOf('_');
        string name = cut > 0 ? id.Substring(0, cut) : id;
        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1) name = name.Substring(dot + 1);
        return name.Length == 0 ? "Unknown app" : name;
    }

    static string Clean(string s)
    {
        s = s == null ? "" : s.Replace("\u00AE", "").Replace("\u2122", "").Replace("(R)", "").Trim('\0', ' ', '\t', '\r', '\n');
        return s.Length == 0 ? null : s;
    }
}
