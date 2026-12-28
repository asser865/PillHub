// Pills that share one place (a stack): the dots beside the one that is seen, turning through them, news that comes forward,
// putting a pill onto another by hand, and the card of all of them. Who shares a place and which one is seen is worked out in
// BarArrange, by every pill for itself from what the pills write on their windows.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

sealed partial class BarPlace
{
    const int Tick = 250;          // milliseconds: how often a shared place is looked after
    internal static int NewsFor = 10000; // news stays in front at least this long; the tests shorten it
    const int NewsWaits = 60000;   // and is dropped when it could not come forward for this long
    const int Held500 = 500;       // a pill held this long over another joins it

    static readonly uint stackMessage = BarApi.RegisterWindowMessage("PillHub.Stack"), faceMessage = BarApi.RegisterWindowMessage("PillHub.Face"),
        lightFaceMessage = BarApi.RegisterWindowMessage("PillHub.LightFace"), noFaceMessage = BarApi.RegisterWindowMessage("PillHub.NoFace");

    public int Stack;              // kept with its place: with whom the user put it together; 0: with none
    public int Turn;               // and which of them was in front
    public bool Quiet;             // it does not come forward by itself
    public Func<bool> Open = OwnWindowInFront;            // one of its panels or its menu is open
    public Func<bool, Bitmap> Face; // the pill as it looks on the card, dark letters on a light one: a new picture, which the caller lets go
    public Func<bool> LightBar = delegate { return false; }; // the taskbar is light behind it, so the card is too

    public int Sharing { get; private set; } // how many lie at its place
    public bool Behind { get; private set; } // another one of them is seen

    Rectangle area;                // the whole shared place on the screen
    int dot;
    bool locked;                   // one at this place is locked, so the whole place is
    IntPtr ticking;
    BarApi.TimerProc tick;
    BarPart dots, outline, card, face;
    Rectangle cardArea;
    int newsAsked, newsUntil, pointedFor, awayFor, ticks, faceX, faceY;
    Rectangle dotsAt;              // what the dots show, or nothing is done again
    int dotsFor, dotsOn;
    bool dotsLight;
    BarPill aimed;                 // the pill under the one in the hand
    int aimedAt;
    bool armed, openMarked, faceLight, faceBehind;

    // a window of this program has the keyboard: the usual sign that a panel is open
    public static bool OwnWindowInFront()
    {
        IntPtr front = BarApi.GetForegroundWindow();
        return front != IntPtr.Zero && IsOwn(front);
    }

    internal static bool IsOwn(IntPtr window)
    {
        uint process;
        BarApi.GetWindowThreadProcessId(window, out process);
        return process == OwnProcess;
    }

    static readonly uint OwnProcess = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

    // ---- after each look ----

    void Shared(BarPill me)
    {
        Sharing = me.Sharing;
        Behind = me.Behind;
        dot = me.Dot;
        int high = BarMap.HeightOn(map.Bar.Height, map.Scale);
        area = new Rectangle(me.PlaceX, map.Bar.Top + (map.Bar.Height - high) / 2, me.PlaceWidth, high);
        locked = Sharing > 1 && map.Pills.Exists(delegate(BarPill p) { return p.PlaceX == me.PlaceX && p.Sharing > 1 && p.Fixed; });

        if (Sharing > 1 && !Behind && !me.NoRoom && !Held && (map.HoldsPills || !BarFilm.InFront())) ShowDots();
        else if (dots != null)
        {
            if (Sharing > 1) dots.Hide();
            else { dots.Destroy(); dots = null; }
        }
        CanTakeOut = Sharing > 1 && !OnDock && FitsBeside();
        int shares = Sharing < 2 ? 0 : CanTakeOut ? 2 : 1;
        if (shares != BarApi.Read(window, BarMap.SharesMark, 0))
            if (shares != 0) BarApi.Write(window, BarMap.SharesMark, shares); else BarApi.RemoveProp(window, BarMap.SharesMark);
        if (shares != 0)
        {
            if (BarApi.Read(window, BarMap.PlaceMark, int.MinValue) != me.PlaceX) BarApi.Write(window, BarMap.PlaceMark, me.PlaceX);
            if (BarApi.Read(window, BarMap.FrontMark, -1) != (Behind ? 0 : 1)) BarApi.Write(window, BarMap.FrontMark, Behind ? 0 : 1);
        }
        if (Sharing < 2) { CloseFaces(); if (newsUntil != 0) EndNews(false); }
        else if (face != null && Behind != faceBehind) DrawFace(); // which one is marked on the card
        Beat(Sharing > 1 || newsAsked != 0);
    }

    void Beat(bool on)
    {
        if (on == (ticking != IntPtr.Zero)) return;
        if (!on) { BarApi.KillTimer(IntPtr.Zero, ticking); ticking = IntPtr.Zero; return; }
        if (tick == null) tick = delegate { Beating(); };
        ticking = BarApi.SetTimer(IntPtr.Zero, IntPtr.Zero, Tick, tick);
    }

    static int Now { get { return Environment.TickCount; } }

    void Beating()
    {
        if (window == IntPtr.Zero || map == null) { Beat(false); return; }
        if (Held && byHand && LetGo != null && !ButtonIsDown()) { LetGo(); return; }
        if (row && byHand && !ButtonIsDown()) { RowReleased(); return; }
        if ((Held || row) && Escaped()) { Cancel(); return; }
        KeepChosen();
        bool open = Open();
        if (open != openMarked)
        {
            openMarked = open;
            if (open) BarApi.Write(window, BarMap.OpenMark, 1); else BarApi.RemoveProp(window, BarMap.OpenMark);
        }
        if (newsAsked != 0) ComeForward();
        if (newsUntil != 0 && Now - newsUntil >= 0 && !Pointed && !AnyOpen()) EndNews(true);
        if (armed || aimed == null) { }
        else if ((Held || row) && Now - aimedAt >= Held500) { HideLanding(); Arm(); }
        if (face != null && !row && card == null && !map.Pills.Exists(delegate(BarPill p) { return BarApi.Read(p.Window, BarMap.CardMark, 0) != 0; }))
            DropFaces(); // the pill that showed the card has gone
        if (face != null && ++ticks % 4 == 0) DrawFace(); // all of them stay up to date
        if (!Behind && Sharing > 1)
        {
            // on Windows 11 a pill hides for a full-screen app, and its dots with it
            if (!BarApi.IsWindowVisible(window)) { CloseFaces(); if (dots != null) dots.Hide(); }
            else
            {
                if (!Held && !NoRoom)
                {
                    if (!map.HoldsPills && !open && Covered(window, map.Tray)) Raise(window);
                    ShowDots();
                }
                LookAtPointer();
            }
        }
        else if (card != null && Sharing > 1) LookAtPointer(); // another one was chosen on it: it stays while the pointer does
        if (Sharing < 2 && newsAsked == 0 && !Held && !row) Beat(false); // one alone may be in the hand
    }

    bool Pointed
    {
        get
        {
            var at = Pointer();
            return area.Contains(at.X, at.Y);
        }
    }

    bool AnyOpen()
    {
        if (Open()) return true;
        foreach (var p in map.Pills)
            if (p.Window != window && p.PlaceX == area.X && p.Sharing > 1 && BarApi.Read(p.Window, BarMap.OpenMark, 0) != 0) return true;
        return false;
    }

    // those at this place as it is now, in the order of their dots
    List<BarPill> Members(out BarPill me)
    {
        var now = Again(map) ?? map;
        now.Pills.RemoveAll(delegate(BarPill p) { return p.Window == window; });
        var mine = new BarPill { Window = window, Name = BarApi.TitleOf(window), Width = width, Home = BarApi.Read(window, BarMap.HomeMark, 0),
            Auto = Home < 0, Locked = Locked, AtStart = OnDock ? DockStart : TaskbarStart, Stack = Stack, Turn = Turn, News = BarApi.Read(window, BarMap.NewsMark, 0) };
        now.Pills.Add(mine);
        BarArrange.All(now.Pills, now.Facts);
        me = mine;
        var members = now.Pills.FindAll(delegate(BarPill p) { return p.PlaceX == mine.PlaceX && p.NoRoom == mine.NoRoom; });
        members.Sort(BarArrange.ByName);
        return members;
    }

    // ---- turning through them ----

    public void Flip(int step)
    {
        if (window == IntPtr.Zero || map == null || Sharing < 2) return;
        BarPill me;
        var members = Members(out me);
        if (members.Count < 2) return;
        int front = members.FindIndex(delegate(BarPill p) { return !p.Behind; });
        Bring(members, members[((front + step) % members.Count + members.Count) % members.Count]);
    }

    const int WheelRests = 400; // milliseconds: however fast the wheel spins, one pill at a time

    // The next one is another program, so the time of the last turn is written on all of them.
    void Wheeled(int step)
    {
        if (window == IntPtr.Zero || map == null) return;
        int last = BarApi.Read(window, BarMap.WheelMark, 0), now = (Now & 0x3FFFFF) + 1;
        if (last != 0 && ((now - last) & 0x3FFFFF) < WheelRests) return;
        foreach (var p in map.Pills) if (p.PlaceX == area.X && p.Sharing > 1) BarApi.Write(p.Window, BarMap.WheelMark, now);
        BarApi.Write(window, BarMap.WheelMark, now);
        Flip(step);
    }

    // this one is seen now, and stays in front
    void Bring(List<BarPill> members, BarPill next)
    {
        int top = 0;
        foreach (var p in members)
        {
            top = Math.Max(top, p.Turn);
            BarApi.RemoveProp(p.Window, BarMap.NewsMark); // the user has chosen
        }
        newsUntil = newsAsked = 0;
        Give(next, next.Stack, top + 1);
        foreach (var p in members)
            if (p.Window != window) BarApi.PostMessage(p.Window, lookMessage, IntPtr.Zero, IntPtr.Zero);
        Look();
    }

    // tells a pill with whom it is and how far in front, at once for everybody and then to itself, to be kept
    void Give(BarPill p, int stack, int turn)
    {
        p.Stack = stack;
        p.Turn = turn;
        BarApi.Write(p.Window, BarMap.StackMark, stack);
        BarApi.Write(p.Window, BarMap.TurnMark, turn);
        if (p.Window != window) { BarApi.PostMessage(p.Window, stackMessage, new IntPtr(stack), new IntPtr(turn)); return; }
        Stack = stack;
        Turn = turn;
        Changed();
    }

    // ---- news ----

    // It has something to say: a prayer is near, a limit is passed, something came from the phone. It comes to the front,
    // unless the pointer is on the place or a panel is open; then it waits.
    public void News()
    {
        if (window == IntPtr.Zero || Quiet) return;
        if (newsUntil != 0) { newsUntil = Now + NewsFor; return; } // it is in front for news already
        newsAsked = Now | 1;
        ComeForward();
        if (newsAsked != 0) Beat(true);
    }

    void ComeForward()
    {
        if (map == null || Sharing < 2 || Now - newsAsked > NewsWaits) { newsAsked = 0; return; }
        if (Pointed || AnyOpen()) return;
        newsAsked = 0;
        BarApi.Write(window, BarMap.NewsMark, (Now & 0x3FFFFF) + 1);
        newsUntil = Now + NewsFor;
        TellOthers(lookMessage);
        Look();
    }

    void EndNews(bool look)
    {
        newsUntil = 0;
        if (window == IntPtr.Zero) return;
        BarApi.RemoveProp(window, BarMap.NewsMark);
        if (!look) return;
        TellOthers(lookMessage);
        Look();
    }

    public void SetQuiet(bool quiet)
    {
        Quiet = quiet;
        if (quiet) { newsAsked = 0; if (newsUntil != 0) EndNews(true); }
        Changed();
    }

    // ---- held still, it comes out (BarCarry) ----

    internal static int HoldFor = 500; // milliseconds
    internal static Func<BarApi.Spot> Pointer = delegate { BarApi.Spot at; BarApi.GetCursorPos(out at); return at; };
    public Action Lifted; // what the pill does then: it is in the hand now
    IntPtr holding;
    BarApi.TimerProc heldLong;
    BarApi.Spot pressedOn;
    bool lifted; // and not moved yet

    // a press on a shared place: it waits to see whether the pill is held
    void Hold()
    {
        LetHold();
        if (Sharing < 2 || !CanDrag) return;
        pressedOn = Pointer();
        if (heldLong == null) heldLong = delegate { Lift(); };
        holding = BarApi.SetTimer(IntPtr.Zero, IntPtr.Zero, (uint)HoldFor, heldLong);
    }

    void LetHold()
    {
        if (holding != IntPtr.Zero) BarApi.KillTimer(IntPtr.Zero, holding);
        holding = IntPtr.Zero;
    }

    void Lift()
    {
        LetHold();
        if (Held || window == IntPtr.Zero || map == null || Sharing < 2 || !CanDrag || !ButtonIsDown()) return;
        var at = Pointer();
        int shake = (int)Math.Round(5 * map.Scale);
        if (Math.Abs(at.X - pressedOn.X) > shake || Math.Abs(at.Y - pressedOn.Y) > shake) return; // let go and gone elsewhere
        X = ShownX;
        Escaped(); // what was pressed before does not count
        if (!TakeApart()) return;
        byHand = lifted = Held = true;
        gliding = false;
        area = new Rectangle(X, area.Y, width, area.Height);
        Ring(new Rectangle(X - 2, area.Y, width + 4, area.Height), CardColour(LightBar())); // lifted: what lies under it is hidden
        Beat(true);
        Leash(true);
        if (Lifted != null) Lifted();
    }

    // Where the pill in the hand is over the middle of another, that one is aimed at; held there a moment it takes it.
    void Aim()
    {
        BarPill found = null;
        if (map.Facts.Dots > 0)
        {
            int centre = X + width / 2;
            foreach (var p in map.Pills)
                if (p.Window != window && !p.Behind && !p.NoRoom && !(Sharing > 1 && p.PlaceX == area.X && p.Sharing > 1)
                    && centre >= p.PlaceX + p.PlaceWidth / 4 && centre <= p.PlaceX + p.PlaceWidth * 3 / 4) found = p;
        }
        if ((found == null ? IntPtr.Zero : found.Window) == (aimed == null ? IntPtr.Zero : aimed.Window)) return;
        aimed = found;
        aimedAt = Now;
        armed = false;
        DropRing();
        if (found != null) Beat(true);
    }

    void Arm()
    {
        armed = true;
        int high = area.Height;
        Ring(new Rectangle(aimed.PlaceX - 2, map.Bar.Top + (map.Bar.Height - high) / 2, aimed.PlaceWidth + 4, high),
            LightBar() ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(90, 0, 0, 0)); // the one below steps back
    }

    // a blue ring around a place on the bar, under the pill in the hand
    void Ring(Rectangle at, Color fill)
    {
        if (outline == null) outline = new BarPart();
        using (var picture = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float ring = Math.Max(2, 2 * map.Scale);
                using (var path = Round(new RectangleF(ring / 2, ring / 2, at.Width - ring, at.Height - ring), 6 * map.Scale))
                {
                    using (var veil = new SolidBrush(fill)) g.FillPath(veil, path);
                    using (var pen = new Pen(Color.FromArgb(255, 0x33, 0x8C, 0xED), ring)) g.DrawPath(pen, path);
                }
            }
            outline.Show(picture, at.Location, map.HoldsPills ? map.Tray : IntPtr.Zero, OwnerOn(map));
        }
        BarApi.SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200); // the one in the hand stays on top
    }

    void LetAim()
    {
        aimed = null;
        armed = false;
        DropRing();
    }

    void DropRing()
    {
        if (outline == null) return;
        outline.Destroy();
        outline = null;
    }

    // the pill in the hand was let go over one that it was aimed at
    bool Join(bool alone = false)
    {
        if (!armed || aimed == null) { LetAim(); return false; }
        var into = aimed;
        LetAim();
        var now = Again(map);
        if (now == null) return false;
        BarArrange.All(now.Pills, now.Facts);
        var me = now.Find(window);
        var target = now.Find(into.Window);
        if (me == null || target == null) return false;
        var mine = now.Pills.FindAll(delegate(BarPill p) { return alone ? p == me : p.PlaceX == me.PlaceX && !p.NoRoom; });
        var theirs = now.Pills.FindAll(delegate(BarPill p) { return p.PlaceX == target.PlaceX && !p.NoRoom; });
        int key = target.Stack != 0 ? target.Stack : ((Now ^ (int)window.ToInt64()) & 0x3FFFFF) | 1;
        int home = target.Fixed ? target.Home : target.PlaceX, top = 0;
        foreach (var p in mine) top = Math.Max(top, p.Turn);
        foreach (var p in theirs) top = Math.Max(top, p.Turn);
        foreach (var p in theirs)
            if (!mine.Contains(p)) mine.Add(p);
        map = now;
        Home = Part(home);
        foreach (var p in mine)
        {
            if (p.Window != window)
            {
                BarApi.Write(p.Window, BarMap.HomeMark, home);
                BarApi.Write(p.Window, BarMap.Mark, BarApi.Read(p.Window, BarMap.Mark, 0) & ~BarMap.AutoFlag);
                BarApi.PostMessage(p.Window, homeMessage, new IntPtr(home), new IntPtr(map.IsDock ? 1 : 0));
            }
            Give(p, key, p.Window == window ? top + 1 : p.Turn); // the one just put down is seen
        }
        Tell();
        TellOthers(lookMessage);
        Changed();
        return true;
    }

    // ---- the dots ----

    void ShowDots()
    {
        float scale = map.Scale;
        int wide = map.Facts.Dots;
        bool light = LightBar();
        // moving a window in the bar wakes all pills, and this is asked four times a second
        if (dots != null && dots.Visible && area == dotsAt && Sharing == dotsFor && dot == dotsOn && light == dotsLight) { dots.KeepUp(map.Tray); return; }
        dotsAt = area;
        dotsFor = Sharing;
        dotsOn = dot;
        dotsLight = light;
        if (dots == null)
        {
            dots = new BarPart();
            dots.Click = delegate { Flip(1); };
            dots.Wheel = delegate(int step) { Wheeled(step); };
        }
        using (var picture = new Bitmap(wide, area.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // looks empty but takes the pointer
                float size = 3.4f * scale, apart = 6 * scale, top = (area.Height - (Sharing - 1) * apart - size) / 2;
                Color ink = light ? Color.FromArgb(17, 18, 22) : Color.White, edge = light ? Color.White : Color.Black;
                for (int i = 0; i < Sharing; i++)
                {
                    var at = new RectangleF((wide - size) / 2, top + i * apart, size, size);
                    // the colour of the letters, with a faint rim of the other one: the bar can be see-through
                    using (var rim = new SolidBrush(Color.FromArgb(i == dot ? 90 : 50, edge))) g.FillEllipse(rim, RectangleF.Inflate(at, scale * 0.7f, scale * 0.7f));
                    using (var fill = new SolidBrush(Color.FromArgb(i == dot ? 240 : 105, ink))) g.FillEllipse(fill, at);
                }
            }
            dots.Show(picture, new Point(area.Right - wide, area.Top), map.HoldsPills ? map.Tray : IntPtr.Zero, OwnerOn(map));
        }
    }

    // ---- the card of all of them ----

    // Pointed at for a moment, the place shows all of its pills in a small card above; it goes when the pointer has left both.
    void LookAtPointer()
    {
        var at = Pointer();
        bool down = BarApi.GetAsyncKeyState(1) < 0 || BarApi.GetAsyncKeyState(2) < 0;
        if (card == null || !card.Visible)
        {
            if (map.Pills.Exists(delegate(BarPill p) { return p.Window != window && BarApi.Read(p.Window, BarMap.CardMark, 0) != 0; })) return; // another one shows it
            pointedFor = area.Contains(at.X, at.Y) && !down && !Held && !AnyOpen() ? pointedFor + 1 : 0;
            if (pointedFor >= 2) OpenCard();
            return;
        }
        var around = Rectangle.Union(area, cardArea);
        around.Inflate(6, 6);
        awayFor = around.Contains(at.X, at.Y) && !AnyOpen() ? 0 : awayFor + 1;
        if (awayFor >= 2 || Held) CloseFaces();
    }

    void OpenCard()
    {
        BarPill me;
        var members = Members(out me);
        if (members.Count < 2) return;
        float scale = map.Scale;
        int pad = (int)(6 * scale), gap = (int)(4 * scale), row = area.Height + (int)(6 * scale), widest = 0;
        foreach (var p in members) widest = Math.Max(widest, p.Width);
        var size = new Size(widest + 2 * pad + (int)(12 * scale) + ButtonRoom, members.Count * row + (members.Count - 1) * gap + 2 * pad);
        bool below = map.Bar.Top <= 0;
        cardArea = new Rectangle(new Point(Math.Max(map.Bar.Left + pad, Math.Min(area.Right - size.Width, map.Bar.Right - size.Width - pad)),
            below ? map.Bar.Bottom + (int)(8 * scale) : map.Bar.Top - size.Height - (int)(8 * scale)), size);
        if (card == null)
        {
            card = new BarPart();
            card.Wheel = delegate(int step) { Wheeled(step); };
        }
        using (var picture = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var path = Round(new RectangleF(0.5f, 0.5f, size.Width - 1, size.Height - 1), 10 * scale))
                {
                    using (var back = new SolidBrush(CardColour(LightBar()))) g.FillPath(back, path);
                    using (var pen = new Pen(LightBar() ? Color.FromArgb(0xC5, 0xCE, 0xDC) : Color.FromArgb(0x30, 255, 255, 255))) g.DrawPath(pen, path);
                }
            }
            card.Show(picture, cardArea.Location, IntPtr.Zero);
        }
        awayFor = 0;
        BarApi.Write(window, BarMap.CardMark, 1);
        for (int i = 0; i < members.Count; i++)
        {
            var spot = new Point(cardArea.X + pad, cardArea.Y + pad + i * (row + gap));
            if (members[i].Window == window) ShowFace(spot.X, spot.Y, LightBar());
            else BarApi.PostMessage(members[i].Window, LightBar() ? lightFaceMessage : faceMessage, new IntPtr(spot.X), new IntPtr(spot.Y));
        }
    }

    // each pill draws its own row of the card: itself, as it is now
    void ShowFace(int x, int y, bool light)
    {
        faceX = x;
        faceY = y;
        faceLight = light;
        if (face == null)
        {
            face = new BarPart();
            face.Click = RowClicked;
            face.Press = RowPressed;
            face.Move = RowMoved;
            face.Release = RowReleased;
            face.Wheel = delegate(int step) { Wheeled(step); };
            face.Hover = delegate { onButton = face != null && face.Pointed && OnButton(Pointer()); DrawFace(); };
        }
        DrawFace();
        Beat(true);
    }

    void DrawFace()
    {
        if (face == null || map == null) return;
        float scale = map.Scale;
        faceBehind = Behind;
        var size = new Size(row ? face.Width : FaceWidth, area.Height + (int)(6 * scale));
        using (var picture = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var path = Round(new RectangleF(0, 0, size.Width, size.Height), 7 * scale))
                // the one that is seen on the bar is marked, and the one under the pointer
                using (var back = new SolidBrush(face.Pointed ? (faceLight ? Color.FromArgb(0xE4, 0xEA, 0xF4) : Color.FromArgb(0x3A, 0x3A, 0x40))
                    : Behind ? CardColour(faceLight) : faceLight ? Color.FromArgb(0xD2, 0xE3, 0xF5) : Color.FromArgb(0x2B, 0x36, 0x49)))
                    g.FillPath(back, path);
                if (onButton) DrawButtonName(g, size);
                else
                    using (var shown = Face == null ? null : Face(faceLight))
                        if (shown != null) g.DrawImageUnscaled(shown, (size.Width - ButtonRoom - shown.Width) / 2, (size.Height - shown.Height) / 2);
                if (!row) DrawButton(g, size);
            }
            face.Show(picture, new Point(faceX, faceY), IntPtr.Zero);
        }
    }

    static Color CardColour(bool light) { return light ? Color.FromArgb(0xFA, 0xFA, 0xFB) : Color.FromArgb(0x1C, 0x1C, 0x1E); }

    void Chosen()
    {
        BarPill me;
        var members = Members(out me);
        Bring(members, me); // the card stays until the pointer leaves it, for the press that may follow
        Choose();
    }

    // the one that opened the card closes it, and tells the others to take their rows away
    void CloseFaces(bool all = false) // all: also when another pill has opened it, because this one leaves
    {
        bool mine = card != null || all;
        DropFaces();
        if (!mine || map == null) return;
        foreach (var p in map.Pills)
            if (p.Window != window) BarApi.PostMessage(p.Window, noFaceMessage, IntPtr.Zero, IntPtr.Zero);
    }

    void DropFaces()
    {
        pointedFor = awayFor = 0;
        if (face != null && !row) { face.Destroy(); face = null; onButton = rowDown = false; } // one that is carried stays in the hand
        if (card == null) return;
        card.Destroy();
        card = null;
        if (window != IntPtr.Zero) BarApi.RemoveProp(window, BarMap.CardMark);
    }

    // messages of shared places
    bool HearShared(uint message, IntPtr w, IntPtr l)
    {
        if (message == 0x20A) // the wheel
        {
            if (Sharing < 2) return false;
            Wheeled((short)((w.ToInt64() >> 16) & 0xFFFF) < 0 ? 1 : -1);
            return true;
        }
        if (message == stackMessage)
        {
            Stack = (int)w.ToInt64();
            Turn = (int)l.ToInt64();
            Changed();
            Look();
            return true;
        }
        if (message == faceMessage || message == lightFaceMessage) { ShowFace((int)w.ToInt64(), (int)l.ToInt64(), message == lightFaceMessage); return true; }
        if (message != noFaceMessage) return false;
        DropFaces(); // one of them was chosen, or the card has closed
        return true;
    }

    // the pill leaves the bar: everything of the shared place goes with it
    void LeaveShared()
    {
        CloseFaces();
        if (dots != null) { dots.Destroy(); dots = null; }
        DropRing();
        if (window != IntPtr.Zero)
            foreach (var name in new[] { BarMap.StackMark, BarMap.TurnMark, BarMap.NewsMark, BarMap.OpenMark, BarMap.WheelMark, BarMap.SharesMark, BarMap.PlaceMark, BarMap.FrontMark }) BarApi.RemoveProp(window, name);
        Sharing = 1;
        Behind = openMarked = armed = false;
        aimed = null;
        newsAsked = newsUntil = 0;
        Beat(false);
    }

    internal static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

// A small window of a pill that is not the pill itself: the dots, the ring around a pill that is aimed at, the card. It never
// takes the keyboard, and the other pills do not count it.
sealed class BarPart
{
    public Action Click = delegate { };
    public Action<int> Wheel = delegate { };
    public Action Hover = delegate { };
    public Action Press, Move = delegate { }; // with Press it keeps the mouse while the button is down
    public Func<bool> Release;                // true: it was carried, so it is no click
    public int Width { get { return lies.Width; } }
    internal static Action<BarPart, Bitmap, Point> Drawn; // only the tests set it: what was put on the screen, and where
    public bool Pointed { get; private set; }
    public bool Visible { get; private set; }

    IntPtr window, inside;
    Rectangle lies; // where it was put, to move it only when that changes
    static Proc proc; // held while Windows calls it
    static readonly Dictionary<IntPtr, BarPart> all = new Dictionary<IntPtr, BarPart>();
    const string Kind = "PillHub.Part";

    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);

    // "at" is on the screen, also inside another window; "owner": the window that it lies on top of
    public void Show(Bitmap picture, Point at, IntPtr parent, IntPtr owner = default(IntPtr))
    {
        if (window != IntPtr.Zero && parent != inside) Destroy();
        if (window == IntPtr.Zero) Create(parent);
        if (window == IntPtr.Zero) return;
        if (parent == IntPtr.Zero && BarApi.SetOwner(window, owner) && Visible) Raise();
        var spot = new BarApi.Spot { X = at.X, Y = at.Y };
        if (inside != IntPtr.Zero) ScreenToClient(inside, ref spot);
        var goes = new Rectangle(spot.X, spot.Y, picture.Width, picture.Height);
        if (!Visible || goes != lies)
            BarApi.SetWindowPos(window, inside != IntPtr.Zero ? IntPtr.Zero : new IntPtr(-1), spot.X, spot.Y, picture.Width, picture.Height, 0x0010 | 0x0040 | 0x0200);
        lies = goes;
        var size = new BarApi.Spot { X = picture.Width, Y = picture.Height };
        var from = new BarApi.Spot();
        var blend = new Blend { Alpha = 255, Format = 1 };
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), pixels = picture.GetHbitmap(Color.FromArgb(0)), before = SelectObject(memory, pixels);
        UpdateLayeredWindow(window, IntPtr.Zero, IntPtr.Zero, ref size, memory, ref from, 0, ref blend, 2);
        SelectObject(memory, before);
        DeleteObject(pixels);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        if (!Visible) ShowWindow(window, 8);
        Visible = true;
        if (Drawn != null) Drawn(this, picture, at);
    }

    // carried by the hand: nothing is drawn again
    public void MoveTo(int x, int y)
    {
        if (window == IntPtr.Zero || inside != IntPtr.Zero) return;
        lies.Location = new Point(x, y);
        BarApi.SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
    }

    public void Raise() { if (window != IntPtr.Zero) BarApi.SetWindowPos(window, inside != IntPtr.Zero ? IntPtr.Zero : new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200); }

    // the taskbar, or other parts of it, can come to lie over it
    public void KeepUp(IntPtr tray)
    {
        if (!Visible) return;
        if (inside != IntPtr.Zero) BarPlace.KeepOnTop(window); else if (BarPlace.Covered(window, tray)) Raise();
    }

    public void Hide()
    {
        if (window == IntPtr.Zero || !Visible) return;
        ShowWindow(window, 0);
        Visible = Pointed = false;
    }

    public void Destroy()
    {
        if (window == IntPtr.Zero) return;
        all.Remove(window);
        DestroyWindow(window);
        window = IntPtr.Zero;
        Visible = Pointed = false;
    }

    void Create(IntPtr parent)
    {
        if (proc == null)
        {
            proc = Heard;
            var kind = new WindowKind { Size = Marshal.SizeOf(typeof(WindowKind)), Proc = proc, Instance = GetModuleHandle(null), Name = Kind };
            RegisterClassEx(ref kind);
        }
        inside = parent;
        window = parent != IntPtr.Zero
            ? CreateWindowEx(0x00080000 | 0x08000000, Kind, "", 0x44000000, 0, 0, 1, 1, parent, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero)
            : CreateWindowEx(0x00080000 | 0x08000000 | 0x80 | 0x8, Kind, "", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (window == IntPtr.Zero) return;
        all[window] = this;
        BarApi.Write(window, BarMap.PartMark, 1);
    }

    static IntPtr Heard(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        BarPart part;
        if (all.TryGetValue(h, out part))
            switch (m)
            {
                case 0x21: return (IntPtr)3; // a click does not activate it
                case 0x7B: return IntPtr.Zero; // a right click is not handed on to the taskbar
                case 0x20: SetCursor(LoadCursor(IntPtr.Zero, 32649)); return (IntPtr)1; // the hand
                case 0x201:
                    if (part.Press == null) break;
                    SetCapture(h);
                    part.Press();
                    return IntPtr.Zero;
                case 0x200:
                    if (!part.Pointed)
                    {
                        part.Pointed = true;
                        var track = new Track { Size = Marshal.SizeOf(typeof(Track)), Flags = 2, Window = h };
                        TrackMouseEvent(ref track);
                        part.Hover();
                    }
                    part.Move(); // also at once: no movement of a hand that carries it may be missed
                    return IntPtr.Zero;
                case 0x2A3:
                    if (GetCapture() == h) return IntPtr.Zero; // pressed: it is in the hand
                    part.Pointed = false;
                    part.Hover();
                    return IntPtr.Zero;
                case 0x202:
                    if (part.Press != null) ReleaseCapture();
                    if (part.Release == null || !part.Release()) part.Click();
                    return IntPtr.Zero;
                case 0x20A: part.Wheel((short)((w.ToInt64() >> 16) & 0xFFFF) < 0 ? 1 : -1); return IntPtr.Zero;
            }
        return DefWindowProc(h, m, w, l);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct Track { public int Size, Flags; public IntPtr Window; public int Hover; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowKind
    {
        public int Size, Style;
        public Proc Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string Menu, Name;
        public IntPtr SmallIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WindowKind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string kind, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref BarApi.Spot spot);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr at, ref BarApi.Spot size, IntPtr from, ref BarApi.Spot start, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref Track track);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance, int id);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr GetCapture();
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr thing);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
}
