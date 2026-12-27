namespace BandForecast.Core;

// Experimental, lossless elevation patterns. See Antennas.md for scope and derivation.
public sealed partial record ReceivePattern(string Kind="Isotropic",double HeightMetres=10,int Fundamental=40)
{
    public static readonly int[] WireBands=[80,40,20];
    public bool EndFed=>Kind=="EFHW";
    public bool Vertical=>Kind is "Vertical" or "Ground plane" or "Whip";
    public bool Beam=>Kind is "Beam" or "Yagi" or "Hexbeam";
    public bool Dipole=>Kind is "Dipole" or "Inverted V" or "Off-centre fed dipole";
    public bool Loop=>Kind=="Magnetic loop";
    public bool Active=>Vertical || Beam || EndFed || Dipole || Loop;
    public double? Heading=>Vertical?null:WireDegrees ?? (Beam?SourceDegrees:null);
    public string AxisNote=>WireDegrees.HasValue?"The forecast uses your selected direction.":"Unknown direction. The forecast averages directions.";
    public string Summary=>Describe(false);
    public string Describe(bool feet)=>EndFed?WireSummary(feet):Active
        ? $"{Kind} • {(feet?$"{HeightMetres/.3048:0} ft":$"{HeightMetres:0.#} m")} high • estimate"
        : Kind=="Isotropic"?"Ideal antenna • all directions":$"{Kind} • using ideal antenna";
    public string Assumption => Kind switch
    {
        "EFHW"=>$"We estimate wire length from the {Fundamental} m design. {DirectionNote} Signals may be weaker on bands your wire wasn’t built for.",
        "Dipole"=>"A level half-wave wire tuned for each band. "+AxisNote,
        "Inverted V" or "Off-centre fed dipole"=>"Approximated by a level half-wave dipole at average wire height. Bend and feed position are ignored. "+AxisNote,
        "Magnetic loop"=>"Small upright loop. Tuning and losses can weaken signals. "+AxisNote,
        "Isotropic"=>"An ideal antenna hears equally from every direction. Height has no effect.",
        _ when Vertical=>"A short upright element at its centre height. Actual length, ground radials and losses are ignored.",
        _ when Beam=>"Generic beam. "+(WireDegrees==null?"Assumes you aim at each destination.":"The model reduces sensitivity away from your heading.")+" No extra array gain is assumed.",
        _=>"No tested pattern for this choice. The experiment uses an ideal all-direction antenna and ignores height."
    };

    private decimal FundamentalMHz=>Fundamental switch{80=>3.5m,40=>7m,_=>14m};
    public bool NearHarmonic(decimal mhz)
    {
        decimal multiple=mhz/FundamentalMHz;
        return Math.Abs(multiple-Math.Round(multiple))<=.2m;
    }

    public void Validate()
    {
        if(!Station.Antennas.Contains(Kind) || !WireBands.Contains(Fundamental) ||
           !double.IsFinite(HeightMetres) || HeightMetres is <1 or >60)
            throw new ArgumentException("Choose an antenna, a valid lowest band and a height of 1–60 m.");
        if(Active)ValidateWire();
    }

    // Angular power from integrating sinusoidal current from the open tip to the feed.
    // u is the direction cosine along the wire. kL is its electrical length in radians.
    private static double Wire(double u,double kL)
    {
        if(Math.Abs(u)>=1)return 0;
        double a=Math.Cos(kL*u)-Math.Cos(kL), b=Math.Sin(kL*u)-u*Math.Sin(kL);
        return (a*a+b*b)/(1-u*u);
    }

    public double[] GainDb(int mhz)
    {
        Validate();
        if(mhz is <1 or >30)throw new ArgumentOutOfRangeException(nameof(mhz));
        if(Raised)return ShapedGain(mhz);
        var direction=DirectionCosine();
        var power=new double[91];
        if(!Active)return power;
        double kh=2*Math.PI*HeightMetres*mhz/299.792458;
        double kL=EndFed?Math.PI*mhz/(double)FundamentalMHz:Math.PI;
        double integral=0;
        for(int e=0;e<=90;e++)
        {
            double angle=e*Math.PI/180, s=Math.Sin(angle), c=Math.Cos(angle);
            bool loop=Kind=="Magnetic loop";
            // A perfectly conducting plane gives opposite horizontal electric images.
            double image=Vertical || loop ? Math.Cos(kh*s) : Math.Sin(kh*s);
            double element=0;
            if(Vertical)element=c*c;
            else if(loop)element=(1+s*s)/2;
            else
            {
                // Midpoints over a quadrant, exploiting the wire's power symmetry.
                const int samples=48;
                for(int i=0;i<samples;i++)
                    element+=Wire(c*Math.Cos((i+.5)*Math.PI/(2*samples)),kL)/samples;
            }
            power[e]=element*image*image;
            integral+=power[e]*c*(e==0 || e==90?.5:1);
            if(Beam)power[e]=Wire(0,kL)*image*image;
            if(direction is double az && !Vertical)
                power[e]=ElementPower(c,az,kL)*image*image;
        }
        return Normalize(power,integral);
    }

    private static double[] Normalize(double[] power,double integral)
    {
        // Normalize over the sphere, with zero power below the ideal plane.
        double mean=integral*Math.PI/360;
        return power.Select(p=>10*Math.Log10(Math.Max(.001,p/mean))).ToArray();
    }
}
