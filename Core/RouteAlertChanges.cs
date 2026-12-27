namespace BandForecast.Core;

// Reuse the exact monitoring rule. Previewing must never advance or consume a watch.
public sealed record RouteAlertChanges(int[] Leaving,int[] Joining)
{
    public bool Any=>Leaving.Length+Joining.Length>0;

    public CurrentRouteReports RecentOnTarget(Station target,DateTimeOffset now,
        bool ft8Enabled,Ft8Window? ft8,bool rbnEnabled,HamQth? rbn)
    {
        var reports=CurrentRouteReports.Read(target,now,ft8Enabled,ft8,rbnEnabled,rbn);
        return reports with {Bands=reports.Bands.Where(b=>Joining.Contains(b.Metres)).ToArray()};
    }

    public static RouteAlertChanges Compare(IEnumerable<AlertEntry> history,Station current,Station target)
    {
        var leaving=new SortedSet<int>();
        var joining=new SortedSet<int>();
        foreach(var entry in history)
        {
            if(!entry.CanWatch() || entry.Watch is not {} watch)continue;
            var before=watch.MonitoringStation(entry,current)!=null;
            var after=watch.MonitoringStation(entry,target)!=null;
            if(before==after)continue;
            (before?leaving:joining).Add(entry.Metres);
        }
        return new(leaving.ToArray(),joining.ToArray());
    }
}
