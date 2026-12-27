namespace BandForecast.Core;

// Illustrative low-angle reception, independent of forecast ranking.
public sealed record AzimuthPattern(int Metres,decimal MHz,double[] RelativePower)
{
    public string Guide()
    {
        var p=RelativePower;
        if(p.Min()>.75)return "Similar sensitivity in most directions.";
        var peaks=new List<int>();
        foreach(int a in Enumerable.Range(0,360)
            .Where(a=>p[a]>=.8 && p[a]>=p[(a+359)%360] && p[a]>p[(a+1)%360])
            .OrderByDescending(a=>p[a]))
        {
            if(peaks.All(b=>Math.Abs(Math.IEEERemainder(a-b,360))>=25))peaks.Add(a);
        }
        string[] names=["N","NNE","NE","ENE","E","ESE","SE","SSE","S","SSW","SW","WSW","W","WNW","NW","NNW"];
        var points=peaks.Select(a=>(int)Math.Floor(a/22.5+.5)%16).Distinct().Order().ToArray();
        if(points.Length is 1 or 2)
        {
            string[] words=["north","north-northeast","northeast","east-northeast","east","east-southeast","southeast","south-southeast",
                "south","south-southwest","southwest","west-southwest","west","west-northwest","northwest","north-northwest"];
            return "Try listening toward "+string.Join(" or ",points.Select(i=>words[i]))+".";
        }
        return "Try listening toward "+string.Join(", ",points.Select(i=>names[i]))+".";
    }
}

public sealed partial record ReceivePattern
{
    // For a beam, az is the cosine relative to the front. Dipole and loop axes
    // instead run along the wire or the plane of the upright loop.
    private double ElementPower(double c,double az,double length)
    {
        if(Vertical)return c*c;
        if(Loop)return 1-c*c*(1-az*az);
        if(!Beam)return Wire(c*az,length);
        // Two transverse half-wave elements spaced a quarter wavelength apart,
        // in quadrature. Keep the old forward level at each elevation.
        double field=Math.Cos(Math.PI/4*(1-c*az))/Math.Cos(Math.PI/4*(1-c));
        return Wire(c*Math.Sqrt(Math.Max(0,1-az*az)),Math.PI)*field*field;
    }

    public AzimuthPattern? PatternFor(int metres)
    {
        int row=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==metres);
        if(row<0 || !Active || (!Vertical && Heading==null))return null;
        double axis=Heading??0;
        Validate();
        decimal frequency=MonthlyPath.Frequencies[ExperimentalPlan.Column(row)];
        if(Vertical)return new(metres,frequency,Enumerable.Repeat(1d,360).ToArray());
        double k=2*Math.PI*(double)frequency/299.792458;
        var legs=Raised?Legs(k):null;
        double length=EndFed?k*WireLength:Math.PI;
        var power=new double[360];
        // Use the same horizontal cut or coherent leg fields as the model input.
        // Average linear power over the 5–30 degree elevation belt, by solid angle.
        for(int deg=5;deg<=30;deg++)
        {
            var (s,c)=Math.SinCos(deg*Math.PI/180);
            double image=Loop?Math.Cos(k*HeightMetres*s):Math.Sin(k*HeightMetres*s);
            double weight=c*(deg is 5 or 30?.5:1);
            for(int a=0;a<360;a++)
            {
                double az=Math.Cos((a-axis)*Math.PI/180);
                power[a]+=weight*(legs==null?ElementPower(c,az,length)*image*image:Power(legs,s,c,az));
            }
        }
        double max=power.Max();
        if(!(max>0) || !double.IsFinite(max))return null;
        for(int i=0;i<360;i++)power[i]/=max;
        return new(metres,frequency,power);
    }
}
