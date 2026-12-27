using System.Globalization;
using System.Text.Json;

namespace BandForecast.Core;

public enum Feed { Flux, Kp, Bulletins }

public record Bulletin(string Product, string Code, string Serial, DateTimeOffset Issued,
    string Title, string Message, DateTimeOffset? From, DateTimeOffset? Until, string Cancels, string Extends)
{
    public bool Cancelled { get; init; }
    public bool Superseded { get; init; }
    public string Status(DateTimeOffset now, bool current)
    {
        if (Cancelled) return "Cancelled";
        if (Superseded) return "Superseded";
        if (Title.StartsWith("CANCEL", StringComparison.OrdinalIgnoreCase)) return "Cancellation";
        if (Until <= now) return "Expired";
        if (!current) return "History only";
        if (!(Title.StartsWith("WARNING:",StringComparison.OrdinalIgnoreCase)
              || Title.StartsWith("EXTENDED WARNING:",StringComparison.OrdinalIgnoreCase))
            || From is null || Until is null || From >= Until) return "Issued bulletin";
        return From > now ? "Upcoming warning" : "Within warning window";
    }

    internal static Bulletin Read(JsonElement item)
    {
        var message = Swpc.Required(item,"message").Trim();
        var lines = message.Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string Field(string key) => lines.FirstOrDefault(l=>l.StartsWith(key,StringComparison.OrdinalIgnoreCase))?[key.Length..].Trim() ?? "";
        DateTimeOffset? Time(string key) => DateTimeOffset.TryParseExact(Field(key),"yyyy MMM dd HHmm 'UTC'",
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal | DateTimeStyles.AllowWhiteSpaces,out var dt) ? dt : null;
        var heading = lines.FirstOrDefault(l=>new[]{"CANCEL","WARNING:","WATCH:","ALERT:","SUMMARY:","EXTENDED WARNING:","CONTINUED ALERT:"}
            .Any(prefix=>l.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)));
        string product=Swpc.Required(item,"product_id");
        var code=Field("Space Weather Message Code:");
        return new(product,code==""?product:code,Field("Serial Number:"),Swpc.Utc(item,"issue_datetime"),
            heading ?? product+" • SWPC message",message,Time("Valid From:"),Time("Now Valid Until:")??Time("Valid To:"),
            Field("Cancel Serial Number:"),Field("Extension to Serial Number:"));
    }
}

public record Reading(DateTimeOffset SourceTime,double Value);
public record WeatherData(Reading? Reading, Bulletin[] Messages);
public record Download(DateTimeOffset Fetched, DateTimeOffset? Modified, string Json);
public record FeedState(WeatherData Data, Download File, bool FromDisk, string? Error=null)
{
    public bool Stale(Feed feed, DateTimeOffset now)
    {
        var source = Data.Reading?.SourceTime ?? File.Modified ?? File.Fetched;
        return source > now || File.Fetched > now || now-source > Swpc.MaxAge(feed)
            || now-File.Fetched > Swpc.MaxAge(feed);
    }
}

public static class Swpc
{
    public static string Url(Feed feed) => "https://services.swpc.noaa.gov/" + (feed switch
    {
        Feed.Flux => "products/summary/10cm-flux.json",
        Feed.Kp => "json/planetary_k_index_1m.json",
        Feed.Bulletins => "products/alerts.json",
        _ => throw new ArgumentOutOfRangeException(nameof(feed))
    });
    public static TimeSpan MaxAge(Feed feed) => TimeSpan.FromMinutes(feed switch
    {
        Feed.Flux => 36*60, Feed.Kp => 20, _ => 15
    });
    public static TimeSpan Interval(Feed feed) => TimeSpan.FromMinutes(feed==Feed.Flux ? 360 : 10);
    internal static string Required(JsonElement row,string key) =>
        row.TryGetProperty(key,out var token) && token.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
        ? text : throw new FormatException("Missing field");
    internal static DateTimeOffset Utc(JsonElement row,string key)
    {
        var text = Required(row,key);
        return DateTimeOffset.ParseExact(text,
            ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK","yyyy-MM-dd HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    public static WeatherData Parse(Feed feed,Download file)
    {
        using var json=JsonDocument.Parse(file.Json);
        var rows=json.RootElement.EnumerateArray();
        if(feed!=Feed.Bulletins)
        {
            Reading? latest=null;
            foreach(var row in rows)
            {
                var time=Utc(row,"time_tag");
                if(!row.TryGetProperty(feed==Feed.Kp?"estimated_kp":"flux",out var field)
                    || field.ValueKind!=JsonValueKind.Number || !field.TryGetDouble(out var value)
                    || !double.IsFinite(value) || (feed==Feed.Kp ? value is <0 or >9 : value is <=0 or >10000)
                    || time>file.Fetched) continue;
                if(latest==null || latest.SourceTime<time) latest=new(time,value);
            }
            return new(latest??throw new FormatException("No usable measurement"),[]);
        }

        var messages=rows.Select(Bulletin.Read).OrderByDescending(b=>b.Issued)
            .DistinctBy(b=>(b.Product,b.Code,b.Serial,b.Message)).ToArray();
        if(messages.Any(b=>b.Issued>file.Fetched)) throw new FormatException("Future issue");
        var resolved=messages.Select(b=>b with
        {
            Cancelled=b.Serial!="" && messages.Any(c=>c.Issued>=b.Issued && c.Code==b.Code && c.Cancels==b.Serial),
            Superseded=messages.Any(c=>c.Issued>b.Issued && c.Code==b.Code
                && ((b.Serial!="" && c.Extends==b.Serial) ||
                    c.Message.Contains("SUPERSEDES ANY/ALL PRIOR",StringComparison.OrdinalIgnoreCase)))
        }).ToArray();
        return new(null,resolved);
    }
}
