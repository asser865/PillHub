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

    public const int Edge = 8; // free at each side

    // just above the pill, or below it when the taskbar is at the top, and always wholly on screen
    public static Native.POINT Beside(Native.RECT pill, int x, int width, int height, int gap)
    {
        var a = Area();
        x = Math.Max(a.Left + Edge, Math.Min(x, a.Right - width - Edge));
        int y = pill.Top - height - gap;
        if (y < a.Top + Edge) y = pill.Bottom + gap;
        y = Math.Max(a.Top + Edge, Math.Min(y, a.Bottom - height - Edge));
        return new Native.POINT { X = x, Y = y };
    }
}
