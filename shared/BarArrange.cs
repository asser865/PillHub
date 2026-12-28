// Where the pills go on a bar. Only arithmetic, no windows, so every case can be tested.
//
// Each pill has a home: the place where its owner put it. This decides where it really lies, given what else is on
// the bar. Every pill works this out for itself from the same facts and so comes to the same answer as the others:
// nobody has to be told, and two pills can never chase each other.
//
//   locked      it lies at its home, whatever happens around it; only fixed parts of the bar are stronger, and then
//               locked ones move aside together and keep their order
//   not locked  it keeps its order among the others and makes way for as little as possible, and goes home again
//   never moved it lines up at the end of the bar, beside the clock (or at the start, if it likes that better)
//   no room     on a full bar one that is not locked joins the pill beside it: they share one place, one of them seen
//               (a stack). When there is room again they come apart. One that finds nobody to join is left out.
//   by hand     pills that the user put together share a place also when there is room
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
    public bool NoRoom;    // the bar is full: X means nothing, and it is not to be seen

    // ---- sharing a place ----
    public int Stack;      // the user put it together with those of the same number; 0: with none
    public int Turn;       // of those at one place the one with the highest is in front
    public int News;       // it has something to say: the newest of these is in front instead
    public bool Behind;    // the answer: it shares its place, and another one is in front
    public int Sharing = 1; // how many lie at its place
    public int Dot;        // which of them it is
    public int PlaceX, PlaceWidth; // the whole place, with the dots
    public List<BarPill> Members;  // of a place that the arithmetic works with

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
    public int Dots;               // how wide the dots of a shared place are; 0: pills never share one here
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
    public static int All(List<BarPill> pills, BarFacts bar)
    {
        int apps;
        Share(Places(pills, bar, out apps), bar);
        return apps;
    }

    // The places on the bar, each with the pills that lie there, arranged.
    static List<BarPill> Places(List<BarPill> pills, BarFacts bar, out int apps)
    {
        pills.Sort(Order);
        var places = new List<BarPill>();
        var made = new Dictionary<int, BarPill>(); // by hand
        foreach (var p in pills)
        {
            p.Behind = false;
            p.Sharing = 1;
            BarPill place;
            if (bar.Dots > 0 && p.Stack != 0 && made.TryGetValue(p.Stack, out place)) { Add(place, p, bar); continue; }
            place = new BarPill { Window = p.Window, Name = p.Name, Home = p.Home, Auto = p.Auto, AtStart = p.AtStart, Locked = p.Locked, Width = p.Width,
                Members = new List<BarPill> { p } };
            if (p.Stack != 0) made[p.Stack] = place;
            places.Add(place);
        }
        List<Stretch> free;
        do apps = Arrange(places, bar, out free);
        while (bar.Dots > 0 && Join(places, bar));
        return places;
    }

    static void Add(BarPill place, BarPill p, BarFacts bar)
    {
        if (p.Fixed && !place.Fixed || place.Auto && !p.Auto) { place.Auto = p.Auto; place.Home = p.Home; } // a locked one's home counts
        place.Locked |= p.Fixed;
        place.Members.Add(p);
        int widest = 0;
        foreach (var each in place.Members) widest = Math.Max(widest, each.Width);
        place.Width = widest + bar.Dots;
    }

    // One that has no room joins the pill beside it. Locked ones are never part of this. False when there is none to do it for.
    static bool Join(List<BarPill> places, BarFacts bar)
    {
        BarPill goes = null, host = null;
        for (int i = 0; i < places.Count; i++)
        {
            var p = places[i];
            if (!p.NoRoom || p.Locked || goes != null && !GoesBefore(p, goes)) continue;
            BarPill beside = null;
            for (int away = 1; beside == null && away < places.Count; away++)
            {
                if (i - away >= 0 && !places[i - away].Locked) beside = places[i - away];
                else if (i + away < places.Count && !places[i + away].Locked) beside = places[i + away];
            }
            if (beside == null) continue;
            goes = p;
            host = beside;
        }
        if (goes == null) return false;
        foreach (var p in goes.Members) Add(host, p, bar);
        places.Remove(goes);
        return true;
    }

    // Tells each pill where it lies, and which of those at one place is in front: the newest news, else the highest turn,
    // else the one whose place it is.
    static void Share(List<BarPill> places, BarFacts bar)
    {
        foreach (var place in places)
        {
            var members = place.Members;
            var front = members[0];
            foreach (var p in members)
                if (p.News > front.News || p.News == front.News && p.Turn > front.Turn) front = p;
            var byName = new List<BarPill>(members);
            byName.Sort(ByName);
            foreach (var p in members)
            {
                p.NoRoom = place.NoRoom;
                p.Behind = p != front;
                p.Sharing = members.Count;
                p.Dot = byName.IndexOf(p);
                p.PlaceX = place.X;
                p.PlaceWidth = place.Width;
                // in a shared place they lie against the dots, at its right side
                p.X = members.Count == 1 ? place.X : place.X + place.Width - bar.Dots - p.Width;
            }
        }
    }

    public static int ByName(BarPill a, BarPill b)
    {
        int name = string.CompareOrdinal(a.Name, b.Name);
        return name != 0 ? name : a.Window.ToInt64().CompareTo(b.Window.ToInt64());
    }

    // Places the pills as they are, one place each. Those for which there is no room are marked.
    static int Arrange(List<BarPill> all, BarFacts bar, out List<Stretch> free)
    {
        all.Sort(Order);
        foreach (var p in all) p.NoRoom = false;
        while (true)
        {
            int apps;
            if (Fit(all.FindAll(IsThere), bar, out free, out apps)) return apps;
            BarPill least = null;
            foreach (var p in all) if (!p.NoRoom && !p.Fixed && (least == null || GoesBefore(p, least))) least = p;
            least.NoRoom = true; // there is one: only a loose pill can be without room
        }
    }

    static int Arrange(List<BarPill> all, BarFacts bar) { List<Stretch> free; return Arrange(all, bar, out free); }

    static bool IsThere(BarPill p) { return !p.NoRoom; }

    // Which of two is left out on a full bar: one that was never moved, then the later name. Places play no part in it,
    // or dragging one pill could make another one vanish.
    static bool GoesBefore(BarPill a, BarPill b)
    {
        if (a.Auto != b.Auto) return a.Auto;
        int name = string.CompareOrdinal(a.Name, b.Name);
        return name != 0 ? name > 0 : a.Window.ToInt64() > b.Window.ToInt64();
    }

    // False when one of them finds no room, although the apps have given all they can.
    static bool Fit(List<BarPill> pills, BarFacts bar, out List<Stretch> free, out int apps)
    {
        PlaceLocked(pills, bar);
        apps = Packed(pills, bar);
        for (int round = 0; ; round++)
        {
            free = Free(pills, bar, Math.Min(bar.AppsTo, apps));
            BarPill homeless = Spread(pills, bar, free);
            if (homeless == null) return true;
            // no room: the apps give some, down to what they need
            int less = Math.Min(bar.AppsTo, apps) - homeless.Width - bar.Gap;
            if (!bar.HasApps || round >= pills.Count || apps <= bar.AppsFrom + bar.AppsLeast) return false;
            apps = Math.Max(less, bar.AppsFrom + bar.AppsLeast);
        }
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

    // Locked pills that cannot all stay, because the clock has grown for example, move aside together and keep their order.
    static void PlaceLocked(List<BarPill> pills, BarFacts bar)
    {
        var free = Free(null, bar, bar.AppsFrom + bar.AppsLeast);
        foreach (var p in pills)
            if (p.Fixed && !Assign(p, bar, free)) p.X = Math.Max(bar.From, Math.Min(p.Home, bar.To - p.Width));
        LineUp(free, bar);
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
        LineUp(free, bar);
        return null;
    }

    static void LineUp(List<Stretch> free, BarFacts bar)
    {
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
    // move apart as little as possible. Homes that change because of it are marked as Moved. Locked pills stay. Pills that
    // share a place move as one. "comes": it was not on the bar while it was carried, because it leaves its stack.
    public static void Drop(List<BarPill> all, BarPill held, int at, BarFacts bar, int snap, bool comes = false)
    {
        int apps;
        var places = Places(all, bar, out apps);
        var mine = places.Find(delegate(BarPill p) { return p.Members.Contains(held); });
        if (mine.Fixed || comes && mine.Members.Count > 1) { All(all, bar); return; } // it shares its place with a locked one, or finds none
        if (mine.Members.Count > 1) at -= mine.Width - bar.Dots - held.Width; // "at" is where the pill in the hand lies
        foreach (var place in places) place.Moved = false;
        DropPlace(places, mine, at, bar, snap, comes);
        foreach (var place in places)
            if (place.Moved)
                foreach (var p in place.Members)
                {
                    p.Home = place.Home;
                    p.Auto = place.Auto;
                    p.Locked = place.Locked;
                    p.Moved = true;
                }
        All(all, bar);
    }

    static void DropPlace(List<BarPill> all, BarPill held, int at, BarFacts bar, int snap, bool comes)
    {
        // those that are not to be seen take no part in it: they do not come back while one is lifted
        var pills = all.FindAll(delegate(BarPill p) { return p == held || !p.NoRoom; });
        var each = pills.ToArray(); // arranging sorts the list
        var before = Array.ConvertAll(each, delegate(BarPill p) { return new BarPill { Home = p.Home, Auto = p.Auto, Locked = p.Locked, Moved = p.Moved }; });
        DropAmong(pills, held, at, bar, snap, comes);
        Keep(all, Where(pills), bar);
        if (!pills.Exists(delegate(BarPill p) { return p.NoRoom; })) return;
        // on a crowded bar this place would cost another one, or itself, its room: everything goes back to where it was
        for (int i = 0; i < each.Length; i++)
        {
            each[i].Home = before[i].Home;
            each[i].Auto = before[i].Auto;
            each[i].Locked = before[i].Locked;
            each[i].Moved = before[i].Moved;
        }
        Arrange(all, bar);
    }

    static void DropAmong(List<BarPill> pills, BarPill held, int at, BarFacts bar, int snap, bool comes)
    {
        var others = pills.FindAll(delegate(BarPill p) { return p != held; });
        // taking it away must not move the others: one that was only held in place by it gets a home there
        Arrange(comes ? others : pills, bar);
        var now = Where(others);
        foreach (var p in others) if (p.Locked && p.Auto) GiveHome(p, p.X);
        Keep(others, now, bar);

        held.Auto = held.Locked = false;
        held.Home = at;
        List<Stretch> free;
        Arrange(others, bar, out free);
        Stretch best = null;
        foreach (var s in free)
            if (s.Fits(held.Width, bar.Gap) && (best == null || Far(s, held) < Far(best, held))) best = s;
        if (best == null) // full: the apps give room, or it returns to where it can be
        {
            Arrange(pills, bar);
            GiveHome(held, held.X);
            Arrange(pills, bar);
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
        Keep(pills, Where(pills), bar);
    }

    static Dictionary<BarPill, int> Where(List<BarPill> pills)
    {
        var places = new Dictionary<BarPill, int>();
        foreach (var p in pills) if (!p.NoRoom) places[p] = p.X;
        return places;
    }

    // Makes sure that these are the places everybody comes to, by giving a home to those that would go elsewhere.
    static void Keep(List<BarPill> pills, Dictionary<BarPill, int> places, BarFacts bar)
    {
        for (int round = 0; round <= pills.Count; round++)
        {
            Arrange(pills, bar);
            bool good = true;
            foreach (var p in new List<BarPill>(pills))
            {
                if (p.NoRoom || p.Fixed || !places.ContainsKey(p) || p.X == places[p]) continue;
                GiveHome(p, places[p]);
                good = false;
            }
            if (good) return;
        }
        Arrange(pills, bar); // so crowded that the apps decide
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
