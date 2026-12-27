// What the pills need to know about the ordinary Windows taskbar, and about the free part of the screen.
using System;

static class Taskbar
{
    public static bool Windows11 { get { return BarMap.Windows11; } }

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
