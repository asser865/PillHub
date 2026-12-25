using System;
using System.Collections.Generic;
using Microsoft.Win32;

struct Slot
{
    public int X,Y,W,H;
    public IntPtr Tray;
    public bool Light, Glass, Full;
    public bool Bar { get {return Tray!=IntPtr.Zero;} }
}

static class Placement
{
    static int Px(float value) { return Paint.Px(value); }
    static readonly IntPtr Zero=IntPtr.Zero;
    public static int FindSpace(List<Span> used,int width,int screen,int gap,int target)
    {
        used.Sort(delegate(Span a,Span b){return a.From.CompareTo(b.From);});
        int from=gap,best=-1;
        for(int i=0;i<=used.Count;i++)
        {
            int end=(i==used.Count?screen:used[i].From)-gap-width;
            if(end>=from)
            {
                int candidate=Math.Max(from,Math.Min(target,end));
                if(best<0 || Math.Abs(target-candidate)<Math.Abs(target-best)) best=candidate;
            }
            if(i<used.Count) from=Math.Max(from,used[i].To+gap);
        }
        return best;
    }
    static bool FullScreen(int w,int h)
    {
        IntPtr front=Native.GetForegroundWindow();
        Native.RECT r;
        if(front==Zero || Native.IsZoomed(front) || !Native.GetWindowRect(front,out r)
            || r.Left>0 || r.Top>0 || r.Right<w || r.Bottom<h) return false;
        string c=Native.ClassOf(front);
        return c!="WorkerW" && c!="Progman" && c!="Shell_TrayWnd" && c!="Windows.UI.Core.CoreWindow";
    }
    public static Slot Locate(int spot)
    {
        int sw=Native.GetSystemMetrics(0),sh=Native.GetSystemMetrics(1);
        int gap=Px(4.8f), top=-1, prayer=0;
        var taken=new List<Span>(8);
        for(IntPtr h=Native.FindWindow("GPUI::Window",null); h!=Zero; h=Native.FindWindowEx(Zero,h,"GPUI::Window",null))
        {
            Native.RECT b;
            if(!Native.IsWindowVisible(h) || !Native.GetWindowRect(h,out b) || b.Bottom<sh-5 || b.Top>=sh ||
                b.Right<=0 || b.Left>=sw || b.Bottom-b.Top>Px(98) || b.Right-b.Left<Px(30)) continue;
            taken.Add(new Span(b.Left,b.Right,false));
            if(b.Right>=sw-5 && b.Left>sw/2) top=b.Top;
        }
        if(top<0) return WindowsBar();
        if(FullScreen(sw,sh)) return new Slot{Full=true};
        foreach (string name in new[]{"NetSpeedPill","NetSpeedPill prayers","PhoneSend pill"})
        {
            IntPtr h=Native.FindWindow(null,name);
            Native.RECT b;
            if(h==Zero || !Native.IsWindowVisible(h) || !Native.GetWindowRect(h,out b) || b.Bottom<=top || b.Top>=sh) continue;
            taken.Add(new Span(b.Left,b.Right,false));
            if(name=="NetSpeedPill prayers") prayer=b.Right;
        }
        int target=spot<0?prayer+gap:spot*sw/10000;
        foreach(int width in new[]{164,136,116})
        {
            int w=Px(width), x=FindSpace(taken,w,sw,gap,target);
            if(x>=0) return new Slot{X=x,Y=top+Px(3.2f),W=w,H=Px(43.2f),
                Glass=!Native.IsWindowVisible(Native.FindWindow("rustyfiles.DockBackdropLayered",null))};
        }
        return new Slot();
    }
    static Slot WindowsBar()
    {
        IntPtr tray=Taskbar.Find();
        Native.RECT bar,notify;
        if(tray==Zero || !Taskbar.Read(tray,out bar,out notify) || bar.Bottom-bar.Top>bar.Right-bar.Left) return new Slot();
        var used=Taskbar.Taken(tray);
        int gap=Px(4);
        foreach(int width in new[]{148,116})
        {
            int from,to,w=Px(width),h=Math.Min(bar.Bottom-bar.Top-2,Px(43.2f));
            bool after;
            if(h<Px(20) || !Taskbar.FreeStretch(used,bar.Left,notify.Left,w+2*gap,null,true,out from,out to,out after)) continue;
            bool light=false;
            try { light=(int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0)==1; }
            catch(Exception) {}
            return new Slot {X=to-w-gap,Y=bar.Top+(bar.Bottom-bar.Top-h)/2,W=w,H=h,Tray=tray,Light=light};
        }
        return new Slot();
    }
}
