using System.Text.Json;

namespace BandForecast.Core;

// Only this four-character field can enter the subscription. Never fall back
// to a broader topic when the user's area is missing or invalid.
public sealed class Ft8Area
{
    public string Code {get;}
    public string Topic => $"pskr/filter/v2/+/FT8/+/+/+/{Code}/+/+";
    public Ft8Area(string grid)
    {
        _=Point.Grid(grid);
        Code=grid.Trim()[..4].ToUpperInvariant();
    }
    public bool Includes(string? locator)=>locator!=null &&
        locator.StartsWith(Code,StringComparison.OrdinalIgnoreCase) && ReceptionRoute.Centre(locator)!=null;
}

// Keep grid centres in memory only. No callsigns or original locators.
public sealed class Ft8Window(Ft8Area? area=null)
{
    private readonly Dictionary<long,SpotReport> spots=new();

    public bool Add(ReadOnlyMemory<byte> packet,DateTimeOffset now)
    {
        if(packet.Length is 0 or >4096)return false;
        try
        {
            using var doc=JsonDocument.Parse(packet);
            var row=doc.RootElement;
            if(row.ValueKind!=JsonValueKind.Object || !row.TryGetProperty("md",out var mode)
                || mode.ValueKind!=JsonValueKind.String || !mode.ValueEquals("FT8"))return false;
            static long Number(JsonElement obj,string key)=>obj.TryGetProperty(key,out var v)
                && v.ValueKind==JsonValueKind.Number && v.TryGetInt64(out var n)?n:-1;
            var id=Number(row,"sq");
            var hz=Number(row,"f");
            var time=Number(row,"t_tx");
            if(time<=0)time=Number(row,"t");
            if(id<=0 || hz is <1800000 or >54000000 || time<=now.ToUnixTimeSeconds()-900
                || time>now.ToUnixTimeSeconds())return false;
            var band=Privileges.Bands.FirstOrDefault(m=>{
                var range=Privileges.Allocation(m);
                return range.CentresHz.Contains((int)hz) || range.Ranges.Any(r=>hz>=r.LowHz && hz<=r.HighHz);
            });
            if(band==0)return false;
            var tx=ReceptionRoute.Centre(ReceptionRoute.Field(row,"sl"));
            var receiver=ReceptionRoute.Field(row,"rl");
            if(area!=null && !area.Includes(receiver))return false;
            var rx=ReceptionRoute.Centre(receiver);
            lock(spots)
            {
                if(spots.Count>=16384)return false;
                return spots.TryAdd(id,new(band,"FT8",(int)hz,DateTimeOffset.FromUnixTimeSeconds(time))
                {
                    Sites=tx.HasValue && rx.HasValue?new(tx.Value,[rx.Value]):null
                });
            }
        }
        catch(JsonException){return false;}
    }

    public SpotReport[] Recent(DateTimeOffset now,ReceptionRoute? route=null)
    {
        lock(spots)
        {
            foreach(var item in spots.Where(p=>p.Value.Utc>now || now-p.Value.Utc>=TimeSpan.FromMinutes(15)).ToArray())
                spots.Remove(item.Key);
            return spots.Values.Where(s=>route==null || route.Matches(s)).OrderByDescending(r=>r.Utc).ToArray();
        }
    }
}
