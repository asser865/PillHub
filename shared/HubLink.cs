// What a pill knows about the hub that started it.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class HubLink
{
    static readonly string exe = Environment.GetEnvironmentVariable("PILLHUB_EXE"), args = Environment.GetEnvironmentVariable("PILLHUB_ARGS");

    public static bool InHub { get { return Environment.GetEnvironmentVariable("PILLHUB") == "1"; } }

    // One copy of a pill runs on each Windows desktop. The usual one adds nothing to the name; the tests use another.
    public static string OnePerDesktop(string name)
    {
        var desktop = new StringBuilder(128);
        int needed;
        bool known = GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, desktop, desktop.Capacity * 2, out needed);
        return !known || desktop.ToString() == "Default" ? name : name + "." + desktop;
    }

    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr thing, int what, StringBuilder text, int size, out int needed);

    // is there a page in the hub to open?
    public static bool HasSettings { get { return !string.IsNullOrEmpty(exe); } }

    // A setting was changed in the hub: "again" is called, on another thread, to read them. A pill that does not listen is
    // closed and started again instead. The event exists only as long as the pill runs, and so the hub knows.
    public static void Listen(Action again)
    {
        string name = Environment.GetEnvironmentVariable("PILLHUB_QUIT");
        if (string.IsNullOrEmpty(name) || told != null) return;
        told = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".settings");
        ThreadPool.RegisterWaitForSingleObject(told, delegate { again(); }, null, -1, false);
    }

    static EventWaitHandle told;

    // Opens the hub's window at the settings of this pill: "netspeed", or "netspeed/prayer" for one of several.
    public static void OpenSettings(string pill)
    {
        if (!HasSettings) return;
        try { using (Process.Start(new ProcessStartInfo(exe, args + " --show " + pill) { UseShellExecute = false })) { } }
        catch (System.ComponentModel.Win32Exception) { } // the hub was moved or removed meanwhile
    }
}
