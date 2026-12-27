using System.Text.Json;
using System.Globalization;

namespace BandForecast.Core;

// The RBN API groups receiver detections by signal. Resolve calls locally and retain only approximate grid centres.
public sealed record HamQth(DateTimeOffset AsOf, IReadOnlyList<SpotReport> Signals)
{
    public const string Endpoint="https://www.hamqth.com/api/v2/rbn?bands=160M,80M,60M,40M,30M,20M,17M,15M,12M,10M,6M&maxAge=900&include=locations";
    public bool IsFresh(DateTimeOffset now)=>now>=AsOf && now-AsOf<TimeSpan.FromMinutes(3);
    public SpotReport[] Recent(DateTimeOffset now,ReceptionRoute? route=null)=>IsFresh(now)
        ? Signals.Where(s=>s.Utc<=now && now-s.Utc<TimeSpan.FromMinutes(15) && (route==null || route.Matches(s))).ToArray() : [];

    public static async Task<HamQth> Fetch(HttpClient http,CancellationToken ct)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,Endpoint);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!response.IsSuccessStatusCode)
            throw new RbnResponseError(response.StatusCode,response.Headers.RetryAfter);
        var date=response.Headers.Date ?? throw new InvalidDataException("Missing server time");
        await response.Content.LoadIntoBufferAsync(4*1024*1024,ct);
        var bytes=await response.Content.ReadAsByteArrayAsync(ct);
        return Parse(bytes,date,DateTimeOffset.UtcNow);
    }

    public static HamQth Parse(byte[] bytes,DateTimeOffset date,DateTimeOffset now)
    {
        if(date>now.AddSeconds(30) || date<=now.AddMinutes(-3))throw new InvalidDataException("Check server time");
        var asOf=(date>now?now:date).ToUniversalTime();
        using var doc=JsonDocument.Parse(bytes);
        if(doc.RootElement.ValueKind!=JsonValueKind.Object || !doc.RootElement.TryGetProperty("spots",out var spots)
            || spots.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Missing signals");
        var sites=new Dictionary<string,(Point Centre,bool Receiver)>(StringComparer.OrdinalIgnoreCase);
        if(doc.RootElement.TryGetProperty("locations",out var places) && places.ValueKind==JsonValueKind.Array)
        {
            foreach(var place in places.EnumerateArray())
            {
                var call=ReceptionRoute.Field(place,"call");
                var source=ReceptionRoute.Field(place,"source");
                if(string.IsNullOrEmpty(call) || source is not ("skimmer" or "callbook"))continue;
                if(ReceptionRoute.Centre(ReceptionRoute.Field(place,"grid")) is Point centre)
                    sites[call]=(centre,source=="skimmer");
            }
        }
        ReceptionSites? Locate(JsonElement item)
        {
            if(!sites.TryGetValue(ReceptionRoute.Field(item,"dxcall")??"",out var tx)
                || !item.TryGetProperty("skimmers",out var receivers) || receivers.ValueKind!=JsonValueKind.Array)return null;
            var heard=new HashSet<Point>();
            foreach(var node in receivers.EnumerateArray())
                if(sites.TryGetValue(ReceptionRoute.Field(node,"call")??"",out var rx) && rx.Receiver)
                    heard.Add(rx.Centre);
            return heard.Count==0?null:new(tx.Centre,heard.ToArray());
        }
        var result=new List<SpotReport>();
        foreach(var item in spots.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object ||
                !item.TryGetProperty("age",out var a) || a.ValueKind!=JsonValueKind.Number ||
                !a.TryGetInt32(out var age) || age<0 || age>=900 ||
                !item.TryGetProperty("freq",out var f) || f.ValueKind!=JsonValueKind.Number ||
                !f.TryGetDecimal(out decimal khz) || khz is <1800 or >54000 ||
                !item.TryGetProperty("band",out var b) || b.ValueKind!=JsonValueKind.String ||
                !item.TryGetProperty("mode",out var m) || m.ValueKind!=JsonValueKind.String ||
                m.GetString() is not ("CW" or "RTTY" or "PSK31" or "PSK63"))continue;
            int band=Privileges.Bands.FirstOrDefault(v=>b.GetString()==v.ToString(CultureInfo.InvariantCulture)+"M");
            int hz=(int)decimal.Round(khz*1000);
            var allocation=Privileges.Allocation(band);
            if(!allocation.CentresHz.Contains(hz) && !allocation.Ranges.Any(r=>r.LowHz<=hz && r.HighHz>=hz))continue;
            result.Add(new(band,m.GetString()!,hz,asOf.AddSeconds(-age)){Sites=Locate(item)});
        }
        return new(asOf,result.OrderByDescending(x=>x.Utc).ToArray());
    }
}
