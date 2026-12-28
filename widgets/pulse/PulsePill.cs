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
[assembly: AssemblyVersion("1.9.0.0")]

static class Log
{
    static readonly string Folder=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), Version=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    static string last; // the same one again and again is written once
    public static void Write(Exception e)
    {
        string text=e.ToString();
        if(text==last) return;
        last=text;
        Journal.Write(Path.Combine(Folder,"error.txt"),Version,"pulse",Journal.Error,text);
    }
}

sealed class Pulse : Layer
{
    public static readonly string Exe=Assembly.GetExecutingAssembly().Location;
    readonly string Settings;
    public Pulse(string settingsPath=null)
    {
        Settings=settingsPath??Path.Combine(Path.GetDirectoryName(Exe),"settings.ini");
        place.Changed=Save;
        place.Look=delegate {Locate(false);};
        place.Open=delegate {return MenuActive || Panel!=null && Panel.Visible;};
        place.Face=OnCard;
        place.LightBar=delegate {return style.LightBar(tone.Light);};
    }
    public readonly Metrics Metrics=new Metrics();
    public Slot Slot;
    public Details Panel;
    public readonly AutoBoost Auto=new AutoBoost();
    public readonly TempClean Temp=new TempClean(delegate { var places=CleanPlaces.OfUser(); places.Bin=false; return new Cleanup(places); });
    static double Seconds {get{return Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;}}
    public bool MenuActive;
    bool over, down, dragged;
    BarStyle style = new BarStyle();
    int rate=2;
    int[] parts={0,1,2}; // which of CPU, RAM and GPU the pill shows
    readonly BarPlace place=new BarPlace{DockStart=true};
    BarWatch watch;
    readonly BarTone tone=new BarTone();
    NotifyIcon tray;
    public static readonly IntPtr Zero=IntPtr.Zero;

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--flush-file-cache")
        {
            try { return FileCache.Flush(); }
            catch(Exception) {return 5;}
        }
        BarMenu.Failed=AppInfo.Failed=Log.Write;
        bool first;
        using(var mutex=new Mutex(true,HubLink.OnePerDesktop(@"Local\PulsePill.Monitor"),out first))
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
                pulse.Start();
                Native.MSG m;
                while(Native.GetMessage(out m,Zero,0,0)>0) { Native.TranslateMessage(ref m); Native.DispatchMessage(ref m); }
            }
            finally {pulse.Close();}
        }
        return 0;
    }
    public void LoadSettings()
    {
        var next = new BarStyle();
        bool[] shown={true,true,true};
        int temp=0;
        try
        {
            if(File.Exists(Settings)) foreach(string line in File.ReadAllLines(Settings))
            {
                if(next.Read(line)) continue;
                string[] pair=line.Split('=');
                int value;
                if(pair.Length!=2 || !int.TryParse(pair[1],out value)) continue;
                if(pair[0]=="seconds" && (value==1 || value==2 || value==5)) rate=value;
                if(pair[0]=="autoBoost") Auto.Configure(value==1,Auto.Threshold);
                if(pair[0]=="threshold" && value>=AutoBoost.Minimum && value<=AutoBoost.Maximum)
                    Auto.Configure(Auto.Enabled,value);
                if(pair[0]=="tempLimit" && value>=0 && value<=TempClean.Most) temp=value;
                if(pair[0]=="tempSize") Temp.Remember(value);
                if(pair[0]=="cpu") shown[0]=value!=0;
                if(pair[0]=="ram") shown[1]=value!=0;
                if(pair[0]=="gpu") shown[2]=value!=0;
                if(pair[0]=="position" && value>=0 && value<=10000) place.DockHome=value*(BarPlace.Whole/10000); // before version 1.3
                if(pair[0]=="dock" && value>=0 && value<=BarPlace.Whole) place.DockHome=value;
                if(pair[0]=="taskbar" && value>=0 && value<=BarPlace.Whole) place.TaskbarHome=value;
                if(pair[0]=="locked") place.Locked=value!=0;
                if(pair[0]=="stack") place.Stack=value;
                if(pair[0]=="turn") place.Turn=value;
                if(pair[0]=="quiet") place.Quiet=value!=0;
            }
        }
        catch(Exception e){Log.Write(e);}
        style=next;
        Temp.Set(temp,Seconds);
        tone.Sample=style.Back=="auto";
        var list=new System.Collections.Generic.List<int>();
        for(int i=0;i<3;i++) if(shown[i]) list.Add(i);
        parts=list.Count>0?list.ToArray():new[]{0,1,2}; // a pill that shows nothing could not be found again
    }
    public void Start()
    {
        LoadSettings();
        Panel=new Details(this);
        place.LetGo=delegate {down=false;EndDrag();Native.ReleaseCapture();};
        place.Lifted=delegate {dragged=true;Panel.Hide();Draw();};
        Create("PulsePill",0x08000000);
        Refresh(); StartTimer();
        IntPtr panel=Panel.Handle;
        HubLink.Listen(delegate {Native.PostMessage(panel,0x8002,Zero,Zero);});
        watch=new BarWatch(delegate {Locate(false);},tone,
            delegate {return Slot.Bar && !place.Held && !over && BarApi.IsWindowVisible(Handle)?Handle:Zero;},delegate {Locate(true);});
    }
    // a setting was changed in the hub
    public void ReadAgain()
    {
        LoadSettings();
        StartTimer();
        Locate(true);
        if(Panel.Visible) Panel.Render();
    }
    bool Shows(int part) {return Array.IndexOf(parts,part)>=0;}
    public void Save()
    {
        var lines=new System.Collections.Generic.List<string>{"seconds="+rate,"dock="+place.DockHome,"taskbar="+place.TaskbarHome,"locked="+(place.Locked?1:0),
            "autoBoost="+(Auto.Enabled?1:0),"threshold="+Auto.Threshold,"tempLimit="+Temp.Limit,"tempSize="+Temp.Chosen,
            "cpu="+(Shows(0)?1:0),"ram="+(Shows(1)?1:0),"gpu="+(Shows(2)?1:0),
            "stack="+place.Stack,"turn="+place.Turn,"quiet="+(place.Quiet?1:0)};
        style.Write(lines);
        try {SafeFile.WritePosition(Settings,lines,HubLink.InHub);}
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
                if(e.Button==MouseButtons.Right) Menu(Zero);
                else Panel.Toggle();
            };
            tray.Visible=true;
        }
        if(!enabled && tray!=null) {Icon picture=tray.Icon;tray.Visible=false;tray.Dispose();picture.Dispose();tray=null;}
    }
    public void Refresh()
    {
        Sample last=Metrics.Current;
        Metrics.Read();
        bool changed=false;
        for(int i=0;i<3;i++) if(Math.Round(last.Readings[i])!=Math.Round(Metrics.Current.Readings[i])) changed=true;
        // Inside the taskbar only BarWatch tells when to look for another place; elsewhere other windows matter too.
        if(!Slot.Inside || Handle==Zero || !Native.IsWindow(Handle)) Locate(changed);
        else if(changed && !place.Held) Draw();
        if(!MenuActive && !down) Panel.CheckAutoBoost();
        Temp.Tick(Seconds,Panel.AtWork);
        Panel.Refreshed();
    }
    void Locate(bool changed)
    {
        if(Handle==Zero || !Native.IsWindow(Handle))
        {
            Forget(); Create("PulsePill",0x08000000); changed=true;
        }
        if(place.Held) return;
        BarMap map;
        float before=Paint.Scale;
        var s=Placement.Locate(parts.Length,style.LightBar(tone.Light),out map,style);
        bool scaled=Paint.Scale!=before;
        if(s.Bar!=Slot.Bar || s.W==0 && Slot.W!=0) place.Leave();
        changed=changed || scaled || s.Y!=Y || s.W!=Width || s.H!=Height || s.Light!=Slot.Light || s.Glass!=Slot.Glass || s.Tray!=Slot.Tray;
        Slot=s;
        Attach(s.Inside?s.Tray:Zero);
        if(s.W==0)
        {
            if(Native.IsWindowVisible(Handle)) Native.ShowWindow(Handle,0);
            if(!s.Full) Fallback(true);
            else if(Panel.Visible) Panel.Hide();
            return;
        }
        Fallback(false);
        place.Find(Handle,map,s.W);
        if(place.NoRoom)
        {
            if(Native.IsWindowVisible(Handle)) Native.ShowWindow(Handle,0);
            Width=s.W; Height=s.H; Y=s.Y; // or it would count as changed at each look
            return;
        }
        if(place.Gliding) Native.SetTimer(Handle,(IntPtr)1,15,Zero);
        int x=place.ShownX;
        changed=changed || x!=X;
        X=x; Y=s.Y;
        if(changed || !Native.IsWindowVisible(Handle)) Draw();
        if(!Native.IsWindowVisible(Handle)) Native.ShowWindow(Handle,8);
        if(s.Inside) BarPlace.KeepOnTop(Handle);
        else if(s.Bar) BarPlace.Raise(Handle); // a click on the bar covers it
        if(scaled && Panel.Visible) Panel.Render();
    }
    void Draw()
    {
        // not while it is not seen: Windows puts what a hidden window draws on the taskbar all the same
        if(Slot.W<=0 || Handle==Zero || place.NoRoom) return;
        var g=Surface(Slot.W,Slot.H);
        var design=new Design(g);
        if(Slot.Bar) style.Plate(g,Width/Paint.Scale,Height/Paint.Scale,6,tone);
        if(Slot.Bar) design.PillOnBar(Metrics.Current,parts,BarRows.Of(Height,Paint.Scale),Slot.Light,over || place.Held,style);
        else design.Pill(Metrics.Current,parts,Width/Paint.Scale,Height/Paint.Scale,Slot.Light,Slot.Glass,over || place.Held);
        Present();
    }
    // the pill as it looks on the card of a shared place
    Bitmap OnCard(bool light)
    {
        if(Width<=0 || Height<=0) return null;
        var picture=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(picture))
        {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            new Design(g).PillOnBar(Metrics.Current,parts,BarRows.Of(Height,Paint.Scale),light,false,style.OnCard());
        }
        return picture;
    }
    // "over": the pill that was clicked, or zero for where the pointer is
    public void Menu(IntPtr over)
    {
        if(BarMenu.Current!=null) {BarMenu.Current.Destroy();return;}
        var menu=new BarMenu();
        menu.Add("\uE9D9","Open panel","or click the pill",Panel.Show);
        menu.Add("\uE945","Boost now","frees memory of resting apps",Panel.BoostNow);
        menu.Add("\uEA99","Deep cleanup","shows first what can go",Panel.CleanUp);
        menu.Add("\uE74C","Empty the file cache","asks for your permission",Panel.FlushFileCache);
        menu.Add("\uE7F4","Task Manager",null,Panel.Manager);
        PillLines.Place(menu,true,place.Locked,place.HasHome,place.SetLocked,place.Reset);
        PillLines.Stack(menu,place.Sharing>1,place.CanTakeOut,!place.Quiet,delegate(bool on) {place.SetQuiet(!on);},delegate {place.TakeOut();});
        if(!HubLink.HasSettings) // alone, without the hub's window
        {
            var every=new uint[]{1,2,5};
            menu.Choice("Measure every",new[]{"1 s","2 s","5 s"},delegate{return Array.IndexOf(every,(uint)rate);},delegate(int i){rate=(int)every[i];Save();StartTimer();});
        }
        PillLines.End(menu,"pulse","PulsePill",delegate{Native.PostQuitMessage(0);});
        menu.Closed=delegate
        {
            MenuActive=false;
            if(!menu.Used && Panel.Visible && Native.GetForegroundWindow()!=Panel.Handle) Panel.Hide();
        };
        MenuActive=true;
        if(over==Zero) menu.OpenAtPointer(); else menu.Open(over);
    }
    public void Close()
    {
        Fallback(false);
        if(watch!=null) watch.Dispose();
        place.Leave();
        Destroy();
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
        switch(m)
        {
            case 0x113:
                if(!place.Gliding) Native.KillTimer(Handle,(IntPtr)1);
                if(!place.Held) {X=place.ShownX;Slide();}
                return true;
            case 0x200:
                if(!over) {over=true;Watch(Handle);Draw();}
                if(down && (w.ToInt64()&1)==0) {down=false;EndDrag();Native.ReleaseCapture();} // let go without a word
                if(down && place.Drag(At(l).X,Paint.Px(4)))
                {
                    // it follows the pointer along the bar; nothing is drawn or worked out again meanwhile
                    if(!dragged) {dragged=true;Panel.Hide();Draw();}
                    X=place.X;
                    Slide();
                }
                return true;
            case 0x2a3: over=false;Draw();return true;
            case 0x201: case 0x203:
                place.Grab(At(l).X);dragged=false;down=true;
                Native.SetCapture(Handle);return true;
            case 0x202:
                if(down)
                {
                    down=false;
                    if(!EndDrag()) Panel.Toggle();
                    Native.ReleaseCapture();
                }
                return true;
            case 0x215: if(down && BarPlace.ButtonIsDown()) return true; down=false;EndDrag();return true; // still held: carry on
            case 0x205: Menu(Handle);return true;
            case 0x82: Forget();return false;
            case 0x10: Native.PostQuitMessage(0);return true;
        }
        return place.Hear(m,w,l);
    }
    bool EndDrag()
    {
        if(!dragged) return false;
        dragged=false;
        place.Drop();
        Locate(true);
        return true;
    }
}
