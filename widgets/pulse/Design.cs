using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed class Design
{
    public const int Width=342, Height=466;
    public static readonly Rectangle[] Buttons = { Rectangle.Empty,
        new Rectangle(254,12,32,32), new Rectangle(292,12,32,32),
        new Rectangle(192,286,130,36), new Rectangle(12,361,174,47),
        new Rectangle(202,368,34,34), new Rectangle(288,368,34,34),
        new Rectangle(12,416,318,40) };
    const uint Ink=0xfff5f6fa, Soft=0xffb3b5c0, Mint=0xff68dfbc;
    static readonly uint[] Colors={0xff78c5ff,Mint,0xffc3a3ff};
    static readonly uint[] Dark={0xff075c97,0xff00664e,0xff643099};
    static readonly string[] Names={"CPU","RAM","GPU"};
    static readonly Dictionary<float,Font> Fonts=new Dictionary<float,Font>();
    static Color C(uint value) { return Color.FromArgb(unchecked((int)value)); }
    readonly Graphics g;
    public Design(Graphics target)
    {
        g=target; g.ResetTransform();
        g.PixelOffsetMode=PixelOffsetMode.Default;
        g.ScaleTransform(Paint.Scale,Paint.Scale);
    }
    void Box(float x,float y,float w,float h,float r,uint color,bool border=false)
    {
        var rect=new RectangleF(x,y,w,h);
        if (border) Paint.Outline(g,rect,r,C(color));
        else Paint.Fill(g,rect,r,C(color));
    }
    void Line(float x,float y,float x2,float y2,uint color,float size=1)
    {
        using (var p=new Pen(C(color),size))
        {
            p.StartCap=p.EndCap=LineCap.Round;
            g.DrawLine(p,x,y,x2,y2);
        }
    }
    void Dot(float x,float y,float r,uint color)
    {
        using (var b=new SolidBrush(C(color))) g.FillEllipse(b,x-r,y-r,r*2,r*2);
    }
    void Label(string text,float x,float cy,float size,uint color,bool bold=false,int align=0)
    {
        Font f;
        float key=bold?-size:size;
        if (!Fonts.TryGetValue(key,out f))
            Fonts[key]=f=new Font(bold?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel);
        using (var sf=StringFormat.GenericTypographic)
        using (var b=new SolidBrush(C(color)))
        {
            sf.FormatFlags |= StringFormatFlags.NoWrap|StringFormatFlags.NoClip;
            sf.Alignment=(StringAlignment)align;
            sf.LineAlignment=StringAlignment.Center;
            g.DrawString(text,f,b,new PointF(x,cy),sf);
        }
    }
    public void Pill(Sample s,int[] parts,float w,float h,bool bar,bool light,bool glass,bool hover)
    {
        if (!bar)
        {
            Box(.5f,.5f,w-1,h-1,(h-1)/2,hover?0xff303136:glass?0xa215161a:0xff1d1d1f);
            if (glass) Box(.5f,.5f,w-1,h-1,(h-1)/2,0x25ffffff,true);
        }
        else Box(0,0,w,h,4,hover?0x22ffffffu:0x01010101u);
        float pitch=(w-(bar?4:16))/parts.Length;
        bool shortBar=h<32;
        for(int k=0;k<parts.Length;k++)
        {
            int i=parts[k];
            float x=w*.5f+(k-(parts.Length-1)/2f)*pitch;
            Label(Names[i],x,h*.5f-(shortBar?5.6f:8.1f),shortBar?8.6f:10.1f,light?Dark[i]:Colors[i],true,1);
            Label(s.Percent(i),x,h*.5f+(shortBar?5f:6.2f),shortBar?11f:pitch<38?12f:13.8f,light?0xff15151a:Ink,true,1);
            if(k<parts.Length-1 && pitch>39) Line(x+pitch/2,h*.28f,x+pitch/2,h*.72f,light?0x30000000u:0x25ffffffu,.8f);
        }
    }
    void Trace(List<PointF> points,uint color,float top)
    {
        if(points.Count>1)
        {
            using (var p=new Pen(C(color),1.65f))
            {
                p.LineJoin=LineJoin.Round; g.DrawLines(p,points.ToArray());
            }
            points.Add(new PointF(points[points.Count-1].X,top+36));
            points.Add(new PointF(points[0].X,top+36));
            using (var b=new LinearGradientBrush(new PointF(126,top),new PointF(126,top+37),
                C((color&0xffffff)|0x46000000),C((color&0xffffff)|0x08000000))) g.FillPolygon(b,points.ToArray());
        }
        points.Clear();
    }
    void Chart(Metrics m,int index,float top)
    {
        for(int j=0;j<3;j++) Line(126,top+j*18,320,top+j*18,0xff33353b,.7f);
        uint color=Colors[index];
        var points=new List<PointF>(68);
        long prev=0;
        foreach(var s in m.History)
        {
            if(s.Readings[index]<0 || s.Time-prev>6500) Trace(points,color,top);
            if(s.Readings[index]>=0) points.Add(new PointF(320-(m.Current.Time-s.Time)*194f/60000,top+36-(float)s.Readings[index]*.36f));
            prev=s.Time;
        }
        if(points.Count>0)
        {
            PointF last=points[points.Count-1];
            Trace(points,color,top);
            Dot(last.X,last.Y,4.5f,(color&0xffffff)|0x36000000);
            Dot(last.X,last.Y,2.45f,color);
        }
        else Label("No reading",320,top+18,11,Soft,false,2);
    }
    public void Panel(Metrics m,int hovered,int focus,bool cleaning,string message,AutoBoost auto)
    {
        var s=m.Current;
        Box(.5f,.5f,Width-1,Height-1,18,0xff1b1c20);
        Box(.5f,.5f,Width-1,Height-1,18,0xff424349,true);
        Box(201,367,122,36,10,0xff292b31);
        for(int i=1;i<Buttons.Length;i++)
        {
            Rectangle b=Buttons[i];
            if(hovered==i && i!=3) Box(b.X,b.Y,b.Width,b.Height,8,0xff303238);
            if(focus==i) Box(b.X-2,b.Y-2,b.Width+4,b.Height+4,10,Ink,true);
        }
        Line(20,29,25,29,Mint,2); Line(25,29,29,20,Mint,2); Line(29,20,34,36,Mint,2);
        Line(34,36,38,26,Mint,2); Line(38,26,43,26,Mint,2);
        Label("Performance",53,27,17,Ink,true);
        for(int k=-1;k<=1;k++) Dot(270+k*5,28,1.35f,Soft);
        Line(303,23,313,33,Soft,1.5f); Line(303,33,313,23,Soft,1.5f);
        Label("Live usage",20,64,11.5f,Soft,true);
        Label("Last 60 seconds",322,64,11.5f,Soft,false,2);
        for(int i=0;i<3;i++)
        {
            int y=90+i*54;
            string name=Names[i];
            if(i==2 && s.Engine.Length>0 && s.Engine.Length<=8) name+="  \u00b7  "+s.Engine;
            Label(name,20,y,11.5f,Colors[i],true);
            Label(s.Percent(i),20,y+21,21,Ink,true);
            Chart(m,i,y-2);
        }
        Line(20,243,322,243,0xff36383e);
        Label("Memory",20,264,14,Ink,true);
        Label(s.Total>0?String.Format("{0:F1} of {1:F1} GB used",s.Total-s.Available,s.Total):"Unavailable",322,264,12,Soft,false,2);
        Label(s.Total>0?s.Available.ToString("F2")+" GB available":"\u2014",20,294,13.4f,Ink,true);
        Label(s.Cache>=0?Math.Round(s.Cache)+" MB file cache":"File cache unavailable",20,313,12,Soft);
        Box(192,286,130,36,9,cleaning?0xff859995:hovered==3?0xff93f1d6:Mint);
        Label(cleaning?"Working\u2026":"Boost RAM",257,303,13.4f,0xff0c2720,true,1);
        Label(message==null?"Trims idle background apps. Keeps them open.":message,20,336,11.4f,message==null?Soft:Mint);
        Line(20,354,322,354,0xff36383e);
        Label("Auto Boost",20,374,13.5f,Ink,true);
        Box(106,365,34,19,9.5f,auto.Enabled?Mint:0xff555861);
        Dot(auto.Enabled?130.5f:115.5f,374.5f,6.6f,auto.Enabled?0xff112d26:Ink);
        Label(auto.Enabled?"On":"Off",148,374,11.5f,auto.Enabled?Mint:Soft,true);
        Label("RAM usage threshold",20,394,11.5f,Soft);
        uint minus=auto.Threshold>AutoBoost.Minimum?Ink:0xff696b75;
        uint plus=auto.Threshold<AutoBoost.Maximum?Ink:0xff696b75;
        Line(214,385,224,385,minus,1.5f);
        Label(auto.Threshold+"%",262,384,14,Ink,true,1);
        Line(300,385,310,385,plus,1.5f); Line(305,380,305,390,plus,1.5f);
        Line(20,414,322,414,0xff36383e);
        Label("Open Task Manager",21,435,13,Ink,true);
        Line(303,440,313,430,Soft,1.5f); Line(305,430,313,430,Soft,1.5f); Line(313,430,313,438,Soft,1.5f);
    }
}


