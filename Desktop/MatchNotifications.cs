using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private readonly MatchAlerts matchAlerts=new();
    private readonly DispatcherTimer alertTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    private Window? notice;
    private Func<bool>? noticeReady;
    private DateTimeOffset? noticeSessionStart;
    private readonly Queue<Action> wakeNotices=new();
    private readonly DispatcherTimer wakeTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    private void StartNoticeSession(Func<bool> ready)
    {
        noticeReady=ready;
        noticeSessionStart=SessionNow;
        wakeTimer.Tick+=(_,_)=>
        {
            if(notice!=null || !ready())return;
            // The source already committed its watch, reminder or history entry.
            // Only present it here. Rechecking the trigger would lose one-shot items.
            if(wakeNotices.TryDequeue(out var show))show();
            if(wakeNotices.Count==0)wakeTimer.Stop();
        };
        Closed+=(_,_)=>
        {
            wakeTimer.Stop();
            wakeNotices.Clear();
        };
    }
    private Action? readNotice;
    private string? recentNotice;
    private sealed class DeferredSpeech(string words)
    {
        public string Words {get;}=words;
        public bool Earlier {get;set;}
    }
    private readonly List<DeferredSpeech> pendingSpeech=new();
    private DeferredSpeech? latestSpeech;
    private static string SpokenNotice(string text,bool earlier=false)
    {
        var words=System.Text.RegularExpressions.Regex.Replace(text,@"\s*•\s*",", ");
        words=System.Text.RegularExpressions.Regex.Replace(words,@"\b(\d+) m\b","$1 metres");
        return earlier?words.Replace(" metres now,"," metres,"):words;
    }
    private void AnnounceOnReturn(object? sender,EventArgs args)
    {
        if(pendingSpeech.Count==0)return;
        // Let Windows finish setting foreground focus before notifying the reader.
        DispatcherTimer.RunOnce(()=>{
            if(!IsActive || noticeReady?.Invoke()==false)return;
            while(pendingSpeech.Count>0 && IsActive)
            {
                var queued=pendingSpeech[0];
                pendingSpeech.RemoveAt(0);
                SpeakNotice(queued.Earlier?"Earlier message. "+SpokenNotice(queued.Words,true):queued.Words);
            }
        },TimeSpan.FromMilliseconds(450));
    }
    private void SpeakNotice(string message)
    {
        if(wakeSpeechCheck)
            Console.WriteLine($"{DateTimeOffset.UtcNow:O} Notification attempt {++wakeSpeechAttempts}, active={IsActive}: {message}");
        WindowsAnnouncements.Send(this,message,"BandForecast.Notices",all:true);
    }
    private bool ReadNotification()
    {
        if(latestSpeech!=null)pendingSpeech.Remove(latestSpeech);
        if(readNotice!=null){readNotice();return true;}
        if(recentNotice is not {} last)return false;
        WindowsAnnouncements.Send(this,"Earlier message. "+last);
        return true;
    }
    private bool previewing,showingReminder,showingReturn,showingFavourite;
    private bool testAlert;
    private ReceptionRoute? noticeRoute;
    private TextBlock? alertState;

    private string AlertStatus()
    {
        if(!prefs.Alerts)return "Off by default. Alerts never turn on a feed.";
        if(!prefs.Experimental)return "Paused. Choose Use predictions on the planner.";
        if(ModeFilterPause(prefs.RouteModeOnly) is {} reason)return "Paused. "+reason;
        if(!ShowRouteActivity)return "Paused. Turn on FT8 or RBN below.";
        if(selected!=0)return "Paused. Choose Now in the planner.";
        if(plan==null)return "Waiting for the experimental forecast.";
        var now=SessionNow;
        if(prefs.LastAlertUtc is {} last && MatchAlerts.IsQuiet(now,last))
        {
            var end=TimeZoneInfo.ConvertTime(last+MatchAlerts.Quiet,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            return $"Quiet until {end:ddd HH:mm} station time. Continuing matches stay quiet.";
        }
        if(prefs.RouteModeOnly)
        {
            var mode=Listening.Canonical(Station.Mode);
            if(mode=="CW" && snapshot?.IsFresh(now)!=true)return "Waiting for recent RBN reports for CW.";
            if(mode=="FT8" && ft8?.Current==null)return "Waiting for FT8 reports to connect.";
            if(plan.FirstWeak)return "Waiting for a stronger prediction on your route.";
            return $"Watching for {mode} on {plan.FirstMetres()} m from your destination.";
        }
        if((!prefs.Ft8 || ft8?.Current==null) && (!prefs.Rbn || snapshot?.IsFresh(now)!=true))
            return "Waiting for recent reports from a connected feed.";
        return "Watching your route while BandForecast is open.";
    }

    private Control AlertControls()
    {
        var box=Stack(5);
        box.Children.Add(Pair(Text("Forecast alerts",16,Ink,true),Btn("Preview alert",()=>
            ShowNotice(new(ListeningCue.FirstHeard,20,"",""){Sources="FT8",ModeMatched=Listening.Canonical(Station.Mode)=="FT8"},true))));
        box.Children.Add(Text("Get a silent alert when someone nearby hears your destination on a predicted band. At least 30 minutes between route alerts.",13,Muted));
        box.Children.Add(Text("Press F7 to read an alert or reminder. Escape closes it.",13,Muted));
        if(OperatingSystem.IsWindows())box.Children.Add(Text("Your screen reader can announce new messages. If one disappears, press F7 within two minutes to hear it again.",13,Muted));
        box.Children.Add(Btn(prefs.Alerts?"Turn off alerts":"Turn on alerts",()=>{
            prefs=prefs with {Alerts=!prefs.Alerts};
            if(!showingReminder && !showingReturn && !showingFavourite)notice?.Close();
            Save();
            RenderPage();
        },!prefs.Alerts));
        if(prefs.Alerts)
        {
            var filter=new CheckBox{Content="Only when my mode is heard",IsChecked=prefs.RouteModeOnly};
            filter.Click+=(_,_)=>
            {
                var updated=prefs with {RouteModeOnly=filter.IsChecked==true};
                store.Write(updated);
                if(store.Warning!=null)
                {
                    filter.IsChecked=prefs.RouteModeOnly;
                    box.Children.Add(Text(store.Warning,13,Muted));
                    return;
                }
                prefs=updated;
                SyncAlertTimer();
                if(alertState!=null)alertState.Text=AlertStatus();
            };
            box.Children.Add(Hint(filter,"Only FT8 reports or CW reports from RBN can confirm your mode. This affects current-route alerts only."));
            box.Children.Add(Text("For FT8 or CW on the top predicted band in the last 15 minutes. Weak predictions stay quiet.",13,Muted));
        }
        alertState=Text(AlertStatus(),13,Accent,true);
        box.Children.Add(alertState);
        return Card(box);
    }

    private void SyncAlerts()
    {
        SyncOriginalAlert();
        alertState=null;
        SyncAlertTimer();
        if(showingFavourite)
        {
            if(!WatchingFavourites)notice?.Close();
            return;
        }
        if(notice!=null && !previewing && !showingReminder && (noticeRoute!=ReceptionRoute.For(Station) ||
            !ShowRouteActivity || (!showingReturn && (!ForecastAlertsEnabled || plan==null))))notice.Close();
    }

    private bool ForecastAlertsEnabled=>prefs.Alerts && prefs.Experimental && selected==0 && ModeFilterPause(prefs.RouteModeOnly)==null;

    private void SyncAlertTimer()
    {
        if(!WatchingFavourites)StopFavouriteScan();
        if((ForecastAlertsEnabled || HasWatches || originalWatch!=null || WatchingFavourites) && ShowRouteActivity && !demoReports)alertTimer.Start();
        else alertTimer.Stop();
    }

    private void CheckAlerts()
    {
        if(alertState!=null)alertState.Text=AlertStatus();
        if(!alertTimer.IsEnabled || notice!=null || demoReports)return;
        var now=SessionNow;
        if(CheckReturns(now) || CheckOriginalAlert(now))return;
        if(ForecastAlertsEnabled)CheckCurrentRoute(now);
        if(WatchingFavourites && notice==null)_=CheckFavouriteAlerts();
    }

    private void CheckCurrentRoute(DateTimeOffset now)
    {
        var digital=prefs.Ft8?ft8?.Current:null;
        var beacon=prefs.Rbn?snapshot:null;
        var advice=matchAlerts.Check(now,prefs.LastAlertUtc,Station,plan,selected,
            digital,beacon,prefs.RouteModeOnly,(!prefs.Ft8 || digital!=null) && (!prefs.Rbn || beacon?.IsFresh(now)==true));
        if(advice==null)return;
        if(WatchingFavourites && prefs.FavouriteEpisodes?.Contains(new FavouriteEpisode(
            ReceptionRoute.For(Station),advice.Metres))==true)return;
        var entry=AlertEntry.Capture(now,Station,plan!,advice);
        if(prefs.RouteModeOnly)entry=entry with {ListeningMode=Listening.Canonical(Station.Mode),ModeMatched=true};
        ShowNotice(advice,false,now);
        prefs=prefs with {LastAlertUtc=now,History=entry.Prepend(prefs.History)};
        confirmClear=false;
        // Keep the saved placement intact, especially when the widget is minimized.
        store.Write(prefs);
        DrawHistory();
        if(alertState!=null)alertState.Text=AlertStatus();
    }

    private void ShowNotice(ListeningAdvice advice,bool preview,DateTimeOffset? when=null)
    {
        var mode=Listening.Canonical(Station.Mode);
        var reason=advice.Cue==ListeningCue.AlternativeHeard?
            $"If {plan?.FirstMetres()} m is quiet, this is another predicted option.":
            !preview && plan?.FirstWeak==true?"Best prediction this hour, but signals may be weak.":
            "Best predicted band this hour.";
        var source=preview?"Example report":$"Heard nearby from {Station.Target().Name}";
        ShowPopup($"Try {advice.Metres} m now  •  {mode}",reason,preview,when,
            forecast:(advice.Metres,$"{source} via {advice.Sources}.\n{BandActivity.ModeSummary(mode,advice.ModeMatched)}"));
    }

    private void ShowPopup(string title,string tip,bool preview,DateTimeOffset? when,
        RetryReminder[]? due=null,DateTimeOffset? checkedAt=null,BandActivity? returned=null,AlertEntry? favouriteEntry=null,
        ReturnLink? returnLink=null,(int Metres,string Evidence)? forecast=null,
        DateTimeOffset? heldSince=null)
    {
        var arrival=due?.FirstOrDefault()?.DueUtc??heldSince??SessionNow;
        if(!preview && heldSince==null && noticeReady!=null &&
           (wakeNotices.Count>0 || !noticeReady()))
        {
            wakeNotices.Enqueue(()=>ShowPopup(title,tip,false,when,due,SessionNow,returned,
                favouriteEntry,returnLink,forecast,arrival));
            wakeTimer.Start();
            return;
        }
        var earlier=SessionNow-arrival>=TimeSpan.FromMinutes(15) ||
            (heldSince!=null && due==null && arrival.ToUnixTimeSeconds()/3600!=SessionNow.ToUnixTimeSeconds()/3600);
        string TimedTitle(bool past)
        {
            var local=TimeZoneInfo.ConvertTime(arrival,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            var label=title.Replace(" m now"," m");
            if(past && label.StartsWith("Try "))label=label[4..].Replace(" m again"," m");
            return $"{local:ddd HH:mm} station time • {label}";
        }
        var displayedTitle=heldSince!=null || earlier?TimedTitle(earlier):title;
        bool favourite=favouriteEntry!=null;
        bool reminder=due!=null;
        // Older reminders also carry the saved label and route. Require both to still match.
        var link=due is [var first,..]?new FavouriteLink(first.Destination,first.Route):null;
        if(link!=null && AlertDestination(link)==null)link=null;
        bool returnAlert=returned!=null;
        notice?.Close();
        recentNotice=null;
        latestSpeech=null;
        DeferredSpeech? deferred=null;
        noticeTune=returnLink?.SavedMode!=true && (returnLink==null || returnLink.Target==Station) &&
            returned!=null && alertTune?.OriginalMetres==returned.Metres &&
            returned.MatchesMode(alertTune.Mode)?alertTune:null;
        previewing=preview;
        showingReminder=reminder;
        showingReturn=returnAlert;
        showingFavourite=favourite;
        noticeRoute=ReceptionRoute.For(Station);
        var popup=notice=new Window{
            Title=reminder?"BandForecast reminder":"BandForecast alert",ShowActivated=false,ShowInTaskbar=false,Topmost=true,
            Icon=Icon,
            WindowDecorations=WindowDecorations.None,CanResize=false,RequestedThemeVariant=ActualThemeVariant,
            Background=Surface,MinWidth=320,MinHeight=150
        };
        var screen=Screens.ScreenFromWindow(this)??Screens.Primary;
        var shortcut=returnLink!=null && noticeTune==null;
        var anyReports=returnLink?.AnyModeReports;
        var size=due==null?new Bounds(380,noticeTune!=null?(anyReports!=null?346:320):
            returnLink is {SavedMode:true} saved?(saved.Target!=Station?398:362):
            anyReports!=null || shortcut?320:returnAlert?242:favourite?274:290):new Bounds(396,374+76*(due.Length-1)+(link==null?0:40));
        if(screen!=null)
        {
            var area=screen.WorkingArea;
            size=size with {X=area.Right-(int)((size.Width+18)*screen.Scaling),
                Y=area.Bottom-(int)((size.Height+18)*screen.Scaling)};
        }
        placement.Restore(popup,size);
        void EndNotice(AlertOutcome outcome)
        {
            popup.Close();
            if(when.HasValue)FinishAlert(when.Value,outcome);
        }
        var box=Stack(7);
        box.Children.Add(Pair(Text(favourite?(testAlert?"TEST  /  FAVOURITE":"BANDFORECAST  /  FAVOURITE"):preview?"PREVIEW  /  BANDFORECAST":testAlert?"TEST  /  BANDFORECAST":reminder?"BANDFORECAST  /  REMINDER":"BANDFORECAST  /  MY ROUTE",12,Accent,true),
            Btn("Dismiss",()=>EndNotice(AlertOutcome.Dismissed))));
        var heading=Text(displayedTitle,17,Ink,true,reading:true);
        box.Children.Add(heading);
        DispatcherTimer? refresh=null;
        if(earlier)AddEarlierMessage();
        else AddDetails();
        void AddEarlierMessage()
        {
            if(due!=null)box.Children.Add(Text(string.Join(", ",due.Select(item=>$"{item.Metres} m")),15,Ink));
            else if(returned!=null)box.Children.Add(Text(tip,14,Ink));
            box.Children.Add(Text("Earlier message. Conditions may have changed. Check the planner for what to try now. Predictions are experimental.",14,Ink));
        }
        void AddDetails()
        {
            if(forecast is {} suggestion)
            {
                var dial=Listening.ExampleDial(suggestion.Metres,Station.Mode);
                if(dial.Length>0)
                {
                    box.Children.Add(Text(dial,23,Accent,true));
                    box.Children.Add(Text(Listening.TuningTip(Station.Mode,dial),13,Ink));
                }
                else box.Children.Add(Text("See Modes & help for listening options.",13,Ink));
                box.Children.Add(Text(suggestion.Evidence,14,Ink,true));
            }
            if(favouriteEntry!=null)box.Children.Add(FavouriteDial(favouriteEntry,false));
            box.Children.Add(Text(tip,14,Ink));
            if(due!=null)
            {
                // Refresh the reports against the same mode as the visible listening dial.
                var mode=Listening.Canonical(Station.Mode);
                foreach(var item in due)box.Children.Add(ReminderDial(item.Metres,mode,due.Length>1));
                if(link!=null)box.Children.Add(FavouriteShortcut(link,()=>EndNotice(AlertOutcome.Opened)));
                var observations=Stack(5);
                box.Children.Add(observations);
                var generation=historyGeneration;
                void RefreshEvidence(DateTimeOffset now)
                {
                    var other=DrawReminderEvidence(observations,due,now,mode);
                    // Record the first alternative shown, even if it arrived after opening.
                    if(other==null || when.HasValue || generation!=historyGeneration)return;
                    var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
                    var entry=AlertEntry.Suggestion(local,due,other);
                    when=entry.When;
                    prefs=prefs with {History=entry.Prepend(prefs.History)};
                    store.Write(prefs);
                    DrawHistory();
                }
                RefreshEvidence(checkedAt??SessionNow);
                // On startup the feeds may connect while this same popup is visible.
                refresh=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
                refresh.Tick+=(_,_)=>RefreshEvidence(SessionNow);
                refresh.Start();
            }
            else if(returned!=null)
            {
                // Use the shortcut's mode, which can differ from the current planner or station preference.
                if((noticeTune??returnLink?.Tune) is {} listening)
                {
                    var preferred=anyReports!=null && Listening.Canonical(listening.Mode)==Listening.Canonical(Station.Mode);
                    if(returnLink?.SavedMode==true && Listening.ExampleDial(listening.Metres,listening.Mode) is {Length:>0} dial)
                    {
                        var panel=ReportPanel(false);
                        var guide=Stack(2);
                        guide.Children.Add(Text($"Try {listening.Mode} on {listening.Metres} m",14,Ink,true));
                        guide.Children.Add(Text(dial,22,Accent,true));
                        guide.Children.Add(Text(Listening.TuningTip(listening.Mode,dial),14,Ink));
                        panel.Child=guide;
                        box.Children.Add(Hint(panel,"Suggested receiver setting for this mode. The reported signal may be nearby. Tune your radio manually."));
                    }
                    else if(noticeTune==null || Listening.ExampleDial(returned.Metres,listening.Mode).Length==0)
                        box.Children.Add(ListeningDial(returned.Metres,listening.Mode,preferred?"Your mode":"Try"));
                    if(anyReports!=null)box.Children.Add(ReportMode(anyReports,Station.Mode));
                }
                if(noticeTune is {} tune)
                {
                    box.Children.Add(OriginalBandButton(tune,returned.Metres,popup,()=>EndNotice(AlertOutcome.Opened)));
                    box.Children.Add(Text("Opens the dashboard. Tune your radio manually.",13,Ink));
                }
                else if(returnLink!=null)box.Children.Add(ReturnShortcut(returnLink,popup,()=>EndNotice(AlertOutcome.Opened)));
                var activity=anyReports??returned;
                box.Children.Add(Text(anyReports!=null?"Any mode  •  One-time alert  •  Last 15 min":"One-time alert  •  Reports from the last 15 min",13,Accent,true));
                box.Children.Add(Text(string.Join("  •  ",new[]{
                    activity.Ft8!=null?"Local FT8 via PSK Reporter":null,activity.Rbn!=null?"RBN via HamQTH.com":null
                }.Where(s=>s!=null)),12,Muted));
                box.Children.Add(Text("Forecasts remain experimental.",12,Muted));
            }
            else box.Children.Add(Text("Experimental forecast  •  Reports from the last 15 min",12,Muted));
            if(favouriteEntry!=null)box.Children.Add(FavouriteShortcut(favouriteEntry,()=>EndNotice(AlertOutcome.Opened)));
        }
        popup.Content=new Border{Background=Surface,Child=earlier || heldSince!=null || shortcut || forecast!=null || prefs.LargerText?new ScrollViewer{Content=box,Padding=new Thickness(0,0,16,0)}:box,Padding=new Thickness(14,10),BorderBrush=Accent,BorderThickness=new Thickness(3,0,0,0)};
        var lifetime=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        var seconds=0;
        var lastTick=SessionNow;
        var kind=reminder?"Reminder":"Alert";
        string Summary(bool open=true)
        {
            var lines=box.GetLogicalDescendants().OfType<TextBlock>().SkipWhile(t=>t!=heading)
                .Where(t=>t.IsVisible && !string.IsNullOrWhiteSpace(t.Text))
                .OrderBy(t=>t==heading?0:t.Text!.Contains("MHz")?1:t.Text.Contains("Experimental")?2:3)
                .Select(t=>t.Text!.Replace("MHz","megahertz").TrimEnd('.'));
            var words=(preview?"Preview. ":accessCheck || testAlert?"Test. ":"")+kind+". "+string.Join(". ",lines);
            return SpokenNotice(words,!open)+(open?". Escape to dismiss.":".");
        }
        ReadingStop(heading,Summary());
        readNotice=()=>{
            lifetime.Stop();
            Avalonia.Automation.AutomationProperties.SetName(heading,Summary());
            popup.ShowInTaskbar=true;
            popup.Activate();
            Dispatcher.UIThread.Post(()=>{
                if(notice==popup && popup.IsActive)heading.Focus(NavigationMethod.Tab);
                else if(notice==popup)lifetime.Start();
            });
        };
        popup.Activated+=(_,_)=>lifetime.Stop();
        popup.Deactivated+=(_,_)=>{seconds=0;if(notice==popup && popup.IsVisible)lifetime.Start();};
        popup.KeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            EndNotice(AlertOutcome.Dismissed);
        };
        lifetime.Tick+=(_,_)=>{
            var now=SessionNow;
            var interrupted=now-lastTick>TimeSpan.FromSeconds(3);
            lastTick=now;
            if(!earlier && !preview && noticeReady!=null && now-arrival>=TimeSpan.FromMinutes(15))
            {
                earlier=true;
                refresh?.Stop();
                if(deferred!=null)pendingSpeech.Remove(deferred);
                heading.Text=TimedTitle(true);
                while(box.Children.Count>2)box.Children.RemoveAt(2);
                AddEarlierMessage();
                Avalonia.Automation.AutomationProperties.SetName(heading,Summary());
            }
            if(interrupted || noticeReady?.Invoke()==false){seconds=0;return;}
            if(++seconds<12)return;
            if(OperatingSystem.IsWindows() && (!automatedRun || wakeSpeechCheck))
            {
                var saved=recentNotice=Summary(false);
                if(deferred!=null)deferred.Earlier=true;
                DispatcherTimer.RunOnce(()=>{
                    if(deferred!=null)pendingSpeech.Remove(deferred);
                    if(ReferenceEquals(saved,recentNotice))recentNotice=null;
                },TimeSpan.FromMinutes(2));
            }
            EndNotice(AlertOutcome.TimedOut);
        };
        popup.Closed+=(_,_)=>{
            lifetime.Stop();
            refresh?.Stop();
            if(notice==popup)readNotice=null;
            if(deferred is {Earlier:false})pendingSpeech.Remove(deferred);
            if(notice==popup){notice=null;noticeTune=null;previewing=false;showingReminder=false;showingReturn=false;showingFavourite=false;noticeRoute=null;}
        };
        popup.Show();
        if(!popup.IsActive)lifetime.Start();
        // Announce only on arrival. The two-second evidence refresh and F7 never requeue it.
        if((!automatedRun || wakeSpeechCheck) && OperatingSystem.IsWindows())
        {
            var prefix=preview?"Preview ":accessCheck || testAlert?"Test ":"";
            var caveat=earlier?"Earlier message. Conditions may have changed. Predictions are experimental.":
                returnAlert?"Forecasts are experimental.":"Experimental prediction.";
            var message=$"{prefix}{kind}. {SpokenNotice(displayedTitle)}. {caveat} F7 for details.";
            if(IsActive)SpeakNotice(message);
            else
            {
                // Use one event on the visible, non-activating popup. Sending a second
                // notification on activation would repeat a successfully posted alert.
                var label=earlier?displayedTitle:title.Replace(" m now"," m");
                var brief=$"BandForecast. {prefix}{kind}. {SpokenNotice(label)}. {caveat}";
                if(WindowsAnnouncements.BackgroundAlert(popup,brief))
                {
                    if(wakeSpeechCheck)Console.WriteLine($"{DateTimeOffset.UtcNow:O} Background event {++wakeSpeechAttempts}: {brief}");
                }
                else pendingSpeech.Add(latestSpeech=deferred=new DeferredSpeech(message));
            }
        }
    }
}
