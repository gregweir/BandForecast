using System.Text.Json;

namespace BandForecast.Core;

// No station, device identifier or operator settings are accepted at this boundary.
public sealed class WeatherClient(HttpClient http, string directory, TimeProvider clock, Func<int,CancellationToken,Task>? wait=null)
{
    private const int Limit=1024*1024;
    private readonly Dictionary<Feed,FeedState> snapshots=new();
    private SwpcSchedule budget=new();
    private DateTimeOffset localHold;
    private string BudgetFile=>Path.Combine(directory,"schedule-v1.json");
    public DateTimeOffset NextCheck=>Enum.GetValues<Feed>().Min(Eligible);
    private DateTimeOffset Eligible(Feed f)=>budget.Eligible(f)>localHold?budget.Eligible(f):localHold;
    public string? PauseReason {get;private set;}
    private readonly Dictionary<Feed,string> errors=new();
    public FeedState? this[Feed feed] => snapshots.GetValueOrDefault(feed);
    public string? Problem(Feed feed) => errors.GetValueOrDefault(feed);
    public FeedState? Recent(Feed feed,bool enabled,DateTimeOffset now)
    {
        if(!enabled || this[feed] is not {FromDisk:false} data || data.Stale(feed,now)
            || Problem(feed)=="Refresh failed" || (feed==Feed.Bulletins && data.File.Modified==null))
            return null;
        return data;
    }
    public bool Due(Feed feed) => clock.GetUtcNow()>=Eligible(feed);
    private string PathFor(Feed feed)=>Path.Combine(directory,feed+"-v1.json");
    private static bool Recoverable(Exception e) => e is JsonException or IOException or UnauthorizedAccessException
        or HttpRequestException or OperationCanceledException or FormatException or InvalidOperationException
        or ArgumentException or OverflowException;

    private void ReadSchedule()
    {
        if(!File.Exists(BudgetFile))return;
        if(new FileInfo(BudgetFile).Length>8192)throw new FormatException();
        budget=JsonSerializer.Deserialize<SwpcSchedule>(File.ReadAllText(BudgetFile))
            is {Next:not null,Failures:not null} saved?saved:throw new FormatException();
        foreach(var f in budget.Failures.Keys)errors[f]="Refresh failed";
    }
    private static void Write(string path,object data)
    {
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(data));
        File.Move(path+".tmp",path,true);
    }
    public void Load()
    {
        try {ReadSchedule();}catch(Exception e) when(Recoverable(e)){Pause();}

        LoadReadings();
    }

    private void LoadReadings()
    {
        foreach(var feed in Enum.GetValues<Feed>())
        {
            var path=PathFor(feed);
            if(!File.Exists(path))continue;
            try
            {
                if(new FileInfo(path).Length>Limit*6)throw new FormatException();
                var file=JsonSerializer.Deserialize<Download>(File.ReadAllText(path));
                if(file?.Json is null || file.Fetched==default || file.Fetched>clock.GetUtcNow()
                    || file.Modified>file.Fetched)throw new FormatException();
                if(this[feed] is {} local && local.File.Fetched>=file.Fetched)continue;
                snapshots[feed]=new(Swpc.Parse(feed,file),file,true);
                if(!budget.Failures.ContainsKey(feed))errors.Remove(feed);
                // Older versions had no shared schedule. Respect the last retrieval on upgrade.
                if(!budget.Next.ContainsKey(feed))budget.Reserve(feed,file.Fetched);
            }
            catch(Exception e) when(Recoverable(e)){errors[feed]="Unreadable cache";}
        }
    }

    private void Pause()
    {
        localHold=clock.GetUtcNow().AddMinutes(1);
        PauseReason="Updates paused. Another window may be checking NOAA, or the cache folder may be unavailable.";
    }

    // Manual refresh can shorten start-up jitter, never a saved deadline.
    public async Task RefreshAsync(bool manual,CancellationToken token)
    {
        if(token.IsCancellationRequested || NextCheck>clock.GetUtcNow())return;
        try
        {
            Directory.CreateDirectory(directory);
            using var lease=new FileStream(Path.Combine(directory,"weather.lock"),FileMode.OpenOrCreate,
                FileAccess.ReadWrite,FileShare.None);
            PauseReason=null;
            ReadSchedule();
            LoadReadings();
            bool first=true;
            foreach(var feed in new[]{Feed.Bulletins,Feed.Kp,Feed.Flux})
            {
                if(!Due(feed))continue;
                var late=clock.GetUtcNow()-Eligible(feed)>TimeSpan.FromMinutes(1);
                int delay=SwpcSchedule.DelayMs(Random.Shared,first && late,manual || !first);
                await (wait??Task.Delay)(delay,token);
                token.ThrowIfCancellationRequested();
                if(!Due(feed))continue;
                first=false;
                budget.Reserve(feed,clock.GetUtcNow());
                Write(BudgetFile,budget);
                var state=await FetchAsync(feed,token);
                if(token.IsCancellationRequested)return;
                var now=clock.GetUtcNow();
                if(state==null)
                {
                    errors[feed]="Refresh failed";
                    Write(BudgetFile,budget);
                    continue;
                }
                snapshots[feed]=state;
                budget.Success(feed,now);
                errors.Remove(feed);
                Write(BudgetFile,budget);
                try {Write(PathFor(feed),state.File);}
                catch(Exception e) when(Recoverable(e)){errors[feed]="Not saved to disk";}
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e) when(Recoverable(e)){Pause();}
    }

    private async Task<FeedState?> FetchAsync(Feed feed,CancellationToken token)
    {
        try
        {
            var old=this[feed];
            using var request=new HttpRequestMessage(HttpMethod.Get,Swpc.Url(feed));
            request.Headers.IfModifiedSince=old?.File.Modified;
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if(response.StatusCode==System.Net.HttpStatusCode.NotModified && old?.File.Modified!=null)
            {
                // Revalidation does not advance a measurement or bulletin source time.
                return old with {File=old.File with {Fetched=clock.GetUtcNow()},FromDisk=false};
            }
            if(!response.IsSuccessStatusCode)
            {
                budget.Fail(feed,clock.GetUtcNow(),Random.Shared.Next(121),response.StatusCode,response.Headers.RetryAfter);
                return null;
            }
            using var cutoff=CancellationTokenSource.CreateLinkedTokenSource(token);
            cutoff.CancelAfter(TimeSpan.FromSeconds(12));
            await response.Content.LoadIntoBufferAsync(Limit,cutoff.Token);
            var json=await response.Content.ReadAsStringAsync(cutoff.Token);
            var file=new Download(clock.GetUtcNow(),response.Content.Headers.LastModified,json);
            if(file.Modified>file.Fetched || file.Modified<old?.File.Modified)throw new FormatException();
            var data=Swpc.Parse(feed,file);
            if(data.Reading?.SourceTime<old?.Data.Reading?.SourceTime)throw new FormatException();
            return new(data,file,false);
        }
        catch(Exception e) when(Recoverable(e))
        {
            if(!token.IsCancellationRequested)
                budget.Fail(feed,clock.GetUtcNow(),Random.Shared.Next(121),offline:e is HttpRequestException or OperationCanceledException or IOException);
            return null;
        }
    }
}
