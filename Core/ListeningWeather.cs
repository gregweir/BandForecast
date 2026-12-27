namespace BandForecast.Core;

// This summary has no access to a station, selected hour or prediction.
public sealed record ListeningWeather(Reading? Kp,Reading? Flux,string Headline,
    string Explanation,string Notice,bool Warning)
{
    public static ListeningWeather For(WeatherClient client,bool enabled,bool checking,DateTimeOffset now)
    {
        var kp=client.Recent(Feed.Kp,enabled,now)?.Data.Reading;
        var flux=client.Recent(Feed.Flux,enabled,now)?.Data.Reading;
        var bulletins=client.Recent(Feed.Bulletins,enabled,now);
        var (title,explanation)=kp?.Value switch
        {
            >=9 => ("Extreme magnetic disturbance","Long-distance signals may disappear across wide areas. Try again later."),
            >=7 => ("Strong magnetic disturbance","Distant signals may come and go. Try a shorter route or listen again later."),
            >=6 => ("Magnetic storm range","Signals may fade on routes far north or south. Try a shorter route if the band is quiet."),
            >=5 => ("Magnetic storm range","Long-distance signals may vary, especially near the poles. Listen for a few minutes before switching bands."),
            >=3 => ("Some magnetic activity","Signals can vary on long routes. If a station fades, give it a few minutes."),
            >=0 => ("Low magnetic activity","Distant signals are less likely to fade from magnetic activity. A band can still be quiet."),
            _ when !enabled => ("Space weather off","Enable NOAA updates in Settings to see how conditions may affect listening."),
            _ when checking => ("Checking space weather…","Waiting for a recent magnetic reading."),
            _ => ("No recent magnetic reading","Current effects on listening are unknown. Saved readings are for reference only.")
        };
        var (notice,warning)=Warnings(bulletins,enabled,checking,now);
        return new(kp,flux,title,explanation,notice,warning);
    }

    private static (string,bool) Warnings(FeedState? feed,bool enabled,bool checking,DateTimeOffset now)
    {
        if(!enabled)return ("",false);
        if(feed==null)return (checking?"Checking NOAA warnings…":"Warning status unknown.",false);
        var windows=feed.Data.Messages
            .Where(b=>b.Status(now,true) is "Within warning window" or "Upcoming warning")
            .OrderBy(b=>b.From>now).ThenBy(b=>b.Until).ToArray();
        if(windows.Length==0)return ("",false);
        var first=windows[0];
        var active=first.From<=now;
        var time=(active?first.Until:first.From)!.Value.UtcDateTime;
        string kind=first.Title.Contains("Geomagnetic",StringComparison.OrdinalIgnoreCase)
            ?"Geomagnetic warning":"NOAA warning";
        var suffix=windows.Length>1?$"  (+{windows.Length-1} more)":"";
        return ($"{kind} {(active?"until":"from")} {time:dd MMM HH:mm} UTC{suffix}",true);
    }
}
