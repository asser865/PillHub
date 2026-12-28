// Deep cleanup: finds what apps and Windows keep on the disk only to be faster, or forgot to delete, and removes it when the
// user says so. Looking changes nothing. tests/pulse/CleanTest.cs tries each
// of them in a folder of its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// where to look: a test gives folders of its own
sealed class CleanPlaces
{
    public string Local, Roaming, Low, Temp;
    public bool Bin;
    public List<string> Guards = new List<string>(); // the makers of the antivirus: nothing of theirs is touched
    public Func<DateTime> Now = () => DateTime.UtcNow;

    public static CleanPlaces OfUser()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var guards = new List<string>();
        foreach (string folder in Boost.SecurityFolders()) guards.Add(Path.GetFileName(folder.TrimEnd('\\')));
        return new CleanPlaces
        {
            Guards = guards,
            Local = local,
            Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Low = local + "Low",
            Temp = Path.Combine(local, "Temp"), // not what TEMP says: that could be any folder
            Bin = true
        };
    }
}

// Which folders are caches, and whose. Only rules, so each one can be tested.
static class CleanRules
{
    // apps make these again by themselves, and never keep anything of the user in them
    static readonly HashSet<string> caches = Set("Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GraphiteDawnCache", "GrShaderCache", "ShaderCache", "CachedData", "CachedExtensionVSIXs", "cache2", "startupCache");
    // not worth a look, or looked at in a way of their own
    static readonly HashSet<string> never = Set("node_modules", "IndexedDB", "Local Storage", "Session Storage", "Service Worker", "Extensions", "blob_storage", "File System", "databases");
    static readonly string[] whole = { @"npm-cache\_cacache", @"pip\cache", @"NuGet\v3-cache", @"Yarn\Cache" }; // copies of downloads, below Local
    static readonly HashSet<string> notHere = Set("Temp", "Programs", "D3DSCache", "NVIDIA", "AMD", "Intel", "CrashDumps", @"Microsoft\Windows", @"Microsoft\WindowsApps");
    static readonly HashSet<string> makers = Set("Microsoft", "Google", "Mozilla", "BraveSoftware", "Opera Software", "Packages", "Adobe", "JetBrains", "Yandex");
    static readonly Dictionary<string, string> browsers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { @"Google\Chrome", "Chrome" }, { @"Google\Chrome Beta", "Chrome Beta" }, { @"Microsoft\Edge", "Edge" }, { @"Mozilla\Firefox", "Firefox" }, { @"BraveSoftware\Brave-Browser", "Brave" },
        { "Vivaldi", "Vivaldi" }, { "Chromium", "Chromium" }, { @"Opera Software\Opera Stable", "Opera" }, { @"Opera Software\Opera GX Stable", "Opera GX" }, { @"Yandex\YandexBrowser", "Yandex" }
    };

    static HashSet<string> Set(params string[] names) { return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase); }

    public static bool Skips(string relative, string name) { return never.Contains(name) || notHere.Contains(relative); }

    // "holds": whether something of this name lies directly in the folder
    public static bool IsCache(string relative, string name, Func<string, bool> holds)
    {
        if (caches.Contains(name)) return true;
        foreach (string path in whole) if (path.Equals(relative, StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("INetCache", StringComparison.OrdinalIgnoreCase)) return relative.StartsWith(@"Packages\", StringComparison.OrdinalIgnoreCase);
        // any app may call a folder "Cache" and keep things in it that cannot be had again
        return name.Equals("Cache", StringComparison.OrdinalIgnoreCase) && (holds("Cache_Data") || holds("index") && holds("data_0"));
    }

    // "Google\Chrome\User Data\Default\Cache" -> "Google\Chrome"
    public static string App(string relative)
    {
        string[] parts = relative.Split('\\');
        return parts.Length > 1 && makers.Contains(parts[0]) ? parts[0] + "\\" + parts[1] : parts[0];
    }

    // How many folders deep it looks. Caches lie near the top of what an app keeps; the folder of a maker is one step more, and
    // Store apps have some of Windows around them.
    public static int Deepest(string relative) { return makers.Contains(relative.Split('\\')[0]) ? 8 : 6; }

    public static bool IsGuard(string app, List<string> guards)
    {
        foreach (string maker in guards) if (maker.Length > 3 && app.IndexOf(maker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    public static bool IsBrowser(string app) { return browsers.ContainsKey(app); }

    public static string Title(string app)
    {
        string name;
        if (browsers.TryGetValue(app, out name)) return name;
        name = app.Substring(app.LastIndexOf('\\') + 1);
        if (app.StartsWith(@"Packages\", StringComparison.OrdinalIgnoreCase)) // "5319275A.WhatsAppDesktop_cv1g1gvanyjgm"
        {
            int end = name.IndexOf('_');
            if (end > 0) name = name.Substring(0, end);
            name = name.Substring(name.LastIndexOf('.') + 1);
        }
        string[] steps = name.Split('.');
        if (steps.Length > 2 && steps[0].Length <= 3) name = steps[1]; // "com.maker.app", the way some name their folders
        if (name.Length > 7 && name.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 7).TrimEnd();
        if (name.EndsWith("-cache", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 6);
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name.Substring(1) : app;
    }

    // "Discord, Notion and 12 more"
    public static string Names(List<string> names, int most)
    {
        if (names.Count == 0) return "";
        if (names.Count == 1) return names[0];
        if (names.Count <= most) return string.Join(", ", names.GetRange(0, names.Count - 1).ToArray()) + " and " + names[names.Count - 1];
        return string.Join(", ", names.GetRange(0, most).ToArray()) + " and " + (names.Count - most) + " more";
    }

    public static string Size(long bytes) { return bytes <= 0 ? "0 MB" : bytes < 1048576 ? "under 1 MB" : BoostRules.Size(bytes / 1048576.0); }
}

sealed class Cleanup
{
    public const int Apps = 0, Browsers = 1, Temporary = 2, Windows = 3, Bin = 4, Kinds = 5;
    public const int Nothing = 0, Looking = 1, Found = 2, Cleaning = 3, Done = 4;
    static readonly TimeSpan rest = TimeSpan.FromHours(24);

    // Read by hand from what Windows gives (WIN32_FIND_DATA). There are hundreds of thousands, and .NET would make two strings of each.
    struct Entry
    {
        public string Name;
        public uint Attributes;
        public long Size, Touched; // when it was made or changed, whichever is later, in the time of Windows
        public bool IsFolder { get { return (Attributes & 0x10) != 0; } }
        public bool IsLink { get { return (Attributes & 0x400) != 0; } } // it leads to another place
        public Entry(IntPtr data)
        {
            Attributes = (uint)Marshal.ReadInt32(data);
            Touched = Math.Max(Marshal.ReadInt64(data, 4), Marshal.ReadInt64(data, 20));
            Size = (long)(uint)Marshal.ReadInt32(data, 28) << 32 | (uint)Marshal.ReadInt32(data, 32);
            Name = null;
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Size; public long Bytes, Count; }

    // by hand, because .NET stops at paths of 260 letters, and caches have longer ones
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFileEx(string path, int level, IntPtr data, int search, IntPtr filter, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool FindNextFile(IntPtr handle, IntPtr data);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetFileAttributes(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string path, uint access, int share, IntPtr security, int creation, int flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool DeleteFile(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool RemoveDirectory(string path);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr thread, int priority);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref BinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr owner, string root, int flags);

    sealed class Part // one folder that is emptied, or, in Temp, one entry that goes as a whole
    {
        public int Kind;
        public string Folder, App, Pattern = "*";
        public bool IsEntry, IsFile;
        public long Size;
    }

    readonly CleanPlaces places;
    readonly long[] sizes = new long[Kinds];
    readonly bool[] picked = { true, true, true, true, false };
    List<Part> parts = new List<Part>();
    HashSet<string> open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    long freed, openSize;
    int left;
    volatile int stage;
    volatile bool stop;
    int started;

    public Cleanup(CleanPlaces where) { places = where; }

    public int Stage { get { return stage; } }
    public bool Working { get { return stage == Looking || stage == Cleaning; } }
    public bool Failed { get; private set; } // it could not go on
    public DateTime Finished { get; private set; }
    public long Of(int kind) { return Interlocked.Read(ref sizes[kind]); }
    public long All { get { long sum = 0; for (int i = 0; i < Kinds; i++) sum += Of(i); return sum; } }
    public long Chosen { get { long sum = 0; for (int i = 0; i < Kinds; i++) if (picked[i]) sum += Of(i); return sum; } }
    public bool Picked(int kind) { return picked[kind]; }
    public void Pick(int kind) { if (stage == Found) picked[kind] = !picked[kind]; }
    public long Freed { get { return Interlocked.Read(ref freed); } } // the size of the files that are gone
    public int Left { get { return left; } }                          // files that did not go
    public long BinCount { get; private set; }
    public long OpenSize { get { return openSize; } }                 // of the apps that are running
    // the names, the largest first; ready when it has finished looking
    public readonly List<string>[] Names = { new List<string>(), new List<string>() };
    public readonly List<string> OpenNames = new List<string>();

    public void Look() { if (!Working) Begin(Looking, LookNow); }
    // Not in the first moment: whoever presses Stop just as the look ends would press this instead.
    public bool Ready { get { return stage == Found && Chosen > 0 && DateTime.UtcNow - Finished > TimeSpan.FromSeconds(1); } }
    public bool Settled { get { return unchecked(Environment.TickCount - started) > 600; } } // a double click on Scan or Clean must not stop it at once
    public bool Stopped { get { return stop; } }
    public void Clean() { if (Ready) Begin(Cleaning, CleanNow); }
    public void Forget() { if (!Working) stage = Nothing; }
    public void Stop() { stop = true; }

    void Begin(int next, Action work)
    {
        stop = Failed = false;
        started = Environment.TickCount;
        stage = next;
        var thread = new Thread(delegate()
        {
            SetThreadPriority(GetCurrentThread(), next == Looking ? -2 : -1); // it gives way to everything else; somebody waits for the cleaning
            try { work(); }
            catch (Exception e) { Log.Write(e); Failed = true; stage = Nothing; }
        }) { IsBackground = true };
        thread.Start();
    }

    // ---- looking ----

    internal void LookNow()
    {
        stage = Looking;
        var now = new List<Part>();
        open.Clear();
        locks.Clear();
        openSize = freed = left = 0;
        for (int i = 0; i < Kinds; i++) sizes[i] = 0;
        picked[Bin] = false; // what cannot be brought back is chosen anew each time
        BinCount = 0;
        if (places.Bin)
        {
            var info = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) };
            if (SHQueryRecycleBin(null, ref info) == 0) { sizes[Bin] = info.Bytes; BinCount = info.Count; }
        }
        LookForWindows(now);
        LookInTemp(now);
        Search(places.Local, "", 0, now);
        Search(places.Roaming, "", 0, now);
        // An app is open when one of its caches is in use. Then all of them stay: with half a cache it could stumble.
        foreach (var p in now) if (p.App != null && !open.Contains(p.App) && InUse(p.Folder)) open.Add(p.App);
        var perApp = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in now)
        {
            if (stop) { stage = Nothing; return; }
            if (p.App == null) continue;
            p.Size = Measure(p.Folder, p.Pattern);
            long before;
            perApp.TryGetValue(p.App, out before);
            perApp[p.App] = before + p.Size;
            if (!open.Contains(p.App)) Interlocked.Add(ref sizes[p.Kind], p.Size);
        }
        foreach (var names in Names) names.Clear();
        OpenNames.Clear();
        var apps = new List<string>(perApp.Keys);
        apps.Sort((a, b) => perApp[b].CompareTo(perApp[a]));
        foreach (string app in apps)
        {
            if (perApp[app] < 1048576) continue; // not worth a word
            string title = CleanRules.Title(app);
            var list = open.Contains(app) ? OpenNames : Names[CleanRules.IsBrowser(app) ? Browsers : Apps];
            if (!list.Contains(title)) list.Add(title);
            if (open.Contains(app)) openSize += perApp[app];
        }
        parts = now;
        Finished = DateTime.UtcNow;
        stage = stop ? Nothing : Found;
    }

    void Search(string folder, string relative, int depth, List<Part> into)
    {
        if (folder == null || depth >= CleanRules.Deepest(relative) || stop) return;
        foreach (var e in List(folder, "*", true))
        {
            if (e.IsLink) continue;
            string path = folder + "\\" + e.Name, inside = relative.Length == 0 ? e.Name : relative + "\\" + e.Name;
            if (CleanRules.Skips(inside, e.Name)) continue;
            if (!CleanRules.IsCache(inside, e.Name, name => GetFileAttributes(Long(path + "\\" + name)) != -1)) { Search(path, inside, depth + 1, into); continue; }
            string app = CleanRules.App(inside);
            if (CleanRules.IsGuard(app, places.Guards)) continue;
            into.Add(new Part { Kind = CleanRules.IsBrowser(app) ? Browsers : Apps, Folder = path, App = app });
        }
    }

    void LookForWindows(List<Part> into)
    {
        foreach (string name in new[] { "D3DSCache", @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"AMD\DxCache", @"AMD\DxcCache", @"AMD\GLCache", @"AMD\VkCache", @"Microsoft\Windows\INetCache\IE", @"Microsoft\Windows\WER\ReportArchive", @"Microsoft\Windows\WER\ReportQueue", "CrashDumps" })
            Add(into, places.Local, name, "*");
        Add(into, places.Local, @"Microsoft\Windows\Explorer", "thumbcache_*.db");
        Add(into, places.Low, @"NVIDIA\PerDriverVersion\DXCache", "*");
        Add(into, places.Low, @"Intel\ShaderCache", "*");
    }

    void Add(List<Part> into, string root, string relative, string pattern)
    {
        if (root == null || stop) return;
        string path = root;
        foreach (string step in relative.Split('\\')) // each step has to be a folder of its own, not a link to elsewhere
        {
            path += "\\" + step;
            int kind = GetFileAttributes(Long(path));
            if (kind == -1 || (kind & 0x10) == 0 || (kind & 0x400) != 0) return;
        }
        var part = new Part { Kind = Windows, Folder = path, Pattern = pattern };
        part.Size = MeasureFree(path, pattern);
        into.Add(part);
        Interlocked.Add(ref sizes[Windows], part.Size);
    }

    // For the cleaning that runs by itself: only what is in Temp, by the same rules, and only once "atLeast" bytes of it can go.
    internal bool CleanTemp(long atLeast)
    {
        stage = Looking;
        var now = new List<Part>();
        freed = left = 0;
        for (int i = 0; i < Kinds; i++) sizes[i] = 0;
        BinCount = 0;
        open.Clear();
        LookInTemp(now);
        if (stop || sizes[Temporary] < atLeast) { stage = Nothing; return false; }
        parts = now;
        CleanNow();
        return true;
    }

    void LookInTemp(List<Part> into)
    {
        if (places.Temp == null) return;
        foreach (var e in List(places.Temp, "*"))
        {
            if (stop) return;
            if (e.IsLink || CleanRules.IsGuard(e.Name, places.Guards)) continue;
            var part = new Part { Kind = Temporary, Folder = places.Temp + "\\" + e.Name, IsEntry = true, IsFile = !e.IsFolder };
            if (!Rests(part.Folder, e, ref part.Size)) continue;
            into.Add(part);
            Interlocked.Add(ref sizes[Temporary], part.Size);
        }
    }

    // nothing in it was changed for a day, and nothing is in use
    bool Rests(string path, Entry e, ref long size)
    {
        if (e.IsLink || places.Now().ToFileTimeUtc() - e.Touched < rest.Ticks) return false;
        if (!e.IsFolder) { size += e.Size; return !Held(path); }
        foreach (var inner in List(path, "*")) if (stop || !Rests(path + "\\" + inner.Name, inner, ref size)) return false;
        return true;
    }

    long Measure(string folder, string pattern)
    {
        long sum = 0;
        foreach (var e in List(folder, pattern, true, delegate(long size) { sum += size; }))
        {
            if (stop) break;
            if (!e.IsLink) sum += Measure(folder + "\\" + e.Name, "*");
        }
        return sum;
    }

    // only what is not in use: Windows itself keeps some of these open all the time
    long MeasureFree(string folder, string pattern)
    {
        long sum = 0;
        foreach (var e in List(folder, pattern))
        {
            if (stop) break;
            if (e.IsLink) continue;
            string path = folder + "\\" + e.Name;
            if (e.IsFolder) sum += MeasureFree(path, "*"); else if (!Held(path)) sum += e.Size;
        }
        return sum;
    }

    // ---- is it in use? ----

    readonly Dictionary<string, bool> locks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // of folders above caches, asked once

    bool HasLock(string folder)
    {
        bool held;
        if (locks.TryGetValue(folder, out held)) return held;
        foreach (string name in new[] { "lockfile", "parent.lock", "code.lock" }) held |= Held(folder + "\\" + name);
        return locks[folder] = held;
    }

    bool InUse(string cache)
    {
        foreach (string name in new[] { "index", "data_0", "data_1", "sqldb0", @"Cache_Data\index", @"Cache_Data\data_0", @"Cache_Data\data_1", @"Cache_Data\sqldb0" })
            if (Held(cache + "\\" + name)) return true;
        // browsers, and most apps made like one, hold a file open beside or above their caches as long as they run
        string at = cache;
        for (int up = 0; up < 5; up++)
        {
            at = Path.GetDirectoryName(at);
            if (at == null || at.Length < 4) break;
            if (HasLock(at)) return true;
        }
        int local = cache.IndexOf(@"\Local\Mozilla\Firefox\Profiles\", StringComparison.OrdinalIgnoreCase); // its lock lies in Roaming
        return local > 0 && HasLock(cache.Substring(0, local) + @"\Roaming\" + Path.GetDirectoryName(cache.Substring(local + 7)));
    }

    // Nobody else has it open, and this user may delete it. It is opened for a moment and not read. A missing one is not held.
    static bool Held(string file)
    {
        IntPtr handle = CreateFile(Long(file), 0x10000, 0, IntPtr.Zero, 3, 0x200000, IntPtr.Zero); // DELETE, alone, the link itself
        if (handle != (IntPtr)(-1)) { CloseHandle(handle); return false; }
        int error = Marshal.GetLastWin32Error();
        return error != 2 && error != 3;
    }

    // ---- cleaning ----

    internal void CleanNow()
    {
        stage = Cleaning;
        freed = left = 0;
        locks.Clear();
        var openNow = new HashSet<string>(open, StringComparer.OrdinalIgnoreCase); // and those that were started since
        foreach (var p in parts) if (p.App != null && !openNow.Contains(p.App) && InUse(p.Folder)) openNow.Add(p.App);
        StartHelpers();
        try
        {
            foreach (var p in parts)
            {
                if (stop || fault != null) break;
                if (!picked[p.Kind] || p.App != null && openNow.Contains(p.App)) continue;
                if (!p.IsEntry) { Empty(p.Folder, p.Pattern, null, true); continue; }
                // it is looked at again: something may have begun to use it
                foreach (var e in List(places.Temp, Path.GetFileName(p.Folder)))
                {
                    long size = 0;
                    if (!Rests(p.Folder, e, ref size)) continue;
                    if (e.IsFolder) Empty(p.Folder, "*", null, false); else Delete(p.Folder, size);
                }
            }
        }
        finally { EndHelpers(); }
        if (fault != null) throw new InvalidOperationException(fault.Message, fault);
        if (places.Bin && picked[Bin] && !stop && BinCount > 0)
        {
            long before = sizes[Bin];
            if (SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0) Interlocked.Add(ref freed, before); // no question, window or sound: it was asked here
            else left += (int)Math.Min(int.MaxValue, BinCount);
        }
        parts = new List<Part>();
        Finished = DateTime.UtcNow;
        stage = Done;
    }

    // Windows takes its time for each file, however small, and does several at once. So this thread goes through the folders and
    // hands out what is in them, some files at a time, and a few others delete.
    const int Handful = 32, Waiting = 64; // files in one piece of work, and pieces that may wait
    sealed class Folder
    {
        public string Path;
        public Folder Above;
        public bool Stays;
        public int Open = 1; // what is not finished in it: itself being read, its pieces of work and its folders
    }
    struct Work { public Folder In; public List<Entry> Files; }

    readonly Queue<Work> work = new Queue<Work>();
    readonly List<Thread> helpers = new List<Thread>();
    bool noMore;
    volatile Exception fault;

    void StartHelpers()
    {
        noMore = false;
        fault = null;
        for (int i = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)); i > 0; i--) // more are not faster
        {
            var helper = new Thread(delegate()
            {
                SetThreadPriority(GetCurrentThread(), -1);
                for (Work w; Take(out w); ) Do(w);
            }, 256 * 1024) { IsBackground = true };
            helpers.Add(helper);
            helper.Start();
        }
    }

    void EndHelpers()
    {
        lock (work) { noMore = true; Monitor.PulseAll(work); }
        foreach (var helper in helpers) helper.Join();
        helpers.Clear();
        work.Clear();
    }

    bool Take(out Work w)
    {
        lock (work)
        {
            while (work.Count == 0 && !noMore) Monitor.Wait(work);
            bool any = work.Count > 0;
            w = any ? work.Dequeue() : new Work();
            if (any) Monitor.PulseAll(work);
            return any;
        }
    }

    void Hand(Work w)
    {
        Interlocked.Increment(ref w.In.Open);
        lock (work)
        {
            while (work.Count >= Waiting) Monitor.Wait(work);
            work.Enqueue(w);
            Monitor.PulseAll(work);
        }
    }

    void Do(Work w)
    {
        try
        {
            foreach (var e in w.Files)
            {
                if (stop || fault != null) return; // its folder stays then
                Delete(w.In.Path + "\\" + e.Name, e.Size);
            }
            Finish(w.In);
        }
        catch (Exception e) { fault = e; } // the thread that handed it out says so
    }

    // whoever finishes the last thing in a folder removes it, and that may be the last thing in the one above
    void Finish(Folder f)
    {
        for (; f != null && Interlocked.Decrement(ref f.Open) == 0; f = f.Above)
            if (!f.Stays) RemoveDirectory(Long(f.Path)); // only works when nothing is left in it
    }

    void Empty(string path, string pattern, Folder above, bool stays)
    {
        var folder = new Folder { Path = path, Above = above, Stays = stays };
        if (above != null) Interlocked.Increment(ref above.Open);
        var files = new List<Entry>();
        foreach (var e in List(path, pattern))
        {
            if (stop || fault != null) return;
            if (e.IsLink) continue;
            if (e.IsFolder) { Empty(path + "\\" + e.Name, "*", folder, false); continue; }
            files.Add(e);
            if (files.Count < Handful) continue;
            Hand(new Work { In = folder, Files = files });
            files = new List<Entry>();
        }
        if (files.Count > 0) Hand(new Work { In = folder, Files = files });
        Finish(folder);
    }

    void Delete(string file, long size)
    {
        if (!Mine(file)) throw new InvalidOperationException("not a place to clean: " + file); // whatever goes wrong before, nothing outside goes
        if (DeleteFile(Long(file))) Interlocked.Add(ref freed, size); else Interlocked.Increment(ref left);
    }

    bool Mine(string file)
    {
        foreach (string root in new[] { places.Local, places.Roaming, places.Low, places.Temp }) if (root != null && BoostRules.Inside(file, root)) return true;
        return false;
    }

    // ---- files ----

    static string Long(string path) { return @"\\?\" + path; }

    // "onlyFolders": files are left out, and "size" hears how large each of them is
    static List<Entry> List(string folder, string pattern, bool onlyFolders = false, Action<long> size = null)
    {
        var list = new List<Entry>();
        IntPtr data = Marshal.AllocHGlobal(592);
        try
        {
            IntPtr handle = FindFirstFileEx(Long(folder) + "\\" + pattern, 1, data, 0, IntPtr.Zero, 2); // without short names, many at a time
            if (handle == (IntPtr)(-1)) return list; // gone, or not for this user
            try
            {
                do
                {
                    var e = new Entry(data);
                    if (onlyFolders && !e.IsFolder) { if (size != null && !e.IsLink) size(e.Size); continue; }
                    e.Name = Marshal.PtrToStringUni(new IntPtr(data.ToInt64() + 44));
                    if (e.Name != "." && e.Name != "..") list.Add(e);
                }
                while (FindNextFile(handle, data));
            }
            finally { FindClose(handle); }
        }
        finally { Marshal.FreeHGlobal(data); }
        return list;
    }
}
