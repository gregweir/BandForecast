using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private sealed record FavouriteLink(string Destination,ReceptionRoute? FavouriteRoute);
    private FavouriteLink? favouritePreview;

    private Station? AlertDestination(AlertEntry entry)=>
        AlertDestination(new FavouriteLink(entry.Destination,entry.FavouriteRoute));

    private Station? AlertDestination(FavouriteLink entry)
    {
        if(entry.FavouriteRoute==null)return null;
        return prefs.Favourites?.Select(f=>f.Apply(Station)).FirstOrDefault(target=>
            entry.FavouriteRoute==ReceptionRoute.For(target) && RouteLabel(target)==entry.Destination);
    }

    private Control FavouriteShortcut(AlertEntry entry,Action? opened=null)=>
        FavouriteShortcut(new FavouriteLink(entry.Destination,entry.FavouriteRoute),opened);

    private Control FavouriteShortcut(FavouriteLink entry,Action? opened)
    {
        var target=AlertDestination(entry);
        if(target==null)return Text(entry.FavouriteRoute?.Home!=BandForecast.Core.Point.Grid(Station.Grid)?
            "This alert was for a different listening location.":"This destination is no longer in Favourites.",13,Muted);
        var panel=Stack(3);
        var same=target==Station;
        var button=Btn(same?"View now":"Switch to favourite",()=>
        {
            if(editing || pickingFavourite || setupOpen)
            {
                panel.Children.Clear();
                panel.Children.Add(Text("Finish your edits, then open this favourite in Alert history.",13,Muted));
                return;
            }
            var next=AlertDestination(entry);
            if(next==null)
            {
                panel.Children.Clear();
                panel.Children.Add(Text("This favourite is no longer available for your location.",13,Muted));
                return;
            }
            opened?.Invoke();
            var keyboard=historyOpen && FocusManager?.GetFocusedElement() is Button;
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            Activate();
            historyOpen=activityOpen=confirmClear=rulesOpen=weatherOpen=guideOpen=resumeOpen=favouritesOpen=false;
            favouritePreview=null;
            focusFirstDial=keyboard;
            if(next==Station)ResetTime();
            else if(RouteAlertChanges.Compare(PendingAlerts,Station,next).Any)
            {
                focusFirstDial=false;
                favouritePreview=entry;
            }
            else {SwitchDashboardRoute(next,false,true,fromPopup:opened!=null);return;}
            RenderPage();
        },true);
        Avalonia.Automation.AutomationProperties.SetName(button,same || opened!=null?$"View {entry.Destination} now":$"Switch to favourite. {entry.Destination}.");
        panel.Children.Add(Hint(button,"See this destination for the current hour. The band and reports may have changed."));
        return panel;
    }

    private readonly FavouriteAlerts favouriteAlerts=new();
    private CancellationTokenSource? favouriteScan;
    private readonly Dictionary<Request,DateTimeOffset> failedPicks=new();
    private string? ModeFilterPause(bool enabled)=>!enabled?null:Listening.Canonical(Station.Mode) switch
    {
        "CW"=>prefs.Rbn?null:"Turn on RBN in Heard recently for CW.",
        "FT8"=>prefs.Ft8?null:"Turn on FT8 in Heard recently.",
        _=>"Only FT8 and CW can be confirmed. Change mode or untick the mode filter."
    };
    private bool WatchingFavourites=>prefs.AlertFavourites && ModeFilterPause(prefs.FavouriteModeOnly)==null && prefs.Experimental &&
        prefs.Favourites is {Length:>0} && ShowRouteActivity && !demoReports;

    private void StopFavouriteScan()
    {
        favouriteScan?.Cancel();
        favouriteScan=null;
        favouriteAlerts.Pause();
    }

    private Control FavouriteAlertControl()
    {
        var panel=Stack(2);
        var toggle=new CheckBox{Content="Alert me for favourites",IsChecked=prefs.AlertFavourites};
        var modeOnly=new CheckBox{Content="Only when my mode is heard",IsChecked=prefs.FavouriteModeOnly};
        var detail=Text("",13,Muted);
        void Describe()
        {
            modeOnly.IsVisible=prefs.AlertFavourites;
            detail.Text=!prefs.AlertFavourites?"Only when a nearby receiver hears the promising band.":
                !prefs.Experimental?"Paused. Choose Use predictions.":
                ModeFilterPause(prefs.FavouriteModeOnly) is {} reason?"Paused. "+reason:
                !ShowRouteActivity?"Paused. Enable FT8 or RBN in Heard recently.":
                prefs.FavouriteModeOnly?$"Only {Listening.Canonical(Station.Mode)} heard on the predicted band in the last 15 min. Weak predictions stay quiet.":
                "Watching for promising bands heard nearby while the app is open. Alerts are at least 30 minutes apart.";
        }
        void SaveOptions()
        {
            var updated=prefs with {AlertFavourites=toggle.IsChecked==true,FavouriteModeOnly=modeOnly.IsChecked==true};
            store.Write(updated);
            if(store.Warning!=null)
            {
                toggle.IsChecked=prefs.AlertFavourites;
                modeOnly.IsChecked=prefs.FavouriteModeOnly;
                detail.Text=store.Warning;
                return;
            }
            StopFavouriteScan();
            prefs=updated;
            SyncAlertTimer();
            if(showingFavourite)notice?.Close();
            Describe();
        }
        toggle.Click+=(_,_)=>SaveOptions();
        modeOnly.Click+=(_,_)=>SaveOptions();
        Describe();
        panel.Children.Add(toggle);
        panel.Children.Add(Hint(modeOnly,"Requires a nearby FT8 report or a CW report from RBN on the predicted band. This only affects favourite alerts."));
        panel.Children.Add(detail);
        return panel;
    }

    private CurrentRouteReports ReportsFor(Station target,DateTimeOffset now)=>
        CurrentRouteReports.Read(target,now,prefs.Ft8,ft8?.Current,prefs.Rbn,snapshot);

    // Check existing feeds locally. Run the model only for routes with relevant recent activity.
    private async Task CheckFavouriteAlerts()
    {
        if(!WatchingFavourites || favouriteScan!=null || comparingFavourites!=null || notice!=null)return;
        using var source=new CancellationTokenSource();
        favouriteScan=source;
        var token=source.Token;
        var station=Station;
        var list=prefs.Favourites!;
        var hour=SessionNow.ToUnixTimeSeconds()/3600;
        var sunspots=prefs.Sunspots;
        try
        {
            foreach(var item in list)
            {
                var target=item.Apply(station);
                var key=new Request(target,hour,sunspots);
                var now=SessionNow;
                var reports=ReportsFor(target,now);
                FavouritePick? pick=null;
                if(key==requested)
                {
                    if(plan!=null)pick=FavouritePick.From(plan,target);
                }
                else if(!favouritePicks.TryGetValue(key,out pick) &&
                    reports.Bands.Any(m=>(!prefs.FavouriteModeOnly || m.MatchesMode(target.Mode)) &&
                        ExperimentalPlan.Bands.Any(b=>b.Metres==m.Metres)) &&
                    (!failedPicks.TryGetValue(key,out var retry) || retry<=now))
                {
                    try
                    {
                        var prediction=await RunPrediction(key,token);
                        if(token.IsCancellationRequested)return;
                        pick=FavouritePick.From(prediction,target);
                        favouritePicks[key]=pick;
                    }
                    catch(Exception ex) when(PredictionFailure(ex))
                    {
                        if(token.IsCancellationRequested)return;
                        failedPicks[key]=now.AddMinutes(5);
                    }
                    now=SessionNow;
                    reports=ReportsFor(target,now);
                }
                if(token.IsCancellationRequested || !WatchingFavourites || notice!=null || station!=Station ||
                    list!=prefs.Favourites || hour!=now.ToUnixTimeSeconds()/3600 || sunspots!=prefs.Sunspots)return;
                var previous=prefs.FavouriteEpisodes??[];
                var connected=(!prefs.Ft8 || reports.Ft8Available) && (!prefs.Rbn || reports.RbnAvailable);
                var (episodes,signal)=favouriteAlerts.Check(previous,reports,connected,pick?.Metres,
                    pick?.Weak??true,now,prefs.LastAlertUtc,prefs.FavouriteModeOnly);
                if(episodes==previous)continue;
                var updated=prefs with {FavouriteEpisodes=episodes};
                var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(station.Zone));
                var label=RouteLabel(target);
                if(signal!=null)
                {
                    var entry=new AlertEntry(local,signal.Metres,label,signal.Sources,true,false,
                        FavouriteRoute:ReceptionRoute.For(target),ListeningMode:Listening.Canonical(target.Mode),
                        ModeMatched:signal.MatchesMode(target.Mode));
                    updated=updated with {LastAlertUtc=now,History=entry.Prepend(prefs.History)};
                }
                store.Write(updated);
                if(store.Warning!=null)return;
                prefs=updated;
                if(signal==null)continue;
                confirmClear=false;
                DrawHistory();
                var shortName=label.Length>36?label[..35]+"…":label;
                ShowPopup($"Try {signal.Metres} m from {shortName}",
                    $"{updated.History![0].FavouriteModeSummary()}\nHeard nearby via {signal.Sources}.",
                    false,local,favouriteEntry:updated.History![0]);
                return;
            }
        }
        finally {if(favouriteScan==source)favouriteScan=null;}
    }
}
