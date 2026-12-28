// New pills and updates: the catalog on the internet, packages (.pill, a ZIP), and the hub's own update.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

// one line of the catalog
class Offer
{
    public string Id, Name, Description, Url, Sha256, Notes, IconData;
    public Version Version, MinHub;
    public List<Change> Changes = new List<Change>(); // of this version and some before it
    public long Size;
    public int Share;    // to how many of a hundred installations it is offered, while a version is given out step by step
    public bool Paused;  // something is wrong with it: it is offered to nobody
    public bool Preview; // only for those who want to try new versions early

    public static Offer Read(Dictionary<string, object> d, Uri catalog)
    {
        var o = new Offer
        {
            Id = Js.Text(d, "id", "hub"),
            Name = Js.Text(d, "name", ""),
            Description = Js.Text(d, "description", ""),
            Sha256 = Js.Text(d, "sha256", ""),
            Notes = Js.Text(d, "notes", ""),
            IconData = Js.Text(d, "icon"),
            Changes = Change.Read(d),
            Version = Manifest.ReadVersion(Js.Text(d, "version")),
            MinHub = Manifest.ReadVersion(Js.Text(d, "minHub"))
        };
        long.TryParse(Js.Text(d, "size", "0"), out o.Size);
        o.Share = Js.Number(d, "share", 100);
        o.Paused = Js.Flag(d, "paused", false);
        o.Preview = Js.Flag(d, "preview", false);
        Uri full;
        if (o.Version == null || o.Sha256.Length != 64 || !Uri.TryCreate(catalog, Js.Text(d, "url", ""), out full) || !Hub.IsSafe(full)) return null;
        o.Url = full.AbsoluteUri;
        return o;
    }
}

partial class Hub
{
    const long LargestPackage = 200L * 1024 * 1024;
    const int Slowest = 1024; // bytes a second; below that nobody waits for it any longer

    public static readonly Version Version = Manifest.ReadVersion(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString());

    public string CatalogUrl;
    public volatile List<Offer> Offers = new List<Offer>();
    volatile List<Offer> HubOffers = new List<Offer>();
    public volatile string CheckProblem;
    public volatile bool Checking;
    public DateTime Checked;
    public volatile string HubProblem;
    public event Action<string, string> Notice; // a title and a text, for the tray
    public event Action<News> Fresh;             // something new, for the card at the bottom right
    public event Action Replaced;               // the hub's program file is new: start it again

    // The internet only through an encrypted connection. A server on this PC is fine, for trying things out.
    public static bool IsSafe(Uri u) { return u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback); }

    volatile HttpWebRequest loading; // what is being downloaded now

    void StopLoading() { var r = loading; if (r != null) r.Abort(); }

    byte[] Download(string url, long most, Action<int> progress)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "PillHub";
        request.Timeout = 20000;
        request.ReadWriteTimeout = 20000;
        request.AutomaticDecompression = DecompressionMethods.GZip;
        request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        loading = request;
        if (leaving) throw new HubException("Pill Hub is closing.");
        var clock = Stopwatch.StartNew();
        using (var response = (HttpWebResponse)request.GetResponse())
        {
            if (!IsSafe(response.ResponseUri)) throw new HubException("The download was sent to an unsafe address.");
            using (var from = response.GetResponseStream())
            using (var to = new MemoryStream())
            {
                var part = new byte[81920];
                int n, told = -1;
                while ((n = from.Read(part, 0, part.Length)) > 0)
                {
                    to.Write(part, 0, n);
                    if (to.Length > most) throw new HubException("The download is larger than expected.");
                    double seconds = clock.Elapsed.TotalSeconds;
                    if (seconds > 60 && to.Length < seconds * Slowest) throw new IOException("The connection is too slow.");
                    int now = response.ContentLength > 0 ? (int)(to.Length * 100 / response.ContentLength) : 0;
                    if (progress != null && now != told) progress(told = now);
                }
                return to.ToArray();
            }
        }
    }

    // ---- the catalog ----

    string CachedCatalog { get { return Path.Combine(CacheFolder, "catalog.json"); } }

    void LoadCachedCatalog()
    {
        try { if (File.Exists(CachedCatalog)) Take(File.ReadAllText(CachedCatalog, Encoding.UTF8)); }
        catch (HubException e) { Log.Write(Journal.Update, "updates", e.Message); }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.ToString()); }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.ToString()); }
    }

    void Take(string json)
    {
        var d = Js.Parse(json);
        var found = new List<Offer>();
        var own = new List<Offer>();
        ReadOffers(d, found, own);
        ReadOffers(Js.Child(d, "next"), found, own); // previews, versions for some, and paused ones. Apart, because a hub up to 1.5.2 would offer them to everybody
        HubOffers = own;
        Offers = found;
    }

    void ReadOffers(Dictionary<string, object> d, List<Offer> found, List<Offer> own)
    {
        if (d == null) return;
        var from = new Uri(CatalogUrl);
        foreach (var item in Js.Children(d, "widgets")) Keep(Offer.Read(item, from), found);
        var hub = Js.Child(d, "hub");
        if (hub != null) Keep(Offer.Read(hub, from), own);
    }

    static void Keep(Offer o, List<Offer> list) { if (o != null) list.Add(o); }

    // ---- who gets what: stable or preview versions, and a new version step by step ----

    // The same installation always falls on the same side for one version, and on another side for the next version. So one that
    // has a version keeps being offered it while the share grows, and it is not always the same people who are first.
    internal static int SideOf(string installation, Offer o)
    {
        using (var sha = SHA256.Create())
            return (int)(BitConverter.ToUInt32(sha.ComputeHash(Encoding.UTF8.GetBytes(installation + "/" + o.Id + "/" + o.Version)), 0) % 100);
    }

    bool Mine(Offer o) { return !o.Paused && (!o.Preview || Config.Previews) && (o.Share >= 100 || SideOf(Config.Installation, o) < o.Share); }

    static Offer Newest(List<Offer> offers)
    {
        Offer best = null;
        foreach (var o in offers) if (best == null || o.Version > best.Version) best = o;
        return best;
    }

    public void CheckNow() { Load(delegate { Check(true); }); }

    void Check(bool asked)
    {
        Checking = true;
        Tell();
        try
        {
            string json = Encoding.UTF8.GetString(Download(CatalogUrl, 32 * 1024 * 1024, null)).TrimStart('\uFEFF');
            Take(json);
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllText(CachedCatalog, json, new UTF8Encoding(false));
            Checked = DateTime.Now;
            CheckProblem = null;
        }
        catch (WebException e)
        {
            var answer = e.Response as HttpWebResponse;
            CheckProblem = answer != null && answer.StatusCode == HttpStatusCode.NotFound
                ? "There is no update page yet." : "Could not reach the update page. Check your internet connection.";
            if (asked) Log.Write(Journal.Update, "updates", e.Message); // being offline now and then is no failure
        }
        catch (HubException e) { CheckProblem = "The update page could not be read."; Log.Write(Journal.Update, "updates", e.Message); }
        catch (IOException e) { CheckProblem = "Could not reach the update page. Check your internet connection."; Log.Write(Journal.Update, "updates", e.Message); }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.ToString()); } // the list is known, only not kept
        finally { Checking = false; }
        Tell();
        if (CheckProblem != null || leaving) return;

        var ready = Updates();
        var installed = new List<NewsItem>();
        if (Config.AutoUpdate)
        {
            ready.RemoveAll(delegate(Widget w) { return HasFailed(w.M.Id, UpdateFor(w).Version); });
            foreach (var w in ready)
            {
                var item = NewsFor(w);
                if (UpdateNow(w)) installed.Add(item);
            }
            ready.Clear();
        }
        var news = NewsOf(ready, installed, asked);
        var n = Fresh;
        if (news != null && n != null) n(news);
    }

    // What the card has to say, or null. An update that waits is said once, when the card for it has been closed, and not
    // at all when the user asked for the check: the window shows it then.
    News NewsOf(List<Widget> ready, List<NewsItem> installed, bool asked)
    {
        var news = new News { Installed = installed };
        var hubOffer = HubUpdate;
        string told = string.Join(",", ready.ConvertAll(delegate(Widget w) { return w.M.Id + UpdateFor(w).Version; })) + (hubOffer == null ? "" : ",hub" + hubOffer.Version);
        if (!asked && told.Length > 0 && told != Config.Told)
        {
            if (hubOffer != null) news.Ready.Add(NewsFor(hubOffer));
            foreach (var w in ready) news.Ready.Add(NewsFor(w));
            news.Told = told;
        }
        return news.Ready.Count + news.Installed.Count > 0 ? news : null;
    }

    // the card was closed: the same updates are not said again
    public void Seen(string told)
    {
        if (string.IsNullOrEmpty(told)) return;
        Do(delegate
        {
            Config.Told = told;
            Config.Save();
        });
    }

    void Announce(string title, string text) { var n = Notice; if (n != null) n(title, text); }

    // versions that were put back, so that automatic updates do not try them again and again
    bool HasFailed(string id, Version version) { return Array.IndexOf(Config.Failed.Split(','), id + version) >= 0; }

    void NoteFailed(string id, Version version)
    {
        if (HasFailed(id, version)) return;
        var kept = new List<string>(Config.Failed.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
        kept.Add(id + version);
        while (kept.Count > 20) kept.RemoveAt(0);
        Config.Failed = string.Join(",", kept);
        Config.Save();
    }

    // ---- what the user asked for and is not there yet: the next copy of the hub goes on with it ----

    readonly List<string> unfinished = new List<string>();

    public string Unfinished
    {
        get { lock (unfinished) return string.Join(",", unfinished); }
        set { lock (unfinished) { unfinished.Clear(); foreach (var id in value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) unfinished.Add(id); } }
    }

    // it was asked for, and has not ended yet
    public bool Waits(string id) { lock (unfinished) return unfinished.Contains(id); }

    public readonly List<NewsItem> Done = new List<NewsItem>(); // what was updated since this start; locked by itself

    void HasDone(NewsItem item)
    {
        lock (Done)
        {
            Done.RemoveAll(delegate(NewsItem n) { return n.Of == item.Of; });
            Done.Insert(0, item);
        }
    }

    // ---- what is new: said before an update and after it ----

    public static readonly List<Change> Changes = OwnChanges(); // of the hub itself, also the ones of a version still to come

    static List<Change> OwnChanges()
    {
        using (var from = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("changes.json"))
            if (from != null) using (var reader = new StreamReader(from, Encoding.UTF8)) return Change.Read(Js.Parse(reader.ReadToEnd()));
        return new List<Change>();
    }

    // A pill from before Pill Hub 1.7.0 does not carry its list, so then the one online is taken.
    public List<Change> ChangesOf(Widget w)
    {
        if (w.M.Changes.Count > 0) return w.M.Changes;
        var known = Offers.Find(delegate(Offer o) { return o.Id == w.M.Id && o.Changes.Count > 0; });
        return known == null ? w.M.Changes : known.Changes;
    }

    public NewsItem NewsFor(Widget w)
    {
        var offer = UpdateFor(w);
        return offer == null ? null : NewsItem.Make(w.M.Id, w.M.Name, w.M.Version, offer.Version, offer.Changes, offer.Notes);
    }

    public NewsItem NewsFor(Offer own) { return NewsItem.Make("hub", "Pill Hub", Version, own.Version, own.Changes, own.Notes); }

    // Compares what is here with what the user was told about, at every start. So it does not matter how a new version came: by
    // the hub, with the installer, or from the copy of the hub before this one.
    void WhatCame()
    {
        var seen = new Dictionary<string, Version>();
        foreach (var one in Config.News.Split(','))
        {
            var part = one.Split(' ');
            if (part.Length == 2) seen[part[0]] = Manifest.ReadVersion(part[1]);
        }
        bool before = Faulty == null && File.Exists(Trial.OldOf(Exe));
        if (!seen.ContainsKey("hub") && before) // the version before this one did not write it down
        {
            seen["hub"] = Manifest.ReadVersion(FileVersionInfo.GetVersionInfo(Trial.OldOf(Exe)).FileVersion) ?? new Version(0, 0, 0);
            if (seen["hub"] >= Version) seen.Remove("hub");
        }
        var now = new List<string> { Told("hub", "Pill Hub", Version, Changes, seen) };
        foreach (var w in Widgets) now.Add(Told(w.M.Id, w.M.Name, w.M.Version, ChangesOf(w), seen));
        string all = string.Join(",", now);
        if (all != Config.News) { Config.News = all; Config.Save(); }
        List<NewsItem> done;
        lock (Done) done = new List<NewsItem>(Done);
        var n = Fresh;
        if (done.Count > 0 && n != null) n(new News { Installed = done });
    }

    // A new pill has no news. The answer is what is kept: the version that the user knows about.
    string Told(string id, string name, Version version, List<Change> changes, Dictionary<string, Version> seen)
    {
        Version had;
        bool newer = seen.TryGetValue(id, out had) && had != null && had < version;
        if (newer) HasDone(NewsItem.Make(id, name, had, version, changes, null));
        return id + " " + (newer ? had : version);
    }

    // the user has seen what is new in all that is here
    public void SawNews()
    {
        Do(delegate
        {
            var now = new List<string> { "hub " + Version };
            foreach (var w in Widgets) now.Add(w.M.Id + " " + w.M.Version);
            string all = string.Join(",", now);
            if (all == Config.News) return;
            Config.News = all;
            Config.Save();
        });
    }

    void Wanted(string id, Action action)
    {
        lock (unfinished) if (!unfinished.Contains(id)) unfinished.Add(id);
        Load(delegate
        {
            if (leaving) return;
            try { action(); }
            finally { if (!leaving) { lock (unfinished) unfinished.Remove(id); Tell(); } }
        });
    }

    void Resume(string id)
    {
        Wanted(id, delegate
        {
            OnWorker(delegate { }); // the list of pills has to be read first
            if (id == "hub") { UpdateHubNow(); return; }
            var w = Find(id);
            if (w != null) { UpdateNow(w); return; }
            var offer = NewPills().Find(delegate(Offer o) { return o.Id == id; });
            if (offer != null) AddNow(offer, delegate { });
        });
    }

    bool Fits(Offer o) { return (o.MinHub == null || o.MinHub <= Version) && Mine(o); }

    public Offer UpdateFor(Widget w)
    {
        return Newest(Offers.FindAll(delegate(Offer o) { return o.Id == w.M.Id && o.Version > w.M.Version && Fits(o); }));
    }

    public List<Widget> Updates() { return Widgets.FindAll(delegate(Widget w) { return UpdateFor(w) != null; }); }

    // One that is not here yet, each once. A version that is still given out step by step, or paused, is not the one to begin with.
    public List<Offer> NewPills()
    {
        var there = Offers.FindAll(delegate(Offer o) { return Find(o.Id) == null && Fits(o); });
        return there.FindAll(delegate(Offer o) { return Newest(there.FindAll(delegate(Offer p) { return p.Id == o.Id; })) == o; });
    }

    public Offer HubUpdate { get { return Newest(HubOffers.FindAll(delegate(Offer o) { return o.Version > Version && Mine(o) && !HasFailed("hub", o.Version); })); } }

    // ---- installing ----

    byte[] Fetch(Offer o, Action<int> progress)
    {
        byte[] data;
        try { data = Download(o.Url, o.Size > 0 ? Math.Min(o.Size, LargestPackage) : LargestPackage, progress); }
        catch (WebException e) { Log.Write(Journal.Update, "updates", e.Message); throw new HubException("The download failed. Check your internet connection and try again."); }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.Message); throw new HubException("The download was interrupted. Try again."); }
        using (var sha = SHA256.Create())
            if (!string.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""), o.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new HubException("The download is damaged, so nothing was changed. Try again later.");
        return data;
    }

    public void Update(Widget w) { Wanted(w.M.Id, delegate { UpdateNow(w); }); }

    public void UpdateAll() { foreach (var w in Updates()) Update(w); }

    // false when the pill is still as it was
    bool UpdateNow(Widget w)
    {
        var offer = UpdateFor(w);
        if (offer == null) return false;
        w.Problem = null;
        w.Percent = 0;
        w.NotUpdated = false;
        bool done = false;
        var item = NewsFor(w);
        Guard(w, "Updating", delegate
        {
            var package = Fetch(offer, delegate(int p) { w.Percent = p; w.Busy = "Updating, " + p + "%"; Tell(); });
            OnWorker(delegate { if (Find(offer.Id) == w) { Install(package, offer); done = true; HasDone(item); } }); // it may have been removed meanwhile
        });
        w.NotUpdated = !done;
        if (!done) Tell();
        return done;
    }

    public volatile string Adding; // the id of the pill that is being added

    public void Add(Offer o, Action<string> failed) { Wanted(o.Id, delegate { AddNow(o, failed); }); }

    void AddNow(Offer o, Action<string> failed)
    {
        Adding = o.Id;
        Tell();
        try
        {
            var package = Fetch(o, null);
            OnWorker(delegate { Install(package, o); });
        }
        catch (Exception e) { Log.Write(Journal.Update, "updates", e.ToString()); failed(Words(e)); }
        finally { Adding = null; }
        Tell();
    }

    public void AddFile(string file, Action<string> failed, Action<Widget> added)
    {
        Do(delegate
        {
            try { added(Install(ReadPackage(file), null)); }
            catch (Exception e) { Log.Write(Journal.Update, "updates", e.ToString()); failed(Words(e)); }
            Tell();
        });
    }

    static byte[] ReadPackage(string file)
    {
        if (new FileInfo(file).Length > LargestPackage) throw new HubException("The file is too large to be a pill.");
        return File.ReadAllBytes(file);
    }

    static string Words(Exception e)
    {
        if (e is HubException) return e.Message;
        if (e is InvalidDataException || e is ArgumentException) return "This file is damaged, or it is not a pill package.";
        if (e is UnauthorizedAccessException) return "Windows or your antivirus refused a change: " + e.Message;
        return "It could not be added: " + e.Message;
    }

    // what is in a package, before anything is installed; whatever is wrong with it is said in words
    public static Manifest Look(string file)
    {
        try { return Look(ReadPackage(file)); }
        catch (IOException e) { throw new HubException(e.Message); }
        catch (UnauthorizedAccessException e) { throw new HubException(e.Message); }
    }

    public static Manifest Look(byte[] package)
    {
        try { using (var zip = OpenZip(package)) return LookInside(zip); }
        catch (Exception e)
        {
            if (e is InvalidDataException || e is ArgumentException || e is IOException) throw new HubException("This file is damaged, or it is not a pill package.");
            throw;
        }
    }

    static ZipArchive OpenZip(byte[] package)
    {
        try { return new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new HubException("This file is not a pill package."); }
    }

    static Manifest LookInside(ZipArchive zip)
    {
        var info = zip.GetEntry("widget.json");
        if (info == null || info.Length > 4 * 1024 * 1024) throw new HubException("This file is not a pill package: widget.json is missing.");
        Manifest m;
        using (var reader = new StreamReader(info.Open(), Encoding.UTF8)) m = Manifest.Parse(reader.ReadToEnd());
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long size = 0;
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName.Replace('/', '\\');
            if (name.EndsWith("\\")) continue;
            if (!Manifest.IsInside(name) || !files.Add(name)) throw new HubException("The package contains a file with an unsafe name.");
            if (m.Data.Contains(name)) throw new HubException("The package contains the user's own file " + name + ".");
            size += entry.Length;
        }
        if (files.Count > 2000 || size > LargestPackage) throw new HubException("The package is too large.");
        if (!files.Contains(m.Exe)) throw new HubException("The package does not contain " + m.Exe + ".");
        m.Files = new List<string>(files);
        return m;
    }

    // Puts a package in place. Only the program's files are exchanged: the user's settings and history lie beside them
    // and are never touched. When the new version does not run, the old one comes back.
    Widget Install(byte[] package, Offer promised)
    {
        Manifest m;
        string staged = Path.Combine(CacheFolder, "new");
        if (!PutBack()) throw new HubException("The update before this one still has to be taken back. Try again in a moment.");
        DeleteFolder(staged);
        DeleteFolder(Backup);
        using (var zip = OpenZip(package))
        {
            m = LookInside(zip);
            if (promised != null && (m.Id != promised.Id || m.Version != promised.Version)) throw new HubException("The package is not the pill it should be.");
            if (m.MinHub != null && m.MinHub > Version) throw new HubException(m.Name + " needs a newer Pill Hub. Update Pill Hub first.");
            if (Environment.OSVersion.Version.Build < m.MinWindows) throw new HubException(m.Name + " needs a newer version of Windows.");
            foreach (var name in m.Files)
            {
                string to = Path.Combine(staged, name);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                var from = zip.GetEntry(name) ?? zip.GetEntry(name.Replace('\\', '/'));
                if (from == null) throw new HubException("The package is damaged.");
                using (var file = File.Create(to)) CopyExactly(from.Open(), file, from.Length);
            }
        }

        var w = Find(m.Id);
        string folder = Path.Combine(WidgetsFolder, m.Id);
        bool on = w != null && Config.IsOn(m.Id);
        if (w != null) StopNow(w);

        // what leaves: everything the old package brought, and whatever the new one is about to replace
        var leaving = new HashSet<string>(m.Files, StringComparer.OrdinalIgnoreCase);
        if (w != null) leaving.UnionWith(w.M.Files);
        foreach (var data in m.Data) leaving.Remove(data);
        leaving.RemoveWhere(delegate(string name) { return !File.Exists(Path.Combine(folder, name)); });
        try
        {
            WriteUndo(m, leaving);
            foreach (var name in leaving) Move(folder, Backup, name);
            foreach (var name in m.Files) Move(staged, folder, name);
            Log.Write((w == null ? "Added " : "Updated ") + m.Name + " " + m.Version);
            var installed = Settle(m);
            if (on)
            {
                StartNow(installed);
                if (installed.Proc != null && installed.Proc.Ended(2500) && installed.Proc.Code != 0) throw new HubException("The new version of " + m.Name + " does not run here.");
                if (installed.Proc == null && installed.Problem != null) throw new HubException(installed.Problem);
            }
            else if (w == null) // somebody who adds a pill wants to see it
            {
                Config.Turn(m.Id, true);
                StartNow(installed);
            }
            File.Delete(UndoFile); // from here on the new version counts
            return installed;
        }
        catch (Exception e)
        {
            Log.Write(Journal.Update, "updates", e.ToString());
            var broken = Find(m.Id);
            if (broken != null) StopNow(broken);
            bool back = PutBack();
            ReadWidgets();
            if (promised != null && e is HubException) NoteFailed(m.Id, m.Version); // a file that was only in use is worth another try
            if (w == null) throw;
            if (!back) throw new HubException(Words(e) + " The version you had comes back as soon as another program lets go of its files.");
            var old = Find(m.Id);
            if (old != null && on) StartNow(old);
            Announce(m.Name + " was put back", "The new version does not run here, so you have the one from before.");
            throw new HubException(Words(e) + " The version you had is back.");
        }
        finally
        {
            DeleteFolder(staged);
            if (!File.Exists(UndoFile)) DeleteFolder(Backup);
        }
    }

    // ---- taking an exchange of files back, also when the hub was ended or the power went in the middle of it ----

    string Backup { get { return Path.Combine(CacheFolder, "old"); } }
    string UndoFile { get { return Path.Combine(CacheFolder, "undo.txt"); } } // there only while files are being exchanged

    // the pill, then the files that go to the backup ("-") and the ones that come ("+")
    void WriteUndo(Manifest m, IEnumerable<string> leaving)
    {
        var lines = new List<string> { m.Id };
        foreach (var name in leaving) lines.Add("-" + name);
        foreach (var name in m.Files) lines.Add("+" + name);
        Directory.CreateDirectory(CacheFolder);
        SettingsFile.Replace(UndoFile, lines);
    }

    // True when nothing is left to take back. What another program holds is tried again later.
    bool PutBack()
    {
        if (!File.Exists(UndoFile)) return true;
        bool all = true;
        try
        {
            var lines = File.ReadAllLines(UndoFile, Encoding.UTF8);
            string folder = lines.Length == 0 ? null : Path.Combine(WidgetsFolder, lines[0]);
            var before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines) if (line.StartsWith("-")) before.Add(line.Substring(1));
            foreach (var line in lines) if (line.StartsWith("+") && !before.Contains(line.Substring(1))) all &= Try(delegate { File.Delete(Path.Combine(folder, line.Substring(1))); });
            foreach (var name in before)
            {
                string kept = Path.Combine(Backup, name);
                if (!File.Exists(kept)) continue; // it never left, or it is back already
                all &= Try(delegate { File.Delete(Path.Combine(folder, name)); Move(Backup, folder, name); });
            }
            if (all) File.Delete(UndoFile);
        }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.Message); return false; }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.Message); return false; }
        if (all) DeleteFolder(Backup);
        return all;
    }

    static bool Try(Action action)
    {
        try { action(); return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.Message); return false; }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.Message); return false; }
    }

    // the rest of an update that could not be taken back at once
    void Recover()
    {
        if (!PutBack()) return;
        ReadWidgets();
        foreach (var w in Widgets)
            if (w.Proc == null && Config.IsOn(w.M.Id) && w.Closed == DateTime.MinValue) Guard(w, "Starting", delegate(Widget x) { StartNow(x); });
    }

    // reads the new version from its folder
    Widget Settle(Manifest m)
    {
        ReadWidgets();
        var w = Find(m.Id);
        if (w == null) throw new HubException(m.Name + " could not be read after it was installed.");
        w.M.Files = m.Files;
        w.Problem = null;
        return w;
    }

    static void CopyExactly(Stream from, Stream to, long length)
    {
        using (from)
        {
            var part = new byte[81920];
            int n;
            while ((n = from.Read(part, 0, part.Length)) > 0)
            {
                length -= n;
                if (length < 0) throw new HubException("The package is damaged.");
                to.Write(part, 0, n);
            }
        }
    }

    static void Move(string from, string to, string name)
    {
        string target = Path.Combine(to, name);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        for (int i = 0; ; i++)
            try { File.Move(Path.Combine(from, name), target); return; }
            catch (IOException) { if (i == 20) throw; System.Threading.Thread.Sleep(150); } // a scanner may be reading it
            catch (UnauthorizedAccessException) { if (i == 20) throw; System.Threading.Thread.Sleep(150); }
    }

    static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (IOException e) { Log.Write(Journal.Update, "updates", e.Message); }
        catch (UnauthorizedAccessException e) { Log.Write(Journal.Update, "updates", e.Message); }
    }

    // Takes the program away and leaves the settings and history, so that adding it again brings everything back.
    public void Remove(Widget w)
    {
        Do(delegate
        {
            Guard(w, "Removing", delegate
            {
                StopNow(w);
                Config.Turn(w.M.Id, false);
                var files = new List<string>(w.M.Files);
                files.Add(w.M.Exe);
                files.Remove("widget.json");
                foreach (var name in files)
                    if (!w.M.Data.Contains(name)) File.Delete(Path.Combine(w.Folder, name));
                File.Delete(Path.Combine(w.Folder, "widget.json")); // last: until then it is still installed
                if (Directory.GetFileSystemEntries(w.Folder).Length == 0) Directory.Delete(w.Folder);
                ReadWidgets();
            });
        });
    }

    // ---- the hub's own update ----

    public volatile bool HubUpdating;
    public volatile int HubPercent; // of its download

    public Trial Trial;    // of the version that runs now
    public Version Newer;  // the one that was just put in its place
    public Version Faulty; // one that did not run here, so this one is back

    public void UpdateHub() { Wanted("hub", UpdateHubNow); }

    void UpdateHubNow()
    {
        var offer = HubUpdate;
        if (offer == null) return;
        HubUpdating = true;
        HubPercent = 0;
        HubProblem = null;
        Tell();
        string fresh = Path.Combine(CacheFolder, "PillHub.exe");
        try
        {
            Directory.CreateDirectory(CacheFolder);
            File.WriteAllBytes(fresh, Fetch(offer, delegate(int p) { HubPercent = p; Tell(); }));
            if (Manifest.ReadVersion(FileVersionInfo.GetVersionInfo(fresh).FileVersion) != offer.Version) throw new HubException("The download is not the version it should be.");
            OnWorker(delegate
            {
                string old = Trial.OldOf(Exe);
                if (Trial != null) Trial.Stop(); // this one runs well enough to be the one to come back to
                Trial.Forget(Exe);
                File.Move(Exe, old); // a running program can be renamed, not replaced
                try { File.Move(fresh, Exe); }
                catch (Exception) { File.Move(old, Exe); throw; }
                Newer = offer.Version;
                Log.Write("Updated Pill Hub to " + offer.Version);
            });
            var r = Replaced;
            if (r != null) r();
        }
        catch (Exception e) { Log.Write(Journal.Update, "updates", e.ToString()); HubProblem = Words(e); }
        finally { HubUpdating = false; }
        Tell();
    }

    // A program from before that is still there belongs to a new version that has not run for two minutes yet (Trial.cs).
    void CleanUp()
    {
        if (File.Exists(Trial.OldOf(Exe))) Trial.DropBad(Exe);
        else Trial.Forget(Exe);
        if (Faulty != null) NoteFailed("hub", Faulty);
    }
}
