using System;

// When Boost starts by itself. It works on the readings the pill takes anyway, so it costs nothing.
sealed class AutoBoost
{
    public const int Minimum = 50, Maximum = 99;
    const int ResetMargin = 3;                 // below the threshold by this much, full memory is over
    const long Minute = 60 * 1000, Cooldown = 5 * Minute;

    public bool Enabled { get; private set; }
    public int Threshold { get; private set; }
    bool armed = true;
    long earliest;

    public AutoBoost() { Threshold = 85; }

    public void Configure(bool enabled, int percent)
    {
        int limit = Math.Max(Minimum, Math.Min(Maximum, percent));
        if (Enabled != enabled || Threshold != limit) { armed = true; earliest = 0; }
        Enabled = enabled;
        Threshold = limit;
    }

    // "usage" in percent, "now" in milliseconds
    public bool Due(double usage, long now)
    {
        if (!Enabled || !(usage >= 0 && usage <= 100)) return false;
        if (!armed && usage <= Threshold - ResetMargin)
        {
            armed = true;
            earliest = Math.Min(earliest, now + Cooldown);
        }
        return usage >= Threshold && now >= earliest;
    }

    public void Started(long now)
    {
        armed = false;
        earliest = now + 30 * Minute; // until it is known what it brought
    }

    // While memory stays full it tries again: soon when it helped, seldom when there was nothing to get.
    public void Finished(double gain, long now)
    {
        earliest = now + (gain > 0 ? Cooldown : 30 * Minute);
    }
}
