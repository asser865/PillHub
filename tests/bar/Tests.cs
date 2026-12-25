// Tests for shared/BarArrange.cs: single cases with the numbers of a real taskbar, then many thousands of random bars.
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

    static List<BarPill> L(params BarPill[] p) { return new List<BarPill>(p); }
    static string At(List<BarPill> pills)
    {
        var sorted = new List<BarPill>(pills);
        sorted.Sort(delegate(BarPill a, BarPill b) { return a.X.CompareTo(b.X); });
        return string.Join(" ", sorted.ConvertAll(delegate(BarPill p) { return p.Name + p.X; }).ToArray());
    }
    static string Arranged(BarFacts bar, params BarPill[] p) { var l = L(p); BarArrange.All(l, bar); return At(l); }

    static void Cases()
    {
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

    static void Random_()
    {
        var r = new Random(7);
        for (int round = 0; round < 60000; round++)
        {
            var bar = Bar();
            bar.AppsFrom = r.Next(2) == 0 ? 54 : 612;
            bar.AppsTo = bar.AppsFrom + r.Next(50, 700);
            bar.Taken[1] = new BarSpan(r.Next(1500, 1700), 1920);
            if (r.Next(4) == 0) { bar.HasApps = false; for (int i = r.Next(3); i > 0; i--) { int at = r.Next(200, 1200); bar.Taken.Add(new BarSpan(at, at + r.Next(40, 200))); } }
            var pills = new List<BarPill>();
            for (int i = r.Next(1, 7); i > 0; i--)
            {
                var p = Pill("p" + i, r.Next(60, 150), r.Next(4) == 0 ? -1 : r.Next(0, 1800), r.Next(3) == 0);
                p.AtStart = r.Next(3) == 0;
                pills.Add(p);
            }
            int apps = BarArrange.All(pills, bar);
            string first = At(pills), text = " in round " + round + ": " + first;
            Apart(pills, bar, apps, text);

            // everybody gets the same answer, in whatever order the pills are found
            for (int i = pills.Count - 1; i > 0; i--) { int j = r.Next(i + 1); var t = pills[i]; pills[i] = pills[j]; pills[j] = t; }
            BarArrange.All(pills, bar);
            Same(first, At(pills), "the order of finding them does not matter" + text);

            var held = pills[r.Next(pills.Count)];
            if (held.Locked) continue;
            var before = new Dictionary<BarPill, int>();
            var others = pills.FindAll(delegate(BarPill p) { return p != held; });
            BarArrange.All(pills, bar);
            foreach (var p in others) before[p] = p.X;
            int drop = r.Next(-100, 1950);
            BarArrange.Drop(pills, held, drop, bar, r.Next(2) * 8);
            string dropped = At(pills);
            text = " after dropping " + held.Name + " at " + drop + " in round " + round + ": " + first + " -> " + dropped;
            foreach (var p in others) if (p.Fixed) Same(before[p], p.X, "a locked pill stays" + text);
            Apart(pills, bar, BarArrange.All(pills, bar), text);
            Same(dropped, At(pills), "what the drop showed is where they stay" + text);
            if (bad > 12) return;
        }
    }

    // nothing overlaps
    static void Apart(List<BarPill> pills, BarFacts bar, int apps, string text)
    {
        var all = new List<BarSpan>(bar.Taken);
        foreach (var p in pills) all.Add(new BarSpan(p.X, p.X + p.Width));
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
        Random_();
        Console.WriteLine(bad == 0 ? "Placing: " + done + " checks passed" : "Placing: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
