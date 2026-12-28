// Temporary files that clean themselves: the line "Temporary files" of Deep cleanup, on its own, once enough of it can go.
// Off while the number is 0.
using System;
using System.Threading;

sealed class TempClean
{
    public const int Most = 100000; // MB
    const double First = 120, Soon = 10, Often = 3600, Wait = 60; // seconds: after the start, after a change, between, when in the way

    readonly Func<Cleanup> fresh;
    double next = double.MaxValue;
    bool ticked;
    volatile bool busy;
    volatile Cleanup running;

    public TempClean(Func<Cleanup> fresh) { this.fresh = fresh; }
    public int Limit { get; private set; } // MB
    public bool Busy { get { return busy; } }

    // the size last chosen, so that the switch in the panel brings it back
    int chosen = 500;
    public int Chosen { get { return chosen; } }
    public void Remember(int mb) { if (mb > 0 && mb <= Most) chosen = mb; }

    // the sizes that the buttons of the panel go through
    static readonly int[] Steps = { 100, 250, 500, 1024, 2048, 5120, 10240, 20480, 51200 };
    public static int Step(int from, int by)
    {
        if (by > 0) { foreach (int mb in Steps) if (mb > from) return mb; return from; }
        for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i] < from) return Steps[i];
        return from;
    }

    // "now": seconds that only go forward
    public void Set(int mb, double now)
    {
        Remember(mb);
        if (mb == Limit) return;
        Limit = mb;
        next = mb == 0 ? double.MaxValue : now + (ticked ? Soon : First);
        var at = running;
        if (mb == 0 && at != null) at.Stop();
    }

    public void Tick(double now, bool panelAtWork)
    {
        ticked = true;
        if (now < next || busy) return;
        if (panelAtWork) { next = now + Wait; return; }
        next = now + Often;
        long atLeast = Limit * 1048576L;
        busy = true;
        new Thread(delegate()
        {
            try
            {
                var cleanup = running = fresh();
                cleanup.CleanTemp(atLeast);
            }
            catch (Exception e) { Log.Write(e); }
            finally { running = null; busy = false; }
        }) { IsBackground = true, Priority = ThreadPriority.Lowest }.Start();
    }
}
