namespace BandForecast.Core;

// Remember a continuous opening across refreshes, source changes and app restarts.
public sealed record FavouriteEpisode(ReceptionRoute Route,int Metres);

public sealed class FavouriteAlerts
{
    private readonly Dictionary<ReceptionRoute,(DateTimeOffset Start,DateTimeOffset Last,string? Mode)> coverage=new();

    public void Pause()=>coverage.Clear();

    public (FavouriteEpisode[] Episodes,BandActivity? Signal) Check(
        FavouriteEpisode[] previous,CurrentRouteReports reports,bool allConnected,
        int? bestBand,bool weak,DateTimeOffset now,DateTimeOffset? lastAlert,bool modeOnly=false)
    {
        var route=ReceptionRoute.For(reports.Station);
        var episodes=previous;
        var mode=modeOnly?Listening.Canonical(reports.Station.Mode):null;
        var connected=mode switch
        {
            null=>allConnected,
            "FT8"=>reports.Ft8Available,
            "CW"=>reports.RbnAvailable,
            _=>false
        };
        bool Matches(BandActivity report)=>mode==null || report.MatchesMode(mode);
        // An empty window immediately after reconnecting is not evidence of a gap.
        if(!connected || reports.State!=ReportState.Available)coverage.Remove(route);
        else
        {
            if(!coverage.TryGetValue(route,out var interval) || interval.Mode!=mode || now<interval.Last ||
                now-interval.Last>TimeSpan.FromSeconds(30))interval=(now,now,mode);
            coverage[route]=(interval.Start,now,mode);
            if(now-interval.Start>=TimeSpan.FromMinutes(15))
            {
                bool Expired(FavouriteEpisode e)=>e.Route==route && !reports.Bands.Any(b=>b.Metres==e.Metres && Matches(b));
                if(previous.Any(Expired))episodes=previous.Where(e=>!Expired(e)).ToArray();
            }
        }
        if(bestBand is not int metres || reports.Priority(metres,weak)!=FavouritePriority.PredictedAndHeard)
            return (episodes,null);
        var signal=reports.Bands.First(b=>b.Metres==metres);
        // Band-only activity must not consume a later match or start the quiet period.
        if(modeOnly && (!connected || !Matches(signal)))return (episodes,null);
        var episode=new FavouriteEpisode(route,metres);
        if(episodes.Contains(episode))return (episodes,null);
        // Matches starting in the shared quiet period must not queue a delayed popup.
        return ([..episodes,episode],MatchAlerts.IsQuiet(now,lastAlert)?null:signal);
    }
}
