// Which apps use the most processor, memory or graphics. It reads the same counters of Windows as the performance tools
// that come with it, for all programs in one question, and only while a list is open.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

// one program that runs, as the counters know it
struct Running
{
    public string Name; // the name of its file without ".exe"
    public int Id;
    public double Value;
}

// one app in the list: all programs that run from the same file
sealed class AppLoad
{
    public string Name;           // of the file
    public int Id;                // of the program that uses the most, to find the file
    public double Value, Weight;  // percent, or bytes; the weight keeps the order from jumping about
    public string Title;
    public Bitmap Icon;
    public string Glyph;
}

sealed class AppLoads : IDisposable
{
    public const int Processor = 0, Memory = 1, Graphics = 2, Shown = 5;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string name, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref int size, out int count, IntPtr buffer);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int rights, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

    const uint Whole = 0x400, Fraction = 0x200, NotCapped = 0x8000; // PDH_FMT_LARGE, _DOUBLE, _NOCAP100

    public readonly int Kind;
    public List<AppLoad> Top;   // null until there is a reading
    public int Others;          // how many more apps there are
    public bool Failed;         // Windows does not answer
    IntPtr query, ids, values, buffer;
    int size;
    Dictionary<string, double> weights = new Dictionary<string, double>();

    public AppLoads(int kind)
    {
        Kind = kind;
        string what = kind == Processor ? @"\Process(*)\% Processor Time" : kind == Memory ? @"\Process(*)\Working Set - Private" : @"\GPU Engine(*)\Utilization Percentage";
        if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0 || PdhAddEnglishCounter(query, @"\Process(*)\ID Process", IntPtr.Zero, out ids) != 0
            || PdhAddEnglishCounter(query, what, IntPtr.Zero, out values) != 0) { Failed = true; Dispose(); return; }
        PdhCollectQueryData(query); // a percentage needs a first look to compare with
        if (kind == Memory) Read();
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        query = buffer = IntPtr.Zero;
        size = 0;
    }

    public void Read()
    {
        if (query == IntPtr.Zero) return;
        List<Running> running = null, uses = null;
        if (PdhCollectQueryData(query) == 0)
        {
            running = Ask(ids, Whole);
            uses = running == null ? null : Ask(values, Kind == Memory ? Whole : Fraction | NotCapped);
        }
        List<AppLoad> all = uses == null ? null : Kind == Graphics ? ByEngine(running, uses) : ByName(running, uses, Kind == Processor ? Environment.ProcessorCount : 1);
        Failed = all == null;
        if (all == null) { Top = null; return; } // nothing rather than something old
        Rank(all);
        Others = Math.Max(0, all.Count - Shown);
        Top = all.GetRange(0, Math.Min(Shown, all.Count));
        foreach (var app in Top)
        {
            if (Kind == Processor) app.Value = Math.Min(100, app.Value); // on a very busy PC the counter of Windows can say a little more
            Describe(app);
        }
    }

    // everything a counter knows: the name of each of its parts, and the value; null when Windows does not say
    List<Running> Ask(IntPtr counter, uint format)
    {
        int count = 0;
        for (int tries = 0; ; tries++)
        {
            int needed = size;
            uint code = PdhGetFormattedCounterArray(counter, format, ref needed, out count, buffer);
            if (code == 0) break;
            if (code != 0x800007d2 || needed <= 0 || needed > 16777216 || tries == 2) return null; // PDH_MORE_DATA
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            size = needed + 16384;
            buffer = Marshal.AllocHGlobal(size);
        }
        var all = new List<Running>(count);
        for (int i = 0; i < count; i++)
        {
            IntPtr at = IntPtr.Add(buffer, 24 * i); // PDH_FMT_COUNTERVALUE_ITEM on 64 bits
            long raw = Marshal.ReadInt64(at, 16);
            bool good = (uint)Marshal.ReadInt32(at, 8) <= 1;
            all.Add(new Running { Name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(at)) ?? "", Id = (format & Whole) != 0 && good && raw >= 0 && raw <= int.MaxValue ? (int)raw : 0,
                Value = !good ? 0 : (format & Whole) != 0 ? raw : BitConverter.Int64BitsToDouble(raw) });
        }
        return all;
    }

    // ---- from programs to apps; only arithmetic, so it can be tested ----

    // Both lists come from one look and have the same order. When they do not, no value may be given to the wrong app.
    public static List<AppLoad> ByName(List<Running> running, List<Running> uses, double share)
    {
        if (running.Count != uses.Count) return null;
        var apps = new Dictionary<string, AppLoad>(StringComparer.OrdinalIgnoreCase);
        var most = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < uses.Count; i++)
        {
            if (running[i].Name != uses[i].Name) return null;
            string name = Plain(uses[i].Name);
            if (name == "_Total" || name == "Idle") continue;
            AppLoad app;
            if (!apps.TryGetValue(name, out app)) { apps[name] = app = new AppLoad { Name = name }; most[name] = -1; }
            double value = uses[i].Value / share;
            app.Value += value;
            if (value > most[name]) { most[name] = value; app.Id = (int)running[i].Value; }
        }
        return new List<AppLoad>(apps.Values);
    }

    // Graphics: "pid_1234_luid_0x0_0x1_phys_0_eng_3_engtype_3D". A card has several parts that work side by side; as for
    // the whole PC, the busiest one counts.
    public static List<AppLoad> ByEngine(List<Running> running, List<Running> uses)
    {
        var names = new Dictionary<int, string>();
        foreach (var r in running) names[(int)r.Value] = Plain(r.Name);
        var apps = new Dictionary<string, AppLoad>(StringComparer.OrdinalIgnoreCase);
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in uses)
        {
            int id, cut = u.Name.IndexOf("_luid_", StringComparison.Ordinal);
            if (!(u.Value > 0) || cut < 5 || !u.Name.StartsWith("pid_", StringComparison.Ordinal) || !int.TryParse(u.Name.Substring(4, cut - 4), NumberStyles.None, CultureInfo.InvariantCulture, out id)) continue;
            string name;
            if (!names.TryGetValue(id, out name)) continue; // it has just ended
            string key = name + "|" + Plain(u.Name.Substring(cut));
            double sum;
            engines.TryGetValue(key, out sum);
            engines[key] = sum += u.Value;
            AppLoad app;
            if (!apps.TryGetValue(name, out app)) apps[name] = app = new AppLoad { Name = name, Id = id };
            app.Value = Math.Max(app.Value, Math.Min(100, sum));
        }
        return new List<AppLoad>(apps.Values);
    }

    // "chrome#12" -> "chrome"
    static string Plain(string name)
    {
        int at = name.LastIndexOf('#'), n;
        return at > 0 && int.TryParse(name.Substring(at + 1), out n) ? name.Substring(0, at) : name;
    }

    // The one that uses the most is first. Half of the weight is from the time before, so that two that are nearly the
    // same do not change places at every look. The values on screen are always the new ones.
    void Rank(List<AppLoad> all)
    {
        double least = Kind == Memory ? 1 << 20 : 0.05; // less than this would be written as nothing
        all.RemoveAll(delegate(AppLoad a) { return a.Value < least; });
        var now = new Dictionary<string, double>();
        foreach (var a in all)
        {
            double before;
            a.Weight = weights.TryGetValue(a.Name, out before) ? (a.Value + before) / 2 : a.Value;
            now[a.Name] = a.Weight;
        }
        weights = now;
        all.Sort(delegate(AppLoad a, AppLoad b) { int c = b.Weight.CompareTo(a.Weight); return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name); });
    }

    public static string Say(int kind, double value)
    {
        if (kind != Memory) return value.ToString(value < 9.95 ? "0.0" : "0") + "%";
        double mb = value / 1048576;
        return mb < 1000 ? mb.ToString("0") + " MB" : (mb / 1024).ToString("0.0") + " GB";
    }

    // ---- names and pictures ----

    static readonly Dictionary<string, AppLoad> described = new Dictionary<string, AppLoad>(StringComparer.OrdinalIgnoreCase);

    static void Describe(AppLoad app)
    {
        AppLoad known;
        if (!described.TryGetValue(app.Name, out known))
        {
            known = new AppLoad { Title = app.Name };
            switch (app.Name)
            {
                case "System": known.Title = "Windows"; known.Glyph = "\uE770"; break;
                case "Memory Compression": known.Title = "Compressed memory of Windows"; known.Glyph = "\uE770"; break;
                case "svchost": known.Title = "Services of Windows"; known.Glyph = "\uE895"; break;
                default:
                    string path = PathOf(app.Id);
                    if (path != null)
                    {
                        var info = AppInfo.OfFile(path);
                        known.Title = info.Name;
                        known.Icon = info.Icon;
                        known.Glyph = info.Glyph;
                    }
                    break;
            }
            described[app.Name] = known;
        }
        app.Title = known.Title;
        app.Icon = known.Icon;
        app.Glyph = known.Glyph;
    }

    // Windows tells it for the programs of this user; for others there is only the name
    public static string PathOf(int id)
    {
        IntPtr process = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }
}
