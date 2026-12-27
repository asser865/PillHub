// Boost: Windows takes back memory that resting apps hold but have not used lately. They stay open, and what they need
// again they get back by themselves. No services, drivers, commands to the memory lists or changes of rights.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// a program, as far as Boost has to know it
sealed class Resting
{
    public int Id;
    public string Path;
    public long Size;          // the memory it holds, in bytes
    public long Before, After; // the processor time it had used at the start and a second later, in 100 nanoseconds
}

// Who is left alone. Only rules, so each one can be tested.
static class BoostRules
{
    public const long Least = 16 * 1048576; // less is not worth the trouble
    const long Busy = 200000;               // 20 of 1000 milliseconds: it is working

    // "awake": the files of the apps that are in front or play sound. When Windows does not say what plays, only an app
    // that did nothing at all is taken.
    public static bool Takes(Resting p, HashSet<string> awake, bool soundIsKnown, string windows, List<string> protectedFolders)
    {
        if (string.IsNullOrEmpty(p.Path) || p.Size < Least || awake.Contains(p.Path)) return false;
        if (Inside(p.Path, windows)) return false;
        foreach (var folder in protectedFolders) if (Inside(p.Path, folder)) return false;
        return p.After >= p.Before && p.After - p.Before <= (soundIsKnown ? Busy : 0);
    }

    public static bool Inside(string path, string folder)
    {
        return folder.Length > 3 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    // "C:\Program Files\Maker\Product\part.exe" -> "C:\Program Files\Maker": the other parts of a security program lie beside it
    public static string MakersFolder(string exe, IEnumerable<string> programFolders)
    {
        if (string.IsNullOrEmpty(exe)) return null;
        exe = Environment.ExpandEnvironmentVariables(exe).Trim('"');
        foreach (var root in programFolders)
        {
            if (string.IsNullOrEmpty(root) || !Inside(exe, root)) continue;
            string start = root.TrimEnd('\\') + "\\";
            int end = exe.IndexOf('\\', start.Length);
            return end < 0 ? null : exe.Substring(0, end);
        }
        int last = exe.LastIndexOf('\\');
        return last > 3 && exe.IndexOf(":\\", StringComparison.Ordinal) == 1 ? exe.Substring(0, last) : null;
    }

    static double Median(double[] readings)
    {
        var sorted = (double[])readings.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    // How much more memory is free, in MB. Zero when the difference is no larger than what comes and goes by itself.
    public static double Gain(double[] before, double[] after)
    {
        double least = double.MaxValue, most = double.MinValue;
        foreach (double b in before)
        {
            if (double.IsNaN(b)) return double.NaN;
            least = Math.Min(least, b);
            most = Math.Max(most, b);
        }
        foreach (double a in after) if (double.IsNaN(a)) return double.NaN;
        double gain = Median(after) - Median(before);
        return gain > Math.Max(20, (most - least) * 2) ? gain : 0;
    }

    public static string Say(double gain, int apps)
    {
        if (double.IsNaN(gain)) return "The result could not be measured.";
        if (apps == 0) return "Nothing to free: no large app rests.";
        string from = apps == 1 ? "1 app" : apps + " apps";
        return gain > 0 ? Size(gain) + " more free, from " + from : "No gain: the apps need what they hold.";
    }

    public static string Size(double mb) { return mb < 1000 ? mb.ToString("0") + " MB" : (mb / 1024).ToString("0.0") + " GB"; }
}

sealed class Boost : IDisposable
{
    const int QueryLimitedInformation = 0x1000, SetQuota = 0x100;

    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int id);
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(int rights, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(SafeProcessHandle process, int rights, out SafeAccessTokenHandle token);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(SafeProcessHandle process);

    // held open from the first look to the second, so that the number cannot go to another program meanwhile
    readonly Dictionary<Resting, SafeProcessHandle> found = new Dictionary<Resting, SafeProcessHandle>();
    string front;
    public int Apps { get; private set; } // how many apps gave something back

    public static int ForegroundPid()
    {
        int id;
        GetWindowThreadProcessId(Native.GetForegroundWindow(), out id);
        return id;
    }

    static long Used(SafeProcessHandle process)
    {
        long created, exit, kernel, user;
        return GetProcessTimes(process, out created, out exit, out kernel, out user) ? kernel + user : -1;
    }

    static bool SameOwner(SafeProcessHandle process, SecurityIdentifier owner)
    {
        SafeAccessTokenHandle token;
        if (!OpenProcessToken(process, 8, out token)) return false; // only to ask
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle())) return owner.Equals(identity.User);
    }

    // The first look. "before": what was in front before the panel opened.
    public void Begin(int before)
    {
        front = AppLoads.PathOf(before);
        int session, me;
        using (var self = Process.GetCurrentProcess()) { session = self.SessionId; me = self.Id; }
        using (var user = WindowsIdentity.GetCurrent())
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    var one = new Resting();
                    try
                    {
                        if (p.SessionId != session || p.Id == me || p.WorkingSet64 < BoostRules.Least) continue;
                        one.Id = p.Id;
                        one.Size = p.WorkingSet64;
                    }
                    catch (InvalidOperationException) { continue; } // it has just ended
                    var handle = OpenProcess(QueryLimitedInformation | SetQuota, false, one.Id);
                    if (handle.IsInvalid || !SameOwner(handle, user.User)) { handle.Dispose(); continue; } // not one of the user's
                    one.Path = AppLoads.PathOf(one.Id);
                    one.Before = Used(handle);
                    found[one] = handle;
                }
    }

    // The second look, about a second later: whoever rests gives back what it does not use.
    public void Apply()
    {
        var playing = Sound.Playing();
        var awake = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<int>(playing ?? new HashSet<int>()) { ForegroundPid() };
        foreach (int id in ids) awake.Add(AppLoads.PathOf(id) ?? "");
        awake.Add(front ?? "");
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var folders = SecurityFolders();
        var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var one in found)
        {
            one.Key.After = Used(one.Value);
            if (BoostRules.Takes(one.Key, awake, playing != null, windows, folders) && EmptyWorkingSet(one.Value)) apps.Add(one.Key.Path);
        }
        Apps = apps.Count;
    }

    // where the antivirus programs of this PC lie, as they told Windows
    public static List<string> SecurityFolders()
    {
        var folders = new List<string>();
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) };
        foreach (string kind in new[] { "Av", "Fw" })
            using (var all = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Security Center\Provider\" + kind))
            {
                if (all == null) continue;
                foreach (string name in all.GetSubKeyNames())
                    using (var one = all.OpenSubKey(name))
                        foreach (string value in new[] { "PRODUCTEXE", "REPORTINGEXE" })
                        {
                            string folder = one == null ? null : BoostRules.MakersFolder(one.GetValue(value) as string, roots);
                            if (folder != null && !folders.Contains(folder)) folders.Add(folder);
                        }
            }
        return folders;
    }

    public void Dispose()
    {
        foreach (var handle in found.Values) handle.Dispose();
        found.Clear();
    }
}
