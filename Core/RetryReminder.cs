namespace BandForecast.Core;

// A fixed, user-requested reminder. Keep the original grid centres locally, never individual reports.
public sealed record RetryReminder(int Metres,string Destination,DateTimeOffset DueUtc,bool Weak,ReceptionRoute? Route=null)
{
    public static RetryReminder? Create(AlertEntry entry,Station station,ExperimentalPlan? plan,DateTimeOffset now)
    {
        if(!entry.SameLabel(station) || plan==null)return null;
        var window=RetryWindow.Find(plan,entry.Metres,now);
        if(window is not {Start:>0})return null;
        var due=plan.Hours[window.Start].Local.ToUniversalTime();
        return due>now?new(entry.Metres,entry.Destination,due,window.Weak,ReceptionRoute.For(station)):null;
    }

    // The destination's next opening can be on a different band from the original alert.
    public static RetryReminder? ForFavourite(Station target,string label,ExperimentalPlan plan,DateTimeOffset now,
        out RetryWindow? window)
    {
        window=RetryWindow.ForDestination(plan,now);
        if(window is not {Start:>0})return null;
        var due=plan.Hours[window.Start].Local.ToUniversalTime();
        return due>now?new(ExperimentalPlan.Bands[window.Row].Metres,label,due,window.Weak,
            ReceptionRoute.For(target)):null;
    }

    public string Countdown(DateTimeOffset now)
    {
        var remaining=DueUtc-now;
        if(remaining<=TimeSpan.Zero)return "Reminder due now";
        if(remaining<TimeSpan.FromMinutes(1))return "Reminder in under a minute";
        var minutes=(long)Math.Ceiling(remaining.TotalMinutes);
        var hours=minutes/60;
        var rest=minutes%60;
        var duration=hours==0?$"{rest} min":rest==0?$"{hours} hr":$"{hours} hr {rest} min";
        return $"Next reminder in {duration}";
    }

    public bool SameBand(RetryReminder other)=>Metres==other.Metres &&
        (Route==null || other.Route==null || Route==other.Route) &&
        string.Equals(Destination,other.Destination,StringComparison.OrdinalIgnoreCase);

    public static RetryReminder[] Normalize(RetryReminder[]? saved)
    {
        var result=new List<RetryReminder>();
        foreach(var item in (saved??[]).Where(x=>x!=null && !string.IsNullOrWhiteSpace(x.Destination)
            && ExperimentalPlan.Bands.Any(b=>b.Metres==x.Metres)).OrderBy(x=>x.DueUtc))
            if(!result.Any(item.SameBand))result.Add(item);
        return result.ToArray();
    }

    // Remove late reminders and consume simultaneous bands for one destination together.
    public static (RetryReminder[] Due,RetryReminder[] Remaining) Poll(RetryReminder[] saved,DateTimeOffset now,
        DateTimeOffset? runningSince=null)
    {
        var current=Normalize(saved).Where(x=>now-x.DueUtc<TimeSpan.FromMinutes(15) ||
            runningSince is {} start && x.DueUtc>=start).ToArray();
        var first=current.FirstOrDefault(x=>x.DueUtc<=now);
        if(first==null)return ([],current);
        var due=current.Where(x=>x.DueUtc==first.DueUtc && x.Destination==first.Destination && x.Route==first.Route).ToArray();
        return (due,current.Except(due).ToArray());
    }
}
