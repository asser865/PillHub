// Data limits: one for all apps together, in limit.txt as before, and one for each app, in app-limits.txt. Each counts by the
// day, the week or the month. A card says when one is passed, once for each of those.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Windows.Networking.Connectivity;

enum Period { Day, Week, Month }

// How long a limit counts for, and where that stretch begins.
static class Periods
{
    public static readonly string[] Words = { "day", "week", "month" }; // as the files have them
    public static readonly string[] Names = { "Daily", "Weekly", "Monthly" };
    static readonly string[] these = { "today", "this week", "this month" };

    // where Windows says a week starts
    public static DayOfWeek WeekStarts = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    public static Period Read(string word)
    {
        int at = Array.IndexOf(Words, (word ?? "").Trim().ToLowerInvariant());
        return at < 0 ? Period.Month : (Period)at;
    }

    public static DateTime First(Period period, DateTime today)
    {
        if (period == Period.Day) return today.Date;
        if (period == Period.Week) return today.Date.AddDays(-((7 + (int)today.DayOfWeek - (int)WeekStarts) % 7));
        return new DateTime(today.Year, today.Month, 1);
    }

    // one name for each stretch: a card comes once for each
    public static string Key(Period period, DateTime today)
    {
        var first = First(period, today);
        return period == Period.Month ? first.ToString("yyyy-MM", Store.En) : (period == Period.Week ? "w" : "") + first.ToString("yyyy-MM-dd", Store.En);
    }

    public static string This(Period period) { return these[(int)period]; }
}

sealed class AppLimit
{
    public int Megabytes;
    public Period Period;
}

static class Limits
{
    public const long GB = 1024L * 1024 * 1024;
    public const int Most = 100000; // GB

    public static string AppsFile { get { return Path.Combine(Store.Folder, "app-limits.txt"); } }
    public static string ToldFile { get { return Path.Combine(Store.Folder, "limit-alerts.txt"); } }
    public static string PeriodFile { get { return Path.Combine(Store.Folder, "limit-period.txt"); } } // of the limit for all apps

    public static Period AllPeriod()
    {
        try { return Periods.Read(File.Exists(PeriodFile) ? SafeFile.ReadText(PeriodFile) : null); }
        catch (IOException e) { Store.Log(e); return Period.Month; }
        catch (UnauthorizedAccessException e) { Store.Log(e); return Period.Month; }
    }

    public static void SetAllPeriod(Period period)
    {
        try { SafeFile.Write(PeriodFile, new[] { Periods.Words[(int)period] }); }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
    }

    // the app -> its limit, from "name<tab>MB" lines, with "<tab>day" or "<tab>week" after those that are not by the month
    public static SortedDictionary<string, AppLimit> Apps()
    {
        try { return Read(); }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
        return new SortedDictionary<string, AppLimit>(StringComparer.OrdinalIgnoreCase);
    }

    public static SortedDictionary<string, AppLimit> Read()
    {
        var found = new SortedDictionary<string, AppLimit>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(AppsFile)) return found;
        using (var lines = new StringReader(SafeFile.ReadText(AppsFile)))
            for (string line; (line = lines.ReadLine()) != null; )
            {
                var period = Period.Month;
                int tab = line.LastIndexOf('\t'), mb;
                if (tab > 0 && Array.IndexOf(Periods.Words, line.Substring(tab + 1)) >= 0)
                {
                    period = Periods.Read(line.Substring(tab + 1));
                    line = line.Substring(0, tab);
                    tab = line.LastIndexOf('\t');
                }
                if (tab > 0 && int.TryParse(line.Substring(tab + 1), NumberStyles.None, Store.En, out mb) && mb > 0)
                    found[line.Substring(0, tab)] = new AppLimit { Megabytes = mb, Period = period };
            }
        return found;
    }

    // 0 takes the limit of an app away. False when that could not be saved, and then all stays as it was.
    public static bool SetApp(string app, int mb, Period period = Period.Month)
    {
        try
        {
            SafeFile.Edit(AppsFile, delegate
            {
                var all = Read();
                if (mb > 0) all[app] = new AppLimit { Megabytes = mb, Period = period }; else all.Remove(app);
                var lines = new List<string>();
                foreach (var pair in all)
                    lines.Add(pair.Key + "\t" + pair.Value.Megabytes.ToString(Store.En) + (pair.Value.Period == Period.Month ? "" : "\t" + Periods.Words[(int)pair.Value.Period]));
                SafeFile.Write(AppsFile, lines);
            });
            return true;
        }
        catch (IOException e) { Store.Log(e); return false; }
        catch (UnauthorizedAccessException e) { Store.Log(e); return false; }
    }

    // What was typed, in GB with a point or a comma, as MB. Empty or 0: no limit. -1: not a number that can be meant.
    public static int Megabytes(string typed)
    {
        string text = typed.Trim().Replace(',', '.');
        if (text.Length == 0) return 0;
        double gb;
        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, Store.En, out gb) || gb > Most) return -1;
        return gb == 0 ? 0 : Math.Max(1, (int)Math.Round(gb * 1024));
    }

    public static string Gigabytes(int mb) { return (mb / 1024.0).ToString("0.###", Store.En); }
}

// What each app has moved since the day, the week or the month began, on every network, as Windows counts it. Each network is a question
// of its own, and Windows takes a good part of a second for each, so a PC that knows many of them waits many seconds. All
// but today on the network in use is therefore asked once, and kept in a file that the pill and its panels both read.
// One thread at a time.
sealed class UseMeter
{
    public sealed class Network
    {
        public string Name;
        public bool InUse;
        public Func<DateTimeOffset, DateTimeOffset, Dictionary<string, long[]>> Ask;
    }

    static readonly TimeSpan Stands = TimeSpan.FromHours(6); // then it is asked again, whatever the file says
    public static string KeptFile(Period period) { return Path.Combine(Store.Folder, Periods.Words[(int)period] + "-apps.txt"); }

    readonly Period period;
    readonly Func<List<Network>> networks;
    readonly Func<DateTime> clock;
    Dictionary<string, long[]> kept;
    DateTime day, asked;
    string network;

    public UseMeter(Period period) : this(period, OfWindows, delegate { return DateTime.Now; }) { }
    public UseMeter(Period period, Func<List<Network>> networks, Func<DateTime> clock) { this.period = period; this.networks = networks; this.clock = clock; }

    public Dictionary<string, long> Read() // by the app's name
    {
        var now = clock();
        var today = now.Date;
        var first = Periods.First(period, today);
        var known = networks();
        var used = known.Find(delegate(Network n) { return n.InUse; });
        string name = used == null ? "" : used.Name;
        if (!Holds(now, name)) Load();
        if (!Holds(now, name))
        {
            var sum = new Dictionary<string, long[]>();
            // a question reaches a minute past its end, so one that ends before today ends a minute before it
            foreach (var one in known)
                if (one.Name != name) DayMeter.Merge(sum, one.Ask(new DateTimeOffset(first), new DateTimeOffset(now)));
                else if (today > first) DayMeter.Merge(sum, one.Ask(new DateTimeOffset(first), new DateTimeOffset(today).AddMinutes(-1)));
            kept = sum;
            day = today;
            asked = now;
            network = name;
            Save();
        }
        var all = new Dictionary<string, long[]>();
        DayMeter.Merge(all, kept);
        if (used != null) DayMeter.Merge(all, used.Ask(new DateTimeOffset(today), new DateTimeOffset(now)));
        var apps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var use in AppList.From(all, null).Apps) apps[use.App.Name] = use.Total;
        return apps;
    }

    bool Holds(DateTime now, string name)
    {
        return kept != null && day == now.Date && network == name && now >= asked && now - asked < Stands;
    }

    // the day, the time of asking and the network then in use, and a line for each app: what Windows calls it, in and out
    void Save()
    {
        var lines = new List<string> { day.ToString("yyyy-MM-dd", Store.En), asked.Ticks.ToString(Store.En), network };
        foreach (var pair in kept) lines.Add(pair.Key + "\t" + pair.Value[0].ToString(Store.En) + "\t" + pair.Value[1].ToString(Store.En));
        try { SafeFile.Write(KeptFile(period), lines); }
        catch (IOException e) { Store.Log(e); } // then it is asked again the next time
        catch (UnauthorizedAccessException e) { Store.Log(e); }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(KeptFile(period))) return;
            var lines = SafeFile.ReadText(KeptFile(period)).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            DateTime on;
            long ticks;
            if (lines.Length < 3 || !DateTime.TryParseExact(lines[0], "yyyy-MM-dd", Store.En, DateTimeStyles.None, out on) || !long.TryParse(lines[1], out ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks) return;
            var sum = new Dictionary<string, long[]>();
            for (int i = 3; i < lines.Length; i++)
            {
                var parts = lines[i].Split('\t');
                long down, up;
                if (parts.Length == 3 && long.TryParse(parts[1], out down) && long.TryParse(parts[2], out up)) sum[parts[0]] = new[] { down, up };
            }
            kept = sum;
            day = on;
            asked = new DateTime(ticks);
            network = lines[2];
        }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
    }

    // kept apart, so that the pill loads this part of Windows only when it asks
    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<Network> OfWindows()
    {
        var used = NetworkInformation.GetInternetConnectionProfile();
        string name = used == null ? null : used.ProfileName;
        var list = new List<Network>();
        foreach (var profile in NetworkInformation.GetConnectionProfiles()) list.Add(Of(profile, profile.ProfileName == name));
        if (used != null && !list.Exists(delegate(Network n) { return n.InUse; })) list.Add(Of(used, true));
        return list;
    }

    static Network Of(ConnectionProfile profile, bool inUse)
    {
        return new Network { Name = profile.ProfileName, InUse = inUse, Ask = delegate(DateTimeOffset from, DateTimeOffset to) { return AppMeter.Ask(profile, from, to); } };
    }
}

// one card to be shown
sealed class LimitNotice
{
    public string Title, Body;
}

// Watches the limits for the pill. Windows is asked about the apps only when a limit could have been reached: after as much
// has moved as the nearest one has left, at most once a minute, and else every half hour while data moves.
sealed class LimitWatch
{
    const double Start = 30, Rest = 60, Seldom = 1800, Again = 600, Look = 10; // seconds
    const long Step = 1 << 20;

    readonly Func<Period, Dictionary<string, long>> count;
    readonly Action<Action> run; // the tests run it at once
    readonly object gate = new object();
    readonly Queue<LimitNotice> notices = new Queue<LimitNotice>();
    readonly HashSet<string> told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    SortedDictionary<string, AppLimit> apps = new SortedDictionary<string, AppLimit>();
    DateTime written = DateTime.MinValue; // of the file with the limits of apps
    DateTime today;
    bool due, busy;
    double nextLook, notBefore = -1, asked;
    long moved, left = long.MaxValue;

    public LimitWatch(Func<Period, Dictionary<string, long>> count, Action<Action> run)
    {
        this.count = count;
        this.run = run;
        try { if (File.Exists(Limits.ToldFile)) foreach (var line in File.ReadAllLines(Limits.ToldFile)) told.Add(line); }
        catch (IOException e) { Store.Log(e); }
        catch (UnauthorizedAccessException e) { Store.Log(e); }
    }

    public LimitNotice Next()
    {
        lock (gate) return notices.Count > 0 ? notices.Dequeue() : null;
    }

    public bool Waiting { get { lock (gate) return notices.Count > 0; } }

    // once a second. "bytes": what moved since the last call. "usage": the pill's own count, day by day.
    public void Tick(double now, DateTime day, long bytes, IDictionary<string, long[]> usage)
    {
        moved += bytes;
        if (notBefore < 0) notBefore = now + Start;
        if (day.Date != today)
        {
            today = day.Date;
            due = true;
            nextLook = now;
        }
        if (now >= nextLook)
        {
            nextLook = now + Look;
            All(usage);
            ReadApps(now);
        }
        if (apps.Count == 0) return;
        bool wanted, sooner;
        lock (gate)
        {
            if (busy) return;
            wanted = due;
            sooner = moved >= Math.Max(left, Step) || now - asked >= Seldom && moved >= Step;
        }
        if (now >= notBefore && (wanted || sooner)) Ask(now);
    }

    // all apps together: from the pill's own count, which costs nothing
    void All(IDictionary<string, long[]> usage)
    {
        int gb = Store.ReadLimit();
        if (gb <= 0) return;
        var period = Limits.AllPeriod();
        string first = Periods.First(period, today).ToString("yyyy-MM-dd", Store.En), last = today.ToString("yyyy-MM-dd", Store.En);
        long used = 0;
        foreach (var pair in usage) // "yyyy-MM-dd|Wi-Fi"
            if (string.CompareOrdinal(pair.Key, first) >= 0 && string.CompareOrdinal(pair.Key, 0, last, 0, last.Length) <= 0) used += pair.Value[0] + pair.Value[1];
        if (used < gb * Limits.GB) return;
        Tell("*", gb, period, today, Periods.Names[(int)period] + " data limit passed", Store.Size(used) + " used " + Periods.This(period) + ", of " + gb + " GB");
    }

    // the panel writes the file, so it is looked at now and then
    void ReadApps(double now)
    {
        DateTime at;
        try { at = File.GetLastWriteTimeUtc(Limits.AppsFile); }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        if (at == written) return;
        try { apps = Limits.Read(); }
        catch (IOException e) { Store.Log(e); return; } // the next look finds it
        catch (UnauthorizedAccessException e) { Store.Log(e); return; }
        if (written != DateTime.MinValue) notBefore = Math.Min(notBefore, now); // a new limit is looked at without a wait
        written = at;
        due = true;
    }

    void Ask(double now)
    {
        var day = today;
        var wanted = new List<KeyValuePair<string, AppLimit>>();
        lock (gate)
            foreach (var pair in apps)
                if (!told.Contains(Key(pair.Key, pair.Value.Megabytes, pair.Value.Period, day))) wanted.Add(pair);
        due = false;
        moved = 0;
        asked = now;
        notBefore = now + Rest;
        if (wanted.Count == 0) return;
        lock (gate) { busy = true; left = long.MaxValue; }
        run(delegate
        {
            try
            {
                var counted = new Dictionary<Period, Dictionary<string, long>>(); // Windows is asked once for each stretch in use
                long nearest = long.MaxValue;
                foreach (var pair in wanted)
                {
                    var period = pair.Value.Period;
                    Dictionary<string, long> used;
                    if (!counted.TryGetValue(period, out used)) counted[period] = used = count(period);
                    long bytes, limit = pair.Value.Megabytes * (Limits.GB / 1024);
                    used.TryGetValue(pair.Key, out bytes);
                    if (bytes < limit) nearest = Math.Min(nearest, limit - bytes);
                    else Tell(pair.Key, pair.Value.Megabytes, period, day, Short(pair.Key) + " passed its data limit", Store.Size(bytes) + " " + Periods.This(period) + ", of " + Limits.Gigabytes(pair.Value.Megabytes) + " GB");
                }
                lock (gate) left = nearest;
            }
            catch (Exception e) // also a Windows that does not know these questions
            {
                Store.Log(e);
                lock (gate) { notBefore = now + Again; due = true; }
            }
            finally { lock (gate) busy = false; }
        });
    }

    // a card is as wide as its words
    static string Short(string app) { return app.Length <= 40 ? app : app.Substring(0, 38).TrimEnd() + "\u2026"; }

    static string Key(string what, int limit, Period period, DateTime day) { return Periods.Key(period, day) + "\t" + what + "\t" + limit.ToString(Store.En); }

    // once for each day, week or month, app and number
    void Tell(string what, int limit, Period period, DateTime day, string title, string body)
    {
        lock (gate)
        {
            if (!told.Add(Key(what, limit, period, day))) return;
            notices.Enqueue(new LimitNotice { Title = title, Body = body });
            // what was said about a stretch that is over is not kept
            var now = new List<string> { Periods.Key(Period.Day, day), Periods.Key(Period.Week, day), Periods.Key(Period.Month, day) };
            var lines = new List<string>();
            foreach (var line in told)
                if (now.Contains(line.Split('\t')[0])) lines.Add(line);
            try { SafeFile.Write(Limits.ToldFile, lines); }
            catch (IOException e) { Store.Log(e); }
            catch (UnauthorizedAccessException e) { Store.Log(e); }
        }
    }
}
