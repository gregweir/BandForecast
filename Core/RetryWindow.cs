namespace BandForecast.Core;

// Reuse the planner's absolute signal reference. A first-place band can still be weak.
public sealed record RetryWindow(int Row,int Start,int End,bool Weak)
{
    // For a weak destination, prefer the first promising hour on any band.
    // If all hours stay weak, only offer a peak above the best signal now.
    public static RetryWindow? ForDestination(ExperimentalPlan? plan,DateTimeOffset now)
    {
        if(plan==null || plan.Hours.Length!=24 || plan.Readings.Length!=24 || !plan.FirstWeak)return null;
        int hour=Array.FindIndex(plan.Readings,1,r=>r.SnrDb.Max()>=ExperimentalPlan.ReferenceDb);
        if(hour<0)hour=plan.StrongerHour(0)??-1;
        if(hour<1)return null;
        int row=Array.IndexOf(plan.Hours[hour].Values,Outlook.First);
        if(row<0)return null;
        return Find(plan,ExperimentalPlan.Bands[row].Metres,now);
    }

    public static RetryWindow? Find(ExperimentalPlan? plan,int metres,DateTimeOffset now)
    {
        if(plan==null || plan.Hours.Length!=24 || plan.Readings.Length!=24)return null;
        var origin=plan.Hours[0].Local;
        if(now<origin || now>=origin.AddHours(1))return null;
        int row=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==metres);
        if(row<0)return null;
        int column=ExperimentalPlan.Column(row);
        double Level(int hour)=>plan.Readings[hour].SnrDb[column];
        int peak=0;
        for(int i=0;i<24;i++)
        {
            if(Level(i)>Level(peak))peak=i;
            if(Level(i)<ExperimentalPlan.ReferenceDb)continue;
            int end=i+1;
            while(end<24 && Level(end)>=ExperimentalPlan.ReferenceDb)end++;
            return new(row,i,end,false);
        }
        // If all hours are weak, offer a second listen only when the same band improves.
        return peak==0?null:new(row,peak,peak+1,true);
    }

    public string TimeLabel(ExperimentalPlan plan,TimeZoneInfo zone)
    {
        var begin=TimeZoneInfo.ConvertTime(plan.Hours[Start].Local,zone);
        var end=TimeZoneInfo.ConvertTime(plan.Hours[End-1].Local.AddHours(1),zone);
        bool offsets=begin.Offset!=end.Offset || zone.IsAmbiguousTime(begin) || zone.IsAmbiguousTime(end);
        string Format(DateTimeOffset time,bool day)=>time.ToString(day?"ddd HH:mm":"HH:mm")+
            (offsets?$" UTC{time:zzz}":"");
        string from=Start==0?"Now":Format(begin,true);
        return $"{from} – {Format(end,begin.Date!=end.Date)}";
    }
}
