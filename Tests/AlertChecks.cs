using BandForecast.Core;
using System.Text;

internal static class AlertChecks
{
    public static void Run(Action<bool,string> check)
    {
        var hour=new DateTimeOffset(2026,11,1,5,0,0,TimeSpan.Zero);
        var station=new Station();
        var plan=new ExperimentalPlan([new(hour,[Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak,
            Outlook.First,Outlook.Possible,Outlook.Weak])],[new(5,new double[7],[9,48,55,20,15,8,12])],50);
        Ft8Window Heard(int minute,int hz=14075000)
        {
            var sample=new Ft8Window();
            var now=hour.AddMinutes(minute);
            sample.Add(Encoding.UTF8.GetBytes($$$"""{"sq":90,"md":"FT8","f":{{{hz}}},"t":{{{now.ToUnixTimeSeconds()}}},"sl":"IO91","rl":"FN84"}"""),now);
            return sample;
        }
        var rbn=HamQth.Parse("""
            {"locations":[{"call":"TX","grid":"IO91","source":"callbook"},{"call":"RX","grid":"FN84","source":"skimmer"}],
            "spots":[{"dxcall":"TX","band":"20M","freq":14017,"mode":"CW","age":2,"skimmers":[{"call":"RX"}]}]}
            """u8.ToArray(),hour,hour);
        var alert=ListeningAdvice.Compare(plan,0,hour,[new BandActivity(20,hour,hour)],true,"CW")!;
        var custom=station with {Zone="America/New_York",Destination="Custom",CustomName="Test town",Callsign="PRIVATE"};
        var savedFt=AlertEntry.BandReturn(hour,custom,20,"FT8");
        var ftNotice=ReturnNotice.Capture(hour,new(20,hour,hour),null,"Digital",ReceptionRoute.For(custom));
        var savedNotice=System.Text.Json.JsonSerializer.Deserialize<ReturnNotice>(
            System.Text.Json.JsonSerializer.Serialize(ftNotice));
        check(savedNotice is {PreferredMode:"FT8",ModeMatched:true,Sources:"FT8 + RBN",Mode:null} &&
            savedNotice.Route==ReceptionRoute.For(custom) &&
            savedNotice.ModeSummary()=="Band and mode match • FT8 heard",
            "Any mode alert retains preferred FT8 and both sources after reload");
        var elsewhere=station with {Destination="Custom",CustomName="Test town",CustomGrid="JN18",DistanceKm=40};
        foreach(var destination in new[]{custom,custom with {CustomGrid="QF56"},station,
            station with {Destination="Regional",DistanceKm=1735},station with {Destination="Nearby",DistanceKm=80}})
        {
            var notice=ftNotice with {Route=ReceptionRoute.For(destination)};
            var card=savedFt with {Destination=AlertEntry.DestinationLabel(destination),OriginalReturn=null,
                ListeningMode=null,ReminderBands=[40],Returned=notice};
            var reopened=notice.RestoreAnyMode(card,elsewhere);
            check(reopened!=null && ReceptionRoute.For(reopened)==notice.Route && card.SameLabel(reopened) &&
                reopened.Mode==elsewhere.Mode && reopened.Callsign==elsewhere.Callsign &&
                notice.RestoreAnyMode(card,elsewhere with {Grid="AA00aa"})==null &&
                (notice with {Route=null}).RestoreAnyMode(card,elsewhere)==null &&
                (notice with {Route=notice.Route! with {RadiusKm=999}}).RestoreAnyMode(card,elsewhere)==null,
                $"Restore Any mode destination only on an exact route match: {destination.Destination} {destination.CustomGrid}");
        }
        check(ftNotice.RestoreAnyMode(savedFt,elsewhere)?.CustomName==custom.CustomName &&
            (ftNotice with {PreferredMode=null}).RestoreAnyMode(savedFt,elsewhere)==null &&
            (ftNotice with {Route=ReceptionRoute.For(elsewhere)}).RestoreAnyMode(savedFt,elsewhere)==null,
            "Shared return validates its preferred mode and saved destination");
        var oldNotice=System.Text.Json.JsonSerializer.Deserialize<ReturnNotice>(
            """{"When":"2026-11-01T05:00:00Z","Sources":"RBN","Mode":null}""");
        check(oldNotice?.ModeSummary()=="Mode match not recorded" &&
            ReturnNotice.Capture(hour,new(20,null,hour),null,"CW").ModeSummary()=="Band only • CW unconfirmed" &&
            ReturnNotice.Capture(hour,new(20,null,hour,hour),"CW","FT8") is {Mode:"CW",PreferredMode:null,ModeMatched:null},
            "Older notices, non-CW RBN spots and filtered alerts stay distinct");
        var ftNow=CurrentRouteReports.Read(custom,hour,true,Heard(0),true,rbn);
        var ftSuggestion=savedFt with {OriginalReturn=null,ListeningMode=null,ReminderBands=[40],Returned=ftNotice};
        var savedModeWatch=ReturnWatch.Start(ftSuggestion,ftNow,hour,fromHistory:ftNotice);
        var pendingFt=ftSuggestion with {Watch=savedModeWatch};
        check(savedModeWatch is {RequiredMode:"FT8",FromAnyModeHistory:true,WaitingForGap:true} &&
            savedModeWatch.MonitoringStation(pendingFt,elsewhere)?.Target()==custom.Target() &&
            savedModeWatch.MonitoringStation(pendingFt,elsewhere with {Grid="AA00aa"})==null &&
            !RouteAlertChanges.Compare([pendingFt],custom,elsewhere).Any,
            "Any mode history follows saved FT8 without a route switch or false pause");
        var historyWatch=ReturnWatch.Start(savedFt,ftNow,hour);
        var persistedFt=System.Text.Json.JsonSerializer.Deserialize<AlertEntry>(
            System.Text.Json.JsonSerializer.Serialize(savedFt with {Watch=historyWatch}))!;
        check(persistedFt.ValidHistoryItem() && persistedFt.Watch==historyWatch &&
            historyWatch is {RequiredMode:"FT8",WaitingForGap:true} &&
            historyWatch.MonitoringStation(savedFt,station with {Destination="Regional"})?.CustomName==custom.CustomName &&
            historyWatch.MonitoringStation(savedFt,station with {Grid="AA00aa"})==null,
            "A saved FT8 return follows its original destination and home after restart");
        var ftGapHistory=historyWatch.Check(savedFt,ftNow with {Bands=[]},hour.AddMinutes(16),null,true).Pending!;
        var ftLaterHistory=CurrentRouteReports.Read(custom,hour.AddMinutes(17),true,Heard(17),false,null);
        var ftAgain=savedModeWatch.Check(pendingFt,ftNow with {Bands=[]},hour.AddMinutes(16),null,true).Pending!;
        check(ftAgain.Check(pendingFt,ftLaterHistory,hour.AddMinutes(17),null,true) is {Pending:null,Signal.Sources:"FT8"} &&
            ftAgain.Check(pendingFt,ftLaterHistory with {Ft8Available=false},hour.AddMinutes(17),null,true).Signal==null,
            "A fresh FT8 match requires the saved feed after a gap");
        check(!ftGapHistory.WaitingForGap &&
            ftGapHistory.Check(savedFt,ftLaterHistory,hour.AddMinutes(17),hour,true).Signal==null &&
            ftGapHistory.Check(savedFt,ftLaterHistory,hour.AddMinutes(17),null,true) is {Pending:null,Signal.Sources:"FT8"},
            "A fresh FT8 return consumes the history alert once outside quiet time");
        var entry=AlertEntry.Capture(hour,custom,plan,alert);
        var returnJson=System.Text.Json.JsonSerializer.Serialize(AlertEntry.BandReturn(hour,custom,6,"FT8"));
        var missed=System.Text.Json.JsonSerializer.Deserialize<AlertEntry>(returnJson)!;
        var fromAlternative=AlertEntry.BandReturn(hour,custom,20,"FT8",40) with {Outcome=AlertOutcome.TimedOut};
        var savedReturn=System.Text.Json.JsonSerializer.Deserialize<AlertEntry>(
            System.Text.Json.JsonSerializer.Serialize(fromAlternative))!;
        check(savedReturn.ValidHistoryItem() && savedReturn.AlternativeMetres==40 &&
            savedReturn.Reason().Contains("While you tried 40 m") && savedReturn.Metres==20 &&
            savedReturn.OriginalReturn!.Restore(savedReturn,station)?.CustomName==custom.CustomName &&
            !(savedReturn with {AlternativeMetres=20}).ValidHistoryItem() &&
            !(savedReturn with {AlternativeMetres=99}).ValidHistoryItem() &&
            !returnJson.Contains("AlternativeMetres") && missed.AlternativeMetres==null,
            "missed return preserves the alternative separately from the original band and loads older history");
        check(missed.ValidHistoryItem() && missed.When.Offset.TotalHours==-4 && !returnJson.Contains("PRIVATE") &&
            missed.Reason().Contains("PSK Reporter") && !missed.Reason().Contains("forecast") &&
            missed.OriginalReturn!.Restore(missed,station)?.CustomName==custom.CustomName &&
            missed.OriginalReturn.Restore(missed,station with {Grid="JN18"})==null &&
            !(missed with {ListeningMode="CW"}).ValidHistoryItem() && !(missed with {Metres=99}).ValidHistoryItem(),
            "original FT8 returns preserve route and time outside the model without changing home or saving callsigns");
        var suggestion=AlertEntry.Suggestion(hour.ToOffset(TimeSpan.FromHours(-4)),
            [new(20,"London",hour,false),new(40,"London",hour,true)],new(6,hour,hour));
        var json=System.Text.Json.JsonSerializer.Serialize(suggestion);
        var savedSuggestion=System.Text.Json.JsonSerializer.Deserialize<AlertEntry>(json)!;
        check(savedSuggestion.ValidHistoryItem() && savedSuggestion.When.Offset.TotalHours==-4 &&
            savedSuggestion.Reason().Contains("6 m from London via FT8 + RBN") && savedSuggestion.Reason().Contains("20 m, 40 m") &&
            !json.Contains("Route") && !savedSuggestion.Reason().Contains("ranked"),
            "saved grouped suggestion preserves time and reports outside model bands without route data");
        check(entry.ValidHistoryItem() && !(savedSuggestion with {Metres=20}).ValidHistoryItem() &&
            !(savedSuggestion with {ReminderBands=[]}).ValidHistoryItem() && !(savedSuggestion with {Metres=99}).ValidHistoryItem(),
            "ordinary history still loads and invalid alternatives are filtered");
        var repeated=AlertEntry.Capture(hour.AddHours(1),custom,plan,alert);
        check(entry.When.Hour==1 && repeated.When.Hour==1 && entry.When.Offset!=repeated.When.Offset &&
            entry.Destination=="Test town" && entry.Sources=="FT8 + RBN" && entry.First,"alert history retains original DST offsets and sources");
        AlertEntry[] history=[];
        for(int i=0;i<40;i++)history=(entry with {When=hour.AddHours(i)}).Prepend(history);
        var encoded=System.Text.Json.JsonSerializer.Serialize(history);
        var restored=System.Text.Json.JsonSerializer.Deserialize<AlertEntry[]>(encoded)!;
        check(restored.Length==30 && restored[0].When==hour.AddHours(39) && restored[^1].When==hour.AddHours(10)
            && !encoded.Contains("PRIVATE") && !encoded.Contains(custom.Grid),"bounded newest-first alert history without station identifiers");
        var alerts=new MatchAlerts();
        var exactRoute=new MatchAlerts();
        var cwStation=station with {Mode="CW"};
        var ft8Station=station with {Mode="FT8"};
        var rtty=rbn with {Signals=[rbn.Signals.Single() with {Mode="RTTY"}]};
        var weakPlan=plan with {Readings=[plan.Readings[0] with {SnrDb=new double[7]}]};
        check(exactRoute.Check(hour,null,cwStation,plan,0,Heard(0),rtty,true)==null &&
            exactRoute.Check(hour,null,cwStation,weakPlan,0,null,rbn,true)==null &&
            exactRoute.Check(hour,null,cwStation,plan,1,null,rbn,true)==null &&
            exactRoute.Check(hour,null,cwStation,plan,0,Heard(0),rbn,true) is
                {Cue:ListeningCue.FirstHeard,Sources:"RBN",Metres:20} &&
            exactRoute.Check(hour,null,cwStation,plan,0,null,rbn,true)==null,
            "current route waits for CW on the promising first band and suppresses repeats");
        var exactDigital=new MatchAlerts();
        check(exactDigital.Check(hour,null,ft8Station,plan,0,Heard(0,7075000),rbn,true)==null &&
            exactDigital.Check(hour,null,ft8Station,plan,0,Heard(0),rbn,true) is
                {Sources:"FT8",Metres:20} &&
            new MatchAlerts().Check(hour,null,station,plan,0,Heard(0),rbn,true)==null &&
            new MatchAlerts().Check(hour.AddMinutes(3),null,cwStation,plan,0,Heard(3),rbn,true)==null &&
            new MatchAlerts().Check(hour,hour.AddMinutes(-10),ft8Station,plan,0,Heard(0),null,true)==null &&
            new MatchAlerts().Check(hour,null,ft8Station with {Destination="Custom",CustomGrid="QF56"},plan,0,Heard(0),null,true)==null,
            "current route mode filter rejects alternatives, unsupported modes, stale evidence, cooldown and unrelated routes");
        var monitor=new FavouriteAlerts();
        var match=CurrentRouteReports.Read(station,hour,true,Heard(0),true,rbn);
        var missing=match with {Bands=[],State=ReportState.Unavailable};
        var silent=match with {Bands=[]};
        var filtered=new FavouriteAlerts();
        var cw=match with {Station=station with {Mode="CW"}};
        var digital=match with {Station=station with {Mode="FT8"}};
        var otherMode=cw with {Bands=[new BandActivity(20,hour,hour)]};
        var skipped=filtered.Check([],otherMode,true,20,false,hour,null,true);
        var heardCw=filtered.Check(skipped.Episodes,cw,true,20,false,hour.AddSeconds(5),null,true);
        check(skipped.Signal==null && skipped.Episodes.Length==0 && heardCw.Signal?.CwHeard==true &&
            filtered.Check(heardCw.Episodes,cw,true,20,false,hour.AddSeconds(10),null,true).Signal==null &&
            filtered.Check([],digital,true,20,false,hour,null,true).Signal?.Ft8!=null,
            "filtered favourites wait for actual CW or FT8 without consuming a band-only report or repeating");
        check(filtered.Check([],match,true,20,false,hour,null,true).Signal==null &&
            filtered.Check([],cw,true,20,true,hour,null,true).Signal==null &&
            filtered.Check([],digital,true,40,false,hour,null,true).Signal==null &&
            filtered.Check([],cw with {RbnAvailable=false},false,20,false,hour,null,true).Signal==null &&
            filtered.Check([],digital with {Ft8Available=false},false,20,false,hour,null,true).Signal==null &&
            filtered.Check([],cw,true,20,false,hour,hour.AddMinutes(-5),true).Signal==null,
            "mode-only alerts respect selected feed, band, strength and quiet period");
        var waiting=heardCw.Episodes;
        filtered.Pause();
        for(int seconds=0;seconds<=900;seconds+=15)
            waiting=filtered.Check(waiting,otherMode,true,20,false,hour.AddSeconds(seconds),null,true).Episodes;
        check(waiting.Length==0 && filtered.Check(waiting,cw,true,20,false,hour.AddMinutes(31),hour,true).Signal!=null,
            "other modes do not prevent a later fresh mode-only opening");
        check(monitor.Check([],match,true,20,true,hour,null).Signal==null &&
            monitor.Check([],match,true,40,false,hour,null).Signal==null &&
            monitor.Check([],match,true,null,false,hour,null).Signal==null &&
            monitor.Check([],missing,false,20,false,hour,null).Signal==null,
            "favourite alerts need a promising first band and fresh evidence");
        var firstMatch=monitor.Check([],match,true,20,false,hour,null);
        var restoredEpisodes=System.Text.Json.JsonSerializer.Deserialize<FavouriteEpisode[]>(
            System.Text.Json.JsonSerializer.Serialize(firstMatch.Episodes))!;
        var later=hour.AddMinutes(35);
        monitor=new FavouriteAlerts();
        var again=CurrentRouteReports.Read(station,later,true,Heard(35),false,null);
        check(firstMatch.Signal?.Sources=="FT8 + RBN" &&
            monitor.Check(restoredEpisodes,again,true,20,false,later,hour).Signal==null &&
            monitor.Check(restoredEpisodes,missing,false,20,false,later,hour).Episodes.Length==1 &&
            monitor.Check(restoredEpisodes,silent,true,20,false,later,hour).Episodes.Length==1,
            "favourite alert suppression survives restart, source change and outages");
        var muted=monitor.Check([],match,true,20,false,hour,hour.AddMinutes(-10));
        check(muted.Signal==null && muted.Episodes.Length==1 &&
            monitor.Check(muted.Episodes,again,true,20,false,later,hour).Signal==null,
            "favourite quiet period does not queue repeat alerts");
        var episodes=restoredEpisodes;
        for(int seconds=0;seconds<=900;seconds+=15)
            episodes=monitor.Check(episodes,silent,true,null,true,later.AddSeconds(seconds),hour).Episodes;
        check(episodes.Length==0 && monitor.Check(episodes,CurrentRouteReports.Read(station,hour.AddMinutes(51),
            true,Heard(51),false,null),true,20,false,hour.AddMinutes(51),hour).Signal?.Sources=="FT8",
            "fresh activity after a connected quiet window can alert again");
        check(alerts.Check(hour,null,station,null,0,Heard(0),rbn)==null &&
            alerts.Check(hour,null,station,plan,1,Heard(0),rbn)==null &&
            alerts.Check(hour,null,station,plan,0,null,null)==null &&
            alerts.Check(hour,null,station,plan,0,Heard(0,21075000),null)==null &&
            alerts.Check(hour,null,station with {Destination="Custom",CustomGrid="QF56"},plan,0,Heard(0),rbn)==null,
            "silent for sample, future, offline, weak alternative and unrelated route");
        check(alerts.Check(hour,null,station,plan,0,null,rbn)?.Cue==ListeningCue.FirstHeard &&
            alerts.Check(hour,null,station,plan,0,Heard(0),null)==null,"same band stays quiet across feeds");
        check(new MatchAlerts().Check(hour.AddMinutes(29),hour,station,plan,0,Heard(29,7075000),null)==null &&
            new MatchAlerts().Check(hour.AddMinutes(30),hour,station,plan,0,Heard(30,7075000),null)?.Cue==ListeningCue.AlternativeHeard,
            "saved quiet period covers all bands after restart");
        for(int i=1;i<=32;i++)
            if(alerts.Check(hour.AddMinutes(i),hour,station,plan,0,Heard(i),null)!=null)
                throw new Exception("Ongoing activity repeated");
        check(alerts.Check(hour.AddMinutes(33),hour,station,plan,0,null,rbn)==null &&
            alerts.Check(hour.AddMinutes(34),hour,station,plan,0,Heard(34),null)==null,
            "continuous reports and short reconnect stay quiet beyond cooldown");
        var interrupted=new MatchAlerts();
        var wake=hour.AddMinutes(36);
        var oldDigital=Heard(0);
        var expired=CurrentRouteReports.Read(station,wake,true,oldDigital,true,rbn);
        check(expired.Bands.Length==0 && !expired.RbnAvailable &&
            CurrentRouteReports.Read(station,wake,true,null,true,rbn).State==ReportState.Unavailable,
            "Wake drops stale FT8 and RBN evidence and distinguishes disconnected feeds");
        check(interrupted.Check(hour,null,station,plan,0,Heard(0),null)!=null &&
            interrupted.Check(wake,hour,station,plan,0,null,rbn)==null &&
            interrupted.Check(wake,hour,station,plan,0,new Ft8Window(),null)==null &&
            interrupted.Check(wake.AddSeconds(5),hour,station,plan,0,Heard(36),null)==null,
            "An empty FT8 reconnect after sleep cannot repeat an alert after cooldown");
        var pause=new MatchAlerts();
        var cwAgain=new HamQth(wake,rbn.Signals.Select(s=>s with {Utc=wake}).ToArray());
        check(pause.Check(hour,null,cwStation,plan,0,null,rbn,true)!=null &&
            pause.Check(wake,hour,cwStation,plan,0,null,new HamQth(wake,[]),true)==null &&
            pause.Check(wake.AddSeconds(5),hour,cwStation,plan,0,null,cwAgain,true)==null,
            "Missed timer ticks and an empty RBN snapshot cannot repeat a CW alert");
        var partial=new MatchAlerts();
        check(partial.Check(hour,null,station,plan,0,Heard(0),rbn)!=null,"First combined alert");
        var noReports=new Ft8Window();
        for(int second=5;second<=2160;second+=5)
            partial.Check(hour.AddSeconds(second),hour,station,plan,0,noReports,null,allConnected:false);
        check(partial.Check(wake,hour,station,plan,0,noReports,cwAgain)==null,
            "Partial outage cannot re-arm a combined alert while one feed stays empty");
        var oldReminder=new RetryReminder(20,"London",hour,false);
        var recentReminder=oldReminder with {Metres=40,DueUtc=wake.AddMinutes(-2)};
        var afterSleep=RetryReminder.Poll([oldReminder,recentReminder,recentReminder],wake);
        check(afterSleep.Due.SequenceEqual([recentReminder]) &&
            RetryReminder.Poll(afterSleep.Remaining,wake.AddSeconds(30)).Due.Length==0,
            "Wake drops expired reminders and delivers a recent reminder exactly once");
        // Observe a real quiet interval rather than skipping all of its timer ticks.
        var empty=new Ft8Window();
        for(int seconds=5;seconds<900;seconds+=5)
            if(alerts.Check(hour.AddMinutes(34).AddSeconds(seconds),hour,station,plan,0,empty,null)!=null)
                throw new Exception("Alert with no evidence");
        check(alerts.Check(hour.AddMinutes(49),hour,station,plan,0,Heard(34),null)==null &&
            alerts.Check(hour.AddMinutes(50),hour,station,plan,0,Heard(50),null)?.Metres==20,
            "fresh episode after quiet interval can alert");
        check(new MatchAlerts().Check(hour.AddMinutes(16),null,station,plan,0,Heard(0),rbn)==null &&
            new MatchAlerts().Check(hour.AddHours(1),null,station,plan,0,Heard(60),null)==null,
            "expired feeds and forecast hours cannot alert");
    }
}
