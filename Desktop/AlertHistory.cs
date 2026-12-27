using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private int historyGeneration;
    private bool historyOpen,confirmClear,missedReturnsOnly;
    private StackPanel? historyBody;
    private TextBlock? historyHeading;

    private void OpenHistory(bool matches=false)
    {
        historyOpen=true;
        matchesOnly=matches;
        confirmClear=missedReturnsOnly=false;
        RenderPage();
        FocusHistory();
    }

    // After a cancellation the old button is gone. Land on a harmless summary,
    // so a repeated Enter cannot cancel another item.
    private void FocusHistory(string? result=null)
    {
        if(historyHeading is not {} heading || historyBody==null)return;
        var count=Pending.Length+PendingAlerts.Count();
        var pending=count switch {0=>"Nothing pending.",1=>"One item pending.",_=>$"{count} items pending."};
        var stop=heading;
        if(result!=null)
        {
            stop=Text(result,14,Accent,true,reading:true);
            historyBody.Children.Insert(historyBody.Children.IndexOf(heading)+1,stop);
        }
        var summary=missedReturnsOnly?$"{heading.Text}. Saved alerts. Reports may have changed.":$"{result??heading.Text} {pending}";
        ReadingStop(stop,SpokenNotice($"{summary} Tab to review."));
        Dispatcher.UIThread.Post(()=>{
            if(historyOpen && heading==historyHeading && stop.IsEffectivelyVisible &&
               FocusManager?.GetFocusedElement() is null or Window)
            {
                stop.Focus(NavigationMethod.Tab);
                stop.BringIntoView();
            }
        },DispatcherPriority.Loaded);
    }

    private readonly List<(AlertEntry Entry,TextBlock Status,TextBlock Detail)> historyChecks=new();
    private readonly List<(AlertEntry Entry,Station Target,TextBlock Status,Border Alternative,TextBlock Evidence,TextBlock? WatchStatus)> returnChecks=new();
    private readonly List<(AlertEntry Entry,ReceptionRoute? Route,string Mode,TextBlock Status,
        Action<CurrentRouteReports?> RefreshAlternative)> anyModeChecks=new();
    private bool HasHistoryChecks=>historyChecks.Count>0 || returnChecks.Count>0 || anyModeChecks.Count>0;

    private void RefreshHistoryChecks(CurrentRouteReports reports,DateTimeOffset now)
    {
        // Reuse each saved route's reading for all its bands and modes in this refresh.
        var current=ReceptionRoute.For(reports.Station);
        var readings=new Dictionary<ReceptionRoute,CurrentRouteReports>{{current,reports}};
        foreach(var route in returnChecks.GroupBy(item=>item.Target))
        {
            var reading=route.Key==reports.Station?reports:ReportsFor(route.Key,now);
            readings[ReceptionRoute.For(route.Key)]=reading;
            foreach(var (entry,target,line,alternative,evidence,watchStatus) in route)
            {
                var mode=entry.ListeningMode!;
                if(watchStatus!=null && entry.Watch is {} watch)
                    watchStatus.Text=OriginalWatchStatus(watch,reading,now);
                line.Text=reading.DashboardAlertSupport(entry.Metres,mode,now);
                line.Foreground=reading.State==ReportState.Available && reading.Bands.Any(b=>b.Metres==entry.Metres && b.MatchesMode(mode))?Accent:Ink;
                var report=reading.AlternativeReport(entry.Metres,mode);
                evidence.Text=report!=null && (report.Cw??report.Ft8) is {} heard
                    ?$"{mode} heard on {report.Metres} m instead\n{AlternativeEvidence(mode,heard,now)}":"";
                evidence.IsVisible=evidence.Text.Length>0;
                ShowAlternative(alternative,report?.Metres,mode,Accent,
                    other=>OpenReturnFromHistory(entry,target,other),entry.Destination,separateEvidence:true);
            }
        }
        foreach(var (entry,saved,mode,line,refreshAlternative) in anyModeChecks)
        {
            line.Foreground=Ink;
            if(saved!=null && saved.Home!=current.Home)
            {
                line.Text="Now • Different home location";
                refreshAlternative(null);
                continue;
            }
            if(saved==null && !entry.SameLabel(reports.Station))
            {
                line.Text="Now • This older alert has no saved route";
                refreshAlternative(null);
                continue;
            }
            var route=saved??current;
            if(!readings.TryGetValue(route,out var reading))
            {
                var bands=reports.State==ReportState.Available?RouteActivity.Read(route,now,
                    reports.Ft8Available?ft8?.Current:null,reports.RbnAvailable?snapshot:null):[];
                readings[route]=reading=reports with {Bands=bands};
            }
            var scope=saved==null?"Now on current route":"Now";
            line.Text=$"{scope} • "+reading.AlertSupport(entry.Metres,mode);
            refreshAlternative(reading);
            if(reading.State==ReportState.Available && reading.Bands.Any(b=>b.Metres==entry.Metres && b.MatchesMode(mode)))
                line.Foreground=Accent;
        }
        foreach(var (entry,status,detail) in historyChecks)
        {
            var filter=entry.Watch?.RequiredMode;
            var match=reports.Match(entry)?.ForMode(filter);
            status.Foreground=match==null?Ink:Accent;
            if(!entry.SameLabel(Station))
            {
                status.Text="Different destination selected";
                detail.Text=$"Select {entry.Destination} to check this band now.";
                continue;
            }
            if(reports.State!=ReportState.Available)
            {
                status.Text=reports.State==ReportState.Disabled?"Live reports are off":"Waiting for recent reports";
                detail.Text=reports.State==ReportState.Disabled?"Enable FT8 or RBN in Heard recently to check now.":
                    "We can’t check this band right now. We’ll try again automatically.";
                continue;
            }
            var sources=new List<string>();
            if(prefs.Ft8)sources.Add(reports.Ft8Available?"Local FT8 via PSK Reporter":"FT8 unavailable");
            if(prefs.Rbn)sources.Add(reports.RbnAvailable?"RBN via HamQTH.com":"RBN unavailable");
            var band=filter==null?$"{entry.Metres} m":$"{entry.Metres} m {filter}";
            status.Text=entry.Watch!=null && PauseReason(entry) is {} reason?reason:
                filter!=null && !entry.Watch!.Ready(reports,true)?"Waiting for recent reports":
                match==null?$"No {band} reports in the last 15 min":
                $"Try {band} now  •  {match.Sources} in the last 15 min";
            detail.Text=(match==null?"You may still hear signals.":"Your reception may differ.")+
                "\n"+string.Join("  •  ",sources);
        }
    }

    private Control HistoryPage()
    {
        historyBody=Stack(9);
        DrawHistory();
        return historyBody;
    }

    private void OpenReturnFromHistory(AlertEntry entry,Station target,int? alternative=null)
    {
        if(!historyOpen || matchesOnly || prefs.History?.Any(a=>ReferenceEquals(a,entry))!=true ||
            entry.OriginalReturn?.Restore(entry,Station)!=target)return;
        var tune=new AlertTune(entry.Metres,entry.ListeningMode!);
        if(alternative is int other)
        {
            if(ReportsFor(target,SessionNow).AlertAlternative(tune.Metres,tune.Mode)!=other)
            {
                RefreshRouteActivity();
                return;
            }
            tune=tune.TryBand(other);
        }
        OpenHistoryTune(target,tune);
    }

    private static string HistoryTuneName(string action,int metres,string mode,string destination)
    {
        var dial=Listening.ExampleDial(metres,mode).Replace("MHz","megahertz");
        var setting=dial.Length==0?"":$" {dial}.";
        var spokenMode=mode switch {"CW"=>"Morse code","FT8"=>"F T 8","FT4"=>"F T 4",_=>mode};
        return $"{action} {metres} metres {spokenMode} from {destination}.{setting}";
    }

    private void OpenHistoryTune(Station target,AlertTune tune)
    {
        focusFirstDial=FocusManager?.GetFocusedElement() is Button;
        if(target!=Station){SwitchDashboardRoute(target,false,tune:tune);return;}
        historyOpen=activityOpen=confirmClear=resumeOpen=false;
        SelectListeningBand(tune);
        RenderPage();
    }

    private void AddOriginalReturn(StackPanel row,AlertEntry entry,SavedDestination saved)
    {
        row.Children.Add(Text(entry.Reason(),14,Ink));
        if(!missedReturnsOnly && (entry.AnyModeAtReturn!=null || entry.Returned is {Mode:null}))
        {
            var extra=Stack(4);
            if(entry.AnyModeAtReturn is {} issued)AddSentAlert(extra,entry,issued,sameEvent:true);
            if(entry.Returned is {Mode:null} later)AddSentAlert(extra,entry,later);
            row.Children.Add(new Expander{Header="Any mode alert details",Content=extra});
        }
        var dial=ListeningDial(entry.Metres,entry.ListeningMode!,"Listen",14);
        if(saved.Restore(entry,Station) is not {} target)
        {
            row.Children.Add(dial);
            row.Children.Add(Text("Check your home grid and saved destination in Settings before switching.",13,Muted));
            return;
        }
        var status=Text("",14,Ink,true);
        var alternative=new Border{IsVisible=false};
        var evidence=Text("",14,Accent,true);
        Hint(status,$"Nearby receivers listening for {entry.ListeningMode} from {entry.Destination}. FT8 covers your grid area via PSK Reporter. Only Morse reports from RBN confirm CW. You may still hear signals without a report.");
        var panel=ReportPanel(false);
        var check=Stack(4);
        check.Children.Add(Text($"Now • {entry.Destination} • {entry.Metres} m {entry.ListeningMode}",13,Ink,true));
        check.Children.Add(status);
        check.Children.Add(evidence);
        check.Children.Add(alternative);
        panel.Child=check;
        row.Children.Add(panel);
        var back=Btn($"Back to {entry.Metres} m {entry.ListeningMode}",()=>OpenReturnFromHistory(entry,target),true);
        if(AddReturnDial(back,entry.Metres,entry.ListeningMode!)==null)row.Children.Add(dial);
        Avalonia.Automation.AutomationProperties.SetName(back,HistoryTuneName("Back to",entry.Metres,entry.ListeningMode!,entry.Destination));
        row.Children.Add(Hint(back,"Open this band and mode for the current hour. Reports may have changed. Tune your radio manually."));
        TextBlock? watchStatus=null;
        if(missedReturnsOnly && entry.Watch is {} watch && watch.RequiredMode==entry.ListeningMode &&
            watch.MonitoringStation(entry,Station)==target)
        {
            var cancel=Btn($"Cancel {entry.Metres} m {entry.ListeningMode} alert",()=>{
                if(historyOpen && missedReturnsOnly && prefs.History?.Any(a=>ReferenceEquals(a,entry))==true)
                    SetWatch(entry,null);
            });
            Avalonia.Automation.AutomationProperties.SetName(cancel,$"Cancel {entry.Metres} m {entry.ListeningMode} alert from {entry.Destination}");
            row.Children.Add(Pair(Text("Alert set",14,Accent,true),cancel));
            watchStatus=Text("",13,Muted);
            row.Children.Add(watchStatus);
        }
        else AddHistoryWatch(row,entry,target);
        returnChecks.Add((entry,target,status,alternative,evidence,watchStatus));
        AddHistoryRoutePreview(row,target);
    }

    private void AddHistoryRoutePreview(StackPanel row,Station target)
    {
        if(target!=Station)
        {
            row.Children.Add(Text($"Switch route to {RouteLabel(target)}",14,Ink,true));
            DescribeRouteChange(row,target);
            var changes=Stack(2);
            ShowRouteChanges(changes,target,includeReports:false);
            row.Children.Add(changes);
        }
    }

    private void DrawHistory()
    {
        refreshRoutePreview?.Invoke();
        RefreshDashboardPending();
        if(historyButton!=null)historyButton.Content=HistoryLabel();
        if(historyBody==null)return;
        StopComparing();
        var favourites=new List<FavouriteRow>();
        var body=historyBody.Children;
        historyHeading=null;
        body.Clear();
        historyChecks.Clear();
        anyModeChecks.Clear();
        returnChecks.Clear();
        pendingStatuses.Clear();
        matchListStatus=null;
        var entries=prefs.History??[];
        var back=Btn(activityOpen?"‹  Heard recently":"‹  Dashboard",()=>{historyOpen=false;confirmClear=false;RenderPage();});
        if(matchesOnly)
        {
            body.Add(Pair(back,Btn("Show all",()=>{matchesOnly=false;DrawHistory();})));
            body.Add(historyHeading=Text(testAlert?"Matching alerts  •  TEST DATA":"Matching alerts",21,Ink,true,reading:true));
            if(store.Warning!=null)body.Add(Text(store.Warning,13,Muted));
            AddPending(historyBody);
            RefreshPending(CurrentReports(SessionNow));
            return;
        }
        var missed=entries.Where(a=>a.OriginalReturn!=null && a.Outcome==AlertOutcome.TimedOut).ToArray();
        if(missed.Length==0)missedReturnsOnly=false;
        if(missedReturnsOnly)
        {
            body.Add(Pair(back,Btn("Show all",()=>{missedReturnsOnly=false;DrawHistory();FocusHistory();})));
            body.Add(historyHeading=Text(testAlert || historyCheck?"Missed returns  •  TEST DATA":"Missed returns",21,Ink,true,reading:true));
            body.Add(Text("Each check uses reports from the last 15 minutes on the saved route. You may still hear signals without a report. Predictions are experimental.",13,Muted));
            if(store.Warning!=null)body.Add(Text(store.Warning,13,Muted));
            foreach(var entry in missed)
            {
                var row=Stack(5);
                row.Children.Add(Text($"Heard again • {entry.Metres} m {entry.ListeningMode}",16,Ink,true));
                row.Children.Add(Text($"{entry.When:ddd d MMM yyyy   HH:mm}   UTC{entry.When:zzz}",13,Muted));
                AddOriginalReturn(row,entry,entry.OriginalReturn!);
                body.Add(Card(row));
            }
            if(HasHistoryChecks)RefreshRouteActivity();
            return;
        }
        if(entries.Length>0)
            body.Add(Pair(back,Btn("Clear history",()=>{confirmClear=true;DrawHistory();})));
        else body.Add(back);
        body.Add(historyHeading=Text(testAlert || historyCheck?"Alert history  •  TEST DATA":"Alert history",21,Ink,true,reading:true));
        if(store.Warning!=null)body.Add(Text(store.Warning,13,Muted));
        if(entries.Length==0)
        {
            AddPending(historyBody);
            body.Add(Text("No saved alerts yet. Automatic alerts and reminder suggestions appear here, even if you miss the popup. Previews don’t count."));
            body.Add(Text("To get alerts, choose Use predictions and Now, then enable FT8 or RBN and turn on alerts in Heard recently.",13,Muted));
            return;
        }
        if(confirmClear)
        {
            var confirm=Stack(6);
            confirm.Children.Add(Text("Delete all saved alerts and cancel reminders and one-time alerts? Your alert settings and quiet period will stay the same."));
            confirm.Children.Add(Pair(Btn("Keep history",()=>{confirmClear=false;DrawHistory();}),
                Btn("Delete all",()=>{
                    var original=prefs;
                    recentNotice=null;
                    latestSpeech=null;
                    pendingSpeech.Clear();
                    prefs=prefs with {History=null,Reminders=null};
                    store.Write(prefs);
                    if(store.Warning!=null)prefs=original;
                    else {historyGeneration++;SyncAlertTimer();}
                    confirmClear=false;
                    DrawHistory();
                })));
            body.Add(Card(confirm));
        }
        if(missed.Length>0 && !confirmClear)
        {
            var filter=Btn($"Missed returns  •  {missed.Length}",()=>{missedReturnsOnly=true;DrawHistory();FocusHistory();},true);
            Avalonia.Automation.AutomationProperties.SetName(filter,$"Missed returns. {missed.Length} saved.");
            body.Add(filter);
        }
        AddPending(historyBody);
        body.Add(Text("Timed out means the popup closed on its own. Past reports can’t tell you what’s on the air now.",13,Muted));
        var now=SessionNow;
        var route=AlertEntry.DestinationLabel(Station);
        if(Station.Destination=="Custom")route=CustomLabel(Station);
        body.Add(Text($"Try again  •  Experimental  •  {Station.Zone}",14,Accent,true));
        body.Add(Text($"Current route • {route} to {Station.Grid}."+
            (entries.Any(e=>e.FavouriteRoute!=null)?" Favourites are checked on their own routes.":""),13,Muted));
        if(!prefs.Experimental)
            body.Add(Btn("Use predictions",()=>ChangeSource(true),true));
        else if(plan==null)
            body.Add(Text(modelProblem==null?"Checking the next 24 hours…":"Current route prediction unavailable. See the planner for details.",13,Muted));
        foreach(var a in entries)
        {
            var row=Stack(5);
            string outcome=a.Outcome switch
            {
                AlertOutcome.TimedOut=>"Timed out",
                AlertOutcome.Dismissed=>"Dismissed",
                AlertOutcome.Opened=>"Opened",
                _=>"Shown"
            };
            var title=a.ReminderBands==null?$"{a.Metres} m   •   {a.Sources}":$"Suggested {a.Metres} m instead";
            if(a.OriginalReturn!=null)title=$"Heard again • {a.Metres} m {a.ListeningMode}";
            if(a.FavouriteRoute!=null)title="Favourite • "+title;
            row.Children.Add(Pair(Text(title,16,Ink,true),
                Text(outcome,13,a.Outcome==AlertOutcome.TimedOut?Accent:Muted,true)));
            row.Children.Add(Text($"{a.When:ddd d MMM yyyy   HH:mm}   UTC{a.When:zzz}",13,Muted));
            if(a.OriginalReturn is {} saved)
            {
                AddOriginalReturn(row,a,saved);
                body.Add(Card(row));
                continue;
            }
            if(a.ReminderBands!=null)
            {
                row.Children.Add(Text("Reminder for "+string.Join(", ",a.ReminderBands.Select(m=>$"{m} m"))+
                    "  •  Experimental forecast",13,Accent,true));
                row.Children.Add(Text(a.Reason()));
                if(a.Returned is {} sent)AddSentAlert(row,a,sent);
                if(a.Returned is {Mode:null,PreferredMode:{} preferred} previous && Listening.Modes.Contains(preferred) &&
                    (a.Watch==null || a.Watch.FromAnyModeHistory))
                {
                    if(preferred is "CW" or "FT8" && previous.RestoreAnyMode(a,Station) is {} target)
                    {
                        if(a.Watch==null && target==Station && ShowRouteActivity && !HasBandWatch(a,ReceptionRoute.For(target)))
                        {
                            var options=Stack(4);
                            AddReturnChoice(options,a);
                            row.Children.Add(new Expander{Header="Other alert options",Content=options});
                        }
                    }
                    else AddReturnChoice(row,a);
                    body.Add(Card(row));
                    continue;
                }
                var status=Text("",14,Accent,true);
                var detail=Text("",12,Muted);
                historyChecks.Add((a,status,detail));
                row.Children.Add(Text($"CURRENT ROUTE  /  {route} → {Station.Grid}",12,Muted,true));
                row.Children.Add(Hint(status,"Checks this band on your current route. A recent report may be for a different mode. The experimental forecast stays the same."));
                row.Children.Add(detail);
                AddReturnChoice(row,a);
                body.Add(Card(row));
                continue;
            }
            row.Children.Add(Text(a.FavouriteRoute!=null?$"{a.Destination} • Experimental prediction":
                $"Nearby receivers reported activity from {a.Destination}. {a.Reason()}"));
            if(a.FavouriteRoute!=null)
            {
                row.Children.Add(FavouriteDial(a,true));
                row.Children.Add(Hint(Text(a.FavouriteModeSummary(),13,Ink),
                    "At the time of the alert. These feeds can confirm FT8 or CW on the band. Other modes may still be audible."));
                if(AlertDestination(a) is {} target)
                {
                    if(prefs.Experimental)
                    {
                        var current=Stack(3);
                        var verdict=Text("",14,Accent,true);
                        var prediction=Text("Checking…",13,Ink,true);
                        var heard=Text("",13,Ink);
                        current.Children.Add(Text("NOW  /  EXPERIMENTAL",11,Muted,true));
                        current.Children.Add(verdict);
                        current.Children.Add(prediction);
                        current.Children.Add(heard);
                        var check=Card(current,Paint(Dark?"173F39":"E5F3ED"));
                        check.Padding=new Avalonia.Thickness(9,7);
                        row.Children.Add(Hint(check,"Experimental prediction for this hour. Band only means nearby receivers heard activity, but these reports didn’t confirm your mode. Only FT8 and CW can be matched. You may still hear signals. FT8 covers your grid area via PSK Reporter. RBN groups come from HamQTH.com."));
                        var later=Text("",13,Ink);
                        later.IsVisible=false;
                        row.Children.Add(Hint(later,$"Experimental prediction in {target.Zone}. The first promising time on any band, or the strongest later hour if all bands stay weak. Recent reports apply only to now."));
                        var reminder=Stack(2);
                        row.Children.Add(reminder);
                        var hour=now.ToUnixTimeSeconds()/3600;
                        favourites.Add(new(target,prediction,heard,null,verdict,a.Metres,later,choice=>
                            AddReminderButton(reminder,choice,at=>at.ToUnixTimeSeconds()/3600==hour &&
                                AlertDestination(a)==target && choice.Route==a.FavouriteRoute)));
                    }
                    else row.Children.Add(Text("Choose Use predictions above to check this favourite now.",13,Muted));
                }
                row.Children.Add(FavouriteShortcut(a));
            }
            else if(a.ModeMatched==true && a.ListeningMode is {} mode && Listening.Modes.Contains(mode))
                row.Children.Add(Text($"Band and mode matched • {mode} heard",13,Accent,true));
            if(prefs.Experimental && plan!=null)
            {
                if(a.SameLabel(Station) && a.FavouriteRoute!=null && plan.FirstWeak)
                {
                    var options=Stack(5);
                    AddRetry(options,a,plan,now);
                    row.Children.Add(new Expander{Header=$"Original alert • {a.Metres} m",Content=options});
                }
                else if(a.SameLabel(Station))AddRetry(row,a,plan,now);
                else if(a.FavouriteRoute==null)
                    row.Children.Add(Text($"Select {a.Destination} in the planner to check this band again.",13,Muted));
            }
            body.Add(Card(row));
        }
        if(HasHistoryChecks)RefreshRouteActivity();
        if(favourites.Count>0)_=CompareFavourites(favourites,null);
    }

    private void AddRetry(StackPanel row,AlertEntry entry,ExperimentalPlan current,DateTimeOffset now)
    {
        var window=RetryWindow.Find(current,entry.Metres,now);
        if(window==null)
        {
            row.Children.Add(Text("No clearer time in this plan. Check again later.",13,Muted));
            return;
        }
        string times=window.TimeLabel(current,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
        var hint=Text($"Try again  •  {times}",14,Accent,true);
        var open=Btn("View",()=>{
            // Do not select a stale column if the clock changed while history was open.
            if(plan!=current || RetryWindow.Find(current,entry.Metres,SessionNow)!=window)
            {
                ResetTime();RenderPage();return;
            }
            historyOpen=activityOpen=confirmClear=false;
            if(!prefs.Expanded)TogglePlanner();
            selected=window.Start;
            alertTune=null;
            band=window.Row;
            RenderPage();
        });
        row.Children.Add(Pair(hint,Hint(open,$"Show {entry.Metres} m at this time in the 24-hour planner.")));
        row.Children.Add(Text(window.Weak?"Still weak, but this band may be easier to hear then.":
            window.Start==0?"The model suggests listening now.":"The model suggests this is the next promising time.",13,Muted));
        AddReminderChoice(row,entry,current,now);
    }

    private void FinishAlert(DateTimeOffset when,AlertOutcome outcome)
    {
        if(prefs.History is not {Length:>0} entries || !entries.Any(e=>e.When==when))return;
        prefs=prefs with {History=entries.Select(e=>e.When==when?e with {Outcome=outcome}:e).ToArray()};
        store.Write(prefs);
        DrawHistory();
    }
}
