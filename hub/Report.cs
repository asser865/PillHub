// A report of a problem: what the user wrote and, only when they agree, some facts about this PC and the last lines of the log.
// It is a text that the user reads whole before it goes anywhere. The hub itself sends nothing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

static class Report
{
    public const string Page = Installed.Page + "/issues/new"; // public, and the window says so
    public const int Lines = 60; // of the log

    // "PH-7K2M-4QXD", without signs that look alike. It says nothing about the user or the PC.
    public static string NewNumber()
    {
        const string signs = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
        var some = new byte[8];
        using (var r = RandomNumberGenerator.Create()) r.GetBytes(some);
        string s = new string(some.Select(b => signs[b % signs.Length]).ToArray());
        return "PH-" + s.Substring(0, 4) + "-" + s.Substring(4);
    }

    // the version and the state of the source that this program was made from
    public static string Build
    {
        get
        {
            var all = typeof(Report).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
            return all.Length > 0 ? ((System.Reflection.AssemblyInformationalVersionAttribute)all[0]).InformationalVersion : Hub.Version.ToString();
        }
    }

    public static string Facts(Hub hub)
    {
        var s = new StringBuilder();
        s.AppendLine("Pill Hub " + Build);
        s.AppendLine("Windows " + Environment.OSVersion.Version + (Environment.Is64BitOperatingSystem ? ", 64 bit" : ", 32 bit") + ", .NET " + Environment.Version);
        s.AppendLine("Preview versions: " + (hub.Config.Previews ? "on" : "off"));
        foreach (var w in hub.Widgets)
            s.AppendLine(w.M.Name + " " + w.M.Version + (hub.Config.IsOn(w.M.Id) ? w.Running ? ", on" : ", on but not running" : ", off") + (w.Problem == null ? "" : ": " + w.Problem));
        s.AppendLine().AppendLine("The last lines of the log:");
        var log = LastLines(Path.Combine(hub.Root, "log.txt"));
        foreach (var line in log) s.AppendLine(line.Replace("\t", "  "));
        if (log.Count == 0) s.AppendLine("(none)");
        return Clean(s.ToString().TrimEnd(), Environment.UserName, Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    static List<string> LastLines(string file)
    {
        try
        {
            if (!File.Exists(file)) return new List<string>();
            using (var from = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8))
            {
                var all = from.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return all.Skip(all.Length - Lines).ToList();
            }
        }
        catch (IOException) { return new List<string>(); }
        catch (UnauthorizedAccessException) { return new List<string>(); }
    }

    // Takes out what can name a person, a PC, an account or a place on the internet. Rather too much than too little.
    public static string Clean(string text, string user, string pc, string home)
    {
        if (!string.IsNullOrEmpty(home)) text = Regex.Replace(text, Regex.Escape(home.TrimEnd('\\')), "[home]", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(?i)([a-z]:[\\/]+(?:users|documents and settings)[\\/]+)[^\\/\r\n""]+", "$1[user]");
        text = Regex.Replace(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "[mail]");
        text = Regex.Replace(text, @"(?i)\b(https?://[^/\s""?#]+)[^\s""]*", "$1/[...]"); // the server is useful, the rest can hold keys
        text = Regex.Replace(text, @"\\\\[\w.-]+\\[^\s""]+", "[network folder]");
        text = Regex.Replace(text, @"\b\d{6,}:[\w-]{20,}", "[key]");
        text = Regex.Replace(text, @"(?i)\b(authorization""?\s*[:=]\s*""?)[^\r\n"";,]+", "$1[key]");
        text = Regex.Replace(text, @"(?i)\b(token|key|password|secret|bearer)(""?\s*[:= ]\s*""?)[^\s"",;]+", "$1$2[key]");
        text = Regex.Replace(text, @"\b(?=\w*\d)[\w-]{24,}\b", "[key]");
        text = Regex.Replace(text, @"(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?!\w|\.\w)", "[address]");
        text = Regex.Replace(text, @"(?i)(?<![\w:])(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}(?![\w:])", "[address]");
        text = Regex.Replace(text, @"(?i)(?<![\w:])(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(?![\w:])", m => m.Value.Contains("::") || m.Value.Count(c => c == ':') > 3 ? "[address]" : m.Value); // not a time
        text = Regex.Replace(text, @"(?<![\w.])\+\d[\d ()-]{7,}\d", "[phone]");
        foreach (var name in new[] { user, pc })
            if (name != null && name.Length > 1) text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", name == user ? "[user]" : "[pc]", RegexOptions.IgnoreCase);
        return text;
    }

    // facts is null when the user does not want them in it
    public static string Write(string number, string happened, string expected, string steps, string facts)
    {
        var s = new StringBuilder("Report " + number).AppendLine();
        foreach (var part in new[] { new[] { "What happened", happened }, new[] { "What I expected", expected }, new[] { "How to make it happen again", steps }, new[] { "About this PC", facts } })
            if (!string.IsNullOrWhiteSpace(part[1])) s.AppendLine().AppendLine(part[0] + ":").AppendLine(part[1].Trim());
        return s.ToString();
    }
}
