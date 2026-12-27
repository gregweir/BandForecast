using System.Text.Json;

namespace BandForecast.Core;

// Inbound reception only. Grid centres are estimates, not measured station positions.
public sealed record ReceptionRoute(Point Home,Point Destination,int RadiusKm)
{
    public static ReceptionRoute For(Station station)
    {
        var home=Point.Grid(station.Grid);
        var target=station.Target().Site;
        double km=home.To(target).Km;
        // Keep short routes separate. A custom target at home means the same area.
        return new(home,target,km<0.001?25:Math.Clamp((int)Math.Floor(km*.45),1,250));
    }

    public bool Matches(SpotReport signal)=>signal.Sites is {} sites &&
        Destination.To(sites.Sender).Km<=RadiusKm &&
        sites.Receivers.Any(rx=>Home.To(rx).Km<=RadiusKm);

    internal static string? Field(JsonElement obj,string name)=>
        obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(name,out var field)
        && field.ValueKind==JsonValueKind.String ? field.GetString()?.Trim():null;

    internal static Point? Centre(string? grid)
    {
        if(grid is not {Length:4 or 6 or 8})return null;
        if(grid.Length==8)
        {
            if(!char.IsAsciiDigit(grid[6]) || !char.IsAsciiDigit(grid[7]))return null;
            grid=grid[..6];
        }
        try {return Point.Grid(grid);}
        catch(FormatException){return null;}
    }
}

internal sealed record ReceptionSites(Point Sender,Point[] Receivers);
