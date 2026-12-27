// The panel behind a click on the pill: what is slowing the PC down, and Boost. The look of it is in PanelLook.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

sealed class Details : Layer
{
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int button);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT point);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);

    // timers of this window; the first one measures for the pill too
    const int Measure = 1, CacheTimer = 2, BoostTimer = 3, OutsideTimer = 5, FirstLook = 6, CleanTimer = 7;
    const int NoteTime = 15000, Pause = 10000; // milliseconds

    readonly Pulse owner;
    readonly PanelState state;
    PanelLook look;
    int pressed, priorApp;
    long noteUntil;
    bool unseen; // the note was made while the panel was closed

    public Details(Pulse pulse)
    {
        owner = pulse;
        state = new PanelState { Metrics = owner.Metrics, Auto = owner.Auto, Temp = owner.Temp, Cleanup = new Cleanup(CleanPlaces.OfUser()) };
        Create("PulsePill performance", 0);
    }

    // Deep cleanup is at work, or shows what it found: the cleaning that runs by itself waits then.
    public bool AtWork { get { var c = state.Cleanup; return c.Working || Visible && c.Stage != Cleanup.Nothing; } }

    long Now { get { return owner.Metrics.Clock.ElapsedMilliseconds; } }
    public bool Visible { get { return Native.IsWindowVisible(Handle); } }

    // ---- opening and closing ----

    public void Toggle() { if (Visible) Hide(); else Show(); }

    public void Show()
    {
        if (Native.GetForegroundWindow() != Handle) priorApp = Boost.ForegroundPid();
        state.Hover = state.Focus = pressed = 0;
        if (unseen) { unseen = false; noteUntil = Now + NoteTime; }
        var clean = state.Cleanup;
        if (!clean.Working && (clean.Stage == Cleanup.Done || DateTime.UtcNow - clean.Finished > TimeSpan.FromMinutes(10))) { clean.Forget(); state.Cleans = false; } // what was found then may be different now
        if (clean.Working) Native.SetTimer(Handle, (IntPtr)CleanTimer, 200, IntPtr.Zero);
        Render();
        Native.ShowWindow(Handle, 5);
        Native.SetForegroundWindow(Handle);
        SetFocus(Handle);
        mouseButtons = ButtonsDown();
        if (Visible) Native.SetTimer(Handle, (IntPtr)OutsideTimer, 30, IntPtr.Zero);
    }

    public void Hide()
    {
        Native.KillTimer(Handle, (IntPtr)OutsideTimer);
        Native.KillTimer(Handle, (IntPtr)CleanTimer);
        OpenList(-1); // nothing is asked about apps while nobody looks
        state.Hover = state.Focus = pressed = 0;
        if (Visible) Native.ShowWindow(Handle, 0);
    }

    public override void Destroy()
    {
        OpenList(-1);
        state.Cleanup.Stop();
        if (boost != null) { boost.Dispose(); boost = null; }
        if (helper != null) { helper.Dispose(); helper = null; }
        base.Destroy();
    }

    // A click on another pill does not always take the keyboard away from here. The buttons are only looked at while the
    // panel is on screen.
    int mouseButtons;
    static int ButtonsDown()
    {
        return (GetAsyncKeyState(1) < 0 ? 1 : 0) | (GetAsyncKeyState(2) < 0 ? 2 : 0) | (GetAsyncKeyState(4) < 0 ? 4 : 0);
    }

    void CheckOutside()
    {
        if (!Visible) return;
        int current = ButtonsDown(), changed = current & ~mouseButtons;
        mouseButtons = current;
        Native.POINT point;
        if (changed == 0 || owner.MenuActive || !Native.GetCursorPos(out point)) return;
        IntPtr hit = WindowFromPoint(point);
        if (hit != Handle && hit != owner.Handle) Hide();
    }

    // ---- what it shows ----

    public void Render()
    {
        if (!state.Working && !unseen && Now > noteUntil) state.Note = null;
        var screen = Desk.Area();
        state.Room = screen.Bottom - screen.Top - 2 * Desk.Edge;
        look = new PanelLook(state);
        int w = look.PixelsWide, h = look.PixelsHigh;
        var s = owner.Slot;
        int centre = owner.X + s.W / 2;
        if (s.W == 0) { var r = Desk.Area(); centre = r.Right - w / 2; s.Y = r.Bottom; }
        var at = Desk.Beside(new Native.RECT { Top = s.Y, Bottom = s.Y + s.H }, centre - w / 2, w, h, Paint.Px(10));
        X = at.X;
        Y = at.Y;
        look.Draw(Surface(w, h));
        Present();
    }

    // at each measuring of the pill
    public void Refreshed()
    {
        if (!Visible) return;
        if (state.Loads != null && !starting) state.Loads.Read();
        Render();
    }

    bool starting; // a list has just opened: its first numbers come after a moment
    void OpenList(int which)
    {
        if (state.Open == which) return;
        Native.KillTimer(Handle, (IntPtr)FirstLook);
        if (state.Loads != null) state.Loads.Dispose();
        state.Loads = null;
        starting = false;
        state.Open = which;
        if (which < 0) return;
        state.Loads = new AppLoads(which);
        if (which == AppLoads.Memory) return;
        starting = true;
        Native.SetTimer(Handle, (IntPtr)FirstLook, 700, IntPtr.Zero);
    }

    void Report(string text)
    {
        state.Note = text;
        state.Working = false;
        noteUntil = Now + NoteTime;
        unseen = !Visible;
        if (Visible) Render();
    }

    public void Manager()
    {
        try { using (Process p = Process.Start(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"))) { } }
        catch (Exception e) { Log.Write(e); Report("Task Manager did not open."); }
    }

    // ---- Deep cleanup: the work is in Cleanup.cs, on a thread of its own ----

    public void CleanUp()
    {
        if (!Visible) Show();
        OpenList(-1);
        state.Cleans = true;
        state.Focus = 0;
        if (state.Cleanup.Stage == Cleanup.Nothing) state.Cleanup.Look();
        Native.SetTimer(Handle, (IntPtr)CleanTimer, 200, IntPtr.Zero);
        Render();
    }

    // while it works and somebody looks
    void CleanStep()
    {
        if (!state.Cleanup.Working) Native.KillTimer(Handle, (IntPtr)CleanTimer);
        if (Visible) Render();
    }

    void CleanGo()
    {
        var clean = state.Cleanup;
        if (clean.Working)
        {
            if (!clean.Settled) return;
            bool looks = clean.Stage == Cleanup.Looking;
            clean.Stop();
            if (looks) { CleanBack(); return; } // half a look is worth nothing
        }
        else if (clean.Stage == Cleanup.Found) clean.Clean();
        else if (clean.Stage == Cleanup.Done) { CleanBack(); return; }
        else clean.Look();
        Native.SetTimer(Handle, (IntPtr)CleanTimer, 200, IntPtr.Zero);
        Render();
    }

    // to the readings; what is being done goes on
    void CleanBack()
    {
        state.Cleanup.Forget();
        state.Cleans = false;
        state.Focus = state.Hover = 0;
        Render();
    }

    void StorageSettings()
    {
        try { using (Process p = Process.Start("ms-settings:storagesense")) { } }
        catch (Exception e) { Log.Write(e); state.Cleans = false; Report("The Settings of Windows did not open."); }
    }

    // ---- the file cache: a second copy of this program does it, with the rights that Windows asks for ----

    Process helper;
    double cacheBefore;

    public void FlushFileCache()
    {
        if (state.Working) return;
        Show();
        state.Working = true;
        state.Note = "Windows asks for your permission\u2026";
        cacheBefore = owner.Metrics.Current.Cache;
        Render();
        try
        {
            helper = Process.Start(new ProcessStartInfo(Pulse.Exe, "--flush-file-cache") { Verb = "runas", UseShellExecute = true });
            if (helper == null) { Report("The file cache was not emptied."); return; }
            Native.SetTimer(Handle, (IntPtr)CacheTimer, 750, IntPtr.Zero);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Report(e.NativeErrorCode == 1223 ? "Cancelled. Nothing was changed." : "The file cache was not emptied (" + e.NativeErrorCode + ").");
        }
    }

    void CheckCache()
    {
        if (helper == null || !helper.HasExited) return;
        int code = helper.ExitCode;
        helper.Dispose();
        helper = null;
        Native.KillTimer(Handle, (IntPtr)CacheTimer);
        if (code != 0) { Report("Windows did not allow it (" + code + ")."); return; }
        owner.Refresh();
        owner.StartTimer();
        double after = owner.Metrics.Current.Cache;
        Report(cacheBefore >= 0 && after >= 0 ? "File cache: " + BoostRules.Size(cacheBefore) + " before, " + BoostRules.Size(after) + " now" : "The file cache was emptied.");
    }

    // ---- Boost: look for a second, take back, look again ----

    const int Looks = 5, Settling = 7; // steps of a quarter of a second
    Boost boost;
    readonly double[] before = new double[Looks], after = new double[Looks];
    int step;
    long nextBoost;
    long settingsChangedUntil;
    bool automatic;

    public void BoostNow() { Show(); BeginBoost(false); }

    public void CheckAutoBoost()
    {
        long now = Now;
        if (state.Working || now < settingsChangedUntil || now < nextBoost) return;
        if (owner.Auto.Due(owner.Metrics.Current.Readings[1], now)) BeginBoost(true);
    }

    void ConfigureAuto(bool enabled, int threshold)
    {
        owner.Auto.Configure(enabled, threshold);
        owner.Save();
        settingsChangedUntil = Now + 1500; // not while the user is still choosing
        Render();
    }

    void ConfigureTemp(int mb)
    {
        owner.Temp.Set(mb, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        owner.Save();
        Render();
    }

    void BeginBoost(bool auto)
    {
        if (state.Working) return;
        if (Now < nextBoost) { Report("Boost has just run. Try again in a few seconds."); return; }
        automatic = auto;
        state.Working = true;
        state.Note = "Looking for apps that rest\u2026";
        owner.Auto.Started(Now);
        if (Visible) Render();
        try
        {
            boost = new Boost();
            boost.Begin(Visible ? priorApp : Boost.ForegroundPid());
            step = 0;
            Native.SetTimer(Handle, (IntPtr)BoostTimer, 250, IntPtr.Zero);
        }
        catch (Exception e) { BoostFailed(e); }
    }

    void BoostFailed(Exception e)
    {
        Native.KillTimer(Handle, (IntPtr)BoostTimer);
        if (boost != null) boost.Dispose();
        boost = null;
        Log.Write(e);
        Report("Boost could not finish.");
    }

    void BoostStep()
    {
        if (boost == null) return;
        try
        {
            if (step < Looks) before[step] = Metrics.AvailableMiB();
            if (step == Looks - 1)
            {
                state.Note = "Measuring\u2026";
                boost.Apply();
                if (Visible) Render();
            }
            int late = step - Looks - Settling;
            if (late >= 0) after[late] = Metrics.AvailableMiB();
            if (++step < 2 * Looks + Settling) return;

            Native.KillTimer(Handle, (IntPtr)BoostTimer);
            double gain = BoostRules.Gain(before, after);
            string text = BoostRules.Say(gain, boost.Apps);
            boost.Dispose();
            boost = null;
            nextBoost = Now + Pause;
            owner.Auto.Finished(double.IsNaN(gain) ? 0 : gain, Now);
            owner.Refresh();
            owner.StartTimer();
            Report(automatic ? "At " + DateTime.Now.ToString("t") + ": " + text : text);
        }
        catch (Exception e) { BoostFailed(e); }
    }

    // ---- mouse and keys ----

    int Hit(IntPtr l)
    {
        var p = At(l);
        return look == null ? 0 : look.At(p.X / Paint.Scale / look.Larger, p.Y / Paint.Scale / look.Larger);
    }

    void Act(int what)
    {
        switch (what)
        {
            case PanelLook.Cpu: case PanelLook.Ram: case PanelLook.Gpu:
                OpenList(state.Open == what - PanelLook.Cpu ? -1 : what - PanelLook.Cpu);
                Render();
                break;
            case PanelLook.BoostNow: BeginBoost(false); break;
            case PanelLook.Auto: ConfigureAuto(!owner.Auto.Enabled, owner.Auto.Threshold); break;
            case PanelLook.Less: ConfigureAuto(true, owner.Auto.Threshold - 1); break;
            case PanelLook.More: ConfigureAuto(true, owner.Auto.Threshold + 1); break;
            case PanelLook.TempAuto: ConfigureTemp(owner.Temp.Limit > 0 ? 0 : owner.Temp.Chosen); break;
            case PanelLook.TempSmaller: ConfigureTemp(TempClean.Step(owner.Temp.Limit, -1)); break;
            case PanelLook.TempBigger: ConfigureTemp(TempClean.Step(owner.Temp.Limit, 1)); break;
            case PanelLook.Manager: Manager(); break;
            case PanelLook.Scan: CleanUp(); break;
            case PanelLook.Back: CleanBack(); break;
            case PanelLook.Go: CleanGo(); break;
            case PanelLook.Storage: StorageSettings(); break;
            default:
                if (what < PanelLook.Kind || what >= PanelLook.Kind + Cleanup.Kinds) break;
                state.Cleanup.Pick(what - PanelLook.Kind);
                Render();
                break;
        }
    }

    void Key(int key, bool again)
    {
        if (key == 27) { if (state.Cleans) CleanBack(); else Hide(); return; }
        if (key == 9)
        {
            int at = look.Order.IndexOf(state.Focus), count = look.Order.Count;
            state.Focus = look.Order[GetKeyState(16) < 0 ? (at <= 0 ? count - 1 : at - 1) : (at + 1) % count];
            Render();
        }
        else if (key == 37 || key == 39)
        {
            if (state.Focus >= PanelLook.Less && state.Focus <= PanelLook.Auto && owner.Auto.Enabled) Act(key == 37 ? PanelLook.Less : PanelLook.More);
            if (state.Focus >= PanelLook.TempSmaller && state.Focus <= PanelLook.TempAuto && owner.Temp.Limit > 0) Act(key == 37 ? PanelLook.TempSmaller : PanelLook.TempBigger);
        }
        else if ((key == 13 || key == 32) && !again) Act(state.Focus);
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result)
    {
        switch (m)
        {
            case 0x8001: Show(); return true; // the program was started a second time
            case 0x8002: owner.ReadAgain(); return true;
            case 0x113:
                switch ((int)w)
                {
                    case Measure: owner.Refresh(); break;
                    case CacheTimer: CheckCache(); break;
                    case BoostTimer: BoostStep(); break;
                    case OutsideTimer: CheckOutside(); break;
                    case CleanTimer: CleanStep(); break;
                    case FirstLook:
                        Native.KillTimer(Handle, (IntPtr)FirstLook);
                        starting = false;
                        Refreshed();
                        break;
                }
                return true;
            case 6: case 0x1c: // another window or program came to the front
                if ((w.ToInt64() & 65535) == 0 && !owner.MenuActive && Visible) Hide();
                return false;
            case 8:
                if (!owner.MenuActive && Visible && w != owner.Handle) Hide();
                return false;
            case 0x10: Hide(); return true;
            case 0x100: Key((int)w, (l.ToInt64() & (1 << 30)) != 0); return true;
            case 0x200:
                Pulse.Watch(Handle);
                int target = Hit(l);
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero, target > 0 ? 32649 : 32512));
                if (state.Hover != target) { state.Hover = target; Render(); }
                return true;
            case 0x2a3:
                if (state.Hover != 0) { state.Hover = 0; if (Visible) Render(); }
                return true;
            case 0x201: case 0x203: pressed = Hit(l); return true;
            case 0x202:
                int released = Hit(l);
                if (pressed == released) Act(pressed);
                pressed = 0;
                return true;
            case 0x205: owner.Menu(IntPtr.Zero); return true;
        }
        return false;
    }
}
