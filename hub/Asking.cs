// The question a pill needs answered before it can show anything right.
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

partial class HubWindow
{
    // The settings that are asked for and were never saved: none for a pill that was set up before.
    List<Setting> Asked(Widget w, Part part)
    {
        var all = w.M.Settings.FindAll(delegate(Setting s) { return part.SetupKeys.Contains(s.Key) && (s.Part == null || s.Part == part.Id); });
        return all.Exists(delegate(Setting s) { return !SettingsFile.Has(w.Folder, s); }) ? all : new List<Setting>();
    }

    void AskSetup(Widget w, Part part, List<Setting> asked)
    {
        var values = new Dictionary<Setting, string>();
        var box = new StackPanel();
        box.Children.Add(Heading(part.SetupTitle, 21, AutomationHeadingLevel.Level1));
        var words = Text(part.SetupText, 14, "Muted", false);
        words.LineHeight = 21;
        words.Margin = new Thickness(0, 8, 0, 16);
        box.Children.Add(words);
        foreach (var s in asked)
        {
            var setting = s;
            values[s] = ValueOf(w, s);
            var name = Text(s.Label, 13, "Ink", false);
            name.Margin = new Thickness(0, 0, 0, 6);
            box.Children.Add(name);
            var control = Editor(s, values[s], false, delegate(string v) { values[setting] = v; });
            AutomationProperties.SetName(control, s.Label);
            control.Margin = new Thickness(0, 0, 0, 18);
            box.Children.Add(control);
        }
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        line.Children.Add(Button("Later", "Plain", delegate { Uncover(); }));
        var save = Button("Save", "Main", delegate
        {
            Uncover();
            foreach (var pair in values) QueueValue(w, pair.Key, pair.Value);
            Flush();
        });
        save.Margin = new Thickness(8, 0, 0, 0);
        line.Children.Add(save);
        box.Children.Add(line);
        Cover(box, save);
    }
}
