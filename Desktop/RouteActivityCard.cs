using Avalonia;
using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool ShowRouteActivity=>prefs.Ft8 || prefs.Rbn;
    private bool checkingLiveFeeds;
    private string WithPlannerEvidence(string label,int metres,string mode)
    {
        if(!ShowRouteActivity)return label;
        // Recheck at selection time. The preview may have expired or a report may have arrived.
        var evidence=PlannerEvidence(CurrentReports(SessionNow),metres,mode);
        return $"{label} {(demoReports?"Test reports. ":"")}{evidence}";
    }

    private static string PlannerEvidence(CurrentRouteReports reports,int metres,string? listeningMode=null)
    {
        if(reports.State!=ReportState.Available)return "Route reports unavailable.";
        var match=reports.Bands.FirstOrDefault(b=>b.Metres==metres);
        if(match==null)return "No reports for this band on your route in the last 15 minutes.";
        var mode=Listening.Canonical(listeningMode??reports.Station.Mode);
        var matched=match.MatchesMode(mode);
        var source=matched?(mode=="FT8"?"F T 8":"R B N"):
            match.Ft8==null?"R B N":match.Rbn==null?"F T 8":"F T 8 and R B N";
        var result=matched?"Band and mode match.":"Band heard. Mode unconfirmed.";
        return $"Last 15 minutes on your route. {source}. {result}";
    }
    private readonly Dictionary<int,TextBlock> reportColumn=new();
    private StackPanel? routeLines;
    private int focusMetres;
    private bool demoReports;
    private Border? adviceCard;
    private ListeningAdvice? displayedAdvice;
    private TextBlock? alertSupport;
    private TextBlock? originalBandStatus;
    private Border? alertAlternative;
    private TextBlock? noAlternative;
    private TextBlock? alternativeSource;

    private Border ReportPanel(bool onBlue)=>new()
    {
        Background=onBlue?Paint("0C2D43"):Paint(Dark?"132D32":"E7F5F2"),
        CornerRadius=new Avalonia.CornerRadius(7),Padding=new Avalonia.Thickness(9,7),Margin=new Avalonia.Thickness(0,4,0,0)
    };

    private StackPanel AlertReportLine(bool onBlue)
    {
        var lines=Stack(4);
        alertSupport=Text("",14,onBlue?Paint("99E9D2"):Accent,true);
        var reception=ReportPanel(onBlue);
        var evidence=Stack(2);
        evidence.Children.Add(Text("Nearby reports on this route",12,onBlue?Paint("FFFFFF"):Ink,true));
        evidence.Children.Add(Hint(alertSupport,"Checks the last 15 minutes on this route using the mode in the alert. Band only means this mode is unconfirmed. FT8 covers your grid area via PSK Reporter. Only RBN reports marked CW confirm Morse code. You may still hear signals without a report."));
        reception.Child=evidence;
        lines.Children.Add(reception);
        alertAlternative=new Border{IsVisible=false,Margin=new Avalonia.Thickness(0,5,0,0)};
        evidence.Children.Add(alertAlternative);
        noAlternative=Text("",13,onBlue?Paint("FFFFFF"):Ink);
        noAlternative.IsVisible=false;
        evidence.Children.Add(noAlternative);
        if(alertTune is {OriginalMetres:int original} tune)
        {
            var originalPanel=ReportPanel(onBlue);
            var details=Stack(3);
            var dial=ListeningDial(original,tune.Mode,"Original",14);
            if(onBlue)dial.Foreground=Paint("FFFFFF");
            var originalReading=Stack(2);
            originalReading.Children.Add(dial);
            originalBandStatus=Text("",13,alertSupport.Foreground,true);
            originalReading.Children.Add(Hint(originalBandStatus,"Nearby reports from the last 15 minutes on this route. The age is for your original band and mode. Band only means the mode is unconfirmed. You may still hear signals without a report."));
            var back=OriginalBandButton(tune,original);
            back.VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center;
            details.Children.Add(Pair(originalReading,back));
            AddOriginalAlert(details,tune,original,onBlue);
            originalPanel.Child=details;
            lines.Children.Add(originalPanel);
        }
        if(!ShowRouteActivity)RefreshAlertSupport(CurrentReports(SessionNow));
        return lines;
    }

    private void RefreshAlertSupport(CurrentRouteReports reports,DateTimeOffset? checkedAt=null)
    {
        if(alertSupport==null || alertAlternative==null || noAlternative==null || alertTune==null)return;
        var now=checkedAt??SessionNow;
        alertSupport.Text=(testAlert?"TEST • ":"")+reports.DashboardAlertSupport(alertTune.Metres,alertTune.Mode,now);
        var tune=alertTune;
        var mode=Listening.Canonical(tune.Mode);
        var panel=alertAlternative;
        var report=reports.AlternativeReport(tune.Metres,mode);
        var suggestion=report?.Metres;
        var canCheck=reports.State==ReportState.Available &&
            (mode=="CW" && reports.RbnAvailable || mode=="FT8" && reports.Ft8Available);
        noAlternative.IsVisible=canCheck && suggestion==null && tune.OriginalMetres==null &&
            !reports.Bands.Any(b=>b.Metres==tune.Metres && b.MatchesMode(mode));
        if(noAlternative.IsVisible)
            noAlternative.Text=$"No other {mode} band to suggest yet. You may still hear signals.";
        if(tune.OriginalMetres is int original && originalBandStatus!=null)
        {
            originalBandStatus.Text=reports.DashboardAlertSupport(original,mode,now);
            UpdateOriginalAlert(reports,now);
            // One way back, even when reports favour the original band again.
            if(suggestion==original)suggestion=null;
        }
        ShowAlternative(panel,suggestion,mode,alertSupport.Foreground,other=>{
            if(panel!=alertAlternative || tune!=alertTune)return;
            if(CurrentReports(SessionNow).AlertAlternative(tune.Metres,mode)!=other)
            {
                RefreshRouteActivity();
                return;
            }
            SelectListeningBand(tune.TryBand(other));
            RenderPage();
        });
        // Update the age without replacing the focused button. Use the mode's own timestamp.
        if(suggestion!=null && alternativeSource!=null && (report?.Cw??report?.Ft8) is {} heard)
        {
            alternativeSource.Text=AlternativeEvidence(mode,heard,now);
        }
    }

    private static string AlternativeEvidence(string mode,DateTimeOffset heard,DateTimeOffset now)
    {
        int minutes=(int)(now-heard).TotalMinutes;
        var age=minutes<1?"less than a minute ago":$"{minutes} min ago";
        return $"{(mode=="CW"?"RBN":"PSK Reporter")} • {age}";
    }

    private void ShowAlternative(Border panel,int? suggestion,string mode,Avalonia.Media.IBrush? color,
        Action<int> choose,string? destination=null,bool separateEvidence=false)
    {
        // Keep keyboard focus when a feed refresh leaves the suggestion unchanged.
        if(Equals(panel.Tag,suggestion))return;
        panel.Tag=suggestion;
        panel.IsVisible=suggestion!=null;
        if(suggestion is not int other)
        {
            panel.Child=null;
            return;
        }
        var dial=Listening.ExampleDial(other,mode);
        var source=mode=="CW"?"RBN":"PSK Reporter";
        Control info;
        if(destination==null)
        {
            var details=Stack(2);
            details.Children.Add(Text($"{mode} heard on {other} m instead",14,color,true));
            details.Children.Add(Text(dial,16,color,true));
            alternativeSource=Text("",12,color);
            details.Children.Add(alternativeSource);
            info=details;
        }
        else if(separateEvidence)info=Text(dial,16,color,true);
        else info=Text($"{other} m • {dial}\n{mode} heard via {source}.",14,color,true);
        var button=Btn(destination==null || separateEvidence?$"Try {other} m {mode}":$"Try {other} m",()=>{
            if(Equals(panel.Tag,other))choose(other);
        },true);
        var route=destination==null?"on this route":$"from {destination}";
        Avalonia.Automation.AutomationProperties.SetName(button,$"Try {other} m in {mode} {route}");
        panel.Child=Pair(Hint(info,"The most recent report for this mode on another band with a listening example. The actual frequency may differ."),
            Hint(button,destination==null?"Show this band in the planner. Your route and mode stay the same. Tune your radio yourself.":
                $"Open {destination} on this band in {mode}. You can return to the original band on the dashboard."));
    }

    private void UpdateAdvice(BandActivity[] matches,bool available,bool simulated)
    {
        if(adviceCard==null)return;
        var advice=ListeningAdvice.Compare(plan,selected,SessionNow,matches,available,PlannerMode);
        if(displayedAdvice==advice)return;
        displayedAdvice=advice;
        adviceCard.IsVisible=advice!=null;
        if(advice==null){adviceCard.Child=null;return;}
        bool agrees=advice.Cue is ListeningCue.FirstHeard or ListeningCue.AlternativeHeard;
        bool other=advice.Cue==ListeningCue.OtherHeard;
        var color=agrees?Accent:other?Paint(Dark?"FFD496":"854807"):Ink;
        adviceCard.Background=agrees?Paint(Dark?"173F39":"D9F3E8"):
            other?Paint(Dark?"473520":"FFF0D6"):Surface;
        var content=Stack(3);
        var title=advice.Cue switch
        {
            ListeningCue.NoReports=>"No nearby reports on this route yet",
            ListeningCue.FirstHeard=>$"Heard nearby  •  {advice.Metres} m via {advice.Sources}",
            _=>advice.Title
        };
        var detail=advice.Cue switch
        {
            ListeningCue.NoReports=>"You may still hear signals.",
            ListeningCue.FirstHeard=>BandActivity.ModeSummary(PlannerMode,advice.ModeMatched)+"  •  Last 15 min",
            _=>advice.Tip
        };
        content.Children.Add(Text((simulated?"TEST • ":"")+title,15,color,true));
        content.Children.Add(Text(detail,13,Ink));
        adviceCard.Padding=new Thickness(14,8);
        adviceCard.Child=Hint(content,"Compares the current experimental forecast with the last 15 minutes on your route. A report on a band does not verify signal strength, rank or your reception.");
    }

    private void AddRouteActivity(StackPanel body,int metres)
    {
        if(!ShowRouteActivity)return;
        focusMetres=metres;
        routeLines=Stack(4);
        body.Children.Add(Card(routeLines));
        RefreshRouteActivity();
    }

    private void RefreshRouteActivity()
    {
        RefreshPreviewReports?.Invoke();
        refreshFavouriteReports?.Invoke();
        if(routeLines==null && !HasHistoryChecks && pendingMatches==null && pendingStatuses.Count==0 && alertSupport==null)return;
        var now=checkingLiveFeeds?DateTimeOffset.UtcNow:SessionNow;
        var reports=CurrentReports(now);
        RefreshAlertSupport(reports,now);
        RefreshPending(reports);
        if(HasHistoryChecks)RefreshHistoryChecks(reports,now);
        if(routeLines==null)return;
        var status=new List<string>();
        if(prefs.Ft8 && !reports.Ft8Available)status.Add(ft8?.Retrying==true?"FT8 reconnecting":ft8?.Waiting.StartsWith("FT8 paused")==true?"FT8 paused":"FT8 connecting");
        if(prefs.Rbn && !reports.RbnAvailable)status.Add(rbnPaused!=null?"RBN paused":feedError || snapshot!=null?"RBN unavailable":nextPoll>now && feedRequest==null?"RBN waiting":"RBN checking");
        DrawRouteActivity(reports.Bands,reports.State==ReportState.Available,string.Join("  •  ",status));
    }

    private void DrawRouteActivity(BandActivity[] matches,bool available,string status,bool simulated=false)
    {
        if(routeLines==null)return;
        UpdateAdvice(matches,available,simulated);
        foreach(var (metres,text) in reportColumn)
        {
            var match=matches.FirstOrDefault(b=>b.Metres==metres);
            text.Text=match?.Sources??"–";
            text.Foreground=match==null?Muted:Accent;
        }
        routeLines.Children.Clear();
        routeLines.Children.Add(Text((simulated?"TEST REPORTS":"HEARD ON MY ROUTE")+"   /   LAST 15 MIN",12,Accent,true));
        routeLines.Children.Add(Text(RouteName,13,Muted));
        if(status.Length>0)routeLines.Children.Add(Text(status,13,Muted));
        string credits=string.Join("  •  ",new[]{
            prefs.Ft8?"Local FT8 via PSK Reporter":null,
            prefs.Rbn?"RBN via HamQTH.com":null}.Where(x=>x!=null));
        if(!available)
        {
            routeLines.Children.Add(Text(credits,12,Muted));
            return;
        }
        if(matches.Length==0)
        {
            if(displayedAdvice==null)routeLines.Children.Add(Text(NoMatch,14,Ink,true));
            routeLines.Children.Add(Text(credits,12,Muted));
            return;
        }
        if(displayedAdvice==null && focusMetres>0 && !matches.Any(m=>m.Metres==focusMetres))
            routeLines.Children.Add(Text($"{focusMetres} m   •   No matching reports yet",14,Ink,true));
        foreach(var m in matches.OrderByDescending(m=>m.Metres==focusMetres))
        {
            var times=new List<string>();
            if(m.Ft8 is {} f)times.Add($"FT8 {f:HH:mm}");
            if(m.Rbn is {} r)times.Add($"RBN ~{r:HH:mm}");
            routeLines.Children.Add(Pair(Text($"{m.Metres} m",14,Accent,true),
                Text(string.Join("   ·   ",times)+" UTC",13,Ink,m.Metres==focusMetres),"56,*"));
        }
        if(displayedAdvice==null)routeLines.Children.Add(Text(selected>0?"These reports are recent, even when you select a future hour.":
            "Other receivers heard these bands. Your mode and reception may differ.",13,Muted));
        routeLines.Children.Add(Text(credits,12,Muted));
        if(matches.Any(m=>m.Rbn!=null))
            routeLines.Children.Add(Text("~ marks the latest time for a group of receivers. A nearby receiver may have heard it earlier.",12,Muted));
    }
}
