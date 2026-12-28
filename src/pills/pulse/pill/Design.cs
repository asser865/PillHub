// How the pill itself is drawn. The panel is in PanelLook.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

sealed class Design
{
    const uint Ink=0xfff5f6fa, Mint=0xff68dfbc;
    static readonly uint[] Colors={0xff78c5ff,Mint,0xffc3a3ff};
    static readonly string[] Names={"CPU","RAM","GPU"};
    static readonly Dictionary<float,Font> Fonts=new Dictionary<float,Font>();
    static readonly StringFormat[] Formats={Format(StringAlignment.Near),Format(StringAlignment.Center),Format(StringAlignment.Far)};
    // a copy: GenericTypographic itself is one for the whole program, and the menu writes with it too
    static StringFormat Format(StringAlignment align)
    {
        var f=(StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.NoWrap|StringFormatFlags.NoClip;
        f.Alignment=align;
        f.LineAlignment=StringAlignment.Center;
        return f;
    }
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
    void Label(string text,float x,float cy,float size,uint color,bool bold=false,int align=0)
    {
        Font f;
        float key=bold?-size:size;
        if (!Fonts.TryGetValue(key,out f))
            Fonts[key]=f=new Font(bold?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel);
        using (var b=new SolidBrush(C(color))) g.DrawString(text,f,b,new PointF(x,cy),Formats[align]);
    }
    static Color BarColour(int part,bool light) {return part==0?BarInk.Blue(light):part==1?BarInk.Green(light):BarInk.Purple(light);}

    // On the taskbar: a column for each reading, all equally wide, with its name over its value. Both stand in its middle, as
    // the two lines of the clock do, so there is always as much room on the left as on the right. The columns never move.
    public static int WideOnBar(int parts,BarRows rows,BarStyle style=null) {return 2*rows.Near+parts*Column(rows,style??BarStyle.Default)+(parts-1)*(2*Between(rows)+1);}
    static Font measured;
    static int column;
    static int Column(BarRows rows,BarStyle style)
    {
        var font=style.Font(rows);
        if(measured==font) return column;
        measured=font; column=BarRows.Wide("100%",font); // the longest there is
        foreach(string name in Names) column=Math.Max(column,BarRows.Wide(name,font));
        return column;
    }
    static int Between(BarRows rows) {return rows.Px(5);} // from a column to the line beside it
    public void PillOnBar(Sample s,int[] parts,BarRows rows,bool light,bool over,BarStyle style=null)
    {
        style=style??BarStyle.Default;
        g.ResetTransform();
        Paint.Fill(g,new RectangleF(0,0,WideOnBar(parts.Length,rows,style),rows.Height),rows.Px(6),C(over?0x22ffffffu:0x01010101u));
        Font font=style.Font(rows);
        Color ink=style.Ink(light);
        int wide=Column(rows,style),x=rows.Near;
        for(int k=0;k<parts.Length;k++)
        {
            int i=parts[k];
            string value=s.Percent(i);
            rows.Write(g,Names[i],font,BarColour(i,light),x+(wide-BarRows.Wide(Names[i],font))/2,rows.First,style);
            rows.Write(g,value,font,s.Readings[i]<0?style.Second(ink):ink,x+(wide-BarRows.Wide(value,font))/2,rows.Second,style);
            x+=wide+Between(rows);
            if(k==parts.Length-1) break;
            int top=rows.First-(int)Math.Round(font.Size*.72f);
            using(var b=new SolidBrush(Color.FromArgb(34,ink))) g.FillRectangle(b,x,top,1,rows.Second-top);
            x+=1+Between(rows);
        }
    }

    // on the dock of Rusty Files
    public void Pill(Sample s,int[] parts,float w,float h,bool light,bool glass,bool hover)
    {
        Box(.5f,.5f,w-1,h-1,(h-1)/2,hover?0xff303136:glass?0xa215161a:0xff1d1d1f);
        if (glass) Box(.5f,.5f,w-1,h-1,(h-1)/2,0x25ffffff,true);
        float pitch=(w-16)/parts.Length;
        for(int k=0;k<parts.Length;k++)
        {
            int i=parts[k];
            float x=w*.5f+(k-(parts.Length-1)/2f)*pitch;
            Label(Names[i],x,h*.5f-8.1f,10.1f,Colors[i],true,1);
            Label(s.Percent(i),x,h*.5f+6.2f,pitch<38?12f:13.8f,light?0xff15151a:Ink,true,1);
            if(k<parts.Length-1 && pitch>39) Line(x+pitch/2,h*.28f,x+pitch/2,h*.72f,light?0x30000000u:0x25ffffffu,.8f);
        }
    }
}
