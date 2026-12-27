namespace BandForecast.Core;

// The notification policy consumes the same band comparison as the dashboard.
public sealed class MatchAlerts
{
    private readonly Dictionary<(ReceptionRoute Route,int Metres),DateTimeOffset> seen=new();
    public static readonly TimeSpan Quiet=TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Reset=TimeSpan.FromMinutes(15);
    private (ReceptionRoute Route,string? Mode,DateTimeOffset Time)? lastCheck;

    public static bool IsQuiet(DateTimeOffset now,DateTimeOffset? lastAlert)=>
        lastAlert is {} previous && now-previous<Quiet;

    public ListeningAdvice? Check(DateTimeOffset now,DateTimeOffset? lastAlert,Station station,
        ExperimentalPlan? plan,int selected,Ft8Window? ft8,HamQth? rbn,bool modeOnly=false,
        bool allConnected=true)
    {
        var previous=lastCheck;
        lastCheck=null;
        if(plan==null || selected!=0 || (ft8==null && rbn?.IsFresh(now)!=true))return null;
        var mode=Listening.Canonical(station.Mode);
        // A different feed cannot establish a gap in the requested mode.
        if(modeOnly && !(mode=="FT8" && ft8!=null || mode=="CW" && rbn?.IsFresh(now)==true))return null;
        var matches=RouteActivity.Read(station,now,ft8,rbn);
        if(modeOnly)matches=matches.Where(m=>m.MatchesMode(mode)).ToArray();
        var route=ReceptionRoute.For(station);
        // An empty first poll after sleep or reconnect cannot establish a quiet interval.
        // As with favourites, require coverage from all relevant feeds to re-arm.
        string? filter=modeOnly?mode:null;
        if(modeOnly || allConnected)lastCheck=(route,filter,now);
        bool continuous=lastCheck!=null && previous is {} prior && prior.Route==route &&
            prior.Mode==filter && now>=prior.Time && now-prior.Time<=TimeSpan.FromSeconds(30);
        foreach(var key in seen.Keys.Where(k=>k.Route==route).ToArray())
        {
            if(!continuous || matches.Any(m=>m.Metres==key.Metres))seen[key]=now;
            else if(now-seen[key]>=Reset)seen.Remove(key);
        }
        var advice=ListeningAdvice.Compare(plan,selected,now,matches,true,mode);
        if(advice?.Cue is not (ListeningCue.FirstHeard or ListeningCue.AlternativeHeard))return null;
        if(modeOnly)
        {
            if(plan.FirstWeak || advice.Metres!=plan.FirstMetres())return null;
            var source=mode=="CW"?"RBN":"FT8";
            var dial=Listening.ExampleDial(advice.Metres,mode);
            advice=advice with {Sources=source,Title=$"Band and mode match • {advice.Metres} m",
                Tip=$"{mode} heard nearby via {(mode=="CW"?"RBN":"PSK Reporter")}. Try {dial}."};
        }
        if(!seen.TryAdd((route,advice.Metres),now))return null;
        if(IsQuiet(now,lastAlert))return null;
        return advice;
    }
}
