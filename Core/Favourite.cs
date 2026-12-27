namespace BandForecast.Core;

// Save only the destination. Never restore an old receiving station or radio settings.
public sealed record Favourite(string Kind,string Name="",string Grid="",int Km=0,string? Region=null)
{
    public bool SameDestination(Favourite other)=>Kind==other.Kind && Grid==other.Grid && Km==other.Km &&
        string.Equals(Name,other.Name,StringComparison.OrdinalIgnoreCase);

    public static Favourite From(Station station)=>station.Destination switch
    {
        "Custom"=>new("Custom",station.CustomName.Trim(),station.CustomGrid.Trim().ToUpperInvariant()),
        "Regional"=>new("Regional",Km:station.DistanceKm),
        "Nearby"=>new("Nearby",Km:Math.Min(station.DistanceKm,80)),
        _=>new("DX")
    };

    public Station Apply(Station station)=>Kind switch
    {
        "Custom"=>station with {Destination=Kind,CustomName=Name,CustomGrid=Grid},
        "Regional"=>station with {Destination=Kind,DistanceKm=Km},
        "Nearby"=>station with {Destination=Kind,DistanceKm=Km==80?Math.Max(80,station.DistanceKm):Km},
        _=>station with {Destination="DX"}
    };

    public static Favourite[] Normalize(IEnumerable<Favourite?> items)
    {
        var result=new List<Favourite>();
        var seen=new HashSet<(string,string,string,int)>();
        foreach(var item in items)
        {
            if(item==null || !Station.Options.Contains(item.Kind))continue;
            if(item.Kind=="Custom" && (string.IsNullOrWhiteSpace(item.Name) ||
                !FirstListening.TryGrid(item.Grid,out _)))continue;
            if(item.Kind is "Regional" or "Nearby" && item.Km is <1 or >10000)continue;
            var value=From(item.Apply(new Station()));
            if(value.Kind=="Custom" && !string.IsNullOrWhiteSpace(item.Region))value=value with {Region=item.Region.Trim()};
            if(seen.Add((value.Kind,value.Name.ToUpperInvariant(),value.Grid,value.Km)))result.Add(value);
        }
        return result.ToArray();
    }
}
