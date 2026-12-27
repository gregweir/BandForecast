using System.IO.Compression;
using System.Text;

namespace BandForecast.Core;

public sealed record Town(string Name,string Region,string Grid,string? Country,string Zone)
{
    public string? SuggestedZone=>TimeZoneInfo.TryFindSystemTimeZoneById(Zone,out _) ? Zone : null;
}

public static class TownLookup
{
    private readonly record struct Entry(string Key,string? Alias,string Row);
    private static readonly Lazy<Entry[]> Index=new(Read);
    internal static readonly Dictionary<string,string> Countries=ReadCountries();

    private static Dictionary<string,string> ReadCountries()
    {
        using var data=typeof(TownLookup).Assembly.GetManifestResourceStream("BandForecast.Countries")
            ?? throw new FileNotFoundException("Country directory unavailable");
        using var input=new StreamReader(data);
        var names=new Dictionary<string,string>();
        while(input.ReadLine() is string row)
        {
            var fields=row.Split('\t');
            names.Add(fields[0],fields[1]);
        }
        return names;
    }

    private static string Key(string value)=>string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static Entry[] Read()
    {
        using var data=typeof(TownLookup).Assembly.GetManifestResourceStream("BandForecast.Places")
            ?? throw new FileNotFoundException("Town directory unavailable");
        using var input=new StreamReader(new GZipStream(data,CompressionMode.Decompress));
        var entries=new List<Entry>();
        while(input.ReadLine() is string row)
        {
            var fields=row.Split('\t',3);
            entries.Add(new(Key(fields[0]),fields[1]==""?null:Key(fields[1]),row));
        }
        return entries.ToArray();
    }

    // The file is in descending population order. Exact names precede longer names.
    public static IReadOnlyList<Town> Find(string query)
    {
        var key=Key(query);
        if(key.Length==0)return [];
        var exact=new List<Town>();
        var longer=new List<Town>();
        foreach(var entry in Index.Value)
        {
            if(!entry.Key.StartsWith(key,StringComparison.Ordinal) &&
                entry.Alias?.StartsWith(key,StringComparison.Ordinal)!=true)continue;
            var fields=entry.Row.Split('\t');
            var results=entry.Key==key || entry.Alias==key?exact:longer;
            results.Add(new(fields[0],fields[2],fields[3],Countries.GetValueOrDefault(fields[4]),fields[5]));
        }
        exact.AddRange(longer);
        return exact;
    }
}
