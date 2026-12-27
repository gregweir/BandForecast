using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private HamQth? snapshot;
    private CancellationTokenSource? feedRequest;
    private DateTimeOffset nextPoll;
    private bool feedError;
    private FileStream? rbnLease;
    private string? rbnPaused;
    private readonly HttpClient rbnHttp=CreateRbnClient();

    private static HttpClient CreateRbnClient()
    {
        var client=new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false, UseCookies=false,
            AutomaticDecompression=System.Net.DecompressionMethods.All
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BandForecast/"+typeof(Widget).Assembly.GetName().Version!.ToString(3));
        return client;
    }

    private bool NeedsRbn()=>RbnSchedule.Needed(WindowState==WindowState.Minimized,
        ForecastAlertsEnabled || WatchingFavourites || originalWatch!=null ||
        PendingAlerts.Any(e=>e.Watch!.RequiredMode!="FT8" && e.Watch.MonitoringStation(e,Station)!=null),
        Pending.Any(r=>r.DueUtc<=SessionNow.AddMinutes(3)) || notice!=null);

    private void ReleaseRbn()
    {
        rbnLease?.Dispose();
        rbnLease=null;
        rbnPaused=null;
    }

    private string RbnStatus(DateTimeOffset now)
    {
        if(rbnPaused!=null)return rbnPaused;
        if(nextPoll>now && (feedRequest==null || snapshot==null && !feedError))
        {
            var minutes=(int)Math.Ceiling((nextPoll-now).TotalMinutes);
            var when=minutes==1?"within a minute":$"in about {minutes} minutes";
            return (feedError?"Reports unavailable. Retrying ":"Next check ")+when+".";
        }
        return feedError || snapshot!=null?"Reports unavailable. Retrying.":"Checking receivers.";
    }

    private void ToggleFeed()
    {
        prefs=prefs with {Rbn=!prefs.Rbn};
        Save();
        reportProblem=null;
        StopReports();
        if(prefs.Rbn)spotTimer.Start();
        RenderPage();
        FocusReport(rbnSwitch);
        _=PollFeed(manual:true);
    }

    private async Task PollFeed(bool manual=false)
    {
        if(!prefs.Rbn || feedRequest!=null)return;
        if(!NeedsRbn()){ReleaseRbn();return;}
        if(DateTimeOffset.UtcNow<nextPoll)return;
        using var source=new CancellationTokenSource();
        feedRequest=source;
        try
        {
            var starting=rbnLease==null;
            rbnLease??=store.AcquireRbn();
            rbnPaused=null;
            var previous=store.ReadRbnDelay();
            nextPoll=previous.Next;
            feedError=previous.Failures>0;
            if(DateTimeOffset.UtcNow<nextPoll)return;

            // Stagger start and wake-up. Never catch up missed polls.
            var automatic=!manual && (starting || DateTimeOffset.UtcNow-nextPoll>TimeSpan.FromSeconds(15));
            var delay=RbnSchedule.DispatchDelayMs(Random.Shared,automatic);
            nextPoll=DateTimeOffset.UtcNow.AddMilliseconds(delay);
            await Task.Delay(delay,source.Token);
            source.Token.ThrowIfCancellationRequested();
            if(!NeedsRbn()){ReleaseRbn();return;}
            // Reserve before sending so even a crash or quick restart respects spacing.
            nextPoll=DateTimeOffset.UtcNow.AddMinutes(2);
            store.SaveRbnDelay(previous with {Next=nextPoll});
            source.CancelAfter(TimeSpan.FromSeconds(12));
            RbnSchedule schedule;
            try
            {
                var data=await HamQth.Fetch(rbnHttp,source.Token);
                if(feedRequest!=source)return;
                snapshot=data;
                schedule=RbnSchedule.AfterCheck(DateTimeOffset.UtcNow,Random.Shared.Next(21));
            }
            catch(Exception e) when(e is HttpRequestException or IOException or OperationCanceledException
                or InvalidDataException or System.Text.Json.JsonException or FormatException)
            {
                if(feedRequest!=source)return;
                snapshot=null;
                schedule=previous.Failed(DateTimeOffset.UtcNow,e,Random.Shared.Next(61));
            }
            nextPoll=schedule.Next;
            feedError=schedule.Failures>0;
            store.SaveRbnDelay(schedule);
        }
        catch(OperationCanceledException) when(source.IsCancellationRequested){}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            ReleaseRbn();
            rbnPaused="RBN paused. Close other BandForecast windows or check your settings folder.";
            nextPoll=DateTimeOffset.UtcNow.AddSeconds(15);
        }
        finally
        {
            if(feedRequest==source)
            {
                feedRequest=null;
                UpdateReports();
            }
        }
    }

    private Control FeedControls()
    {
        var box=Stack(6);
        box.Children.Add(Text("Reverse Beacon Network",16,Ink,true));
        if(!prefs.Rbn)box.Children.Add(Text("See signals heard worldwide, right here. Free, no account or extra software. Includes Morse (CW), RTTY and PSK. FT8 isn’t included."));
        rbnSwitch=Btn(prefs.Rbn?"Turn off RBN":"Turn on RBN",ToggleFeed,!prefs.Rbn);
        Avalonia.Automation.AutomationProperties.SetName(rbnSwitch,prefs.Rbn?"Turn off R B N":"Turn on R B N");
        box.Children.Add(Hint(rbnSwitch,prefs.Rbn?"Tab for reports. F5 for a summary.":
            "Reverse Beacon Network via HamQTH. Checks about every two minutes. The service sees your IP address. Your callsign and grid stay private."));
        box.Children.Add(Text("Checks about every two minutes. Pauses when minimized unless alerts or reminders need reports.",13,Muted));
        if(prefs.Rbn)return box;
        box.Children.Add(Text("Data provided by HamQTH.com. Stays on after restart. HamQTH sees your IP address. Your callsign and grid stay private.",13,Muted));
        box.Children.Add(Text("Help HamQTH by registering and keeping your profile current. This is optional.",13,Muted));
        box.Children.Add(Btn("Register at HamQTH ↗",async ()=>{
            try { if(await Launcher.LaunchUriAsync(new Uri("https://www.hamqth.com/register")))return; }
            catch(Exception) { }
            reportProblem="Visit www.hamqth.com/register in your browser.";
            RenderPage();
        }));
        return Card(box);
    }
}
