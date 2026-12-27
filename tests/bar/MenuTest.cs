// The right-click menu that all pills share: how it closes, the keyboard, what a screen reader hears, and its place.
// On a hidden desktop with made-up buttons and pointer, so nobody's mouse or windows are touched.
//   MenuTest.exe [folder for pictures]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class MenuTest
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr c);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int process);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("imm32.dll")] static extern bool ImmDisableIME(int thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid kind, [MarshalAs(UnmanagedType.Interface)] out object found);

    static int bad, done;
    static void Check(bool ok, string what) { done++; if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static object Get(object o, string name) { return typeof(BarMenu).GetField(name, All).GetValue(o); }
    static void Wait(int ms) { var end = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(5); } }

    // the menu looks at the buttons with a timer, which can be late on a busy PC
    static bool Gone() { var end = DateTime.UtcNow.AddSeconds(5); while (BarMenu.Current != null && DateTime.UtcNow < end) Wait(10); return BarMenu.Current == null; }

    static int button; // the one that is pressed
    static Point at;
    static IntPtr inFront; // the window in front
    static string did;
    static int size = 1;

    static BarMenu Fill()
    {
        var m = new BarMenu();
        m.Add("\uE724", "Open PhoneSend", "or click the pill", delegate { did = "open"; });
        m.Add("\uE77F", "Send clipboard now", "or press Ctrl+Alt+C", delegate { did = "send"; });
        m.Add("\uE8B7", "Open FromPhone folder", null, delegate { did = "folder"; });
        m.Separator();
        m.Add("\uE72E", "Lock position", "stays exactly here", true, delegate { did = "lock"; });
        m.Choice("Text size", new[] { "S", "M", "L", "XL" }, delegate { return size; }, delegate(int i) { size = i; });
        m.Separator();
        m.Separator(); // two in a row are one
        m.AddPage("\uE8D2", "Text style", "colour, size and weight", delegate { m.Clear(); m.Add("\uE72B", "Back", null, delegate { did = "back"; }); });
        m.Add("\uE8BB", "Close", "PhoneSend", delegate { did = "close"; });
        return m;
    }

    static readonly Rectangle pill = new Rectangle(900, 1032, 105, 45);
    static BarMenu Open() { did = null; button = 0; inFront = IntPtr.Zero; at = new Point(950, 1050); var m = Fill(); m.Open(pill); Wait(60); return m; }
    static void Key(BarMenu m, int key) { SendMessage(m.Handle, 0x100, (IntPtr)key, IntPtr.Zero); }
    static Rectangle Box(BarMenu m) { return new Rectangle((int)Get(m, "x"), (int)Get(m, "y"), (int)Get(m, "width"), (int)Get(m, "height")); }
    static RectangleF Line(BarMenu m, int i) { var item = ((System.Collections.IList)Get(m, "items"))[i]; return (RectangleF)item.GetType().GetField("Area").GetValue(item); }
    static IntPtr Inside(RectangleF r) { return (IntPtr)((int)(r.Top + r.Height / 2) << 16 | (int)(r.Left + 40)); }

    static void Picture(BarMenu m, string file)
    {
        var b = Box(m);
        using (var picture = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(picture)) { typeof(BarMenu).GetMethod("Draw", All).Invoke(m, new object[] { g }); picture.Save(file, ImageFormat.Png); }
    }

    static void Run(string folder)
    {
        typeof(BarMenu).GetField("pressed", All).SetValue(null, new Func<int, bool>(delegate(int key) { return key == button; }));
        typeof(BarMenu).GetField("pointer", All).SetValue(null, new Func<Point>(delegate { return at; }));
        typeof(BarMenu).GetField("front", All).SetValue(null, new Func<IntPtr>(delegate { return inFront; }));
        Rectangle work = Screen.PrimaryScreen.WorkingArea;

        var m = Open();
        Check(BarMenu.Current == m && m.Handle != IntPtr.Zero, "it opens");
        Check(Box(m).Right <= work.Right && Box(m).Left >= work.Left && Box(m).Bottom <= pill.Top && Box(m).Top >= work.Top, "above the pill and wholly on the screen: " + Box(m));
        Check(((System.Collections.IList)Get(m, "items")).Count == 9, "two separators in a row are one");
        if (folder != null) { SendMessage(m.Handle, 0x200, IntPtr.Zero, Inside(Line(m, 1))); Picture(m, folder + "\\menu.png"); }
        Wait(500);
        Check(m.Handle != IntPtr.Zero, "it stays while nothing happens");

        inFront = (IntPtr)77; Wait(200);
        Check(m.Handle != IntPtr.Zero, "and when the window from before comes back to the front");
        SendMessage(m.Handle, 0x200, IntPtr.Zero, Inside(Line(m, 1))); Key(m, 40);
        SendMessage(m.Handle, 0x200, IntPtr.Zero, Inside(Line(m, 1)));
        Check((int)Get(m, "hover") == 2, "a resting pointer does not undo the arrow keys");
        SendMessage(m.Handle, 0x2A3, IntPtr.Zero, IntPtr.Zero); SendMessage(m.Handle, 0x200, IntPtr.Zero, Inside(Line(m, 1)));
        Check((int)Get(m, "hover") == 1, "a pointer that left and came back lights its line again");
        inFront = (IntPtr)78;
        Check(Gone(), "another window in front closes it");

        m = Open();
        IntPtr h = m.Handle;
        at = new Point(200, 300); button = 1;
        Check(Gone() && !IsWindow(h) && did == null, "a click or tap anywhere else closes it, and chooses nothing");
        m = Open(); at = new Point(200, 300); button = 2;
        Check(Gone(), "so does a right-click elsewhere");
        m = Open(); button = 1;
        Check(Gone(), "and a click on the pill");
        m = Open(); button = 2; Wait(80);
        Check(BarMenu.Current == m, "a right-click on the pill is left to the pill");
        button = 1; at = new Point(Box(m).Left + 20, Box(m).Top + 20); Wait(80);
        Check(BarMenu.Current == m, "a click inside does not close it by itself");
        button = 0;
        bool told = false;
        m.Closed = delegate { told = true; };
        Key(m, 27);
        Check(Gone() && told && !m.Used, "Escape closes it, and the pill is told");

        m = Open();
        SendMessage(m.Handle, 0x202, IntPtr.Zero, Inside(Line(m, 1)));
        Check(did == "send" && BarMenu.Current == null && m.Used, "a click on a line does it and closes the menu");
        m = Open();
        SendMessage(m.Handle, 0x202, IntPtr.Zero, Inside(Line(m, 7)));
        Check(did == null && BarMenu.Current == m && ((System.Collections.IList)Get(m, "items")).Count == 1, "a line with another page changes the page");
        m.Destroy();

        m = Open();
        Key(m, 40); Key(m, 40); Key(m, 40); Key(m, 40);
        Check((int)Get(m, "hover") == 4, "the down key goes from line to line, over the separator");
        Key(m, 13);
        Check(did == "lock", "Enter chooses");
        m = Open(); Key(m, 38);
        Check((int)Get(m, "hover") == 8, "the up key starts at the end");
        Key(m, 36); for (int i = 0; i < 4; i++) Key(m, 40);
        size = 1; Key(m, 39);
        Check(size == 2, "the right key takes the next choice");
        Key(m, 37); Key(m, 37); Key(m, 37);
        Check(size == 0, "the left key stops at the first");

        object found;
        var kind = typeof(Accessibility.IAccessible).GUID;
        int answer = AccessibleObjectFromWindow(m.Handle, 0xFFFFFFFC, ref kind, out found);
        var read = found as Accessibility.IAccessible;
        Check(answer == 0 && read != null && read.accChildCount == 9, "a screen reader finds the lines");
        if (read != null)
        {
            Check(read.get_accName(2) == "Send clipboard now" && read.get_accDescription(2) == "or press Ctrl+Alt+C" && (int)read.get_accRole(2) == 12, "with their words");
            Check(((int)read.get_accState(5) & 0x10) != 0 && read.get_accValue(6) == "S", "what is switched on, and what is chosen");
        }
        m.Destroy();

        BarMenu.Failed = delegate(Exception e) { did = "said " + e.Message; };
        m = new BarMenu(); m.Add("\uE8BB", "Breaks", null, delegate { throw new Exception("broken"); }); m.Open(pill); Wait(30);
        SendMessage(m.Handle, 0x202, IntPtr.Zero, Inside(Line(m, 0)));
        Check(did == "said broken" && BarMenu.Current == null, "a fault in a line is told, and the menu is gone");

        // the taskbar at the top, and the corner of the screen
        m = Fill(); m.Open(new Rectangle(work.Right - 60, 0, 60, 40)); Wait(30);
        Check(Box(m).Top >= 40 && Box(m).Right <= work.Right, "below a taskbar at the top");
        m.Destroy();
        m = new BarMenu(); m.Add(null, new string('W', 90), "short", delegate { }); m.Open(pill);
        Check(Box(m).Width <= 340 * 3, "a very long name is cut");
        m.Destroy();

        // nothing is left behind
        int before = Handles();
        for (int i = 0; i < 60; i++) { m = Fill(); m.Open(pill); Key(m, 40); m.Destroy(); }
        Check(Handles() - before < 12, "opened 60 times, it leaves nothing behind (" + (Handles() - before) + ")");
    }

    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    static int Handles()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return GetGuiResources(GetCurrentProcess(), 0) + GetGuiResources(GetCurrentProcess(), 1);
    }

    static int Main(string[] args)
    {
        SetProcessDPIAware();
        ImmDisableIME(-1); // the text input of Windows waits for seconds on a desktop where it does not run
        IntPtr desktop = CreateDesktop("PillMenuTest" + System.Diagnostics.Process.GetCurrentProcess().Id, IntPtr.Zero, IntPtr.Zero, 0, 0x000F01FF, IntPtr.Zero);
        // Not an STA thread: .NET gives that one a window at once, and then Windows refuses to move it to another desktop.
        // Without the hidden desktop nothing may open, or the menus come up over somebody's work.
        var user = new Thread(delegate()
        {
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) { bad++; Console.WriteLine("FAIL  no hidden desktop"); return; }
            try { Run(args.Length > 0 ? args[0] : null); }
            catch (Exception e) { bad++; Console.WriteLine("FAIL  " + e); }
        });
        user.SetApartmentState(ApartmentState.MTA);
        user.Start();
        bool seen = false; // this thread is still on the desktop of whoever runs the test
        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        while (!user.Join(10))
            for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "PillHub.Menu", null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, "PillHub.Menu", null))
            {
                int owner;
                GetWindowThreadProcessId(h, out owner);
                seen |= owner == me;
            }
        Check(!seen, "nothing of the test came up on the real screen");
        Console.WriteLine(bad == 0 ? "Menu: " + done + " checks passed" : "Menu: " + bad + " FAILED");
        return bad == 0 ? 0 : 1;
    }
}
