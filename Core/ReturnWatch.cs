namespace BandForecast.Core;

// A pending request keeps its own cutoff and mode, separate from the history snapshot.
public sealed record ReturnWatch(ReceptionRoute Route,DateTimeOffset After,bool WaitingForGap,
    string? DestinationMode=null,int? DistanceKm=null,string? CustomGrid=null,string? RequiredMode=null,
    bool FromAnyModeHistory=false)
{
    public static ReturnWatch Start(AlertEntry entry,CurrentRouteReports reports,DateTimeOffset now,bool modeOnly=false,
        ReturnNotice? fromHistory=null)
    {
        if(fromHistory!=null && (fromHistory.PreferredMode is not ("CW" or "FT8") ||
            (fromHistory!=entry.Returned && fromHistory!=entry.AnyModeAtReturn) ||
            fromHistory.RestoreAnyMode(entry,reports.Station)!=reports.Station))
            throw new ArgumentException("The saved route and mode must match this alert.",nameof(fromHistory));
        var mode=fromHistory?.PreferredMode??(entry.OriginalReturn!=null?entry.ListeningMode:modeOnly?Listening.Canonical(reports.Station.Mode):null);
        if(mode is not (null or "CW" or "FT8"))throw new ArgumentException("Only FT8 and CW reports can confirm a mode.");
        return new(ReceptionRoute.For(reports.Station),now,
            reports.State!=ReportState.Available || !Connected(mode,reports,true) || reports.Match(entry)?.ForMode(mode)!=null,
            reports.Station.Destination,
            reports.Station.Destination is "Nearby" or "Regional"?reports.Station.DistanceKm:null,
            reports.Station.Destination=="Custom"?reports.Station.CustomGrid:null,mode,fromHistory!=null);
    }

    // Editing a paused alert must check its saved route, even when the dashboard is elsewhere.
    public ReturnWatch ChangeMode(int metres,string? mode,DateTimeOffset now,Ft8Window? ft8,HamQth? rbn)
    {
        if(mode is not (null or "CW" or "FT8"))throw new ArgumentException("Choose any mode, FT8 or CW.",nameof(mode));
        if(mode==RequiredMode)return this;
        var digital=mode=="CW"?null:ft8;
        var beacon=mode!="FT8" && rbn?.IsFresh(now)==true?rbn:null;
        var waiting=digital==null && beacon==null ||
            RouteActivity.Read(Route,now,digital,beacon).Any(b=>b.Metres==metres && b.ForMode(mode)!=null);
        return this with {RequiredMode=mode,After=now>After?now:After,WaitingForGap=waiting};
    }

    private static bool Connected(string? mode,CurrentRouteReports reports,bool allConnected)=>mode switch
    {
        null=>allConnected,"FT8"=>reports.Ft8Available,"CW"=>reports.RbnAvailable,_=>false
    };

    public bool Ready(CurrentRouteReports reports,bool allConnected)=>
        reports.State==ReportState.Available && Connected(RequiredMode,reports,!WaitingForGap || allConnected);

    public Station? RestoreDestination(AlertEntry entry,Station current)=>
        new SavedDestination(Route,DestinationMode,DistanceKm,CustomGrid).Restore(entry,current);

    public bool OnRoute(AlertEntry entry,Station station)=>
        entry.SameLabel(station) && Route==ReceptionRoute.For(station);

    // A return saved from history has enough information to follow its destination
    // independently. Older reminder suggestions still pause away from their route.
    public Station? MonitoringStation(AlertEntry entry,Station current)=>
        entry.OriginalReturn is {} saved?saved.Restore(entry,current):
        FromAnyModeHistory?RestoreDestination(entry,current):OnRoute(entry,current)?current:null;

    // Used for both the pending explanation and delivery. A recent match may predate the request.
    public BandActivity? NewSignal(BandActivity? band)
    {
        var match=band?.ForMode(RequiredMode);
        if(match==null)return null;
        var f=match.Ft8>After?match.Ft8:null;
        var r=match.Rbn>After?match.Rbn:null;
        // Preserve fresh Morse evidence for the original-band shortcut. A newer
        // RBN group in another mode cannot confirm an older CW report.
        var cw=r!=null && match.Cw>After?match.Cw:null;
        return f!=null || r!=null?new BandActivity(match.Metres,f,r,cw):null;
    }

    public (ReturnWatch? Pending,BandActivity? Signal) Check(AlertEntry entry,CurrentRouteReports reports,
        DateTimeOffset now,DateTimeOffset? lastAlert,bool allConnected)
    {
        if(!entry.CanWatch() || !entry.SameLabel(reports.Station))return (this,null);
        return CheckBand(entry.Metres,reports,now,lastAlert,allConnected);
    }

    public static ReturnWatch ForOriginalBand(int metres,string mode,CurrentRouteReports reports,DateTimeOffset now)
    {
        mode=Listening.Canonical(mode);
        if(mode is not ("FT8" or "CW"))throw new ArgumentException("Choose FT8 or CW.",nameof(mode));
        var busy=reports.State!=ReportState.Available || !Connected(mode,reports,true) ||
            reports.Bands.Any(b=>b.Metres==metres && b.MatchesMode(mode));
        return new(ReceptionRoute.For(reports.Station),now,busy,RequiredMode:mode);
    }

    public (ReturnWatch? Pending,BandActivity? Signal) CheckBand(int metres,CurrentRouteReports reports,
        DateTimeOffset now,DateTimeOffset? lastAlert,bool allConnected)
    {
        if(Route!=ReceptionRoute.For(reports.Station) || !Ready(reports,allConnected) || now<=After)return (this,null);
        var band=reports.Bands.FirstOrDefault(b=>b.Metres==metres);
        if(WaitingForGap)
        {
            // A disconnected feed must not count as a quiet interval.
            if(band?.ForMode(RequiredMode)==null)return (this with {After=now,WaitingForGap=false},null);
            return (this,null);
        }
        if(MatchAlerts.IsQuiet(now,lastAlert) || NewSignal(band) is not {} signal)return (this,null);
        return (null,signal);
    }
}

public sealed record ReturnNotice(DateTimeOffset When,string Sources,string? Mode=null,
    string? PreferredMode=null,bool? ModeMatched=null,ReceptionRoute? Route=null)
{
    public static ReturnNotice Capture(DateTimeOffset when,BandActivity signal,string? requiredMode,string preferredMode,
        ReceptionRoute? route=null)
    {
        if(requiredMode!=null)return new(when,signal.Sources,requiredMode);
        var mode=Listening.Canonical(preferredMode);
        return new(when,signal.Sources,null,mode,signal.MatchesMode(mode),route);
    }

    public string ModeSummary()=>PreferredMode is {} mode && Listening.Modes.Contains(mode) && ModeMatched is bool matched
        ? BandActivity.ModeSummary(mode,matched) : "Mode match not recorded";

    public Station? RestoreAnyMode(AlertEntry entry,Station current)
    {
        if(Mode!=null || PreferredMode==null || !Listening.Modes.Contains(PreferredMode))return null;
        if(entry.OriginalReturn is {} original)
            return Route==null || Route==original.Route?original.Restore(entry,current):null;
        if(Route==null || Route.Home!=Point.Grid(current.Grid))return null;
        if(entry.SameLabel(current) && ReceptionRoute.For(current)==Route)return current;

        // Suggestion cards retain only the endpoints and radius. Try the station controls
        // first, then accept a recovered distance or grid only on an exact round trip.
        var saved=new SavedDestination(Route,null,null,null);
        if(saved.Restore(entry,current) is {} known)return known;
        var site=Route.Destination;
        if(!(site.Lat is >=-90 and <90 && site.Lon is >=-180 and <180))return null;
        var km=(int)Math.Round(Route.Home.To(site).Km);
        if((saved with {DistanceKm=km}).Restore(entry,current) is {} local)return local;
        var x=(int)Math.Floor((site.Lon+180)*12);
        var y=(int)Math.Floor((site.Lat+90)*24);
        var square=$"{(char)('A'+x/240)}{(char)('A'+y/240)}{x/24%10}{y/24%10}";
        var grid=Point.Grid(square)==site?square:$"{square}{(char)('A'+x%24)}{(char)('A'+y%24)}";
        return (saved with {DestinationMode="Custom",CustomGrid=grid}).Restore(entry,current);
    }
}
