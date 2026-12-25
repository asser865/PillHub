using System;

// Runs on the existing memory samples. A high plateau is one event, even
// when a boost does not reclaim much or the user leaves the machine idle.
sealed class AutoBoost
{
    public const int Minimum=50, Maximum=99;
    const int ResetMargin=3;
    const long Cooldown=5*60*1000;
    public bool Enabled {get; private set;}
    public int Threshold {get; private set;}
    bool armed=true;
    long earliest;

    public AutoBoost() { Threshold=85; }

    public void Configure(bool enabled,int percent)
    {
        int limit=Math.Max(Minimum,Math.Min(Maximum,percent));
        if(Enabled!=enabled || Threshold!=limit) armed=true;
        Enabled=enabled;
        Threshold=limit;
    }

    public bool Due(double usage,long now)
    {
        if(!Enabled || !(usage>=0 && usage<=100)) return false;
        if(usage<=Threshold-ResetMargin) armed=true;
        return armed && now>=earliest && usage>=Threshold;
    }

    public void Started(long now)
    {
        armed=false;
        earliest=now+Cooldown;
    }
}
