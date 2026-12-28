// The lines that every pill has at the end of its right-click menu: the same signs, words and order everywhere.
// A pill puts its own lines first, then calls Place, then End.
using System;

static class PillLines
{
    // Where the pill lies. "canMove" is false on a taskbar at the side of the screen, and while the pill is on no bar.
    public static void Place(BarMenu menu, bool canMove, bool locked, bool isElsewhere, Action<bool> setLocked, Action reset)
    {
        menu.Separator();
        if (!canMove) return;
        menu.Add("\uE72E", "Lock position", locked ? "stays exactly here" : "drag the pill left or right", locked, delegate { setLocked(!locked); });
        if (isElsewhere && !locked) menu.Add("\uE72C", "Back to its usual place", null, reset);
    }

    // Only while it shares its place with others. "room": there is a free place for it beside them.
    public static void Stack(BarMenu menu, bool shares, bool room, bool news, Action<bool> setNews, Action takeOut)
    {
        if (!shares) return;
        menu.Add("\uEA8F", "Let news come forward", news ? "shows itself when it has something to say" : "only when you turn to it", news, delegate { setNews(!news); });
        menu.Add("\uE8A7", "Move to taskbar", room ? "or click it, then drag it out" : "no room on the taskbar now", takeOut);
    }

    // Only for a pill that runs alone. Else the hub starts it.
    public static void Start(BarMenu menu, bool starts, Action flip)
    {
        menu.Add("\uE7E8", "Start with Windows", starts ? "opens when you sign in" : "only when you open it", starts, flip);
    }

    // "page": where its settings are in the hub. "name": what closes, in the words the hub uses.
    public static void End(BarMenu menu, string page, string name, Action close)
    {
        menu.Separator();
        if (HubLink.HasSettings) menu.Add("\uE713", "Settings", "opens Pill Hub", delegate { HubLink.OpenSettings(page); });
        menu.Add("\uE8BB", "Close", name, close);
    }
}
