namespace BandForecast.Core;

public static class FirstListening
{
    public static bool TryGrid(string? input,out string grid)
    {
        grid=input?.Trim().ToUpperInvariant()??"";
        try {_=Point.Grid(grid);return true;}
        catch(FormatException){return false;}
    }

    // Use the same path limits as the engine, including for the regional fallback.
    public static Station? FirstRoute(Station station,DateTimeOffset now)
    {
        foreach(var destination in new[]{"DX","Regional"})
        {
            var candidate=station with {Destination=destination};
            try
            {
                _=MonthlyPath.Incoming(candidate,now.UtcDateTime.Year,now.UtcDateTime.Month,50);
                return candidate;
            }
            catch(ArgumentException) { }
        }
        return null;
    }

    public static string Clock(string zone,DateTimeOffset now)
    {
        var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(zone));
        return $"{local:ddd d MMM  HH:mm}   •   UTC{local:zzz}";
    }
}
