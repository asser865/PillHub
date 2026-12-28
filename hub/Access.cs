// Whether a pill may run, for the day when some pills cost something. Everything is free now, and nothing here asks anybody.
//
// Three things stay apart. Who the user is (identity) and what they pay (billing) are for a program part that does not exist yet:
// it only has to say which plan there is (IPlans). What a plan opens is decided here and nowhere else, in Access.Of. The pills
// and the window never see a plan, only the answer.
using System;

enum PlanState { Free, Active, Cancelled, Expired }

class Plan
{
    public PlanState State;
    public DateTime Ends = DateTime.MaxValue; // the paid time
    public DateTime Confirmed;                // when the service last said so. All times are UTC
}

interface IPlans
{
    Plan Current(); // the last one that is known, also without the internet; it may fail when the service does
}

class Answer
{
    public bool Yes;
    public string Why; // for the user, when it is no
}

class Access
{
    public static readonly TimeSpan Patience = TimeSpan.FromDays(14); // after the paid time, when nobody could be asked since

    readonly IPlans plans;
    readonly Func<DateTime> now;
    Plan last;

    public Access(IPlans plans, Func<DateTime> now)
    {
        this.plans = plans;
        this.now = now ?? delegate { return DateTime.UtcNow; };
    }

    public static readonly Access Everything = new Access(null, null); // no plans at all: what there is today

    static readonly Answer Yes = new Answer { Yes = true };
    static Answer No(string why) { return new Answer { Why = why }; }

    public Answer Of(Manifest m)
    {
        if (!m.Paid || plans == null) return Yes;
        try { last = plans.Current() ?? last; }
        catch (Exception e) { Log.Write(Journal.Error, "plan", e.Message); } // an outage is not the user's fault: the last answer counts
        const string kept = " Its settings and its place are kept.";
        if (last == null) return No("Your plan could not be checked yet." + kept);
        var time = now();
        if (time < last.Confirmed) time = last.Confirmed; // the clock of the PC was set back
        if (last.State == PlanState.Free) return No("It is part of a paid plan." + kept);
        if (last.State == PlanState.Expired) return No("Your plan has ended." + kept);
        if (time <= last.Ends) return Yes; // cancelled counts until the paid time is over
        // The time is over, and a renewal would have changed the end. Only when the service could not be asked since is it unknown.
        if (last.State == PlanState.Active && last.Confirmed <= last.Ends && time <= last.Ends + Patience) return Yes;
        return No("Your plan has ended." + kept);
    }
}
