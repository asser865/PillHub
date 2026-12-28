// How the pills look on the taskbar: the settings that all of them have, on the page "Look" of each and, for all together, in
// the settings. One program may show more than one pill, and each pill keeps its own settings file.
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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

    static readonly string[] LookOrder = { "colour", "back", "size", "letters", "contrast", "outline" }; // on every page about it
    bool chose; // something was just chosen on the page, so it is drawn anew also with the keyboard in a field

    // how all pills look together; one alone is changed on its own page
    void LookPage()
    {
        var pills = hub.Looks();
        var state = new StringBuilder("hub/" + LookTab + "/");
        foreach (var pill in pills)
        {
            state.Append('|').Append(pill.Id).Append('=').Append(pill.Part.Name);
            foreach (var field in pill.Fields.Values) state.Append(';').Append(ValueOf(pill.Program, field));
        }
        string now = state.ToString();
        if (now == shown || !chose && Page(shown) == "hub/" + LookTab && IsUsed()) return;
        chose = false;
        Clear(now);
        var lines = Group("Look of all pills", "This changes every pill. To change only one, open that pill.");
        foreach (string key in LookOrder)
        {
            string field = key;
            var having = pills.FindAll(p => p.Fields.ContainsKey(field));
            if (having.Count == 0) continue;
            var first = having[0].Fields[key];
            var values = having.ConvertAll(p => ValueOf(p.Program, p.Fields[field]));
            bool mixed = !values.TrueForAll(v => v == values[0]); // then no value is shown: it would be wrong for some
            Put(lines, Line(first.Label, mixed ? "Mixed now. A choice makes them the same." : first.Help, Editor(first, values[0], mixed, v => ForAll(field, v)), true));
        }
    }

    // several quick changes are written together, as on the page of one pill
    void ForAll(string key, string value)
    {
        foreach (var pill in hub.Looks())
        {
            Setting field;
            if (pill.Fields.TryGetValue(key, out field)) QueueValue(pill.Program, field, value);
        }
        save.Stop();
        save.Start();
        if (Mouse.LeftButton == MouseButtonState.Pressed && Keyboard.FocusedElement is Slider) return; // it is being pulled, and stays under the hand
        chose = true;
        Later(RefreshPage);
    }
}
