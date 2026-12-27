using System.Net;
using System.Net.Http.Headers;

namespace BandForecast.Core;

public sealed class RbnResponseError(HttpStatusCode status,RetryConditionHeaderValue? retry)
    : HttpRequestException("HamQTH unavailable",null,status)
{
    public RetryConditionHeaderValue? RetryAfter {get;}=retry;
}

// Shared by all consumers. Store deadlines only, never the reports.
public sealed record RbnSchedule(DateTimeOffset Next,int Failures)
{
    public static bool Needed(bool minimized,bool monitoring,bool reminderSoon)
        =>!minimized || monitoring || reminderSoon;

    // Spread automatic launches and long wake-ups over one polling interval.
    // Even regular timer ticks need sub-tick jitter to avoid aligned bursts.
    public static int DispatchDelayMs(Random random,bool automaticStart)
        =>random.Next(1,automaticStart?120001:5001);

    public static RbnSchedule AfterCheck(DateTimeOffset now,int jitterSeconds)
        =>new(now.AddSeconds(120+Math.Clamp(jitterSeconds,0,20)),0);

    public RbnSchedule Failed(DateTimeOffset now,Exception error,int jitterSeconds)
    {
        var count=Math.Clamp(Failures,0,5)+1;
        var minutes=Math.Min(60,4 << (count-1));
        if(error is HttpRequestException {StatusCode:{} code} && (int)code is >=400 and <500)
            minutes=Math.Max(minutes,(int)code==429?15:60);
        var wait=TimeSpan.FromMinutes(minutes);
        if(error is RbnResponseError {RetryAfter:{} hint})
        {
            var requested=hint.Delta ?? (hint.Date!.Value-now);
            if(requested>wait)wait=requested;
        }
        var extra=TimeSpan.FromSeconds(Math.Clamp(jitterSeconds,0,60));
        var next=wait>=DateTimeOffset.MaxValue-now-extra?DateTimeOffset.MaxValue:now+wait+extra;
        return new(next,count);
    }
}
