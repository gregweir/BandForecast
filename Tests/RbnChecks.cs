using BandForecast.Core;
using System.Net;
using System.Net.Http.Headers;

internal static class RbnChecks
{
    private sealed class Limited : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Count++;
            if(request.Method!=HttpMethod.Get || request.RequestUri?.AbsoluteUri!=HamQth.Endpoint ||
                request.Headers.CacheControl!=null || request.Content!=null || request.Headers.Authorization!=null)
                throw new Exception("Unexpected RBN request");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {Headers={RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromMinutes(47))}});
        }
    }
    public static void Run(Action<bool,string> check,DateTimeOffset now)
    {
        check(new Uri(HamQth.Endpoint).Query=="?bands=160M,80M,60M,40M,30M,20M,17M,15M,12M,10M,6M&maxAge=900&include=locations",
            "HamQTH common query without route, station or identifier");
        check(!RbnSchedule.Needed(true,false,false) && RbnSchedule.Needed(false,false,false) &&
              RbnSchedule.Needed(true,true,false) && RbnSchedule.Needed(true,false,true),"RBN minimized idle pause, alerts and reminders");
        var state=RbnSchedule.AfterCheck(now,-1);
        var random=new Random(136);
        var starts=Enumerable.Range(0,1000).Select(_=>RbnSchedule.DispatchDelayMs(random,true)).ToArray();
        check(starts.All(x=>x is >0 and <=120000) && starts.Max()>110000 && starts.Min()<5000 &&
            Enumerable.Range(0,1000).All(_=>RbnSchedule.DispatchDelayMs(random,false) is >0 and <=5000),
            "Automatic RBN launches spread over two minutes, manual checks within five seconds");
        check(state.Next==now.AddMinutes(2) && RbnSchedule.AfterCheck(now,100).Next==now.AddSeconds(140),"RBN stagger and minimum interval");
        using var handler=new Limited();
        using var client=new HttpClient(handler);
        try {HamQth.Fetch(client,default).GetAwaiter().GetResult();throw new Exception("Expected 429");}
        catch(RbnResponseError ex)
        {
            check(handler.Count==1 && state.Failed(now,ex,0).Next==now.AddMinutes(47),"HamQTH 429 delta, no immediate retries");
        }
        check(state.Failed(now,new RbnResponseError(HttpStatusCode.TooManyRequests,null),0).Next==now.AddMinutes(15),"429 floor");
        check(state.Failed(now,new RbnResponseError(HttpStatusCode.ServiceUnavailable,new(now.AddHours(3))),4).Next==now.AddHours(3).AddSeconds(4),"503 date beats client cap");
        check(state.Failed(now,new RbnResponseError(HttpStatusCode.Forbidden,null),0).Next==now.AddHours(1),"RBN denied requests slow down");
        foreach(var minutes in new[]{4,8,16,32,60,60})
        {
            state=state.Failed(now,new IOException(),0);
            check(state.Next==now.AddMinutes(minutes),"RBN failure delay "+minutes);
        }
        check(RbnSchedule.AfterCheck(state.Next,0).Failures==0,"RBN success resets failures");
    }
}
