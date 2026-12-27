namespace BandForecast.Core;

public enum Outlook { Unrated, Weak, Possible, First }
public record Band(int Metres, string Voice, string CW, string Reason)
{
    public string Range => Privileges.Allocation(Metres).MHz;
    public string Dial(string mode) => mode switch
    {
        "CW"=>CW, "SSB voice"=>Voice,
        _=>Listening.DigitalDial(Metres,mode) is {Length:>0} f ? f+" USB" : ""
    };
}
public record Hour(DateTimeOffset Local, Outlook[] Values);
public interface IForecastProvider
{
    IReadOnlyList<Hour> Hours(DateTimeOffset start, Station station);
}

// Illustrative UTC patterns only. Never consume measurements or claim reception.
public sealed class SampleForecast : IForecastProvider
{
    public static readonly Band[] Bands =
    [
        new(15,"21.300 USB","21.040 CW","Higher bands can carry distant signals when the sunlit ionosphere is dense enough."),
        new(20,"14.250 USB","14.040 CW","In daylight, the upper atmosphere can return 20 m signals over long distances."),
        new(40,"7.180 LSB","7.040 CW","After sunset, less absorption can help 40 m signals travel farther."),
        new(80,"3.850 LSB","3.550 CW","At night, weaker absorption can help 80 m. Local noise can still mask a signal."),
        new(60,"","","Four channel centres and one segment. No dial recommendation."),
        new(160,"","","Night-time noise and ground wave need separate treatment."),
        new(6,"","","Sporadic E openings need separate evidence.")
    ];
    public IReadOnlyList<Hour> Hours(DateTimeOffset start, Station station)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(station.Zone);
        var utc = new DateTimeOffset(start.UtcDateTime.Date,TimeSpan.Zero).AddHours(start.UtcDateTime.Hour);
        return Enumerable.Range(0,24).Select(i =>
        {
            var time = utc.AddHours(i);
            int h = time.Hour;
            int first = h switch { < 2 => 2, < 9 => 3, < 12 => 2, < 15 => 0, < 22 => 1, _ => 2 };
            if (station.Destination == "Regional") first = h is >= 11 and < 22 ? 2 : 3;
            var values = Bands.Select((_,j) => j >= 4 || station.Destination == "Nearby"
                ? Outlook.Unrated : first == j ? Outlook.First : Math.Abs(first-j)==1 ? Outlook.Possible : Outlook.Weak).ToArray();
            return new Hour(TimeZoneInfo.ConvertTime(time, zone), values);
        }).ToArray();
    }

    public static (int Index,int End)? Next(IReadOnlyList<Hour> hours, int selected)
    {
        for (int i = selected+1; i < hours.Count; i++)
        {
            int best = Array.IndexOf(hours[i].Values,Outlook.First);
            if (best < 0 || hours[selected].Values[best] == Outlook.First) continue;
            int end = i+1;
            while (end < hours.Count && hours[end].Values[best] == Outlook.First) end++;
            return (i,end);
        }
        return null;
    }
}

