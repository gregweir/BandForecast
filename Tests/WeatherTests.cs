using BandForecast.Core;
using System.Text.Json;

internal static class WeatherTests
{
    private sealed class Clock(DateTimeOffset instant) : TimeProvider
    {
        public DateTimeOffset Now=instant;
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Replay(Dictionary<string,string> payload) : HttpMessageHandler
    {
        public List<string> Requests=new();
        public bool Offline;
        public bool Unchanged;
        public int Conditional;
        public System.Net.Http.Headers.RetryConditionHeaderValue? Retry;
        public DateTimeOffset? Modified;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            string url=request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if(request.Method!=HttpMethod.Get || request.Content!=null || request.Headers.Authorization!=null ||
                request.Headers.Contains("Cookie") || request.Headers.Referrer!=null)
                throw new Exception("Unexpected NOAA request details");
            if(request.Headers.IfModifiedSince!=null)Conditional++;
            if(Retry!=null)return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
                {Headers={RetryAfter=Retry}});
            if(Unchanged)return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotModified));
            if(Offline)throw new HttpRequestException();
            var content=new StringContent(payload[url]);
            content.Headers.LastModified=Modified;
            return Task.FromResult(new HttpResponseMessage {Content=content});
        }
    }
    public static async Task Run(Action<bool,string> check)
    {
        static Task Instant(int ms,CancellationToken token)=>Task.CompletedTask;
        var clock=new Clock(new DateTimeOffset(2026,12,23,12,0,0,TimeSpan.Zero));
        var start=clock.Now;
        var before=new SampleForecast().Hours(start,new Station());
        var root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        var warning=new {product_id="K04",issue_datetime="2026-12-23 11:10:20.100",
            message="Space Weather Message Code: WARK04\r\nSerial Number: 10\nWARNING: Test only\nValid From: 2026 Dec 23 1100 UTC\nValid To: 2026 Dec 23 1300 UTC"};
        var cancel=new {product_id="K04",issue_datetime="2026-12-23 11:45:00.000",
            message="Space Weather Message Code: WARK04\nSerial Number: 11\nCANCEL WARNING: Test\nCancel Serial Number: 10"};
        var body=new Dictionary<string,string>
        {
            [Swpc.Url(Feed.Flux)]="""[{"time_tag":"2026-12-22T20:00:00","flux":87}]""",
            [Swpc.Url(Feed.Kp)]="""[{"time_tag":"2026-12-23T11:56:00","estimated_kp":1.33},{"time_tag":"2026-12-23T11:55:00","estimated_kp":2}]""",
            [Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning,warning with {issue_datetime="2026-12-23 11:10:20.106"}})
        };
        var replay=new Replay(body);
        using var http=new HttpClient(replay);
        var client=new WeatherClient(http,root,clock,Instant);
        client.Load();
        check(replay.Requests.Count==0,"cache load is offline");
        await client.RefreshAsync(false,default);
        check(replay.Requests.Count==3 && replay.Requests.All(url=>url.StartsWith("https://services.swpc.noaa.gov/") && !url.Contains('?')),"three fixed global NOAA URLs");
        check(client[Feed.Kp]?.Data.Reading?.Value==1.33 && client[Feed.Flux]?.Data.Reading?.Value==87,"latest measurement by source time");
        var m=client[Feed.Bulletins]!.Data.Messages.Single();
        check(m.Status(start,true)=="Within warning window" && m.Status(start,false)=="History only" && m.Status(start.AddHours(1),true)=="Expired","deduplication, warning validity and expiry");
        var extended=warning with {issue_datetime="2026-12-23 11:55:00.000",
            message="Space Weather Message Code: WARK04\nSerial Number: 12\nEXTENDED WARNING: Test\nExtension to Serial Number: 10\nValid From: 2026 Dec 23 1100 UTC\nNow Valid Until: 2026 Dec 23 1400 UTC"};
        var chain=Swpc.Parse(Feed.Bulletins,new Download(start,null,JsonSerializer.Serialize(new[]{warning,extended}))).Messages;
        check(chain.Last().Superseded && chain.First().Status(start.AddHours(1),true)=="Within warning window","warning extension replaces original");
        await client.RefreshAsync(false,default);
        check(replay.Requests.Count==3,"refresh cadence");
        body[Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning,cancel});
        clock.Now=start.AddMinutes(10);
        await client.RefreshAsync(false,default);
        check(client[Feed.Bulletins]!.Data.Messages.Last().Cancelled && replay.Requests.Count==5,"cancellation by code and serial, no unnecessary flux polling");
        var reloaded=new WeatherClient(http,root,clock,Instant);
        reloaded.Load();
        check(reloaded[Feed.Kp] is {FromDisk:true} && reloaded[Feed.Flux]!.File.Fetched==start,"restart preserves retrieval time");
        replay.Offline=true;
        clock.Now=start.AddMinutes(26);
        await reloaded.RefreshAsync(true,default);
        check(reloaded[Feed.Bulletins]!.Stale(Feed.Bulletins,clock.Now) && reloaded.Problem(Feed.Bulletins)!=null && !reloaded[Feed.Flux]!.Stale(Feed.Flux,clock.Now),"independent cache expiry and outage");
        check(replay.Requests.Count==6,"NOAA offline stops the batch at the first failed request");
        replay.Offline=false;
        clock.Now=start.AddHours(7);
        body[Swpc.Url(Feed.Kp)]="""[{"time_tag":"2026-12-25T09:00:00","estimated_kp":8}]""";
        body[Swpc.Url(Feed.Bulletins)]="broken";
        await reloaded.RefreshAsync(true,default);
        check(reloaded[Feed.Kp]!.File.Fetched==start.AddMinutes(10) && reloaded[Feed.Bulletins]!.Data.Messages.Length==2 && reloaded[Feed.Flux]!.File.Fetched==clock.Now,"future and malformed data preserve only affected caches");
        clock.Now=start.AddDays(2);
        await reloaded.RefreshAsync(true,default);
        check(reloaded[Feed.Flux]!.Stale(Feed.Flux,clock.Now),"old observation remains stale after fresh fetch");
        File.WriteAllText(Path.Combine(root,"Flux-v1.json"),"{");
        var corrupted=new WeatherClient(http,root,clock,Instant);
        corrupted.Load();
        check(corrupted[Feed.Flux]==null && corrupted[Feed.Kp]!=null,"isolate corrupt cache files");
        var after=new SampleForecast().Hours(start,new Station());
        check(before.Zip(after).All(pair=>pair.First.Values.SequenceEqual(pair.Second.Values)),"weather never changes planner");

        clock.Now=start;
        replay.Modified=start;
        var policy=new SwpcSchedule();
        foreach(int pause in new[]{10,20,40,80,160,240,240})
        {
            var now=policy.Hold==default?start:policy.Hold;
            policy.Success(Feed.Bulletins,now);
            policy.Reserve(Feed.Kp,now);
            policy.Fail(Feed.Kp,now,0,System.Net.HttpStatusCode.ServiceUnavailable);
            check(policy.Hold==now.AddMinutes(pause),"NOAA repeated Kp failures back off despite good bulletins "+pause);
        }
        var denied=new SwpcSchedule();
        denied.Fail(Feed.Kp,start,0,System.Net.HttpStatusCode.Forbidden);
        check(denied.Eligible(Feed.Bulletins)==start.AddHours(6),"NOAA 403 pauses other products");
        var throttled=new SwpcSchedule();
        throttled.Fail(Feed.Flux,start,0,System.Net.HttpStatusCode.TooManyRequests);
        check(throttled.Eligible(Feed.Kp)==start.AddMinutes(30),"NOAA 429 minimum pause");
        var limitedPath=Path.Combine(root,"limited");
        WeatherClient Restart()
        {
            var instance=new WeatherClient(http,limitedPath,clock,Instant);
            instance.Load();
            return instance;
        }
        replay.Requests.Clear();
        replay.Retry=new(TimeSpan.FromHours(2));
        var limited=Restart();
        await limited.RefreshAsync(true,default);
        await limited.RefreshAsync(true,default);
        clock.Now=start.AddMinutes(119);
        await Restart().RefreshAsync(true,default);
        check(replay.Requests.Count==1 && limited.NextCheck>=start.AddHours(2),"NOAA 429 stops all feeds across manual refresh and restart");
        clock.Now=start.AddHours(3);
        replay.Retry=new(start.AddHours(10));
        await Restart().RefreshAsync(false,default);
        check(replay.Requests.Count==2 && Restart().NextCheck>=start.AddHours(10),"NOAA Retry-After date honoured");
        replay.Retry=null;
        clock.Now=start;
        var path=Path.Combine(root,"validation");
        replay.Requests.Clear();
        var validator=new WeatherClient(http,path,clock,Instant);
        body[Swpc.Url(Feed.Kp)]="""[{"time_tag":"2026-12-23T11:56:00","estimated_kp":1.33}]""";
        body[Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning});
        var competing=new WeatherClient(http,path,clock,Instant);
        await validator.RefreshAsync(true,default);
        await competing.RefreshAsync(true,default);
        await validator.RefreshAsync(true,default);
        check(replay.Requests.Count==3 && competing[Feed.Kp] is {FromDisk:true},"NOAA duplicate window and manual refresh suppressed");
        clock.Now=start.AddMinutes(10);
        using(var held=new FileStream(Path.Combine(path,"weather.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            await competing.RefreshAsync(true,default);
        check(replay.Requests.Count==3 && competing.PauseReason!=null,"NOAA busy lock suppresses second request");
        replay.Unchanged=true;
        var reader=new WeatherClient(http,path,clock,Instant);
        reader.Load();
        await reader.RefreshAsync(false,default);
        check(replay.Conditional==2 && replay.Requests.Count==5 && reader[Feed.Kp]!.File.Fetched==clock.Now &&
            reader[Feed.Kp]!.Data.Reading!.SourceTime==start.AddMinutes(-4) &&
            reader.Recent(Feed.Bulletins,true,clock.Now)!=null,"NOAA 304 revalidates only due feeds and preserves source time");
        clock.Now=start.AddMinutes(21);
        await reader.RefreshAsync(false,default);
        check(reader.Recent(Feed.Bulletins,true,clock.Now)==null && reader.Recent(Feed.Kp,true,clock.Now)==null,
            "NOAA 304 never makes stale observations current");
        replay.Unchanged=false;
        clock.Now=start;
        var live=new WeatherClient(http,Path.Combine(root,"dashboard"),clock,Instant);
        ListeningWeather View(bool enabled=true)=>ListeningWeather.For(live,enabled,false,clock.Now);
        async Task SetKp(double value)
        {
            if(live[Feed.Kp]!=null)clock.Now=clock.Now.AddMinutes(12);
            if(replay.Modified!=null)replay.Modified=clock.Now;
            body[Swpc.Url(Feed.Kp)]=JsonSerializer.Serialize(new[]{new {time_tag=clock.Now,estimated_kp=value}});
            await live.RefreshAsync(true,default);
        }
        body[Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning});
        await SetKp(1.67);
        check(View().Headline.StartsWith("Low") && View().Kp?.SourceTime==start && View().Flux?.Value==87 &&
            View().Warning && View().Notice.Contains("until"),"low estimate and warning remain distinct");
        check(View(false) is {Kp:null,Flux:null,Warning:false},"updates off suppress observations");
        var disk=new WeatherClient(http,Path.Combine(root,"dashboard"),clock,Instant);
        disk.Load();
        check(ListeningWeather.For(disk,true,false,start) is {Kp:null,Flux:null,Warning:false},"disk cache cannot imply current conditions");
        body[Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning,cancel});
        await SetKp(4.67);
        check(!View().Warning && View().Headline.StartsWith("Some"),"cancelled warning and sub-storm Kp");
        body[Swpc.Url(Feed.Bulletins)]=JsonSerializer.Serialize(new[]{warning with {message=warning.message.Replace("1100 UTC","1230 UTC").Replace("1300 UTC","1500 UTC")}});
        await SetKp(5);
        check(View().Headline.Contains("storm") && View().Notice.Contains("from"),"storm range and upcoming warning");
        await SetKp(6);
        check(View().Explanation.Contains("fade"),"high latitude listening explanation");
        await SetKp(7);
        check(View().Headline.StartsWith("Strong"),"strong disturbance");
        await SetKp(9);
        check(View().Headline.StartsWith("Extreme"),"extreme disturbance");
        clock.Now=clock.Now.AddMinutes(12);
        replay.Modified=clock.Now;
        body[Swpc.Url(Feed.Kp)]="broken";
        await live.RefreshAsync(true,default);
        check(View() is {Kp:null,Flux:not null,Warning:true},"failed Kp refresh keeps independent warning and flux");
        replay.Modified=null;
        await SetKp(2);
        check(!View().Warning && View().Notice.Contains("unknown"),"unknown bulletin timestamp");
        clock.Now=clock.Now.AddMinutes(21);
        check(View() is {Kp:null,Flux:not null,Warning:false},"old magnetic estimate expires without a new download");

        // Jump the clock without running any timer ticks, then lose the network on wake.
        var originalKp=live[Feed.Kp]!.File.Fetched;
        clock.Now=clock.Now.AddDays(2);
        replay.Requests.Clear();
        replay.Offline=true;
        await live.RefreshAsync(false,default);
        check(View() is {Kp:null,Flux:null,Warning:false} && View().Notice.Contains("unknown") &&
            live[Feed.Kp]!.File.Fetched==originalKp && replay.Requests.Count==1,
            "Offline wake expires NOAA data without changing cached timestamps or replaying missed polls");
        var retryAt=live.NextCheck;
        clock.Now=retryAt.AddSeconds(-1);
        await live.RefreshAsync(true,default);
        check(replay.Requests.Count==1,"Manual refresh respects the offline wake cooldown");
        clock.Now=retryAt;
        replay.Offline=false;
        replay.Modified=clock.Now;
        body[Swpc.Url(Feed.Kp)]=JsonSerializer.Serialize(new[]{new {time_tag=clock.Now,estimated_kp=3}});
        body[Swpc.Url(Feed.Bulletins)]="[]";
        await live.RefreshAsync(false,default);
        await live.RefreshAsync(false,default);
        check(View().Kp?.SourceTime==clock.Now && View().Flux==null && !View().Warning &&
            replay.Requests.Count==4 && replay.Requests.Skip(1).Distinct().Count()==3,
            "Reconnect refreshes each NOAA feed once and keeps old flux out of the summary");
    }
}
