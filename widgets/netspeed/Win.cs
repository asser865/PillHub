// The Win32 side of NetSpeedPill: see-through windows drawn with GDI+, so the pill needs no UI framework.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;

static class Native
{
    public struct RECT { public int Left, Top, Right, Bottom; }
    public struct POINT { public int X, Y; }
    public struct SIZE { public int Width, Height; }
    public struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public POINT Point; }
    public struct BLEND { public byte Op, Flags, Alpha, Format; }
    public struct TRACK { public int Size; public uint Flags; public IntPtr Hwnd; public uint HoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX
    {
        public int Size;
        public uint Style;
        public WndProc Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string MenuName, ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CHOOSECOLOR
    {
        public int Size;
        public IntPtr Owner, Instance;
        public int Result;
        public IntPtr CustomColours;
        public int Flags;
        public IntPtr Data, Hook, Template;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] public static extern bool ChooseColor(ref CHOOSECOLOR c);

    public delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public delegate void EventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] public static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref POINT pos, ref SIZE size, IntPtr source, ref POINT from, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    // for a window inside another one: no position, that is set with SetWindowPos
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr pos, ref SIZE size, IntPtr source, ref POINT from, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] public static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACK t);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern bool PlaySound(string sound, IntPtr module, uint flags);
    [DllImport("winmm.dll")] public static extern bool PlaySound(IntPtr wave, IntPtr module, uint flags);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint which);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint change);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object found);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, EventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);

    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr dc, int what);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);

    [DllImport("iphlpapi.dll")] public static extern int GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")] public static extern int GetIfEntry2(IntPtr row);
    [DllImport("iphlpapi.dll")] public static extern void FreeMibTable(IntPtr table);

    public static string ClassOf(IntPtr h)
    {
        var s = new StringBuilder(200);
        GetClassName(h, s, s.Capacity);
        return s.ToString();
    }
}

// drawing helpers; sizes are given at 100% scaling and multiplied by Scale
static class Paint
{
    public static float Scale = ReadScale();
    public static readonly Color Surface = Color.FromArgb(0x1C, 0x1C, 0x1E);
    public static readonly Color Hover = Color.FromArgb(0x17, 255, 255, 255);
    public static readonly Color Rule = Color.FromArgb(0x24, 255, 255, 255);
    public static readonly Color Ink = Color.FromArgb(0xEF, 0xEF, 0xEF);
    public static readonly Color Muted = Color.FromArgb(0x9C, 0x9C, 0x9C);
    public static readonly Color On = Color.FromArgb(0x33, 0x8C, 0xED);
    public static readonly Color Off = Color.FromArgb(0x3A, 0x3A, 0x3F);

    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
    static readonly StringFormat format = MakeFormat();

    static float ReadScale()
    {
        IntPtr dc = Native.GetDC(IntPtr.Zero);
        int dpi = Native.GetDeviceCaps(dc, 88); // LOGPIXELSX
        Native.ReleaseDC(IntPtr.Zero, dc);
        return dpi / 96f;
    }

    static StringFormat MakeFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        return f;
    }

    public static int Px(float size) { return (int)Math.Round(size * Scale); }

    // the fonts are sized in pixels, so a new scale needs new ones
    public static void Rescale(float scale)
    {
        if (scale <= 0 || scale == Scale) return;
        Scale = scale;
        fonts.Clear();
    }

    public static Font Font(float size) { return Font("Segoe UI", size); }

    public static Font Font(string family, float size) { return Font(family, size, FontStyle.Regular); }

    public static Font Font(string family, float size, FontStyle style)
    {
        string key = family + size + style;
        Font font;
        if (!fonts.TryGetValue(key, out font)) fonts[key] = font = new Font(family, size * Scale, style, GraphicsUnit.Pixel);
        return font;
    }

    public static float Width(Graphics g, string text, Font font) { return g.MeasureString(text, font, int.MaxValue, format).Width; }

    public static float LineHeight(Graphics g, Font font) { return font.GetHeight(g); }

    // from the top of a line to the line the letters stand on, to line up two sizes of text
    public static float Ascent(Font font)
    {
        return font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);
    }

    public static void Text(Graphics g, string text, Font font, Color color, float x, float y)
    {
        using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, x, y, format);
    }

    static readonly Dictionary<string, Rectangle> inks = new Dictionary<string, Rectangle>();

    // The pixels a text really covers when drawn at 0, 0. A font leaves uneven room round its letters, so centring by
    // its own measures puts a short text visibly off the middle.
    public static Rectangle Seen(string text, Font font)
    {
        string key = text + "|" + font.Name + font.Size + font.Style;
        Rectangle ink;
        if (inks.TryGetValue(key, out ink)) return ink;
        using (var bitmap = new Bitmap((int)(font.Size * (text.Length + 1)) + 1, (int)(font.Size * 2) + 1, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(bitmap))
        {
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Text(g, text, font, Color.White, 0, 0);
            int left = bitmap.Width, top = bitmap.Height, right = 0, bottom = 0;
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                {
                    if (bitmap.GetPixel(x, y).A < 70) continue; // the faint edge does not count
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = Math.Max(bottom, y + 1);
                }
            ink = right > left ? Rectangle.FromLTRB(left, top, right, bottom) : Rectangle.Empty;
        }
        if (inks.Count >= 100) inks.Clear(); // the total takes on many values in a day
        return inks[key] = ink;
    }

    // A sign of the icon font with the middle of its shape exactly here. It is filled as a shape, not written as a letter: a
    // letter only comes to lie on whole pixels, so at most scalings it could not be in the middle.
    public static void Sign(Graphics g, string sign, float size, Color colour, float middleX, float middleY)
    {
        using (var family = new FontFamily("Segoe MDL2 Assets"))
        using (var path = new GraphicsPath())
        using (var brush = new SolidBrush(colour))
        {
            path.AddString(sign, family, 0, size * Scale, PointF.Empty, format);
            path.Flatten(null, 0.05f); // else the bounds are those of the points that steer its curves
            var seen = path.GetBounds();
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(middleX - seen.Left - seen.Width / 2, middleY - seen.Top - seen.Height / 2);
            g.FillPath(brush, path);
            g.Restore(state);
        }
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        using (var path = Round(r, radius))
        using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
    }

    // a one pixel outline just inside the shape
    public static void Outline(Graphics g, RectangleF r, float radius, Color color)
    {
        r.Inflate(-0.5f, -0.5f);
        using (var path = Round(r, radius - 0.5f))
        using (var pen = new Pen(color)) g.DrawPath(pen, path);
    }
}

// a borderless top-most window whose every pixel carries its own transparency
class Layer
{
    public const string ClassName = "NetSpeedPill.Layer";
    static readonly Dictionary<IntPtr, Layer> all = new Dictionary<IntPtr, Layer>();
    static readonly Native.WndProc proc = Dispatch; // held so it is not collected while Windows calls it
    static bool registered;

    public IntPtr Handle;
    public int Width, Height;
    public int X, Y;
    protected Graphics G;
    IntPtr dc, dib, old, parent;
    Bitmap bitmap;

    public bool Child { get { return parent != IntPtr.Zero; } }

    // moves the window inside another one (the taskbar), or with zero back out on its own
    public void Attach(IntPtr to)
    {
        if (to == parent || Handle == IntPtr.Zero) return;
        int visible = Native.GetWindowLong(Handle, -16) & 0x10000000;
        int alone = unchecked((int)0x80000000) | visible; // WS_POPUP
        if (to != IntPtr.Zero)
        {
            Native.SetWindowLong(Handle, -16, 0x44000000 | visible); // WS_CHILD | WS_CLIPSIBLINGS
            if (Native.SetParent(Handle, to) == IntPtr.Zero)
            {
                Native.SetWindowLong(Handle, -16, alone);
                return;
            }
        }
        else
        {
            Native.SetParent(Handle, IntPtr.Zero);
            Native.SetWindowLong(Handle, -16, alone);
        }
        parent = to;
        // on top of its neighbours, or of everything
        Native.SetWindowPos(Handle, new IntPtr(to != IntPtr.Zero ? 0 : -1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    // the window is gone without being asked: the taskbar it was in has closed
    protected void Forget()
    {
        if (Handle == IntPtr.Zero) return;
        all.Remove(Handle);
        Handle = parent = IntPtr.Zero;
        Free();
        Width = Height = 0;
    }

    protected void Create(string title, int exStyle)
    {
        if (!registered)
        {
            var c = new Native.WNDCLASSEX
            {
                Size = Marshal.SizeOf(typeof(Native.WNDCLASSEX)),
                Style = 0x0008, // double clicks
                Proc = proc,
                Instance = Native.GetModuleHandle(null),
                Cursor = Native.LoadCursor(IntPtr.Zero, 32512),
                ClassName = ClassName
            };
            Native.RegisterClassEx(ref c);
            registered = true;
        }
        // layered, tool window (not in Alt+Tab or the dock), top-most
        Handle = Native.CreateWindowEx(exStyle | 0x00080000 | 0x80 | 0x8, ClassName, title, 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
        all[Handle] = this;
    }

    static IntPtr Dispatch(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        Layer layer;
        if (all.TryGetValue(h, out layer))
        {
            try
            {
                IntPtr result = IntPtr.Zero;
                if (layer.Message(m, w, l, ref result)) return result;
            }
            catch (Exception e) { Store.Log(e); }
        }
        return Native.DefWindowProc(h, m, w, l);
    }

    protected virtual bool Message(uint m, IntPtr w, IntPtr l, ref IntPtr result) { return false; }

    protected static Point At(IntPtr l)
    {
        long v = l.ToInt64();
        return new Point(unchecked((short)(v & 0xFFFF)), unchecked((short)((v >> 16) & 0xFFFF)));
    }

    // makes the drawing surface this size and wipes it
    protected Graphics Surface(int width, int height)
    {
        if (G == null || width != Width || height != Height)
        {
            Free();
            Width = width;
            Height = height;
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            dc = Native.CreateCompatibleDC(screen);
            var info = new Native.BITMAPINFOHEADER { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            IntPtr bits;
            dib = Native.CreateDIBSection(screen, ref info, 0, out bits, IntPtr.Zero, 0);
            Native.ReleaseDC(IntPtr.Zero, screen);
            old = Native.SelectObject(dc, dib);
            bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            G = Graphics.FromImage(bitmap);
            G.SmoothingMode = SmoothingMode.AntiAlias;
            G.PixelOffsetMode = PixelOffsetMode.HighQuality;
            G.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }
        G.Clear(Color.Transparent);
        return G;
    }

    // moves the window to X, Y without drawing anything
    protected void Slide()
    {
        var at = new Native.POINT { X = X, Y = Y };
        if (Child) Native.ScreenToClient(parent, ref at);
        Native.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, 0, 0, 0x0001 | 0x0004 | 0x0010); // no size, no order, not activated
    }

    // puts what was drawn on screen at X, Y
    public void Present()
    {
        if (G == null) return;
        G.Flush(FlushIntention.Sync);
        var at = new Native.POINT { X = X, Y = Y };
        var size = new Native.SIZE { Width = Width, Height = Height };
        var from = new Native.POINT();
        var blend = new Native.BLEND { Alpha = 255, Format = 1 };
        if (!Child) Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, dc, ref from, 0, ref blend, 2);
        else
        {
            if (!BarApi.At(Handle, X, Y, Width, Height))
            {
                Native.ScreenToClient(parent, ref at);
                Native.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, Width, Height, 0x0004 | 0x0010);
            }
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref from, 0, ref blend, 2);
        }
    }

    void Free()
    {
        if (G == null) return;
        G.Dispose();
        bitmap.Dispose();
        Native.SelectObject(dc, old);
        Native.DeleteObject(dib);
        Native.DeleteDC(dc);
        G = null;
    }

    public virtual void Destroy()
    {
        if (Handle == IntPtr.Zero) return;
        IntPtr h = Handle;
        Handle = IntPtr.Zero;
        all.Remove(h);
        Native.DestroyWindow(h);
        Free();
    }
}
