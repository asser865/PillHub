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
    static int takenAt;

    // every stretch of a lying bar that is in use, or null when that cannot be told
    public static List<Span> Taken(IntPtr tray)
    {

        int now = Environment.TickCount;
        if (taken != null && tray == takenOn && unchecked(now - takenAt) < 900) return taken;
        takenAt = now;
        takenOn = tray;
        var spans = new List<Span>();
        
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
        catch (Exception e) { Log.Write(e); }
        if (to > from) { spans.Add(new Span(from, to, true));  }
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

