using System.Net;
using System.Net.Http.Headers;

namespace BandForecast.Core;

// Persist the request budget separately from the last good observations.
public sealed record SwpcSchedule
{
    public Dictionary<Feed,DateTimeOffset> Next {get;init;}=new();
    public Dictionary<Feed,int> Failures {get;init;}=new();
    public DateTimeOffset Hold {get;set;}
    public int Outages {get;set;}
    public DateTimeOffset Eligible(Feed feed)=>Next.GetValueOrDefault(feed)>Hold?Next[feed]:Hold;
    public static int DelayMs(Random random,bool automaticStart,bool manual)
        =>random.Next(1,manual?1501:automaticStart?120001:30001);

    public void Reserve(Feed feed,DateTimeOffset now)=>Next[feed]=now+Swpc.Interval(feed);
    public void Success(Feed feed,DateTimeOffset now)
    {
        Reserve(feed,now);
        Failures.Remove(feed);
        Outages=0;
    }
    public void Fail(Feed feed,DateTimeOffset now,int jitter,HttpStatusCode? status=null,
        RetryConditionHeaderValue? retry=null,bool offline=false)
    {
        int count=Failures[feed]=Math.Clamp(Failures.GetValueOrDefault(feed),0,5)+1;
        var service=offline || status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden
            or HttpStatusCode.Unauthorized || (int?)status>=500 || retry!=null;
        // A healthy bulletin check must not reset a streak of Kp throttles.
        if(service)
        {
            Outages=Math.Clamp(Outages,0,5)+1;
            count=Math.Max(count,Outages);
        }
        var minutes=Math.Min(240,10 << (count-1));
        if(status==HttpStatusCode.TooManyRequests)minutes=Math.Max(30,minutes);
        else if((int?)status is >=400 and <500)minutes=Math.Max(360,minutes);
        var hold=TimeSpan.FromMinutes(minutes);
        var requested=retry?.Delta ?? (retry?.Date-now) ?? TimeSpan.Zero;
        if(requested>hold)hold=requested;
        var extra=TimeSpan.FromSeconds(Math.Clamp(jitter,0,120));
        var until=hold>=DateTimeOffset.MaxValue-now-extra?DateTimeOffset.MaxValue:now+hold+extra;
        if(service && until>Hold)Hold=until;
        if(until>Next.GetValueOrDefault(feed))Next[feed]=until;
    }
}
