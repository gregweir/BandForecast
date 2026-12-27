using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private ReceptionRoute? RouteFilter=>prefs.RouteOnly?ReceptionRoute.For(Station):null;
    private string RouteName=> $"From {Station.Target().Name} to receivers near {Station.Grid}";
    private const string NoMatch="No matching reports yet. The band may still be open.";

    private Control RouteControls()
    {
        var box=Stack(5);
        var route=ReceptionRoute.For(Station);
        box.Children.Add(Pair(Text(prefs.RouteOnly?"My route":"All destinations",16,Ink,true),
            Btn(prefs.RouteOnly?"Show all destinations":"Show my route",()=>{
                prefs=prefs with {RouteOnly=!prefs.RouteOnly};
                Save();
                RenderPage();
                FocusReport(reportHeading);
            },true)));
        box.Children.Add(Text((prefs.RouteOnly?"":"My route • ")+RouteName,14,Accent,true));
        box.Children.Add(Text(prefs.RouteOnly?
            $"We match transmitters within {route.RadiusKm} km of your destination and receivers within {route.RadiusKm} km of home. Grid locations are approximate. Unknown locations are skipped.":
            "Filter these lists on this device. The planner always shows route matches separately.",13,Muted));
        if(prefs.Ft8)box.Children.Add(Text($"FT8 only includes receivers in {prefs.SharedFt8Area}, even when showing all destinations.",13,Muted));
        if(prefs.RouteOnly && !prefs.Ft8 && !prefs.Rbn)
            box.Children.Add(Text("Turn on FT8 or RBN below to see reports.",13,Muted));
        if(log!=null)box.Children.Add(Text("Local logs always show all routes.",13,Muted));
        return Card(box);
    }

    private readonly DispatcherTimer spotTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    private SpotLog? log;
    private bool activityOpen, fixture;
    private TextBlock? activitySummary;
    private Border? reportRows;
    private string? reportProblem;

    private void StopReports()
    {
        spotTimer.Stop();
        feedRequest?.Cancel();
        feedRequest=null;
        ReleaseRbn();
        snapshot=null;
        feedError=false;
        log?.Dispose();
        log=null;
        fixture=false;
    }

    private void Follow(string path)
    {
        log=new SpotLog(path);
        reportProblem=null;
        spotTimer.Start();
        RenderPage();
    }

    private async Task PickReports()
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new(){
                Title="Choose an authorized, continuously updated DX cluster log",
                FileTypeFilter=[new FilePickerFileType("DX cluster text"){Patterns=["*.log","*.txt"]}]
            });
            if(files.Count==0 || !IsVisible || log!=null || prefs.Rbn)return;
            var path=files[0].TryGetLocalPath();
            if(path==null || files[0].Path.IsUnc || !File.Exists(path))throw new IOException();
            Follow(path);
        }
        catch(Exception)
        {
            reportProblem="Couldn’t follow this file. Choose a readable text log on this device.";
            RenderPage();
        }
    }

    private Control ActivityButton() => Hint(Btn("Heard recently",OpenReports),
        "Press F5 for reception reports. FT8 from PSK Reporter, other signals from HamQTH or a local log.");

    private void AddActivity(StackPanel body,int metres=0)
    {
        AddRouteActivity(body,metres);
        if(prefs.RouteOnly && prefs.Rbn)return;
        var summaries=Stack(4);
        if(prefs.Ft8 && !prefs.RouteOnly)
        {
            ft8Summary=Text("",13,Accent,true);
            summaries.Children.Add(ft8Summary);
            RefreshFt8();
        }
        if(prefs.Rbn || log!=null || reportProblem!=null)
        {
            activitySummary=Text("",13,Accent,true);
            summaries.Children.Add(activitySummary);
            UpdateReports();
        }
        if(summaries.Children.Count!=0)body.Children.Add(Card(summaries));
    }

    private void UpdateReports()
    {
        RefreshRouteActivity();
        if(activitySummary==null && reportRows==null && log==null)return;
        if(!prefs.Rbn && log==null)
        {
            if(activitySummary!=null)activitySummary.Text=reportProblem;
            return;
        }
        IReadOnlyList<SpotReport> rows;
        var now=DateTimeOffset.UtcNow;
        if(prefs.Rbn && (snapshot==null || !snapshot.IsFresh(now)))
        {
            string status=RbnStatus(now);
            if(activitySummary!=null)activitySummary.Text="RBN via HamQTH.com  •  "+status;
            if(reportRows!=null)reportRows.Child=Text(status);
            return;
        }
        try { rows=prefs.Rbn?snapshot!.Recent(now,RouteFilter):log!.Poll(now); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            StopReports();
            reportProblem="Log stopped. Open Heard recently to choose the current file again.";
            Dispatcher.UIThread.Post(RenderPage);
            return;
        }
        var groups=rows.GroupBy(r=>r.Band).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).ToArray();
        string label=prefs.Rbn?"RBN via HamQTH.com":fixture?"TEST REPORTS":"RECEPTION REPORTS";
        bool filtered=prefs.Rbn && prefs.RouteOnly;
        string empty=filtered?NoMatch:"No recent reports. The band may still be open.";
        if(activitySummary!=null)
        {
            string title=prefs.Rbn?"Worldwide RBN   •   ":label+"  •  All routes  •  Last 15 min\n";
            activitySummary.Text=title+(rows.Count==0?empty:
                string.Join("   ·   ",groups.Take(3).Select(g=>$"{g.Key} m × {g.Count()}"))+$"   {rows[0].Utc:HH:mm} UTC");
        }
        if(reportRows==null)return;
        var list=Stack(6);
        if(prefs.Rbn)
        {
            list.Children.Add(Text($"HamQTH.com  •  Checked {snapshot!.AsOf:HH:mm} UTC",13,Muted));
            label=filtered?"MY ROUTE • ESTIMATED":"WORLDWIDE SIGNALS";
            list.Children.Add(Text(filtered?
                "RBN groups receivers. The time and frequency show the newest report in each group. A nearby receiver may have heard it earlier. Transmitters may be away from their listed grid.":
                "One signal may reach several receivers. You may hear something different. FT8 is shown separately.",13,Muted));
        }
        list.Children.Add(Text($"{label}  /  LAST 15 MIN",12,Accent,true));
        if(rows.Count==0)list.Children.Add(Text(empty));
        foreach(var group in groups)
        {
            var last=group.First();
            list.Children.Add(Pair(Text($"{group.Key} m   •   {group.Count()} {(prefs.Rbn?"signal":"report")}{(group.Count()==1?"":"s")}",15,Ink,true),
                Text($"{last.Utc:HH:mm} UTC",13,Muted)));
            list.Children.Add(Text($"Latest signal   {last.Hz/1e6:0.000###} MHz   ·   {last.Mode}",13,Muted));
        }
        if(!prefs.Rbn)list.Children.Add(Text("All routes in your log. A report means a receiver heard a signal. You may hear something different.",13,Muted));
        reportRows.Child=list;
    }

    private Control ActivityPage()
    {
        var body=Stack(10);
        var closeReports=Btn("‹  Planner",()=>{focusFirstDial=FocusManager?.GetFocusedElement() is Button;activityOpen=false;RenderPage();});
        if(!HasModel)body.Children.Add(closeReports);
        else body.Children.Add(Pair(closeReports,
            historyButton=Hint(Btn(HistoryLabel(),()=>OpenHistory()),"Open alert history and pending reminders (F9).")));
        body.Children.Add(reportHeading=ReportStop("Heard recently",21,ReportOverview));
        body.Children.Add(Text("Reports from the last 15 minutes never change your forecast. Press F5 to hear a summary with a screen reader.",13,Muted));
        body.Children.Add(RouteControls());
        if(reportProblem!=null)body.Children.Add(Text(reportProblem,14,Accent,true));
        body.Children.Add(Ft8Card());
        if(log==null)body.Children.Add(FeedControls());
        if(log!=null || prefs.Rbn)
        {
            if(prefs.Rbn)body.Children.Add(rbnHeading=ReportStop("Recent RBN signals",15,()=>ReadFeed(false,DateTimeOffset.UtcNow,true)));
            reportRows=Card(Stack());
            body.Children.Add(reportRows);
            UpdateReports();
            if(log!=null)body.Children.Add(Btn("Stop following",()=>{StopReports();RenderPage();}));
        }
        if(HasModel)body.Children.Add(AlertControls());
        var online=Stack(6);
        if(prefs.Rbn)
        {
            body.Children.Add(Text("Data provided by HamQTH.com. You can help by registering there and keeping your profile current.",13,Muted));
            return body;
        }
        online.Children.Add(Text("Prefer a map? View stations on the RBN website.",14,Muted));
        online.Children.Add(Btn("Open RBN map ↗",async ()=>{
            try
            {
                if(await Launcher.LaunchUriAsync(new Uri("https://reversebeacon.net/main.php?fn=dxspots")))return;
            }
            catch(Exception) { }
            reportProblem="Browser unavailable. Visit reversebeacon.net and choose DX spots.";
            RenderPage();
        },true));
        body.Children.Add(Card(online));
        if(log==null)
        {
            var local=Stack(6);
            local.Children.Add(Text("Already use a DX cluster?",16,Ink,true));
            local.Children.Add(Text("Show reports here from a local text log you have permission to use. Choose a file your cluster program is updating now.",14,Muted));
            local.Children.Add(Btn("Follow local log…",()=>_=PickReports()));
            local.Children.Add(Text("Only new “DX de” lines with UTC times count. CW, FT8, FT4 and RTTY are supported. Nothing is uploaded or saved by BandForecast.",13,Muted));
            body.Children.Add(Card(local));
        }
        else body.Children.Add(Text("Following your local log this session. If your program switches files, stop and choose the new log.",13,Muted));
        return body;
    }
}
