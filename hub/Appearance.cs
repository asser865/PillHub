// The page "Appearance": how the pills look on the taskbar, for all of them or for the ones picked. Only here: the pages of
// the pills have no such section. One program may show more than one pill, and each pill keeps its own settings file.
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

sealed class PillLook
{
    public Widget Program;
    public Part Part;
    public readonly Dictionary<string, Setting> Fields = new Dictionary<string, Setting>();
    public string Id { get { return Program.M.Id + (Part.Id.Length == 0 ? "" : "/" + Part.Id); } }
    public static bool Includes(Setting s)
    {
        return s.Group == "Appearance" && s.Style == "ini" &&
            (s.Key == "back" || s.Key == "contrast" || s.Key == "outline" || s.Key == "size" || s.Key == "letters" || s.Key == "colour");
    }
}

partial class Hub
{
    public List<PillLook> Looks()
    {
        var result = new List<PillLook>();
        foreach (var w in Widgets)
            foreach (var part in w.M.Parts)
            {
                var pill = new PillLook { Program = w, Part = part };
                foreach (var s in w.M.Settings)
                    if ((s.Part == null || s.Part == part.Id) && PillLook.Includes(s)) pill.Fields[s.Key] = s;
                if (pill.Fields.Count != 0) result.Add(pill);
            }
        return result;
    }
}

partial class HubWindow
{
    // An edit remains visible while the worker saves it, even when the user goes straight to a different page.
    readonly Dictionary<Setting, string> saving = new Dictionary<Setting, string>();
    string ValueOf(Widget w, Setting setting)
    {
        string value;
        Dictionary<Setting, string> changes;
        if (pending.TryGetValue(w, out changes) && changes.TryGetValue(setting, out value)) return value;
        return saving.TryGetValue(setting, out value) ? value : SettingsFile.Read(w.Folder, setting);
    }

    void QueueValue(Widget w, Setting field, string value)
    {
        Dictionary<Setting, string> changes;
        if (!pending.TryGetValue(w, out changes)) pending.Add(w, changes = new Dictionary<Setting, string>());
        changes[field] = value;
    }

    // The sections of the page: name, what it is about, and the settings in the order they are shown.
    static readonly string[][] LookSections =
    {
        new[] { "Text", "The words and numbers.", "size", "letters", "colour", "contrast", "outline" },
        new[] { "Background", "Automatic adds one only when needed.", "back" }
    };

    bool chose; // something was just chosen on the page, so it is drawn anew at once, also with the keyboard in a field

    // the pills that a change is for: those picked, or all of them when none is
    List<PillLook> Chosen(List<PillLook> pills)
    {
        var picked = hub.Config.Look;
        var chosen = pills.FindAll(p => Array.IndexOf(picked, p.Id) >= 0);
        return chosen.Count > 0 ? chosen : pills;
    }

    void AppearancePage()
    {
        var pills = hub.Looks();
        if (pills.Count == 0) { MorePage(); return; }
        bool picking = hub.Config.Look.Length > 0;
        var chosen = Chosen(pills);
        var state = new StringBuilder("appearance/").Append(picking);
        foreach (var pill in pills)
        {
            state.Append('|').Append(pill.Id).Append('=').Append(pill.Part.Name).Append(chosen.Contains(pill));
            foreach (var field in pill.Fields.Values) state.Append(';').Append(ValueOf(pill.Program, field));
        }
        string now = state.ToString();
        if (now == shown || !chose && Page(shown) == "appearance" && IsUsed()) return;
        chose = false;
        Clear(now);
        Introduce("Appearance", "How your pills look on the taskbar. A change shows there at once.", null);
        PickPills(pills, chosen, picking);
        foreach (var section in LookSections)
        {
            StackPanel lines = null;
            for (int i = 2; i < section.Length; i++)
            {
                string key = section[i];
                var having = chosen.FindAll(p => p.Fields.ContainsKey(key));
                if (having.Count == 0) continue;
                var field = having[0].Fields[key];
                var values = having.ConvertAll(p => ValueOf(p.Program, p.Fields[key]));
                bool mixed = !values.TrueForAll(v => v == values[0]); // then no value is shown: it would be wrong for some
                if (lines == null) lines = Group(section[0], section[1]);
                var control = Editor(field, values[0], mixed, v => ForChosen(key, v));
                Put(lines, Line(field.Label, mixed ? "Mixed now. A choice makes them the same." : field.Help, control, true));
            }
        }
    }

    // the first question of the page: which pills the choices below are for
    void PickPills(List<PillLook> pills, List<PillLook> chosen, bool picking)
    {
        if (pills.Count < 2) return;
        var modes = new Share(false);
        foreach (var mode in new[] { "All pills", "Choose" })
        {
            bool choose = mode == "Choose";
            var button = new RadioButton { Content = mode, Style = (Style)Resources["Segment"], IsChecked = choose == picking };
            AutomationProperties.SetName(button, mode);
            button.Checked += delegate { Pick(choose ? pills.ConvertAll(p => p.Id) : new List<string>()); };
            modes.Children.Add(button);
        }
        var lines = Group("Pills", "Which ones the choices below are for.");
        Put(lines, Line("Change", null, Segments(modes), true));
        if (!picking) return;
        var names = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 10) };
        names.SizeChanged += delegate { names.Columns = names.ActualWidth >= 504 ? 4 : 2; };
        lines.Children.Add(names);
        foreach (var pill in pills)
        {
            bool on = chosen.Contains(pill);
            var box = new CheckBox { Style = (Style)Resources["PillChoice"], Content = pill.Part.Name, IsChecked = on, IsEnabled = !on || chosen.Count > 1 };
            AutomationProperties.SetName(box, pill.Part.Name);
            if (!box.IsEnabled)
            {
                box.ToolTip = "At least one pill stays chosen.";
                ToolTipService.SetShowOnDisabled(box, true);
            }
            string id = pill.Id;
            OnTurn(box, delegate(bool turned)
            {
                var ids = chosen.ConvertAll(p => p.Id);
                if (turned) ids.Add(id); else ids.Remove(id);
                Pick(ids);
            });
            names.Children.Add(box);
        }
    }

    void Pick(List<string> ids)
    {
        hub.Config.Look = ids.ToArray();
        hub.Do(hub.Config.Save);
        chose = true;
        Later(RefreshPage);
    }

    // written at once, one time for each program, so that the taskbar shows it while the page is looked at
    void ForChosen(string key, string value)
    {
        foreach (var pill in Chosen(hub.Looks()))
        {
            Setting field;
            if (pill.Fields.TryGetValue(key, out field)) QueueValue(pill.Program, field, value);
        }
        Flush();
        chose = true;
        Later(RefreshPage);
    }
}
