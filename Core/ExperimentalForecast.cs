namespace BandForecast.Core;

public sealed record ExperimentalPlan(Hour[] Hours, MonthlyHour[] Readings, int Sunspots)
{
    // Display order is independent of the native output column order.
    public static readonly Band[] Bands =
    [
        new(10,"28.400 USB","28.040 CW",""),
        new(12,"24.950 USB","24.905 CW",""),
        SampleForecast.Bands[0],
        new(17,"18.140 USB","18.085 CW",""),
        SampleForecast.Bands[1],SampleForecast.Bands[2],SampleForecast.Bands[3]
    ];
    public const double ReferenceDb=44.8;
    public static int Column(int row)=>Bands.Length-1-row;

    public int FirstMetres()=>Bands[Array.IndexOf(Hours[0].Values,Outlook.First)].Metres;
    public bool FirstWeak=>Readings[0].SnrDb.Max()<ReferenceDb;

    public string FirstListen(string mode)
    {
        int row=Array.IndexOf(Hours[0].Values,Outlook.First);
        int metres=Bands[row].Metres;
        string caution=FirstWeak?" • weak":"";
        return $"{metres} m • {Listening.ExampleDial(metres,mode)}{caution}";
    }

    public static async Task<ExperimentalPlan> Create(IMonthlyModel model,Station station,
        DateTimeOffset start,int sunspots,CancellationToken token)
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById(station.Zone);
        var utc=new DateTimeOffset(start.UtcDateTime.Date,TimeSpan.Zero).AddHours(start.UtcDateTime.Hour);
        var hours=new Hour[24];
        var readings=new MonthlyHour[24];
        MonthlyHour[] rows=[];
        for(int i=0;i<24;i++)
        {
            var t=utc.AddHours(i);
            if(i==0 || t is {Day:1,Hour:0})
            {
                var path=MonthlyPath.Incoming(station,t.Year,t.Month,sunspots);
                token.ThrowIfCancellationRequested();
                rows=await model.Evaluate(path,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(rows.Length!=24 || rows.Where((r,h)=>r.UtcHour!=h ||
                    r.SnrDb.Length!=7 || r.Reliability.Length!=7 ||
                    r.SnrDb.Any(x=>!double.IsFinite(x)) ||
                    r.Reliability.Any(x=>!double.IsFinite(x)||x<0||x>1)).Any())
                    throw new InvalidDataException("Incomplete monthly prediction.");
            }
            var reading=readings[i]=rows[t.Hour];
            var levels=reading.SnrDb.Reverse().ToArray();
            var values=levels.Select(x=>x>=ReferenceDb?Outlook.Possible:Outlook.Weak).ToArray();
            // Rank the best signal above noise, even if the entire path is weak.
            // Start at 20 m on an exact tie, then use chart order.
            var highest=levels.Max();
            values[levels[4]==highest?4:Array.IndexOf(levels,highest)]=Outlook.First;
            hours[i]=new(TimeZoneInfo.ConvertTime(t,zone),values);
        }
        return new(hours,readings,sunspots);
    }

    public string Explain(int index,int row)
    {
        var levels=Readings[index].SnrDb;
        double level=levels[Column(row)],best=levels.Max();
        if(level<best)
        {
            int first=Array.IndexOf(Hours[index].Values,Outlook.First);
            if(level>=ReferenceDb)
                return $"This band also looks promising. Signals may stand out more on {Bands[first].Metres} m.";
            return $"The prediction favours {Bands[first].Metres} m this hour. Signals may be harder to hear on {Bands[row].Metres} m.";
        }
        if(best<ReferenceDb)
            return "Even the strongest band looks weak for this route. Listen for a few minutes or try again later.";
        if(levels.Count(x=>x==best)>1)
            return "Several bands look equally strong on this route. This is one place to start.";
        return "Signals from this direction may stand out above the noise most clearly on this band.";
    }

    public int? StrongerHour(int index)
    {
        int peak=index;
        for(int i=index+1;i<Readings.Length;i++)
            if(Readings[i].SnrDb.Max()>Readings[peak].SnrDb.Max())peak=i;
        return peak==index?null:peak;
    }
}
