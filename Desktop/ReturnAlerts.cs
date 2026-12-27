using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool HasWatches=>PendingAlerts.Any();

    private sealed record ReturnLink(AlertEntry Card,Station Target,AlertTune Tune,BandActivity? AnyModeReports,
        bool SavedMode=false);

    private Control ReturnShortcut(ReturnLink link,Window popup,Action opened)
    {
        var panel=Stack(4);
        var source=Station;
        var (card,target,tune,_,savedMode)=link;
        var switching=source!=target;
        var label=$"{tune.Metres} m {tune.Mode}";
        var action=(switching?"Switch to ":"Open ")+(savedMode?$"{card.Destination}  •  ":"")+label;
        var button=Btn(action,()=>{
            if(popup!=notice || !showingReturn)return;
            if(editing || pickingFavourite || setupOpen || source!=Station ||
                prefs.History?.Any(e=>ReferenceEquals(e,card))!=true ||
                (card.OriginalReturn is {} saved?saved.Restore(card,Station):
                    switching?card.Returned?.RestoreAnyMode(card,Station):Station)!=target)
            {
                panel.Children.Clear();
                panel.Children.Add(Text("Can’t switch right now. Check your settings and alert history.",13,Muted));
                return;
            }
            opened();
            ShowListeningDashboard();
            if(switching)SwitchDashboardRoute(target,false,tune:tune,fromPopup:true);
            else {SelectListeningBand(tune);RenderPage();}
        },true);
        if(savedMode)
        {
            button.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Content=new TextBlock{Text=action,TextWrapping=Avalonia.Media.TextWrapping.Wrap,
                TextAlignment=Avalonia.Media.TextAlignment.Center};
        }
        Avalonia.Automation.AutomationProperties.SetName(button,$"Open {label} from {card.Destination}");
        panel.Children.Add(Hint(button,"Show this destination and band for the current hour. Your preferred mode stays the same. Tune your receiver yourself."));
        if(switching)
        {
            DescribeRouteChange(panel,target);
            var changes=Stack(2);
            ShowRouteChanges(changes,target,includeReports:false);
            panel.Children.Add(changes);
        }
        return panel;
    }

    private CurrentRouteReports CurrentReports(DateTimeOffset now)=>
        CurrentRouteReports.Read(Station,checkingLiveFeeds?DateTimeOffset.UtcNow:now,prefs.Ft8,ft8?.Current,prefs.Rbn,snapshot);

    private bool HasBandWatch(AlertEntry entry,ReceptionRoute route)=>
        PendingAlerts.Any(e=>e.Metres==entry.Metres && e.Watch!.Route==route);

    private void AddHistoryWatch(StackPanel row,AlertEntry entry,Station target,ReturnNotice? fromHistory=null)
    {
        var route=ReceptionRoute.For(target);
        var mode=fromHistory?.PreferredMode??entry.ListeningMode;
        var label=$"{entry.Metres} m {mode}";
        if(entry.Watch!=null || HasBandWatch(entry,route))
        {
            if(fromHistory==null || entry.OriginalReturn==null)
                row.Children.Add(Text(missedReturnsOnly?"Alert already set for this band and route. Choose Show all to manage it.":
                    "An alert is already set. See Pending to change or cancel it.",13,Muted));
            return;
        }
        var button=Btn($"Alert once for {label}",()=>{
            if(!historyOpen || matchesOnly || prefs.History?.Any(e=>ReferenceEquals(e,entry))!=true ||
                (fromHistory==null?entry.OriginalReturn?.Restore(entry,Station):fromHistory.RestoreAnyMode(entry,Station))!=target ||
                HasBandWatch(entry,route))return;
            var now=SessionNow;
            SetWatch(entry,ReturnWatch.Start(entry,ReportsFor(target,now),now,fromHistory:fromHistory));
        });
        Avalonia.Automation.AutomationProperties.SetName(button,$"Alert once for {label} from {entry.Destination}");
        row.Children.Add(Hint(button,"Keep BandForecast open. This watches the saved destination even while you listen elsewhere. If already heard, it waits for a quiet gap and a new report. Alerts are at least 30 minutes apart."));
        if(mode=="CW"?!prefs.Rbn:!prefs.Ft8)
            row.Children.Add(Text($"This alert will pause until you turn on {(mode=="CW"?"RBN":"FT8")} in Heard recently.",13,Muted));
    }

    private void AddSentAlert(StackPanel row,AlertEntry entry,ReturnNotice sent,bool sameEvent=false)
    {
        var heading=sent.Mode==null?"Any mode alert":"Alert sent";
        var time=sameEvent?"":$"  •  {sent.When:dd MMM HH:mm} UTC{sent.When:zzz}";
        row.Children.Add(Text($"{heading}{time}  •  "+(sent.Mode=="CW"?"CW via RBN":sent.Sources),13,Muted));
        if(sent.Mode!=null)return;
        row.Children.Add(Hint(Text("Then • "+sent.ModeSummary(),14,Ink,true),
            "Your preferred mode when the alert appeared. Only FT8 and CW can be confirmed. You may still hear other modes."));
        if(sent.PreferredMode is not {} mode || !Listening.Modes.Contains(mode))return;
        // Heard again already shows a dial and recent reports for the original mode.
        if(entry.OriginalReturn!=null && mode==entry.ListeningMode)return;
        var line=Text("",14,Ink,true);
        row.Children.Add(Hint(line,"Reports from the last 15 minutes for the mode saved with this alert. No match doesn’t mean the band is closed."));
        row.Children.Add(ListeningDial(entry.Metres,mode,"Try",15));
        var target=sent.RestoreAnyMode(entry,Station);
        var alternative=new Border{IsVisible=false};
        void OpenSaved(int? other)
        {
            if(target==null || !historyOpen || matchesOnly || editing || pickingFavourite || setupOpen ||
                prefs.History?.Any(e=>ReferenceEquals(e,entry))!=true ||
                sent.RestoreAnyMode(entry,Station)!=target)return;
            var tune=new AlertTune(entry.Metres,mode);
            if(other is int metres)
            {
                if(ReportsFor(target,SessionNow).AlertAlternative(entry.Metres,mode)!=metres)
                {
                    RefreshRouteActivity();
                    return;
                }
                tune=tune.TryBand(metres);
            }
            OpenHistoryTune(target,tune);
        }
        // Older label-only cards can show the current route but cannot verify an alternative.
        anyModeChecks.Add((entry,sent.Route??entry.OriginalReturn?.Route,mode,line,reading=>
            ShowAlternative(alternative,target==null?null:reading?.AlertAlternative(entry.Metres,mode),
                mode,Accent,other=>OpenSaved(other),entry.Destination)));
        if(target==null)
        {
            if(entry.OriginalReturn==null && (sent.Route==null || sent.Route.Home==Point.Grid(Station.Grid)))
                row.Children.Add(Text("This alert doesn’t have enough information to reopen the route.",13,Muted));
            return;
        }
        if(entry.OriginalReturn==null)AddHistoryRoutePreview(row,target);
        var label=$"{entry.Metres} m {mode}";
        var open=Btn((target==Station?"Open ":"Switch to ")+label,()=>OpenSaved(null),true);
        Avalonia.Automation.AutomationProperties.SetName(open,HistoryTuneName("Any mode alert. Open saved",entry.Metres,mode,entry.Destination));
        row.Children.Add(Hint(open,"Open this destination for the current hour using the mode you preferred then. Your settings for mode stay the same. Tune your receiver yourself."));
        row.Children.Add(alternative);
        if(mode is "CW" or "FT8")AddHistoryWatch(row,entry,target,sent);
    }

    private void AddReturnChoice(StackPanel row,AlertEntry entry)
    {
        if(entry.Watch!=null)
        {
            var filter=entry.Watch.RequiredMode is {} saved?$" for {saved}":"";
            row.Children.Add(Text($"One-time alert set{filter}. See Pending above.",13,Accent,true));
            return;
        }
        if(!entry.SameLabel(Station) || !ShowRouteActivity)return;
        if(HasBandWatch(entry,ReceptionRoute.For(Station)))
        {
            row.Children.Add(Text("One alert is already set for this band and route.",13,Muted));
            return;
        }
        var mode=Listening.Canonical(Station.Mode);
        var only=new CheckBox{Content=$"Only when {mode} is heard"};
        if(mode is "FT8" or "CW")
        {
            row.Children.Add(Hint(only,$"Save {mode} for this alert, even if you change mode later. Leave unticked for any report on this band."));
            if(ModeFilterPause(true) is {} reason)
                row.Children.Add(Text($"A {mode} alert will pause. {reason}",13,Muted));
        }
        else row.Children.Add(Text("Any reported mode. Choose FT8 or CW to filter this alert.",13,Muted));
        row.Children.Add(Hint(Btn("Alert me once",()=>{
            if(!historyOpen || matchesOnly || !entry.SameLabel(Station) ||
                prefs.History?.Any(e=>ReferenceEquals(e,entry))!=true || HasBandWatch(entry,ReceptionRoute.For(Station)))return;
            var now=SessionNow;
            SetWatch(entry,ReturnWatch.Start(entry,CurrentReports(now),now,only.IsChecked==true));
        }),"Keep BandForecast open. If reports are already coming in, we wait for a gap. Any mode alerts keep the approximate route in local history. Alerts are at least 30 minutes apart."));
    }

    private void SetWatch(AlertEntry entry,ReturnWatch? watch)
    {
        var updated=prefs with {History=prefs.History!.Select(e=>ReferenceEquals(e,entry)?e with {Watch=watch}:e).ToArray()};
        store.Write(updated);
        if(store.Warning==null)
        {
            prefs=updated;
            if(watch!=null)SyncOriginalAlert();
        }
        SyncAlertTimer();
        confirmClear=false;
        DrawHistory();
    }

    private bool CheckReturns(DateTimeOffset now)
    {
        if(!HasWatches || notice!=null || !ShowRouteActivity || demoReports)return false;
        var reports=CurrentReports(now);
        var readings=new Dictionary<Station,CurrentRouteReports>{{Station,reports}};
        bool connected=(!prefs.Ft8 || reports.Ft8Available) && (!prefs.Rbn || reports.RbnAvailable);
        var entries=prefs.History!;
        for(int i=0;i<entries.Length;i++)
        {
            var entry=entries[i];
            if(entry.Watch is not {} watch || watch.MonitoringStation(entry,Station) is not {} target)continue;
            if(!readings.TryGetValue(target,out var reading))readings[target]=reading=ReportsFor(target,now);
            var (pending,signal)=watch.Check(entry,reading,now,prefs.LastAlertUtc,connected);
            if(pending==watch)continue;
            var next=entries.ToArray();
            var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            var sent=signal==null?null:ReturnNotice.Capture(local,signal,watch.RequiredMode,Station.Mode,watch.Route);
            next[i]=entry with {Watch=pending,Returned=sent??entry.Returned};
            // A saved any-mode alert can also satisfy the temporary request.
            // Keep all qualifying sources before the temporary shortcut narrows them to one mode.
            var anyModeReports=watch.RequiredMode==null?signal:null;
            var here=watch.OnRoute(entry,Station);
            var shared=here && signal!=null && originalWatch!=null && alertTune?.OriginalMetres==entry.Metres
                ?originalWatch.CheckBand(entry.Metres,reports,now,null,connected).Signal:null;
            // A simultaneous dashboard return must not replace the mode requested from history.
            var savedMode=watch.RequiredMode!=null && (entry.OriginalReturn!=null || watch.FromAnyModeHistory);
            if(!savedMode)signal=shared??signal;
            var mode=savedMode?watch.RequiredMode:
                here && alertTune?.OriginalMetres==entry.Metres && signal?.MatchesMode(PlannerMode)==true
                ?PlannerMode:entry.OriginalReturn!=null || watch.FromAnyModeHistory?watch.RequiredMode??entry.ListeningMode:null;
            var original=mode!=null && signal?.MatchesMode(mode)==true
                ?AlertEntry.BandReturn(now,target,entry.Metres,mode,shared!=null?alertTune?.Metres:null):null;
            // Record the new reception separately so the Any mode card keeps its original evidence.
            if(original!=null && watch.FromAnyModeHistory)next[i]=next[i] with {Returned=entry.Returned};
            if(original!=null && anyModeReports!=null)
            {
                original=original with {AnyModeAtReturn=sent};
                // A rearmed Heard again card keeps its own past result. The new card owns this one.
                if(entry.OriginalReturn!=null)next[i]=next[i] with {Returned=entry.Returned};
            }
            var updated=prefs with {History=original?.Prepend(next)??next,LastAlertUtc=signal==null?prefs.LastAlertUtc:now};
            // Consume before display so a restart or another feed cannot repeat the alert.
            store.Write(updated);
            if(store.Warning!=null){DrawHistory();return true;}
            prefs=updated;
            entries=next;
            if(original!=null)confirmClear=false;
            if(shared!=null)originalWatch=null;
            SyncAlertTimer();
            DrawHistory();
            if(signal==null)continue;
            UpdateOriginalAlert(reports);
            var name=entry.Destination;
            if(name.Length>36)name=name[..35]+"…";
            var heard=original?.ListeningMode??watch.RequiredMode??"signals";
            ShowPopup($"Try {entry.Metres} m again  •  {(anyModeReports??signal).Sources}",
                $"Nearby receivers heard {heard} from {name}. Your reception may differ.",
                false,original?.When,returned:signal,
                returnLink:new(original??next[i],target,new AlertTune(entry.Metres,
                    watch.RequiredMode??original?.ListeningMode??Station.Mode),anyModeReports,savedMode));
            return true;
        }
        return false;
    }
}
