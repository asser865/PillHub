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
}

// A pill that can be switched on by itself. Most widgets have one; NetSpeedPill has two in one program.
class Part
{
    public string Id, Name, Description, Preview, Icon;
    public string Flag; // a file in the widget's folder that hides this one
    public string Window; // the title of its window on the taskbar, when the program shows several
    public List<string> Quick = new List<string>(); // what its right-click menu has, so that nobody looks for it here
}

class Manifest
{
    static readonly Regex GoodId = new Regex("^[a-z0-9][a-z0-9-]{1,40}$");

    public string Id, Name, Description, Exe, Args, QuitArgs, QuitWindow, Icon, OpenLabel, OpenArgs, Hint, Process;
    public Version Version, MinHub;
    public int MinWindows;
    public List<Part> Parts = new List<Part>();
    public List<Setting> Settings = new List<Setting>();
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
                Quick = Js.Texts(p, "quick")
            });
        if (m.Parts.Count == 0)
            m.Parts.Add(new Part { Id = "", Name = m.Name, Description = m.Description, Preview = Inside(Js.Text(d, "preview"), "preview"), Quick = Js.Texts(d, "quick") });
        if (m.Parts.Count > 1)
            foreach (var p in m.Parts)
                if (p.Flag == null) throw new HubException("widget.json: each of several pills needs \"hiddenBy\".");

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

    public static string Read(string folder, Setting s)
    {
        string path = PathOf(folder, s);
        try
        {
            if (!File.Exists(path)) return s.Default;
            if (s.Style == "text") return File.ReadAllText(path, Encoding.UTF8).Trim();
            string found = null;
            foreach (var line in Lines(path))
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
        value = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        string path = PathOf(folder, s);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (s.Style == "text") { Replace(path, new[] { value }); return; }
        var lines = Lines(path);
        foreach (var other in s.Clears) Put(lines, other, null);
        Put(lines, s.Key, value.Length == 0 && s.Kind == "color" ? null : value);
        Replace(path, lines);
    }

    // never leaves half a file behind
    public static void Replace(string path, IEnumerable<string> lines)
    {
        string temp = path + ".new";
        File.WriteAllLines(temp, lines, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }
}

// What the hub remembers, in hub.json next to it.
class Config
{
    readonly string file;
    public readonly HashSet<string> Enabled = new HashSet<string>();
    public bool AutoUpdate;
    public bool Welcomed;
    public int Width, Height; // of the window, as the user left it
    public string Told = ""; // the updates a notice was already shown for

    public Config(string file) { this.file = file; }

    public void Load()
    {
        if (!File.Exists(file)) return;
        try
        {
            var d = Js.Parse(File.ReadAllText(file, Encoding.UTF8));
            foreach (var id in Js.Texts(d, "enabled")) Enabled.Add(id);
            AutoUpdate = Js.Flag(d, "autoUpdate", false);
            Welcomed = Js.Flag(d, "welcomed", false);
            Told = Js.Text(d, "told", "");
            Width = Js.Number(d, "width", 0);
            Height = Js.Number(d, "height", 0);
        }
        catch (HubException e) { Log.Write(e); }
    }

    public void Save()
    {
        var d = new Dictionary<string, object>();
        d["enabled"] = new List<string>(Enabled);
        d["autoUpdate"] = AutoUpdate;
        d["welcomed"] = Welcomed;
        d["told"] = Told;
        if (Width > 0) { d["width"] = Width; d["height"] = Height; }
        try { SettingsFile.Replace(file, new[] { Js.Write(d) }); }
        catch (IOException e) { Log.Write(e); }
        catch (UnauthorizedAccessException e) { Log.Write(e); }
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
