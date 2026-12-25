// What the pills need to know about the ordinary Windows taskbar, and about the free part of the screen.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Accessibility;
using Microsoft.Win32;

// a stretch along the taskbar that something already uses
struct Span
{
    public int From, To;
    public bool Apps; // the running and pinned apps, which grow and shrink
    public Span(int from, int to, bool apps) { From = from; To = to; Apps = apps; }
}

static class Taskbar
{
    static readonly bool windows11 = ReadBuild() >= 22000;
    static int checkedAt;
    static bool centred, widgets;

    public static bool Windows11 { get { return windows11; } }

    // the main screen's taskbar, or zero while there is none on screen (another dock may have hidden it)
    public static IntPtr Find()
    {
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        return tray != IntPtr.Zero && Native.IsWindowVisible(tray) ? tray : IntPtr.Zero;
    }

    // the bar itself and the part at its end that holds the tray icons and clock
    public static bool Read(IntPtr tray, out Native.RECT bar, out Native.RECT notify)
    {
        notify = new Native.RECT();
        if (!Native.GetWindowRect(tray, out bar)) return false;
        IntPtr child = Native.FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        bool upright = bar.Bottom - bar.Top > bar.Right - bar.Left;
        if (child != IntPtr.Zero && Native.GetWindowRect(child, out notify) && notify.Right > notify.Left && notify.Bottom > notify.Top
            && (upright ? notify.Top > bar.Top : notify.Left > bar.Left)) return true;
        // no tray window to go by: leave about its usual room
        notify = bar;
        notify.Left = bar.Right - Paint.Px(220);
        notify.Top = bar.Bottom - Paint.Px(180);
        return true;
    }

    // ---- what is taken (Windows 10: Windows 11 draws its icons where they cannot be asked for) ----

    static List<Span> taken;
    static IntPtr takenOn;
    static int takenAt, appsEnd;

    // every stretch of a lying bar that is in use, or null when that cannot be told
    public static List<Span> Taken(IntPtr tray)
    {
        if (windows11) return null;
        int now = Environment.TickCount;
        if (taken != null && tray == takenOn && unchecked(now - takenAt) < 900) return taken;
        takenAt = now;
        takenOn = tray;
        var spans = new List<Span>();
        appsEnd = 0;
        foreach (var child in Children(tray))
        {
            string kind = Native.ClassOf(child);
            if (kind == Layer.ClassName) continue; // the pills themselves
            if (kind != "ReBarWindow32") { Add(spans, child); continue; }
            foreach (var band in Children(child))
            {
                string c = Native.ClassOf(band);
                if (c == "MSTaskSwWClass") AddApps(spans, band);
                // an empty toolbar, often added just to push the icons to the middle, is free room
                else if (c != "ToolbarWindow32" || Ask(band, 0x418) > 0) Add(spans, band); // TB_BUTTONCOUNT
            }
        }
        return taken = spans;
    }

    static IEnumerable<IntPtr> Children(IntPtr parent)
    {
        for (IntPtr h = Native.FindWindowEx(parent, IntPtr.Zero, null, null); h != IntPtr.Zero; h = Native.FindWindowEx(parent, h, null, null))
            if (Native.IsWindowVisible(h)) yield return h;
    }

    static void Add(List<Span> spans, IntPtr window)
    {
        Native.RECT r;
        if (Native.GetWindowRect(window, out r) && r.Right > r.Left && r.Bottom > r.Top) spans.Add(new Span(r.Left, r.Right, false));
    }

    static int Ask(IntPtr window, uint message)
    {
        IntPtr answer;
        return Native.SendMessageTimeout(window, message, IntPtr.Zero, IntPtr.Zero, 2, 100, out answer) == IntPtr.Zero ? 0 : (int)answer.ToInt64();
    }

    // the app buttons themselves; the window that holds them is usually much wider than they are
    static void AddApps(List<Span> spans, IntPtr band)
    {
        IntPtr list = Native.FindWindowEx(band, IntPtr.Zero, "MSTaskListWClass", null);
        int from = int.MaxValue, to = int.MinValue;
        try
        {
            var iid = typeof(IAccessible).GUID;
            object found;
            if (list != IntPtr.Zero && Native.AccessibleObjectFromWindow(list, 0xFFFFFFFC, ref iid, out found) == 0 && found != null)
            {
                var buttons = (IAccessible)found;
                int count = buttons.accChildCount;
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        int x, y, w, h;
                        buttons.accLocation(out x, out y, out w, out h, i);
                        object role = buttons.get_accRole(i);
                        if (w <= 0 || h <= 0 || !(role is int) || ((int)role != 43 && (int)role != 57)) continue; // buttons, also ones with a menu
                        from = Math.Min(from, x);
                        to = Math.Max(to, x + w);
                    }
                    catch (ArgumentException) { } // a child that is an object of its own, not a button
                    catch (COMException) { }
                }
                Marshal.ReleaseComObject(found);
            }
        }
        catch (Exception e) { Store.Log(e); }
        if (to > from) { spans.Add(new Span(from, to, true)); appsEnd = to; }
        else Add(spans, band); // cannot tell: treat the whole list as taken
    }

    // A free stretch of at least this width: the one holding `near` if there is one, else the last or the first.
    // afterApps tells that it begins where the app buttons end.
    public static bool FreeStretch(List<Span> spans, int left, int right, int width, int? near, bool last, out int from, out int to, out bool afterApps)
    {
        var sorted = new List<Span>(spans);
        sorted.Sort(delegate(Span a, Span b) { return a.From.CompareTo(b.From); });
        sorted.Add(new Span(right, right, false));
        from = to = 0;
        afterApps = false;
        bool found = false, apps = false;
        int start = left;
        foreach (var span in sorted)
        {
            int end = Math.Min(span.From, right);
            if (end - start >= width)
            {
                bool holds = near.HasValue && near.Value >= start && near.Value < end;
                if (!found || last || holds) { from = start; to = end; afterApps = apps; found = true; }
                if (holds || (found && !last && !near.HasValue)) break;
            }
            if (span.To > start) { start = span.To; apps = span.Apps; }
        }
        return found;
    }

    // ---- room taken from the app buttons ----

    static readonly Dictionary<object, int> wanted = new Dictionary<object, int>(), onBar = new Dictionary<object, int>();
    static int reserved;   // the speed widget's own slot
    static bool held;      // the app list is narrower than Explorer made it
    static IntPtr list;    // the list, where Explorer last put its right end, and where it was last asked to end
    static int own, asked, askedBefore;

    // where the app list would end if it were left alone, which is where the slot ends
    public static int SlotRight;

    // Keeps a slot of this width right after the app buttons, where no number of open apps can reach. Nought
    // gives it back. False when this taskbar has no room to give.
    public static bool Reserve(int width)
    {
        if (windows11) return false;
        reserved = width;
        if (Apply()) return true;
        reserved = 0;
        return false;
    }

    // When the app buttons reach the tray there is nowhere to go, so their list is made narrower, the way
    // taskbar meters have always done it. Explorer then lays the buttons out in what is left.
    public static void MakeRoom(object pill, int width)
    {
        int had;
        if (windows11 || (wanted.TryGetValue(pill, out had) && had >= width)) return;
        wanted[pill] = width;
        Apply();
    }

    // every pill on the bar says how wide it is, so room is only given back when all of them fit without it
    public static void Uses(object pill, int width) { onBar[pill] = width; }

    public static void Release(object pill)
    {
        onBar.Remove(pill);
        if (wanted.Remove(pill)) Apply();
    }

    // keeps the list at the narrowed width, and gives back what is no longer needed
    public static bool Apply()
    {
        if (windows11) return false;
        // found also while another dock hides the taskbar, so the room can still be given back
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        IntPtr rebar = tray == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
        IntPtr band = rebar == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(rebar, IntPtr.Zero, "MSTaskSwWClass", null);
        Native.RECT r, bed;
        if (band == IntPtr.Zero || !Native.GetWindowRect(band, out r) || !Native.GetWindowRect(rebar, out bed)) return false;
        if (bed.Bottom - bed.Top > bed.Right - bed.Left) return false; // a bar at the side of the screen

        // an end that was not asked for is where Explorer itself put it
        if (band != list) { list = band; own = asked = askedBefore = r.Right; }
        else if (r.Right != asked && r.Right != askedBefore) own = r.Right;

        int limit = bed.Right;
        for (IntPtr h = Native.FindWindowEx(rebar, IntPtr.Zero, null, null); h != IntPtr.Zero; h = Native.FindWindowEx(rebar, h, null, null))
        {
            Native.RECT o;
            if (h != band && (Native.GetWindowLong(h, -16) & 0x10000000) != 0 && Native.GetWindowRect(h, out o)
                && o.Left > r.Left && o.Top < r.Bottom && o.Bottom > r.Top) limit = Math.Min(limit, o.Left);
        }
        // A toolbar's title is drawn just before it, so Explorer's own end is the better one while it is close. A list
        // left narrow by a copy that was killed ends far short of it, and is not narrowed twice.
        if (own <= limit && limit - own < Paint.Px(80)) limit = own;
        SlotRight = limit;

        int extra = 0, all = 0;
        foreach (var width in wanted.Values) extra += width;
        foreach (var width in onBar.Values) all += width;
        if (extra > 0 && appsEnd > 0 && appsEnd <= limit - reserved - Math.Max(extra, all) - Paint.Px(64)) // more than a button to spare
        {
            wanted.Clear();
            extra = 0;
        }
        if (reserved + extra == 0 && !held) return true;
        int target = limit - reserved - extra;
        if (target - r.Left < Paint.Px(100)) return false;
        held = reserved + extra > 0;
        if (r.Right == target) return true;
        askedBefore = asked;
        asked = target;
        // no move, no reorder, no activate, and without waiting for Explorer
        Native.SetWindowPos(band, IntPtr.Zero, 0, 0, target - r.Left, r.Bottom - r.Top, 0x0002 | 0x0004 | 0x0010 | 0x4000);
        taken = null;
        return true;
    }

    // Windows 11 with centred icons is the one layout that leaves the left end of the bar empty
    public static bool FreeOnTheLeft { get { Look(); return windows11 && centred; } }

    // the weather button that Windows 11 puts in that left end
    public static bool Widgets { get { Look(); return windows11 && widgets; } }

    static void Look()
    {
        int now = Environment.TickCount;
        if (checkedAt != 0 && unchecked(now - checkedAt) < 5000) return;
        checkedAt = now;
        centred = Setting("TaskbarAl") != 0;
        widgets = Setting("TaskbarDa") != 0;
    }

    static int Setting(string name)
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
            {
                object value = key == null ? null : key.GetValue(name);
                return value is int ? (int)value : 1; // Windows 11 centres and shows widgets unless told otherwise
            }
        }
        catch (Exception) { return 1; }
    }

    // asked of the registry, because Windows gives an old version number to programs that do not declare the new one
    static int ReadBuild()
    {
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build;
                return key != null && int.TryParse(key.GetValue("CurrentBuildNumber") as string, out build) ? build : 0;
            }
        }
        catch (Exception) { return 0; }
    }
}

// the part of the main screen that the taskbar leaves free, where menus and panels open
static class Desk
{
    public static Native.RECT Area()
    {
        var r = new Native.RECT();
        if (!Native.SystemParametersInfo(0x30, 0, ref r, 0) || r.Right <= r.Left) // SPI_GETWORKAREA
            r = new Native.RECT { Right = Native.GetSystemMetrics(0), Bottom = Native.GetSystemMetrics(1) };
        return r;
    }

    // just above the pill, or below it when the taskbar is at the top, and always wholly on screen
    public static Native.POINT Beside(Native.RECT pill, int x, int width, int height, int gap)
    {
        const int edge = 8;
        var a = Area();
        x = Math.Max(a.Left + edge, Math.Min(x, a.Right - width - edge));
        int y = pill.Top - height - gap;
        if (y < a.Top + edge) y = pill.Bottom + gap;
        y = Math.Max(a.Top + edge, Math.Min(y, a.Bottom - height - edge));
        return new Native.POINT { X = x, Y = y };
    }
}
