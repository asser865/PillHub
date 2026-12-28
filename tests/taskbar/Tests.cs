// Tests for src/shared/taskbar/BarArrange.cs: single cases with the numbers of a real taskbar, then many thousands of random bars.
using System;
using System.Collections.Generic;

static class BarTests
{
    static int bad, done;
    static void Same(object expected, object got, string what)
    {
        done++;
        if (Equals(expected, got)) return;
        bad++;
        Console.WriteLine("FAIL  " + what + ": expected " + expected + ", got " + got);
    }
    static void True(bool ok, string what) { done++; if (!ok) { bad++; Console.WriteLine("FAIL  " + what); } }

    static BarPill Pill(string name, int width, int home = -1, bool locked = false)
    {
        return new BarPill { Window = IntPtr.Zero, Name = name, Width = width, Home = home, Auto = home < 0, Locked = locked };
    }

    // 1920 wide, Start up to 48, app buttons from 612 to 1055, the clock from 1615
    static BarFacts Bar()
    {
        var b = new BarFacts { From = 0, To = 1920, Gap = 6, HasApps = true, AppsFrom = 612, AppsTo = 1055, AppsLeast = 100 };
        b.Taken.Add(new BarSpan(0, 48));
        b.Taken.Add(new BarSpan(1615, 1920));
        return b;
    }

    // 700 wide, with 300 of it for the apps at least
    static BarFacts Small()
    {
        var b = new BarFacts { From = 0, To = 700, Gap = 6, HasApps = true, AppsFrom = 54, AppsTo = 500, AppsLeast = 300 };
        b.Taken.Add(new BarSpan(0, 48));
        b.Taken.Add(new BarSpan(600, 700));
        return b;
    }

    static List<BarPill> L(params BarPill[] p) { return new List<BarPill>(p); }
    static string At(List<BarPill> pills)
    {
        var sorted = new List<BarPill>(pills);
        sorted.Sort(delegate(BarPill a, BarPill b) { return a.X.CompareTo(b.X); });
        return string.Join(" ", sorted.ConvertAll(delegate(BarPill p) { return p.Name + (p.NoRoom ? "-" : p.X.ToString()) + (p.Behind ? "~" : ""); }).ToArray());
    }
    static string Arranged(BarFacts bar, params BarPill[] p) { var l = L(p); BarArrange.All(l, bar); return At(l); }

    // Locked pills side by side, and the clock needs a little more room, as with one more icon beside it.
    static void LockedTogether()
    {
        var bar = Bar();
        bar.Taken[1] = new BarSpan(1505, 1920);
        Same("p1231 n1342", Arranged(bar, Pill("p", 105, 1244, true), Pill("n", 157, 1355, true)), "two locked pills make way for the clock together");
        Same("p1231 n1342", Arranged(bar, Pill("n", 157, 1355, true), Pill("p", 105, 1244, true)), "in whatever order they come");
        Same("p1100 n1342", Arranged(bar, Pill("p", 105, 1100, true), Pill("n", 157, 1355, true)), "one that is not in the way stays");
        var random = new Random(7);
        for (int i = 0; i < 4000; i++)
        {
            var pills = new List<BarPill>();
            int at = 1505;
            for (int n = random.Next(2, 5); n > 0; n--)
            {
                int wide = random.Next(60, 190);
                at -= wide + 6 + (random.Next(2) == 0 ? 0 : random.Next(60));
                pills.Insert(0, Pill(((char)('a' + random.Next(26))).ToString() + n, wide, at, true));
            }
            if (at < 740) continue;
            bar.Taken[1] = new BarSpan(1505 - random.Next(1, 60), 1920);
            var order = pills.ToArray();
            BarArrange.All(pills, bar);
            for (int k = 0; k < order.Length; k++)
            {
                int end = k + 1 < order.Length ? order[k + 1].X : bar.Taken[1].From;
                True(order[k].X + order[k].Width + 6 <= end && order[k].X <= order[k].Home, "locked pills keep their order: " + At(pills));
            }
        }
    }

    static void Cases()
    {
        LockedTogether();
        Same("a1397 b1503", Arranged(Bar(), Pill("a", 100), Pill("b", 106)), "new pills line up beside the clock");
        var start = Pill("s", 130); start.AtStart = true;
        Same("s54 a1509", Arranged(Bar(), start, Pill("a", 100)), "one that likes the start goes there");
        var left = Bar(); left.AppsFrom = 60;
        start = Pill("s", 130); start.AtStart = true;
        Same("s1373 a1509", Arranged(left, start, Pill("a", 100)), "with the apps at the start it goes to the end");
        Same("a300", Arranged(Bar(), Pill("a", 100, 300)), "a pill lies at its home");
        Same("a300", Arranged(Bar(), Pill("a", 100, 300, true)), "also when it is locked");
        Same("a1061", Arranged(Bar(), Pill("a", 100, 900)), "a loose pill makes way for the apps");
        Same("a900", Arranged(Bar(), Pill("a", 100, 900, true)), "a locked one does not");
        Same(894, BarArrange.All(L(Pill("a", 100, 900, true)), Bar()), "the apps end before the locked pill");
        Same(1503, BarArrange.All(L(Pill("a", 100, 1200)), Bar()), "a loose pill leaves the apps all the room that it does not need");

        // the clock grows by 60
        var grown = Bar(); grown.Taken[1] = new BarSpan(1555, 1920);
        Same("a1343 b1449", Arranged(grown, Pill("a", 100, 1403), Pill("b", 100, 1509)), "loose pills keep their order when the clock needs room");
        Same("a1200 b1449", Arranged(grown, Pill("a", 100, 1200), Pill("b", 100, 1509)), "and only those move that have to");
        Same("b1294 a1400", Arranged(grown, Pill("a", 100, 1400, true), Pill("b", 100, 1509)), "a locked pill stays, the other one finds the nearest place");

        var many = Bar(); many.AppsTo = 1609;
        Same("a1403 b1509", Arranged(many, Pill("a", 100), Pill("b", 100)), "when the apps fill the bar they give the pills room");
        Same(1397, BarArrange.All(L(Pill("a", 100), Pill("b", 100)), many), "as much as they need");

        // a full bar: from 360 to 594 there is room for two
        Same("a388 b494", Arranged(Small(), Pill("a", 100), Pill("b", 100)), "two find room when the apps give some");
        Same("a388 b494 c-", Arranged(Small(), Pill("a", 100), Pill("b", 100), Pill("c", 100)).Replace("c- a388 b494", "a388 b494 c-"), "a third one is left out, and lies over nothing");
        True(Arranged(Small(), Pill("a", 100), Pill("b", 100, 400), Pill("c", 100, 500)).Contains("a-"), "one that the user has put somewhere stays before one that was never moved");
        True(Arranged(Small(), Pill("a", 100), Pill("b", 100), Pill("c", 100, 450, true)).Contains("c450"), "and a locked one is never left out");
        var room = L(Pill("a", 100), Pill("b", 100), Pill("c", 100));
        BarArrange.All(room, Small());
        room.RemoveAll(delegate(BarPill p) { return p.Name == "a"; });
        BarArrange.All(room, Small());
        Same("b388 c494", At(room), "it comes back when another one goes");
        var lifted = Pill("a", 100); room = L(lifted, Pill("b", 100), Pill("c", 100));
        BarArrange.Drop(room, lifted, 560, Small(), 0);
        True(!lifted.NoRoom && !room.Find(delegate(BarPill p) { return p.Name == "b"; }).NoRoom && room.Find(delegate(BarPill p) { return p.Name == "c"; }).NoRoom, "dragging on a full bar makes no pill vanish and none appear");

        // dropping
        var a = Pill("a", 100, 1100); var b = Pill("b", 100, 1300); var c = Pill("c", 100, 1500, true);
        var all = L(a, b, c);
        BarArrange.Drop(all, a, 1250, Bar(), 0);
        Same("a1250 b1356 c1500", At(all), "dropped onto the left half of another, that one moves aside");
        True(b.Moved && b.Home == 1356 && !c.Moved, "and it gets a new home");
        a = Pill("a", 100, 1100); b = Pill("b", 100, 1300); c = Pill("c", 100, 1500, true); all = L(a, b, c);
        BarArrange.Drop(all, a, 1470, Bar(), 0);
        Same("b1288 a1394 c1500", At(all), "dropped onto a locked pill it lies beside it");
        a = Pill("a", 100, 1100); all = L(a);
        BarArrange.Drop(all, a, 700, Bar(), 0);
        Same("a506", At(all), "dropped onto the apps it goes to the nearer side");
        a = Pill("a", 100, 1100); all = L(a);
        BarArrange.Drop(all, a, 1503, Bar(), 10);
        Same("a1509", At(all), "close to the clock it lies against it");
        a = Pill("a", 100); b = Pill("b", 100); c = Pill("c", 100, 200); all = L(a, b, c);
        BarArrange.Drop(all, c, 1470, Bar(), 0);
        Same("a1297 c1403 b1509", At(all), "it can go between two that were never moved");
        True(!b.Auto == b.Moved && b.Auto, "the one at the end still follows the clock");
        True(!a.Auto && a.Moved, "the other one has a home now");
        a = Pill("a", 100, 1100); all = L(a);
        BarArrange.Drop(all, a, -400, Bar(), 0);
        Same("a54", At(all), "it cannot leave the bar");
    }

    static BarFacts Sharing(BarFacts bar) { bar.Dots = 10; return bar; }

    static BarPill Named(List<BarPill> pills, string name) { return pills.Find(delegate(BarPill p) { return p.Name == name; }); }

    // pills that share one place: by themselves on a full bar, and by hand
    static void Stacks()
    {
        var pills = L(Pill("a", 100), Pill("b", 100), Pill("c", 100));
        BarArrange.All(pills, Sharing(Small()));
        var a = Named(pills, "a"); var b = Named(pills, "b"); var c = Named(pills, "c");
        True(!a.NoRoom && !b.NoRoom && !c.NoRoom, "on a full bar none vanishes: " + At(pills));
        True(a.Sharing == 1 && b.Sharing == 2 && c.Sharing == 2, "the one without room joins the one beside it");
        True(!b.Behind && c.Behind && b.X == c.X && b.PlaceWidth == 110 && b.X + b.Width + 10 == b.PlaceX + b.PlaceWidth, "one place, as wide as the widest and the dots; the one that stays is in front");
        True(b.Dot == 0 && c.Dot == 1, "a dot for each, by name");
        True(a.PlaceX + a.PlaceWidth + 6 <= b.PlaceX, "the one beside it keeps its own place");

        c.Turn = 5;
        BarArrange.All(pills, Sharing(Small()));
        True(b.Behind && !c.Behind, "the one with the highest turn is in front");
        b.News = 1;
        BarArrange.All(pills, Sharing(Small()));
        True(!b.Behind && c.Behind, "news comes forward");
        b.News = 0;

        pills.Remove(a);
        BarArrange.All(pills, Sharing(Small()));
        True(b.Sharing == 1 && c.Sharing == 1 && !b.Behind && !c.Behind && b.X != c.X, "with room again they come apart: " + At(pills));

        BarArrange.All(L(Pill("a", 100), Pill("b", 100), a = Pill("c", 100)), Small());
        True(a.NoRoom, "where pills do not share, as on the dock, it is left out as before");

        var locked = L(Pill("a", 100, 360, true), Pill("b", 100, 480, true), Pill("c", 100));
        BarArrange.All(locked, Sharing(Small()));
        True(Named(locked, "c").NoRoom && Named(locked, "a").Sharing == 1 && Named(locked, "b").Sharing == 1, "a locked one is never taken into a stack: " + At(locked));

        // by hand, on a bar with room
        var x = Pill("x", 100, 300); var y = Pill("y", 130, 300);
        x.Stack = y.Stack = 7;
        var two = L(x, y);
        BarArrange.All(two, Sharing(Bar()));
        True(x.Sharing == 2 && x.PlaceWidth == 140 && y.PlaceX == x.PlaceX && x.X == x.PlaceX + 30 && y.X == y.PlaceX, "a stack made by hand stays one place: " + At(two));
        True(x.Behind != y.Behind, "one of them is seen");
        var seen = x.Behind ? y : x;
        BarArrange.Drop(two, seen, 1200, Sharing(Bar()), 0);
        True(x.Sharing == 2 && x.Home == y.Home && !x.Auto && !y.Auto && seen.X == 1200 && x.Moved && y.Moved, "dragging it moves both: " + At(two));
        BarArrange.All(two, Bar());
        True(x.Sharing == 1 && x.X != y.X, "and where pills do not share they lie side by side");

        var z = Pill("z", 100, 900, true); x = Pill("x", 100, 900); x.Stack = z.Stack = 3;
        var held = L(x, z);
        BarArrange.All(held, Sharing(Bar()));
        int was = x.PlaceX;
        BarArrange.Drop(held, x, 1200, Sharing(Bar()), 0);
        True(x.PlaceX == was && z.Locked, "a stack with a locked one in it stays where it is");
    }

    static void Random_(bool sharing)
    {
        var r = new Random(sharing ? 11 : 7);
        int left = 0, shared = 0;
        for (int round = 0; round < (sharing ? 40000 : 80000); round++)
        {
            bool crowded = round >= (sharing ? 20000 : 60000); // more pills than fit
            var bar = Bar();
            if (sharing) bar.Dots = 10;
            bar.AppsFrom = r.Next(2) == 0 ? 54 : 612;
            bar.AppsTo = bar.AppsFrom + r.Next(50, 700);
            bar.Taken[1] = new BarSpan(r.Next(1500, 1700), 1920);
            if (r.Next(4) == 0) { bar.HasApps = false; for (int i = r.Next(3); i > 0; i--) { int at = r.Next(200, 1200); bar.Taken.Add(new BarSpan(at, at + r.Next(40, 200))); } }
            var pills = new List<BarPill>();
            for (int i = crowded ? r.Next(8, 15) : r.Next(1, 7); i > 0; i--)
            {
                var p = Pill("p" + i, r.Next(60, 150), r.Next(4) == 0 ? -1 : r.Next(0, 1800), crowded ? i <= 2 : r.Next(3) == 0);
                p.AtStart = r.Next(3) == 0;
                if (sharing && r.Next(5) == 0) p.Stack = r.Next(1, 3);
                if (sharing) p.Turn = r.Next(3);
                pills.Add(p);
            }
            int apps = BarArrange.All(pills, bar);
            string first = At(pills), text = " in round " + round + ": " + first;
            Apart(pills, bar, apps, text);
            var gone = pills.FindAll(delegate(BarPill p) { return p.NoRoom; });
            left += gone.Count;
            foreach (var p in pills)
            {
                if (p.Sharing > 1) shared++;
                var there = pills.FindAll(delegate(BarPill q) { return q.Sharing > 1 && p.Sharing > 1 && q.PlaceX == p.PlaceX && q.NoRoom == p.NoRoom && !q.Behind; });
                if (p.Sharing > 1 && !p.NoRoom) Same(1, there.Count, "one of those at a place is seen" + text);
                if (p.Sharing > 1) True(p.X >= p.PlaceX && p.X + p.Width + bar.Dots <= p.PlaceX + p.PlaceWidth, "and each lies in it" + text);
            }
            // (one that shares its place with a locked one, or is locked itself, stays out of it)
            if (sharing && gone.Exists(delegate(BarPill p) { return !p.Locked && !(p.Stack != 0 && pills.Exists(delegate(BarPill q) { return q.Stack == p.Stack && q.Locked; })); }))
                True(pills.TrueForAll(delegate(BarPill p) { return p.NoRoom || p.Fixed || p.Locked || p.Stack != 0; }), "nobody is left out while there is one to share with" + text);
            foreach (var p in gone) True(!p.Fixed, "a locked pill is never left out" + text);
            int needed = 0;
            foreach (var p in pills) needed += p.Width + bar.Gap;
            if (needed + 40 < bar.Taken[1].From - (bar.HasApps ? bar.AppsFrom + bar.AppsLeast : 1200) && pills.TrueForAll(delegate(BarPill p) { return !p.Fixed; }))
                Same(0, gone.Count, "nobody is left out while there is room" + text);

            // everybody gets the same answer, in whatever order the pills are found
            for (int i = pills.Count - 1; i > 0; i--) { int j = r.Next(i + 1); var t = pills[i]; pills[i] = pills[j]; pills[j] = t; }
            BarArrange.All(pills, bar);
            Same(first, At(pills), "the order of finding them does not matter" + text);

            var held = pills[r.Next(pills.Count)];
            if (held.Locked || held.NoRoom || held.Behind) continue;
            if (held.Stack != 0 && pills.Exists(delegate(BarPill p) { return p.Stack == held.Stack && p.Locked; })) continue;
            var before = new Dictionary<BarPill, int>();
            var others = pills.FindAll(delegate(BarPill p) { return p != held; });
            BarArrange.All(pills, bar);
            foreach (var p in others) before[p] = p.X;
            var seen = pills.FindAll(delegate(BarPill p) { return !p.NoRoom; });
            int drop = r.Next(-100, 1950);
            BarArrange.Drop(pills, held, drop, bar, r.Next(2) * 8);
            string dropped = At(pills);
            text = " after dropping " + held.Name + " at " + drop + " in round " + round + ": " + first + " -> " + dropped;
            True(!held.NoRoom, "it does not vanish under the hand" + text);
            foreach (var p in others) if (p.Fixed) Same(before[p], p.X, "a locked pill stays" + text);
            Apart(pills, bar, BarArrange.All(pills, bar), text);
            Same(dropped, At(pills), "what the drop showed is where they stay" + text);
            foreach (var p in seen) True(!p.NoRoom, "a drop makes no other one vanish" + text);
            if (bad > 12) return;
        }
        if (sharing) True(shared > 20000, "there were many shared places: " + shared);
        else True(left > 5000, "the crowded bars were really crowded: " + left);
    }

    // nothing overlaps
    static void Apart(List<BarPill> pills, BarFacts bar, int apps, string text)
    {
        var all = new List<BarSpan>(bar.Taken);
        foreach (var p in pills)
            if (!p.NoRoom && p.Sharing == 1) all.Add(new BarSpan(p.X, p.X + p.Width));
            else if (!p.NoRoom && !p.Behind) all.Add(new BarSpan(p.PlaceX, p.PlaceX + p.PlaceWidth));
        bool ok = true;
        for (int i = bar.Taken.Count; i < all.Count; i++)
        {
            ok &= all[i].From >= bar.From && all[i].To <= bar.To;
            if (bar.HasApps) ok &= all[i].To <= bar.AppsFrom || all[i].From >= Math.Min(apps, bar.AppsTo);
            for (int j = 0; j < i; j++) ok &= all[i].To + bar.Gap <= all[j].From || all[j].To + bar.Gap <= all[i].From;
        }
        True(ok, "nothing overlaps" + text + ", apps to " + Math.Min(apps, bar.AppsTo));
    }

    static int Main()
    {
        Cases();
        Stacks();
        Random_(false);
        Random_(true);
        Console.WriteLine(bad == 0 ? "Placing: " + done + " checks passed" : "Placing: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
