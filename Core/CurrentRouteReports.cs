namespace BandForecast.Core;

// Ordered listening suggestions. A second source is not an independent strength measurement.
public enum FavouritePriority { None, PredictionOnly, HeardWeak, PredictedAndHeard }

// One check for all visible bands. Never persist this with the original alert.
public sealed record CurrentRouteReports(Station Station,ReportState State,BandActivity[] Bands,
    bool Ft8Available,bool RbnAvailable)
{
    public static CurrentRouteReports Read(Station station,DateTimeOffset now,
        bool ft8Enabled,Ft8Window? ft8,bool rbnEnabled,HamQth? rbn)
    {
        var digital=ft8Enabled?ft8:null;
        var beacon=rbnEnabled && rbn?.IsFresh(now)==true?rbn:null;
        var state=!ft8Enabled && !rbnEnabled?ReportState.Disabled:
            digital==null && beacon==null?ReportState.Unavailable:ReportState.Available;
        return new(station,state,state==ReportState.Available?RouteActivity.Read(station,now,digital,beacon):[],
            digital!=null,beacon!=null);
    }

    public FavouritePriority Priority(int metres,bool weak)
    {
        bool heard=State==ReportState.Available && Bands.Any(b=>b.Metres==metres && (b.Ft8!=null || b.Rbn!=null));
        if(heard)return weak?FavouritePriority.HeardWeak:FavouritePriority.PredictedAndHeard;
        return weak?FavouritePriority.None:FavouritePriority.PredictionOnly;
    }

    // Compare dashboard favourites by mode first, then by the existing band priority.
    // Keep alert eligibility independent of the other destinations on the dashboard.
    public (bool ModeMatch,FavouritePriority Band) DashboardPriority(int metres,bool weak)
    {
        var band=Priority(metres,weak);
        var modeMatch=State==ReportState.Available &&
            Bands.Any(b=>b.Metres==metres && b.MatchesMode(Station.Mode));
        return (modeMatch,band);
    }

    public string BandSupport(int metres,bool includeMode=false,bool includeWindow=false)
    {
        if(State==ReportState.Disabled)return "Reports off";
        if(State!=ReportState.Available)return "Reports unavailable";
        var match=Bands.FirstOrDefault(b=>b.Metres==metres);
        var note=match!=null?$"Heard on {metres} m • {match.Sources}":$"No report on {metres} m yet";
        if(includeWindow)note+=" • last 15 min";
        if(includeMode && match!=null)
            note+="\n"+BandActivity.ModeSummary(Station.Mode,match.MatchesMode(Station.Mode));
        return note;
    }

    // Check the listening selection, which may differ from the preference in Settings.
    public string DashboardAlertSupport(int metres,string mode,DateTimeOffset? asOf=null)
    {
        mode=Listening.Canonical(mode);
        var band=Bands.FirstOrDefault(b=>b.Metres==metres);
        if(State!=ReportState.Available || band==null)
            return "Last 15 min • "+AlertSupport(metres,mode);
        var matched=band.MatchesMode(mode);
        var missing=mode=="FT8" && !Ft8Available || mode=="CW" && !RbnAvailable;
        if(missing)return "Last 15 min • "+AlertSupport(metres,mode);
        var source=matched?(mode=="FT8"?"PSK Reporter":"RBN"):band.Sources;
        if(matched && asOf is {} now)
        {
            var heard=mode=="CW"?band.Cw:band.Ft8;
            if(heard is {} stamp)
            {
                int minutes=(int)(now-stamp).TotalMinutes;
                var age=minutes<1?"less than a minute ago":$"{minutes} min ago";
                return BandActivity.ModeSummary(mode,true)+$"\n{metres} m via {source} • {age}";
            }
        }
        return BandActivity.ModeSummary(mode,matched)+$"\nLast 15 min • {metres} m via {source}";
    }

    // The alert's temporary planner mode can differ from the station preference.
    public string AlertSupport(int metres,string mode)
    {
        if(State==ReportState.Disabled)return "Reports off";
        if(State!=ReportState.Available)return "Reports unavailable";
        mode=Listening.Canonical(mode);
        var band=Bands.FirstOrDefault(b=>b.Metres==metres);
        if(band?.MatchesMode(mode)==true)
            return mode=="CW"?$"CW heard on {metres} m via RBN":$"FT8 heard on {metres} m";
        var missing=mode switch
        {
            "CW" when !RbnAvailable=>"No RBN data for CW",
            "FT8" when !Ft8Available=>"No FT8 data",
            _=>null
        };
        if(band==null)return missing??$"No reports on {metres} m";
        return $"{band.Sources} on {metres} m • "+(missing??$"{mode} unconfirmed");
    }

    // Read the same route snapshot as AlertSupport. A newer non-CW RBN report
    // must not make an older Morse detection outrank a more recent one.
    public int? AlertAlternative(int metres,string mode)=>AlternativeReport(metres,mode)?.Metres;

    public BandActivity? AlternativeReport(int metres,string mode)
    {
        mode=Listening.Canonical(mode);
        if(State!=ReportState.Available || mode is not ("CW" or "FT8") ||
            !(mode=="CW"?RbnAvailable:Ft8Available) ||
            Bands.Any(b=>b.Metres==metres && b.MatchesMode(mode)))return null;
        return Bands.Where(b=>b.Metres!=metres && b.MatchesMode(mode) &&
                Listening.ExampleDial(b.Metres,mode).Length>0)
            .OrderByDescending(b=>mode=="CW"?b.Cw:b.Ft8)
            .ThenBy(b=>b.Metres)
            .FirstOrDefault()?.ForMode(mode);
    }

    public string FavouriteVerdict(int metres,bool weak)=>Priority(metres,weak) switch
    {
        FavouritePriority.PredictedAndHeard=>"Worth trying now • predicted and heard",
        FavouritePriority.HeardWeak=>"Worth a try now • heard, but weak",
        FavouritePriority.PredictionOnly=>"Promising now • prediction only",
        _=>"May be hard to hear now"
    };

    public BandActivity? Match(AlertEntry entry)=>entry.CanWatch() && entry.SameLabel(Station) &&
        (entry.OriginalReturn==null || entry.OriginalReturn.Route==ReceptionRoute.For(Station))
        ? Bands.FirstOrDefault(b=>b.Metres==entry.Metres):null;
}
