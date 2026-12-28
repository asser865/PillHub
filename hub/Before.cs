// How the pills were before the guide was shown to somebody who has pills already: which are on, where they lie, their
// stacks, and their look. It is kept in hub.json until the guide is over, so that the pills are put back also after the
// window was closed in the middle of it, or the hub was ended.
using System;
using System.Collections.Generic;
using System.Threading;

class Before
{
    public class Pill
    {
        public string Id, Part;
        public bool On, Placed; // Placed: it lay on the bar
        public OnBar.Place At;
    }

    public readonly List<Pill> Pills = new List<Pill>();
    public readonly Dictionary<string, string> Looks = new Dictionary<string, string>(); // "netspeed/prayer:size" -> "2"

    static string KeyOf(PillLook look, string field) { return look.Id + ":" + field; }

    public static Before Now(Hub hub, Func<Widget, Setting, string> valueOf)
    {
        var b = new Before();
        var there = OnBar.Read();
        foreach (var w in hub.Widgets)
            foreach (var p in w.M.Parts)
            {
                if (p.Preview == null) continue; // not on the taskbar, and the guide leaves it alone
                var pill = new Pill { Id = w.M.Id, Part = p.Id, On = hub.IsOn(w, p) };
                var at = HubWindow.WindowOf(there, w, p);
                if (at != null) { pill.Placed = true; pill.At = at.Lies; }
                b.Pills.Add(pill);
            }
        foreach (var look in hub.Looks())
            foreach (var field in look.Fields) b.Looks[KeyOf(look, field.Key)] = valueOf(look.Program, field.Value);
        return b;
    }

    public bool Same(Before other)
    {
        foreach (var a in Pills)
        {
            var b = other.Pills.Find(delegate(Pill p) { return p.Id == a.Id && p.Part == a.Part; });
            if (b == null) continue;
            if (a.On != b.On) return false;
            if (a.On && a.Placed && b.Placed && !a.At.Same(b.At)) return false;
        }
        foreach (var look in Looks)
        {
            string now;
            if (other.Looks.TryGetValue(look.Key, out now) && now != look.Value) return false;
        }
        return true;
    }

    // which of the settings of this program are different now, with what they were
    public Dictionary<Setting, string> Changed(Hub hub, Widget w)
    {
        var changes = new Dictionary<Setting, string>();
        string was;
        foreach (var look in hub.Looks())
            if (look.Program == w)
                foreach (var field in look.Fields)
                    if (Looks.TryGetValue(KeyOf(look, field.Key), out was) && SettingsFile.Read(w.Folder, field.Value) != was) changes[field.Value] = was;
        return changes;
    }

    // ---- as it is kept in hub.json ----

    public Dictionary<string, object> Write()
    {
        var pills = new List<object>();
        foreach (var p in Pills)
            pills.Add(new Dictionary<string, object> { { "id", p.Id }, { "part", p.Part }, { "on", p.On }, { "placed", p.Placed }, { "auto", p.At.Auto }, { "locked", p.At.Locked },
                { "home", p.At.Home }, { "stack", p.At.Stack }, { "turn", p.At.Turn } });
        var looks = new List<object>();
        foreach (var look in Looks) looks.Add(new Dictionary<string, object> { { "of", look.Key }, { "is", look.Value } });
        return new Dictionary<string, object> { { "pills", pills }, { "looks", looks } };
    }

    public static Before Read(Dictionary<string, object> from)
    {
        var b = new Before();
        foreach (var p in Js.Children(from, "pills"))
            b.Pills.Add(new Pill { Id = Js.Text(p, "id", ""), Part = Js.Text(p, "part", ""), On = Js.Flag(p, "on", false), Placed = Js.Flag(p, "placed", false),
                At = new OnBar.Place { Auto = Js.Flag(p, "auto", false), Locked = Js.Flag(p, "locked", false), Home = Js.Number(p, "home", 0), Stack = Js.Number(p, "stack", 0), Turn = Js.Number(p, "turn", 0) } });
        foreach (var look in Js.Children(from, "looks")) b.Looks[Js.Text(look, "of", "")] = Js.Text(look, "is", "");
        return b;
    }
}

partial class Hub
{
    // Everything as it was before the guide. The hub may be closing: what is left then is done when it starts again.
    public void Undo(Before b) { Do(delegate { UndoNow(b); }); }

    // The hub was ended in the middle of the guide.
    void AfterGuide() { if (Config.Guide != null) UndoNow(Before.Read(Config.Guide)); }

    void UndoNow(Before b)
    {
        foreach (bool on in new[] { true, false }) // first on: a program with two pills keeps running
            foreach (var pill in b.Pills)
            {
                var w = Find(pill.Id);
                var part = w == null ? null : w.M.Parts.Find(delegate(Part p) { return p.Id == pill.Part; });
                if (part != null && pill.On == on && IsOn(w, part) != on) SwitchNow(w, part, on);
            }
        foreach (var w in Widgets)
        {
            var looks = b.Changed(this, w);
            if (looks.Count > 0) ApplyNow(w, looks);
        }
        if (!Places(b)) return;
        Config.Guide = null;
        Config.Save();
        Tell();
    }

    // Asks each pill to go back, and looks whether it did. False: the hub is closing.
    bool Places(Before b)
    {
        for (int i = 0; i < 40; i++)
        {
            if (leaving) return false;
            var there = OnBar.Read();
            bool good = true;
            foreach (var pill in b.Pills)
            {
                var w = pill.On && pill.Placed ? Find(pill.Id) : null;
                if (w == null || !w.Running) continue;
                var at = HubWindow.WindowOf(there, w, w.M.Parts.Find(delegate(Part p) { return p.Id == pill.Part; }));
                if (at != null && at.Is(pill.At)) continue;
                good = false;
                if (at != null && i % 3 == 0) at.Return(pill.At); // each one gets a moment to do it
            }
            if (good) return true;
            Thread.Sleep(120);
        }
        Log.Write("Not every pill went back to its place after the guide.");
        return true;
    }
}
