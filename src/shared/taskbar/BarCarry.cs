// Taking one pill out of a shared place: by its second press on the bar, by holding it, by its row on the card, or by a line of
// a menu. And the frame that shows where a pill in the hand will lie.
//
// Nothing is decided before the button is let go. Until then the pill only says "I am in the hand" on its window, and the
// others lie as if it were not there. So a drag that is given up, or a program that ends in the middle of it, changes nothing.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

sealed partial class BarPlace
{
    const int ChosenFor = 3000;  // milliseconds: a pill that was clicked can be carried off by the next press for so long after the pointer has left
    const int Follows = 15;      // how often a pill in the hand looks after itself when the mouse was taken away from it

    internal static Func<bool> Escaped = delegate { return (BarApi.GetAsyncKeyState(0x1B) & 0x8001) != 0; }; // down now, or since the last look
    [DllImport("user32.dll")] static extern IntPtr GetCapture();

    int chosenUntil;     // 0: not clicked
    bool second;         // this press is the one after a click
    bool apart;          // it was taken from its stack, and not put down yet
    bool rowDown, row;   // the button went down on its row of the card; and now the row is carried
    bool onButton;       // the pointer is on the button of the row
    BarApi.Spot rowPress, rowGrip;
    BarPart landing;     // the frame where it will lie
    Rectangle landingAt;
    IntPtr following;
    BarApi.TimerProc follow;

    public bool CanTakeOut { get; private set; } // there is room for it beside its stack

    // ---- a click, and the press after it ----

    void Pressed()
    {
        second = Sharing > 1 && chosenUntil != 0 && Now - chosenUntil < 0;
        Choose();
    }

    void Choose() { chosenUntil = Sharing > 1 ? Now + ChosenFor | 1 : 0; }

    void KeepChosen()
    {
        if (chosenUntil == 0) return;
        if (Pointed) Choose();
        else if (Now - chosenUntil >= 0) chosenUntil = 0;
    }

    // ---- taking it ----

    bool TakeApart()
    {
        if (apart || window == IntPtr.Zero || map == null || Sharing < 2 || !CanDrag) return false;
        apart = true;
        chosenUntil = 0;
        BarApi.Write(window, BarMap.HandMark, 1);
        CloseFaces(true);
        if (dots != null) dots.Hide();
        TellOthers(lookMessage);
        var now = Again(map); // the others take their places without it, so that it can also be put back onto them
        if (now != null) { BarArrange.All(now.Pills, now.Facts); map = now; }
        Sharing = 1;
        return true;
    }

    // Everything is as it was before it was taken.
    void PutBack()
    {
        apart = false;
        BarApi.RemoveProp(window, BarMap.HandMark);
        TellOthers(lookMessage);
    }

    // Lets go of it at this place on the bar. False when it would find no place of its own there: then it goes back.
    bool PutDown(int at)
    {
        apart = false;
        BarApi.RemoveProp(window, BarMap.HandMark);
        int stack = Stack, turn = Turn;
        if (armed && aimed != null)
        {
            Stack = Turn = 0;
            Tell();
            if (Join(true)) { Dissolve(stack); return true; }
            Stack = stack;
            Turn = turn;
            Tell();
        }
        LetAim();
        var now = Again(map);
        var me = now == null ? null : now.Find(window);
        if (me == null || !Alone(now.Pills, me, at, now.Facts, Snap)) { PutBack(); return false; }
        map = now;
        Stack = Turn = 0;
        Settled(me);
        Dissolve(stack);
        return true;
    }

    int Snap { get { return (int)Math.Round(8 * map.Scale); } }

    // Works out a drop of a pill that leaves its stack. True when it gets a place of its own and no other loses one.
    static bool Alone(List<BarPill> pills, BarPill me, int at, BarFacts facts, int snap)
    {
        var others = pills.FindAll(delegate(BarPill p) { return p != me; });
        BarArrange.All(others, facts);
        int before = Places(others);
        me.Stack = me.Turn = 0;
        BarArrange.Drop(pills, me, at, facts, snap, true);
        return me.Sharing == 1 && !me.NoRoom && Places(pills) == before + 1;
    }

    static int Places(List<BarPill> pills)
    {
        int n = 0;
        foreach (var p in pills) if (!p.NoRoom && !p.Behind) n++;
        return n;
    }

    // one that is left alone is no stack
    void Dissolve(int key)
    {
        if (key == 0) return;
        var left = map.Pills.FindAll(delegate(BarPill p) { return p.Window != window && BarApi.Read(p.Window, BarMap.StackMark, 0) == key; });
        if (left.Count == 1 && Stack != key) Give(left[0], 0, 0);
    }

    // the pill as the others see it, for working something out
    BarPill Mine()
    {
        return new BarPill { Window = window, Name = BarApi.TitleOf(window), Width = width, Home = BarApi.Read(window, BarMap.HomeMark, 0),
            Auto = Home < 0, Locked = Locked, AtStart = OnDock ? DockStart : TaskbarStart, Stack = Stack, Turn = Turn };
    }

    static List<BarPill> Copy(List<BarPill> pills)
    {
        return pills.ConvertAll(delegate(BarPill p)
        {
            return new BarPill { Window = p.Window, Name = p.Name, Width = p.Width, Home = p.Home, Auto = p.Auto, Locked = p.Locked, AtStart = p.AtStart,
                Stack = p.Stack, Turn = p.Turn, News = p.News };
        });
    }

    int Beside { get { return area.X + area.Width + map.Facts.Gap; } } // right after the place it shares

    bool FitsBeside()
    {
        var pills = Copy(map.Pills);
        var me = pills.Find(delegate(BarPill p) { return p.Window == window; });
        return me != null && Alone(pills, me, Beside, map.Facts, Snap);
    }

    // "Move to taskbar": without the mouse. It gets the place beside its stack. False when there is no room.
    public bool TakeOut()
    {
        if (window == IntPtr.Zero || map == null || Sharing < 2 || Held || row) return false;
        int at = Beside;
        CloseFaces(true);
        bool done = PutDown(at);
        Look();
        return done;
    }

    // ---- the hub's window asks for another place ----

    const int Before = 1, After = 2, Onto = 3, WithAll = 4; // as in src/hub/core/OnBar.cs

    // Beside another pill or onto it, alone or with all of its stack. False, and nothing has changed, when that cannot be.
    public bool Put(IntPtr other, int how)
    {
        if (window == IntPtr.Zero || map == null || Held || row || other == window || !CanDrag) return false;
        bool alone = Sharing > 1 && (how & WithAll) == 0;
        how &= 3;
        var now = Again(map);
        if (now == null) return false;
        BarArrange.All(now.Pills, now.Facts);
        BarPill me = now.Find(window), to = now.Find(other);
        if (me == null || to == null || to.NoRoom) return false;
        bool mate = me.Sharing > 1 && !me.NoRoom && to.PlaceX == me.PlaceX;
        if (how == Onto)
        {
            if (mate || now.Facts.Dots <= 0) return false;
            CloseFaces(true);
            aimed = to;
            armed = true;
            bool joined = alone ? PutDown(X) : Join(Sharing < 2);
            Look();
            return joined;
        }
        if (mate && !alone) return false;
        if (alone) // the others lie as if it were gone already
        {
            now.Pills.Remove(me);
            BarArrange.All(now.Pills, now.Facts);
        }
        int wide = alone ? width : me.PlaceWidth, at = Next(now, to, how, wide, alone || me.NoRoom ? int.MinValue : me.PlaceX);
        if (alone) now.Pills.Add(me);
        if (alone ? !Alone(now.Pills, me, at, now.Facts, Snap) : !Moves(now, me, at + (me.Sharing > 1 ? wide - now.Facts.Dots - width : 0))) return false;
        if (how == Before ? me.PlaceX >= to.PlaceX : me.PlaceX <= to.PlaceX) return false; // no room on that side
        CloseFaces(true);
        if (alone) { if (!PutDown(at)) return false; }
        else { map = now; Settled(me); }
        Look();
        return true;
    }

    bool Moves(BarMap now, BarPill me, int at)
    {
        BarArrange.Drop(now.Pills, me, at, now.Facts, Snap);
        return !me.NoRoom;
    }

    // Right beside this one, and never past the middle of the one that comes after it, or it would land behind that.
    static int Next(BarMap now, BarPill to, int how, int wide, int mine)
    {
        int at = how == Before ? to.PlaceX - now.Facts.Gap - wide : to.PlaceX + to.PlaceWidth + now.Facts.Gap;
        foreach (var p in now.Pills)
        {
            if (p.NoRoom || p.Behind || p.PlaceX == to.PlaceX || p.PlaceX == mine) continue;
            int middle = p.PlaceX * 2 + p.PlaceWidth;
            if (how == Before && p.PlaceX < to.PlaceX) at = Math.Max(at, (middle - wide) / 2 + 1);
            if (how == After && p.PlaceX > to.PlaceX) at = Math.Min(at, (middle - wide) / 2);
        }
        return at;
    }

    // ---- its row of the card in the hand ----

    void RowPressed()
    {
        rowDown = true;
        rowPress = Pointer();
        rowGrip = new BarApi.Spot { X = rowPress.X - faceX, Y = rowPress.Y - faceY };
        Escaped();
    }

    // the pointer has moved on the row, or with it
    void RowMoved()
    {
        var at = Pointer();
        if (!rowDown)
        {
            bool on = OnButton(at);
            if (on != onButton) { onButton = on; DrawFace(); }
            return;
        }
        if (Escaped()) { Cancel(); return; }
        if (!row)
        {
            int shake = (int)Math.Round(4 * map.Scale);
            if (Math.Abs(at.X - rowPress.X) < shake && Math.Abs(at.Y - rowPress.Y) < shake || !CanDrag) return;
            row = true; // first, so that the card leaves this row when it closes
            byHand = ButtonIsDown();
            if (!TakeApart()) { row = rowDown = false; return; }
            onButton = false;
            DrawFace();
            Look(); // the pill itself hides, the row stands for it
            Beat(true);
            Leash(true);
        }
        faceX = at.X - rowGrip.X;
        faceY = at.Y - rowGrip.Y;
        if (face != null) face.MoveTo(faceX, faceY);
        X = Math.Max(map.Bar.Left, Math.Min(at.X - width / 2, map.Bar.Right - width));
        ShowWhere();
    }

    // true when it was carried: then it was no click
    bool RowReleased()
    {
        bool was = row;
        rowDown = row = false;
        if (!was) return false;
        HideLanding();
        Leash(false);
        if (OverBar()) PutDown(X); else { LetAim(); PutBack(); }
        DropFaces();
        Look();
        return true;
    }

    Rectangle Button { get { int side = (int)(26 * map.Scale), high = area.Height + (int)(6 * map.Scale); return new Rectangle(FaceWidth - side - (int)(3 * map.Scale), (high - side) / 2, side, side); } }

    // the widest of them, room at both ends, and the button that takes it out
    int FaceWidth
    {
        get
        {
            int widest = width;
            foreach (var p in map.Pills) if (p.PlaceX == area.X && p.Sharing > 1) widest = Math.Max(widest, p.Width);
            return widest + (int)(12 * map.Scale) + ButtonRoom;
        }
    }
    int ButtonRoom { get { return (int)(30 * map.Scale); } }

    bool OnButton(BarApi.Spot at) { return face != null && map != null && !row && Button.Contains(at.X - faceX, at.Y - faceY); }

    void RowClicked()
    {
        if (OnButton(Pointer())) { if (CanTakeOut) TakeOut(); return; }
        Chosen();
    }

    // an arrow down to a line: onto the taskbar
    void DrawButton(Graphics g, Size size)
    {
        var box = Button;
        Color ink = faceLight ? Color.FromArgb(17, 18, 22) : Color.White;
        int strong = !CanTakeOut ? 70 : onButton ? 255 : 150;
        if (onButton && CanTakeOut)
            using (var path = Round(box, 5 * map.Scale))
            using (var back = new SolidBrush(Color.FromArgb(40, ink))) g.FillPath(back, path);
        float m = box.X + box.Width / 2f, top = box.Y + box.Height * 0.26f, end = box.Y + box.Height * 0.60f, line = box.Y + box.Height * 0.75f, w = box.Width * 0.17f;
        using (var pen = new Pen(Color.FromArgb(strong, ink), Math.Max(1.4f, 1.4f * map.Scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLine(pen, m, top, m, end);
            g.DrawLines(pen, new[] { new PointF(m - w, end - w), new PointF(m, end), new PointF(m + w, end - w) });
            g.DrawLine(pen, m - w * 1.7f, line, m + w * 1.7f, line);
        }
    }

    // the name of the button, in place of the pill while it is pointed at
    void DrawButtonName(Graphics g, Size size)
    {
        using (var font = new Font("Segoe UI", 12 * map.Scale, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(faceLight ? Color.FromArgb(17, 18, 22) : Color.White))
        using (var format = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(CanTakeOut ? MoveWords : NoRoomWords, font, ink, new RectangleF(0, 0, size.Width - ButtonRoom - 4 * map.Scale, size.Height), format);
        }
    }

    public const string /* as in PillLines */ MoveWords = "Move to taskbar", NoRoomWords = "No room on the taskbar";

    // ---- where it will lie ----

    // A pill that leaves its stack has to be let go on the bar. The hand may stray a little while it carries one along the bar;
    // the card lies close above it, so a row has to be brought right onto it.
    bool OverBar()
    {
        var bar = map.Bar;
        bar.Inflate(0, row || Held == false ? (int)(4 * map.Scale) : bar.Height);
        var at = Pointer();
        return bar.Contains(at.X, at.Y);
    }

    void ShowWhere()
    {
        if (map.Facts.Dots <= 0) return; // the dock keeps its look
        if (apart && !OverBar()) { LetAim(); HideLanding(); return; }
        Aim();
        Rectangle lies;
        if (aimed != null && armed || !WouldLie(out lies)) HideLanding();
        else ShowLanding(lies);
    }

    // what a drop here would lead to, worked out on copies
    bool WouldLie(out Rectangle lies)
    {
        lies = Rectangle.Empty;
        var pills = Copy(map.Pills);
        pills.RemoveAll(delegate(BarPill p) { return p.Window == window; });
        var me = Mine();
        pills.Add(me);
        if (!apart) BarArrange.Drop(pills, me, X, map.Facts, Snap);
        else if (!Alone(pills, me, X, map.Facts, Snap)) return false;
        if (me.NoRoom) return false;
        lies = new Rectangle(me.PlaceX, area.Y, me.PlaceWidth, area.Height);
        return true;
    }

    void ShowLanding(Rectangle at)
    {
        if (landing != null && landing.Visible && at == landingAt) return;
        landingAt = at;
        if (landing == null) landing = new BarPart();
        using (var picture = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float line = Math.Max(1.5f, 1.5f * map.Scale);
                using (var path = Round(new RectangleF(line / 2, line / 2, at.Width - line, at.Height - line), 6 * map.Scale))
                using (var fill = new SolidBrush(Color.FromArgb(46, 0x33, 0x8C, 0xED)))
                using (var pen = new Pen(Color.FromArgb(220, 0x33, 0x8C, 0xED), line))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
            }
            landing.Show(picture, at.Location, map.HoldsPills ? map.Tray : IntPtr.Zero, OwnerOn(map));
        }
        if (Held) BarApi.SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200); // the one in the hand stays on top
        else if (face != null) face.Raise();
    }

    void HideLanding()
    {
        if (landing == null) return;
        landing.Destroy();
        landing = null;
    }

    // ---- holding on ----

    // A window that comes up, such as the panel that the first click has opened, can take the mouse away from the pill. The
    // button is still down then, so the pill goes on following the pointer by itself.
    void Leash(bool on)
    {
        if (on == (following != IntPtr.Zero)) return;
        if (!on) { BarApi.KillTimer(IntPtr.Zero, following); following = IntPtr.Zero; return; }
        if (follow == null) follow = delegate { Follow(); };
        following = BarApi.SetTimer(IntPtr.Zero, IntPtr.Zero, Follows, follow);
    }

    void Follow()
    {
        if (!Held && !row || window == IntPtr.Zero) { Leash(false); return; }
        if (!byHand) return;
        if (Escaped()) { Cancel(); return; }
        if (GetCapture() != IntPtr.Zero) return; // this program has the mouse, so it is told of every movement
        if (!ButtonIsDown()) { if (row) RowReleased(); else if (LetGo != null) LetGo(); return; }
        if (row) { RowMoved(); return; }
        Rectangle box;
        var at = Pointer();
        if (BarApi.TryBox(window, out box) && at.X != box.X + grabX)
            BarApi.PostMessage(window, 0x200, new IntPtr(1), new IntPtr((at.Y - box.Y) << 16 | (at.X - box.X) & 0xFFFF));
    }

    // Stops a drag, and everything is as it was before.
    public void Cancel()
    {
        LetHold();
        bool was = Held || row;
        Held = lifted = row = rowDown = false;
        LetAim();
        HideLanding();
        Leash(false);
        if (apart) PutBack();
        if (!was) return;
        DropFaces();
        if (LetGo != null) LetGo(); // the pill forgets the press
        if (window != IntPtr.Zero) Look();
    }

    void LeaveHand()
    {
        if (apart) PutBack();
        row = rowDown = lifted = false;
        chosenUntil = 0;
        HideLanding();
        Leash(false);
    }
}
