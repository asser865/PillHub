// Pills put together, taken out, dragged and given up at random, on wide and on full bars. After each move no pill may be lost
// or doubled, and it has to lie where the frame said. Part of StackTest.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;

static partial class StackTest
{
    const int Moves = 500;

    static string Kept(Pill p) { return p.Name + ":" + p.Place.Stack + "," + p.Place.Turn + "," + p.Place.TaskbarHome; }
    static string AllKept() { return string.Join(" ", pills.ConvertAll<string>(Kept).ToArray()); }
    static void Quick() { for (int i = 0; i < 2; i++) { foreach (var p in pills) p.Find(); Pump(12); } }

    // what must be so whatever was done
    static void Whole(string after)
    {
        var map = BarMap.OfTaskbar(Scale);
        True(map.Pills.Count == pills.Count, after + ": each pill is on the bar once: " + map.Pills.Count + " of " + pills.Count);
        BarArrange.All(map.Pills, map.Facts);
        int inPlaces = 0;
        var seen = map.Pills.FindAll(delegate(BarPill p) { return !p.NoRoom && !p.Behind; });
        foreach (var p in seen) inPlaces += p.Sharing;
        True(inPlaces == pills.Count, after + ": every pill has a place, and only one: " + inPlaces + " " + AllKept());
        seen.Sort(delegate(BarPill a, BarPill b) { return a.PlaceX.CompareTo(b.PlaceX); });
        for (int i = 1; i < seen.Count; i++) True(seen[i].PlaceX >= seen[i - 1].PlaceX + seen[i - 1].PlaceWidth, after + ": no two lie over each other");
        foreach (var a in pills)
        {
            var it = map.Find(a.Window);
            True(it.Stack == a.Place.Stack && it.Sharing == a.Place.Sharing && it.Behind == a.Place.Behind, after + ": " + a.Name + " knows where it is");
            foreach (var b in pills)
                if (a.Place.Stack != 0 && a.Place.Stack == b.Place.Stack) True(it.PlaceX == map.Find(b.Window).PlaceX, after + ": a stack stays together");
        }
        True(map.Pills.TrueForAll(delegate(BarPill p) { return BarApi.Read(p.Window, BarMap.HandMark, 0) == 0; }), after + ": none is in the hand");
    }

    static void Many()
    {
        var r = new Random(20261228);
        BarPlace.HoldFor = 1;
        BarPlace.ButtonIsDown = delegate { return down; };
        BarPlace.Pointer = delegate { return mouse; };
        BarPlace.Escaped = delegate { return false; };
        foreach (string name in new[] { "Clipboard", "Net speed", "PhoneSend", "Prayer times", "PulsePill" }) pills.Add(new Pill(name, 120 + r.Next(90), null));
        Quick();
        int taken = 0, back = 0, joined = 0, together = 0;
        for (int i = 0; i < Moves; i++)
        {
            if (i % 25 == 0) { BarApi.SetWindowPos(tray, IntPtr.Zero, 0, Top, i % 100 == 75 ? 620 + r.Next(300) : 1500 + r.Next(400), High, 0x0004 | 0x0010); Quick(); }
            var it = pills[r.Next(pills.Count)];
            for (int k = 0; k < 9 && it.Place.NoRoom; k++) it = pills[r.Next(pills.Count)]; // one that is seen
            if (it.Place.NoRoom) continue;
            var place = it.Place;
            string before = AllKept();
            var partners = pills.FindAll(delegate(Pill p) { return p != it && place.Stack != 0 && p.Place.Stack == place.Stack; });
            bool shares = place.Sharing > 1;
            int kind = r.Next(10), to = r.Next(BarMap.OfTaskbar(Scale).Bar.Width);
            string what = "move " + i;
            if (shares && kind < 2)
            {
                bool could = place.CanTakeOut;
                True(place.TakeOut() == could, what + ": the menu says the truth about the room");
                if (!could) True(AllKept() == before, what + ": without room nothing changes");
                Quick(); Whole(what + ", by the menu");
                continue;
            }
            // press, and then a click before it, or held still, or neither
            mouse = new BarApi.Spot { X = place.X + 20, Y = Top + 25 };
            down = true;
            bool out_ = shares && kind < 7;
            typeof(BarPlace).GetField("chosenUntil", Any).SetValue(place, 0); // the last press on it was long ago
            place.Grab(20);
            if (out_ && kind < 5) { down = false; Pump(5); down = true; place.Grab(20); }
            else if (out_) { for (int w = 0; w < 40 && !place.Held; w++) Pump(10); True(place.Held, what + ": held still, it is lifted"); }
            var onto = kind == 8 || kind == 9 ? pills.Find(delegate(Pill p) { return p != it && !p.Place.NoRoom && p.Place.X != place.X && !partners.Contains(p); }) : null;
            if (onto != null) to = onto.Place.X + onto.Width / 2 - it.Width / 2 + 20;
            mouse.X = to;
            place.Drag(20 + mouse.X - 20 - place.X, 4);
            True(place.Held || Math.Abs(to - 20 - place.X) < 4, what + ": it is in the hand");
            if (!place.Held) { down = false; Quick(); continue; }
            int end = r.Next(8);
            if (onto != null && end > 1 && Get<BarPill>(place, "aimed") != null) { Call(place, "HideLanding"); Call(place, "Arm"); }
            var aims = (bool)typeof(BarPlace).GetField("armed", Any).GetValue(place);
            Rectangle shown = Shows(place, "landing") ? (Rectangle)typeof(BarPlace).GetField("landingAt", Any).GetValue(place) : Rectangle.Empty;
            if (end == 0) place.Cancel();
            else
            {
                if (end == 1 && out_) mouse.Y = Top - 300; // away from the bar
                down = false;
                place.Drop();
            }
            it.Find(); Quick();
            Whole(what);
            bool gone = end == 0 || end == 1 && out_ || out_ && !aims && shown.IsEmpty;
            if (gone) { back++; True(AllKept() == before, what + ": given up, it is as before: " + AllKept() + " for " + before); }
            else if (aims) { joined++; True(place.Sharing > 1 && place.Stack != 0, what + ": it has joined"); }
            else if (out_)
            {
                taken++;
                True(place.Stack == 0 && place.Sharing == 1 && !place.NoRoom, what + ": it lies by itself");
                foreach (var p in partners) True(p.Place.Stack == (partners.Count == 1 ? 0 : partners[0].Place.Stack) && p.Place.Sharing >= partners.Count, what + ": those it leaves stay together");
                True(place.X == shown.X, what + ": it lies where the frame was: " + place.X + " for " + shown.X);
            }
            else
            {
                if (partners.Count > 0) { together++; foreach (var p in partners) True(p.Place.Stack == place.Stack && place.Stack != 0, what + ": the whole stack moved"); }
                var lies = BarMap.OfTaskbar(Scale);
                BarArrange.All(lies.Pills, lies.Facts);
                True(!shown.IsEmpty && lies.Find(it.Window).PlaceX == shown.X, what + ": the frame was right: " + lies.Find(it.Window).PlaceX + " for " + shown.X);
            }
        }
        Console.WriteLine("      " + Moves + " moves: " + taken + " taken out, " + back + " given up, " + joined + " put together, " + together + " stacks moved");
        True(taken > 40 && back > 30 && joined > 30, "the moves were of all kinds");
        True(Count() == 0 || pills.Exists(delegate(Pill p) { return p.Place.Sharing > 1; }), "no frame is left behind");
        foreach (var p in pills) p.Leave();
        True(Count() == 0, "and nothing at all when they have gone: " + Count());
    }
}
