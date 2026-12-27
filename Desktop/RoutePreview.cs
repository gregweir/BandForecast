using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private Action? refreshRoutePreview;
    private event Action? RefreshPreviewReports;

    private string? WatchMode(Station target,int metres)=>PendingAlerts
        .FirstOrDefault(e=>e.Metres==metres && e.Watch!.OnRoute(e,target))?.Watch?.RequiredMode;

    private Control PreviewReports(Station target,RouteAlertChanges changes)
    {
        var line=Text("",13,Ink);
        void Update()
        {
            if(!line.IsEffectivelyVisible)return;
            var reports=changes.RecentOnTarget(target,SessionNow,prefs.Ft8,ft8?.Current,prefs.Rbn,snapshot);
            if(reports.State!=ReportState.Available)
            {
                line.Text=reports.State==ReportState.Disabled?"Reports are off.":"Recent reports unavailable.";
                return;
            }
            var heard=new List<string>();
            var quiet=new List<string>();
            foreach(var metres in changes.Joining)
            {
                var mode=WatchMode(target,metres);
                if(mode=="CW" && !reports.RbnAvailable || mode=="FT8" && !reports.Ft8Available)continue;
                var band=mode==null?$"{metres} m":$"{metres} m {mode}";
                var match=reports.Bands.FirstOrDefault(b=>b.Metres==metres)?.ForMode(mode);
                if(match!=null)heard.Add($"{band} via {match.Sources}");
                else quiet.Add(band);
            }
            var lines=new List<string>();
            if(heard.Count>0)
                lines.Add("Heard in the last 15 min  •  "+string.Join(", ",heard));
            if(quiet.Any())
                lines.Add("No match in the last 15 min  •  "+string.Join(", ",quiet));
            if(prefs.Ft8 && !reports.Ft8Available)lines.Add("FT8 unavailable");
            if(prefs.Rbn && !reports.RbnAvailable)lines.Add("RBN unavailable");
            line.Text=string.Join("\n",lines);
        }
        line.AttachedToVisualTree+=(_,_)=>{RefreshPreviewReports+=Update;Update();};
        line.DetachedFromVisualTree+=(_,_)=>RefreshPreviewReports-=Update;
        return Hint(line,"Nearby receivers on the proposed route. FT8 covers your grid area via PSK Reporter. RBN groups come from HamQTH.com. You may hear signals even without reports. A recent report may predate your alert or fall in its quiet period.");
    }

    private void ShowRouteChanges(StackPanel panel,Station target,bool includeReports=true)
    {
        panel.Children.Clear();
        var changes=RouteAlertChanges.Compare(PendingAlerts,Station,target);
        panel.IsVisible=changes.Any;
        if(!changes.Any)return;

        void Line(string action,int[] bands,Station route,bool resumes)
        {
            if(bands.Length==0)return;
            var list=string.Join(", ",bands.Select(m=>WatchMode(route,m) is {} mode?$"{m} m {mode}":$"{m} m"));
            var text=Text($"{action}  •  {list} from {RouteLabel(route)}",13,
                resumes?Accent:Paint(Dark?"FFD496":"854807"),true);
            panel.Children.Add(Hint(text,"One-time alerts wait for new reports. Switching routes keeps the quiet period and scheduled reminders unchanged."));
        }
        bool Enabled(Station route,int m)=>WatchMode(route,m) switch
        {
            "CW"=>prefs.Rbn,"FT8"=>prefs.Ft8,_=>ShowRouteActivity
        };
        var leaving=changes.Leaving.Where(m=>Enabled(Station,m)).ToArray();
        var joining=changes.Joining.Where(m=>Enabled(target,m)).ToArray();
        Line("Will pause",leaving,Station,false);
        Line("Will resume",joining,target,true);
        Line("Stays paused",changes.Leaving.Except(leaving).ToArray(),Station,false);
        Line("Stays paused",changes.Joining.Except(joining).ToArray(),target,false);
        if(includeReports && joining.Length>0)panel.Children.Add(PreviewReports(target,changes with {Joining=joining}));
        if(joining.Length<changes.Joining.Length || leaving.Length<changes.Leaving.Length)
            panel.Children.Add(Text("Turn on FT8 for FT8 alerts or RBN for CW in Heard recently. Either feed works for unfiltered alerts.",13,Muted));
    }

    private Control ManualRoutePreview(ComboBox destination,Control? back,out Action<Station> choose)
    {
        var content=Stack(5);
        var changes=Stack(3);
        var card=Card(content);
        card.IsVisible=false;
        Station? proposed=null;
        void Update()
        {
            if(proposed!=null)ShowRouteChanges(changes,proposed);
        }
        refreshRoutePreview+=Update;
        void Propose(Station next,bool fromAlert=false,bool fromList=false)
        {
            if(!fromAlert)favouritePreview=null;
            proposed=next;
            Update();
            if(!changes.IsVisible && !fromAlert)
            {
                SwitchDashboardRoute(proposed,true);
                return;
            }
            // Keep the selector and the current forecast on the same route until confirmed.
            destination.SelectedItem=Station.Destination;
            content.Children.Clear();
            content.Children.Add(Text($"Switch to {RouteLabel(proposed)}?",14,Ink,true));
            content.Children.Add(changes);
            var target=proposed;
            if(back!=null)back.IsVisible=false;
            if(resumeOpen){resumeOpen=false;RefreshDashboardPending();}
            var keep=Btn("Keep route",()=>{
                favouritePreview=null;
                proposed=null;
                card.IsVisible=false;
                if(back!=null)back.IsVisible=true;
                destination.Focus(Avalonia.Input.NavigationMethod.Tab);
            });
            var impact=string.Join(". ",changes.Children.OfType<TextBlock>().Select(line=>line.Text?.Replace("•",", ").Replace(" m "," metres ")));
            Avalonia.Automation.AutomationProperties.SetName(keep,$"Keep route. Switch to {RouteLabel(target).Replace(" • ",", ")}? {impact}");
            content.Children.Add(Pair(keep,Btn("Switch route",()=>
            {
                if(fromAlert && (favouritePreview==null || AlertDestination(favouritePreview)!=target))
                {
                    favouritePreview=null;
                    RenderPage();
                    return;
                }
                focusFirstDial=!fromList && FocusManager?.GetFocusedElement() is Button;
                SwitchDashboardRoute(target,!fromAlert,fromAlert);
            },true)));
            card.IsVisible=true;
            // An expanded list still owns focus during SelectionChanged.
            // Wait until it closes before deciding whether to read the preview.
            Avalonia.Threading.Dispatcher.UIThread.Post(()=>{
                if(keep.IsEffectivelyVisible && proposed==target && (destination.IsKeyboardFocusWithin ||
                    FocusManager?.GetFocusedElement() is null or Window))
                {
                    keep.Focus(Avalonia.Input.NavigationMethod.Tab);
                    keep.BringIntoView();
                }
            },Avalonia.Threading.DispatcherPriority.Background);
            RefreshPreviewReports?.Invoke();
        }
        choose=target=>Propose(target,fromList:true);
        if(favouritePreview is {} entry && AlertDestination(entry) is {} saved)Propose(saved,true);
        else favouritePreview=null;
        destination.SelectionChanged+=(_,_)=>
        {
            if(destination.SelectedItem is string choice && choice!=Station.Destination)
            {
                focusFirstDial=destination.IsKeyboardFocusWithin;
                Propose(Station with {Destination=choice});
                if(card.IsVisible)focusFirstDial=false;
            }
        };
        return card;
    }
}
