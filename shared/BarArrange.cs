// Where the pills go on a bar. Only arithmetic, no windows, so every case can be tested.
//
// Each pill has a home: the place where its owner put it. This decides where it really lies, given what else is on
// the bar. Every pill works this out for itself from the same facts and so comes to the same answer as the others:
// nobody has to be told, and two pills can never chase each other.
//
//   locked      it lies at its home, whatever happens around it; only fixed parts of the bar are stronger
//   not locked  it keeps its order among the others and makes way for as little as possible, and goes home again
//   never moved it lines up at the end of the bar, beside the clock (or at the start, if it likes that better)
using System;
using System.Collections.Generic;

// a stretch along the bar
struct BarSpan
{
    public int From, To;
    public BarSpan(int from, int to) { From = from; To = to; }
    public int Length { get { return To - From; } }
}

// one pill as the others see it
sealed class BarPill
{
    public IntPtr Window;
    public string Name = "";
    public int Home, Width;
    public bool Auto;      // it was never moved, so it has no home of its own
    public bool AtStart;   // then it would rather be at the start of the bar
    public bool Locked;
    public int X;          // the answer
    public bool Moved;     // a drop gave it another home

    public bool Fixed { get { return Locked && !Auto; } }
}

// what there is on a bar besides the pills
sealed class BarFacts
{
    public int From, To;           // the part of the bar where pills may lie
    public int Gap;                // between any two things
    public List<BarSpan> Taken = new List<BarSpan>(); // never moves aside
    public bool HasApps;           // the list of app buttons, which can be made narrower
    public int AppsFrom, AppsTo;   // where the buttons begin and end now
    public int AppsLeast;          // the room they always keep
}

static class BarArrange
{
    sealed class Stretch
    {
        public int From, To;
        public List<BarPill> Pills = new List<BarPill>();
        public bool Fits(int width, int gap)
        {
            int left = To - From + gap;
            foreach (var p in Pills) left -= p.Width + gap;
            return left >= width + gap;
        }
        public int Nearest(int home, int width) { return Math.Max(From, Math.Min(home, To - width)); }
    }

    // Gives every pill its X. The answer is how far the list of app buttons may reach.
    public static int All(List<BarPill> pills, BarFacts bar) { List<Stretch> free; return All(pills, bar, out free); }

    static int All(List<BarPill> pills, BarFacts bar, out List<Stretch> free)
    {
        pills.Sort(Order);
        PlaceLocked(pills, bar);
        int apps = Packed(pills, bar);
        for (int round = 0; ; round++)
        {
            free = Free(pills, bar, Math.Min(bar.AppsTo, apps));
            BarPill homeless = Spread(pills, bar, free);
            if (homeless == null) break;
            // no room: the apps give some, down to what they need
            int less = Math.Min(bar.AppsTo, apps) - homeless.Width - bar.Gap;
            if (bar.HasApps && round < pills.Count && apps > bar.AppsFrom + bar.AppsLeast) { apps = Math.Max(less, bar.AppsFrom + bar.AppsLeast); continue; }
            foreach (var p in pills) // still none: it lies over something rather than being lost
                if (!p.Fixed && !free.Exists(delegate(Stretch s) { return s.Pills.Contains(p); }))
                    p.X = Math.Max(bar.From, Math.Min(p.Auto ? (p.AtStart ? bar.From : bar.To) : p.Home, bar.To - p.Width));
            break;
        }
        return apps;
    }

    // the same order for everybody
    static int Order(BarPill a, BarPill b)
    {
        int rank = Rank(a).CompareTo(Rank(b));
        if (rank == 0 && !a.Auto) rank = (a.Home * 2 + a.Width).CompareTo(b.Home * 2 + b.Width); // by their middles
        if (rank == 0) rank = string.CompareOrdinal(a.Name, b.Name);
        return rank != 0 ? rank : a.Window.ToInt64().CompareTo(b.Window.ToInt64());
    }

    static int Rank(BarPill p) { return !p.Auto ? 1 : p.AtStart ? 0 : 2; }

    static void PlaceLocked(List<BarPill> pills, BarFacts bar)
    {
        var free = Free(null, bar, bar.AppsFrom + bar.AppsLeast);
        foreach (var p in pills)
        {
            if (!p.Fixed) continue;
            Stretch best = null;
            foreach (var s in free)
                if (s.To - s.From >= p.Width && (best == null || Far(s, p) < Far(best, p))) best = s;
            if (best == null) { p.X = Math.Max(bar.From, Math.Min(p.Home, bar.To - p.Width)); continue; }
            p.X = best.Nearest(p.Home, p.Width);
            Split(free, new BarSpan(p.X, p.X + p.Width), bar.Gap);
        }
    }

    static int Far(Stretch s, BarPill p) { return Math.Abs(s.Nearest(p.Home, p.Width) - p.Home); }

    // How far the apps may come when all pills after them are pushed together as closely as they can be.
    static int Packed(List<BarPill> pills, BarFacts bar)
    {
        int end = bar.To;
        if (!bar.HasApps) return end;
        foreach (var t in bar.Taken) if (t.From >= bar.AppsFrom + bar.AppsLeast) end = Math.Min(end, t.From);
        end -= bar.Gap;
        var after = pills.FindAll(delegate(BarPill p) { return p.Auto ? !p.AtStart || !RoomBefore(p, bar) : (p.Fixed ? p.X : p.Home) >= bar.AppsFrom; });
        if (after.Count == 0) return bar.To; // nothing to protect
        for (int i = after.Count - 1; i >= 0; i--)
            if (after[i].Fixed) end = Math.Min(end, after[i].X - bar.Gap);
            else end -= after[i].Width + bar.Gap;
        return Math.Max(end, bar.AppsFrom + bar.AppsLeast);
    }

    // is there a place between the start of the bar and the apps?
    static bool RoomBefore(BarPill p, BarFacts bar)
    {
        return Free(null, bar, bar.AppsTo).Exists(delegate(Stretch s) { return s.From < bar.AppsFrom && s.To - s.From >= p.Width; });
    }

    // the free stretches of the bar, with a gap at each end; locked pills are not free either
    static List<Stretch> Free(List<BarPill> locked, BarFacts bar, int appsTo)
    {
        var free = new List<Stretch> { new Stretch { From = bar.From + bar.Gap, To = bar.To - bar.Gap } };
        foreach (var t in bar.Taken) Split(free, t, bar.Gap);
        if (bar.HasApps) Split(free, new BarSpan(bar.AppsFrom, Math.Max(appsTo, bar.AppsFrom + bar.AppsLeast)), bar.Gap);
        if (locked != null)
            foreach (var p in locked) if (p.Fixed) Split(free, new BarSpan(p.X, p.X + p.Width), bar.Gap);
        return free;
    }

    static void Split(List<Stretch> free, BarSpan taken, int gap)
    {
        for (int i = free.Count - 1; i >= 0; i--)
        {
            var s = free[i];
            if (taken.To + gap <= s.From || taken.From - gap >= s.To) continue;
            var after = new Stretch { From = taken.To + gap, To = s.To };
            s.To = taken.From - gap;
            if (after.To > after.From) free.Insert(i + 1, after);
            if (s.To <= s.From) free.Remove(s);
        }
    }

    // Shares the loose pills out among the free stretches and lines them up there. The answer is one without room.
    static BarPill Spread(List<BarPill> pills, BarFacts bar, List<Stretch> free)
    {
        foreach (var p in pills) // those with a home choose first
            if (!p.Fixed && !p.Auto && !Assign(p, bar, free)) return p;
        foreach (var p in pills)
            if (!p.Fixed && p.Auto && !Assign(p, bar, free)) return p;
        foreach (var s in free)
        {
            s.Pills.Sort(Order);
            int end = s.From;
            foreach (var p in s.Pills)
            {
                bool start = p.Auto && p.AtStart && s.From < StartPart(bar);
                p.X = Math.Max(end, start ? s.From : p.Auto ? s.To - p.Width : p.Home);
                end = p.X + p.Width + bar.Gap;
            }
            end = s.To;
            for (int i = s.Pills.Count - 1; i >= 0; i--)
            {
                s.Pills[i].X = Math.Min(s.Pills[i].X, end - s.Pills[i].Width);
                end = s.Pills[i].X - bar.Gap;
            }
        }
        return null;
    }

    static int StartPart(BarFacts bar) { return bar.HasApps ? bar.AppsFrom : int.MaxValue; }

    static bool Assign(BarPill p, BarFacts bar, List<Stretch> free)
    {
        Stretch best = null;
        foreach (var s in free)
        {
            if (!s.Fits(p.Width, bar.Gap)) continue;
            if (p.Auto && p.AtStart && s.From < StartPart(bar)) { best = s; break; } // the first one at the start
            if (p.Auto) best = s; // or the last one at the end
            else if (best == null || Far(s, p) < Far(best, p)) best = s;
        }
        if (best == null) return false;
        best.Pills.Add(p);
        return true;
    }

    // The user let go of a pill at this place. It gets the free place nearest to it, or goes between two others, which
    // move apart as little as possible. Homes that change because of it are marked as Moved. Locked pills stay.
    public static void Drop(List<BarPill> pills, BarPill held, int at, BarFacts bar, int snap)
    {
        var others = pills.FindAll(delegate(BarPill p) { return p != held; });
        // taking it away must not move the others: one that was only held in place by it gets a home there
        All(pills, bar);
        var now = Places(others);
        foreach (var p in others) if (p.Locked && p.Auto) GiveHome(p, p.X);
        Keep(others, now, bar);

        held.Auto = held.Locked = false;
        held.Home = at;
        List<Stretch> free;
        All(others, bar, out free);
        Stretch best = null;
        foreach (var s in free)
            if (s.Fits(held.Width, bar.Gap) && (best == null || Far(s, held) < Far(best, held))) best = s;
        if (best == null) // full: the apps give room, or it returns to where it can be
        {
            All(pills, bar);
            GiveHome(held, held.X);
            All(pills, bar);
            return;
        }

        int least = best.From, most = best.To - held.Width;
        var before = new List<BarPill>();
        var after = new List<BarPill>();
        foreach (var p in best.Pills) (p.X * 2 + p.Width < at * 2 + held.Width ? before : after).Add(p);
        foreach (var p in before) least += p.Width + bar.Gap;
        foreach (var p in after) most -= p.Width + bar.Gap;
        // close to something it lies against it, so that rows come out even
        int left = before.Count == 0 ? best.From : before[before.Count - 1].X + before[before.Count - 1].Width + bar.Gap;
        int right = (after.Count == 0 ? best.To : after[0].X - bar.Gap) - held.Width;
        int x = at;
        if (Math.Abs(at - right) <= snap && Math.Abs(at - right) <= Math.Abs(at - left)) x = right;
        else if (Math.Abs(at - left) <= snap) x = left;
        held.X = held.Home = Math.Max(least, Math.Min(x, most));
        held.Moved = true;

        int end = held.X - bar.Gap;
        for (int i = before.Count - 1; i >= 0; i--)
        {
            Settle(before[i], Math.Min(before[i].X, end - before[i].Width), true);
            end = before[i].X - bar.Gap;
        }
        end = held.X + held.Width + bar.Gap;
        foreach (var p in after)
        {
            Settle(p, Math.Max(p.X, end), false);
            end = p.X + p.Width + bar.Gap;
        }
        Keep(pills, Places(pills), bar);
    }

    static Dictionary<BarPill, int> Places(List<BarPill> pills)
    {
        var places = new Dictionary<BarPill, int>();
        foreach (var p in pills) places[p] = p.X;
        return places;
    }

    // Makes sure that these are the places everybody comes to, by giving a home to those that would go elsewhere.
    static void Keep(List<BarPill> pills, Dictionary<BarPill, int> places, BarFacts bar)
    {
        for (int round = 0; round <= pills.Count; round++)
        {
            All(pills, bar);
            bool good = true;
            foreach (var p in new List<BarPill>(pills))
            {
                if (p.X == places[p] || p.Fixed) continue;
                GiveHome(p, places[p]);
                good = false;
            }
            if (good) return;
        }
        All(pills, bar); // so crowded that the apps decide
    }

    static void GiveHome(BarPill p, int home)
    {
        p.Home = p.X = home;
        p.Auto = false;
        p.Moved = true;
    }

    // A pill without a home of its own keeps following the end of the bar only while that is still its place.
    static void Settle(BarPill p, int x, bool isBefore)
    {
        bool stays = x == p.X && (!p.Auto || p.AtStart == isBefore);
        p.X = x;
        if (!stays) GiveHome(p, x);
    }
}
