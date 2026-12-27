using BandForecast.Core;
using System.Text;

internal static class RouteChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.FromUnixTimeSeconds(1795388500);
        var station=new Station();
        var route=ReceptionRoute.For(station);
        var reversed=ReceptionRoute.For(station with{Grid="IO91wm",Destination="Custom",CustomGrid=station.Grid});
        var other=ReceptionRoute.For(station with{Destination="Custom",CustomGrid="CM87"});
        var sample=new Ft8Window();
        void Add(int id,string sender,string receiver)=>sample.Add(Encoding.UTF8.GetBytes(
            $$$"""{"sq":{{{id}}},"f":14075528,"md":"FT8","t":1795388499,"sl":"{{{sender}}}","rl":"{{{receiver}}}"}"""),now);
        Add(1,"io91wm12","FN84");
        Add(2,"IO91","CM87");
        Add(3,"FN84","IO91");
        Add(4,"UNKNOWN","FN84");
        Add(5,"CM87","FN84tl");
        Add(6,"IO91","FN84TLxx");
        Add(7,"IO91","IO91");
        Add(8,"CM87","FN84");
        check(sample.Recent(now).Length==8 && sample.Recent(now,route).Length==1 &&
            sample.Recent(now,reversed).Length==1 && sample.Recent(now,other).Length==2,
            "FT8 requires both ends in order and refilters the same reports");
        check(route.RadiusKm==250 && ReceptionRoute.For(station with{Destination="Nearby"}).RadiusKm<40,
            "short routes use smaller matching areas");
        var json="""
        {"locations":[{"call":"A","grid":"FN84","source":"skimmer"},{"call":"B","grid":"CM87","source":"skimmer"},
          {"call":"C","grid":"IO91","source":"callbook"},{"call":"D","grid":"IO91","source":"dxcc"},
          {"call":"E","grid":"FN84","source":"callbook"},{"call":"F","grid":"IO91","source":"skimmer"}],
        "spots":[
          {"dxcall":"C","freq":14013,"mode":"CW","age":20,"band":"20M","skimmers":[{"call":"B"},{"call":"A"},{"call":"A"}]},
          {"dxcall":"C","freq":14014,"mode":"CW","age":21,"band":"20M","skimmers":[{"call":"B"}]},
          {"dxcall":"C","freq":14015,"mode":"CW","age":22,"band":"20M","skimmers":[{"call":"E"}]},
          {"dxcall":"D","freq":14016,"mode":"CW","age":23,"band":"20M","skimmers":[{"call":"A"}]},
          {"dxcall":"?","freq":14017,"mode":"CW","age":24,"band":"20M","skimmers":[{"call":"A"}]},
          {"dxcall":"E","freq":14018,"mode":"CW","age":25,"band":"20M","skimmers":[{"call":"F"}]}]}
        """u8.ToArray();
        var feed=HamQth.Parse(json,now,now);
        check(feed.Recent(now).Length==6 && feed.Recent(now,route).Single().Hz==14013000 &&
            feed.Recent(now,reversed).Single().Hz==14018000 && feed.Recent(now,other).Length==0,
            "RBN groups count once, require receiver site, exclude country guesses and unknown origins");
        var both=RouteActivity.Read(station,now,sample,feed).Single();
        var favouriteReports=CurrentRouteReports.Read(station,now,true,sample,true,feed);
        // Advancing the dashboard clock purges expired spots. Keep its window separate.
        var dashboardSample=new Ft8Window();
        dashboardSample.Add("""{"sq":1,"f":14075528,"md":"FT8","t":1795388499,"sl":"IO91","rl":"FN84"}"""u8.ToArray(),now);
        string Dashboard(string mode,int band=20,int minutes=0)=>CurrentRouteReports.Read(
            station with {Mode=mode},now.AddMinutes(minutes),true,dashboardSample,true,feed).BandSupport(band,includeMode:true);
        check(Dashboard("FT8")=="Heard on 20 m • FT8 + RBN\nBand and mode match • FT8 heard" &&
            Dashboard("CW").EndsWith("Band and mode match • CW heard") &&
            Dashboard("CW",minutes:3)=="Heard on 20 m • FT8\nBand only • CW unconfirmed" &&
            Dashboard("SSB voice").EndsWith("Band only • SSB voice unconfirmed") &&
            Dashboard("FT8",40)=="No report on 40 m yet" &&
            Dashboard("CW",minutes:15)=="No report on 20 m yet",
            "dashboard favourites check selected mode on the predicted band and drop expired matches");
        var unconfirmed=CurrentRouteReports.Read(station,now,false,null,false,null);
        var stale=CurrentRouteReports.Read(station,now.AddMinutes(4),false,null,true,feed);
        check(favouriteReports.DashboardAlertSupport(20,"CW")=="Band and mode match • CW heard\nLast 15 min • 20 m via RBN" &&
            favouriteReports.DashboardAlertSupport(20,"FT8")=="Band and mode match • FT8 heard\nLast 15 min • 20 m via PSK Reporter" &&
            favouriteReports.DashboardAlertSupport(20,"SSB voice")=="Band only • SSB voice unconfirmed\nLast 15 min • 20 m via FT8 + RBN" &&
            favouriteReports.DashboardAlertSupport(40,"FT8")=="Last 15 min • No reports on 40 m" &&
            unconfirmed.DashboardAlertSupport(20,"CW")=="Last 15 min • Reports off" &&
            stale.DashboardAlertSupport(20,"CW")=="Last 15 min • Reports unavailable" &&
            CurrentRouteReports.Read(station,now,false,null,true,feed).DashboardAlertSupport(20,"FT8")=="Last 15 min • RBN on 20 m • No FT8 data",
            "Switched alert labels distinguish matching mode, band only, no reports and feed loss");
        check(favouriteReports.AlertSupport(20,"FT8")=="FT8 heard on 20 m" &&
            favouriteReports.AlertSupport(20,"CW")=="CW heard on 20 m via RBN" &&
            favouriteReports.AlertSupport(20,"SSB voice")=="FT8 + RBN on 20 m • SSB voice unconfirmed" &&
            favouriteReports.AlertSupport(40,"CW")=="No reports on 40 m" &&
            unconfirmed.AlertSupport(20,"CW")=="Reports off" && stale.AlertSupport(20,"CW")=="Reports unavailable",
            "selected alert evidence follows the temporary band and mode independently of station mode");
        check(CurrentRouteReports.Read(station,now,false,null,true,feed).AlertSupport(20,"FT8")=="RBN on 20 m • No FT8 data" &&
            CurrentRouteReports.Read(station,now,true,sample,false,null).AlertSupport(20,"CW")=="FT8 on 20 m • No RBN data for CW" &&
            CurrentRouteReports.Read(station,now.AddMinutes(15),true,dashboardSample,false,null).AlertSupport(20,"FT8")=="No reports on 20 m",
            "missing mode feeds and expired FT8 reports never confirm a selected alert");
        var alternatives=favouriteReports with {Bands=[
            new(20,now.AddSeconds(-10),now,now.AddMinutes(-2)),
            new(40,now.AddMinutes(-1),now.AddMinutes(-1),now.AddMinutes(-1)),
            new(60,now,now,now),new(15,null,now)]};
        check(alternatives.AlertAlternative(15,"FT8")==20 && alternatives.AlertAlternative(15,"CW")==40 &&
            alternatives.AlertAlternative(20,"FT8")==null && alternatives.AlertAlternative(40,"CW")==null &&
            alternatives.AlertAlternative(15,"SSB voice")==null,
            "alert alternatives require the same mode, rank by its timestamp and skip missing dials");
        check(alternatives.AlternativeReport(15,"FT8") is {Metres:20,Rbn:null,Cw:null} digital &&
            digital.Ft8==now.AddSeconds(-10) &&
            (alternatives with {Bands=[alternatives.Bands[0]]}).AlternativeReport(15,"CW") is {Metres:20,Ft8:null} morse &&
            morse.Cw==now.AddMinutes(-2) && morse.Rbn==morse.Cw,
            "alternative age uses the selected mode even when another report is newer");
        check((alternatives with {RbnAvailable=false}).AlertAlternative(15,"CW")==null &&
            (alternatives with {Ft8Available=false}).AlertAlternative(15,"FT8")==null &&
            stale.AlertAlternative(40,"CW")==null && unconfirmed.AlertAlternative(40,"FT8")==null &&
            CurrentRouteReports.Read(station,now.AddMinutes(15),true,dashboardSample,false,null).AlertAlternative(40,"FT8")==null,
            "no alert alternative from an unavailable feed or expired report");
        var goodMatch=favouriteReports.Priority(20,false);
        var weakMatch=favouriteReports.Priority(20,true);
        var forecastOnly=favouriteReports.Priority(40,false);
        var cwReports=favouriteReports with {Station=station with {Mode="CW"}};
        var ft8Reports=favouriteReports with {Station=station with {Mode="FT8"}};
        var exact=cwReports.DashboardPriority(20,false);
        var exactWeak=cwReports.DashboardPriority(20,true);
        var bandOnly=favouriteReports.DashboardPriority(20,false);
        check(exact.CompareTo(exactWeak)>0 && exactWeak.CompareTo(bandOnly)>0 &&
            exact==ft8Reports.DashboardPriority(20,false) &&
            exact==CurrentRouteReports.Read(cwReports.Station,now,false,null,true,feed).DashboardPriority(20,false) &&
            exact==CurrentRouteReports.Read(ft8Reports.Station,now,true,sample,false,null).DashboardPriority(20,false),
            "mode matches lead dashboard highlights, stronger predictions win within ties and extra feeds add no weight");
        check(CurrentRouteReports.Read(cwReports.Station,now.AddMinutes(3),true,sample,true,feed).DashboardPriority(20,false)==bandOnly &&
            cwReports.DashboardPriority(40,false)==(false,FavouritePriority.PredictionOnly) &&
            unconfirmed.DashboardPriority(20,true)==default && stale.DashboardPriority(20,false)==(false,forecastOnly) &&
            (favouriteReports with {Station=station with {Mode="WSPR"}}).DashboardPriority(20,false)==bandOnly,
            "expired, wrong-band, unavailable and unsupported modes cannot earn a mode highlight");
        check(favouriteReports.FavouriteVerdict(20,false)=="Worth trying now • predicted and heard" &&
            favouriteReports.FavouriteVerdict(20,true)=="Worth a try now • heard, but weak" &&
            favouriteReports.FavouriteVerdict(40,false)=="Promising now • prediction only" &&
            unconfirmed.FavouriteVerdict(20,true)=="May be hard to hear now" &&
            stale.FavouriteVerdict(20,false)==unconfirmed.FavouriteVerdict(20,false),
            "favourite history separates current evidence, weak signals and prediction-only advice");
        check(goodMatch==FavouritePriority.PredictedAndHeard && goodMatch>weakMatch &&
            weakMatch==FavouritePriority.HeardWeak && weakMatch>forecastOnly &&
            forecastOnly==FavouritePriority.PredictionOnly && favouriteReports.Priority(40,true)==FavouritePriority.None,
            "favourites favour supported picks, keep weak cautions and avoid highlighting weak unmatched routes");
        check(unconfirmed.Priority(20,false)==forecastOnly && stale.Priority(20,false)==forecastOnly &&
            stale.Priority(20,true)==FavouritePriority.None &&
            CurrentRouteReports.Read(station,now,true,sample,false,null).Priority(20,false)==goodMatch &&
            CurrentRouteReports.Read(station,now,false,null,true,feed).Priority(20,false)==goodMatch,
            "fresh FT8, RBN and both tie, disabled and stale feeds cannot boost favourites");
        check(favouriteReports.BandSupport(20)=="Heard on 20 m • FT8 + RBN" &&
            favouriteReports.BandSupport(40)=="No report on 40 m yet" &&
            CurrentRouteReports.Read(station with {Destination="Custom",CustomGrid="JN18"},now,true,sample,true,feed)
                .BandSupport(20)=="No report on 20 m yet","favourite checks only its predicted band and inbound route");
        check(CurrentRouteReports.Read(station,now,false,sample,true,feed).BandSupport(20)=="Heard on 20 m • RBN" &&
            CurrentRouteReports.Read(station,now.AddMinutes(3),true,sample,true,feed).BandSupport(20)=="Heard on 20 m • FT8" &&
            CurrentRouteReports.Read(station,now.AddMinutes(3),false,sample,true,feed).BandSupport(20)=="Reports unavailable" &&
            CurrentRouteReports.Read(station,now,false,sample,false,feed).BandSupport(20)=="Reports off" &&
            CurrentRouteReports.Read(station,now.AddMinutes(15),true,new Ft8Window(),true,feed).BandSupport(20)=="No report on 20 m yet",
            "favourite support distinguishes partial coverage, stale feeds, no match and disabled reports");
        check(both==new BandActivity(20,now.AddSeconds(-1),now.AddSeconds(-20),now.AddSeconds(-20)) && both.Sources=="FT8 + RBN",
            "one band with both sources and separate report times");
        check(both.MatchesMode("FT8") && both.MatchesMode("Digital") && both.MatchesMode("CW") &&
            !both.MatchesMode("SSB voice") && !both.MatchesMode("FT4") && !both.MatchesMode("WSPR"),
            "favourite mode checks require explicit evidence for the selected mode");
        var cwSpot=feed.Recent(now,route).Single();
        var rtty=cwSpot with {Mode="RTTY",Utc=now};
        var mixed=RouteActivity.Read(route,now,null,new HamQth(now,[rtty,cwSpot])).Single();
        var onlyRtty=RouteActivity.Read(route,now,null,new HamQth(now,
            [rtty,cwSpot with {Utc=now.AddMinutes(-15)},feed.Recent(now,reversed).Single()])).Single();
        check(mixed.MatchesMode("CW") && mixed.Rbn==now && !mixed.MatchesMode("FT8") &&
            !onlyRtty.MatchesMode("CW") && !onlyRtty.MatchesMode("FT8") &&
            !RouteActivity.Read(route,now.AddMinutes(3),sample,feed).Single().MatchesMode("CW"),
            "newer RTTY does not hide CW, stale or reversed CW cannot match");
        var modeEntry=new AlertEntry(now,20,"London","RBN",true,false,FavouriteRoute:route,ListeningMode:"CW",ModeMatched:true);
        check(System.Text.Json.JsonSerializer.Deserialize<AlertEntry>(System.Text.Json.JsonSerializer.Serialize(modeEntry))!
            .FavouriteModeSummary()=="Band and mode match • CW heard" &&
            (modeEntry with {ModeMatched=null}).FavouriteModeSummary()=="Mode match not recorded",
            "favourite history retains mode evidence and leaves legacy results unknown");
        var reminder=new RetryReminder(20,"London, UK",now,false,route);
        var saved=System.Text.Json.JsonSerializer.Deserialize<RetryReminder>(
            System.Text.Json.JsonSerializer.Serialize(reminder))!;
        var noMatch=reminder with {Metres=40};
        var combined=ReminderEvidence.Read([saved,noMatch],now,true,sample,true,feed);
        check(saved.Route==route && combined.State==ReportState.Available && combined.Matches.Single()==both,
            "reminder preserves the original route and checks grouped bands separately");
        check(ReminderEvidence.Read([noMatch],now,true,sample,true,feed) is {State:ReportState.Available,Matches.Length:0} &&
            ReminderEvidence.Read([reminder with {Route=other}],now,false,sample,true,feed).Matches.Length==0,
            "other bands and other routes never count as reminder support");
        check(ReminderEvidence.Read([reminder],now,false,sample,false,feed).State==ReportState.Disabled &&
            ReminderEvidence.Read([reminder],now,true,null,true,null).State==ReportState.Unavailable &&
            ReminderEvidence.Read([reminder with {Route=null}],now,true,sample,true,feed).State==ReportState.MissingRoute,
            "off, disconnected and legacy reminders remain distinct");
        check(ReminderEvidence.Read([reminder],now,false,sample,true,feed).Matches.Single().Sources=="RBN" &&
            ReminderEvidence.Read([reminder],now.AddMinutes(3),true,sample,true,feed) is
                {RbnAvailable:false,Matches:[{Sources:"FT8"}]} &&
            ReminderEvidence.Read([reminder],now.AddMinutes(3),false,null,true,feed).State==ReportState.Unavailable,
            "disabled and stale sources never support reminders");
        check(RouteActivity.Read(station,now,null,feed).Single().Sources=="RBN" &&
            RouteActivity.Read(station,now.AddMinutes(3),sample,feed).Single().Sources=="FT8" &&
            RouteActivity.Read(station,now.AddMinutes(15),sample,feed).Length==0,
            "unavailable and expired sources disappear independently");
        check(RouteActivity.Read(station with{Destination="Custom",CustomGrid="QF56"},now,sample,feed).Length==0,
            "worldwide spots never light up an unrelated route");
        var fresh=new Ft8Window();
        fresh.Add("""{"sq":15,"f":21075100,"md":"FT8","t":1795388499,"sl":"IO91","rl":"FN84"}"""u8.ToArray(),now);
        fresh.Add("""{"sq":10,"f":28075100,"md":"FT8","t":1795388500,"sl":"CM87","rl":"FN84"}"""u8.ToArray(),now);
        check(ReminderEvidence.Read([noMatch],now,true,fresh,true,feed).Alternative is {Metres:15,Sources:"FT8"} &&
            ReminderEvidence.Read([noMatch],now,false,fresh,true,feed).Alternative is {Metres:20,Sources:"RBN"},
            "newest other band on saved route only, ignoring disabled feeds");
        fresh.Add("""{"sq":20,"f":14075100,"md":"FT8","t":1795388450,"sl":"IO91","rl":"FN84"}"""u8.ToArray(),now);
        check(ReminderEvidence.Read([noMatch],now,true,fresh,true,feed).Alternative is {Metres:20,Sources:"FT8 + RBN"} &&
            ReminderEvidence.Read([noMatch],now.AddMinutes(3),true,fresh,true,feed).Alternative?.Metres==15 &&
            ReminderEvidence.Read([noMatch],now.AddMinutes(15),true,new Ft8Window(),true,feed).Alternative==null,
            "both sources preferred, then newest, then no alternative when expired");
        check(ReminderEvidence.Read([reminder,noMatch],now,true,fresh,true,feed).Alternative==null &&
            ReminderEvidence.Read([noMatch with {Route=null}],now,true,fresh,true,feed).Alternative==null &&
            ReminderEvidence.Read([noMatch],now,false,fresh,false,feed).Alternative==null &&
            ReminderEvidence.Read([noMatch],now,true,null,true,null).Alternative==null,
            "no alternative for grouped match, unknown route, disabled or unavailable reports");
        var historyItem=AlertEntry.Suggestion(now.AddDays(-1),[noMatch],new(20,null,now.AddDays(-1)));
        CurrentRouteReports Reports(int minutes,bool digital,bool beacon)=>CurrentRouteReports.Read(
            station,now.AddMinutes(minutes),digital,fresh,beacon,feed);
        var live=Reports(0,true,true);
        var empty=live with {Bands=[]};
        var active=ReturnWatch.Start(historyItem,live,now);
        var editTime=now.AddSeconds(1);
        var edited=active.ChangeMode(20,"CW",editTime,null,feed);
        var newFt8=edited.ChangeMode(20,"FT8",editTime,new Ft8Window(),feed);
        var late=live with {Bands=[new(20,now,editTime)]};
        var afterEdit=live with {Bands=[new(20,editTime.AddSeconds(1),now)]};
        check(newFt8.NewSignal(late.Bands.Single())==null &&
            newFt8.NewSignal(afterEdit.Bands.Single())?.Sources=="FT8" &&
            edited.NewSignal(new BandActivity(20,null,editTime.AddSeconds(2),editTime))==null &&
            (edited with {RequiredMode=null}).NewSignal(afterEdit.Bands.Single())?.Sources=="FT8",
            "pending evidence uses the same report cutoff for FT8, earlier CW and any mode");
        check(edited== (active with {RequiredMode="CW",After=editTime,WaitingForGap=true}) &&
            ReferenceEquals(edited,edited.ChangeMode(20,"CW",now.AddMinutes(1),null,null)) &&
            !newFt8.WaitingForGap && newFt8.Check(historyItem,late,now.AddSeconds(3),null,true).Signal==null &&
            newFt8.Check(historyItem,afterEdit,now.AddSeconds(3),null,true).Signal?.Sources=="FT8",
            "editing one-time modes preserves the watch, waits out current reports and excludes earlier detections");
        check(edited.ChangeMode(20,"FT8",editTime,null,feed).WaitingForGap &&
            newFt8.ChangeMode(20,null,editTime,null,feed) is {RequiredMode:null,WaitingForGap:true} &&
            !(active with {Route=other}).ChangeMode(20,"CW",editTime,null,feed).WaitingForGap &&
            newFt8.Check(historyItem,afterEdit,now.AddSeconds(3),now,true).Signal==null,
            "paused mode edits use the saved route, required feed and shared quiet period");
        var cwView=live with {Station=station with {Mode="CW"},Bands=[onlyRtty]};
        var cwWatch=ReturnWatch.Start(historyItem,cwView,now,true);
        var ftView=empty with {Station=station with {Mode="FT8"}};
        var ftWatch=ReturnWatch.Start(historyItem,ftView,now,true);
        var freshTime=now.AddSeconds(10);
        var newer=live with {Bands=[new(20,freshTime,freshTime,now.AddSeconds(-1))]};
        var bothNew=newer with {Bands=[new(20,freshTime,freshTime,freshTime)]};
        check(active.NewSignal(newer.Bands.Single())?.MatchesMode("CW")==false &&
            active.NewSignal(bothNew.Bands.Single())?.MatchesMode("CW")==true &&
            cwWatch.NewSignal(bothNew.Bands.Single())?.MatchesMode("CW")==true &&
            ftWatch.NewSignal(bothNew.Bands.Single())?.MatchesMode("FT8")==true,
            "return shortcut needs fresh evidence for the original mode, including any-mode watches");
        var originalFt=ReturnWatch.ForOriginalBand(20,"FT8",empty,now);
        var originalCw=ReturnWatch.ForOriginalBand(20,"CW",cwView,now);
        var busyOriginal=ReturnWatch.ForOriginalBand(20,"CW",cwView with {Bands=[both]},now);
        check(originalFt.CheckBand(20,bothNew,freshTime,null,true) is {Pending:null,Signal.Sources:"FT8"} &&
            originalCw.CheckBand(20,bothNew,freshTime,null,true) is {Pending:null,Signal.Sources:"RBN"} &&
            originalCw.CheckBand(20,newer,freshTime,null,true).Signal==null &&
            originalFt.CheckBand(20,bothNew,freshTime,now,true).Signal==null &&
            originalFt.CheckBand(20,bothNew with {Ft8Available=false},freshTime,null,true).Signal==null &&
            originalFt.CheckBand(20,bothNew with {Station=station with {Destination="Nearby"}},freshTime,null,true).Signal==null,
            "original band watches use the temporary listening mode, route, feed and shared quiet period");
        check(busyOriginal.WaitingForGap &&
            busyOriginal.CheckBand(20,cwView with {RbnAvailable=false},freshTime,null,true).Pending==busyOriginal &&
            busyOriginal.CheckBand(20,bothNew,freshTime,null,true).Pending==busyOriginal &&
            busyOriginal.CheckBand(20,cwView,freshTime,null,true).Pending is {WaitingForGap:false},
            "original band alert requires a real gap before a repeat episode");
        check(!cwWatch.WaitingForGap && cwWatch.RequiredMode=="CW" &&
            cwWatch.Check(historyItem,newer,freshTime,null,true).Signal==null &&
            cwWatch.Check(historyItem,bothNew,freshTime,null,true) is {Pending:null,Signal.Sources:"RBN"} &&
            ftWatch.Check(historyItem,bothNew,freshTime,null,true) is {Pending:null,Signal.Sources:"FT8"},
            "saved mode survives station changes and a newer RTTY timestamp cannot replay old CW");
        var cwBusy=ReturnWatch.Start(historyItem,cwView with {Bands=[both]},now,true);
        check(cwBusy.WaitingForGap &&
            cwBusy.Check(historyItem,cwView with {RbnAvailable=false},freshTime,null,false).Pending==cwBusy &&
            cwBusy.Check(historyItem,cwView,freshTime,null,false).Pending is {WaitingForGap:false} &&
            ftWatch.Check(historyItem,bothNew with {Ft8Available=false},freshTime,null,false).Signal==null &&
            ftWatch.Check(historyItem,bothNew,freshTime,now,true).Signal==null &&
            cwWatch.Check(historyItem,bothNew with {Bands=[new(40,freshTime,freshTime,freshTime)]},freshTime,null,true).Signal==null,
            "one-time mode filter respects the required connection, gap, quiet period and saved band");
        var elsewhere=station with {Destination="Nearby",DistanceKm=50,Mode="FT8",Country="Canada"};
        var legacy=new ReturnWatch(active.Route,now,false);
        var leaving=historyItem with {Watch=active};
        var joining=historyItem with {Destination=AlertEntry.DestinationLabel(elsewhere),
            Watch=new ReturnWatch(ReceptionRoute.For(elsewhere),now,true)};
        var differentHome=joining with {Watch=new ReturnWatch(ReceptionRoute.For(elsewhere with {Grid="QF56"}),now,false),Metres=17};
        AlertEntry[] previewItems=[leaving,leaving with {Metres=10},joining,differentHome,
            leaving with {Watch=null,Metres=15},leaving with {ReminderBands=null,Metres=30}];
        var returnPreview=RouteAlertChanges.Compare(previewItems,elsewhere,station);
        check(returnPreview.RecentOnTarget(station,now,true,fresh,true,feed).Bands is [{Metres:20,Sources:"FT8 + RBN"}] &&
            returnPreview.RecentOnTarget(station,now,false,fresh,true,feed).Bands is [{Metres:20,Sources:"RBN"}] &&
            returnPreview.RecentOnTarget(station,now.AddMinutes(3),true,fresh,true,feed).Bands is [{Metres:20,Sources:"FT8"}] &&
            returnPreview.RecentOnTarget(station,now.AddMinutes(3),false,fresh,true,feed).State==ReportState.Unavailable &&
            returnPreview.RecentOnTarget(station,now,false,fresh,false,feed).State==ReportState.Disabled &&
            RouteAlertChanges.Compare(previewItems,station,elsewhere).RecentOnTarget(elsewhere,now,true,fresh,true,feed).Bands.Length==0,
            "preview uses only joining bands, matching route and recent enabled sources");
        check(RouteAlertChanges.Compare(previewItems,station,elsewhere) is {Leaving:[10,20],Joining:[20]} &&
            RouteAlertChanges.Compare(previewItems,elsewhere,station) is {Leaving:[20],Joining:[10,20]} &&
            !RouteAlertChanges.Compare(previewItems,station,station with {Mode="FT8"}).Any &&
            joining.Watch.WaitingForGap,"route previews reverse correctly and leave unrelated or completed alerts alone");
        var originalSelection=RouteSelection.From(elsewhere);
        var changedStation=station with {CustomGrid="QF56",CustomName="Sydney",Mode="CW",Watts=25};
        check(originalSelection.Apply(changedStation)==(elsewhere with {Country=station.Country,Mode="CW",Watts=25}) &&
            !RouteSelection.Changed(station,station with {Mode="CW",Grid=station.Grid.ToUpperInvariant()}) &&
            RouteSelection.Changed(station,changedStation) && RouteSelection.Changed(station,station with {Grid="QF56"}) &&
            originalSelection.IsValid() && !(originalSelection with {CustomGrid="bad"}).IsValid(),
            "previous route restores destination controls only and protects later edits");
        check(legacy.RestoreDestination(historyItem,elsewhere)==(elsewhere with {Destination="DX"}) &&
            legacy.RestoreDestination(historyItem,elsewhere with {Grid="QF56"})==null,
            "legacy switch needs exact endpoints and preserves mode, home and country");
        foreach(var destination in Station.Options)
        {
            var original=station with {Destination=destination,CustomName="Sydney",CustomGrid="QF56",DistanceKm=72};
            var item=historyItem with {Destination=AlertEntry.DestinationLabel(original)};
            var watch=ReturnWatch.Start(item,live with {Station=original},now);
            var copy=System.Text.Json.JsonSerializer.Deserialize<ReturnWatch>(
                System.Text.Json.JsonSerializer.Serialize(watch))!;
            var target=copy.RestoreDestination(item,elsewhere);
            check(target!=null && copy.OnRoute(item,target) && target.Mode==elsewhere.Mode &&
                target.Country==elsewhere.Country && target.Destination==destination &&
                target.CustomGrid==(destination=="Custom"?original.CustomGrid:elsewhere.CustomGrid) &&
                target.DistanceKm==(destination is "Regional" or "Nearby"?72:50),
                "restore saved "+destination+" route after restart without unrelated settings");
            if(destination=="Custom")
                check((copy with {CustomGrid="bad"}).RestoreDestination(item,elsewhere)==null &&
                    (copy with {CustomGrid="FN84"}).RestoreDestination(item,elsewhere)==null,
                    "no route switch for invalid or different grid");
        }
        var later=now.AddMinutes(20);
        var gapReports=live with {Bands=[new(20,later,later)]};
        check(active.WaitingForGap && active.Check(historyItem,gapReports,later,null,true).Signal==null &&
            active.Check(historyItem,empty,later,null,false).Pending==active &&
            active.Check(historyItem,Reports(0,false,false),later,null,true).Pending==active,
            "existing activity, partial disconnect and disabled feeds never create a quiet gap");
        var ready=active.Check(historyItem,empty,later,null,true).Pending!;
        var returned=gapReports with {Bands=[new(20,later.AddSeconds(2),later.AddSeconds(1))]};
        var next=later.AddSeconds(5);
        check(!ready.WaitingForGap && ready.Check(historyItem,gapReports,next,null,true).Signal==null &&
            ready.Check(historyItem,returned,next,now,true).Signal==null &&
            ready.Check(historyItem,returned,next,now.AddMinutes(-10),true) is
                {Pending:null,Signal.Sources:"FT8 + RBN"},
            "new reports after a gap share one alert and respect the 30 minute quiet period");
        check(ready.Check(historyItem,returned with {Station=station with {Grid="QF56"}},next,null,true).Signal==null &&
            ready.Check(historyItem with {Destination="Elsewhere"},returned,next,null,true).Signal==null &&
            ready.Check(historyItem,returned with {Bands=[new(40,next,next)]},next,null,true).Signal==null &&
            ready.Check(historyItem,returned with {Bands=[new(20,next,later)]},next,null,false).Signal?.Sources=="FT8",
            "one-time alert requires the exact route and band and credits only new sources");
        check(Reports(0,true,true).Match(historyItem)?.Sources=="FT8 + RBN" &&
            Reports(0,true,false).Match(historyItem)?.Sources=="FT8" &&
            Reports(0,false,true).Match(historyItem)?.Sources=="RBN" && historyItem.Sources=="RBN",
            "saved alternative rechecks both enabled feeds without changing its original source");
        check(Reports(0,true,true).Match(historyItem with {Destination="Elsewhere"})==null &&
            Reports(0,true,true).Match(historyItem with {Metres=10})==null &&
            Reports(0,true,true).Match(historyItem with {ReminderBands=null})==null &&
            CurrentRouteReports.Read(station with {Grid="QF56"},now,true,fresh,true,feed).Match(historyItem)==null,
            "history checks the selected route, destination label and alternative band only");
        check(Reports(0,false,false).State==ReportState.Disabled &&
            Reports(3,false,true).State==ReportState.Unavailable &&
            Reports(3,true,true).Match(historyItem)?.Sources=="FT8" &&
            Reports(15,true,true).Match(historyItem)==null &&
            CurrentRouteReports.Read(station,now,true,null,false,feed).State==ReportState.Unavailable,
            "history distinguishes disabled, disconnected, stale, partial and empty reports");
        check(ReminderEvidence.Read([noMatch],now.AddMinutes(15),true,fresh,true,feed).Alternative==null,
            "expired reports cannot suggest a different band");
        check(Listening.TuningTip("SSB voice",Listening.ExampleDial(40,"SSB voice")).Contains("lower sideband") &&
            Listening.TuningTip("SSB voice",Listening.ExampleDial(20,"SSB voice")).Contains("upper sideband") &&
            Listening.TuningTip("CW","").Contains("Morse") && Listening.TuningTip("FT8","").Contains("15-second") &&
            Listening.TuningTip("FT4","").Contains("FT4") && Listening.TuningTip("WSPR","").Contains("WSPR"),
            "plain tuning advice for all five receiver modes");
        check(Listening.ExampleDial(40,"SSB voice")=="7.180 MHz LSB" &&
            Listening.ExampleDial(30,"FT8")=="10.136 MHz USB" &&
            Listening.ExampleDial(30,"SSB voice")=="" && Listening.ExampleDial(60,"FT8")=="",
            "alternative dials use receiver guide and avoid unsupported settings");
        check(feed.Recent(now.AddMinutes(3),route).Length==0 && sample.Recent(now.AddMinutes(15),route).Length==0,
            "both filtered feeds expire");
    }
}
