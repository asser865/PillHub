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

    public static void Merge(Dictionary<string, long[]> into, Dictionary<string, long[]> more)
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
