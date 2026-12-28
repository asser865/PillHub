// Interlude - pauses or lowers your music (Spotify by default) while other apps play sound,
// then brings it back when they stop. Tray app, .NET Framework 4.x, no dependencies.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Media.Control;

[assembly: AssemblyTitle("Interlude")]
[assembly: AssemblyDescription("Pauses or lowers your music while other apps play sound.")]
[assembly: AssemblyProduct("Interlude")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace Interlude
{
    // ------------------------------------------------------------------ entry point
    static class Program
    {
        public const string MutexName = @"Local\Interlude.MusicAutoPause";

        [STAThread]
        static void Main(string[] args)
        {
            bool debug = false, diag = false;
            string diagOut = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--debug") debug = true;
                else if (a == "--diag") { diag = true; if (i + 1 < args.Length) diagOut = args[++i]; }
            }
            if (diag) { Diag.Run(diagOut); return; }
            if (args.Length >= 1 && args[0].ToLowerInvariant() == "--quit")
            {
                // Ask a running copy to close cleanly (it puts the music volume back first).
                try { using (var ev = EventWaitHandle.OpenExisting(TrayApp.QuitEventName)) ev.Set(); } catch { }
                return;
            }
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // Never show a crash dialog: log the error and keep running. This has to come before any window
            // is created, or Windows Forms throws.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ErrorLog.Write("UI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ErrorLog.Write("fatal", e.ExceptionObject as Exception);
            if (args.Length >= 2 && args[0].ToLowerInvariant() == "--selftest")
            {
                SelfTest.Run(args[1]);
                return;
            }

            if (!WindowsOk())
            {
                MessageBox.Show("Interlude needs Windows 10 version 1809 (October 2018 update) or newer.\n\n" +
                    "Please update Windows and try again.", "Interlude", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // Already running: ask that copy to open its settings panel.
                    try
                    {
                        Native.AllowSetForegroundWindow(-1);
                        using (var ev = EventWaitHandle.OpenExisting(TrayApp.ShowEventName)) ev.Set();
                        return;
                    }
                    catch { }
                    MessageBox.Show("Interlude is already running.\n\nLook for the music-note icon in the system tray " +
                        "(you may need to click the ^ arrow next to the clock).", "Interlude",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.Run(new TrayApp(debug));
                GC.KeepAlive(mutex);
            }
        }

        // The Windows media-control API Interlude uses arrived in Windows 10 version 1809 (build 17763).
        static bool WindowsOk()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    if (k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out build))
                        return build >= 17763;
                }
            }
            catch { }
            return true;
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);

        // Hands unused memory pages back to Windows so the app sits at a few MB.
        public static void TrimMemory()
        {
            try { SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); } catch { }
        }
    }

    // Errors go to %APPDATA%\Interlude\error.log (kept small) instead of a crash dialog.
    static class ErrorLog
    {
        static readonly object gate = new object();
        public static void Write(string where, Exception ex)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Settings.Dir);
                    string path = Path.Combine(Settings.Dir, "error.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  [" + where + "] " +
                        (ex == null ? "unknown error" : ex.ToString()) + "\r\n\r\n");
                }
            }
            catch { }
        }
    }

    static class Util
    {
        // Built from char codes so the source file stays plain ASCII.
        public static readonly string Dash = " " + (char)0x2014 + " ";
        public static readonly string Check = (char)0x2713 + " ";
        public static readonly string Dot = "  " + (char)0x00B7 + "  ";

        public static string Pretty(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Another app";
            return char.ToUpperInvariant(name[0]) + name.Substring(1);
        }
    }

    // ------------------------------------------------------------------ settings
    enum Mode { Pause, Duck, Smart }
    enum PrayerAction { Pause, Tell, Off }
    // what happens to the music when a prayer time has come
    enum PrayerAnswer { Nothing, Pause, KeepPaused, Ask }

    class Settings
    {
        // in the places the Prayer times pill has them; 1 is sunrise, which is no prayer
        public static readonly string[] PrayerNames = { "Fajr", null, "Dhuhr", "Asr", "Maghrib", "Isha" };
        public PrayerAction AtPrayer = PrayerAction.Pause;
        public bool[] Prayers = { true, false, true, true, true, true };

        public bool Enabled = true;
        public Mode Mode = Mode.Pause;
        public int DuckPercent = 20;
        public int StartDelayMs = 1000;   // other audio must play this long before the music pauses (0 = instantly)
        public int FadeOutMs = 1000;      // pause effect: fade the music out over this long (0 = cut)
        public int ResumeDelayMs = 3000;  // other audio must be quiet this long before the music comes back
        public int FadeInMs = 2000;       // resume effect: fade the music in over this long (0 = cut)
        public int SmartPauseAfterSec = 10;
        public float Threshold = 0.005f;
        public List<string> MusicApps = new List<string> { "spotify" };
        public List<string> IgnoreApps = new List<string>();

        public bool FirstRun;
        public DateTime FileTime;

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Interlude"); }
        }
        public static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public Settings Clone()
        {
            var c = (Settings)MemberwiseClone();
            c.MusicApps = new List<string>(MusicApps);
            c.IgnoreApps = new List<string>(IgnoreApps);
            c.Prayers = (bool[])Prayers.Clone();
            return c;
        }

        // "playing": the music plays now. "waiting": Interlude paused it for another app and would bring it back.
        public PrayerAnswer AtPrayerTime(int prayer, bool playing, bool waiting)
        {
            if (!Enabled || AtPrayer == PrayerAction.Off || !Prayers[prayer]) return PrayerAnswer.Nothing;
            if (playing) return AtPrayer == PrayerAction.Pause ? PrayerAnswer.Pause : PrayerAnswer.Ask;
            return waiting ? PrayerAnswer.KeepPaused : PrayerAnswer.Nothing;
        }

        public static bool Matches(string name, List<string> list)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var e in list)
                if (e.Length > 0 && name.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { s.FirstRun = true; return s; }
                s.FileTime = File.GetLastWriteTimeUtc(FilePath);
                s.Read(File.ReadAllLines(FilePath));
            }
            catch { }
            return s;
        }

        public void Read(string[] lines)
        {
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "enabled": Enabled = ParseBool(v, Enabled); break;
                    case "mode": { Mode m; if (Enum.TryParse(v, true, out m)) Mode = m; } break;
                    case "duckpercent": DuckPercent = Clamp(ParseInt(v, DuckPercent), 0, 100); break;
                    case "resumedelayms": ResumeDelayMs = Clamp(ParseInt(v, ResumeDelayMs), 500, 120000); break;
                    case "startdelayms": StartDelayMs = Clamp(ParseInt(v, StartDelayMs), 0, 60000); break;
                    case "fadeoutms": FadeOutMs = Clamp(ParseInt(v, FadeOutMs), 0, 10000); break;
                    case "fadeinms": FadeInMs = Clamp(ParseInt(v, FadeInMs), 0, 10000); break;
                    case "smartpauseaftersec": SmartPauseAfterSec = Clamp(ParseInt(v, SmartPauseAfterSec), 1, 3600); break;
                    case "threshold":
                        {
                            float f;
                            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && f > 0 && f < 1) Threshold = f;
                        }
                        break;
                    case "musicapps": { var l = SplitList(v); if (l.Count > 0) MusicApps = l; } break;
                    case "ignoreapps": IgnoreApps = SplitList(v); break;
                    case "atprayer": { PrayerAction a; if (Enum.TryParse(v, true, out a)) AtPrayer = a; } break;
                    default:
                        for (int i = 0; i < PrayerNames.Length; i++)
                            if (PrayerNames[i] != null && k == "prayer" + PrayerNames[i].ToLowerInvariant()) Prayers[i] = ParseBool(v, Prayers[i]);
                        break;
                }
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                SafeFile.Write(FilePath, Lines());
                FileTime = File.GetLastWriteTimeUtc(FilePath);
                FirstRun = false;
            }
            catch (Exception e) { ErrorLog.Write("saving the settings", e); }
        }

        // the settings file as it is written
        public string[] Lines()
        {
            var sb = new StringBuilder();
            sb.AppendLine("; Interlude settings. Edit, save, then open the tray menu once to apply.");
            sb.AppendLine("Enabled=" + (Enabled ? "1" : "0"));
            sb.AppendLine("; Pause = pause the music | Duck = lower its volume | Smart = lower, then pause if the other audio keeps going");
            sb.AppendLine("Mode=" + Mode);
            sb.AppendLine("; Music volume while lowered, in % of its normal volume (0 = mute)");
            sb.AppendLine("DuckPercent=" + DuckPercent);
            sb.AppendLine("; PAUSE AFTER: how long the other audio must play before the music pauses/lowers (ms, 0 = instantly).");
            sb.AppendLine("; Around 1000 skips short notification sounds.");
            sb.AppendLine("StartDelayMs=" + StartDelayMs);
            sb.AppendLine("; PAUSE EFFECT: fade the music out over this many ms before pausing (0 = cut, no fade)");
            sb.AppendLine("FadeOutMs=" + FadeOutMs);
            sb.AppendLine("; RESUME AFTER: how long the other audio must be quiet before the music comes back (ms, min 500)");
            sb.AppendLine("ResumeDelayMs=" + ResumeDelayMs);
            sb.AppendLine("; RESUME EFFECT: fade the music in over this many ms when it comes back (0 = cut, no fade)");
            sb.AppendLine("FadeInMs=" + FadeInMs);
            sb.AppendLine("; Smart mode: pause the music if the other audio lasts longer than this (seconds)");
            sb.AppendLine("SmartPauseAfterSec=" + SmartPauseAfterSec);
            sb.AppendLine("; Loudness that counts as 'playing' (0.0 - 1.0). Raise it if quiet background noise triggers Interlude.");
            sb.AppendLine("Threshold=" + Threshold.ToString("0.####", CultureInfo.InvariantCulture));
            sb.AppendLine("; Music apps Interlude controls, comma separated (part of the process name, e.g. spotify, musicbee, foobar2000)");
            sb.AppendLine("MusicApps=" + string.Join(",", MusicApps));
            sb.AppendLine("; Apps that never pause or lower the music, comma separated (e.g. discord, steam)");
            sb.AppendLine("IgnoreApps=" + string.Join(",", IgnoreApps));
            sb.AppendLine("; At prayer time, told by the Prayer times pill: Pause = pause the music | Tell = only ask you to | Off = nothing");
            sb.AppendLine("AtPrayer=" + AtPrayer);
            sb.AppendLine("; The prayers this counts for (1 = yes, 0 = no)");
            for (int i = 0; i < PrayerNames.Length; i++)
                if (PrayerNames[i] != null) sb.AppendLine("Prayer" + PrayerNames[i] + "=" + (Prayers[i] ? "1" : "0"));
            return sb.ToString().TrimEnd().Split(new[] { "\r\n" }, StringSplitOptions.None);
        }

        static bool ParseBool(string v, bool def)
        {
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }
        static int ParseInt(string v, int def)
        {
            int r; return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : def;
        }
        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }

        static List<string> SplitList(string v)
        {
            var r = new List<string>();
            foreach (var p in v.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = p.Trim().ToLowerInvariant();
                if (t.EndsWith(".exe")) t = t.Substring(0, t.Length - 4);
                if (t.Length > 0 && !r.Contains(t)) r.Add(t);
            }
            return r;
        }
    }

    // Remembers the music's real volume on disk while it is lowered, so a crash or
    // power cut never leaves Spotify stuck at 20 %.
    static class RestoreFile
    {
        static float last = -2;
        static string PathName { get { return Path.Combine(Settings.Dir, "restore-volume.txt"); } }

        public static float Read()
        {
            try
            {
                if (File.Exists(PathName))
                {
                    float v;
                    if (float.TryParse(File.ReadAllText(PathName).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 1)
                        return v;
                }
            }
            catch { }
            return -1;
        }
        public static void Write(float v)
        {
            if (Math.Abs(v - last) < 0.0001f) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                SafeFile.Write(PathName, new[] { v.ToString("R", CultureInfo.InvariantCulture) });
                last = v;
            }
            catch (Exception e) { ErrorLog.Write("remembering the volume", e); }
        }
        public static void Clear()
        {
            if (last == -1) return;
            try { if (File.Exists(PathName)) File.Delete(PathName); last = -1; } catch { }
        }
    }

    // ------------------------------------------------------------------ Windows Core Audio (COM)
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification n);
        [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification n);
    }

    [ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated(IntPtr newSession);
    }

    // Windows calls this when any app opens a new audio session -> re-list sessions right away.
    [ComVisible(true)]
    class SessionNotifier : IAudioSessionNotification
    {
        public volatile bool Dirty = true;
        public Action OnCreated;
        public int OnSessionCreated(IntPtr newSession)
        {
            Dirty = true;
            var cb = OnCreated;
            if (cb != null) cb();
            return 0;
        }
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    class AudioSession
    {
        public object Com;
        public IAudioSessionControl2 Ctl;
        public uint Pid;
        public string Name = "";
        public bool Active;
        public bool IsSystem;
        public float Peak;
        string instanceId;

        public string InstanceId
        {
            get
            {
                if (instanceId == null)
                {
                    string id = null;
                    try { Ctl.GetSessionInstanceIdentifier(out id); } catch { }
                    instanceId = id ?? ("pid:" + Pid);
                }
                return instanceId;
            }
        }
        public ISimpleAudioVolume Volume { get { return Com as ISimpleAudioVolume; } }
    }

    // Keeps a cached list of every app's audio session on every active output device.
    // Each check only reads the loudness meters; the list itself is rebuilt only when
    // Windows reports a new session, or every 10 s as a safety net (new devices etc.).
    class AudioScanner : IDisposable
    {
        readonly IMMDeviceEnumerator enumerator;
        readonly List<IAudioSessionManager2> managers = new List<IAudioSessionManager2>();
        readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        readonly SessionNotifier notifier = new SessionNotifier();
        readonly List<AudioSession> sessions = new List<AudioSession>();
        long refreshedAt = -100000, namesClearedAt;

        public AudioScanner(Action onNewSession)
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            notifier.OnCreated = onNewSession;
        }

        void RefreshDevices(long now)
        {
            FreeManagers();
            refreshedAt = now;
            notifier.Dirty = true;
            IMMDeviceCollection col;
            if (enumerator.EnumAudioEndpoints(0 /*render*/, 1 /*active*/, out col) != 0 || col == null) return;
            try
            {
                int n;
                col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    try
                    {
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        object o;
                        if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0 || o == null) continue;
                        var mgr = (IAudioSessionManager2)o;
                        managers.Add(mgr);
                        // Windows requires one enumeration before it sends new-session notifications.
                        IAudioSessionEnumerator en;
                        if (mgr.GetSessionEnumerator(out en) == 0 && en != null) Marshal.ReleaseComObject(en);
                        try { mgr.RegisterSessionNotification(notifier); } catch { }
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(col); }
        }

        string NameOf(uint pid)
        {
            if (pid == 0) return "system";
            string n;
            if (names.TryGetValue(pid, out n)) return n;
            n = "";
            try { using (var p = Process.GetProcessById((int)pid)) n = p.ProcessName.ToLowerInvariant(); } catch { }
            names[pid] = n;
            return n;
        }

        void ListSessions(long now)
        {
            notifier.Dirty = false;
            if (now - namesClearedAt > 120000) { names.Clear(); namesClearedAt = now; }
            Free(sessions);
            bool broken = false;
            foreach (var m in managers)
            {
                IAudioSessionEnumerator en = null;
                try
                {
                    if (m.GetSessionEnumerator(out en) != 0 || en == null) { broken = true; continue; }
                    int n;
                    en.GetCount(out n);
                    for (int i = 0; i < n; i++)
                    {
                        object o;
                        if (en.GetSession(i, out o) != 0 || o == null) continue;
                        var c = o as IAudioSessionControl2;
                        int state = 2;
                        if (c != null) c.GetState(out state);
                        if (c == null || state == 2 /*expired*/) { Marshal.ReleaseComObject(o); continue; }

                        var a = new AudioSession { Com = o, Ctl = c, Active = state == 1 };
                        uint pid;
                        c.GetProcessId(out pid);
                        a.Pid = pid;
                        a.IsSystem = c.IsSystemSoundsSession() == 0;
                        a.Name = NameOf(pid);
                        sessions.Add(a);
                    }
                }
                catch { broken = true; }
                finally { if (en != null) Marshal.ReleaseComObject(en); }
            }
            if (broken) refreshedAt = -100000; // device unplugged etc. -> rebuild next time
        }

        // Returns the cached sessions with fresh loudness values. Don't keep the list between calls.
        public List<AudioSession> Update(long now)
        {
            if (now - refreshedAt > 10000) RefreshDevices(now);
            if (notifier.Dirty) ListSessions(now);
            bool broken = false;
            foreach (var a in sessions)
            {
                a.Peak = 0;
                try
                {
                    var meter = a.Com as IAudioMeterInformation;
                    float p;
                    if (meter == null) continue;
                    if (meter.GetPeakValue(out p) == 0) a.Peak = p;
                    else broken = true;
                }
                catch { broken = true; }
            }
            if (broken) notifier.Dirty = true;
            return sessions;
        }

        static void Free(List<AudioSession> list)
        {
            foreach (var a in list) { try { Marshal.ReleaseComObject(a.Com); } catch { } }
            list.Clear();
        }

        void FreeManagers()
        {
            foreach (var m in managers)
            {
                try { m.UnregisterSessionNotification(notifier); } catch { }
                try { Marshal.ReleaseComObject(m); } catch { }
            }
            managers.Clear();
        }

        public void Dispose()
        {
            FreeManagers();
            Free(sessions);
            try { Marshal.ReleaseComObject(enumerator); } catch { }
        }
    }

    // ------------------------------------------------------------------ Windows media controls (play / pause)
    static class Async
    {
        public static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (op.Status == Windows.Foundation.AsyncStatus.Started)
            {
                if (sw.ElapsedMilliseconds > timeoutMs) { try { op.Cancel(); } catch { } return default(T); }
                Thread.Sleep(5);
            }
            return op.Status == Windows.Foundation.AsyncStatus.Completed ? op.GetResults() : default(T);
        }
    }

    class MediaState
    {
        public GlobalSystemMediaTransportControlsSession Music;
        public bool MusicPlaying;
        public bool OtherPlaying;
    }

    class MediaWatcher
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        long retryAt;

        GlobalSystemMediaTransportControlsSessionManager Manager(long now)
        {
            if (manager == null && now >= retryAt)
            {
                try { manager = Async.Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 3000); }
                catch { manager = null; }
                if (manager == null) retryAt = now + 30000;
            }
            return manager;
        }

        public MediaState Query(Settings s, long now)
        {
            var st = new MediaState();
            var m = Manager(now);
            if (m == null) return st;
            try
            {
                foreach (var x in m.GetSessions())
                {
                    string id = x.SourceAppUserModelId ?? "";
                    bool playing = false;
                    try
                    {
                        var info = x.GetPlaybackInfo();
                        playing = info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    }
                    catch { }
                    if (Settings.Matches(id, s.MusicApps))
                    {
                        if (st.Music == null || (playing && !st.MusicPlaying)) { st.Music = x; st.MusicPlaying = playing; }
                    }
                    else if (playing && !Settings.Matches(id, s.IgnoreApps))
                    {
                        st.OtherPlaying = true;
                    }
                }
            }
            catch { manager = null; retryAt = now + 5000; }
            return st;
        }

        public string Dump()
        {
            var sb = new StringBuilder();
            try
            {
                var m = Manager(0);
                if (m == null) return "  (not available)\r\n";
                foreach (var x in m.GetSessions())
                {
                    string st = "?";
                    try { st = x.GetPlaybackInfo().PlaybackStatus.ToString(); } catch { }
                    sb.AppendLine("  " + x.SourceAppUserModelId + "  " + st);
                }
                if (sb.Length == 0) sb.AppendLine("  (none)");
            }
            catch (Exception ex) { sb.AppendLine("  ERROR: " + ex.Message); }
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ the logic
    class VolInfo
    {
        public float Original;
        public float LastSet;
        public bool UserTouched;
    }

    class Fade
    {
        public ISimpleAudioVolume Vol;
        public float From, To;
        public Fade(ISimpleAudioVolume v, float from, float to) { Vol = v; From = from; To = to; }
    }

    class Engine
    {
        static Guid ctx = new Guid("6b1c3f6e-2a8e-4c55-9d1e-4f0b7a1e9c21");
        static readonly uint SelfPid = (uint)Process.GetCurrentProcess().Id;

        readonly TrayApp ui;
        readonly bool debug;
        Settings s;
        Settings incoming;
        int prayerCome = -1; // the prayer whose time has just come, set from another thread
        volatile bool stopping;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread thread;
        readonly Stopwatch clock = Stopwatch.StartNew();
        AudioScanner audio;
        readonly MediaWatcher media = new MediaWatcher();

        readonly object seenLock = new object();
        readonly Dictionary<string, long> seen = new Dictionary<string, long>();

        // state
        long streakStart = -1, lastAudible = -1000000;
        bool holding;
        long holdStart;
        string holdBy = "";
        bool pausedByUs, overridden, smartDone, duckWanted;
        long guardUntil;
        readonly Dictionary<string, VolInfo> vols = new Dictionary<string, VolInfo>();
        float pendingRestore;
        string lastStatus;
        int lastIcon = -1;
        long nextTrim = 5000;

        public Engine(TrayApp ui, Settings s, bool debug)
        {
            this.ui = ui;
            this.s = s;
            this.debug = debug;
            pendingRestore = RestoreFile.Read();
        }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Interlude engine" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Update(Settings ns) { Interlocked.Exchange(ref incoming, ns); wake.Set(); }

        public void Prayer(int index) { Interlocked.Exchange(ref prayerCome, index); wake.Set(); }

        public void Stop()
        {
            stopping = true;
            wake.Set();
            if (thread != null && thread != Thread.CurrentThread) thread.Join(5000);
        }

        public List<string> SeenApps(TimeSpan within)
        {
            long now = clock.ElapsedMilliseconds;
            lock (seenLock)
                return seen.Where(kv => now - kv.Value < within.TotalMilliseconds).Select(kv => kv.Key).ToList();
        }

        void Log(string msg)
        {
            if (!debug) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                File.AppendAllText(Path.Combine(Settings.Dir, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\r\n");
            }
            catch { }
        }

        void Run()
        {
            // At sign-in the Windows audio service can still be starting: keep retrying instead of giving up.
            while (audio == null && !stopping)
            {
                try { audio = new AudioScanner(delegate { wake.Set(); }); }
                catch (Exception ex)
                {
                    Log("audio init failed: " + ex.Message);
                    ui.SetStatus("Waiting for Windows audio...", 0);
                    wake.WaitOne(5000);
                }
            }
            if (audio == null) return;
            Log("started");

            while (!stopping)
            {
                int wait;
                try { wait = Tick(); }
                catch (Exception ex) { Log("tick error: " + ex); ErrorLog.Write("engine", ex); wait = 2000; }
                wake.WaitOne(wait);
            }

            // Shutting down: put the music volume back right away (don't start music playing).
            try
            {
                var all = audio.Update(clock.ElapsedMilliseconds);
                if (holding || vols.Count > 0) Release(MusicOf(all), false, 0);
            }
            catch { }
            audio.Dispose();
            Log("stopped");
        }

        List<AudioSession> MusicOf(List<AudioSession> all)
        {
            var r = new List<AudioSession>();
            foreach (var a in all)
                if (!a.IsSystem && a.Pid != 0 && Settings.Matches(a.Name, s.MusicApps)) r.Add(a);
            return r;
        }

        int Tick()
        {
            var ns = Interlocked.Exchange(ref incoming, null);
            if (ns != null) s = ns;

            long now = clock.ElapsedMilliseconds;
            var all = audio.Update(now);
            int prayer = Interlocked.Exchange(ref prayerCome, -1); // taken also while off: it must not count later
            {
                var music = new List<AudioSession>();
                bool otherAudible = false, musicAudible = false;
                string loud = null;
                float loudPeak = 0;
                foreach (var a in all)
                {
                    if (a.IsSystem || a.Pid == 0 || a.Pid == SelfPid || a.Name.Length == 0) continue;
                    if (Settings.Matches(a.Name, s.MusicApps))
                    {
                        music.Add(a);
                        if (a.Peak >= s.Threshold) musicAudible = true;
                        continue;
                    }
                    if (a.Peak < s.Threshold) continue;
                    lock (seenLock) seen[a.Name] = now; // only apps that actually made sound show up in the panel
                    if (Settings.Matches(a.Name, s.IgnoreApps)) continue;
                    {
                        otherAudible = true;
                        if (a.Peak > loudPeak) { loudPeak = a.Peak; loud = a.Name; }
                    }
                }

                // Leftover from a crash / closed music app: put its volume back.
                if (pendingRestore >= 0 && music.Count > 0 && !holding)
                {
                    foreach (var m in music) SetVol(m, pendingRestore);
                    Log("restored saved music volume " + pendingRestore);
                    pendingRestore = -1;
                    RestoreFile.Clear();
                }

                if (!s.Enabled)
                {
                    if (holding || vols.Count > 0) Release(music, false);
                    streakStart = -1;
                    Post(music.Count);
                    return 3000;
                }

                if (prayer >= 0) AtPrayer(prayer, music, musicAudible);

                if (otherAudible)
                {
                    if (streakStart < 0 || now - lastAudible > 1200) streakStart = now;
                    lastAudible = now;
                    holdBy = loud;
                }
                else if (streakStart >= 0 && now - lastAudible > 1200) streakStart = -1;

                if (!holding)
                {
                    if (otherAudible && streakStart >= 0 && now - streakStart >= s.StartDelayMs && music.Count > 0)
                        Begin(now, music, musicAudible);
                }
                else
                {
                    bool keep = now - lastAudible < s.ResumeDelayMs;
                    // A quiet scene in a video: the media is still "playing", so keep holding (max 60 s of silence).
                    if (!keep && now - lastAudible < 60000 && media.Query(s, now).OtherPlaying) keep = true;
                    if (keep) During(now, music);
                    else Release(music, true);
                }

                Post(music.Count);

                if (now >= nextTrim && !holding)
                {
                    nextTrim = now + 600000;
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Native.TrimMemory();
                }

                // Check often only when it matters; otherwise sleep longer.
                if (holding || streakStart >= 0) return 250;
                if (musicAudible) return s.StartDelayMs < 500 ? 200 : 400; // "instantly" needs quicker checks
                return music.Count > 0 ? 1000 : 2000;
            }
        }

        void Begin(long now, List<AudioSession> music, bool musicAudible)
        {
            holding = true;
            holdStart = now;
            pausedByUs = overridden = smartDone = duckWanted = false;
            Log(holdBy + " is playing -> " + s.Mode);
            if (s.Mode == Mode.Pause)
            {
                int r = PauseMusic(music);
                if (r != 1 && musicAudible)
                {
                    // Couldn't pause through Windows media controls, but the music is audible: lower it instead.
                    Log("pause not possible, lowering instead");
                    duckWanted = true;
                    Lower(music, s.DuckPercent / 100f, s.FadeOutMs);
                }
            }
            else
            {
                duckWanted = true;
                Lower(music, s.DuckPercent / 100f, s.FadeOutMs);
            }
        }

        void During(long now, List<AudioSession> music)
        {
            if (duckWanted) Lower(music, s.DuckPercent / 100f, 200); // keeps new sessions / changed % in line

            if (pausedByUs && now > guardUntil)
            {
                var ms = media.Query(s, now);
                if (ms.Music != null && ms.MusicPlaying)
                {
                    // You pressed play yourself: respect it until the other audio stops.
                    Log("music resumed manually, leaving it alone");
                    pausedByUs = false;
                    overridden = true;
                    RestoreAll(music, 0);
                }
            }

            if (s.Mode == Mode.Smart && duckWanted && !overridden && !smartDone && now - holdStart >= s.SmartPauseAfterSec * 1000L)
            {
                smartDone = true;
                if (PauseMusic(music) == 1) duckWanted = false;
            }
        }

        // A prayer time has come. The music is paused, or the user is asked to pause it. It is never brought back by
        // itself afterwards: pressing play is for the user.
        void AtPrayer(int prayer, List<AudioSession> music, bool audible)
        {
            var ms = media.Query(s, clock.ElapsedMilliseconds);
            bool playing = ms.Music != null ? ms.MusicPlaying : audible; // a player without media controls can only be heard
            var answer = s.AtPrayerTime(prayer, playing, holding && pausedByUs);
            if (answer == PrayerAnswer.Nothing) return;

            string name = prayer == 2 && DateTime.Today.DayOfWeek == DayOfWeek.Friday ? "Jumu'ah" : Settings.PrayerNames[prayer];
            string title = "Time for " + name, text = "Please pause your music.";
            if (answer == PrayerAnswer.KeepPaused)
            {
                LeavePaused();
                title = "Paused for " + name;
                text = "It will not start again by itself.";
            }
            else if (answer == PrayerAnswer.Pause)
            {
                int r = PauseMusic(music);
                if (r == 0) return; // it stopped by itself just now
                if (r == 1)
                {
                    LeavePaused();
                    title = "Paused for " + name;
                    text = "Press play when you are ready.";
                }
            }
            Log("time for " + name + " -> " + answer);
            ui.Notify(title, text);
        }

        // while another app still plays: neither bring the music back nor touch it again
        void LeavePaused()
        {
            pausedByUs = duckWanted = false;
            overridden = true;
        }

        void Release(List<AudioSession> music, bool resume) { Release(music, resume, s.FadeInMs); }

        void Release(List<AudioSession> music, bool resume, int restoreFadeMs)
        {
            Log("other audio stopped" + (resume ? "" : " (no resume)"));
            holding = false;
            streakStart = -1;
            if (pausedByUs && resume)
            {
                var ms = media.Query(s, clock.ElapsedMilliseconds);
                if (ms.Music != null && !ms.MusicPlaying)
                {
                    // Resume effect: start silent, press play, then fade up (or cut straight back in).
                    bool fade = s.FadeInMs > 0 && music.Count > 0;
                    if (fade) Lower(music, 0f, 0);
                    bool ok = false;
                    try { ok = Async.Wait(ms.Music.TryPlayAsync(), 2000); } catch { }
                    Log(ok ? "resumed music (fade " + s.FadeInMs + " ms)" : "resume failed");
                    if (fade) RestoreAll(music, ok ? s.FadeInMs : 0);
                }
            }
            pausedByUs = overridden = smartDone = duckWanted = false;
            RestoreAll(music, restoreFadeMs);
        }

        // Pause effect: fade the music out (or cut), press pause, then quietly put the volume back.
        // 1 = paused it, 0 = it wasn't playing, -1 = couldn't
        int PauseMusic(List<AudioSession> music)
        {
            var ms = media.Query(s, clock.ElapsedMilliseconds);
            if (ms.Music == null) return -1;
            if (!ms.MusicPlaying) return 0;
            if (s.FadeOutMs > 0 && music.Count > 0) Lower(music, 0f, s.FadeOutMs);
            bool ok = false;
            try { ok = Async.Wait(ms.Music.TryPauseAsync(), 2000); } catch { }
            if (!ok)
            {
                RestoreAll(music, 300);
                return -1;
            }
            pausedByUs = true;
            Log("paused music (fade " + s.FadeOutMs + " ms)");
            Thread.Sleep(250); // let the player stop before restoring its volume
            RestoreAll(music, 0);
            guardUntil = clock.ElapsedMilliseconds + 2500;
            return 1;
        }

        void Lower(List<AudioSession> music, float fraction, int fadeMs)
        {
            var fades = new List<Fade>();
            foreach (var m in music)
            {
                var v = m.Volume;
                float cur;
                if (v == null || v.GetMasterVolume(out cur) != 0) continue;
                VolInfo vi;
                if (!vols.TryGetValue(m.InstanceId, out vi))
                {
                    vi = new VolInfo { Original = cur, LastSet = cur };
                    vols[m.InstanceId] = vi;
                }
                else if (vi.UserTouched) continue;
                else if (Math.Abs(cur - vi.LastSet) > 0.02f)
                {
                    vi.UserTouched = true; // you moved Spotify's volume yourself; hands off
                    Log("music volume changed by user");
                    continue;
                }
                float target = vi.Original * fraction;
                if (Math.Abs(cur - target) < 0.004f) continue;
                fades.Add(new Fade(v, cur, target));
                vi.LastSet = target;
            }
            foreach (var vi in vols.Values)
                if (!vi.UserTouched) { RestoreFile.Write(vi.Original); break; }
            RunFades(fades, fadeMs);
        }

        void RestoreAll(List<AudioSession> music, int fadeMs)
        {
            if (vols.Count == 0) return;
            var fades = new List<Fade>();
            var present = new HashSet<string>();
            foreach (var m in music)
            {
                VolInfo vi;
                if (!vols.TryGetValue(m.InstanceId, out vi)) continue;
                present.Add(m.InstanceId);
                if (vi.UserTouched) continue;
                var v = m.Volume;
                float cur;
                if (v == null || v.GetMasterVolume(out cur) != 0) continue;
                if (Math.Abs(cur - vi.LastSet) > 0.02f) continue; // user changed it meanwhile
                fades.Add(new Fade(v, cur, vi.Original));
            }
            float missing = -1;
            foreach (var kv in vols)
                if (!present.Contains(kv.Key) && !kv.Value.UserTouched) missing = kv.Value.Original;
            RunFades(fades, fadeMs);
            vols.Clear();
            if (missing >= 0) { pendingRestore = missing; RestoreFile.Write(missing); }
            else RestoreFile.Clear();
        }

        static void SetVol(AudioSession m, float level)
        {
            var v = m.Volume;
            if (v != null) { try { v.SetMasterVolume(level, ref ctx); } catch { } }
        }

        static void RunFades(List<Fade> fades, int ms)
        {
            if (fades.Count == 0) return;
            int steps = ms <= 0 ? 1 : Math.Max(1, ms / 25);
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                t = t * t * (3 - 2 * t); // smooth start and end
                foreach (var f in fades)
                {
                    try { f.Vol.SetMasterVolume(f.From + (f.To - f.From) * t, ref ctx); } catch { }
                }
                if (i < steps) Thread.Sleep(25);
            }
        }

        void Post(int musicCount)
        {
            string app = Util.Pretty(s.MusicApps.Count > 0 ? s.MusicApps[0] : "music");
            string who = Util.Pretty(holdBy);
            string text;
            int icon;
            if (!s.Enabled) { text = "Off"; icon = 0; }
            else if (holding && pausedByUs) { text = "Paused " + app + Util.Dash + who + " is playing"; icon = 2; }
            else if (holding && vols.Count > 0) { text = "Lowered " + app + Util.Dash + who + " is playing"; icon = 2; }
            else if (holding) { text = who + " is playing"; icon = 1; }
            else if (musicCount == 0) { text = "Waiting for " + app; icon = 1; }
            else { text = "Watching " + app; icon = 1; }
            if (text != lastStatus || icon != lastIcon)
            {
                lastStatus = text;
                lastIcon = icon;
                ui.SetStatus(text, icon);
            }
        }
    }

    // ------------------------------------------------------------------ tray UI
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool IsOn()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    var v = k == null ? null : k.GetValue("Interlude") as string;
                    return v != null && v.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("Interlude", "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue("Interlude", false);
            }
        }
    }

    static class Icons
    {
        // off, watching, music paused/lowered
        public static readonly Color[] Colors = {
            Color.FromArgb(140, 140, 140), Color.FromArgb(30, 185, 84), Color.FromArgb(240, 135, 30) };

        public static Icon Make(Color bg)
        {
            int sz = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bmp = Draw(sz, bg))
            {
                IntPtr h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        public static Bitmap Draw(int sz, Color bg)
        {
            var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float u = sz / 16f;
                using (var b = new SolidBrush(bg)) g.FillEllipse(b, 0.3f * u, 0.3f * u, 15.4f * u, 15.4f * u);
                using (var w = new SolidBrush(Color.White))
                {
                    g.FillEllipse(w, 3.6f * u, 9.0f * u, 5.4f * u, 4.0f * u);
                    g.FillRectangle(w, 7.5f * u, 3.0f * u, 1.5f * u, 8.4f * u);
                    g.FillPolygon(w, new[] {
                        new PointF(9.0f * u, 3.0f * u), new PointF(12.6f * u, 4.8f * u),
                        new PointF(12.6f * u, 6.9f * u), new PointF(9.0f * u, 5.2f * u) });
                }
            }
            return bmp;
        }
    }

    // ------------------------------------------------------------------ settings panel look
    class Theme
    {
        public Color Bg, Text, Sub, Seg, SegHover, Accent, AccentText, Border, Line;

        // Follows the Windows light/dark app setting.
        public static Theme Current()
        {
            bool light = true;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = key == null ? null : key.GetValue("AppsUseLightTheme");
                    if (v is int) light = (int)v != 0;
                }
            }
            catch { }
            var t = new Theme();
            if (light)
            {
                t.Bg = Color.FromArgb(249, 249, 249); t.Text = Color.FromArgb(28, 28, 28); t.Sub = Color.FromArgb(105, 105, 105);
                t.Seg = Color.FromArgb(235, 235, 235); t.SegHover = Color.FromArgb(221, 221, 221);
                t.Accent = Color.FromArgb(18, 130, 62); t.AccentText = Color.White;
                t.Border = Color.FromArgb(196, 196, 196); t.Line = Color.FromArgb(230, 230, 230);
            }
            else
            {
                t.Bg = Color.FromArgb(32, 32, 32); t.Text = Color.FromArgb(242, 242, 242); t.Sub = Color.FromArgb(160, 160, 160);
                t.Seg = Color.FromArgb(50, 50, 50); t.SegHover = Color.FromArgb(66, 66, 66);
                t.Accent = Color.FromArgb(30, 185, 84); t.AccentText = Color.FromArgb(12, 12, 12);
                t.Border = Color.FromArgb(70, 70, 70); t.Line = Color.FromArgb(48, 48, 48);
            }
            return t;
        }
    }

    static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void Fill(Graphics g, Color c, RectangleF r, float rad)
        {
            using (var b = new SolidBrush(c)) using (var p = Round(r, rad)) g.FillPath(b, p);
        }
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                              TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
    }

    abstract class Widget : Control
    {
        protected readonly Theme T;
        protected readonly float K;
        protected Widget(Theme t, float k)
        {
            T = t; K = k;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = t.Bg;
            ForeColor = t.Text;
            Cursor = Cursors.Hand;
        }
        protected int Px(float v) { return (int)Math.Round(v * K); }
    }

    // A row of buttons where exactly one is selected (like iOS segmented controls).
    class Segmented : Widget
    {
        readonly string[] labels;
        readonly int[] values;
        int hover = -1;
        public int Value;
        public event EventHandler Changed;

        public Segmented(Theme t, float k, string[] labels, int[] values) : base(t, k)
        {
            this.labels = labels;
            this.values = values;
        }

        Rectangle Cell(int i)
        {
            int n = labels.Length;
            int x0 = Width * i / n, x1 = Width * (i + 1) / n;
            return new Rectangle(x0, 0, x1 - x0, Height);
        }

        int Hit(int x) { return Math.Max(0, Math.Min(labels.Length - 1, x * labels.Length / Math.Max(1, Width))); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Gfx.Fill(g, T.Seg, new RectangleF(0, 0, Width - 1, Height - 1), Px(6));
            for (int i = 0; i < labels.Length; i++)
            {
                var c = Cell(i);
                var inner = new RectangleF(c.X + Px(2), Px(2), c.Width - Px(4) - (i == labels.Length - 1 ? 1 : 0), Height - Px(4) - 1);
                bool sel = values[i] == Value;
                if (sel) Gfx.Fill(g, T.Accent, inner, Px(4));
                else if (i == hover) Gfx.Fill(g, T.SegHover, inner, Px(4));
                TextRenderer.DrawText(g, labels[i], Font, c, sel ? T.AccentText : T.Text, Gfx.Center);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.X);
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int i = Hit(e.X);
            if (values[i] == Value) return;
            Value = values[i];
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }

    class Toggle : Widget
    {
        public bool On;
        public event EventHandler Changed;
        public Toggle(Theme t, float k) : base(t, k) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            float rad = r.Height / 2;
            if (On) Gfx.Fill(g, T.Accent, r, rad);
            else using (var pen = new Pen(T.Sub, Math.Max(1f, K))) using (var p = Gfx.Round(r, rad)) g.DrawPath(pen, p);
            float d = r.Height - Px(8);
            float x = On ? r.Right - Px(4) - d : r.X + Px(4);
            using (var b = new SolidBrush(On ? T.AccentText : T.Sub)) g.FillEllipse(b, x, r.Y + Px(4), d, d);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            On = !On;
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }

    class CheckRow : Widget
    {
        public bool Checked;
        public event EventHandler Changed;
        public CheckRow(Theme t, float k) : base(t, k) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float b = Px(16), top = (Height - b) / 2;
            var box = new RectangleF(1, top, b, b);
            if (Checked)
            {
                Gfx.Fill(g, T.Accent, box, Px(3));
                using (var pen = new Pen(T.AccentText, Math.Max(1.5f, 2 * K)))
                    g.DrawLines(pen, new[] {
                        new PointF(box.X + b * 0.24f, top + b * 0.52f), new PointF(box.X + b * 0.43f, top + b * 0.70f),
                        new PointF(box.X + b * 0.77f, top + b * 0.32f) });
            }
            else using (var pen = new Pen(T.Sub, Math.Max(1f, K))) using (var p = Gfx.Round(box, Px(3))) g.DrawPath(pen, p);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)b + Px(8), 0, Width, Height), T.Text, Gfx.Left);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Checked = !Checked;
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }

    class LinkBtn : Widget
    {
        bool hot;
        public LinkBtn(Theme t, float k, string text) : base(t, k) { Text = text; }
        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, hot ? T.Accent : T.Sub,
                Gfx.Center | (hot ? TextFormatFlags.Default : TextFormatFlags.Default));
            if (hot)
                using (var pen = new Pen(T.Accent))
                {
                    var sz = TextRenderer.MeasureText(Text, Font);
                    int x = (Width - sz.Width) / 2 + Px(3), y = (Height + sz.Height) / 2 - Px(2);
                    e.Graphics.DrawLine(pen, x, y, x + sz.Width - Px(6), y);
                }
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); }
    }

    // Clickable app "pills" that wrap onto several lines.
    class Chips : Widget
    {
        public List<string> Items = new List<string>();
        public Func<string, bool> IsOn;
        public event Action<string> Toggled;
        public string Empty = "";
        readonly List<Rectangle> rects = new List<Rectangle>();
        int hover = -1;

        public Chips(Theme t, float k) : base(t, k) { }

        static string Label(string item, bool on) { return (on ? Util.Check : "") + Util.Pretty(item); }

        public int Arrange(int width)
        {
            rects.Clear();
            if (Items.Count == 0) return Px(20);
            int x = 0, y = 0, h = Px(26), gap = Px(6);
            foreach (var it in Items)
            {
                int w = TextRenderer.MeasureText(Label(it, true), Font).Width + Px(18);
                if (x > 0 && x + w > width) { x = 0; y += h + gap; }
                rects.Add(new Rectangle(x, y, w, h));
                x += w + gap;
            }
            return y + h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Items.Count == 0)
            {
                TextRenderer.DrawText(g, Empty, Font, ClientRectangle, T.Sub, Gfx.Left);
                return;
            }
            for (int i = 0; i < Items.Count && i < rects.Count; i++)
            {
                var r = rects[i];
                bool on = IsOn != null && IsOn(Items[i]);
                Gfx.Fill(g, on ? T.Accent : (i == hover ? T.SegHover : T.Seg), new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), r.Height / 2f);
                TextRenderer.DrawText(g, Label(Items[i], on), Font, r, on ? T.AccentText : T.Text, Gfx.Center);
            }
        }

        int Hit(Point p) { for (int i = 0; i < rects.Count; i++) if (rects[i].Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i = Hit(e.Location);
            if (i < 0 || e.Button != MouseButtons.Left) return;
            if (Toggled != null) Toggled(Items[i]);
            Invalidate();
        }
    }

    // ------------------------------------------------------------------ the card at prayer time
    // Interlude's own notice, above the taskbar, in place of a Windows one. It never takes the keyboard away, and fades
    // away by itself, though not while the pointer is on it.
    class NoticeCard : Form
    {
        const int Room = 16, Gap = 12; // Room: for the shadow, round the card
        internal const int Comes = 200, Stays = 6000, Goes = 300; // ms: to appear, until it starts to go, to go
        readonly float k;
        readonly bool dark = Theme.Current().Bg.GetBrightness() < 0.5f;
        readonly string title, body;
        readonly Action opened;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        Rectangle card; // in the window
        float drawn = -1;
        int age, left, top, rise; // ms since it came up; where it ends up; how far it comes from

        [StructLayout(LayoutKind.Sequential)] struct Blend { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr source, ref Point from, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges r);

        public NoticeCard(string title, string body, Action opened)
        {
            this.title = title;
            this.body = body;
            this.opened = opened;
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Interlude notice";
            Cursor = Cursors.Hand;
            timer.Tick += delegate { Step(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x08000000 | 0x80 | 0x8; // layered, never active, not in Alt+Tab, on top
                return cp;
            }
        }

        public void Pop()
        {
            using (var picture = Render(title, body, dark, k, out card))
            {
                Size = picture.Size;
                Place();
                Show();
                timer.Start();
                Step();
            }
        }

        // The corner beside the clock: the bottom one, or the top one when the taskbar is up there.
        void Place()
        {
            var screen = Screen.PrimaryScreen;
            var area = screen.WorkingArea;
            bool above = area.Top > screen.Bounds.Top;
            int gap = (int)(Gap * k);
            left = area.Right - gap - card.Width - card.X;
            top = above ? area.Top + gap - card.Y : area.Bottom - gap - card.Bottom;
            rise = (int)((above ? -14 : 14) * k);

            // the Prayer times pill has a card of its own at this moment: this one does not lie over it
            var other = FindWindow(null, "NetSpeedPill notice");
            Edges r;
            if (other == IntPtr.Zero || !IsWindowVisible(other) || !GetWindowRect(other, out r)) return;
            var mine = new Rectangle(left + card.X, top + card.Y, card.Width, card.Height);
            if (!mine.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom))) return;
            top = above ? r.Bottom + gap - card.Y : r.Top - gap - card.Bottom;
        }

        // how solid the card is, so many ms after it came up
        internal static float Solid(int age)
        {
            if (age < Comes) { float t = 1 - age / (float)Comes; return 1 - t * t * t; }
            return age <= Stays ? 1 : Math.Max(0, 1 - (age - Stays) / (float)Goes);
        }

        void Step()
        {
            age += timer.Interval;
            if (age > Comes && card.Contains(PointToClient(Cursor.Position))) age = Comes; // the pointer holds it
            bool moves = SystemInformation.UIEffectsEnabled;
            float solid = moves ? Solid(age) : age < Stays ? 1 : 0;
            if (age >= Stays && solid <= 0) { Close(); return; }
            if (solid != drawn)
            {
                drawn = solid;
                Present(new Point(left, top + (age < Comes ? (int)(rise * (1 - solid)) : 0)), (byte)(255 * solid));
            }
            timer.Interval = age < Comes || age >= Stays ? 15 : 100;
        }

        void Present(Point at, byte alpha)
        {
            Rectangle c;
            using (var picture = Render(title, body, dark, k, out c))
            {
                IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bitmap);
                try
                {
                    var size = picture.Size;
                    var from = Point.Empty;
                    var blend = new Blend { Alpha = alpha, Format = 1 };
                    UpdateLayeredWindow(Handle, screen, ref at, ref size, memory, ref from, 0, ref blend, 2);
                }
                finally
                {
                    SelectObject(memory, old);
                    DeleteObject(bitmap);
                    DeleteDC(memory);
                    ReleaseDC(IntPtr.Zero, screen);
                }
            }
        }

        // The whole card as a picture with see-through surroundings: small and flat. A note, what happened, and one quiet
        // line under it.
        internal static Bitmap Render(string title, string body, bool dark, float k, out Rectangle card)
        {
            Func<float, int> px = v => (int)Math.Round(v * k);
            Color back = dark ? Color.FromArgb(23, 25, 30) : Color.FromArgb(251, 251, 252);
            Color ink = dark ? Color.FromArgb(243, 243, 244) : Color.FromArgb(26, 28, 33);
            Color muted = dark ? Color.FromArgb(162, 166, 174) : Color.FromArgb(90, 95, 105);
            Color violet = dark ? Color.FromArgb(221, 176, 255) : Color.FromArgb(122, 72, 168);

            using (var strong = new Font("Segoe UI Semibold", px(13), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var small = new Font("Segoe UI", px(12), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var signs = new Font("Segoe MDL2 Assets", px(16), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                int textLeft = px(42), after = px(18), room = px(Room), wide = px(260);
                using (var probe = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(probe))
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    float longest = Math.Max(g.MeasureString(title, strong, 2000, format).Width, g.MeasureString(body, small, 2000, format).Width);
                    wide = Math.Max(wide, textLeft + (int)Math.Ceiling(longest) + after); // longer words make it wider, not taller
                }
                card = new Rectangle(room, room, wide, px(56));

                var picture = new Bitmap(card.Width + 2 * room, card.Height + 2 * room, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(picture))
                using (var shape = Gfx.Round(card, px(8)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                    for (int i = px(10); i > 0; i -= 2) // a faint shadow, to lift it off what is behind
                        using (var b = new SolidBrush(Color.FromArgb(dark ? 11 : 6, 0, 0, 0)))
                        using (var p = Gfx.Round(new RectangleF(card.X - i, card.Y - i + px(4), card.Width + 2 * i, card.Height + 2 * i), px(8) + i))
                            g.FillPath(b, p);

                    g.CompositingMode = CompositingMode.SourceCopy; // no shadow shows through the card
                    using (var b = new SolidBrush(back)) g.FillPath(b, shape);
                    g.CompositingMode = CompositingMode.SourceOver;
                    using (var pen = new Pen(Color.FromArgb(26, dark ? Color.White : Color.Black), Math.Max(1f, k))) g.DrawPath(pen, shape);

                    using (var centred = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    using (var b = new SolidBrush(violet))
                        g.DrawString("\uE8D6", signs, b, new RectangleF(card.X + px(10), card.Y, px(24), card.Height), centred);
                    using (var b = new SolidBrush(ink)) g.DrawString(title, strong, b, new PointF(card.X + textLeft, card.Y + px(10)), format);
                    using (var b = new SolidBrush(muted)) g.DrawString(body, small, b, new PointF(card.X + textLeft, card.Y + px(29)), format);
                }
                return picture;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // a click does not take the keyboard from what has it
            base.WndProc(ref m);
        }

        // a click on it opens Interlude
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !card.Contains(e.Location)) return;
            var then = opened;
            Close();
            if (then != null) then();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------ settings panel (stays open while you change things)
    class SettingsPanel : Form
    {
        readonly TrayApp app;
        readonly Theme t;
        readonly float k;
        readonly Font fTitle, fSmall, fHead, fBody;
        readonly Toggle tgEnabled;
        readonly Label lblTitle, lblStatus, lblDesc, hMode, hStop, hBack, hPrayer, hIgnore;
        readonly Segmented segMode, segStart, segFadeOut, segDuck, segSmart, segResume, segFadeIn, segPrayer;
        readonly Label rStart, rFadeOut, rDuck, rSmart, rResume, rFadeIn;
        readonly Chips chips, prayers;
        readonly CheckRow chkStartup;
        readonly LinkBtn lnkFile, lnkQuit;
        readonly List<int> lines = new List<int>();
        Bitmap headIcon;
        int headIconKind = -1;
        Rectangle headIconRect;
        int bottomAnchor = -1;

        Settings S { get { return app.settings; } }
        int Px(float v) { return (int)Math.Round(v * k); }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // drop shadow
                cp.ExStyle |= 0x80;       // tool window: not in Alt+Tab
                return cp;
            }
        }

        public SettingsPanel(TrayApp app)
        {
            this.app = app;
            t = Theme.Current();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = t.Bg;
            ForeColor = t.Text;
            Text = "Interlude";
            fBody = new Font("Segoe UI", 9f);
            fTitle = new Font("Segoe UI Semibold", 11.5f);
            fSmall = new Font("Segoe UI", 8.5f);
            fHead = new Font("Segoe UI Semibold", 7.75f);
            Font = fBody;
            using (var g = CreateGraphics()) k = g.DpiX / 96f;

            lblTitle = MakeLabel("Interlude", fTitle, t.Text);
            lblStatus = MakeLabel("", fSmall, t.Sub);
            tgEnabled = new Toggle(t, k);
            tgEnabled.Changed += delegate { S.Enabled = tgEnabled.On; app.Changed(); };
            Controls.Add(tgEnabled);

            hMode = MakeLabel("WHEN ANOTHER APP PLAYS SOUND", fHead, t.Sub);
            segMode = Seg(new[] { "Pause music", "Lower volume", "Smart" }, new[] { 0, 1, 2 }, v => S.Mode = (Mode)v);
            lblDesc = MakeLabel("", fSmall, t.Sub);
            lblDesc.AutoSize = false;

            hStop = MakeLabel("", fHead, t.Sub);
            rStart = MakeLabel("", fBody, t.Text);
            segStart = Seg(new[] { "Now", "0.5s", "1s", "2s", "3s" }, new[] { 0, 500, 1000, 2000, 3000 }, v => S.StartDelayMs = v);
            rFadeOut = MakeLabel("Fade out", fBody, t.Text);
            segFadeOut = Seg(new[] { "Off", "0.5s", "1s", "2s", "3s" }, new[] { 0, 500, 1000, 2000, 3000 }, v => S.FadeOutMs = v);
            rDuck = MakeLabel("Lower to", fBody, t.Text);
            segDuck = Seg(new[] { "Mute", "10%", "20%", "30%", "50%" }, new[] { 0, 10, 20, 30, 50 }, v => S.DuckPercent = v);
            rSmart = MakeLabel("Pause if over", fBody, t.Text);
            segSmart = Seg(new[] { "5s", "10s", "20s", "30s", "60s" }, new[] { 5, 10, 20, 30, 60 }, v => S.SmartPauseAfterSec = v);

            hBack = MakeLabel("", fHead, t.Sub);
            rResume = MakeLabel("", fBody, t.Text);
            segResume = Seg(new[] { "Now", "1s", "3s", "5s", "10s" }, new[] { 500, 1000, 3000, 5000, 10000 }, v => S.ResumeDelayMs = v);
            rFadeIn = MakeLabel("Fade in", fBody, t.Text);
            segFadeIn = Seg(new[] { "Off", "0.5s", "1s", "2s", "3s" }, new[] { 0, 500, 1000, 2000, 3000 }, v => S.FadeInMs = v);

            hPrayer = MakeLabel("AT PRAYER TIME" + Util.Dot + "needs the Prayer times pill", fHead, t.Sub);
            segPrayer = Seg(new[] { "Pause music", "Only tell me", "Nothing" }, new[] { 0, 1, 2 }, v => S.AtPrayer = (PrayerAction)v);
            prayers = new Chips(t, k) { Items = Settings.PrayerNames.Where(n => n != null).ToList() };
            prayers.IsOn = n => S.Prayers[Array.IndexOf(Settings.PrayerNames, n)];
            prayers.Toggled += n => { int i = Array.IndexOf(Settings.PrayerNames, n); S.Prayers[i] = !S.Prayers[i]; app.Changed(); };
            Controls.Add(prayers);

            hIgnore = MakeLabel("NEVER PAUSE FOR" + Util.Dot + "click an app to ignore it", fHead, t.Sub);
            chips = new Chips(t, k) { Empty = "Apps that play sound will show up here." };
            chips.IsOn = n => S.IgnoreApps.Contains(n);
            chips.Toggled += n => { if (!S.IgnoreApps.Remove(n)) S.IgnoreApps.Add(n); app.Changed(); };
            Controls.Add(chips);

            chkStartup = new CheckRow(t, k) { Text = "Start with Windows" };
            chkStartup.Changed += delegate
            {
                try { Startup.Set(chkStartup.Checked); } catch { }
                chkStartup.Checked = Startup.IsOn();
                chkStartup.Invalidate();
            };
            Controls.Add(chkStartup);
            lnkFile = Link("More settings", delegate { app.OpenSettingsFile(); });
            lnkQuit = Link("Quit", delegate { Close(); app.Exit(); });

            Deactivate += delegate { if (!IsDisposed) Close(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            RefreshAll();
        }

        Label MakeLabel(string text, Font font, Color color)
        {
            var l = new Label { Text = text, Font = font, ForeColor = color, BackColor = t.Bg, AutoSize = true, UseMnemonic = false };
            Controls.Add(l);
            return l;
        }

        Segmented Seg(string[] labels, int[] values, Action<int> set)
        {
            var s = new Segmented(t, k, labels, values);
            s.Changed += delegate { set(s.Value); app.Changed(); };
            Controls.Add(s);
            return s;
        }

        LinkBtn Link(string text, EventHandler click)
        {
            var l = new LinkBtn(t, k, text);
            l.Click += click;
            Controls.Add(l);
            return l;
        }

        public void RefreshAll()
        {
            var s = S;
            bool pause = s.Mode == Mode.Pause;
            tgEnabled.On = s.Enabled;
            segMode.Value = (int)s.Mode;
            segStart.Value = s.StartDelayMs;
            segFadeOut.Value = s.FadeOutMs;
            segDuck.Value = s.DuckPercent;
            segSmart.Value = s.SmartPauseAfterSec;
            segResume.Value = s.ResumeDelayMs <= 500 ? 500 : s.ResumeDelayMs;
            segFadeIn.Value = s.FadeInMs;
            segPrayer.Value = (int)s.AtPrayer;

            hStop.Text = pause ? "STOPPING THE MUSIC" : "LOWERING THE MUSIC";
            hBack.Text = pause ? "BRINGING IT BACK" : "TURNING IT BACK UP";
            rStart.Text = pause ? "Pause after" : "Lower after";
            rResume.Text = pause ? "Resume after" : "Restore after";
            lblDesc.Text = Describe(s);

            var names = new SortedSet<string>(app.SeenApps());
            foreach (var n in s.IgnoreApps) names.Add(n);
            chips.Items = names.ToList();
            chkStartup.Checked = Startup.IsOn();
            SetStatus(app.StatusText, app.StatusIcon);
            foreach (Control c in Controls) c.Invalidate();
            Relayout();
        }

        static string Sec(int ms)
        {
            double v = ms / 1000.0;
            return v.ToString("0.#", CultureInfo.InvariantCulture) + (v == 1 ? " second" : " seconds");
        }

        // One plain sentence that says exactly what will happen with the current settings.
        static string Describe(Settings s)
        {
            if (!s.Enabled) return "Interlude is off. Your music won't be touched until you switch it back on.";
            string m = Util.Pretty(s.MusicApps.Count > 0 ? s.MusicApps[0] : "music");
            string start = s.StartDelayMs == 0 ? "as soon as" : Sec(s.StartDelayMs) + " after";
            string back = s.ResumeDelayMs <= 500 ? "as soon as" : Sec(s.ResumeDelayMs) + " after";
            string outFx = s.FadeOutMs > 0 ? ", fading out over " + Sec(s.FadeOutMs) : "";
            string inFx = s.FadeInMs > 0 ? ", fading in over " + Sec(s.FadeInMs) : "";
            string low = s.DuckPercent == 0 ? "silent" : s.DuckPercent + "% volume";
            switch (s.Mode)
            {
                case Mode.Duck:
                    return m + " drops to " + low + " " + start + " another app starts playing" + outFx +
                           ". It comes back " + back + " that app goes quiet" + inFx + ".";
                case Mode.Smart:
                    return m + " drops to " + low + " " + start + " another app starts playing" + outFx + ". If it keeps playing for " +
                           Sec(s.SmartPauseAfterSec * 1000) + ", " + m + " pauses. It comes back " + back + " that app goes quiet" + inFx + ".";
                default:
                    return m + " pauses " + start + " another app starts playing" + outFx +
                           ". It plays again " + back + " that app goes quiet" + inFx + ".";
            }
        }

        public void SetStatus(string text, int icon)
        {
            lblStatus.Text = text;
            if (icon != headIconKind)
            {
                if (headIcon != null) headIcon.Dispose();
                headIcon = Icons.Draw(Px(30), Icons.Colors[icon]);
                headIconKind = icon;
                Invalidate(headIconRect);
            }
        }

        void Relayout()
        {
            SuspendLayout();
            int W = Px(380), P = Px(16), inner = W - 2 * P, labelW = Px(98), rowH = Px(28), y = P;
            lines.Clear();

            headIconRect = new Rectangle(P, y + Px(2), Px(30), Px(30));
            lblTitle.Location = new Point(P + Px(38), y - Px(2));
            lblStatus.Location = new Point(P + Px(39), y + Px(19));
            tgEnabled.Bounds = new Rectangle(W - P - Px(44), y + Px(6), Px(44), Px(22));
            y += Px(46); lines.Add(y); y += Px(12);

            hMode.Location = new Point(P - Px(2), y); y += Px(20);
            segMode.Bounds = new Rectangle(P, y, inner, Px(32)); y += Px(38);
            int dh = TextRenderer.MeasureText(lblDesc.Text, lblDesc.Font, new Size(inner, 2000), TextFormatFlags.WordBreak).Height;
            lblDesc.Bounds = new Rectangle(P - Px(2), y, inner + Px(4), dh + Px(4)); y += dh + Px(12);

            lines.Add(y); y += Px(12);
            hStop.Location = new Point(P - Px(2), y); y += Px(22);
            y = Row(rStart, segStart, y, true, P, labelW, inner, rowH);
            y = Row(rFadeOut, segFadeOut, y, true, P, labelW, inner, rowH);
            y = Row(rDuck, segDuck, y, S.Mode != Mode.Pause, P, labelW, inner, rowH);
            y = Row(rSmart, segSmart, y, S.Mode == Mode.Smart, P, labelW, inner, rowH);

            y += Px(4); lines.Add(y); y += Px(12);
            hBack.Location = new Point(P - Px(2), y); y += Px(22);
            y = Row(rResume, segResume, y, true, P, labelW, inner, rowH);
            y = Row(rFadeIn, segFadeIn, y, true, P, labelW, inner, rowH);

            y += Px(4); lines.Add(y); y += Px(12);
            hPrayer.Location = new Point(P - Px(2), y); y += Px(22);
            segPrayer.Bounds = new Rectangle(P, y, inner, rowH); y += rowH + Px(8);
            bool which = S.AtPrayer != PrayerAction.Off;
            prayers.Visible = which; // reads as false until the panel is shown, so it is not asked
            if (which)
            {
                int ph = prayers.Arrange(inner);
                prayers.Bounds = new Rectangle(P, y, inner, ph); y += ph + Px(8);
            }

            y += Px(4); lines.Add(y); y += Px(12);
            hIgnore.Location = new Point(P - Px(2), y); y += Px(22);
            int ch = chips.Arrange(inner);
            chips.Bounds = new Rectangle(P, y, inner, ch); y += ch + Px(14);

            lines.Add(y); y += Px(8);
            int fh = Px(26);
            chkStartup.Bounds = new Rectangle(P, y, TextRenderer.MeasureText(chkStartup.Text, Font).Width + Px(30), fh);
            int qw = TextRenderer.MeasureText(lnkQuit.Text, Font).Width + Px(10);
            int mw = TextRenderer.MeasureText(lnkFile.Text, Font).Width + Px(10);
            lnkQuit.Bounds = new Rectangle(W - P - qw + Px(5), y, qw, fh);
            lnkFile.Bounds = new Rectangle(lnkQuit.Left - Px(8) - mw, y, mw, fh);
            y += fh + Px(10);

            ClientSize = new Size(W, y);
            if (bottomAnchor >= 0)
            {
                var wa = Screen.FromControl(this).WorkingArea;
                Top = Math.Max(wa.Top, bottomAnchor - Height); // never off the top of small screens
            }
            ResumeLayout();
            Invalidate();
        }

        int Row(Label l, Segmented s, int y, bool visible, int P, int labelW, int inner, int rowH)
        {
            l.Visible = s.Visible = visible;
            if (!visible) return y;
            l.Location = new Point(P - Px(3), y + (rowH - l.PreferredHeight) / 2);
            s.Bounds = new Rectangle(P + labelW, y, inner - labelW, rowH);
            return y + rowH + Px(6);
        }

        public void ShowNear(Point p)
        {
            var wa = Screen.FromPoint(p).WorkingArea;
            Left = Math.Max(wa.Left + Px(8), Math.Min(p.X - Width / 2, wa.Right - Width - Px(8)));
            if (p.Y < wa.Top + wa.Height / 2) { bottomAnchor = -1; Top = wa.Top + Px(8); } // taskbar at the top
            else { bottomAnchor = wa.Bottom - Px(8); Top = bottomAnchor - Height; }
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var pen = new Pen(t.Line)) foreach (int y in lines) g.DrawLine(pen, 0, y, ClientSize.Width, y);
            using (var pen = new Pen(t.Border)) g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (headIcon != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawImage(headIcon, headIconRect);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing); // child labels go first, then the fonts they used
            if (disposing)
            {
                if (headIcon != null) headIcon.Dispose();
                fTitle.Dispose(); fSmall.Dispose(); fHead.Dispose(); fBody.Dispose();
            }
        }
    }

    // ------------------------------------------------------------------ tray icon
    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Control invoker = new Control();
        readonly Icon[] icons = new Icon[3];
        readonly Engine engine;
        internal Settings settings;
        internal string StatusText = "Starting...";
        internal int StatusIcon = 1;
        SettingsPanel panel;
        NoticeCard notice;
        int panelClosedAt = -100000;
        volatile bool exiting;
        public const string ShowEventName = @"Local\Interlude.ShowPanel";
        readonly EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        public const string QuitEventName = @"Local\Interlude.Quit";
        readonly EventWaitHandle quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);

        public TrayApp(bool debug)
        {
            IntPtr forceHandle = invoker.Handle;
            BarMenu.Failed = delegate(Exception e) { ErrorLog.Write("menu", e); };
            settings = Settings.Load();
            for (int i = 0; i < 3; i++) icons[i] = Icons.Make(Icons.Colors[i]);

            tray.Icon = icons[settings.Enabled ? 1 : 0];
            tray.Text = "Interlude";
            // Right-click: small quick menu. Left-click: the settings panel.
            tray.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); else if (e.Button == MouseButtons.Right) OpenMenu(); };
            tray.BalloonTipClicked += delegate { ShowPanel(); };
            tray.Visible = true;

            // Opening Interlude.exe again (e.g. from a desktop shortcut) shows the panel near the clock.
            ThreadPool.RegisterWaitForSingleObject(showEvent, delegate
            {
                try
                {
                    if (exiting || !invoker.IsHandleCreated) return;
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        var wa = Screen.PrimaryScreen.WorkingArea;
                        ShowPanel(new Point(wa.Right, wa.Bottom));
                    });
                }
                catch { }
            }, null, -1, false);

            // "Interlude.exe --quit" closes this copy cleanly.
            ThreadPool.RegisterWaitForSingleObject(quitEvent, delegate
            {
                try
                {
                    if (exiting || !invoker.IsHandleCreated) return;
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        if (panel != null) panel.Close();
                        Exit();
                    });
                }
                catch { }
            }, null, -1, true);

            engine = new Engine(this, settings.Clone(), debug);
            engine.Start();
            HubLink.HearPrayers(engine.Prayer);
            HubLink.Listen(delegate { if (!exiting && invoker.IsHandleCreated) invoker.BeginInvoke((MethodInvoker)ReloadIfEdited); });
            SystemEvents.SessionEnding += delegate { engine.Stop(); };

            // First run: say where Interlude lives, and open the panel so its settings are easy to find.
            if (settings.FirstRun)
            {
                settings.Save();
                tray.ShowBalloonTip(8000, "Interlude is running",
                    "Your music pauses while other apps play sound, then comes back. Click the note icon in the tray for settings.",
                    ToolTipIcon.Info);
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    ShowPanel(new Point(wa.Right, wa.Bottom));
                });
            }
        }

        void OpenMenu()
        {
            ReloadIfEdited();
            var at = Cursor.Position;
            var menu = new BarMenu();
            menu.Add("\uE8D6", "Open Interlude", "or click the note", delegate { ShowPanel(at); });
            menu.Add("\uE769", "Quiet the music", settings.Enabled ? "while other apps play sound" : "off, the music plays on", settings.Enabled,
                delegate { settings.Enabled = !settings.Enabled; Changed(); });
            PillLines.End(menu, "interlude", "Interlude", Exit);
            menu.Closed = Native.TrimMemory;
            menu.OpenAtPointer();
        }

        void TogglePanel()
        {
            if (panel != null) { panel.Close(); return; }
            // Clicking the tray icon while the panel is open closes it first; don't reopen right away.
            if (unchecked(Environment.TickCount - panelClosedAt) < 400) return;
            ShowPanel();
        }

        void ShowPanel() { ShowPanel(Cursor.Position); }

        void ShowPanel(Point near)
        {
            if (panel != null) { panel.Activate(); Native.SetForegroundWindow(panel.Handle); return; }
            ReloadIfEdited();
            panel = new SettingsPanel(this);
            panel.FormClosed += delegate
            {
                panel = null;
                panelClosedAt = Environment.TickCount;
                Native.TrimMemory();
            };
            panel.ShowNear(near);
        }

        internal List<string> SeenApps() { return engine.SeenApps(TimeSpan.FromMinutes(30)); }
        internal SettingsPanel NewPanelForTest() { return new SettingsPanel(this); }

        internal void OpenSettingsFile()
        {
            settings.Save();
            try { Process.Start("notepad.exe", "\"" + Settings.FilePath + "\""); } catch { }
        }

        void ReloadIfEdited()
        {
            try
            {
                if (File.Exists(Settings.FilePath) && File.GetLastWriteTimeUtc(Settings.FilePath) != settings.FileTime)
                {
                    settings = Settings.Load();
                    engine.Update(settings.Clone());
                    if (panel != null) panel.RefreshAll();
                }
            }
            catch (Exception e) { ErrorLog.Write("reading the settings", e); }
        }

        internal void Changed()
        {
            settings.Save();
            engine.Update(settings.Clone());
            if (panel != null) panel.RefreshAll();
        }

        // Called from the engine thread.
        public void Notify(string title, string text)
        {
            if (exiting || !invoker.IsHandleCreated) return;
            try
            {
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    if (exiting) return;
                    if (notice != null) notice.Close();
                    notice = new NoticeCard(title, text, delegate { ShowPanel(); });
                    notice.FormClosed += delegate { notice = null; Native.TrimMemory(); };
                    notice.Pop();
                });
            }
            catch (InvalidOperationException) { } // closing meanwhile
        }

        // Called from the engine thread.
        public void SetStatus(string text, int icon)
        {
            if (exiting || !invoker.IsHandleCreated) return;
            try
            {
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    if (exiting) return;
                    StatusText = text;
                    StatusIcon = icon;
                    string tip = "Interlude: " + text;
                    tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                    tray.Icon = icons[icon];
                    if (panel != null) panel.SetStatus(text, icon);
                });
            }
            catch { }
        }

        internal void Exit()
        {
            if (exiting) return;
            exiting = true;
            engine.Stop();
            if (notice != null) notice.Close();
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }

    // ------------------------------------------------------------------ Interlude.exe --selftest <folder>
    // Builds and paints the settings panel many times off-screen and checks nothing leaks.
    static class SelfTest
    {
        [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

        static string Counts()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using (var p = Process.GetCurrentProcess())
                return string.Format("handles={0} gdi={1} user={2} private={3:0.0}MB",
                    p.HandleCount, GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1), p.PrivateMemorySize64 / 1048576.0);
        }

        static float ScreenScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        public static void Run(string folder)
        {
            var sb = new StringBuilder();
            Directory.CreateDirectory(folder);
            var app = new TrayApp(false);
            var original = app.settings.Mode;
            try
            {
                for (int round = 0; round <= 200; round++)
                {
                    app.settings.Mode = (Mode)(round % 3);
                    using (var p = app.NewPanelForTest())
                    {
                        p.RefreshAll();
                        IntPtr h = p.Handle;
                        foreach (Control c in p.Controls) h = c.Handle; // create every child so it gets painted
                        using (var bmp = new Bitmap(p.Width, p.Height))
                        {
                            p.DrawToBitmap(bmp, new Rectangle(0, 0, p.Width, p.Height));
                            if (round < 3) bmp.Save(Path.Combine(folder, "panel-" + app.settings.Mode + ".png"), ImageFormat.Png);
                        }
                    }
                    if (round == 3 || round % 50 == 0) sb.AppendLine("round " + round + ": " + Counts());
                }
                for (int i = 0; i < 4; i++) // the card at prayer time: paused and asked, dark and light
                {
                    Rectangle card;
                    bool paused = i < 2, dark = i % 2 == 0;
                    using (var picture = NoticeCard.Render(paused ? "Paused for Asr" : "Time for Asr", paused ? "Press play when you are ready." : "Please pause your music.",
                        dark, ScreenScale(), out card))
                    using (var on = new Bitmap(picture.Width, picture.Height))
                    using (var g = Graphics.FromImage(on))
                    {
                        g.Clear(dark ? Color.FromArgb(58, 66, 82) : Color.FromArgb(160, 170, 188));
                        g.DrawImage(picture, 0, 0, picture.Width, picture.Height);
                        on.Save(Path.Combine(folder, "card-" + (paused ? "paused" : "ask") + (dark ? "-dark" : "-light") + ".png"), ImageFormat.Png);
                    }
                }
                sb.AppendLine("OK");
            }
            catch (Exception ex) { sb.AppendLine("FAILED: " + ex); }
            app.settings.Mode = original;
            app.Exit();
            File.WriteAllText(Path.Combine(folder, "selftest.txt"), sb.ToString());
        }
    }

    // ------------------------------------------------------------------ Interlude.exe --diag [file]
    static class Diag
    {
        public static void Run(string outFile)
        {
            var sb = new StringBuilder();
            var t = new Thread(() => Collect(sb));
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join();
            if (string.IsNullOrEmpty(outFile)) outFile = Path.Combine(Settings.Dir, "diag.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
            File.WriteAllText(outFile, sb.ToString());
        }

        static void Collect(StringBuilder sb)
        {
            var s = Settings.Load();
            sb.AppendLine("Interlude diagnostics " + DateTime.Now.ToString("s"));
            sb.AppendLine("Music apps: " + string.Join(",", s.MusicApps) + "   Ignored: " + string.Join(",", s.IgnoreApps));
            sb.AppendLine();
            sb.AppendLine("Audio sessions (loudest peak over 2 seconds):");
            try
            {
                var scanner = new AudioScanner(null);
                var peak = new Dictionary<string, float>();
                var desc = new Dictionary<string, string>();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < 20; i++)
                {
                    var list = scanner.Update(sw.ElapsedMilliseconds);
                    foreach (var a in list)
                    {
                        string key = (a.Name.Length > 0 ? a.Name : "?") + " (pid " + a.Pid + ")";
                        float p;
                        peak.TryGetValue(key, out p);
                        peak[key] = Math.Max(p, a.Peak);
                        string role = a.IsSystem ? "system" : Settings.Matches(a.Name, s.MusicApps) ? "MUSIC" :
                                      Settings.Matches(a.Name, s.IgnoreApps) ? "ignored" : "other";
                        float vol = -1;
                        var v = a.Volume;
                        if (v != null) v.GetMasterVolume(out vol);
                        desc[key] = role.PadRight(7) + "  vol=" + vol.ToString("0.00", CultureInfo.InvariantCulture);
                    }
                    Thread.Sleep(100);
                }
                foreach (var k in peak.Keys.OrderBy(x => x))
                    sb.AppendLine("  " + k.PadRight(36) + desc[k] + "  peak=" + peak[k].ToString("0.000", CultureInfo.InvariantCulture));
                scanner.Dispose();
            }
            catch (Exception ex) { sb.AppendLine("  ERROR: " + ex); }
            sb.AppendLine();
            sb.AppendLine("Media sessions (Windows media controls):");
            sb.Append(new MediaWatcher().Dump());
        }
    }
}
