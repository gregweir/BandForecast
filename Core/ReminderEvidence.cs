namespace BandForecast.Core;

// A point-in-time comparison with the saved forecast. No changes to the planner or alert policy.
public enum ReportState { Available, Disabled, Unavailable, MissingRoute }

public sealed record ReminderEvidence(ReportState State,BandActivity[] Matches,bool Ft8Available,bool RbnAvailable,
    BandActivity? Alternative=null)
{
    public static ReminderEvidence Read(RetryReminder[] due,DateTimeOffset now,
        bool ft8Enabled,Ft8Window? ft8,bool rbnEnabled,HamQth? rbn)
    {
        if(!ft8Enabled && !rbnEnabled)return new(ReportState.Disabled,[],false,false);
        if(due.Length==0 || due[0].Route is not {RadiusKm:>=1 and <=250} route ||
            due.Any(item=>item.Route!=route))
            return new(ReportState.MissingRoute,[],false,false);
        var digital=ft8Enabled?ft8:null;
        var beacon=rbnEnabled && rbn?.IsFresh(now)==true?rbn:null;
        if(digital==null && beacon==null)return new(ReportState.Unavailable,[],false,false);
        var activity=RouteActivity.Read(route,now,digital,beacon);
        var matches=activity.Where(m=>due.Any(item=>item.Metres==m.Metres)).ToArray();
        // Counts from a sampled feed and grouped reports aren't comparable. Prefer
        // corroboration, then the newest detection, only if all requested bands lack a match.
        var alternative=matches.Length==0?activity
            .OrderByDescending(m=>m.Ft8.HasValue && m.Rbn.HasValue)
            .ThenByDescending(m=>m.Ft8>m.Rbn?m.Ft8:m.Rbn??m.Ft8)
            .ThenBy(m=>m.Metres)
            .FirstOrDefault():null;
        return new(ReportState.Available,matches,digital!=null,beacon!=null,alternative);
    }
}
