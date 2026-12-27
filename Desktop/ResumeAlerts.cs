using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private static string CustomLabel(Station target)=>
        string.Equals(target.CustomName,target.CustomGrid,StringComparison.OrdinalIgnoreCase)
            ?target.CustomGrid:$"{target.CustomName} ({target.CustomGrid})";

    private static string RouteLabel(Station target)
    {
        var label=AlertEntry.DestinationLabel(target);
        return target.Destination switch
        {
            "Custom"=>CustomLabel(target),
            "Regional"=>$"{label} ({target.DistanceKm} km)",
            "Nearby"=>$"{label} ({Math.Min(80,target.DistanceKm)} km)",
            _=>label
        };
    }

    // A temporary planner selection must never change the saved mode used by alert filters.
    private sealed record AlertTune(int Metres,string Mode,int? OriginalMetres=null)
    {
        public string Label=>OriginalMetres.HasValue?"From reports":"From alert";
        public AlertTune TryBand(int metres)=>new(metres,Mode,OriginalMetres??Metres);
    }
    private AlertTune? alertTune;
    private string PlannerMode=>alertTune?.Mode??Station.Mode;
    private AlertTune MatchingTune(AlertEntry entry)=>new(entry.Metres,entry.Watch!.RequiredMode??Station.Mode);
    private (int Metres,AlertTune? Tune)? previousPick;

    private void SelectListeningBand(AlertTune? tune,int? previousMetres=null)
    {
        ResetTime();
        alertTune=tune;
        if((tune?.Metres??previousMetres) is not int metres)return;
        var bands=prefs.Experimental?ExperimentalPlan.Bands:SampleForecast.Bands;
        int index=Array.FindIndex(bands,b=>b.Metres==metres);
        if(index>=0)band=index;
    }

    private void SwitchDashboardRoute(Station target,bool clearPrevious,bool fromFavouriteAlert=false,
        AlertTune? tune=null,bool returning=false,bool fromPopup=false)
    {
        var updated=prefs with {Station=target,PreviousRoute=clearPrevious?null:RouteSelection.From(Station)};
        store.Write(updated);
        if(store.Warning==null)
        {
            // All dashboard switches reach here after any route confirmation.
            // On Windows the short announcement replaces automatic dial focus.
            if(OperatingSystem.IsWindows())focusFirstDial=false;
            else if((returning || historyOpen) && FocusManager?.GetFocusedElement() is Button)focusFirstDial=true;
            var bands=prefs.Experimental?ExperimentalPlan.Bands:SampleForecast.Bands;
            var restore=returning?previousPick:null;
            previousPick=tune!=null && band is int row?(bands[row].Metres,alertTune):null;
            if(historyOpen && tune!=null)historyOpen=activityOpen=matchesOnly=confirmClear=false;
            favouritePreview=null;
            favouritesOpen=false;
            QueueSavedListening(Station,target,fromPopup);
            prefs=updated;
            resumeOpen=!clearPrevious && !ShowRouteActivity && !fromFavouriteAlert;
            SelectListeningBand(tune??restore?.Tune,restore?.Metres);
        }
        RenderPage();
    }

    private Control BackToRoute(RouteSelection previous)
    {
        var target=previous.Apply(Station);
        var label=RouteLabel(target);
        var details=Stack(2);
        details.Children.Add(Text($"Previous route  •  {label}",14,Ink,true));
        if(target.CustomName!=Station.CustomName || target.CustomGrid!=Station.CustomGrid)
            details.Children.Add(Text($"Restores {CustomLabel(target)} as your custom destination.",13,Muted));
        if(target.DistanceKm!=Station.DistanceKm)
            details.Children.Add(Text($"Restores your {target.DistanceKm} km distance setting.",13,Muted));
        var back=Btn("Switch back",()=>SwitchDashboardRoute(previous.Apply(Station),true,returning:true));
        Avalonia.Automation.AutomationProperties.SetName(back,$"Switch back to {label}");
        var changes=Stack(3);
        ShowRouteChanges(changes,target);
        refreshRoutePreview+=()=>ShowRouteChanges(changes,target);
        var content=Stack(5);
        content.Children.Add(Pair(details,Hint(back,"Returns to Now on the previous route. Report settings stay the same.")));
        content.Children.Add(changes);
        var card=Card(content);
        card.Padding=new Avalonia.Thickness(11,8);
        return card;
    }

    private void DescribeRouteChange(StackPanel info,Station target)
    {
        if(target.DistanceKm!=Station.DistanceKm)
            info.Children.Add(Text($"Changes the distance setting to {target.DistanceKm} km.",13,Muted));
        if(target.CustomGrid!=Station.CustomGrid || target.CustomName!=Station.CustomName)
        {
            var previous=string.Equals(Station.CustomName,Station.CustomGrid,StringComparison.OrdinalIgnoreCase)
                ?Station.CustomGrid:$"{Station.CustomName}, {Station.CustomGrid}";
            info.Children.Add(Text($"Replaces your custom destination ({previous}).",13,Muted));
        }
    }

    private void AddMatchingRoute(StackPanel lines,AlertEntry entry,AlertTune tune)
    {
        var watch=entry.Watch!;
        if(watch.OnRoute(entry,Station))return;
        if(watch.RestoreDestination(entry,Station) is not {} target)
        {
            lines.Children.Add(Text("Check your home grid and saved destination in Settings.",13,Muted));
            return;
        }
        var changes=Stack(2);
        ShowRouteChanges(changes,target,includeReports:false);
        DescribeRouteChange(changes,target);
        // Background watches keep running, but switching can still replace a custom destination.
        changes.IsVisible=changes.Children.Count>0;
        var button=Btn("Switch route",()=>{
            if(!matchesOnly)return;
            if(!PendingAlerts.Any(e=>ReferenceEquals(e,entry)) || watch.RestoreDestination(entry,Station)!=target ||
                ReportsFor(target,SessionNow).Match(entry)?.ForMode(watch.RequiredMode)==null)
            {
                DrawHistory();
                return;
            }
            SwitchDashboardRoute(target,false,tune:tune);
        },true);
        Avalonia.Automation.AutomationProperties.SetName(button,$"Switch route to {RouteLabel(target)} for {entry.Metres} m");
        lines.Children.Add(Pair(changes,Hint(button,"Open this band and mode now. Your saved mode stays the same. Use Switch back to return.")));
    }

    private void AddResumeChoices(StackPanel panel,AlertEntry[] watches)
    {
        var here=watches.Where(e=>e.Watch!.MonitoringStation(e,Station)!=null).ToArray();
        var needFt8=!prefs.Ft8 && here.Any(e=>e.Watch!.RequiredMode=="FT8" || !ShowRouteActivity && e.Watch.RequiredMode==null);
        var needRbn=!prefs.Rbn && here.Any(e=>e.Watch!.RequiredMode=="CW" || !ShowRouteActivity && e.Watch.RequiredMode==null);
        if(needFt8 || needRbn)
        {
            panel.Children.Add(Text(here.Any(e=>e.Watch!.RequiredMode!=null)?"Turn on the reports for your alert":"Turn on one source for this route",14,Ink,true));
            var feeds=Stack(6);
            if(needFt8)feeds.Children.Add(Ft8Choice(true));
            if(needRbn)feeds.Children.Add(Text("HamQTH sees your IP address for RBN. RBN stays on after restart.",13,Muted));
            if(needRbn && log==null)feeds.Children.Add(Btn("Turn on RBN",()=>{resumeOpen=false;ToggleFeed();}));
            panel.Children.Add(feeds);
            if(needRbn && log!=null)panel.Children.Add(Text("To use RBN, stop following the local log in Heard recently first.",13,Muted));
        }

        var away=watches.Except(here).GroupBy(e=>e.Watch!.RestoreDestination(e,Station));
        bool explained=false;
        foreach(var group in away)
        {
            var target=group.Key;
            if(target==null)
            {
                foreach(var entry in group)
                    panel.Children.Add(Text($"{entry.Metres} m  •  {entry.Destination}  •  Check your home grid and saved destination in Settings.",13,Muted));
                continue;
            }
            if(!explained)
            {
                panel.Children.Add(Text("Switch the dashboard route",14,Ink,true));
                explained=true;
            }
            var label=RouteLabel(target);
            var bands=string.Join(", ",group.Select(e=>$"{e.Metres} m").Distinct());
            var info=Stack(2);
            info.Children.Add(Text(label,14,Ink,true));
            DescribeRouteChange(info,target);
            var button=Btn("Switch route",()=>SwitchDashboardRoute(target,false));
            Avalonia.Automation.AutomationProperties.SetName(button,$"Switch route to {label} for {bands}");
            panel.Children.Add(Pair(info,button));
            var changes=Stack(3);
            ShowRouteChanges(changes,target);
            panel.Children.Add(changes);
        }
    }
}
