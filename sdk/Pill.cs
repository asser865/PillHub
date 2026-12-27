// Pill Hub's kit for new pills. A pill is a class that says what to draw; this file does the rest: a see-through window
// on the taskbar (Windows' own or the Rusty Files dock), a place beside the other pills, dragging, a menu, a panel,
// settings, and closing when Pill Hub asks for it. Together with the folder "shared", which places the pills on the bar, it
// is compiled into each pill, so a pill is one small program.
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

// ---------------------------------------------------------------- what a pill overrides

abstract class Pill
{
    public abstract string Name { get; }
    public virtual float Width { get { return 120; } }          // sizes are at 100% scaling; the kit enlarges them
    public virtual float TaskbarWidth { get { return Width; } }
    public virtual int Every { get { return 1000; } }           // milliseconds between two calls of Tick
    public virtual void Tick() { }                              // read the time, a sensor, a file...
    public abstract void Draw(Canvas c);                        // the pill itself; c.Height can be 28 to 44
    public virtual SizeF PanelSize { get { return SizeF.Empty; } } // give a size, and a click opens a panel
    public virtual void DrawPanel(Canvas c) { }
    public virtual void PanelClick(float x, float y) { }
    public virtual void Click() { if (!PanelSize.IsEmpty) TogglePanel(); }
    public virtual void Menu(PillMenu m) { }                    // extra lines for the right-click menu

    public virtual bool ReadsAgain { get { return false; } }    // see PillSettings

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
        BarMenu.Failed = Problem;
        if (args.Length == 2 && args[0] == "--preview") // for the picture in Pill Hub's window
        {
            pill.Tick();
            Preview(pill, args[1]);
            return 0;
        }
        bool first;
        using (new Mutex(true, HubLink.OnePerDesktop(@"Local\PillHub.Pill." + Assembly.GetExecutingAssembly().GetName().Name), out first))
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
                if (pill.ReadsAgain) HubLink.Listen(delegate
                {
                    post.BeginInvoke(new Action(delegate { pill.Settings.Read(); pill.Tick(); pill.Redraw(); }));
                });
                Application.Run();
                pill.window.Stop();
                GC.KeepAlive(quit);
            }
        }
        return 0;
    }

    static void Preview(Pill pill, string file)
    {
        const int large = 4; // Pill Hub shows it at twice the size
        int w = (int)Math.Ceiling(pill.Width * large), h = 43 * large;
        using (var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(b))
        {
            Canvas.Prepare(g);
            pill.Draw(new Canvas(g, w, h, large, false));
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

// The settings that widget.json lists and Pill Hub shows. When one is changed there, the pill is started again, unless it
// says with ReadsAgain that it asks for them each time it draws or works something out.
class PillSettings
{
    readonly string file;
    readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public BarStyle Appearance { get; private set; }

    public PillSettings(string file)
    {
        this.file = file;
        Read();
    }

    public void Read()
    {
        values.Clear();
        Appearance = new BarStyle();
        try
        {
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
            {
                Appearance.Read(line);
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
        Appearance.Read(key + "=" + value);
        try
        {
            SafeFile.Edit(file, delegate
            {
                var lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file, Encoding.UTF8)) : new List<string>();
                int at = lines.FindIndex(delegate(string l) { return l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase); });
                if (at < 0) lines.Add(key + "=" + value); else lines[at] = key + "=" + value;
                SafeFile.Write(file, lines);
            });
        }
        catch (IOException e) { Pill.Problem(e); }
        catch (UnauthorizedAccessException e) { Pill.Problem(e); }
    }
}

class PillMenu
{
    internal readonly BarMenu Shown = new BarMenu();
    internal bool Any;
    internal Action After; // draws the pill again
    public void Item(string text, Action action) { Item(null, text, null, action); }
    public void Item(string text, bool on, Action action) { Item(null, text, null, on, action); }
    // sign: a letter of the font Segoe MDL2 Assets, such as "\uE72C"; hint: a short second line. Both can be null.
    public void Item(string sign, string text, string hint, Action action) { Any = true; Shown.Add(sign, text, hint, null, Then(action)); }
    public void Item(string sign, string text, string hint, bool on, Action action) { Any = true; Shown.Add(sign, text, hint, on, Then(action)); } // with a switch
    Action Then(Action action) { return delegate { action(); if (After != null) After(); }; }
    public void Line() { Shown.Separator(); }
}

// Drawing. Positions and sizes are at 100% scaling. Ink and Soft fit the taskbar's colour, dark or light.
class Canvas
{
    public readonly Graphics G;
    public readonly float Width, Height;
    public readonly bool Light;
    internal bool OnBar; // on the taskbar itself, where anything can lie behind it
    internal BarStyle Style = BarStyle.Default;
    public Color Ink { get { return OnBar ? Style.Ink(Light) : BarInk.Text(Light); } }
    public Color Soft { get { return OnBar ? Style.Second(Ink) : Light ? Color.FromArgb(90, 90, 98) : Color.FromArgb(160, 162, 172); } }
    public Color Blue { get { return BarInk.Blue(Light); } } // five colours that can be read on every bar
    public Color Green { get { return BarInk.Green(Light); } }
    public Color Purple { get { return BarInk.Purple(Light); } }
    public Color Red { get { return BarInk.Red(Light); } }
    public Color Orange { get { return BarInk.Orange(Light); } }

    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    public Canvas(Graphics g, int width, int height, float scale, bool light)
    {
        G = g;
        Width = width / scale;
        Height = height / scale;
        Light = light;
        rows = BarRows.Of(height, scale);
        g.ResetTransform();
        g.ScaleTransform(scale, scale);
    }

    // ---- the lines and the ring that all pills on a taskbar share, so that yours stands level with its neighbours ----

    readonly BarRows rows;

    public void First(string text, float x, Color color) { Write(text, x, color, BarRows.Letters, rows.First); }
    public void Second(string text, float x, Color color) { Write(text, x, color, BarRows.Letters, rows.Second); }

    void Write(string text, float x, Color color, float size, int stands)
    {
        var before = G.Save();
        G.ResetTransform(); // these are placed on whole points
        rows.Write(G, text, OnBar ? Style.Font(rows) : rows.Font(size, BarRows.Regular), color, rows.Px(x), stands, OnBar ? Style : null);
        G.Restore(before);
    }

    // "part" of the ring, from 0 to 1, clockwise from the top. It is 32 wide and stands in the middle of the pill.
    public void BarRing(float x, float part, Color color)
    {
        var before = G.Save();
        G.ResetTransform();
        rows.Arc(G, rows.Px(x), color, 0, part);
        G.Restore(before);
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT r, uint change);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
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

    public static float Scale = BarApi.ScaleNow();
    public static void Follow() { Scale = BarApi.ScaleNow(); } // it changes while the pill runs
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

    // moves the window to X, Y without drawing anything
    protected void Slide()
    {
        var at = new PillNative.POINT { X = X, Y = Y };
        if (parent != IntPtr.Zero) PillNative.ScreenToClient(parent, ref at);
        PillNative.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, 0, 0, 0x0001 | 0x0004 | 0x0010); // no size, no order, not activated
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
    readonly System.Windows.Forms.Timer look = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer { Interval = 15 };
    readonly BarPlace place = new BarPlace(); // where along the bar; see shared/BarPlace.cs
    BarWatch watch;
    IntPtr bar;       // the Windows taskbar, when the pill is on it
    bool inside;      // it lives inside that, and not on top
    readonly BarTone tone = new BarTone();
    bool over, down, dragged, stopped, closedIt; // closedIt: this press closed the panel

    public PillWindow(Pill pill)
    {
        this.pill = pill;
        place.TaskbarHome = Home("taskbar");
        place.DockHome = Home("dock");
        place.Locked = pill.Settings.On("locked", false);
        place.Stack = pill.Settings.Number("stack", 0); // with whom it shares its place, and which was in front
        place.Turn = pill.Settings.Number("turn", 0);
        place.Quiet = pill.Settings.On("quiet", false);
        place.Open = delegate { return BarMenu.Current != null || panel.IsOpen; };
        place.Face = OnCard;
        place.LightBar = delegate { return pill.Settings.Appearance.LightBar(tone.Light); };
        place.Changed = delegate
        {
            pill.Settings.Set("taskbar", place.TaskbarHome.ToString(CultureInfo.InvariantCulture));
            pill.Settings.Set("dock", place.DockHome.ToString(CultureInfo.InvariantCulture));
            pill.Settings.Set("locked", place.Locked ? "1" : "0");
            pill.Settings.Set("stack", place.Stack.ToString(CultureInfo.InvariantCulture));
            pill.Settings.Set("turn", place.Turn.ToString(CultureInfo.InvariantCulture));
            pill.Settings.Set("quiet", place.Quiet ? "1" : "0");
        };
        place.Look = delegate { Locate(false); };
        panel = new PillPanel(pill, this);
        look.Tick += delegate { if (!inside) Locate(false); }; // on top of other windows, those matter too
        tick.Tick += delegate { Beat(); };
        glide.Tick += delegate
        {
            if (!place.Gliding) glide.Stop();
            if (place.Held || Handle == IntPtr.Zero) return;
            X = place.ShownX;
            Slide();
        };
    }

    int Home(string bar)
    {
        int part = pill.Settings.Number(bar, -1);
        return part < 0 || part > BarPlace.Whole ? -1 : part;
    }

    public void Start()
    {
        Beat();
        tick.Interval = Math.Max(15, pill.Every);
        tick.Start();
        look.Start();
        watch = new BarWatch(delegate { Locate(false); }, tone,
            delegate { return bar != IntPtr.Zero && Visible && !place.Held && !over ? Handle : IntPtr.Zero; }, Draw);
    }

    public void Stop()
    {
        stopped = true;
        tick.Stop();
        look.Stop();
        glide.Stop();
        watch.Dispose();
        place.Leave();
        panel.Destroy();
        Destroy();
    }

    void Beat()
    {
        try { pill.Tick(); }
        catch (Exception e) { Pill.Problem(e); }
        Redraw();
    }

    // finding a place costs far more than drawing, so it is only done when something changed
    public void Redraw()
    {
        if (Visible && PillNative.Px(bar == IntPtr.Zero ? pill.Width : pill.TaskbarWidth) == W) Draw(); else Locate(true);
        panel.Refresh();
    }
    public void TogglePanel() { panel.Toggle(); }

    static bool FullScreen()
    {
        int w = PillNative.GetSystemMetrics(0), h = PillNative.GetSystemMetrics(1);
        IntPtr front = PillNative.GetForegroundWindow();
        PillNative.RECT r;
        if (front == IntPtr.Zero || PillNative.IsZoomed(front) || !PillNative.GetWindowRect(front, out r)
            || r.Left > 0 || r.Top > 0 || r.Right < w || r.Bottom < h) return false;
        string c = PillNative.ClassOf(front);
        return c != "WorkerW" && c != "Progman" && c != "Shell_TrayWnd" && c != "Windows.UI.Core.CoreWindow";
    }

    void Locate(bool draw)
    {
        if (place.Held || stopped) return;
        if (Handle == IntPtr.Zero || !PillNative.IsWindow(Handle)) { place.Leave(); Create(ClassName, pill.Name, 0x08000000); draw = true; }
        float before = PillNative.Scale;
        PillNative.Follow();
        bool scaled = PillNative.Scale != before;
        draw |= scaled;
        var map = BarMap.OfDock(PillNative.Scale) ?? BarMap.OfTaskbar(PillNative.Scale);
        int full = PillNative.Px(43.2f);
        if (map == null || map.Upright) map = BarMap.OfDesk(PillNative.Scale, full);
        IntPtr on = map.IsDock ? IntPtr.Zero : map.Tray;
        if (on != bar) { place.Leave(); bar = on; draw = true; }
        inside = map.HoldsPills;
        Attach(inside ? map.Tray : IntPtr.Zero);
        if (!inside && FullScreen())
        {
            panel.Hide();
            if (Visible) PillNative.ShowWindow(Handle, 0);
            return;
        }
        int w = PillNative.Px(bar == IntPtr.Zero ? pill.Width : pill.TaskbarWidth), h = bar == IntPtr.Zero ? full : BarMap.HeightOn(map.Bar.Height, PillNative.Scale);
        int y = map.IsDock ? map.Bar.Top + PillNative.Px(3.2f) : map.Bar.Top + (map.Bar.Height - h) / 2;
        place.Find(Handle, map, w);
        if (place.NoRoom)
        {
            W = w; H = h; // it may have to show itself on the card of a shared place
            if (Visible) PillNative.ShowWindow(Handle, 0);
            return;
        }
        if (place.Gliding) glide.Start();
        draw |= place.ShownX != X || y != Y || w != W || h != H;
        X = place.ShownX; Y = y; W = w; H = h;
        if (draw || !Visible) Draw();
        if (!Visible) PillNative.ShowWindow(Handle, 8);
        if (inside) BarPlace.KeepOnTop(Handle);
        else if (bar != IntPtr.Zero) PillNative.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); // a click on the bar covers it
        if (scaled) panel.Refresh();
    }

    void Draw()
    {
        // not while it is not seen: Windows puts what a hidden window draws on the taskbar all the same
        if (W == 0 || H <= 0 || Handle == IntPtr.Zero || place.NoRoom) return;
        bool lit = over || place.Held;
        var style = pill.Settings.Appearance;
        tone.Sample = style.Back == "auto";
        var c = Surface(bar != IntPtr.Zero && style.LightBar(tone.Light));
        c.OnBar = bar != IntPtr.Zero;
        c.Style = style;
        if (c.OnBar) style.Plate(c.G, c.Width, c.Height, 6, tone);
        if (bar != IntPtr.Zero) c.Box(0, 0, c.Width, c.Height, 6, lit ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(1, 1, 1, 1)); // 1: so that clicks land on it
        else
        {
            c.Box(.5f, .5f, c.Width - 1, c.Height - 1, c.Height, lit ? Color.FromArgb(48, 49, 54) : Color.FromArgb(29, 29, 31));
            c.Outline(.5f, .5f, c.Width - 1, c.Height - 1, c.Height, Color.FromArgb(37, 255, 255, 255));
        }
        try { pill.Draw(c); }
        catch (Exception e) { Pill.Problem(e); }
        Present();
    }

    // the pill as it looks on the card of a shared place
    Bitmap OnCard(bool light)
    {
        if (W <= 0 || H <= 0) return null;
        var picture = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            Canvas.Prepare(g);
            var c = new Canvas(g, W, H, PillNative.Scale, light);
            c.OnBar = true;
            c.Style = pill.Settings.Appearance.OnCard();
            try { pill.Draw(c); }
            catch (Exception e) { Pill.Problem(e); }
        }
        return picture;
    }

    void LetGo()
    {
        down = false;
        EndDrag();
        PillNative.ReleaseCapture();
    }

    bool EndDrag()
    {
        if (!dragged) return false;
        dragged = false;
        place.Drop();
        Locate(true);
        return true;
    }

    void OpenMenu()
    {
        if (BarMenu.Current != null) { BarMenu.Current.Destroy(); return; }
        var m = new PillMenu();
        pill.Menu(m);
        PillLines.Place(m.Shown, true, place.Locked, place.HasHome, place.SetLocked, place.Reset);
        PillLines.Stack(m.Shown, place.Sharing > 1, place.Stack != 0, !place.Quiet, delegate(bool on) { place.SetQuiet(!on); }, place.TakeOut);
        PillLines.End(m.Shown, Path.GetFileName(Pill.Folder), pill.Name, pill.Quit);
        m.After = Redraw;
        m.Shown.Open(Handle);
    }

    protected override bool Message(uint m, IntPtr w, IntPtr l)
    {
        int x = unchecked((short)(l.ToInt64() & 0xFFFF)); // where the pointer is inside the pill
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
                if (down && (w.ToInt64() & 1) == 0) { LetGo(); return true; } // let go without a word
                if (down && place.Drag(x, PillNative.Px(4)))
                {
                    if (!dragged) { dragged = true; panel.Hide(); Draw(); }
                    X = place.X;
                    Slide(); // only moved: nothing is drawn or worked out again on the way
                }
                return true;
            case 0x2A3: over = false; Draw(); return true; // mouse left
            case 0x201: case 0x203:
                place.Grab(x);
                dragged = false;
                down = true;
                // the second press of a double-click may drag: the panel goes first, or its going takes the mouse away
                closedIt = place.Twice && place.Sharing > 1 && panel.IsOpen;
                if (closedIt) panel.Hide();
                PillNative.SetCapture(Handle);
                return true;
            case 0x202:
                if (!down) return true;
                down = false;
                bool moved = EndDrag();
                PillNative.ReleaseCapture();
                if (!moved && !closedIt) { pill.Click(); if (Handle != IntPtr.Zero) Redraw(); }
                return true;
            case 0x215: if (down && BarPlace.ButtonIsDown()) return true; down = false; EndDrag(); return true; // still held: carry on
            case 0x205: OpenMenu(); return true;
            case 0x10: Application.ExitThread(); return true;
        }
        return place.Hear(m, w, l);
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

    public bool IsOpen { get { return Visible; } }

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

    // the part of the main screen that the taskbar leaves free
    static PillNative.RECT Free()
    {
        var r = new PillNative.RECT();
        if (!PillNative.SystemParametersInfo(0x30, 0, ref r, 0) || r.Right <= r.Left)
            r = new PillNative.RECT { Right = PillNative.GetSystemMetrics(0), Bottom = PillNative.GetSystemMetrics(1) };
        return r;
    }

    void Render()
    {
        const int edge = 8;
        W = PillNative.Px(pill.PanelSize.Width);
        H = PillNative.Px(pill.PanelSize.Height);
        if (W <= 0 || H <= 0) { Hide(); return; }
        var a = Free();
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
