namespace BandForecast.Core;

// Save only the controls needed for this destination. Never guess a grid or move home.
public sealed record SavedDestination(ReceptionRoute Route,string? DestinationMode,int? DistanceKm,string? CustomGrid)
{
    public static SavedDestination From(Station station)=>new(ReceptionRoute.For(station),station.Destination,
        station.Destination is "Nearby" or "Regional"?station.DistanceKm:null,
        station.Destination=="Custom"?station.CustomGrid:null);

    public Station? Restore(AlertEntry entry,Station current)
    {
        if(Route==null || Route.Home!=Point.Grid(current.Grid))return null;
        bool Matches(Station candidate)=>entry.SameLabel(candidate) && Route==ReceptionRoute.For(candidate);
        foreach(var mode in Station.Options)
        {
            if(DestinationMode!=null && mode!=DestinationMode)continue;
            var candidate=current with {Destination=mode};
            if(Matches(candidate))return candidate;
            if(mode is "Nearby" or "Regional" && DistanceKm is >=1 and <=10000)
                candidate=candidate with {DistanceKm=DistanceKm.Value};
            else if(mode=="Custom" && CustomGrid!=null)
            {
                try {_=Point.Grid(CustomGrid);}
                catch(FormatException){return null;}
                candidate=candidate with {CustomGrid=CustomGrid,CustomName=entry.Destination};
            }
            else continue;
            if(Matches(candidate))return candidate;
        }
        return null;
    }
}

// Remember the destination controls only. The home grid and station profile stay current.
public sealed record RouteSelection(string Destination,int DistanceKm,string CustomName,string CustomGrid)
{
    public static RouteSelection From(Station station)=>
        new(station.Destination,station.DistanceKm,station.CustomName,station.CustomGrid);

    public bool IsValid()
    {
        if(!Station.Options.Contains(Destination) || DistanceKm is <1 or >10000 ||
            string.IsNullOrWhiteSpace(CustomName) || string.IsNullOrWhiteSpace(CustomGrid))return false;
        try {_=Point.Grid(CustomGrid);return true;}
        catch(FormatException){return false;}
    }

    public Station Apply(Station current)=>current with
    {
        Destination=Destination,DistanceKm=DistanceKm,CustomName=CustomName,CustomGrid=CustomGrid
    };

    public static bool Changed(Station before,Station after)=>
        !string.Equals(before.Grid,after.Grid,StringComparison.OrdinalIgnoreCase) ||
        before.Destination!=after.Destination || before.DistanceKm!=after.DistanceKm ||
        before.CustomName!=after.CustomName ||
        !string.Equals(before.CustomGrid,after.CustomGrid,StringComparison.OrdinalIgnoreCase);
}
