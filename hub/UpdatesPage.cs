// "Updates" in the settings: what is new, one line for each, and how far it is. The lines stay where they are while they work,
// so nothing jumps under the pointer and the keyboard stays on its button.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

partial class HubWindow
{
    readonly List<Action> moving = new List<Action>(); // what changes on the page while an update is on its way
    string toldLast;                                   // to a screen reader

    void UpdatesPage()
    {
        var ready = hub.Updates();
        var update = hub.HubUpdate;
        string failed = update == null ? hub.HubProblem : null; // one that can be tried again tells it in its own line
        List<NewsItem> done;
        lock (hub.Done) done = new List<NewsItem>(hub.Done);
        string state = "hub/Updates/" + failed + "|" + (update == null ? "" : update.Version.ToString()) + "|" + string.Join(",", ready.ConvertAll(delegate(Widget w) { return w.M.Id + hub.UpdateFor(w).Version; })) + "|" + string.Join(",", done.ConvertAll(delegate(NewsItem n) { return n.Name; }));
        if (shown != state)
        {
            Clear(state);
            moving.Clear();
            BuildUpdates(ready, update, failed, done);
        }
        foreach (var one in moving) one();
    }

    void BuildUpdates(List<Widget> ready, Offer update, string failed, List<NewsItem> done)
    {
        if (failed != null) Banner(true, failed, "Your pills and settings are as they were. If it comes back, tell us what happened.", "Report a problem", ShowReport);
        var lines = Group("Updates", "Your settings stay when something is updated.");
        int count = ready.Count + (update == null ? 0 : 1);

        // the state of it all, and what to do about it
        var title = Text("", 14, "Ink", true);
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        var about = Text("", 12.5, "Muted", false);
        about.LineHeight = 17;
        about.Margin = new Thickness(0, 2, 0, 0);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(title);
        words.Children.Add(about);
        var check = Button("", "Plain", delegate { if (!hub.Checking) hub.CheckNow(); });
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        both.Children.Add(check);
        Button every = null;
        if (count > 1)
        {
            every = Button("Update all", "Main", delegate { Flush(); hub.UpdateAll(); if (hub.HubUpdate != null) hub.UpdateHub(); }); // the hub last: it starts again after it
            every.Margin = new Thickness(8, 0, 0, 0);
            both.Children.Add(every);
        }
        Put(lines, new Line(words, both, false));
        moving.Add(delegate
        {
            string problem = hub.CheckProblem;
            bool works = hub.HubUpdating || hub.Waits("hub") || ready.Exists(delegate(Widget w) { return w.Busy != null || hub.Waits(w.M.Id); });
            title.Text = hub.Checking ? "Looking for updates" : problem != null ? problem : count == 1 ? "1 update is ready" : count > 1 ? count + " updates are ready" : hub.Checked == DateTime.MinValue ? "Not checked yet" : "Everything is up to date";
            title.SetResourceReference(TextBlock.ForegroundProperty, problem != null && !hub.Checking ? "Warn" : "Ink");
            about.Text = problem != null && !hub.Checking ? "Your pills go on as before. Pill Hub looks again by itself in a few hours, or try again now."
                : "Pill Hub " + Hub.Version + (hub.Config.Previews ? ", with preview versions." : ".") + (hub.Checked == DateTime.MinValue ? "" : " Checked at " + hub.Checked.ToString("t", CultureInfo.CurrentCulture) + ".");
            if (problem != null && !hub.Config.Looks) about.Text = "Your pills go on as before.";
            check.Content = hub.Checking ? "Looking" : problem != null ? "Try again" : "Check now";
            check.Opacity = hub.Checking ? 0.6 : 1;
            if (every != null) { every.IsEnabled = !works; every.Content = works ? "Updating" : "Update all"; }
            if (toldLast == title.Text) return;
            toldLast = title.Text;
            var peer = UIElementAutomationPeer.CreatePeerForElement(title);
            if (peer != null) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });

        foreach (var one in ready)
        {
            var w = one;
            var offer = hub.UpdateFor(w);
            var row = rows.Find(delegate(Row r) { return r.Id == w.M.Id; });
            UpdateLine(lines, row == null ? null : row.Picture.Source, w.M.Name, offer, w.M.Version, delegate { Flush(); hub.Update(w); },
                delegate { return w.Busy ?? (hub.Waits(w.M.Id) ? "Waiting" : null); }, delegate { return w.Percent; }, delegate { return w.NotUpdated ? w.Problem : null; });
        }
        if (update != null)
            UpdateLine(lines, Icon, "Pill Hub", update, Hub.Version, delegate { Flush(); hub.UpdateHub(); },
                delegate { return hub.HubUpdating ? "Updating" : hub.Waits("hub") ? "Waiting" : null; }, delegate { return hub.HubPercent; }, delegate { return hub.HubProblem; });

        if (done.Count > 0)
        {
            var news = Group("Just updated", null);
            foreach (var item in done) Put(news, Line(item.Name, string.IsNullOrEmpty(item.Notes) ? "Your settings are as before." : item.Notes, null, false));
        }

        var how = Group("How updates come", null);
        Put(how, Line("Look for updates by itself", "When Pill Hub starts and every 6 hours. Off, only \"Check now\" looks.", Choice(hub.Config.Looks, delegate(bool on) { hub.Config.Looks = on; hub.Do(hub.Config.Save); Later(Refresh); }), false));
        Put(how, Line("Install pill updates by itself", "Otherwise you get a notice and choose when.", Choice(hub.Config.AutoUpdate, delegate(bool on) { hub.Config.AutoUpdate = on; hub.Do(hub.Config.Save); }), false));
        Put(how, Line("Preview versions", "You get new versions before everybody else. They can have faults. Switch it off, and you keep what you have until a newer version is out for all.",
            Choice(hub.Config.Previews, delegate(bool on) { hub.Config.Previews = on; hub.Do(hub.Config.Save); hub.CheckNow(); }), false));
    }

    // One update: what it is, and at its end a button or how far it is. "busy" says what is being done now, or null.
    void UpdateLine(StackPanel lines, ImageSource picture, string name, Offer offer, Version have, Action run, Func<string> busy, Func<int> percent, Func<string> problem)
    {
        var state = Text("", 12.5, "AccentInk", true);
        var button = Button("", "Main", null);
        button.Click += delegate { if (busy() == null) run(); };
        AutomationProperties.SetName(button, "Update " + name);
        var bar = new ProgressBar { Maximum = 100, Width = 96, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(bar, name + ", how far the update is");
        var end = new Grid { MinWidth = 96 };
        end.Children.Add(button);
        end.Children.Add(bar);
        var line = PillLine(picture, name + " " + offer.Version, "", state, end);
        var about = (TextBlock)((StackPanel)line.Children[2]).Children[1];
        about.LineHeight = 17;
        Put(lines, line);
        moving.Add(delegate
        {
            string now = busy(), wrong = now == null ? problem() : null;
            int far = percent();
            bool counted = now != null && now.StartsWith("Updating") && far > 0;
            state.Text = now == null ? wrong != null ? "Not updated" : "" : counted ? far >= 100 ? "Installing" : far + "%" : now;
            state.SetResourceReference(TextBlock.ForegroundProperty, wrong != null ? "Warn" : "AccentInk");
            about.Text = wrong ?? (string.IsNullOrEmpty(offer.Notes) ? "You have " + have + "." : offer.Notes + (offer.Notes.EndsWith(".") ? "" : ".") + " You have " + have + ".");
            button.Content = wrong != null ? "Try again" : "Update";
            button.Visibility = now == null ? Visibility.Visible : Visibility.Hidden; // its room stays
            bar.Visibility = now == null ? Visibility.Hidden : Visibility.Visible;
            bar.Value = counted ? Math.Min(100, far) : 0;
        });
    }

    // everything for somebody who needs help, in one place
    void HelpPage()
    {
        bool log = System.IO.File.Exists(Log.File);
        string state = "hub/Help/" + log;
        if (shown == state) return;
        Clear(state);
        var lines = Group("Help", "When something is new, or does not work.");
        Put(lines, Line("The guide", "How to place, stack and change your pills. You do it with your own pills, and can put everything back at the end.", Button("Start", "Plain", ShowGuide), "Start the guide"));
        Put(lines, Line("Something does not work?", "Write down what happened. You see everything before it goes anywhere.", Button("Report a problem", "Plain", ShowReport), null));
        var open = Button("Open the log", "Plain", delegate { Open(Log.File); });
        open.IsEnabled = log;
        Put(lines, Line("What Pill Hub wrote down", log ? "Its starts, updates and faults. The file is only on this PC." : "Nothing yet. Faults and updates are written down here, only on this PC.", open, null));
        Button copy = null;
        copy = Button("Copy", "Plain", delegate
        {
            try { Clipboard.SetDataObject("Pill Hub " + Report.Build, true); copy.Content = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { Say("It was not copied", "Another program is using the clipboard. Try again."); }
        });
        Put(lines, Line("Pill Hub " + Hub.Version, "The exact version is useful when you ask for help.", copy, "Copy the version"));
        Put(lines, Line("What is new", "The changes of every version, in your browser.", Button("Open the page", "Plain", delegate { Open(Installed.Page + "/blob/main/CHANGELOG.md"); }), "Open the page with what is new"));
    }

    Line Line(string label, string help, Button button, string spoken)
    {
        if (spoken != null) AutomationProperties.SetName(button, spoken);
        return Line(label, help, button, false);
    }
}
