namespace BandForecast.Core;

// A model scenario is independent of the sample outlook and SWPC feed.
public sealed record MonthlyPath(Point Transmitter,Point Receiver,int Year,int Month,int Sunspots,int Watts)
{
    public ReceivePattern Receive {get;init;}=new();
    public static readonly decimal[] Frequencies = [3.50m,7m,14m,18.10m,21m,24.90m,28m];
    public static MonthlyPath Incoming(Station station,int year,int month,int sunspots)
    {
        var path=new MonthlyPath(station.Target().Site,Point.Grid(station.Grid),year,month,sunspots,station.Watts){Receive=station.Pattern()};
        path.Validate();
        return path;
    }

    public void Validate()
    {
        Receive.Validate();
        if (Month is <1 or >12 || Year is <2000 or >2100 || Sunspots is <0 or >250 || Watts is <1 or >1000)
            throw new ArgumentException("Use a month in 2000–2100, a sunspot scenario of 0–250 and remote power of 1–1,000 W.");
        foreach(var site in new[]{Transmitter,Receiver})
            if (!double.IsFinite(site.Lat) || !double.IsFinite(site.Lon) || Math.Abs(site.Lat)>60 || Math.Abs(site.Lon)>180)
                throw new ArgumentException("Use endpoints within 60° of the equator.");
        var distance=Transmitter.To(Receiver).Km;
        if(distance<500)throw new ArgumentException("This route is too short. Experimental predictions start at 500 km.");
        if(distance>10000)throw new ArgumentException("This route is too long. Experimental predictions stop at 10,000 km.");
    }
}

public sealed record MonthlyHour(int UtcHour,double[] Reliability,double[] SnrDb)
{
    public double[]? ReceiveGainDb { get; init; }
}
public interface IMonthlyModel
{
    Task<MonthlyHour[]> Evaluate(MonthlyPath scenario,CancellationToken token);
}
