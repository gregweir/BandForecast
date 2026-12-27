using Avalonia.Controls;
using BandForecast.Core;
using Avalonia.Threading;

namespace BandForecast;

internal sealed partial class Widget
{
    private readonly DispatcherTimer ft8Timer=new(){Interval=TimeSpan.FromSeconds(5)};
    private CancellationTokenSource? ft8Stop;
    private Ft8Feed? ft8;
    private TextBlock? ft8Summary,ft8Details;

    private void StartFt8()
    {
        if(ft8!=null || !prefs.Ft8Allowed)return;
        ft8Stop=new();
        var token=ft8Stop.Token;
        var listener=ft8=new Ft8Feed(new Ft8Area(Station.Grid),store);
        _=Task.Run(()=>listener.Listen(token));
        ft8Timer.Tick+=OnFt8;
        ft8Timer.Start();
    }

    private void OnFt8(object? sender,EventArgs e)=>RefreshFt8();

    private void StopFt8()
    {
        ft8Timer.Stop();
        ft8Timer.Tick-=OnFt8;
        ft8Stop?.Cancel();
        ft8Stop?.Dispose();
        ft8Stop=null;
        ft8=null;
    }

    private Control Ft8Choice(bool resume=false)
    {
        if(prefs.NeedsSetup)return Text("Save your grid in Settings before using FT8 reports.",13,Muted);
        var area=new Ft8Area(Station.Grid);
        var panel=Stack(5);
        void Set(bool enabled)
        {
            if(enabled && (prefs.NeedsSetup || area.Code!=new Ft8Area(Station.Grid).Code))return;
            if(resume)resumeOpen=false;
            prefs=prefs with {Ft8=enabled,SharedFt8Area=enabled?area.Code:null};
            Save();
            if(enabled)StartFt8();else StopFt8();
            RenderPage();
            if(!resume)FocusReport(ft8Switch);
        }
        void Ask()
        {
            panel.Children.Clear();
            string message=$"PSK Reporter will see your grid area ({area.Code}) and IP address. Your callsign, extra grid letters and destination stay on this device. Reconnects after restart until turned off.";
            panel.Children.Add(Text(message,13,Ink));
            var cancel=Btn("Keep off",()=>{ShowSwitch();FocusReport(panel.Children[0]);});
            Avalonia.Automation.AutomationProperties.SetName(cancel,message+" Keep FT8 off.");
            panel.Children.Add(cancel);
            panel.Children.Add(Btn($"Share {area.Code} for FT8",()=>Set(true),true));
            FocusReport(cancel);
        }
        void ShowSwitch()
        {
            panel.Children.Clear();
            var button=Btn(prefs.Ft8?"Turn off FT8":"Turn on FT8",prefs.Ft8?()=>Set(false):Ask,!prefs.Ft8);
            if(!resume)ft8Switch=button;
            Avalonia.Automation.AutomationProperties.SetName(button,prefs.Ft8?"Turn off F T 8":"Turn on F T 8");
            panel.Children.Add(Hint(button,prefs.Ft8?"Tab for reports. F5 for a summary.":"Review what you share with PSK Reporter first."));
        }
        ShowSwitch();
        return panel;
    }

    private Control Ft8Card()
    {
        var panel=Stack(6);
        panel.Children.Add(Text("FT8  •  PSK Reporter",16,Ink,true));
        if(!prefs.Ft8)
            panel.Children.Add(Text("See what receivers in your grid area hear. Free and optional. Review what you share first."));
        panel.Children.Add(Ft8Choice());
        if(prefs.Ft8)
        {
            panel.Children.Add(ReportStop($"{prefs.SharedFt8Area} receivers  •  Last 15 min",13,
                ()=>ReadFeed(true,DateTimeOffset.UtcNow,true)));
            panel.Children.Add(Text("Counts start when connected. Several receivers can hear one signal. A quiet band here may still be open for you.",13,Muted));
            ft8Details=Text("",14,Ink,true);
            panel.Children.Add(ft8Details);
            RefreshFt8();
            panel.Children.Add(Text("Times are UTC. For receiver settings, open Modes & help and choose FT8.",13,Muted));
        }
        
        panel.Children.Add(Text("PSK Reporter by Philip Gladstone • MQTT feed by Tom Fanning M0LTE",12,Muted));
        return Card(panel);
    }

    private void RefreshFt8()
    {
        RefreshRouteActivity();
        if(ft8==null || (ft8Details==null && ft8Summary==null))return;
        var session=ft8.Current;
        var reports=session?.Recent(DateTimeOffset.UtcNow,RouteFilter);
        string status=session==null?(ft8.Retrying?"Connection lost. Retrying…":ft8.Waiting):
            prefs.RouteOnly?NoMatch:"Waiting for reports. Bands may still be open.";
        string summary=status,details=status;
        if(reports is {Length:>0})
        {
            var groups=reports.GroupBy(s=>s.Band).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).ToArray();
            summary=string.Join("   ·   ",groups.Take(3).Select(g=>$"{g.Key} m × {g.Count()}"))+
                $"   {reports[0].Utc:HH:mm} UTC";
            details=string.Join("\n",groups.Select(g=>
                $"{g.Key} m   •   {g.Count()} report{(g.Count()==1?"":"s")}   •   {g.First().Utc:HH:mm}"));
        }
        if(ft8Summary!=null)ft8Summary.Text=$"FT8 in {prefs.SharedFt8Area}   •   "+summary;
        if(ft8Details!=null)ft8Details.Text=details;
    }
}
