namespace BandForecast.Core;

// One entry per band and source. A sampled FT8 report and an RBN group are different units.
public sealed record BandActivity(int Metres,DateTimeOffset? Ft8,DateTimeOffset? Rbn,DateTimeOffset? Cw=null)
{
    public bool CwHeard=>Cw.HasValue;
    public string Sources=>Ft8.HasValue && Rbn.HasValue?"FT8 + RBN":Ft8.HasValue?"FT8":"RBN";

    // A newer RTTY or PSK report must never advance the timestamp of a CW watch.
    public BandActivity? ForMode(string? mode)=>mode switch
    {
        null=>this,
        "FT8" when Ft8.HasValue=>new(Metres,Ft8,null),
        "CW" when Cw.HasValue && Rbn.HasValue=>new(Metres,null,Cw,Cw),
        _=>null
    };

    public bool MatchesMode(string mode)=>Listening.Canonical(mode) switch
    {
        "FT8"=>Ft8.HasValue,
        "CW"=>Rbn.HasValue && CwHeard,
        _=>false
    };

    public static string ModeSummary(string selected,bool matched)
    {
        var mode=Listening.Canonical(selected);
        return matched?$"Band and mode match • {mode} heard":$"Band only • {mode} unconfirmed";
    }
}

public static class RouteActivity
{
    public static BandActivity[] Read(Station station,DateTimeOffset now,Ft8Window? ft8,HamQth? rbn)
        =>Read(ReceptionRoute.For(station),now,ft8,rbn);

    public static BandActivity[] Read(ReceptionRoute route,DateTimeOffset now,Ft8Window? ft8,HamQth? rbn)
    {
        var digital=(ft8?.Recent(now,route)??[]).GroupBy(s=>s.Band)
            .ToDictionary(g=>g.Key,g=>(DateTimeOffset?)g.Max(s=>s.Utc));
        // Keep any CW detection in the route window, even if a newer RBN spot is RTTY.
        var beacon=(rbn?.Recent(now,route)??[]).GroupBy(s=>s.Band)
            .ToDictionary(g=>g.Key,g=>(Latest:(DateTimeOffset?)g.Max(s=>s.Utc),
                Cw:g.Where(s=>s.Mode=="CW").Max(s=>(DateTimeOffset?)s.Utc)));
        return digital.Keys.Union(beacon.Keys).OrderBy(m=>m)
            .Select(m=>{
                var reports=beacon.GetValueOrDefault(m);
                return new BandActivity(m,digital.GetValueOrDefault(m),reports.Latest,reports.Cw);
            }).ToArray();
    }
}
