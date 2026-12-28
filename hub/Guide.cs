// The guide for somebody new: five steps, and each is finished by doing it with real pills. A band between the bar and the page
// says what to do and shows it in a small moving picture. What counts is how the pills lie on the taskbar and what is saved,
// so a step is done wherever it was done: here with the mouse or the keyboard, on the real taskbar, or by "Do it for me".
//
// With pills that are there already it begins where they are, and at the end they can be put back (Before.cs).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

partial class HubWindow
{
    // for each step: what to do, and what is said when it is done
    static readonly string[][] Says =
    {
        new[] { "Switch on a pill you like", "Any of them. You can take it off again at any time.", "There it is", "It is on the bar above, and on your real taskbar at the bottom of your screen." },
        new[] { "Now add a second one", "It gets its own place beside the first.", "Two pills, two places", "Put as many there as you like. Next, you save some room." },
        new[] { "Drag one pill onto the other", "They share one place then, and that saves room. With the keyboard: Ctrl and the down arrow.", "That is a stack", "Turn the mouse wheel over it to see the other pill. The dots show how many are in it." },
        new[] { "Take one out again", "Drag the pill off the stack, to a free place on the bar. On your taskbar, hold it until it lifts, then drag it.", "Each has its own place again", "Nothing gets lost in a stack. You can always take a pill out like this." },
        new[] { "Make it yours", "Pick a colour or a size below. The pill changes at once.", "That is your pill now", "Every pill has its own look. You find it on the page of that pill." }
    };
    const int SwitchOn = 1, Second = 2, Stack = 3, Apart = 4, Own = 5; // the steps

    // something a pill has to be told before its step is done
    class Question { public Row Row; public Widget Program; public Part Part; public Setting Setting; public string Answer; public bool Seen; }

    int step;       // of the guide; 0: it is not open
    bool stepDone;
    Before before;  // the pills as they were; null for somebody who had none
    Action sheet, leave; // draws the sheet of the guide that is open now; and what Escape does there
    Action after;   // what was asked for meanwhile
    bool welcomes;  // to be shown as soon as it is known which pills there are
    HashSet<string> pairs = new HashSet<string>(); // which pills shared a place when the step began
    string looked;  // how the pills looked then
    Row latest;     // switched on last
    bool letShare;  // the two may share a place, because there is no room
    readonly List<Question> questions = new List<Question>();
    string trouble = ""; // why the step cannot go on, and since when
    DateTime troubleSince, fewSince;

    bool Listed { get { return step > 0 && step < Own; } } // the page is the list of the guide

    static readonly string[] Counts = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };
    static string Count(int n) { return n < Counts.Length ? Counts[n] : "" + n; }

    // ---- which pills there are ----

    Widget ProgramOf(Row row) { return hub.Find(row.Id); }
    Part PartOf(Row row) { var w = ProgramOf(row); return w == null ? null : PartOf(w, row.PartId); }
    bool OnTaskbar(Row row) { var p = PartOf(row); return p != null && p.Preview != null; } // the others are an icon beside the clock

    // It runs, but nothing of it is on the bar. Most need half a second, PhoneSend asks for the phone in its own window first.
    static bool Unseen(Row row, double seconds) { return row.Missing != DateTime.MinValue && (DateTime.UtcNow - row.Missing).TotalSeconds >= seconds; }

    void WatchUnseen()
    {
        bool upright = OnBar.Upright;
        foreach (var row in rows)
        {
            var w = ProgramOf(row);
            bool missing = row.Lies && w != null && w.Running && w.Busy == null && w.Problem == null && row.Window == null && !upright;
            if (!missing) row.Missing = DateTime.MinValue; else if (row.Missing == DateTime.MinValue) row.Missing = DateTime.UtcNow;
        }
    }

    const double Slow = 5; // seconds: longer than any pill needs to come

    bool Waits(Row row) { return OnTaskbar(row) && !row.Free || row.Missing != DateTime.MinValue && !Unseen(row, Slow); }

    // those that can be seen on the taskbar, from left to right
    List<Row> Shown()
    {
        return rows.FindAll(delegate(Row r)
        {
            var w = ProgramOf(r);
            return r.Lies && w != null && w.Running && w.Busy == null && w.Problem == null && r.Missing == DateTime.MinValue && (r.Window == null || !r.Window.NoRoom);
        });
    }

    static string PairOf(Row a, Row b)
    {
        string x = a.Id + "/" + a.PartId, y = b.Id + "/" + b.PartId;
        return string.CompareOrdinal(x, y) < 0 ? x + "+" + y : y + "+" + x;
    }

    static bool Together(Row a, Row b) { return a != b && a.Window != null && b.Window != null && a.Window.With(b.Window); }

    // each two of these for which it is so
    static HashSet<string> Pairs(List<Row> of, Func<Row, Row, bool> good)
    {
        var found = new HashSet<string>();
        foreach (var a in of) foreach (var b in of) if (a != b && good(a, b)) found.Add(PairOf(a, b));
        return found;
    }

    // on the dock and on an upright taskbar each one has a place of its own
    static bool CanStack(List<Row> shown) { return shown.FindAll(delegate(Row r) { return r.Window != null && !r.Window.Dock; }).Count > 1; }

    // what "Do it for me" puts onto what; null when nothing can be moved
    Tuple<Row, Row> ToStack(List<Row> shown)
    {
        foreach (var to in shown)
        {
            if (to.Window == null || to.Window.Locked) continue;
            var one = shown.Find(delegate(Row r) { return r != to && !Together(r, to) && r.Mates == null && WhyNot(r) == null; })
                ?? shown.Find(delegate(Row r) { return r != to && !Together(r, to) && WhyNot(r) == null; });
            if (one != null) return Tuple.Create(one, to);
        }
        return null;
    }

    Row ToTakeOut(List<Row> shown)
    {
        var those = shown.FindAll(delegate(Row r) { return r.Mates != null && r.Window.Fits && WhyNot(r) == null; });
        return those.Find(delegate(Row r) { return r.Item.Visibility == Visibility.Visible; }) ?? (those.Count == 0 ? null : those[0]);
    }

    // The next one to switch on: first those that ask nothing, last those that need something from outside.
    static int Rank(Part p) { return p.SetupTitle == null ? 0 : p.SetupKeys.Count > 0 ? 1 : 2; }

    Row ToSwitchOn()
    {
        for (int rank = 0; rank < 3; rank++)
            foreach (var row in InOrder())
                if (Rank(PartOf(row)) == rank && !row.On && row.Free && !row.Wrong && ProgramOf(row).Standalone == null) return row;
        return null;
    }

    List<Row> InOrder()
    {
        var all = new List<Row>();
        for (int rank = 0; rank < 3; rank++)
            foreach (var w in hub.Widgets)
                foreach (var p in w.M.Parts)
                {
                    if (p.Preview == null || Rank(p) != rank) continue;
                    var row = rows.Find(delegate(Row r) { return r.Id == w.M.Id && r.PartId == p.Id; });
                    if (row != null) all.Add(row);
                }
        return all;
    }

    PillLook LookOf(Row row) { return hub.Looks().Find(delegate(PillLook l) { return l.Program.M.Id == row.Id && l.Part.Id == row.PartId; }); }
    Row ToColour(List<Row> shown) { return shown.Find(delegate(Row r) { return LookOf(r) != null; }); }

    string LooksNow()
    {
        var all = new System.Text.StringBuilder();
        foreach (var look in hub.Looks()) foreach (var field in look.Fields.Values) all.Append(ValueOf(look.Program, field)).Append(';');
        return all.ToString();
    }

    // ---- beginning, and going on ----

    // the first time, by itself
    public void Welcome() { welcomes = true; Refresh(); }

    // from the page Help
    public void ShowGuide()
    {
        if (step > 0 || sheet != null) return;
        if (!rows.Exists(OnTaskbar)) { Say("Add a pill first", "The guide shows everything with real pills, and there is none here yet. You find them under All pills."); return; }
        Flush();
        Refresh(); // the pills may have moved since the last look
        bool waits = rows.Exists(Waits);
        int on = waits ? rows.FindAll(delegate(Row r) { return r.Lies; }).Count : Shown().Count;
        sheet = delegate { GreetSheet(on, FirstStep()); };
        sheet();
    }

    int FirstStep()
    {
        int on = Shown().Count;
        return on == 0 ? SwitchOn : After(on == 1 ? SwitchOn : Second);
    }

    // the next step that can be done with these pills; one more than there are when none is left
    int After(int now)
    {
        var shown = Shown();
        for (int s = now + 1; s <= Own; s++)
            if (s == Second ? rows.FindAll(OnTaskbar).Count > 1
                : s == Stack ? CanStack(shown) && Pairs(shown, delegate(Row a, Row b) { return !Together(a, b); }).Count > 0
                : s == Apart ? CanStack(shown) && Pairs(shown, Together).Count > 0
                : ToColour(shown) != null) return s;
        return Own + 1;
    }

    void StartGuide(bool own, int tries)
    {
        if (tries == 0) Refresh();
        if ((rows.Exists(Waits) || hub.Config.Guide != null) && tries < 40) // they are only just starting, or are still being put back
        {
            var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            soon.Tick += delegate { soon.Stop(); if (!IsLoaded || sheet == null) return; Refresh(); StartGuide(own, tries + 1); };
            soon.Start();
            return;
        }
        CloseSheet();
        if (own)
        {
            before = Before.Now(hub, ValueOf);
            hub.Config.Guide = before.Write();
            hub.Do(hub.Config.Save);
        }
        latest = null;
        letShare = false;
        askedFrom = null; // where it was is not on the page of the guide
        Begin(FirstStep(), null);
    }

    void Begin(int next, HashSet<string> from)
    {
        if (next > Own) { FinishGuide(); return; }
        var shown = Shown();
        step = next;
        stepDone = false;
        trouble = "";
        fewSince = DateTime.UtcNow;
        pairs = from ?? Pairs(shown, Together);
        looked = LooksNow();
        list.SelectedItem = null;
        whoIs = ""; // the left side is another one now
        if (step == Own) list.SelectedItem = ToColour(shown).Item;
        tick.Interval = TimeSpan.FromMilliseconds(500); // what is done on the real taskbar is seen at once
        Arrange();
        Refresh();
        Later(FocusStep);
    }

    // the keyboard goes to where the step is done
    void FocusStep()
    {
        if (step == 0 || cover.Visibility == Visibility.Visible) return;
        UpdateLayout();
        var shown = Shown();
        if (Listed && step <= Second)
        {
            var off = InOrder().Find(delegate(Row r) { return !r.On && r.Switch != null; });
            if (off != null) off.Switch.Focus();
        }
        else if (step == Stack) { var two = ToStack(shown); if (two != null) FocusItem(SeenOf(two.Item1)); }
        else if (step == Apart) { var one = ToTakeOut(shown); if (one != null) FocusItem(SeenOf(one)); }
        else foreach (var one in Inside<RadioButton>(content)) if (one.Focus()) break;
    }

    static Row SeenOf(Row row) { return row.Mates == null ? row : row.Mates.Find(delegate(Row r) { return r.Item.Visibility == Visibility.Visible; }) ?? row; }

    static IEnumerable<T> Inside<T>(DependencyObject parent) where T : class
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return child as T;
            foreach (var one in Inside<T>(child)) yield return one;
        }
    }

    // ---- looking how far it is ----

    void WatchGuide()
    {
        WatchUnseen();
        if (welcomes && step == 0 && cover.Visibility != Visibility.Visible && rows.Exists(OnTaskbar)) { welcomes = false; ShowGuide(); }
        if (step == 0) return;
        at = step == Own ? Place.Pill : Place.All;
        if (step == Own) tab = LookTab;
        var shown = Shown();
        foreach (var q in questions) q.Seen |= q.Row.On;
        questions.RemoveAll(delegate(Question q) { return q.Seen && !q.Row.On && q.Row.Free; });

        if (step == Own)
        {
            var open = Selected();
            if (open == null || !open.Lies) { var other = ToColour(shown); if (other != null) list.SelectedItem = other.Item; }
            stepDone |= LooksNow() != looked;
        }
        else stepDone = questions.Count == 0 && IsDone(shown);
        if (!stepDone && GoBack(shown)) return;

        string now = stepDone || questions.Count > 0 ? "" : TroubleOf(shown);
        string kind = now.Split(' ')[0];
        if (now != trouble) { trouble = now; troubleSince = DateTime.UtcNow; }
        if (kind == "joined" && (letShare || Lasts(1)) || kind == "room" && letShare && Pairs(shown, Together).Count > 0)
        {
            letShare = false;
            Begin(Stack, new HashSet<string>()); // they are in a stack already, so that step is done with it
            return;
        }
        ShowBand(shown, kind == "failed" || kind == "own" || Lasts(1) ? kind : "");
        ShowRings();
    }

    bool Lasts(double seconds) { return trouble != "" && (DateTime.UtcNow - troubleSince).TotalSeconds >= seconds; }

    bool IsDone(List<Row> shown)
    {
        if (step == SwitchOn) return shown.Count > 0;
        if (step == Second) return shown.Count > 1 && Pairs(shown, delegate(Row a, Row b) { return !Together(a, b); }).Count > 0;
        var now = Pairs(shown, Together);
        var apart = Pairs(shown, delegate(Row a, Row b) { return !Together(a, b); });
        if (step == Stack)
        {
            pairs.ExceptWith(apart); // put together again it counts
            return !now.IsSubsetOf(pairs);
        }
        pairs.UnionWith(now);
        return pairs.Overlaps(apart);
    }

    // A pill was switched off, or has closed: the step needs another one first.
    bool GoBack(List<Row> shown)
    {
        int need = step == SwitchOn ? 0 : step == Stack || step == Apart ? 2 : 1, on = rows.FindAll(delegate(Row r) { return r.Lies; }).Count;
        if (shown.Count >= need || rows.Exists(Waits)) fewSince = DateTime.UtcNow;
        bool few = on < need || (DateTime.UtcNow - fewSince).TotalSeconds > Slow;
        if (few) { Begin(on == 0 || need == 1 ? SwitchOn : Second, null); return true; }
        if (step != Apart || shown.Count < need || rows.Exists(Waits) || Pairs(shown, Together).Count > 0) return false;
        Begin(After(Second), null); // the stack is gone, because one of it went
        return true;
    }

    // one word for what is in the way, and which pill it is about
    string TroubleOf(List<Row> shown)
    {
        if (step <= Second)
        {
            var row = rows.Find(delegate(Row r) { var w = ProgramOf(r); return r.Lies && r.Free && w.Problem != null; });
            if (row != null) return "failed " + rows.IndexOf(row);
            row = rows.Find(delegate(Row r) { return r.Lies && r.Free && r.Window != null && r.Window.NoRoom; });
            if (row != null) return "room " + rows.IndexOf(row);
            if (shown.Count > 1) return shown.Exists(delegate(Row r) { return r.Window != null && r.Window.Fits; }) ? "joined" : "room " + rows.IndexOf(shown.Contains(latest) ? latest : shown.Find(delegate(Row r) { return !r.Window.Front; }) ?? shown[1]);
            row = rows.Find(delegate(Row r) { return Unseen(r, Slow); });
            return row == null ? "" : "own " + rows.IndexOf(row);
        }
        if (step == Own || rows.Exists(Waits) || shown.Count < 2) return "";
        if (step == Stack ? ToStack(shown) != null : ToTakeOut(shown) != null) return "";
        if (shown.Exists(delegate(Row r) { return r.Window != null && r.Window.Locked; })) return "locked";
        return step == Apart ? "stuck" : "";
    }

    Row Troubled { get { int i; var words = trouble.Split(' '); return words.Length == 2 && int.TryParse(words[1], out i) && i >= 0 && i < rows.Count ? rows[i] : null; } }

    // ---- "Do it for me" ----

    void DoStep()
    {
        var shown = Shown();
        if (rows.Exists(Waits)) return; // it is being done
        if (step <= Second) { var row = ToSwitchOn(); if (row != null) Turn(row, true); }
        else if (step == Stack) { var two = ToStack(shown); if (two != null) Move(two.Item1, two.Item2, OnBar.Onto, null); }
        else if (step == Apart)
        {
            var row = ToTakeOut(shown);
            if (row == null) return;
            var mate = row.Mates.Find(delegate(Row r) { return r != row; });
            row.Window.TakeOut();
            Check(row, mate, 0, null, 0);
        }
        else GiveColour(Selected());
    }

    // another colour than now, and one that is seen at once
    void GiveColour(Row row)
    {
        var look = row == null ? null : LookOf(row);
        if (look == null) return;
        Setting field;
        if (!look.Fields.TryGetValue("colour", out field)) foreach (var any in look.Fields.Values) if (any.Kind == "choice") field = any;
        if (field == null) return;
        string now = ValueOf(look.Program, field);
        var others = field.Options.FindAll(delegate(Option o) { return o.Value != now; });
        int rgb;
        var bright = others.FindAll(delegate(Option o)
        {
            if (!IsColour(o.Value, out rgb)) return false;
            int r = rgb >> 16 & 255, g = rgb >> 8 & 255, b = rgb & 255;
            return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 80;
        });
        var to = bright.Count > 1 ? bright[1] : bright.Count > 0 ? bright[0] : others.Count > 0 ? others[0] : null;
        if (to == null) return;
        Change(look.Program, field, to.Value);
        Flush();
        stale = true; // the page shows it too
        RefreshPage();
        Refresh();
    }

    void LetShare(Row row, Row with)
    {
        letShare = true;
        if (with != null && !Together(row, with)) Move(row, with, OnBar.Onto, null);
        Refresh();
    }

    // with whom one that has no room could share a place
    Row Partner(Row row, List<Row> shown)
    {
        return shown.Find(delegate(Row r) { return Together(r, row); }) ?? shown.Find(delegate(Row r) { return r != row && r.Window != null && !r.Window.Dock && !r.Window.Locked && row.Window != null && row.Window.Moves; });
    }

    void AskInBand(Row row, Widget w, Part part, Setting s)
    {
        questions.RemoveAll(delegate(Question q) { return q.Row == row; });
        questions.Add(new Question { Row = row, Program = w, Part = part, Setting = s, Answer = ValueOf(w, s) });
    }

    void Answered(Question q)
    {
        questions.Remove(q);
        QueueValue(q.Program, q.Setting, q.Answer);
        Flush();
        Refresh();
    }

    // ---- the end ----

    void NextStep() { Begin(After(step), null); }

    // Skip, and Escape: whoever had pills before is asked what to do with them
    void SkipGuide()
    {
        bool changed = before != null && !before.Same(Before.Now(hub, ValueOf));
        CloseBand();
        if (changed) { sheet = delegate { EndSheet(false); }; sheet(); }
        else EndGuide(false);
    }

    void FinishGuide()
    {
        CloseBand();
        sheet = delegate { EndSheet(true); };
        sheet();
    }

    void EndGuide(bool undo)
    {
        CloseSheet();
        LeavePills(undo);
        hub.Config.Toured = true;
        hub.Do(hub.Config.Save);
        var then = after;
        after = null;
        if (then != null) then();
    }

    // also when the window closes in the middle: nobody has said "keep them" then
    void LeavePills(bool undo)
    {
        if (before == null) return;
        Flush();
        if (undo) hub.Undo(before); else hub.Config.Guide = null;
        before = null;
    }

    void CloseBand()
    {
        bool ownPage = step == Own;
        Flush();
        step = 0;
        questions.Clear();
        ShowBand(null, "");
        tick.Interval = TimeSpan.FromSeconds(2);
        whoIs = "";
        if (!ownPage) { list.SelectedItem = null; at = Place.All; } // else its page stays open: there the look is changed later
        Arrange();
        Refresh();
    }

    void CloseSheet()
    {
        sheet = null;
        Uncover();
    }
}
