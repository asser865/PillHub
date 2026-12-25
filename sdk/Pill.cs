// Pill Hub's kit for new pills. A pill is a class that says what to draw; this file does the rest: a see-through window
// on the taskbar (Windows' own or the Rusty Files dock), a place beside the other pills, dragging, a menu, a panel,
// settings, and closing when Pill Hub asks for it. It is compiled into each pill, so a pill is one small program.
// The compiler that ships with Windows knows C# 5: no $"", no ?. and no nameof.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Accessibility;
using Microsoft.Win32;

// ---------------------------------------------------------------- what a pill overrides

abstract class Pill
{
    public abstract string Name { get; }
    public virtual float Width { get { return 120; } }          // sizes are at 100% scaling; the kit enlarges them
    public virtual int Every { get { return 1000; } }           // milliseconds between two calls of Tick
    public virtual void Tick() { }                              // read the time, a sensor, a file...
    public abstract void Draw(Canvas c);                        // the pill itself; c.Height can be 28 to 44
    public virtual SizeF PanelSize { get { return SizeF.Empty; } } // give a size, and a click opens a panel
    public virtual void DrawPanel(Canvas c) { }
    public virtual void PanelClick(float x, float y) { }
    public virtual void Click() { if (!PanelSize.IsEmpty) TogglePanel(); }
    public virtual void Menu(PillMenu m) { }                    // extra lines for the right-click menu

    // ---- what a pill can use ----

    public readonly PillSettings Settings = new PillSettings(Path.Combine(Folder, "settings.ini"));
    public static string Folder { get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } }
    public void Redraw() { if (window != null) window.Redraw(); }
    public void TogglePanel() { if (window != null) window.TogglePanel(); }
    public void Quit() { Application.ExitThread(); }

    PillWindow window;

    // call this from Main
    public static int Run(Pill pill, string[] args)
    {
        PillNative.SetProcessDPIAware();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Problem(e.Exception); };
        if (args.Length == 2 && args[0] == "--preview") // for the picture in Pill Hub's window
        {
            pill.Tick();
            Preview(pill, args[1]);
            return 0;
        }
        bool first;
        using (new Mutex(true, @"Local\PillHub.Pill." + Assembly.GetExecutingAssembly().GetName().Name, out first))
        {
            if (!first) return 0;
            using (var post = new Control())
            {
                IntPtr made = post.Handle;
                string signal = Environment.GetEnvironmentVariable("PILLHUB_QUIT");
                EventWaitHandle quit = signal == null ? null : new EventWaitHandle(false, EventResetMode.ManualReset, signal);
                if (quit != null) ThreadPool.RegisterWaitForSingleObject(quit, delegate { post.BeginInvoke(new Action(Application.ExitThread)); }, null, -1, true);
                pill.window = new PillWindow(pill);
                pill.window.Start();
                Application.Run();
                pill.window.Stop();
                GC.KeepAlive(quit);
            }
        }
        return 0;
    }

    static void Preview(Pill pill, string file)
    {
        const int twice = 2;
        int w = (int)Math.Ceiling(pill.Width * twice), h = 43 * twice;
        using (var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(b))
        {
            Canvas.Prepare(g);
            pill.Draw(new Canvas(g, w, h, twice, false));
            b.Save(file, ImageFormat.Png);
        }
    }

    static string lastProblem;
    public static void Problem(Exception e) // one bad moment does not end the pill; it is in error.txt
    {
        if (e.Message == lastProblem) return;
        lastProblem = e.Message;
        try { File.WriteAllText(Path.Combine(Folder, "error.txt"), DateTime.Now.ToString("s") + "\r\n" + e); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

// The settings that widget.json lists and Pill Hub shows. When one is changed there, the pill is started again,
// so reading them once is enough.
class PillSettings
{
    readonly string file;
    readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public PillSettings(string file)
    {
        this.file = file;
        try
        {
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public string Text(string key, string otherwise)
    {
        string v;
        return values.TryGetValue(key, out v) ? v : otherwise;
    }

    public int Number(string key, int otherwise)
    {
        int n;
        return int.TryParse(Text(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : otherwise;
    }

    public bool On(string key, bool otherwise) { return Text(key, otherwise ? "1" : "0") == "1"; }

    public Color Color(string key, Color otherwise) // "#RRGGBB", or empty for the pill's own colour
    {
        string v = Text(key, "");
        int n;
        return v.Length == 7 && v[0] == '#' && int.TryParse(v.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)
            ? System.Drawing.Color.FromArgb(unchecked((int)0xFF000000) | n) : otherwise;
    }

    public void Set(string key, string value)
    {
        values[key] = value;
        try
        {
            var lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file, Encoding.UTF8)) : new List<string>();
            int at = lines.FindIndex(delegate(string l) { return l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase); });
            if (at < 0) lines.Add(key + "=" + value); else lines[at] = key + "=" + value;
            File.WriteAllLines(file, lines.ToArray());
        }
        catch (IOException e) { Pill.Problem(e); }
        catch (UnauthorizedAccessException e) { Pill.Problem(e); }
    }
}

class PillMenu
{
    internal readonly List<KeyValuePair<string, Action>> Items = new List<KeyValuePair<string, Action>>();
    internal readonly List<bool> Ticks = new List<bool>();
    public void Item(string text, Action action) { Item(text, false, action); }
    public void Item(string text, bool ticked, Action action) { Items.Add(new KeyValuePair<string, Action>(text, action)); Ticks.Add(ticked); }
    public void Line() { Item(null, null); }
}

// Drawing. Positions and sizes are at 100% scaling. Ink and Soft fit the taskbar's colour, dark or light.
class Canvas
{
    public readonly Graphics G;
    public readonly float Width, Height;
    public readonly bool Light;
    public Color Ink { get { return Light ? Color.FromArgb(21, 21, 26) : Color.FromArgb(245, 246, 250); } }
    public Color Soft { get { return Light ? Color.FromArgb(90, 90, 98) : Color.FromArgb(160, 162, 172); } }

    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    public Canvas(Graphics g, int width, int height, float scale, bool light)
    {
        G = g;
        Width = width / scale;
        Height = height / scale;
        Light = light;
        g.ResetTransform();
        g.ScaleTransform(scale, scale);
    }

    public static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    static Font Face(float size, bool bold)
    {
        Font f;
        string key = size + (bold ? "b" : "");
        if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size, GraphicsUnit.Pixel);
        return f;
    }

    static StringFormat Format(StringAlignment align)
    {
        var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center };
        f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
        return f;
    }

    // y is the middle of the line; x is its left end, its middle or its right end
    public void Text(string text, float x, float y, float size, Color color, bool bold = false, StringAlignment align = StringAlignment.Near)
    {
        using (var f = Format(align))
        using (var b = new SolidBrush(color)) G.DrawString(text, Face(size, bold), b, new PointF(x, y), f);
    }

    public static float Measure(string text, float size, bool bold = false)
    {
        using (var b = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(b))
        using (var f = Format(StringAlignment.Near))
        {
            Prepare(g);
            return g.MeasureString(text, Face(size, bold), PointF.Empty, f).Width;
        }
    }

    public void Box(float x, float y, float w, float h, float radius, Color color)
    {
        using (var path = Rounded(x, y, w, h, radius))
        using (var b = new SolidBrush(color)) G.FillPath(b, path);
    }

    public void Outline(float x, float y, float w, float h, float radius, Color color)
    {
        using (var path = Rounded(x, y, w, h, radius))
        using (var p = new Pen(color)) G.DrawPath(p, path);
    }

    // part of a ring, from the top and clockwise; share is 0 to 1
    public void Ring(float middleX, float middleY, float radius, float thick, float share, Color color)
    {
        share = Math.Max(0, Math.Min(1, share));
        if (share == 0) return;
        using (var p = new Pen(color, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            G.DrawArc(p, middleX - radius, middleY - radius, radius * 2, radius * 2, -90, share * 360);
    }

    static GraphicsPath Rounded(float x, float y, float w, float h, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(w, h));
        if (d <= 0) { path.AddRectangle(new RectangleF(x, y, w, h)); return path; }
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

// ---------------------------------------------------------------- the pill's windows

static class PillNative
{
    public struct RECT { public int Left, Top, Right, Bottom; }
    public struct POINT { public int X, Y; }
    public struct SIZE { public int Width, Height; }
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

    public delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref POINT pos, ref SIZE size, IntPtr source, ref POINT from, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr pos, ref SIZE size, IntPtr source, ref POINT from, int key, ref BLEND blend, int flags);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACK t);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint change);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object found);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool AppendMenu(IntPtr h, uint type, UIntPtr id, string text);
    [DllImport("user32.dll")] public static extern int TrackPopupMenu(IntPtr h, uint flags, int x, int y, int reserved, IntPtr window, IntPtr rect);
    [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr dc, int what);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);

    public static string ClassOf(IntPtr h)
    {
        var s = new StringBuilder(200);
        GetClassName(h, s, s.Capacity);
        return s.ToString();
    }

    public static readonly float Scale = ReadScale();
    static float ReadScale()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        int dpi = GetDeviceCaps(dc, 88);
        ReleaseDC(IntPtr.Zero, dc);
        return dpi / 96f;
    }
    public static int Px(float size) { return (int)Math.Round(size * Scale); }
}

// a borderless window on top of the others whose every pixel carries its own transparency
class PillLayer
{
    public const string ClassName = "PillHub.Pill";
    static readonly Dictionary<IntPtr, PillLayer> all = new Dictionary<IntPtr, PillLayer>();
    static readonly PillNative.WndProc proc = Dispatch; // held so it is not collected while Windows calls it
    static readonly HashSet<string> registered = new HashSet<string>();

    public IntPtr Handle;
    public int X, Y, W, H;
    Graphics g;
    Bitmap bitmap;
    IntPtr dc, dib, old, parent;

    protected bool Visible { get { return Handle != IntPtr.Zero && PillNative.IsWindowVisible(Handle); } }

    protected void Create(string kind, string title, int exStyle)
    {
        if (registered.Add(kind))
        {
            var c = new PillNative.WNDCLASSEX
            {
                Size = Marshal.SizeOf(typeof(PillNative.WNDCLASSEX)),
                Proc = proc,
                Instance = PillNative.GetModuleHandle(null),
                Cursor = PillNative.LoadCursor(IntPtr.Zero, 32512),
                ClassName = kind
            };
            PillNative.RegisterClassEx(ref c);
        }
        // layered, tool window (not in Alt+Tab), top-most
        Handle = PillNative.CreateWindowEx(exStyle | 0x00080000 | 0x80 | 0x8, kind, title, 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, PillNative.GetModuleHandle(null), IntPtr.Zero);
        all[Handle] = this;
    }

    // moves the window into another one (the taskbar), or with zero back out on its own
    protected void Attach(IntPtr to)
    {
        if (to == parent || Handle == IntPtr.Zero) return;
        int visible = PillNative.GetWindowLong(Handle, -16) & 0x10000000;
        int alone = unchecked((int)0x80000000) | visible; // WS_POPUP
        if (to != IntPtr.Zero)
        {
            PillNative.SetWindowLong(Handle, -16, 0x44000000 | visible); // WS_CHILD | WS_CLIPSIBLINGS
            if (PillNative.SetParent(Handle, to) == IntPtr.Zero)
            {
                PillNative.SetWindowLong(Handle, -16, alone);
                return;
            }
        }
        else
        {
            PillNative.SetParent(Handle, IntPtr.Zero);
            PillNative.SetWindowLong(Handle, -16, alone);
        }
        parent = to;
        PillNative.SetWindowPos(Handle, new IntPtr(to != IntPtr.Zero ? 0 : -1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    static IntPtr Dispatch(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        PillLayer layer;
        if (all.TryGetValue(h, out layer))
        {
            try
            {
                if (m == 0x82) layer.Forget(); // the taskbar it was in has closed
                else if (layer.Message(m, w, l)) return IntPtr.Zero;
            }
            catch (Exception e) { Pill.Problem(e); }
        }
        return PillNative.DefWindowProc(h, m, w, l);
    }

    protected virtual bool Message(uint m, IntPtr w, IntPtr l) { return false; }

    protected Canvas Surface(bool light)
    {
        if (g == null || bitmap.Width != W || bitmap.Height != H)
        {
            Free();
            IntPtr screen = PillNative.GetDC(IntPtr.Zero);
            dc = PillNative.CreateCompatibleDC(screen);
            var info = new PillNative.BITMAPINFOHEADER { Size = 40, Width = W, Height = -H, Planes = 1, BitCount = 32 };
            IntPtr bits;
            dib = PillNative.CreateDIBSection(screen, ref info, 0, out bits, IntPtr.Zero, 0);
            PillNative.ReleaseDC(IntPtr.Zero, screen);
            old = PillNative.SelectObject(dc, dib);
            bitmap = new Bitmap(W, H, W * 4, PixelFormat.Format32bppPArgb, bits);
            g = Graphics.FromImage(bitmap);
            Canvas.Prepare(g);
        }
        g.Clear(Color.Transparent);
        return new Canvas(g, W, H, PillNative.Scale, light);
    }

    protected void Present()
    {
        if (g == null || Handle == IntPtr.Zero) return;
        g.Flush(FlushIntention.Sync);
        var at = new PillNative.POINT { X = X, Y = Y };
        var size = new PillNative.SIZE { Width = W, Height = H };
        var from = new PillNative.POINT();
        var blend = new PillNative.BLEND { Alpha = 255, Format = 1 };
        if (parent == IntPtr.Zero) PillNative.UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, dc, ref from, 0, ref blend, 2);
        else
        {
            PillNative.ScreenToClient(parent, ref at);
            PillNative.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, W, H, 0x0004 | 0x0010);
            PillNative.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref from, 0, ref blend, 2);
        }
    }

    void Free()
    {
        if (g == null) return;
        g.Dispose();
        bitmap.Dispose();
        PillNative.SelectObject(dc, old);
        PillNative.DeleteObject(dib);
        PillNative.DeleteDC(dc);
        g = null;
    }

    void Forget()
    {
        all.Remove(Handle);
        Handle = parent = IntPtr.Zero;
        Free();
    }

    public void Destroy()
    {
        if (Handle != IntPtr.Zero) PillNative.DestroyWindow(Handle); // which leads to Forget
    }
}

sealed class PillWindow : PillLayer
{
    readonly Pill pill;
    readonly PillPanel panel;
    readonly System.Windows.Forms.Timer place = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    PillSpot spot;
    int wish; // where it was dragged to, in 1/10000 of the screen's width; -1 is "beside the others"
    bool over, down, dragged;
    int grab, oldX;

    public PillWindow(Pill pill)
    {
        this.pill = pill;
        wish = pill.Settings.Number("position", -1);
        panel = new PillPanel(pill, this);
        place.Tick += delegate { if (!down) Locate(false); };
        tick.Tick += delegate { Beat(); };
    }

    public void Start()
    {
        Beat();
        tick.Interval = Math.Max(15, pill.Every);
        tick.Start();
        place.Start();
    }

    public void Stop()
    {
        tick.Stop();
        place.Stop();
        panel.Destroy();
        Destroy();
    }

    void Beat()
    {
        try { pill.Tick(); }
        catch (Exception e) { Pill.Problem(e); }
        Redraw();
    }

    // finding a place costs far more than drawing, so that has its own, slower timer
    public void Redraw()
    {
        if (Visible && PillNative.Px(pill.Width) == W) Draw(); else if (!down) Locate(true);
        panel.Refresh();
    }
    public void TogglePanel() { panel.Toggle(); }

    void Locate(bool draw)
    {
        if (Handle == IntPtr.Zero || !PillNative.IsWindow(Handle)) { Create(ClassName, pill.Name, 0x08000000); draw = true; }
        var s = PillPlace.Find(Handle, PillNative.Px(pill.Width), wish);
        draw |= s.X != X || s.Y != Y || s.W != W || s.H != H || s.Light != spot.Light || s.Bar != spot.Bar;
        spot = s;
        Attach(s.Bar);
        if (s.W == 0)
        {
            panel.Hide();
            if (Visible) PillNative.ShowWindow(Handle, 0);
            return;
        }
        X = s.X; Y = s.Y; W = s.W; H = s.H;
        if (draw || !Visible) Draw();
        if (!Visible) PillNative.ShowWindow(Handle, 8);
    }

    void Draw()
    {
        if (W == 0 || spot.W == 0 || Handle == IntPtr.Zero) return;
        var c = Surface(spot.Light);
        if (spot.Bar != IntPtr.Zero) c.Box(0, 0, c.Width, c.Height, 4, over ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(1, 1, 1, 1)); // 1: so that clicks land on it
        else
        {
            c.Box(.5f, .5f, c.Width - 1, c.Height - 1, c.Height, over ? Color.FromArgb(48, 49, 54) : Color.FromArgb(29, 29, 31));
            c.Outline(.5f, .5f, c.Width - 1, c.Height - 1, c.Height, Color.FromArgb(37, 255, 255, 255));
        }
        try { pill.Draw(c); }
        catch (Exception e) { Pill.Problem(e); }
        Present();
    }

    void OpenMenu()
    {
        var m = new PillMenu();
        pill.Menu(m);
        if (m.Items.Count > 0) m.Line();
        if (wish >= 0) m.Item("Back beside the other pills", delegate { wish = -1; pill.Settings.Set("position", "-1"); Locate(true); });
        m.Item("Close " + pill.Name, pill.Quit);
        IntPtr menu = PillNative.CreatePopupMenu();
        int chosen;
        try
        {
            for (int i = 0; i < m.Items.Count; i++)
                PillNative.AppendMenu(menu, m.Items[i].Key == null ? 0x800u : m.Ticks[i] ? 8u : 0u, (UIntPtr)(uint)(i + 1), m.Items[i].Key);
            PillNative.POINT p;
            PillNative.GetCursorPos(out p);
            PillNative.SetForegroundWindow(Handle); // otherwise the menu stays open after a click elsewhere
            chosen = PillNative.TrackPopupMenu(menu, 0x122, p.X, p.Y, 0, Handle, IntPtr.Zero);
        }
        finally { PillNative.DestroyMenu(menu); }
        if (chosen > 0) { m.Items[chosen - 1].Value(); Redraw(); }
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l)
    {
        PillNative.POINT at;
        switch (m)
        {
            case 0x200: // mouse move
                if (!over)
                {
                    over = true;
                    var t = new PillNative.TRACK { Size = Marshal.SizeOf(typeof(PillNative.TRACK)), Flags = 2, Hwnd = Handle };
                    PillNative.TrackMouseEvent(ref t);
                    Draw();
                }
                if (down && spot.Bar == IntPtr.Zero && PillNative.GetCursorPos(out at) && (dragged || Math.Abs(at.X - grab) > PillNative.Px(5)))
                {
                    dragged = true;
                    wish = Math.Max(0, Math.Min(10000, (int)((oldX + at.X - grab) * 10000L / PillNative.GetSystemMetrics(0))));
                    Locate(false);
                }
                return true;
            case 0x2A3: over = false; Draw(); return true; // mouse left
            case 0x201: case 0x203:
                PillNative.GetCursorPos(out at);
                grab = at.X; oldX = X; dragged = false; down = true;
                PillNative.SetCapture(Handle);
                return true;
            case 0x202:
                if (!down) return true;
                down = false;
                PillNative.ReleaseCapture();
                if (dragged) pill.Settings.Set("position", wish.ToString(CultureInfo.InvariantCulture));
                else { pill.Click(); if (Handle != IntPtr.Zero) Redraw(); }
                return true;
            case 0x215: down = false; return true;
            case 0x205: OpenMenu(); return true;
            case 0x10: Application.ExitThread(); return true;
        }
        return false;
    }
}

// what opens above the pill
sealed class PillPanel : PillLayer
{
    readonly Pill pill;
    readonly PillWindow owner;
    readonly System.Windows.Forms.Timer outside = new System.Windows.Forms.Timer { Interval = 40 };
    bool wasDown;

    public PillPanel(Pill pill, PillWindow owner)
    {
        this.pill = pill;
        this.owner = owner;
        outside.Tick += delegate { CheckOutside(); };
    }

    static bool ButtonDown() { return PillNative.GetAsyncKeyState(1) < 0 || PillNative.GetAsyncKeyState(2) < 0; }

    // some docks never take the focus, so losing it is not enough to go by
    void CheckOutside()
    {
        bool now = ButtonDown(), pressed = now && !wasDown;
        wasDown = now;
        PillNative.POINT p;
        if (!pressed || !PillNative.GetCursorPos(out p)) return;
        IntPtr hit = PillNative.WindowFromPoint(p);
        if (hit != Handle && hit != owner.Handle) Hide();
    }

    public void Toggle()
    {
        if (Visible) { Hide(); return; }
        if (Handle == IntPtr.Zero) Create("PillHub.Panel", pill.Name + " panel", 0);
        Render();
        PillNative.ShowWindow(Handle, 5);
        PillNative.SetForegroundWindow(Handle);
        wasDown = ButtonDown();
        outside.Start();
    }

    public void Hide()
    {
        outside.Stop();
        if (Visible) PillNative.ShowWindow(Handle, 0);
    }

    public void Refresh() { if (Visible) Render(); }

    void Render()
    {
        const int edge = 8;
        W = PillNative.Px(pill.PanelSize.Width);
        H = PillNative.Px(pill.PanelSize.Height);
        if (W <= 0 || H <= 0) { Hide(); return; }
        var a = PillPlace.Free();
        X = Math.Max(a.Left + edge, Math.Min(owner.X + (owner.W - W) / 2, a.Right - W - edge));
        Y = owner.Y - H - PillNative.Px(10);
        if (Y < a.Top + edge) Y = owner.Y + owner.H + PillNative.Px(10); // the taskbar is at the top
        var c = Surface(false);
        c.Box(.5f, .5f, c.Width - 1, c.Height - 1, 12, Color.FromArgb(28, 28, 30));
        c.Outline(.5f, .5f, c.Width - 1, c.Height - 1, 12, Color.FromArgb(38, 255, 255, 255));
        try { pill.DrawPanel(c); }
        catch (Exception e) { Pill.Problem(e); }
        Present();
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l)
    {
        if (m == 0x202)
        {
            long v = l.ToInt64();
            pill.PanelClick(unchecked((short)(v & 0xFFFF)) / PillNative.Scale, unchecked((short)((v >> 16) & 0xFFFF)) / PillNative.Scale);
            Refresh();
            return true;
        }
        if (m == 0x100 && w == (IntPtr)27) { Hide(); return true; } // Esc
        if (m == 0x10) { Hide(); return true; }
        return false;
    }
}

// ---------------------------------------------------------------- finding a place

struct PillSpot
{
    public int X, Y, W, H;    // W is 0 when it should not be seen now
    public IntPtr Bar;        // the Windows taskbar, when the pill lies in it
    public bool Light;
}

static class PillPlace
{
    struct Span { public int From, To; }

    static readonly IntPtr Zero = IntPtr.Zero;
    static int Px(float v) { return PillNative.Px(v); }

    public static PillSpot Find(IntPtr self, int width, int wish)
    {
        int sw = PillNative.GetSystemMetrics(0), sh = PillNative.GetSystemMetrics(1), gap = Px(4.8f);
        if (FullScreen(sw, sh)) return new PillSpot();

        // the Rusty Files dock: several islands along the bottom
        int top = -1;
        var used = new List<Span>();
        for (IntPtr h = PillNative.FindWindow("GPUI::Window", null); h != Zero; h = PillNative.FindWindowEx(Zero, h, "GPUI::Window", null))
        {
            PillNative.RECT b;
            if (!PillNative.IsWindowVisible(h) || !PillNative.GetWindowRect(h, out b) || b.Bottom < sh - 5 || b.Top >= sh
                || b.Right <= 0 || b.Left >= sw || b.Bottom - b.Top > Px(98) || b.Right - b.Left < Px(30)) continue;
            used.Add(new Span { From = b.Left, To = b.Right });
            if (b.Right >= sw - 5 && b.Left > sw / 2) top = b.Top;
        }
        if (top >= 0)
        {
            int right = Others(used, Zero, self, top, sh);
            int x = Nearest(used, width, 0, sw, gap, wish < 0 ? right + gap : (int)(wish * (long)sw / 10000));
            if (x >= 0) return new PillSpot { X = x, Y = top + Px(3.2f), W = width, H = Px(43.2f) };
        }
        else
        {
            var s = OnTaskbar(self, width);
            if (s.W > 0) return s;
        }

        // no room there: just above it, so that the pill is never lost
        var a = Free();
        int y = a.Bottom - Px(43.2f) - Px(8);
        used.Clear();
        Others(used, Zero, self, y, a.Bottom);
        int at = Nearest(used, width, a.Left, a.Right, Px(8), wish < 0 ? a.Right : (int)(wish * (long)sw / 10000));
        return at < 0 ? new PillSpot() : new PillSpot { X = at, Y = y, W = width, H = Px(43.2f) };
    }

    // the part of the main screen that the taskbar leaves free
    public static PillNative.RECT Free()
    {
        var r = new PillNative.RECT();
        if (!PillNative.SystemParametersInfo(0x30, 0, ref r, 0) || r.Right <= r.Left)
            r = new PillNative.RECT { Right = PillNative.GetSystemMetrics(0), Bottom = PillNative.GetSystemMetrics(1) };
        return r;
    }

    static bool FullScreen(int w, int h)
    {
        IntPtr front = PillNative.GetForegroundWindow();
        PillNative.RECT r;
        if (front == Zero || PillNative.IsZoomed(front) || !PillNative.GetWindowRect(front, out r)
            || r.Left > 0 || r.Top > 0 || r.Right < w || r.Bottom < h) return false;
        string c = PillNative.ClassOf(front);
        return c != "WorkerW" && c != "Progman" && c != "Shell_TrayWnd" && c != "Windows.UI.Core.CoreWindow";
    }

    // Adds the other pills between these heights and gives the right end of the last one. Of two pills made with this kit
    // the one with the higher window number makes way, or they would chase each other.
    static int Others(List<Span> used, IntPtr parent, IntPtr self, int top, int bottom)
    {
        int right = 0;
        foreach (var kind in new[] { "NetSpeedPill.Layer", "PulsePill.Layer", null, PillLayer.ClassName })
            for (IntPtr h = PillNative.FindWindowEx(parent, Zero, kind, kind == null ? "PhoneSend pill" : null); h != Zero;
                 h = PillNative.FindWindowEx(parent, h, kind, kind == null ? "PhoneSend pill" : null))
            {
                PillNative.RECT b;
                if (h == self || !PillNative.IsWindowVisible(h) || !PillNative.GetWindowRect(h, out b)
                    || b.Bottom <= top || b.Top >= bottom || b.Bottom - b.Top > Px(60)) continue; // higher ones are panels
                if (kind == PillLayer.ClassName && h.ToInt64() > self.ToInt64()) continue;
                used.Add(new Span { From = b.Left, To = b.Right });
                right = Math.Max(right, b.Right);
            }
        return right;
    }

    // the free place for this width that is nearest to the target, or -1
    static int Nearest(List<Span> used, int width, int left, int right, int gap, int target)
    {
        used.Sort(delegate(Span a, Span b) { return a.From.CompareTo(b.From); });
        int from = left + gap, best = -1;
        for (int i = 0; i <= used.Count; i++)
        {
            int end = (i == used.Count ? right : used[i].From) - gap - width;
            if (end >= from)
            {
                int candidate = Math.Max(from, Math.Min(target, end));
                if (best < 0 || Math.Abs(target - candidate) < Math.Abs(target - best)) best = candidate;
            }
            if (i < used.Count) from = Math.Max(from, used[i].To + gap);
        }
        return best;
    }

    // ---- the ordinary Windows taskbar ----

    static PillSpot OnTaskbar(IntPtr self, int width)
    {
        IntPtr tray = PillNative.FindWindow("Shell_TrayWnd", null);
        PillNative.RECT bar, notify;
        if (tray == Zero || !PillNative.IsWindowVisible(tray) || !PillNative.GetWindowRect(tray, out bar)
            || bar.Bottom - bar.Top > bar.Right - bar.Left) return new PillSpot();
        IntPtr icons = PillNative.FindWindowEx(tray, Zero, "TrayNotifyWnd", null);
        int end = icons != Zero && PillNative.GetWindowRect(icons, out notify) && notify.Left > bar.Left && notify.Right > notify.Left ? notify.Left : bar.Right - Px(220);
        int h = Math.Min(bar.Bottom - bar.Top - 2, Px(43.2f)), gap = Px(4);
        if (h < Px(20)) return new PillSpot();

        var used = new List<Span>();
        // Windows 11 draws its app buttons where they cannot be asked for; there only the other pills count
        if (PillNative.FindWindowEx(tray, Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null) == Zero) Taken(tray, used);
        Others(used, tray, self, bar.Top, bar.Bottom);
        int x = Nearest(used, width, bar.Left, end, gap, end);
        if (x < 0) return new PillSpot();
        bool light = false;
        try { light = (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) == 1; }
        catch (Exception) { } // an unusual value; dark is the usual taskbar
        return new PillSpot { X = x, Y = bar.Top + (bar.Bottom - bar.Top - h) / 2, W = width, H = h, Bar = tray, Light = light };
    }

    static IEnumerable<IntPtr> Children(IntPtr parent)
    {
        for (IntPtr h = PillNative.FindWindowEx(parent, Zero, null, null); h != Zero; h = PillNative.FindWindowEx(parent, h, null, null))
            if (PillNative.IsWindowVisible(h)) yield return h;
    }

    static List<Span> taken = new List<Span>();
    static IntPtr takenOn;
    static int takenAt;

    static void Taken(IntPtr tray, List<Span> used)
    {
        if (tray != takenOn || unchecked(Environment.TickCount - takenAt) > 2500)
        {
            takenOn = tray;
            takenAt = Environment.TickCount;
            taken = new List<Span>();
            Ask(tray, taken);
        }
        used.AddRange(taken);
    }

    static void Ask(IntPtr tray, List<Span> used)
    {
        foreach (var child in Children(tray))
        {
            string kind = PillNative.ClassOf(child);
            if (kind == PillLayer.ClassName || kind == "NetSpeedPill.Layer" || kind == "PulsePill.Layer") continue; // Others looks at these, more often
            if (kind != "ReBarWindow32") { Add(used, child); continue; }
            foreach (var band in Children(child))
            {
                string c = PillNative.ClassOf(band);
                IntPtr count = Zero;
                if (c == "MSTaskSwWClass") AddApps(used, band);
                // an empty toolbar, often added just to push the icons to the middle, is free room
                else if (c != "ToolbarWindow32" || (PillNative.SendMessageTimeout(band, 0x418, Zero, Zero, 2, 100, out count) != Zero && count != Zero)) Add(used, band);
            }
        }
    }

    static void Add(List<Span> used, IntPtr window)
    {
        PillNative.RECT r;
        if (PillNative.GetWindowRect(window, out r) && r.Right > r.Left && r.Bottom > r.Top) used.Add(new Span { From = r.Left, To = r.Right });
    }

    // the app buttons themselves; the window that holds them is usually much wider than they are
    static void AddApps(List<Span> used, IntPtr band)
    {
        IntPtr list = PillNative.FindWindowEx(band, Zero, "MSTaskListWClass", null);
        int from = int.MaxValue, to = int.MinValue;
        var iid = typeof(IAccessible).GUID;
        object found;
        if (list != Zero && PillNative.AccessibleObjectFromWindow(list, 0xFFFFFFFC, ref iid, out found) == 0 && found != null)
        {
            var buttons = (IAccessible)found;
            int count = buttons.accChildCount;
            for (int i = 1; i <= count; i++)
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
            Marshal.ReleaseComObject(found);
        }
        if (to > from) used.Add(new Span { From = from, To = to });
        else Add(used, band); // cannot tell: treat the whole list as taken
    }
}
