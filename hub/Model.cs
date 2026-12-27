// What a pill says about itself (widget.json), the settings it keeps, and what the hub remembers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// A problem whose message is meant for the user.
class HubException : Exception
{
    public HubException(string message) : base(message) { }
}

static class Js
{
    static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }; }

    public static Dictionary<string, object> Parse(string text)
    {
        object found;
        try { found = Serializer().DeserializeObject(text); }
        catch (ArgumentException) { throw new HubException("The file is not valid JSON."); }
        catch (InvalidOperationException) { throw new HubException("The file is not valid JSON."); }
        catch (FormatException) { throw new HubException("The file is not valid JSON."); } // a damaged \u letter
        catch (OverflowException) { throw new HubException("The file is not valid JSON."); }
        var result = found as Dictionary<string, object>;
        if (result == null) throw new HubException("The file is not valid JSON.");
        return result;
    }

    public static string Write(object data) { return Serializer().Serialize(data); }

    static object Get(IDictionary<string, object> d, string key)
    {
        object v;
        return d != null && d.TryGetValue(key, out v) ? v : null;
    }

    public static string Text(IDictionary<string, object> d, string key, string usual)
    {
        object v = Get(d, key);
        if (v is bool) return (bool)v ? "1" : "0";
        return v == null ? usual : Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    public static string Text(IDictionary<string, object> d, string key) { return Text(d, key, null); }

    public static int Number(IDictionary<string, object> d, string key, int usual)
    {
        int n;
        return int.TryParse(Text(d, key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : usual;
    }

    public static bool Flag(IDictionary<string, object> d, string key, bool usual)
    {
        object v = Get(d, key);
        return v is bool ? (bool)v : usual;
    }

    public static Dictionary<string, object> Child(IDictionary<string, object> d, string key) { return Get(d, key) as Dictionary<string, object>; }

    public static List<Dictionary<string, object>> Children(IDictionary<string, object> d, string key)
    {
        var result = new List<Dictionary<string, object>>();
        var list = Get(d, key) as IEnumerable;
        if (list != null && !(list is string))
            foreach (var item in list)
            {
                var child = item as Dictionary<string, object>;
                if (child != null) result.Add(child);
            }
        return result;
    }

    public static List<string> Texts(IDictionary<string, object> d, string key)
    {
        var result = new List<string>();
        var list = Get(d, key) as IEnumerable;
        if (list != null && !(list is string))
            foreach (var item in list)
                if (item is string) result.Add((string)item);
        return result;
    }
}

class Option
{
    public string Value, Label;
}

// One thing the user can change about a pill. The hub draws it and writes the answer into the pill's own file.
class Setting
{
    public string Key, Label, Help, Kind, File, Style, Default, Unit, Part;
    public string Group; // settings with the same one stand together under it
    public int Min, Max, Step;
    public List<Option> Options = new List<Option>();
    public List<string> Clears = new List<string>(); // other keys to forget when this one changes
    public string Needs; // another setting of the same pill: this one only does something while that one is
    public List<string> NeedsOneOf = new List<string>(); // one of these
}

// A pill that can be switched on by itself. Most widgets have one; NetSpeedPill has two in one program.
class Part
{
    public string Id, Name, Description, Preview, Icon;
    public string Flag; // a file in the widget's folder that hides this one
    public string Window; // the title of its window on the taskbar, when the program shows several
    public List<Option> Uses = new List<Option>(); // how it works: "Click" and what that does
    public string SetupTitle, SetupText;           // asked when it is first switched on, see "setup" in widget.json
    public List<string> SetupKeys = new List<string>(); // the settings that are asked for
}

class Manifest
{
    static readonly Regex GoodId = new Regex("^[a-z0-9][a-z0-9-]{1,40}$");

    public string Id, Name, Description, Exe, Args, QuitArgs, QuitWindow, Icon, OpenLabel, OpenArgs, Hint, Process;
    public Version Version, MinHub;
    public int MinWindows;
    public List<Part> Parts = new List<Part>();
    public List<Setting> Settings = new List<Setting>();
    public Dictionary<string, string> Groups = new Dictionary<string, string>(); // a group of settings, and what it is for
    public List<string> Data = new List<string>();  // the user's files next to the program
    public List<string> Files = new List<string>(); // what the package brought

    public static Version ReadVersion(string text)
    {
        Version v;
        if (text == null || !Version.TryParse(text.IndexOf('.') < 0 ? text + ".0" : text, out v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); // 1.2 and 1.2.0 are the same
    }

    // a file inside the widget's own folder, and nowhere else
    public static bool IsInside(string path)
    {
        if (string.IsNullOrEmpty(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOf(':') >= 0) return false;
        path = path.Replace('/', '\\');
        if (path[0] == '\\') return false;
        foreach (var piece in path.Split('\\'))
            if (piece.Length == 0 || piece == "." || piece == ".." || piece.EndsWith(" ") || piece.EndsWith(".")) return false;
        return true;
    }

    // settings may also live in the user's application data
    static bool IsGoodSettingsFile(string path)
    {
        foreach (var start in new[] { "%APPDATA%\\", "%LOCALAPPDATA%\\" })
            if (path != null && path.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return IsInside(path.Substring(start.Length));
        return IsInside(path);
    }

    static string Inside(string path, string what)
    {
        if (path != null && !IsInside(path)) throw new HubException("widget.json: \"" + what + "\" has to be a file inside the pill's folder.");
        return path == null ? null : path.Replace('/', '\\');
    }

    static List<Option> ReadUses(Dictionary<string, object> of)
    {
        var uses = new List<Option>();
        foreach (var u in Js.Children(of, "uses")) uses.Add(new Option { Value = Js.Text(u, "what", ""), Label = Js.Text(u, "does", "") });
        return uses;
    }

    public static Manifest Parse(string json)
    {
        var d = Js.Parse(json);
        var m = new Manifest
        {
            Id = Js.Text(d, "id"),
            Name = Js.Text(d, "name"),
            Description = Js.Text(d, "description", ""),
            Version = ReadVersion(Js.Text(d, "version")),
            MinHub = ReadVersion(Js.Text(d, "minHub")),
            MinWindows = Js.Number(d, "minWindows", 0),
            Exe = Inside(Js.Text(d, "exe"), "exe"),
            Args = Js.Text(d, "args", ""),
            QuitArgs = Js.Text(d, "quitArgs"),
            QuitWindow = Js.Text(d, "quitWindow"),
            Icon = Inside(Js.Text(d, "icon"), "icon"),
            Hint = Js.Text(d, "hint"),
            Data = Js.Texts(d, "data"),
            Files = Js.Texts(d, "files")
        };
        if (m.Id == null || !GoodId.IsMatch(m.Id)) throw new HubException("widget.json: \"id\" has to be 2 to 41 small letters, digits or dashes.");
        if (string.IsNullOrWhiteSpace(m.Name)) throw new HubException("widget.json: \"name\" is missing.");
        if (m.Version == null) throw new HubException("widget.json: \"version\" has to look like 1.0.0.");
        if (m.Exe == null || !m.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new HubException("widget.json: \"exe\" has to name the program.");
        foreach (var file in m.Data) Inside(file, "data");
        foreach (var file in m.Files) Inside(file, "files");
        m.Process = Path.GetFileNameWithoutExtension(m.Exe);

        var open = Js.Child(d, "open");
        if (open != null)
        {
            m.OpenLabel = Js.Text(open, "label", "Open");
            m.OpenArgs = Js.Text(open, "args", "");
        }

        foreach (var p in Js.Children(d, "pills"))
            m.Parts.Add(new Part
            {
                Id = Js.Text(p, "id", ""),
                Name = Js.Text(p, "name", m.Name),
                Description = Js.Text(p, "description", m.Description),
                Preview = Inside(Js.Text(p, "preview"), "preview"),
                Icon = Inside(Js.Text(p, "icon"), "icon"),
                Flag = Inside(Js.Text(p, "hiddenBy"), "hiddenBy"),
                Window = Js.Text(p, "window"),
                Uses = ReadUses(p)
            });
        int each = 0;
        foreach (var p in Js.Children(d, "pills")) ReadSetup(m.Parts[each++], p);
        if (m.Parts.Count == 0)
            m.Parts.Add(new Part { Id = "", Name = m.Name, Description = m.Description, Preview = Inside(Js.Text(d, "preview"), "preview"), Uses = ReadUses(d) });
        if (each == 0) ReadSetup(m.Parts[0], d);
        if (m.Parts.Count > 1)
            foreach (var p in m.Parts)
                if (p.Flag == null) throw new HubException("widget.json: each of several pills needs \"hiddenBy\".");

        foreach (var g in Js.Children(d, "groups")) m.Groups[Js.Text(g, "name", "")] = Js.Text(g, "about", "");
        foreach (var s in Js.Children(d, "settings"))
        {
            var setting = new Setting
            {
                Key = Js.Text(s, "key", ""),
                Label = Js.Text(s, "label", Js.Text(s, "key", "")),
                Help = Js.Text(s, "help"),
                Kind = Js.Text(s, "type", "text"),
                File = Js.Text(s, "file", "settings.ini").Replace('/', '\\'),
                Style = Js.Text(s, "style", "ini"),
                Default = Js.Text(s, "default", ""),
                Unit = Js.Text(s, "unit", ""),
                Part = Js.Text(s, "pill"),
                Group = Js.Text(s, "group", ""),
                Min = Js.Number(s, "min", 0),
                Max = Js.Number(s, "max", 100),
                Step = Math.Max(1, Js.Number(s, "step", 1)),
                Clears = Js.Texts(s, "clears")
            };
            var needs = Js.Child(s, "needs");
            if (needs != null)
            {
                setting.Needs = Js.Text(needs, "key");
                setting.NeedsOneOf = Js.Texts(needs, "is");
            }
            if (!IsGoodSettingsFile(setting.File)) throw new HubException("widget.json: the setting \"" + setting.Label + "\" points outside the pill's folder.");
            foreach (var o in Js.Children(s, "options"))
                setting.Options.Add(new Option { Value = Js.Text(o, "value", ""), Label = Js.Text(o, "label", Js.Text(o, "value", "")) });
            foreach (var o in Js.Texts(s, "options")) setting.Options.Add(new Option { Value = o, Label = o });
            if (setting.Kind == "toggle" && setting.Options.Count != 2)
                setting.Options = new List<Option> { new Option { Value = "0" }, new Option { Value = "1" } }; // off, on
            m.Settings.Add(setting);
        }
        return m;
    }

    static void ReadSetup(Part part, Dictionary<string, object> from)
    {
        var setup = Js.Child(from, "setup");
        if (setup == null) return;
        part.SetupTitle = Js.Text(setup, "title", part.Name);
        part.SetupText = Js.Text(setup, "text", "");
        part.SetupKeys = Js.Texts(setup, "keys");
    }

    public static Manifest Read(string folder)
    {
        return Parse(File.ReadAllText(Path.Combine(folder, "widget.json"), Encoding.UTF8));
    }
}

// Reads and writes the pills' own settings files: "key=value" lines, or one value filling the whole file.
// Everything else in the file stays as it is.
static class SettingsFile
{
    public static string PathOf(string folder, Setting s)
    {
        return s.File.StartsWith("%") ? Environment.ExpandEnvironmentVariables(s.File) : Path.Combine(folder, s.File);
    }

    static string KeyOf(string line)
    {
        line = line.Trim();
        int eq = line.IndexOf('=');
        return eq <= 0 || line[0] == ';' || line[0] == '#' || line[0] == '[' ? null : line.Substring(0, eq).Trim();
    }

    static List<string> Lines(string path)
    {
        return File.Exists(path) ? new List<string>(File.ReadAllLines(path, Encoding.UTF8)) : new List<string>();
    }

    sealed class Kept { public DateTime Written; public long Length; public string Text; }
    static readonly Dictionary<string, Kept> kept = new Dictionary<string, Kept>(StringComparer.OrdinalIgnoreCase);

    // The window reads its settings every two seconds. A file is opened again only when it was written since: asking for
    // its date costs next to nothing, while opening it makes an antivirus read it too. Null when there is none.
    static string Text(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        DateTime written = file.LastWriteTimeUtc;
        long length = file.Length;
        Kept old;
        lock (kept) if (kept.TryGetValue(path, out old) && old.Written == written && old.Length == length) return old.Text;
        string text = SafeFile.ReadText(path);
        // one written a moment ago could be written again without its date moving on, so it is not kept yet
        lock (kept)
            if (DateTime.UtcNow - written > TimeSpan.FromSeconds(2)) kept[path] = new Kept { Written = written, Length = length, Text = text };
            else kept.Remove(path);
        return text;
    }

    // whether it was ever saved; "yes" when the file cannot be read, so that nobody is asked twice
    public static bool Has(string folder, Setting s)
    {
        try
        {
            string text = Text(PathOf(folder, s));
            if (text == null) return false;
            if (s.Style == "text") return true;
            using (var lines = new StringReader(text))
                for (string line; (line = lines.ReadLine()) != null; )
                    if (string.Equals(KeyOf(line), s.Key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public static string Read(string folder, Setting s)
    {
        string path = PathOf(folder, s);
        try
        {
            string text = Text(path);
            if (text == null) return s.Default;
            if (s.Style == "text") return text.Trim();
            string found = null;
            using (var lines = new StringReader(text))
                for (string line; (line = lines.ReadLine()) != null; )
                    if (string.Equals(KeyOf(line), s.Key, StringComparison.OrdinalIgnoreCase)) found = line.Substring(line.IndexOf('=') + 1).Trim();
            return found ?? s.Default;
        }
        catch (IOException) { return s.Default; }
        catch (UnauthorizedAccessException) { return s.Default; }
    }

    static void Put(List<string> lines, string key, string value)
    {
        int at = lines.FindIndex(delegate(string l) { return string.Equals(KeyOf(l), key, StringComparison.OrdinalIgnoreCase); });
        if (value == null)
        {
            lines.RemoveAll(delegate(string l) { return string.Equals(KeyOf(l), key, StringComparison.OrdinalIgnoreCase); });
            return;
        }
        if (at < 0) lines.Add(key + "=" + value);
        else lines[at] = lines[at].Substring(0, lines[at].IndexOf('=')).Trim() + "=" + value;
    }

    // an empty answer to a colour means "automatic": the line goes away
    public static void Write(string folder, Setting s, string value)
    {
        WriteAll(folder, new Dictionary<Setting, string> { { s, value } });
    }

    // One swap per file, even when all four appearance values are copied together.
    public static void WriteAll(string folder, Dictionary<Setting, string> changes)
    {
        var files = new Dictionary<string, List<Setting>>(StringComparer.OrdinalIgnoreCase);
        foreach (Setting s in changes.Keys)
        {
            string path = PathOf(folder, s);
            if (!files.ContainsKey(path)) files.Add(path, new List<Setting>());
            files[path].Add(s);
        }
        foreach (var file in files)
        {
            string path = file.Key;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SafeFile.Edit(path, delegate
            {
                var lines = Lines(path);
                foreach (Setting s in file.Value)
                {
                    string value = (changes[s] ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                    if (s.Style == "text") { lines.Clear(); lines.Add(value); continue; }
                    foreach (var other in s.Clears) Put(lines, other, null);
                    Put(lines, s.Key, value.Length == 0 && s.Kind == "color" ? null : value);
                }
                Replace(path, lines);
            });
        }
    }

    public static void Replace(string path, IEnumerable<string> lines) { Replace(path, lines, null); }

    // Never leaves half a file behind, not even when the power goes: it is on the disk before it takes the old one's place.
    public static void Replace(string path, IEnumerable<string> lines, string keepOldAs)
    {
        string temp = path + ".new";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            var text = new StreamWriter(file, new UTF8Encoding(false));
            foreach (var line in lines) text.WriteLine(line);
            text.Flush();
            file.Flush(true);
        }
        if (keepOldAs == null) { SafeFile.Swap(temp, path); return; }
        for (int tries = 1; ; tries++)
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, keepOldAs); else File.Move(temp, path);
                return;
            }
            catch (Exception e)
            {
                // a pill that runs may be reading or writing it; that takes a moment
                if (tries == 8 || !(e is IOException || e is UnauthorizedAccessException)) { File.Delete(temp); throw; }
                System.Threading.Thread.Sleep(10 * tries);
            }
    }
}

// What the hub remembers, in hub.json next to it, and how that was the time before, in hub.json.before.
class Config
{
    readonly string file, before;
    readonly object gate = new object();
    volatile HashSet<string> enabled = new HashSet<string>(); // replaced as a whole, because the window reads it meanwhile
    public volatile string[] Look = new string[0]; // the pills that "Appearance" changes, by program and part; none: all
    public bool AutoUpdate;
    public bool Toured; // the short tour was seen
    public int Width, Height; // of the window, as the user left it
    public string Told = ""; // the updates a notice was already shown for
    public string Failed = ""; // the versions that did not run here, so that they are not tried again by themselves

    public Config(string file) { this.file = file; before = file + ".before"; }

    // is this pill switched on?
    public bool IsOn(string id) { return enabled.Contains(id); }

    public void Turn(string id, bool on)
    {
        lock (gate)
        {
            var now = new HashSet<string>(enabled);
            if (!(on ? now.Add(id) : now.Remove(id))) return;
            enabled = now;
        }
        Save();
    }

    public void Load()
    {
        if (!File.Exists(file)) return;
        string text = TextOf(file);
        if (Take(text))
        {
            // a hub from before did not keep one
            try { if (!File.Exists(before)) File.Copy(file, before); }
            catch (IOException e) { Log.Write(e.Message); }
            catch (UnauthorizedAccessException e) { Log.Write(e.Message); }
            return;
        }
        if (!Take(TextOf(before))) return;
        Log.Write("hub.json could not be read, so it is again as it was before the last change.");
        if (text != null) Save(); // a damaged one is mended; one that is only in use is let be
    }

    // null when it cannot be read: a scanner or a backup may be at it, so it is tried for two seconds
    static string TextOf(string path)
    {
        for (int i = 0; File.Exists(path); i++)
            try { return File.ReadAllText(path, Encoding.UTF8); }
            catch (IOException e) { if (i == 10) { Log.Write(e.Message); return null; } System.Threading.Thread.Sleep(200); }
            catch (UnauthorizedAccessException e) { Log.Write(e.Message); return null; }
        return null;
    }

    bool Take(string text)
    {
        if (text == null) return false;
        try
        {
            var d = Js.Parse(text);
            enabled = new HashSet<string>(Js.Texts(d, "enabled"));
            Look = Js.Texts(d, "look").ToArray();
            AutoUpdate = Js.Flag(d, "autoUpdate", false);
            Toured = Js.Flag(d, "toured", false);
            Told = Js.Text(d, "told", "");
            Failed = Js.Text(d, "failed", "");
            Width = Js.Number(d, "width", 0);
            Height = Js.Number(d, "height", 0);
            return true;
        }
        catch (HubException e) { Log.Write("hub.json: " + e.Message); return false; }
    }

    public void Save()
    {
        lock (gate)
        {
            var d = new Dictionary<string, object>();
            d["enabled"] = new List<string>(enabled);
            d["autoUpdate"] = AutoUpdate;
            if (Toured) d["toured"] = true;
            if (Look.Length > 0) d["look"] = Look;
            d["told"] = Told;
            if (Failed.Length > 0) d["failed"] = Failed;
            if (Width > 0) { d["width"] = Width; d["height"] = Height; }
            try { SettingsFile.Replace(file, new[] { Js.Write(d) }, before); }
            catch (IOException e) { Log.Write(e); }
            catch (UnauthorizedAccessException e) { Log.Write(e); }
        }
    }
}

static class Log
{
    public static string File;
    static readonly object gate = new object();

    public static void Write(Exception e) { Write(e.ToString()); }

    public static void Write(string text)
    {
        if (File == null) return;
        lock (gate)
            try
            {
                if (System.IO.File.Exists(File) && new FileInfo(File).Length > 200000) System.IO.File.Delete(File);
                System.IO.File.AppendAllText(File, DateTime.Now.ToString("s") + "  " + text + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
    }
}
