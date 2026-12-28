// The hover summary of the pill. Its right-click menu is src\shared\common\BarMenu.cs.
using System;
using System.Collections.Generic;
using System.Drawing;

class Tip : Layer
{
    string shown;
    bool visible;

    public Tip() { Create("NetSpeedPill summary", 0x08000000 | 0x20); } // never takes focus or clicks

    public bool Visible { get { return visible; } }

    // what else the card shows; it is only drawn again when this or the text is different
    protected virtual string Extra() { return ""; }

    public void Show(string text, Native.RECT pill)
    {
        string content = Extra() + "\n" + text;
        if (content != shown)
        {
            shown = content;
            Draw(text);
        }
        var at = Desk.Beside(pill, pill.Left + (pill.Right - pill.Left - Width) / 2, Width, Height, 10);
        X = at.X;
        Y = at.Y;
        Present();
        if (!visible) Native.ShowWindow(Handle, 8); // show without activating
        visible = true;
    }

    protected virtual void Draw(string text)
    {
        var font = Paint.Font(12);
        var lines = text.Replace("\r", "").Split('\n');
        var g = Surface(1, 1);
        float line = Paint.LineHeight(g, font), widest = 0;
        foreach (var s in lines) widest = Math.Max(widest, Paint.Width(g, s, font));
        g = Surface((int)Math.Ceiling(widest) + Paint.Px(20), (int)Math.Ceiling(line * lines.Length) + Paint.Px(14));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(8), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(8), Paint.Rule);
        for (int i = 0; i < lines.Length; i++) Paint.Text(g, lines[i], font, Paint.Ink, Paint.Px(10), Paint.Px(7) + i * line);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        Native.ShowWindow(Handle, 0);
    }
}

// The speed pill's card: the apps that use the internet most, over the totals.
class AppsTip : Tip
{
    const int Most = 4;
    static readonly Color Faded = Color.FromArgb(115, Paint.Ink); // for what goes up, as on the pill
    readonly Func<AppList> read;
    readonly List<AppUse> top = new List<AppUse>();
    string title, note;
    bool live;

    public AppsTip(Func<AppList> read) { this.read = read; }

    // decides what to show and tells it in words, so an unchanged card is not drawn again
    protected override string Extra()
    {
        var list = read();
        top.Clear();
        title = "Using the internet now";
        note = null;
        if (list == null) note = "Looking\u2026";
        else if (list.Offline) note = "This PC is offline";
        else if (list.Failed) note = "Windows did not say";
        else
        {
            // the busy ones first, then those that were online a moment ago, so the card does not shrink and grow
            foreach (var use in list.Apps) if (use.Speed >= AppsPanel.Quiet || use.Total >= 10 * 1024) top.Add(use);
            top.Sort(delegate(AppUse a, AppUse b)
            {
                int c = (Idle(b) ? 0 : b.Speed).CompareTo(Idle(a) ? 0 : a.Speed);
                return c != 0 ? c : b.Total.CompareTo(a.Total);
            });
            if (top.Count > Most) top.RemoveRange(Most, top.Count - Most);
            if (top.Count == 0) note = "All quiet: no app is using much";
            else if (!list.Live) title = "Used the internet in the last minute";
            else if (Idle(top[0])) title = "All quiet now. Used the internet lately:";
        }
        live = list != null && list.Live;
        string words = title + note;
        foreach (var use in top) words += "|" + use.App.Name + Figure(use);
        return words;
    }

    static bool Idle(AppUse use) { return use.Speed < AppsPanel.Quiet; }

    string Figure(AppUse use) { return !live ? Store.Size(use.Total) : Idle(use) ? "Idle" : Store.Speed(use.Speed); }

    // each line of the text is "name, tab, received, tab, sent", or just words
    protected override void Draw(string text)
    {
        var small = Paint.Font(11);
        var font = Paint.Font(12);
        var strong = Paint.Font("Segoe UI Semibold", 12);
        var lines = text.Replace("\r", "").Split('\n');
        var g = Surface(1, 1);
        float pad = Paint.Px(12), row = Paint.Px(26), icon = Paint.Px(18), line = Paint.LineHeight(g, font) + Paint.Px(2), head = Paint.LineHeight(g, small);
        int width = Paint.Px(272);
        float height = pad + head + Paint.Px(5) + row * Math.Max(1, top.Count) + Paint.Px(13) + line * lines.Length + pad - Paint.Px(3);
        g = Surface(width, (int)Math.Ceiling(height));
        var box = new RectangleF(0, 0, Width, Height);
        Paint.Fill(g, box, Paint.Px(12), Paint.Surface);
        Paint.Outline(g, box, Paint.Px(12), Paint.Rule);

        float right = width - pad, y = pad;
        Paint.Text(g, title, small, Paint.Muted, pad, y);
        y += head + Paint.Px(5);
        float middle = (row - Paint.LineHeight(g, font)) / 2;
        if (note != null) { Paint.Text(g, note, font, Paint.Ink, pad, y + middle); y += row; }
        foreach (var use in top)
        {
            string figure = Figure(use);
            bool idle = live && Idle(use);
            float wide = Paint.Width(g, figure, idle ? font : strong), left = pad + icon + Paint.Px(9);
            DrawIcon(g, use.App, new RectangleF(pad, y + (row - icon) / 2, icon, icon));
            Paint.Text(g, Fit(g, use.App.Name, font, right - wide - Paint.Px(10) - left), font, Paint.Ink, left, y + middle);
            Paint.Text(g, figure, idle ? font : strong, idle ? Paint.Muted : Paint.Ink, right - wide, y + middle);
            y += row;
        }

        using (var brush = new SolidBrush(Paint.Rule)) g.FillRectangle(brush, pad, y + Paint.Px(6), width - 2 * pad, 1);
        y += Paint.Px(13);
        float column = Paint.Px(82); // room for one amount with its arrow
        foreach (var words in lines)
        {
            var parts = words.Split('\t');
            Paint.Text(g, parts[0], parts.Length == 3 ? font : small, Paint.Muted, pad, y);
            if (parts.Length == 3)
                for (int i = 0; i < 2; i++)
                {
                    float x = right - (1 - i) * column - Paint.Width(g, parts[i + 1], font);
                    Paint.Text(g, parts[i + 1], font, Paint.Ink, x, y);
                    Paint.Text(g, i == 0 ? "\u2193" : "\u2191", strong, i == 0 ? Paint.Ink : Faded, x - Paint.Px(13), y);
                }
            y += line;
        }
    }

    static string Fit(Graphics g, string text, Font font, float room)
    {
        if (Paint.Width(g, text, font) <= room) return text;
        while (text.Length > 1 && Paint.Width(g, text + "\u2026", font) > room) text = text.Substring(0, text.Length - 1);
        return text.TrimEnd() + "\u2026";
    }

    static void DrawIcon(Graphics g, AppInfo app, RectangleF at)
    {
        if (app.Icon != null)
        {
            var before = g.InterpolationMode;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(app.Icon, at);
            g.InterpolationMode = before;
            return;
        }
        Paint.Fill(g, at, Paint.Px(5), Paint.Off);
        string sign = app.Glyph ?? app.Name.Substring(0, 1).ToUpperInvariant();
        var font = app.Glyph != null ? Paint.Font("Segoe MDL2 Assets", 9.5f) : Paint.Font("Segoe UI Semibold", 10.5f);
        Paint.Text(g, sign, font, Paint.Ink, at.Left + (at.Width - Paint.Width(g, sign, font)) / 2, at.Top + (at.Height - Paint.LineHeight(g, font)) / 2);
    }
}
