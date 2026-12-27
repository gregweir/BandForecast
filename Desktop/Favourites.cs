using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool pickingFavourite;
    private bool favouritesOpen;
    private string? favouriteMessage;
    private CancellationTokenSource? comparingFavourites;
    private sealed record FavouritePick(int Metres,string Dial,bool Weak,string? Later,RetryReminder? Reminder)
    {
        public static FavouritePick From(ExperimentalPlan prediction,Station station)
        {
            string? later=null;
            RetryReminder? reminder=null;
            if(prediction.FirstWeak)
            {
                reminder=RetryReminder.ForFavourite(station,RouteLabel(station),prediction,
                    prediction.Hours[0].Local,out var window);
                if(window==null || reminder==null)later="No better hour in this 24-hour prediction.";
                else
                {
                    var time=window.TimeLabel(prediction,TimeZoneInfo.FindSystemTimeZoneById(station.Zone));
                    int metres=reminder.Metres;
                    var dial=Listening.ExampleDial(metres,station.Mode);
                    var tuning=station.Mode=="CW"?dial:$"{Listening.Canonical(station.Mode)} • {dial}";
                    later=$"Try again • {time}\n{metres} m • {tuning}\n"+
                        $"Experimental • {station.Zone}\n"+
                        (window.Weak?"May improve, but still looks weak.":"Signals may be easier to hear then.");
                }
            }
            return new(prediction.FirstMetres(),prediction.FirstListen(station.Mode),prediction.FirstWeak,later,reminder);
        }
    }
    private sealed record FavouriteRow(Station Target,TextBlock Prediction,TextBlock Heard,Border? Badge,TextBlock Reason,
        int? OriginalBand=null,TextBlock? Later=null,Action<RetryReminder>? OfferReminder=null)
    {
        public FavouritePick? Pick {get;private set;}
        public (bool ModeMatch,FavouritePriority Band) Priority {get;set;}
        public void Set(FavouritePick pick)
        {
            Prediction.Text=pick.Dial;
            if(OriginalBand is int prior)
            {
                var mode=Listening.Canonical(Target.Mode);
                Prediction.Text=(prior==pick.Metres?"":"Band changed • ")+(mode=="CW"?"":mode+" • ")+pick.Dial;
                Hint(Prediction,Listening.TuningTip(mode,Listening.ExampleDial(pick.Metres,mode)));
            }
            Pick=pick;
            if(Later!=null)
            {
                Later.Text=pick.Later;
                Later.IsVisible=pick.Later!=null;
                if(pick.Reminder!=null)OfferReminder?.Invoke(pick.Reminder);
            }
        }
    }
    private readonly Dictionary<Request,FavouritePick> favouritePicks=new();
    private Action? refreshFavouriteReports;

    private void StopComparing()
    {
        refreshFavouriteReports=null;
        comparingFavourites?.Cancel();
        comparingFavourites=null;
    }

    // Run one additional path at a time. Only the active route owns the planner and alerts.
    private async Task CompareFavourites(List<FavouriteRow> rows,TextBlock? status)
    {
        using var source=new CancellationTokenSource();
        comparingFavourites=source;
        var token=source.Token;
        long hour=SessionNow.ToUnixTimeSeconds()/3600;
        var pendingRows=new List<(Request Key,FavouriteRow Row)>();
        foreach(var row in rows)
        {
            var target=row.Target;
            var key=new Request(target,hour,prefs.Sunspots);
            if(key==requested)
            {
                if(plan!=null)row.Set(FavouritePick.From(plan,target));
                else row.Prediction.Text=modelProblem==null?"Checking…":"Prediction unavailable";
            }
            else if(favouritePicks.TryGetValue(key,out var cached))row.Set(cached);
            else pendingRows.Add((key,row));
        }
        bool complete=pendingRows.Count==0;
        void Highlight()
        {
            var best=rows.Max(row=>row.Priority);
            foreach(var row in rows)
            {
                if(row.Badge==null)continue;
                row.Badge.IsVisible=best.Band!=FavouritePriority.None && row.Priority==best;
                if(row.Badge.IsVisible)row.Reason.Text=best switch
                {
                    (true,FavouritePriority.PredictedAndHeard)=>"Try first • your mode heard",
                    (true,FavouritePriority.HeardWeak)=>"Mode heard • weak prediction",
                    (false,FavouritePriority.PredictedAndHeard)=>"Try first • predicted and heard",
                    (false,FavouritePriority.HeardWeak)=>"Worth a try • heard, but weak",
                    _=>"Try first • prediction only"
                };
            }
        }
        void Update(FavouriteRow row,DateTimeOffset now,Dictionary<Station,CurrentRouteReports> readings)
        {
            row.Priority=default;
            if(now.ToUnixTimeSeconds()/3600!=hour)
            {
                row.Heard.IsVisible=false;
                if(row.Later!=null)row.Later.IsVisible=false;
                if(row.OriginalBand!=null)row.Reason.Text="Updating for the new hour…";
                row.Prediction.Text="Checking…";
                return;
            }
            if(!readings.TryGetValue(row.Target,out var reports))
                readings[row.Target]=reports=ReportsFor(row.Target,now);
            if(row.OriginalBand is int original)
            {
                var pickNow=row.Pick;
                row.Reason.IsVisible=pickNow!=null;
                if(pickNow!=null)row.Reason.Text=reports.FavouriteVerdict(pickNow.Metres,pickNow.Weak);
                var bandNow=pickNow?.Metres??original;
                var evidence=reports.BandSupport(bandNow,includeMode:true,includeWindow:true);
                if(reports.State==ReportState.Available)
                {
                    if(prefs.Ft8 && !reports.Ft8Available)evidence+=" • FT8 unavailable";
                    if(prefs.Rbn && !reports.RbnAvailable)evidence+=" • RBN unavailable";
                }
                row.Heard.Text=evidence;
                row.Heard.IsVisible=true;
                return;
            }
            if(row.Pick is not {} pick)return;
            row.Priority=reports.DashboardPriority(pick.Metres,pick.Weak);
            row.Heard.Text=reports.BandSupport(pick.Metres,includeMode:true);
            row.Heard.IsVisible=ShowRouteActivity;
        }
        void Refresh()
        {
            var now=SessionNow;
            var sources=new List<string>();
            if(prefs.Ft8)sources.Add(ft8?.Current!=null?"Local FT8 via PSK Reporter":"FT8 unavailable");
            if(prefs.Rbn)sources.Add(snapshot?.IsFresh(now)==true?"RBN via HamQTH.com":"RBN unavailable");
            if(status!=null)status.Text=ShowRouteActivity?
                (testAlert?"TEST REPORTS • ":"")+"Nearby receivers • last 15 min\n"+string.Join(" • ",sources):
                "Reports off. See Heard recently to turn them on.";
            var readings=new Dictionary<Station,CurrentRouteReports>();
            foreach(var row in rows)Update(row,now,readings);
            if(complete && status!=null)Highlight();
        }
        refreshFavouriteReports=Refresh;
        Refresh();
        try
        {
            foreach(var group in pendingRows.GroupBy(p=>p.Key))
            {
                if(token.IsCancellationRequested)return;
                var key=group.Key;
                try
                {
                    var prediction=await RunPrediction(key,token);
                    if(token.IsCancellationRequested)return;
                    var result=FavouritePick.From(prediction,key.Station);
                    favouritePicks[key]=result;
                    if(hour!=SessionNow.ToUnixTimeSeconds()/3600)return;
                    var readings=new Dictionary<Station,CurrentRouteReports>();
                    foreach(var (_,row) in group)
                    {
                        row.Set(result);
                        Update(row,SessionNow,readings);
                    }
                }
                catch(Exception ex) when(PredictionFailure(ex))
                {
                    if(token.IsCancellationRequested)return;
                    var problem="Prediction unavailable";
                    if(ex is ArgumentException)
                    {
                        var km=BandForecast.Core.Point.Grid(key.Station.Grid).To(key.Station.Target().Site).Km;
                        problem=km<500?"Too close • under 500 km":km>10000?"Too far • over 10,000 km":"Outside prediction limits";
                    }
                    foreach(var (_,row) in group)row.Prediction.Text=problem;
                }
            }
            if(!complete && !token.IsCancellationRequested)
            {
                complete=true;
                Refresh();
            }
        }
        finally
        {
            if(comparingFavourites==source)comparingFavourites=null;
        }
    }

    private void SaveFavourites(Favourite[] items,string message)
    {
        var routes=items.Select(item=>ReceptionRoute.For(item.Apply(Station))).ToHashSet();
        var updated=prefs with {Favourites=items,AlertFavourites=items.Length>0 && prefs.AlertFavourites,
            FavouriteEpisodes=prefs.FavouriteEpisodes?.Where(e=>routes.Contains(e.Route)).ToArray()};
        store.Write(updated);
        if(store.Warning==null)
        {
            prefs=updated;
            StopFavouriteScan();
            SyncAlertTimer();
        }
        favouriteMessage=store.Warning??message;
    }

    private void AddFavouriteTown()
    {
        StopComparing();
        pickingFavourite=true;
        var picker=TownPicker(place=>{
            pickingFavourite=false;
            favouritesOpen=true;
            if(place!=null)
            {
                var current=prefs.Favourites??[];
                var town=new Favourite("Custom",place.Name,place.Grid,Region:place.Region);
                var existing=current.FirstOrDefault(town.SameDestination);
                if(existing==null)SaveFavourites([..current,town],$"Saved {place.Name}. Choose it below to switch.");
                else if(existing.Region==null)
                    SaveFavourites(current.Select(f=>f==existing?town:f).ToArray(),$"Added the region for {place.Name}.");
                else favouriteMessage=$"{place.Name} is already saved.";
            }
            RenderPage();
        },out var search,TownUse.Favourite);
        Content=new ScrollViewer{Content=picker,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        search.Focus();
    }

    private Control FavouriteList(StackPanel actions,Action<Station> choose)
    {
        var list=Stack(7);
        var card=Card(list);
        void Show(bool open)
        {
            if(!open)StopComparing();
            card.IsVisible=favouritesOpen=open;
        }
        card.IsVisible=favouritesOpen;
        var current=Favourite.From(Station);
        var toggle=Btn("Favourites",()=>{
            Show(!card.IsVisible);
            if(card.IsVisible)Draw();
        });
        toggle.HorizontalAlignment=HorizontalAlignment.Stretch;
        actions.Children.Add(Hint(toggle,"Save destinations on this device or switch to a saved one."));
        void Draw()
        {
            StopComparing();
            var comparisons=new List<FavouriteRow>();
            var status=Text("",12,Muted);
            list.Children.Clear();
            var items=prefs.Favourites??[];
            list.Children.Add(Pair(Text("Favourite destinations",16,Accent,true),Btn("Close",()=>Show(false))));
            var buttons=new WrapPanel{ItemSpacing=6,LineSpacing=5};
            if(!items.Any(current.SameDestination))
                buttons.Children.Add(Btn("Save current",()=>{
                    SaveFavourites([..items,current],$"Saved {RouteLabel(Station)}.");
                    Draw();
                }));
            buttons.Children.Add(Btn("Add a town",AddFavouriteTown));
            list.Children.Add(buttons);
            if(HasModel && items.Length>0)list.Children.Add(FavouriteAlertControl());
            list.Children.Add(Text(favouriteMessage??(items.Length==0?
                "Save this destination or find a town offline.":"Choose a destination to switch. Saved on this device."),13,Muted));
            favouriteMessage=null;
            if(items.Length>0)
            {
                var help=!HasModel?SampleMessage:prefs.Experimental?$"Try now • {Station.Mode} • Experimental predictions":
                    prefs.NeedsSetup?"Set up predictions to compare bands.":"Choose Use predictions to compare bands.";
                list.Children.Add(!HasModel?Text(help,13,Muted):Hint(Text(help,13,Accent,true),
                    "Each pick is the strongest predicted band this hour for typical monthly conditions. Weak means even that band may be hard to hear. Live reports are separate."));
                if(prefs.Experimental)list.Children.Add(Hint(status,
                    "Nearby receivers heard signals from the destination area. Only FT8 and CW can be confirmed. You may still hear signals when there are no reports."));
            }
            foreach(var item in items)
            {
                var target=item.Apply(Station);
                var label=RouteLabel(target);
                bool active=item.SameDestination(current);
                var caption=Stack(1);
                caption.Children.Add(Text(active?"Current • "+label:label,14,active?Accent:Ink,true));
                if(item.Region!=null)caption.Children.Add(Text(item.Region,12,Muted));
                if(prefs.Experimental)
                {
                    var reason=Text("",13,Paint(Dark?"C1F8E3":"12523D"),true);
                    var badge=new Border{Child=reason,IsVisible=false,CornerRadius=new Avalonia.CornerRadius(5),
                        Padding=new Avalonia.Thickness(6,3),Background=Paint(Dark?"16493F":"D6F5E7")};
                    caption.Children.Insert(0,Hint(badge,"Your mode on the predicted band comes first. Next comes any activity on that band, then a promising prediction alone. Within each group, try promising predictions before weak ones. Ties share the highlight."));
                    var line=Text("Checking…",13,Accent,true);
                    caption.Children.Add(line);
                    var heard=Text("",13,Ink);
                    heard.IsVisible=false;
                    caption.Children.Add(Hint(heard,"Band and mode match means a nearby receiver heard your selected mode on this band. The exact frequency may differ. Band only means your mode is unconfirmed. These feeds can confirm FT8 or CW."));
                    comparisons.Add(new(active?Station:target,line,heard,badge,reason));
                }
                var pick=Btn(label,()=>{Show(false);choose(target);});
                if(!active)pick.Content=caption;
                AutomationProperties.SetName(pick,"Switch to "+label);
                pick.HorizontalAlignment=HorizontalAlignment.Stretch;
                pick.HorizontalContentAlignment=HorizontalAlignment.Left;
                var remove=Btn("Remove",()=>{
                    SaveFavourites(items.Where(f=>f!=item).ToArray(),"Removed from favourites. Your route is unchanged.");
                    Draw();
                });
                AutomationProperties.SetName(remove,"Remove "+label+" from favourites");
                list.Children.Add(Pair(active?caption:pick,remove));
            }
            if(comparisons.Count>0)_=CompareFavourites(comparisons,status);
        }
        if(card.IsVisible)Draw();
        return card;
    }
}
