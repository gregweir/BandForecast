using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, AutomaticDecompression=System.Net.DecompressionMethods.All })
        { Timeout=TimeSpan.FromSeconds(12) };
    private readonly WeatherClient weather;
    private CancellationTokenSource? pending;
    private StackPanel? dashboardWeather;
    private ListeningWeather? shownWeather;
    private StackPanel? report;
    private Button? refresh;
    private string? lastReport;

    private static string Stamp(DateTimeOffset instant) => instant.UtcDateTime.ToString("dd MMM yyyy HH:mm 'UTC'");
    private bool Verified(Feed f) => weather.Recent(f,prefs.Noaa,DateTimeOffset.UtcNow)!=null;
    private string Label(Feed f)
    {
        if(weather[f] is not { } record) return "Unavailable";
        if(record.Stale(f,DateTimeOffset.UtcNow))return "Stale cache";
        if(f==Feed.Bulletins && record.File.Modified is null && prefs.Noaa && !record.FromDisk)
            return "Downloaded • age unknown";
        return Verified(f)?"Recent":"Cached";
    }
    private bool CheckedBulletins => Verified(Feed.Bulletins);

    private Button WeatherButton()
    {
        var button=Btn("NOAA weather",()=>{weatherOpen=true;RenderPage();});
        return prefs.Noaa?button:Hint(button,"Space weather updates are off. Turn on NOAA updates in Settings.");
    }

    private Control WeatherCard()
    {
        dashboardWeather=Stack(3);
        shownWeather=null;
        DrawSummary();
        var card=Card(dashboardWeather,Paint(Dark?"193B43":"E0EFEE"));
        card.Padding=new Avalonia.Thickness(12,8);
        return card;
    }

    private void DrawSummary()
    {
        if(dashboardWeather==null)return;
        var summary=ListeningWeather.For(weather,prefs.Noaa,pending!=null,DateTimeOffset.UtcNow);
        if(summary==shownWeather)return;
        shownWeather=summary;
        var lines=dashboardWeather.Children;
        lines.Clear();
        lines.Add(Text("NOAA   /   "+summary.Headline,14,Accent,true));
        lines.Add(Text(summary.Explanation,13,Ink));
        var readings=Stack(3);
        if(summary.Kp is {} kp)
            readings.Children.Add(Hint(Text($"Kp estimate {kp.Value:0.##}/9   •   {kp.SourceTime.UtcDateTime:dd MMM HH:mm} UTC",12,Muted),
                "Kp measures global magnetic disturbance. Higher values mean more disturbance. It cannot say whether your route is open."));
        if(summary.Flux is {} flux)
            readings.Children.Add(Hint(Text($"Solar flux {flux.Value:0.##} sfu   •   {flux.SourceTime.UtcDateTime:dd MMM HH:mm} UTC",12,Muted),
                "Daily solar radio output in solar flux units. A single reading cannot tell you which band to use."));
        if(summary.Notice!="")
        {
            var note=Text(summary.Notice,13,summary.Warning?Paint(Dark?"FFD496":"884609"):Muted,summary.Warning);
            lines.Add(summary.Warning?Hint(note,"A warning describes what could happen during a time window, even when the latest reading is low. Open NOAA weather for the full message."):note);
        }
        lines.Add(Text("Global readings only. Planner unchanged.",12,Muted));
        if(readings.Children.Count>0)
            lines.Add(new Expander{Header="Solar and magnetic readings",Content=readings,
                HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch});
    }

    private async Task UpdateWeather(bool manual)
    {
        if(pending!=null){DrawWeather();return;}
        if(prefs.Noaa && WindowState!=WindowState.Minimized && Enum.GetValues<Feed>().Any(weather.Due))
        {
            using var cancel=new CancellationTokenSource();
            pending=cancel;
            DrawWeather();
            try {await weather.RefreshAsync(manual,cancel.Token);}
            finally {pending=null;}
            if(!IsVisible)return;
            lastReport=null;
        }
        DrawWeather();
    }

    private Control WeatherPage()
    {
        var body=Stack(9);
        refresh=Btn("Refresh",()=>_=UpdateWeather(true),true);
        body.Children.Add(Pair(Btn("‹  Planner",()=>{weatherOpen=false;RenderPage();}),refresh));
        body.Children.Add(Text(prefs.Noaa
            ? "Readings describe recent conditions. A warning describes what could happen, even when the current reading is low. Neither changes the planner."
            : "Updates off. Enable NOAA in Settings. Saved data is for reference only.",13,Muted));
        report=Stack(9);
        body.Children.Add(report);
        lastReport=null;
        DrawWeather();
        return body;
    }
    private void DrawWeather()
    {
        if(editing)return;
        if(!weatherOpen)
        {
            DrawSummary();
            return;
        }
        if(report==null || refresh==null)return;
        refresh.IsEnabled=prefs.Noaa && pending==null && Enum.GetValues<Feed>().Any(weather.Due);
        refresh.Content=pending!=null?"Checking…":"Refresh";
        var now=DateTimeOffset.UtcNow;
        var alerts=weather[Feed.Bulletins];
        var entries=(alerts?.Data.Messages??[]).Select(m=>(Message:m,Status:m.Status(now,CheckedBulletins))).ToArray();
        string signature=string.Join(",",Enum.GetValues<Feed>().Select(Label))+string.Join(",",entries.Select(e=>e.Status));
        var wait=prefs.Noaa && pending==null && weather.NextCheck>now
            ? (weather.PauseReason??"Automatic updates are on.")+" Next check around "+Stamp(weather.NextCheck)+".":"";
        signature+=wait;
        if(lastReport==signature)return;
        lastReport=signature;
        report.Children.Clear();
        if(wait!="")report.Children.Add(Text(wait,13,Muted));
        void Metadata(StackPanel block,Feed f)
        {
            if(weather[f] is {} data)
                block.Children.Add(Text("Checked "+Stamp(data.File.Fetched),12,Muted));
            if(weather.Problem(f) is {} issue)block.Children.Add(Text(issue,13,Accent,true));
        }
        var warnings=Stack(5);
        warnings.Children.Add(Text("Bulletins   /   "+Label(Feed.Bulletins),16,Accent,true));
        warnings.Children.Add(Text(CheckedBulletins
            ? "Read issue and validity times below. This list cannot establish an all-clear."
            : "Current warning status unknown. Do not rely on saved bulletins.",13,Ink,true));
        if(alerts?.File.Modified is {} modified)warnings.Children.Add(Text("Feed updated "+Stamp(modified),12,Muted));
        Metadata(warnings,Feed.Bulletins);
        var ordered=entries.OrderByDescending(e=>e.Status is "Within warning window" or "Upcoming warning").ToArray();
        if(ordered.Length!=0)
        {
            var top=ordered[0];
            warnings.Children.Add(Text($"{top.Status}   •   {Stamp(top.Message.Issued)}",12,Accent,true));
            warnings.Children.Add(Text(top.Message.Title,14,Ink,true));
        }
        report.Children.Add(Card(warnings));

        foreach(var f in new[]{Feed.Kp,Feed.Flux})
        {
            var block=Stack(4);
            bool kp=f==Feed.Kp;
            block.Children.Add(Hint(Text((kp?"Estimated Kp":"10.7 cm solar flux")+"   /   "+Label(f),15,Accent,true),kp?"Kp is a global disturbance index from 0 to 9. It does not measure the path to your destination.":"A solar radio measurement in solar flux units (sfu). It cannot tell you whether a particular frequency is open."));
            if(weather[f]?.Data.Reading is {} measurement)
            {
                block.Children.Add(Text(measurement.Value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+(kp?" / 9":" sfu"),21,Ink,true));
                block.Children.Add(Text((kp?"Estimate at ":"Observed ")+Stamp(measurement.SourceTime),13));
            }
            Metadata(block,f);
            block.Children.Add(Text(kp?"Higher Kp means more magnetic disturbance worldwide. Distant signals can fade, especially on routes near the poles.":"Solar flux tracks activity on the Sun that can affect how radio waves return to Earth. A daily reading cannot confirm that a band is open.",13,Muted));
            report.Children.Add(Card(block));
        }
        report.Children.Add(Text($"SWPC messages   /   {ordered.Length}",16,Accent,true));
        foreach(var (m,status) in ordered)
        {
            var block=Stack(5);
            block.Children.Add(Text(status+"   •   "+Stamp(m.Issued),12,Accent,true));
            block.Children.Add(Text(m.Title,14,Ink,true));
            if(m.From is {} from)block.Children.Add(Text("From "+Stamp(from),12,Muted));
            if(m.Until is {} until)block.Children.Add(Text("Until "+Stamp(until),12,Muted));
            block.Children.Add(new Expander{Header="Original   /   "+m.Code+"  "+m.Serial,Content=Text(m.Message,13)});
            report.Children.Add(Card(block));
        }
        report.Children.Add(Text("Source   /   NOAA Space Weather Prediction Center\nservices.swpc.noaa.gov   •   Times in UTC",12,Muted));
    }
}
