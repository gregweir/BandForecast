using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private TextBlock? reportHeading,rbnHeading;
    private Button? ft8Switch,rbnSwitch;

    // Query the in-memory feeds only when reading. Refreshes must not take focus
    // or enqueue new announcements while someone is listening.
    private TextBlock ReportStop(string label,int size,Func<string> read)
    {
        var stop=(ReadingText)Text(label,size,Ink,true,reading:true);
        stop.CurrentName=read;
        ReadingStop(stop,label);
        return stop;
    }

    private void FocusReport(Control? target)
    {
        if(target==null)return;
        Dispatcher.UIThread.Post(()=>{
            if(target.IsEffectivelyVisible && FocusManager?.GetFocusedElement() is null or Window)
            {
                target.Focus(NavigationMethod.Tab);
                target.BringIntoView();
            }
        },DispatcherPriority.Loaded);
    }

    private void OpenReports()
    {
        if(!activityOpen){activityOpen=true;RenderPage();}
        if(reportHeading is not {} heading)return;
        if(heading.IsFocused)WindowsAnnouncements.Send(this,ReportOverview());
        else if(heading.IsLoaded){heading.Focus(NavigationMethod.Tab);heading.BringIntoView();}
        else FocusReport(heading);
    }

    private string ReportScope()=>prefs.RouteOnly?$"My route. {RouteName}.":"All destinations.";

    private string ReportOverview()
    {
        if(!prefs.Ft8 && !prefs.Rbn)return "Heard recently. Online reports are off. Tab to the F T 8 or R B N button to turn one on.";
        var now=DateTimeOffset.UtcNow;
        var sample=FeedStatus(true,now,false);
        var beacon=FeedStatus(false,now,false);
        var summary=sample==null && beacon==null
            ? $"Local F T 8 and R B N. {EmptyReports}"
            : $"{sample ?? "Local F T 8. "+EmptyReports} {beacon ?? "R B N. "+EmptyReports}";
        return $"{ReportScope()} Last 15 minutes. {summary} Reports are separate from experimental predictions.";
    }

    private string EmptyReports=>prefs.RouteOnly?NoMatch:"No recent reports. You may still hear signals.";
    private string ReadFeed(bool digital,DateTimeOffset now,bool all)=>
        FeedStatus(digital,now,all) ?? (digital?$"PSK Reporter. F T 8 in {prefs.SharedFt8Area}. ":"R B N. ")+EmptyReports;

    // Only a connected, current feed with no matching rows returns null.
    private string? FeedStatus(bool digital,DateTimeOffset now,bool all)
    {
        var name=digital?"F T 8":"R B N";
        if(!(digital?prefs.Ft8:prefs.Rbn))return name+" off.";
        var window=ft8?.Current;
        if(digital && window==null)return name+(ft8?.Retrying==true?" unavailable. Retrying.":" "+ft8?.Waiting);
        if(!digital && snapshot?.IsFresh(now)!=true)
            return name+" "+RbnStatus(now);
        var rows=digital?window!.Recent(now,RouteFilter):snapshot!.Recent(now,RouteFilter);
        var source=digital?"Local F T 8":"R B N";
        if(rows.Length==0)return null;
        var groups=rows.GroupBy(r=>r.Band).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key);
        string Line(IGrouping<int,SpotReport> group)
        {
            var last=group.First();
            var unit=digital?"report":"signal";
            var detail=all && !digital?$" Latest in group, {last.Hz/1e6:0.000###} megahertz {last.Mode}.":"";
            return $"{group.Key} metres, {group.Count()} {unit}{(group.Count()==1?"":"s")}, {last.Utc:HH:mm} UTC.{detail}";
        }
        if(!all)return $"{source}. Most reported, {Line(groups.First())}";
        var credit=digital?$"PSK Reporter. Receivers in {prefs.SharedFt8Area}.":$"Ham Q T H. Checked {snapshot!.AsOf:HH:mm} UTC. Times refer to groups of receivers.";
        return $"{source}. {ReportScope()} Last 15 minutes. {credit} "+string.Join(" ",groups.Select(Line));
    }
}
