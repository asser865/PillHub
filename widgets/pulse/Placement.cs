using System;
using System.Drawing;

struct Slot
{
    public int Y,W,H;
    public IntPtr Tray;
    public bool Inside, Light, Glass, Full;
    public bool Bar { get {return Tray!=IntPtr.Zero;} }
}

// Which bar the pill is on, and how large it is there. The place along the bar comes from BarPlace.
static class Placement
{
    static int Px(float value) { return Paint.Px(value); }
    static readonly IntPtr Zero=IntPtr.Zero;
    // "parts" is how many readings the pill shows; the map is null when there is no bar for it now
    public static Slot Locate(int parts,bool light,out BarMap map,BarStyle style=null)
    {
        Paint.Follow();
        map=BarMap.OfDock(Paint.Scale);
        if(map!=null)
        {
            if(BarFilm.InFront()) return new Slot{Full=true};
            return new Slot{Y=map.Bar.Top+Px(3.2f),W=Px(16+parts*49.3f),H=Px(43.2f),
                Glass=!Native.IsWindowVisible(Native.FindWindow("rustyfiles.DockBackdropLayered",null))};
        }
        map=BarMap.OfTaskbar(Paint.Scale);
        if(map==null || map.Upright) {map=null;return new Slot();}
        if(!map.HoldsPills && BarFilm.InFront()) return new Slot{Full=true};
        int h=BarMap.HeightOn(map.Bar.Height,Paint.Scale);
        if(h>map.Bar.Height) {map=null;return new Slot();}
        return new Slot {Y=map.Bar.Top+(map.Bar.Height-h)/2,W=Design.WideOnBar(parts,BarRows.Of(h,Paint.Scale),style),H=h,Tray=map.Tray,Inside=map.HoldsPills,Light=light};
    }
}
