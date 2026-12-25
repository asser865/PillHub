using System;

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
