// What goes wrong, or is worth knowing afterwards: one line for each event, which people and programs can read.
// The parts of a line stand between tabs: time, version of the program, build of Windows, component, kind, text.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

static class Journal
{
    // the kinds of failures that are told apart; everything else is a "note"
    public const string Note = "note", Error = "error", PillCrash = "pill-crash", PillHang = "pill-hang", PillStart = "pill-start", AppCrash = "app-crash", Update = "update";

    public const int Most = 200000; // bytes; then the older half goes, so what came before a failure is still there

    static readonly object gate = new object();

    public static void Write(string file, string version, string part, string kind, string text)
    {
        string line = Line(DateTimeOffset.Now, version, part, kind, text);
        lock (gate)
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length + line.Length > Most) Shorten(file);
                File.AppendAllText(file, line, new UTF8Encoding(false));
            }
            catch (IOException) { } // a log must not cause a problem itself
            catch (UnauthorizedAccessException) { }
    }

    internal static string Line(DateTimeOffset when, string version, string part, string kind, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length > 8000) text = text.Substring(0, 8000) + " (shortened)";
        return string.Join("\t", new[] { when.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture), One(version),
            Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture), One(part), One(kind), One(text) }) + "\r\n";
    }

    // all on one line: the lines of an error stand between bars
    static string One(string s)
    {
        return (s ?? "").Replace("\r\n", " | ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
    }

    static void Shorten(string file)
    {
        string text = File.ReadAllText(file, Encoding.UTF8);
        int from = text.IndexOf('\n', text.Length / 2) + 1;
        string fresh = file + ".new";
        File.WriteAllText(fresh, from > 0 ? text.Substring(from) : "", new UTF8Encoding(false));
        SafeFile.Swap(fresh, file);
    }

    // The parts of a line, or null for a line of a version before.
    public static string[] Read(string line)
    {
        var parts = line.TrimEnd('\r', '\n').Split('\t');
        DateTimeOffset when;
        return parts.Length == 6 && DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out when) ? parts : null;
    }
}
