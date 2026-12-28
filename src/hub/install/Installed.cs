// Installing Pill Hub for one person, and taking it away again. The installer (src\installer\Setup.cs) and the hub share this.
// Everything stays in the person's own part of Windows, so no administrator rights are needed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// where an installed hub and its entries in Windows are
class Site
{
    public string Folder, Menu, SendTo, Keys, Args = "";

    public string Exe { get { return Path.Combine(Folder, "PillHub.exe"); } }
    public string Link { get { return Path.Combine(Menu, "Pill Hub.lnk"); } }
    public string RunKey { get { return Keys + @"\Run"; } }
    public string ApprovedKey { get { return Keys + @"\Explorer\StartupApproved\Run"; } }
    public string UninstallKey { get { return Keys + @"\Uninstall\PillHub"; } }

    // "trial" keeps everything inside one folder and one registry key of its own, for the tests
    public static Site At(string trial)
    {
        if (trial == null) return new Site
        {
            Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\PillHub"),
            Menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            SendTo = Environment.GetFolderPath(Environment.SpecialFolder.SendTo),
            Keys = @"Software\Microsoft\Windows\CurrentVersion"
        };
        trial = Path.GetFullPath(trial).TrimEnd('\\');
        return new Site
        {
            Folder = Path.Combine(trial, "app"),
            Menu = Path.Combine(trial, "menu"),
            SendTo = Path.Combine(trial, "sendto"),
            Keys = @"Software\PillHubTrial-" + Installed.KeyOf(trial),
            Args = " --trial \"" + trial + "\""
        };
    }
}

static class Installed
{
    public const string Page = "https://github.com/asser865/PillHub";

    // tells copies of the hub in different folders apart
    public static string KeyOf(string root)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(root).TrimEnd('\\').ToLowerInvariant())), 0, 6).Replace("-", "");
    }

    // a running hub listens to this, closes its pills and ends
    public static EventWaitHandle QuitSign(string root) { return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PillHub.QuitAll." + KeyOf(root)); }

    public static Version VersionAt(Site site)
    {
        return File.Exists(site.Exe) ? Manifest.ReadVersion(FileVersionInfo.GetVersionInfo(site.Exe).FileVersion) : null;
    }

    static bool IsUnder(string path, string folder)
    {
        return path != null && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    static List<string> RunningFrom(string folder)
    {
        int own = Process.GetCurrentProcess().Id;
        var found = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p) if (p.Id != own && IsUnder(Os.PathOf(p.Id), folder)) found.Add(p.ProcessName);
        return found;
    }

    // the hub closes its pills itself, so that they can save
    static void CloseAll(string folder)
    {
        if (RunningFrom(folder).Count == 0) return;
        using (var sign = QuitSign(folder))
        {
            sign.Set();
            bool asked = false;
            List<string> left = null;
            for (int i = 0; i < 120 && (left = RunningFrom(folder)).Count > 0; i++)
            {
                // a hub that was ended by force left its pills behind, and they are asked from here
                if (!asked && !left.Contains("PillHub")) { asked = true; AskPills(folder); }
                Thread.Sleep(250);
            }
            sign.Reset();
            if (left.Count > 0) throw new HubException(left[0] + " is still running. Close it, then try again.");
        }
    }

    // what a pill listens to: the hub asks it to close with this
    public static string QuitName(string root, string pill) { return @"Local\PillHub.Quit." + KeyOf(root) + "." + pill; }

    static void AskPills(string folder)
    {
        string widgets = Path.Combine(folder, "widgets");
        if (!Directory.Exists(widgets)) return;
        foreach (var pill in Directory.GetDirectories(widgets))
        {
            EventWaitHandle quit; // the pill itself keeps it alive
            if (EventWaitHandle.TryOpenExisting(QuitName(folder, Path.GetFileName(pill)), out quit)) using (quit) quit.Set();
            if (!File.Exists(Path.Combine(pill, "widget.json"))) continue;
            try
            {
                var m = Manifest.Read(pill);
                if (Os.Find(Path.Combine(pill, m.Exe)) != 0) Os.AskToClose(m, Path.Combine(pill, m.Exe));
            }
            catch (HubException e) { Log.Write(pill + ": " + e.Message); }
        }
    }

    // ---- installing ----

    // The package holds only programs, never settings or history, so those stay as they are.
    public static void Put(Site site, Stream package, Version version, bool withWindows, Action<int> progress)
    {
        bool before = File.Exists(site.Exe);
        CloseAll(site.Folder);
        string staged = Path.Combine(site.Folder, @"cache\setup");
        if (Directory.Exists(staged)) Directory.Delete(staged, true);
        var names = new List<string>();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Read))
        {
            int done = 0;
            foreach (var entry in zip.Entries)
            {
                if (!Manifest.IsInside(entry.FullName)) throw new HubException("The installer is damaged. Download it again.");
                string name = entry.FullName.Replace('/', '\\'), to = Path.Combine(staged, name);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using (var from = entry.Open()) using (var file = File.Create(to)) from.CopyTo(file);
                names.Add(name);
                progress(++done * 80 / zip.Entries.Count);
            }
        }

        foreach (var name in names)
            if (!File.Exists(Path.Combine(staged, name))) throw new HubException("Your antivirus took away " + Path.GetFileName(name) + ", so nothing was installed.");
        if (before)
        {
            foreach (var pill in Directory.GetDirectories(Path.Combine(staged, "widgets")))
                if (!IsWanted(pill, Path.Combine(site.Folder, "widgets", Path.GetFileName(pill))))
                    names.RemoveAll(delegate(string n) { return IsUnder(Path.Combine(staged, n), pill); });
        }
        foreach (var name in names) Replace(Path.Combine(staged, name), Path.Combine(site.Folder, name));
        Directory.Delete(staged, true);
        Trial.Forget(site.Exe); // of an update from before
        progress(90);

        Directory.CreateDirectory(site.Menu);
        Shortcut.Write(site.Link, site.Exe, site.Args.Trim(), "Your taskbar pills in one place");
        using (var key = Registry.CurrentUser.CreateSubKey(site.UninstallKey))
        {
            key.SetValue("DisplayName", "Pill Hub");
            key.SetValue("DisplayVersion", version.ToString());
            key.SetValue("DisplayIcon", site.Exe);
            key.SetValue("Publisher", "asser865");
            key.SetValue("InstallLocation", site.Folder);
            key.SetValue("URLInfoAbout", Page);
            key.SetValue("UninstallString", "\"" + site.Exe + "\" --uninstall" + site.Args);
            key.SetValue("QuietUninstallString", "\"" + site.Exe + "\" --uninstall --quiet" + site.Args);
            key.SetValue("EstimatedSize", (int)(SizeOf(site.Folder) / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        StartWithWindows(site, withWindows);
        progress(100);
    }

    // a pill that the user removed stays away, and one that is newer already stays as it is
    static bool IsWanted(string packed, string there)
    {
        if (!File.Exists(Path.Combine(there, "widget.json"))) return false;
        try { return Manifest.Read(packed).Version >= Manifest.Read(there).Version; }
        catch (HubException) { return true; } // what is there cannot be read: mend it
    }

    static void Replace(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        for (int i = 0; ; i++)
            try
            {
                if (File.Exists(to)) File.Replace(from, to, null); else File.Move(from, to);
                return;
            }
            catch (IOException) { if (i == 20) throw; Thread.Sleep(150); } // a scanner may be reading it
    }

    static long SizeOf(string folder)
    {
        long size = 0;
        foreach (var f in new DirectoryInfo(folder).GetFiles("*", SearchOption.AllDirectories)) size += f.Length;
        return size;
    }

    public static bool StartsWithWindows(Site site)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(site.RunKey)) return key != null && key.GetValue("PillHub") != null;
    }

    static void StartWithWindows(Site site, bool on)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(site.RunKey))
            if (on) key.SetValue("PillHub", "\"" + site.Exe + "\" --background" + site.Args);
            else key.DeleteValue("PillHub", false);
        // Task Manager keeps an off switch of its own
        using (var key = Registry.CurrentUser.OpenSubKey(site.ApprovedKey, true)) if (key != null) key.DeleteValue("PillHub", false);
    }

    // ---- afterwards ----

    public static bool IsHere(Site site, string root)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(site.UninstallKey))
        {
            var place = key == null ? null : key.GetValue("InstallLocation") as string;
            return !string.IsNullOrEmpty(place) && Os.Same(place.TrimEnd('\\'), root.TrimEnd('\\'));
        }
    }

    // the hub updates itself, and Windows' list of apps should say so
    public static void NoteVersion(Site site, string root, Version version)
    {
        if (!IsHere(site, root)) return;
        using (var key = Registry.CurrentUser.OpenSubKey(site.UninstallKey, true))
            if (key != null && key.GetValue("DisplayVersion") as string != version.ToString()) key.SetValue("DisplayVersion", version.ToString());
    }

    // Takes the programs away, and the entries in Windows that lead to them. Settings and history only when asked to.
    public static void TakeAway(Site site, bool settingsToo)
    {
        string root = site.Folder;
        CloseAll(root);
        using (var run = Registry.CurrentUser.OpenSubKey(site.RunKey, true))
        using (var approved = Registry.CurrentUser.OpenSubKey(site.ApprovedKey, true))
            if (run != null)
                foreach (var name in run.GetValueNames())
                {
                    var command = run.GetValue(name) as string;
                    if (command == null || !IsUnder(command.TrimStart().TrimStart('"'), root)) continue;
                    run.DeleteValue(name, false);
                    if (approved != null) approved.DeleteValue(name, false);
                }
        foreach (var link in new[] { site.Link, Path.Combine(site.SendTo, "Phone.lnk") }) // the second one is PhoneSend's
            if (File.Exists(link) && IsUnder(Shortcut.TargetOf(link), root)) File.Delete(link);

        string widgets = Path.Combine(root, "widgets");
        if (Directory.Exists(widgets))
            foreach (var folder in Directory.GetDirectories(widgets))
            {
                if (!File.Exists(Path.Combine(folder, "widget.json"))) continue;
                Manifest m;
                try { m = Manifest.Read(folder); }
                catch (HubException) { continue; } // not known what belongs to whom
                foreach (var name in m.Files) if (!m.Data.Contains(name)) File.Delete(Path.Combine(folder, name));
                File.Delete(Path.Combine(folder, m.Exe));
                File.Delete(Path.Combine(folder, "widget.json"));
                RemoveIfEmpty(folder);
            }
        string cache = Path.Combine(root, "cache");
        if (Directory.Exists(cache)) Directory.Delete(cache, true);
        foreach (var name in new[] { "PillHub.exe.config", "PillHub.exe.old", "PillHub.exe.bad", "PillHub.exe.starts", "log.txt" }) File.Delete(Path.Combine(root, name));
        if (settingsToo && Directory.Exists(widgets)) Directory.Delete(widgets, true);
        if (settingsToo) foreach (var name in new[] { "hub.json", "hub.json.before", "hub.json.new", "hub.json.before.new", "hub.json.damaged" }) File.Delete(Path.Combine(root, name));
        string moved = Path.Combine(root, "moved"); // startup shortcuts of copies that moved in
        if (settingsToo && Directory.Exists(moved)) Directory.Delete(moved, true);
        Registry.CurrentUser.DeleteSubKeyTree(site.UninstallKey, false);

        // A program that runs can be moved but not deleted. Windows clears its folder for temporary files by itself.
        if (File.Exists(site.Exe)) File.Move(site.Exe, Path.Combine(Path.GetTempPath(), "PillHub-removed-" + Guid.NewGuid().ToString("N") + ".exe"));
        RemoveIfEmpty(widgets);
        RemoveIfEmpty(root);
    }

    static void RemoveIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder);
    }

    // what can go wrong, in words
    public static string Words(Exception e)
    {
        if (e is HubException) return e.Message;
        if (e is UnauthorizedAccessException) return "Windows or your antivirus refused a change: " + e.Message;
        return "A file could not be changed: " + e.Message;
    }
}

// A shortcut, made the way Windows itself makes one.
static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    public static void Write(string file, string target, string args, string text)
    {
        var link = (IShellLink)new ShellLink();
        link.SetPath(target);
        link.SetArguments(args);
        link.SetDescription(text);
        link.SetWorkingDirectory(Path.GetDirectoryName(target));
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
        Marshal.ReleaseComObject(link);
    }

    public static string TargetOf(string file)
    {
        var link = (IShellLink)new ShellLink();
        try
        {
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(file, 0);
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString();
        }
        catch (COMException) { return null; }
        finally { Marshal.ReleaseComObject(link); }
    }
}
