// PillHub-Setup.exe: one file that installs Pill Hub with one click. It holds the same ZIP that build.ps1 makes, puts it in
// the user's own programs folder, and starts it. It downloads nothing and asks for no administrator rights.
//   --quiet    without a window and without starting the hub
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Setup
{
    static Stream Package() { return Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip"); }

    [STAThread]
    static int Main(string[] args)
    {
        string trial = null;
        bool quiet = false;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--quiet") quiet = true;
            else if (args[i] == "--trial" && i + 1 < args.Length) trial = args[++i];
        var site = Site.At(trial);
        var own = Manifest.ReadVersion(Assembly.GetExecutingAssembly().GetName().Version.ToString());
        var there = Installed.VersionAt(site);

        if (quiet)
            try
            {
                if (there != null && there > own) return 2; // never back to an older one
                Installed.Put(site, Package(), own, there != null && Installed.StartsWithWindows(site), delegate { });
                return 0;
            }
            catch (HubException) { return 1; }
            catch (IOException) { return 1; }
            catch (UnauthorizedAccessException) { return 1; }

        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new Application();
        SetupWindow w;
        if (there != null && there > own)
        {
            w = new SetupWindow("Pill Hub is already newer", "You have version " + there + ", and this installer brings " + own + ". Your version stays.", null, null, false, "Open Pill Hub", "Cancel", Pictures());
            w.Asked += delegate { Start(site); w.Close(); };
        }
        else
        {
            w = SetupWindow.ToInstall(there, own, there == null || Installed.StartsWithWindows(site), Pictures());
            w.Asked += delegate(bool withWindows)
            {
                w.Work("Installing", delegate(Action<int> progress) { Installed.Put(site, Package(), own, withWindows, progress); }, delegate { Start(site); w.Close(); });
            };
        }
        app.Run(w);
        return 0;
    }

    static void Start(Site site) { using (Process.Start(new ProcessStartInfo(site.Exe, site.Args.Trim()) { UseShellExecute = false, WorkingDirectory = site.Folder })) { } }

    static List<byte[]> Pictures()
    {
        var found = new List<byte[]>();
        using (var zip = new ZipArchive(Package(), ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
                if (entry.Name.StartsWith("preview") && entry.Name.EndsWith(".png"))
                    using (var from = entry.Open()) using (var to = new MemoryStream()) { from.CopyTo(to); found.Add(to.ToArray()); }
        return found;
    }
}
