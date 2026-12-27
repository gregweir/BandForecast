using System.Numerics;

namespace BandForecast.Core;

public enum WireShape { Horizontal, SloperUp, SloperDown, InvertedV }

public sealed partial record ReceivePattern
{
    public WireShape Shape {get;init;}
    public double LowMetres {get;init;}=3;
    public int? WireDegrees {get;init;}
    public double? SourceDegrees {get;init;}
    public bool Raised=>EndFed && Shape!=WireShape.Horizontal;
    private double WireLength=>299.792458/(2*(double)FundamentalMHz);
    public string ShapeName=>Shape switch
    {
        WireShape.SloperUp=>"Sloper (feed low)",
        WireShape.SloperDown=>"Sloper (feed high)",
        WireShape.InvertedV=>"Inverted V",
        _=>"Horizontal"
    };
    public string DirectionNote=>WireDegrees is int axis && SourceDegrees is double bearing
        ? $"Your wire runs toward {axis}° true. Signals from this destination arrive from about {Math.Round(bearing)%360}° true. Changing direction can strengthen some bands and weaken others."
        : "Wire direction unknown. We average over compass directions.";
    private string WireSummary(bool feet)
    {
        string Height(double h)=>feet?$"{h/.3048:0}":$"{h:0.#}";
        var heights=(Raised?Height(LowMetres)+"–":"")+Height(HeightMetres)+(feet?" ft":" m");
        var direction=WireDegrees is int axis?$"{axis}° true":"direction averaged";
        return $"EFHW • {ShapeName} • {heights} • {direction}";
    }

    private void ValidateWire()
    {
        if(!Enum.IsDefined(Shape) || WireDegrees is <0 or >=360 ||
           SourceDegrees is double a && (!double.IsFinite(a) || a<0 || a>=360))
            throw new ArgumentException("Choose a wire shape and direction.");
        if(!Raised)return;
        if(!double.IsFinite(LowMetres) || LowMetres<1 || LowMetres>=HeightMetres)
            throw new ArgumentException("The lower height must be below the top and at least 1 m (4 ft) above ground.");
        double length=Shape==WireShape.InvertedV?WireLength/2:WireLength;
        if(HeightMetres-LowMetres>=length)
            throw new ArgumentException($"The rise must be less than {length:0.##} m ({length/.3048:0.##} ft) for this wire. Check both heights and the lowest band.");
    }

    // Integrate sin(k*(L-s)) along each straight leg. Coordinates are in radians
    // of electrical length. Using the midpoint avoids singularities along the wire.
    private readonly record struct Leg(double X,double Z,double Dx,double Dz,double Half,double CurrentPhase)
    {
        private static double Sinc(double x)=>Math.Abs(x)<1e-8?1:Math.Sin(x)/x;
        public Complex Field(double u,double v)
        {
            double dot=u*Dx+v*Dz;
            double plus=Sinc((dot+1)*Half),minus=Sinc((dot-1)*Half);
            var current=new Complex(Math.Sin(CurrentPhase)*(plus+minus),Math.Cos(CurrentPhase)*(plus-minus));
            return current*Complex.FromPolarCoordinates(Half/2,u*X+v*Z);
        }
    }

    private Leg[] Legs(double k)
    {
        double length=WireLength*k;
        double high=HeightMetres*k,low=LowMetres*k;
        int count=Shape==WireShape.InvertedV?2:1;
        double step=length/count;
        var legs=new Leg[count];
        double z=Shape==WireShape.SloperDown?high:low;
        for(int i=0;i<count;i++)
        {
            double next=i==0 && Shape!=WireShape.SloperDown?high:low;
            double dz=(next-z)/step,dx=Math.Sqrt(Math.Max(0,1-dz*dz));
            double mid=(i+.5)*step;
            legs[i]=new(mid*dx,(next+z)/2,dx,dz,step/2,length-mid);
            z=next;
        }
        return legs;
    }

    private static double Power(Leg[] legs,double s,double c,double azCos)
    {
        Complex x=0,z=0;
        foreach(var leg in legs)
        {
            var direct=leg.Field(c*azCos,s);
            var reflected=leg.Field(c*azCos,-s);
            x+=leg.Dx*(direct-reflected);
            z+=leg.Dz*(direct+reflected);
        }
        // Project the vector onto the two transverse polarizations.
        static double Squared(Complex a)=>a.Real*a.Real+a.Imaginary*a.Imaginary;
        return (1-azCos*azCos)*Squared(x)+Squared(c*z-s*azCos*x);
    }

    private static readonly double[] Azimuths=Enumerable.Range(0,96)
        .Select(i=>Math.Cos((i+.5)*Math.PI/96)).ToArray();

    private double[] ShapedGain(int mhz)
    {
        var legs=Legs(2*Math.PI*mhz/299.792458);
        double? along=DirectionCosine();
        var power=new double[91];
        double integral=0;
        for(int e=0;e<=90;e++)
        {
            var (s,c)=Math.SinCos(e*Math.PI/180);
            double average=0;
            foreach(double az in Azimuths)average+=Power(legs,s,c,az);
            average/=Azimuths.Length;
            integral+=average*c*(e==0 || e==90?.5:1);
            power[e]=along is double a?Power(legs,s,c,a):average;
        }
        return Normalize(power,integral);
    }

    private double? DirectionCosine()=>WireDegrees is int wire && SourceDegrees is double source
        ? Math.Cos((source-wire)*Math.PI/180):null;
}
