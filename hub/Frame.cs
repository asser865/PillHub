// The outline of the window: round corners. Windows 11 rounds a window by itself. Before it, the window is a see-through
// one that draws its own shape; then Windows has to be told how large it may get, or it would cover the taskbar.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

partial class HubWindow
{
    [StructLayout(LayoutKind.Sequential)] struct Area { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Spot { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Sizes { public Spot Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] struct Screen { public int Size; public Area All, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] struct Tray { public int Size; public IntPtr Window; public uint Message, Edge; public Area Box; public IntPtr Data; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint otherwise);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref Screen screen);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint what, ref Tray tray);

    const double Corner = 18;
    static readonly bool rounds = Environment.OSVersion.Version.Build < 22000; // this program has to do it
    readonly Border rim = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false };

    // before the window is made
    void ShapeWindow()
    {
        WindowStyle = rounds ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        AllowsTransparency = rounds;
        if (rounds) Background = Brushes.Transparent; else SetResourceReference(BackgroundProperty, "Page");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 44, GlassFrameThickness = new Thickness(0, 0, 0, rounds ? 0 : 1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });
        rim.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
        SourceInitialized += delegate
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            int round = 2;
            if (rounds) source.AddHook(Limit); else DwmSetWindowAttribute(source.Handle, 33, ref round, 4);
        };
    }

    // a window as large as the screen has no corners
    void Outline()
    {
        bool full = WindowState == WindowState.Maximized;
        double corner = rounds && !full ? Corner : 0;
        glass.Corner = corner;
        rim.CornerRadius = new CornerRadius(corner);
        rim.Visibility = corner > 0 ? Visibility.Visible : Visibility.Collapsed;
        cover.Clip = corner > 0 ? new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), corner, corner) : null;
        all.Margin = new Thickness(full && !rounds ? 7 : 0); // Windows lets a maximized window with a frame reach a little over the screen
    }

    // WM_GETMINMAXINFO: maximized, it leaves the taskbar free. One that hides needs a line at the edge to come back.
    IntPtr Limit(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x24) return IntPtr.Zero;
        var screen = new Screen { Size = Marshal.SizeOf(typeof(Screen)) };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref screen)) return IntPtr.Zero;
        var work = screen.Work;
        var tray = new Tray { Size = Marshal.SizeOf(typeof(Tray)) };
        if (work.Bottom == screen.All.Bottom && ((ulong)SHAppBarMessage(4, ref tray) & 1) != 0) work.Bottom--;
        var sizes = (Sizes)Marshal.PtrToStructure(l, typeof(Sizes));
        sizes.MaxPosition = new Spot { X = work.Left - screen.All.Left, Y = work.Top - screen.All.Top };
        sizes.MaxSize = new Spot { X = work.Right - work.Left, Y = work.Bottom - work.Top };
        Marshal.StructureToPtr(sizes, l, false);
        return IntPtr.Zero; // the least size is still set after this
    }
}
