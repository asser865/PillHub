using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows.Forms;
using System.Threading;

[assembly: AssemblyTitle("PulsePill")]
[assembly: AssemblyDescription("Local CPU, memory and GPU monitor")]
[assembly: AssemblyProduct("PulsePill")]
[assembly: AssemblyVersion("1.2.0.0")]

static class Log
{
    public static void Write(Exception e) { Trace.WriteLine(e.Message); }
}

sealed class Pulse : Layer
{
    public static readonly string Exe=Assembly.GetExecutingAssembly().Location;
    readonly string Settings;
    public Pulse(string settingsPath=null)
    {
        Settings=settingsPath??Path.Combine(Path.GetDirectoryName(Exe),"settings.ini");
    }
    public readonly Metrics Metrics=new Metrics();
    public Slot Slot;
    public Details Panel;
    public readonly AutoBoost Auto=new AutoBoost();
    public bool MenuActive;
    bool over, down, dragged;
    int rate=2,spot=-1,grab,oldX;
    NotifyIcon tray;
    public static readonly IntPtr Zero=IntPtr.Zero;
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr h,uint type,UIntPtr id,string text);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr h,uint flags,int x,int y,int reserved,IntPtr window,IntPtr rect);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--flush-file-cache")
        {
            try { return FileCache.Flush(); }
            catch(Exception) {return 5;}
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\PulsePill.Monitor",out first))
        {
            if(!first)
            {
                IntPtr existing=Native.FindWindow(ClassName,"PulsePill performance");
                if(existing!=Zero) Native.PostMessage(existing,0x8001,Zero,Zero);
                return 0;
            }
            var pulse=new Pulse();
            try
            {
                pulse.Start(args.Length==1 && args[0]=="--test-boost");
                Native.MSG m;
                while(Native.GetMessage(out m,Zero,0,0)>0) { Native.TranslateMessage(ref m); Native.DispatchMessage(ref m); }
            }
            finally {pulse.Close();}
        }
        return 0;
    }
    public void LoadSettings()
    {
        try
        {
            if(File.Exists(Settings)) foreach(string line in File.ReadAllLines(Settings))
            {
                string[] pair=line.Split('=');
                int value;
                if(pair.Length!=2 || !int.TryParse(pair[1],out value)) continue;
                if(pair[0]=="seconds" && (value==1 || value==5)) rate=value;
                if(pair[0]=="autoBoost") Auto.Configure(value==1,Auto.Threshold);
                if(pair[0]=="threshold" && value>=AutoBoost.Minimum && value<=AutoBoost.Maximum)
                    Auto.Configure(Auto.Enabled,value);
                if(pair[0]=="position" && value>=0 && value<=10000) spot=value;
            }
        }
        catch(Exception e){Log.Write(e);}
    }
    public void Start(bool buttonTest=false)
    {
        LoadSettings();
        Panel=new Details(this);
        Create("PulsePill",0x08000000);
        if(buttonTest) Panel.StartButtonCheck();
        Refresh(); StartTimer();
    }
    public void Save()
    {
        try {File.WriteAllLines(Settings,new[]{"seconds="+rate,"position="+spot,
            "autoBoost="+(Auto.Enabled?1:0),"threshold="+Auto.Threshold});}
        catch(Exception e){Log.Write(e);}
    }
    public void StartTimer() {Native.SetTimer(Panel.Handle,(IntPtr)1,(uint)rate*1000,Zero);}
    void Fallback(bool enabled)
    {
        if(enabled && tray==null)
        {
            tray=new NotifyIcon{Icon=Icon.ExtractAssociatedIcon(Exe),Text="PulsePill performance"};
            tray.MouseClick+=delegate(object sender,MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Right) Menu();
                else Panel.Toggle();
            };
            tray.Visible=true;
        }
        if(!enabled && tray!=null) {tray.Visible=false;tray.Dispose();tray=null;}
    }
    public void Refresh()
    {
        Sample last=Metrics.Current;
        Metrics.Read();
        bool changed=false;
        for(int i=0;i<3;i++) if(Math.Round(last.Readings[i])!=Math.Round(Metrics.Current.Readings[i])) changed=true;
        if(!down) Locate(changed);
        if(!MenuActive && !down) Panel.CheckAutoBoost();
        if(Panel.Visible) Panel.Render();
    }
    void Locate(bool changed)
    {
        if(Handle==Zero || !Native.IsWindow(Handle))
        {
            Forget(); Create("PulsePill",0x08000000); changed=true;
        }
        var s=Placement.Locate(spot);
        changed=changed || s.X!=X || s.Y!=Y || s.W!=Width || s.H!=Height || s.Light!=Slot.Light || s.Glass!=Slot.Glass || s.Tray!=Slot.Tray;
        Slot=s;
        Attach(s.Tray);
        if(s.W==0)
        {
            if(Native.IsWindowVisible(Handle)) Native.ShowWindow(Handle,0);
            if(!s.Full) Fallback(true);
            else if(Panel.Visible) Panel.Hide();
            return;
        }
        Fallback(false);
        X=s.X; Y=s.Y;
        if(changed || !Native.IsWindowVisible(Handle)) Draw();
        if(!Native.IsWindowVisible(Handle)) Native.ShowWindow(Handle,8);
    }
    void Draw()
    {
        if(Slot.W<=0 || Handle==Zero) return;
        var g=Surface(Slot.W,Slot.H);
        new Design(g).Pill(Metrics.Current,Width/Paint.Scale,Height/Paint.Scale,Slot.Bar,Slot.Light,Slot.Glass,over);
        Present();
    }
    public void Menu()
    {
        MenuActive=true;
        IntPtr menu=CreatePopupMenu();
        int command=0;
        try
        {
            AppendMenu(menu,0,(UIntPtr)10,"Performance");
            AppendMenu(menu,0,(UIntPtr)11,"Open Task Manager");
            AppendMenu(menu,0,(UIntPtr)15,"Flush system file cache (admin)...");
            AppendMenu(menu,0,(UIntPtr)12,"Auto Boost settings...  ("+(Auto.Enabled?"On":"Off")+", "+Auto.Threshold+"%)");
            AppendMenu(menu,0x800,UIntPtr.Zero,null);
            foreach(uint n in new uint[]{1,2,5})
                AppendMenu(menu,rate==n?8u:0u,(UIntPtr)n,n==1?"Every second":n==2?"Every 2 seconds":"Every 5 seconds  (Eco)");
            AppendMenu(menu,0x800,UIntPtr.Zero,null);
            AppendMenu(menu,0,(UIntPtr)13,"Reset dock position");
            AppendMenu(menu,0,(UIntPtr)14,"Exit PulsePill");
            Native.POINT p; Native.GetCursorPos(out p);
            Native.SetForegroundWindow(Panel.Visible?Panel.Handle:Handle);
            command=TrackPopupMenu(menu,0x122,p.X,p.Y,0,Panel.Handle,Zero);
        }
        finally {DestroyMenu(menu);MenuActive=false;}
        if(command==10) Panel.Show();
        if(command==11) Panel.Manager();
        if(command==15) Panel.FlushFileCache();
        if(command==12) Panel.ShowSettings();
        if(command==0 && Panel.Visible && Native.GetForegroundWindow()!=Panel.Handle) Panel.Hide();
        if(command==1 || command==2 || command==5){rate=command;Save();StartTimer();}
        if(command==13){spot=-1; Save();Locate(true);}
        if(command==14) Native.PostQuitMessage(0);
    }
    public void Close()
    {
        Fallback(false); Destroy();
        if(Panel!=null) Panel.Destroy();
        Metrics.Dispose();
    }
    public static void Watch(IntPtr h)
    {
        var t=new Native.TRACK{Size=Marshal.SizeOf(typeof(Native.TRACK)),Flags=2,Hwnd=h};
        Native.TrackMouseEvent(ref t);
    }
    protected override bool Message(uint m,IntPtr w,IntPtr l,ref IntPtr result)
    {
        Native.POINT pt;
        switch(m)
        {
            case 0x200:
                if(!over) {over=true;Watch(Handle);Draw();}
                if(down && !Slot.Bar && Native.GetCursorPos(out pt) && (dragged || Math.Abs(pt.X-grab)>Paint.Px(5)))
                {
                    dragged=true;
                    spot=Math.Max(0,Math.Min(10000,(oldX+pt.X-grab)*10000/Native.GetSystemMetrics(0)));
                    Locate(false);
                }
                return true;
            case 0x2a3: over=false;Draw();return true;
            case 0x201: case 0x203:
                Native.GetCursorPos(out pt);grab=pt.X;oldX=X;dragged=false;down=true;
                Native.SetCapture(Handle);return true;
            case 0x202:
                if(down)
                {
                    down=false;Native.ReleaseCapture();
                    if(dragged) Save(); else Panel.Toggle();
                }
                return true;
            case 0x215: down=false;return true;
            case 0x205: Menu();return true;
            case 0x82: Forget();return false;
            case 0x10: Native.PostQuitMessage(0);return true;
        }
        return false;
    }
}

sealed class Details : Layer
{
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int button);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT point);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    readonly Pulse owner;
    int hover,focus,pressed,priorApp;
    string message;
    long until;
    bool cleaning;
    double before;
    Process helper;
    public Details(Pulse pulse) {owner=pulse;Create("PulsePill performance",0);}
    public bool Visible {get{return Native.IsWindowVisible(Handle);}}
    public void Toggle() {if(Visible) Hide();else Show();}
    public void Hide()
    {
        Native.KillTimer(Handle,(IntPtr)5);
        hover=focus=pressed=0;
        if(Visible) Native.ShowWindow(Handle,0);
    }
    public void ShowSettings() { Show(); focus=4;Render(); }
    // Nonactivating windows (e.g. another dock widget) do not always send a
    // focus change. Only check mouse buttons while the panel is on screen.
    int mouseButtons;
    static int ButtonsDown()
    {
        return (GetAsyncKeyState(1)<0?1:0) | (GetAsyncKeyState(2)<0?2:0) | (GetAsyncKeyState(4)<0?4:0);
    }
    void CheckOutside()
    {
        if(!Visible) return;
        int current=ButtonsDown(), changed=current & ~mouseButtons;
        mouseButtons=current;
        Native.POINT point;
        if(changed==0 || owner.MenuActive || !Native.GetCursorPos(out point)) return;
        IntPtr hit=WindowFromPoint(point);
        if(hit!=Handle && hit!=owner.Handle) Hide();
    }
    public void Show()
    {
        if(Native.GetForegroundWindow()!=Handle) priorApp=Boost.ForegroundPid();
        hover=focus=pressed=0;
        Render();Native.ShowWindow(Handle,5);Native.SetForegroundWindow(Handle);SetFocus(Handle);
        mouseButtons=ButtonsDown();
        if(Visible) Native.SetTimer(Handle,(IntPtr)5,30,IntPtr.Zero);
    }
    public void Render()
    {
        int w=Paint.Px(Design.Width), h=Paint.Px(Design.Height);
        var s=owner.Slot;
        if(s.W==0) {var r=Desk.Area();s.X=r.Right-w/2;s.Y=r.Bottom;}
        var pt=Desk.Beside(new Native.RECT{Top=s.Y,Bottom=s.Y+s.H},s.X+(s.W-w)/2,w,h,Paint.Px(10));
        X=pt.X;Y=pt.Y;
        if(!cleaning && owner.Metrics.Clock.ElapsedMilliseconds>until) message=null;
        new Design(Surface(w,h)).Panel(owner.Metrics,hover,focus,cleaning,message,owner.Auto);
        Present();
    }
    public void Manager()
    {
        try {using(Process p=Process.Start(Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"))){}}
        catch(Exception) {Report("Could not open Task Manager.");}
    }
    void Report(string text)
    {
        message=text; cleaning=false;until=owner.Metrics.Clock.ElapsedMilliseconds+15000;
        if(Visible) Render();
    }
    public void FlushFileCache()
    {
        if(cleaning || owner.Metrics.Clock.ElapsedMilliseconds<until-10000) return;
        Show();
        cleaning=true;message="Waiting for Windows approval\u2026";
        before=owner.Metrics.Current.Cache; Render();
        try
        {
            helper=Process.Start(new ProcessStartInfo(Pulse.Exe,"--flush-file-cache"){Verb="runas",UseShellExecute=true});
            if(helper==null) {Report("Could not start cleanup.");return;}
            Native.SetTimer(Handle,(IntPtr)2,750,IntPtr.Zero);
        }
        catch(System.ComponentModel.Win32Exception e)
        {
            Report(e.NativeErrorCode==1223?"Cancelled. No changes made.":"Could not start cleanup ("+e.NativeErrorCode+").");
        }
        catch(Exception){Report("Could not start cleanup.");}
    }
    void Check()
    {
        if(helper==null || !helper.HasExited) return;
        int code=helper.ExitCode;
        helper.Dispose();helper=null;
        Native.KillTimer(Handle,(IntPtr)2);
        if(code!=0) {Report("Windows declined cleanup ("+code+").");return;}
        owner.Refresh();owner.StartTimer();
        double after=owner.Metrics.Current.Cache;
        Report(before>=0 && after>=0?String.Format("File cache: {0:F0} MB \u2192 {1:F0} MB",before,after):"File cache flushed.");
    }
    Boost boost;
    readonly double[] samples=new double[5];
    double baseline;
    int step;
    long nextBoost;
    long settingsChangedUntil;
    bool automatic;
    bool inTest;
    string testLog;
    static double Median(double[] readings)
    {
        var sorted=(double[])readings.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length/2];
    }
    public void CheckAutoBoost()
    {
        long now=owner.Metrics.Clock.ElapsedMilliseconds;
        if(!owner.Auto.Due(owner.Metrics.Current.Readings[1],now)) return;
        if(!cleaning && !inTest && now>=settingsChangedUntil && now>=nextBoost) BeginBoost(true);
    }
    void ConfigureAuto(bool enabled,int threshold)
    {
        owner.Auto.Configure(enabled,threshold);
        owner.Save();
        settingsChangedUntil=owner.Metrics.Clock.ElapsedMilliseconds+1000;
        Render();
    }
    void BeginBoost(bool auto=false)
    {
        if(cleaning) return;
        if(owner.Metrics.Clock.ElapsedMilliseconds<nextBoost)
        {
            message="Please wait a few seconds before boosting again.";
            until=nextBoost;Render();return;
        }
        automatic=auto;
        cleaning=true;
        owner.Auto.Started(owner.Metrics.Clock.ElapsedMilliseconds);
        message="Checking idle apps\u2026";
        if(Visible) Render();
        try
        {
            boost=new Boost();
            boost.Begin(Visible?priorApp:Boost.ForegroundPid());
            Record("Eligible background processes: "+boost.Candidates);
            samples[0]=Metrics.AvailableMiB();
            step=1;
            Native.SetTimer(Handle,(IntPtr)3,250,IntPtr.Zero);
        }
        catch(Exception e){BoostFailed(e);}
    }
    void BoostFailed(Exception error)
    {
        Native.KillTimer(Handle,(IntPtr)3);
        if(boost!=null) boost.Dispose();
        boost=null;
        Log.Write(error);
        Record("Failed: "+error.GetType().Name);
        Report("Unable to finish this boost.");
    }
    void SampleBoost()
    {
        if(boost==null) return;
        try
        {
            if(step<5) samples[step]=Metrics.AvailableMiB();
            if(step==4)
            {
                baseline=Median(samples);
                Record("Before, available MiB: "+string.Join(", ",samples));
                if(automatic && (!owner.Auto.Enabled || owner.Metrics.Current.Readings[1]<owner.Auto.Threshold))
                {
                    Native.KillTimer(Handle,(IntPtr)3);
                    boost.Dispose();boost=null;
                    Report("Auto Boost skipped.");
                    return;
                }
                message="Reclaiming memory\u2026";if(Visible) Render();
                boost.Apply();
                Record("Widget: "+boost.Self+"; app groups: "+boost.Apps+"; app processes: "+boost.Processes);
                boost.Dispose();
            }
            if(step==7) {message="Measuring available RAM\u2026";if(Visible) Render();}
            if(step>=12) samples[step-12]=Metrics.AvailableMiB();
            if(step++<16) return;
            Native.KillTimer(Handle,(IntPtr)3);
            double after=Median(samples);
            double delta=Math.Round(after-baseline);
            Record("After 2-3 s, available MiB: "+string.Join(", ",samples));
            Record("Median change in available MiB: "+delta);
            string target=boost.Apps==0?"Widget only":boost.Apps+(boost.Apps==1?" app":" apps")+" + widget";
            string text=Double.IsNaN(delta)?"RAM measurement unavailable":
                (delta>0?"+"+delta+" MB available":"No net RAM gain")+"  \u00b7  "+target;
            if(!boost.Self && boost.Processes==0) text="Windows could not trim memory.";
            if(boost.Processes==0 && delta>64) text="Widget only  \u00b7  RAM use fluctuated";
            boost=null;
            nextBoost=owner.Metrics.Clock.ElapsedMilliseconds+10000;
            owner.Refresh();owner.StartTimer();
            Report(text);
            if(inTest) Native.SetTimer(Handle,(IntPtr)4,7200,IntPtr.Zero);
        }
        catch(Exception e) {BoostFailed(e);}
    }

    // Opt-in integration check. Only the first instance started with --test-boost
    // exercises its own button. No external window or system dialog is targeted.
    public void StartButtonCheck()
    {
        inTest=true;
        testLog=Path.Combine(Path.GetDirectoryName(Pulse.Exe),"tests","last-boost.txt");
        Record("Test started");
        Native.SetTimer(Handle,(IntPtr)4,3000,IntPtr.Zero);
    }
    void Record(string text)
    {
        if(!inTest) return;
        try { File.AppendAllText(testLog,DateTime.Now.ToString("HH:mm:ss.fff")+"  "+text+Environment.NewLine); }
        catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    void RunButtonCheck()
    {
        Native.KillTimer(Handle,(IntPtr)4);
        if(step>16)
        {
            Record("After 10 s, available MiB: "+Metrics.AvailableMiB());
            Record("Button result: "+message);
            inTest=false;
            Hide();
            return;
        }
        Show();
        Rectangle r=Design.Buttons[3];
        int x=Paint.Px(r.X+r.Width/2),y=Paint.Px(r.Y+r.Height/2);
        IntPtr at=(IntPtr)((y<<16)|x);
        if(Hit(at)!=3) {Record("Failed hit test");inTest=false;return;}
        Native.PostMessage(Handle,0x201,(IntPtr)1,at);
        Native.PostMessage(Handle,0x202,IntPtr.Zero,at);
    }
    static int Hit(IntPtr l)
    {
        Point p=At(l);
        for(int i=1;i<Design.Buttons.Length;i++)
            if(Design.Buttons[i].Contains((int)(p.X/Paint.Scale),(int)(p.Y/Paint.Scale))) return i;
        return 0;
    }
    void Act(int n)
    {
        if(n==1) owner.Menu();
        if(n==2) Hide();
        if(n==3) BeginBoost();
        if(n==4) ConfigureAuto(!owner.Auto.Enabled,owner.Auto.Threshold);
        if(n==5 || n==6) ConfigureAuto(owner.Auto.Enabled,owner.Auto.Threshold+(n==5?-1:1));
        if(n==7) Manager();
    }
    protected override bool Message(uint m,IntPtr w,IntPtr l,ref IntPtr result)
    {
        switch(m)
        {
            case 0x8001: Show();return true;
            case 0x113:
                if(w==(IntPtr)1) owner.Refresh();
                if(w==(IntPtr)2) Check();
                if(w==(IntPtr)3) SampleBoost();
                if(w==(IntPtr)4) RunButtonCheck();
                if(w==(IntPtr)5) CheckOutside();
                return true;
            case 6: // WM_ACTIVATE
            case 0x1c: // WM_ACTIVATEAPP
                if((w.ToInt64()&65535)==0 && !owner.MenuActive && Visible) Hide();
                return false;
            case 8: // WM_KILLFOCUS
                if(!owner.MenuActive && Visible && w!=owner.Handle) Hide();
                return false;
            case 0x10: Hide();return true;
            case 0x100:
                if((int)w==27) Hide();
                int count=Design.Buttons.Length-1;
                if((int)w==9) {focus=GetKeyState(16)<0?(focus<=1?count:focus-1):focus%count+1;Render();}
                if(focus>=4 && focus<=6 && ((int)w==37 || (int)w==39)) Act((int)w==37?5:6);
                if(((int)w==13 || (int)w==32) && (l.ToInt64()&(1<<30))==0) Act(focus);
                return true;
            case 0x200:
                Pulse.Watch(Handle);
                int target=Hit(l);
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero,target>0?32649:32512));
                if(hover!=target){hover=target;Render();}
                return true;
            case 0x2a3: hover=0;if(Visible) Render();return true;
            case 0x201: pressed=Hit(l);return true;
            case 0x202: if(pressed==Hit(l)) Act(pressed);pressed=0;return true;
            case 0x205: owner.Menu();return true;
        }
        return false;
    }
}


