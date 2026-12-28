// Taskbar settings shared by the pills. A missing value always means the default.
using System;
using System.Collections.Generic;
using System.Drawing;

sealed class BarStyle
{
    public static readonly BarStyle Default = new BarStyle();
    static readonly float[] Sizes = { 11, BarRows.Letters, 13.5f, 15 };
    public string Back = "clear";
    public int Size = 1, Letters = -1; // old dock files had their own default weight
    public int Contrast, Outline; // of the letters and numbers, 0 to 100: see BarText
    public Color Colour = Color.Empty;

    // the same letters on a dark card, where the pills of a shared place are shown together
    public BarStyle OnCard()
    {
        var copy = (BarStyle)MemberwiseClone();
        copy.Colour = Color.Empty;
        copy.Back = "clear";
        return copy;
    }

    public int Weight { get { return Letters < 0 ? BarRows.Regular : Letters; } }
    public float Points { get { return Sizes[Size]; } }
    public Font Font(BarRows rows) { return rows.Font(Points, Weight); }
    public Color Second(Color ink) { return Back == "clear" ? ink : BarRows.Soft(ink); }
    public bool LightBar(bool windowsLight)
    {
        if (Back == "dark" || Back == "light") return Back == "light";
        return Colour.IsEmpty ? windowsLight : Colour.GetBrightness() <= 0.5f;
    }
    public Color Ink(bool windowsLight) { return Colour.IsEmpty ? BarInk.Text(LightBar(windowsLight)) : Colour; }

    public int Opacity(BarTone tone) // of the plate, in percent
    {
        return Back == "dark" ? 57 : Back == "light" ? 63 : Back == "auto" ? tone.Need(!LightBar(tone.Light)) : 0;
    }
    public void Plate(Graphics g, float width, float height, float radius, BarTone tone)
    {
        BarLook.Plate(g, width, height, radius, !LightBar(tone.Light), Opacity(tone));
    }

    public bool Read(string line)
    {
        int at = line.IndexOf('=');
        if (at <= 0) return false;
        string value = line.Substring(at + 1).Trim();
        int n;
        bool number = int.TryParse(value, out n);
        switch (line.Substring(0, at).Trim().ToLowerInvariant())
        {
            case "back":
                Back = value == "auto" || value == "dark" || value == "light" ? value : "clear";
                break;
            case "contrast": Contrast = number ? Math.Max(0, Math.Min(n, 100)) : 0; break;
            case "outline": Outline = number ? Math.Max(0, Math.Min(n, 100)) : 0; break;
            case "size": Size = number && n >= 0 && n < Sizes.Length ? n : 1; break;
            case "letters": Letters = number && n >= 0 && n <= BarRows.Bold ? n : -1; break;
            case "colour":
                Colour = number && n >= 0 && n <= 0xFFFFFF ? Color.FromArgb(n | unchecked((int)0xFF000000)) : Color.Empty;
                break;
            default: return false;
        }
        return true;
    }

    public void Write(List<string> lines)
    {
        lines.Add("back=" + Back);
        lines.Add("contrast=" + Contrast);
        lines.Add("outline=" + Outline);
        lines.Add("size=" + Size);
        if (Letters >= 0) lines.Add("letters=" + Letters);
        if (!Colour.IsEmpty) lines.Add("colour=" + (Colour.ToArgb() & 0xFFFFFF));
    }
}
