using Avalonia.Automation;
using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private Button? historyButton;
    private Border? dashboardPending;
    private bool resumeOpen;
    private TextBlock? reminderCountdown;
    private TextBlock? pendingMatches,pendingReasons;
    private Button? viewMatches;
    private bool matchesOnly;
    private TextBlock? matchListStatus;

    private void UpdateCountdown(DateTimeOffset now)
    {
        if(reminderCountdown!=null && Pending.MinBy(item=>item.DueUtc) is {} next)
            reminderCountdown.Text=next.Countdown(now);
    }

    private string? PauseReason(AlertEntry entry)
    {
        if(entry.Watch!.MonitoringStation(entry,Station)==null)return entry.OriginalReturn!=null || entry.Watch.FromAnyModeHistory?
            "Paused. Check your home grid in Settings.":"Paused until you return to this route.";
        if(entry.Watch.RequiredMode=="CW" && !prefs.Rbn)return "Paused. Turn on RBN for CW.";
        if(entry.Watch.RequiredMode=="FT8" && !prefs.Ft8)return "Paused. Turn on FT8.";
        return ShowRouteActivity?null:"Paused. Turn on FT8 or RBN.";
    }

    private string ReminderTime(RetryReminder reminder)
    {
        var local=TimeZoneInfo.ConvertTime(reminder.DueUtc,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
        return $"{local:ddd d MMM HH:mm} UTC{local:zzz}";
    }
    private string SpokenReminderTime(RetryReminder reminder)
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById(Station.Zone);
        return SpokenTime(TimeZoneInfo.ConvertTime(reminder.DueUtc,zone),zone)+" station time";
    }

    private void RefreshDashboardPending()
    {
        if(dashboardPending==null)return;
        var next=Pending.MinBy(item=>item.DueUtc);
        reminderCountdown=null;
        pendingMatches=pendingReasons=null;
        viewMatches=null;
        var watches=PendingAlerts.ToArray();
        var alerts=watches.Length;
        var paused=watches.Count(e=>PauseReason(e)!=null);
        if(paused==0)resumeOpen=false;
        dashboardPending.IsVisible=next!=null || alerts>0;
        if(!dashboardPending.IsVisible){dashboardPending.Child=null;return;}

        var summary=Stack(2);
        if(testAlert)summary.Children.Add(Text("TEST DATA",12,Muted,true));
        if(next!=null)
        {
            var place=next.Destination.Length>36?next.Destination[..35]+"…":next.Destination;
            reminderCountdown=Text(next.Countdown(SessionNow),14,Ink,true);
            summary.Children.Add(reminderCountdown);
            summary.Children.Add(Text($"{next.Metres} m  •  {place}",13,Ink));
            summary.Children.Add(Hint(Text(ReminderTime(next),13,Ink),
                "Scheduled from an experimental forecast. The time uses your station time zone."));
        }
        if(alerts>0)
        {
            var count=alerts==1?"1 one-time alert":$"{alerts} one-time alerts";
            count+=paused==0?"  •  None paused":$"  •  {paused} paused";
            summary.Children.Add(Hint(Text(count,13,paused>0?Paint(Dark?"FFD496":"854807"):Accent,true),
                "Includes paused alerts for returning FT8 or RBN reports. Keep BandForecast open."));
        }
        if(alerts>0 && ShowRouteActivity)
        {
            viewMatches=Hint(Btn("View matches",()=>{
                OpenHistory(true);
            },true),"Show only pending one-time alerts with matching reports in the last 15 minutes, including paused routes.");
            pendingMatches=Text("",13,Accent,true);
            pendingReasons=Text("",13,Ink);
            summary.Children.Add(Hint(pendingMatches,"Each alert counts once if a nearby receiver heard the saved band and requested mode on its saved route. Includes paused routes."));
            summary.Children.Add(pendingReasons);
            RefreshPending(CurrentReports(SessionNow));
        }
        if(paused>0)summary.Children.Add(Text(watches.Any(e=>e.Watch!.RequiredMode!=null && PauseReason(e)!=null)?
            "Check the saved route and required reports under Resume.":ShowRouteActivity?
            "Switch back to the saved route to resume.":"Live reports are off. Turn on FT8 or RBN.",13,Muted));
        var manage=Hint(Btn("View or cancel",()=>OpenHistory()),"Review reminders and alerts in history (F9).");
        var actions=Stack(5);
        if(viewMatches!=null)actions.Children.Add(viewMatches);
        actions.Children.Add(manage);
        if(paused==0){dashboardPending.Child=Pair(summary,actions);return;}
        var choices=Stack(6);
        choices.IsVisible=resumeOpen;
        var resume=Btn("Resume…",()=>{
            resumeOpen=choices.IsVisible=!choices.IsVisible;
            if(resumeOpen)RefreshPreviewReports?.Invoke();
        },true);
        AutomationProperties.SetName(resume,"Show or hide ways to resume paused alerts");
        actions.Children.Add(resume);
        var content=Stack(8);
        content.Children.Add(Pair(summary,actions));
        content.Children.Add(choices);
        AddResumeChoices(choices,watches);
        dashboardPending.Child=content;
    }

    private readonly List<(AlertEntry Entry,TextBlock Evidence,TextBlock Status,Control Row)> pendingStatuses=new();
    private IEnumerable<AlertEntry> PendingAlerts=>
        (prefs.History??[]).Where(e=>e.CanWatch() && e.Watch!=null);

    private string HistoryLabel()
    {
        var count=Pending.Length+PendingAlerts.Count();
        return count==0?"Alert history":$"Alert history  •  {count} pending";
    }

    private Control PendingMode(AlertEntry entry)
    {
        var watch=entry.Watch!;
        const string any="Any mode";
        var choice=new ComboBox
        {
            ItemsSource=new[]{any,"FT8","CW"},
            SelectedItem=watch.RequiredMode??any,
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(choice,$"Alert mode for {entry.Metres} metres from {entry.Destination}");
        choice.SelectionChanged+=(_,_)=>
        {
            if(choice.SelectedItem is not string selected || selected==(watch.RequiredMode??any))return;
            // Ignore a stale selector if this alert fired or was cancelled while it was open.
            if(!PendingAlerts.Any(e=>ReferenceEquals(e,entry)))return;
            var updated=watch.ChangeMode(entry.Metres,selected==any?null:selected,SessionNow,
                prefs.Ft8?ft8?.Current:null,prefs.Rbn?snapshot:null);
            SetWatch(entry,updated);
        };
        return Hint(choice,"Any mode accepts any FT8 or RBN report on this band. CW needs RBN. Changing this alert leaves your listening mode and feeds alone.");
    }

    private void AddPending(StackPanel body)
    {
        var alerts=PendingAlerts.ToArray();
        int count=(matchesOnly?0:Pending.Length)+alerts.Length;
        if(count==0)
        {
            body.Children.Add(Text(matchesOnly?"No one-time alerts pending.":"No pending reminders or one-time alerts.",13,Muted));
            return;
        }
        var box=Stack(9);
        if(matchesOnly)box.Children.Add(matchListStatus=Text("",14,Accent,true));
        else box.Children.Add(Text($"Pending  •  {count}",17,Accent,true));
        Control AddItem(int metres,string destination,Control detail,string action,Action cancel,string context,Control? mode=null)
        {
            var label=$"{metres} m  •  {destination}";
            var info=Stack(2);
            info.Children.Add(Text(label,14,Ink,true));
            var button=Btn(action,()=>{
                cancel();
                var item=mode==null?"Reminder":"Alert";
                FocusHistory(store.Warning==null?$"{item} cancelled. {metres} metres from {destination}.":$"Could not cancel. {store.Warning}");
            });
            AutomationProperties.SetName(button,$"{action} for {metres} metres from {destination}. {context}");
            if(mode!=null)info.Children.Add(Pair(mode,button));
            info.Children.Add(detail);
            Control row=mode==null?Pair(info,button):info;
            box.Children.Add(row);
            return row;
        }
        if(!matchesOnly && Pending.Length>0)
        {
            box.Children.Add(Text("Scheduled reminders  •  Experimental forecast",13,Muted,true));
            foreach(var item in Pending.OrderBy(r=>r.DueUtc))
            {
                AddItem(item.Metres,item.Destination,Text(ReminderTime(item),13,Ink),
                    "Cancel reminder",()=>SaveReminders(Pending.Where(r=>r!=item).ToArray()),
                    SpokenReminderTime(item)+".");
            }
        }
        if(alerts.Length>0)
        {
            if(!matchesOnly)box.Children.Add(Text("One-time alerts  •  Last 15 min on saved routes",13,Muted,true));
            box.Children.Add(Text(matchesOnly?"Reports from the last 15 minutes. Try these listening examples. “Any mode” uses your preferred mode. Changing a filter can hide an alert.":"Choose a mode for each alert. Changes save immediately.",13,Muted));
            foreach(var entry in alerts)
            {
                var lines=Stack(2);
                var evidence=Text("",13,Ink,true);
                var status=Text("",13,Ink);
                var tune=matchesOnly?MatchingTune(entry):null;
                if(tune!=null)lines.Children.Add(ListeningDial(tune.Metres,tune.Mode,"Try",15));
                lines.Children.Add(Hint(evidence,"Nearby receivers on this alert’s saved route. FT8 covers your grid area via PSK Reporter. CW uses RBN via HamQTH.com. You may hear signals even without a report."));
                lines.Children.Add(status);
                if(!entry.Watch!.OnRoute(entry,Station) && PauseReason(entry)==null)
                    lines.Children.Add(Text("Watching this destination in the background.",13,Muted));
                if(tune!=null)AddMatchingRoute(lines,entry,tune);
                var row=AddItem(entry.Metres,entry.Destination,lines,"Cancel alert",()=>SetWatch(entry,null),
                    (entry.Watch.RequiredMode??"Any mode")+". One time only.",PendingMode(entry));
                pendingStatuses.Add((entry,evidence,status,row));
            }
        }
        if(!matchesOnly)box.Children.Add(Text("Keep BandForecast open. Cancelling an item keeps its history.",13,Muted));
        body.Children.Add(Card(box));
    }

    private (string Detail,string Summary) PendingReason(AlertEntry entry,BandActivity? band,
        bool matched,CurrentRouteReports reports,bool connected,DateTimeOffset now)
    {
        var watch=entry.Watch!;
        if(PauseReason(entry) is {} reason)return (reason,"on another route");
        if(!watch.Ready(reports,connected))
            return ("Waiting for reports to reconnect.","waiting for a connection");
        if(watch.WaitingForGap)return (matched?
            "Waiting for 15 minutes without a match, then a new report.":"Checking for a gap before the next report.",
            "waiting for a 15-minute gap");
        if(matched && watch.NewSignal(band)==null)
            return ("This report is too old for this alert. Waiting for a new one.","waiting for a newer report");
        if(prefs.LastAlertUtc is {} last && MatchAlerts.IsQuiet(now,last))
        {
            var end=TimeZoneInfo.ConvertTime(last.AddMinutes(30),TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            return ($"Alerts quiet until {end:HH:mm} UTC{end:zzz}."+
                (matched?" A match must still be recent then.":""),$"quiet until {end:HH:mm} UTC{end:zzz}");
        }
        if(!matched)return ("Waiting for a new report.","waiting for reports");
        return notice!=null?("Waiting for the open notification to close.","waiting for the open alert to close"):
            ("Checking again before alerting.","checking again before alerting");
    }

    private void RefreshPending(CurrentRouteReports reports)
    {
        var now=SessionNow;
        if(pendingStatuses.Count==0 && pendingMatches==null)return;
        // Only read the existing feeds. Never advance an alert while viewing a different route.
        var routes=new Dictionary<ReceptionRoute,BandActivity[]>{{ReceptionRoute.For(Station),reports.Bands}};
        var connected=(!prefs.Ft8 || reports.Ft8Available) && (!prefs.Rbn || reports.RbnAvailable);
        BandActivity? ReadBand(AlertEntry entry)
        {
            var watch=entry.Watch!;
            if(!routes.TryGetValue(watch.Route,out var bands))
                routes[watch.Route]=bands=RouteActivity.Read(watch.Route,now,
                    reports.Ft8Available?ft8?.Current:null,reports.RbnAvailable?snapshot:null);
            return bands.FirstOrDefault(b=>b.Metres==entry.Metres);
        }
        if(pendingMatches!=null && pendingReasons!=null)
        {
            var reasons=new List<string>();
            int total=0,uncheckedAlerts=0;
            foreach(var entry in PendingAlerts)
            {
                total++;
                var band=ReadBand(entry);
                var mode=entry.Watch!.RequiredMode;
                if(band?.ForMode(mode)!=null)
                    reasons.Add(PendingReason(entry,band,true,reports,connected,now).Summary);
                else if(reports.State!=ReportState.Available || mode=="CW" && !reports.RbnAvailable ||
                    mode=="FT8" && !reports.Ft8Available)uncheckedAlerts++;
            }
            var checkedCount=total-uncheckedAlerts;
            if(viewMatches!=null)viewMatches.IsVisible=reasons.Count>0;
            pendingMatches.Foreground=reasons.Count>0?Accent:Muted;
            pendingMatches.Text=checkedCount==0?"Matching reports unavailable":
                $"{reasons.Count} of {total} matched • last 15 min";
            var lines=reasons.GroupBy(r=>r).Select(g=>$"{g.Count()} {g.Key}").ToList();
            if(uncheckedAlerts>0 && checkedCount>0)lines.Add($"{uncheckedAlerts} couldn’t be checked");
            if(!connected && checkedCount>0)
                lines.Add(reports.Ft8Available?"RBN unavailable":"FT8 unavailable");
            pendingReasons.Text=string.Join("\n",lines);
            pendingReasons.IsVisible=lines.Count>0;
        }
        int visible=0,unavailable=0;
        foreach(var (entry,evidence,status,row) in pendingStatuses)
        {
            var watch=entry.Watch!;
            var band=ReadBand(entry);
            var match=band?.ForMode(watch.RequiredMode);
            var missing=watch.RequiredMode switch
            {
                "CW" when !reports.RbnAvailable=>prefs.Rbn?"RBN unavailable":"RBN off",
                "FT8" when !reports.Ft8Available=>prefs.Ft8?"FT8 unavailable":"FT8 off",
                _ when reports.State==ReportState.Disabled=>"Reports off",
                _ when reports.State!=ReportState.Available=>"Reports unavailable",
                _=>null
            };
            if(matchesOnly)
            {
                row.IsVisible=match!=null;
                if(missing!=null)unavailable++;
                if(match==null)continue;
                visible++;
            }
            evidence.Foreground=match==null?Ink:Accent;
            evidence.Text=match!=null?"Match • "+(watch.RequiredMode=="CW"?"CW via RBN":match.Sources):
                missing!=null?(band==null?missing:$"Band heard • {missing}"):
                band!=null?$"Band only • no {watch.RequiredMode} report":"No matching reports yet";
            if(watch.RequiredMode==null)
            {
                if(matchesOnly && match!=null)
                    evidence.Text=$"{match.Sources} • {BandActivity.ModeSummary(Station.Mode,match.MatchesMode(Station.Mode))}";
                if(reports.State==ReportState.Available && !connected)
                    evidence.Text+=reports.Ft8Available?" • RBN unavailable":" • FT8 unavailable";
            }
            status.Text=PendingReason(entry,band,match!=null,reports,connected,now).Detail;
        }
        if(matchListStatus!=null)
        {
            matchListStatus.Text=unavailable==pendingStatuses.Count?"Matching reports unavailable.":
                (visible==0?"No recent matches.":$"{visible} of {pendingStatuses.Count} matched")+
                (unavailable>0?$" • {unavailable} couldn’t be checked":"");
        }
    }
}
