namespace BandForecast.Core;

public sealed record Station
{
    public string Callsign { get; init; } = "";
    public string Grid { get; init; } = "FN84tl";
    public string Country { get; init; } = "Unconfirmed";
    public string Qualification { get; init; } = "Listen only";
    public string Mode { get; init; } = "SSB voice";
    public string Antenna { get; init; } = "Isotropic";
    public int AntennaHeight { get; init; } = 10;
    public bool HeightInFeet { get; init; }
    public int EfHwBand { get; init; } = 40;
    public WireShape EfHwShape { get; init; }
    public int EfHwLow { get; init; } = 3;
    public int? EfHwDegrees { get; init; }
    public int? DipoleAxis {get;init;}
    public int? BeamHeading {get;init;}
    public int? LoopAxis {get;init;}
    public ReceivePattern Pattern()
    {
        double unit=HeightInFeet?.3048:1;
        var rx=new ReceivePattern(Antenna,AntennaHeight*unit,EfHwBand);
        if(!rx.Active || rx.Vertical)return rx;
        if(!rx.EndFed)
        {
            int? axis=rx.Beam?BeamHeading:rx.Loop?LoopAxis:DipoleAxis;
            return rx with {WireDegrees=axis,SourceDegrees=axis.HasValue || rx.Beam?
                Point.Grid(Grid).To(Target().Site).Bearing:null};
        }
        return rx with
        {
            Shape=EfHwShape,LowMetres=EfHwShape==WireShape.Horizontal?3:EfHwLow*unit,
            WireDegrees=EfHwDegrees,
            SourceDegrees=EfHwDegrees.HasValue?Point.Grid(Grid).To(Target().Site).Bearing:null
        };
    }
    public int Watts { get; init; } = 100;
    public string Zone { get; init; } = "America/Halifax";
    public int DistanceKm { get; init; } = 1500;
    public string Destination { get; init; } = "DX";
    public string CustomGrid { get; init; } = "IO91wm";
    public string CustomName { get; init; } = "London";
    public static readonly string[] Antennas = ["Isotropic","Dipole","Inverted V","Off-centre fed dipole",
        "EFHW","End-fed random wire","Vertical","Ground plane","Magnetic loop","Full-wave loop",
        "Beam","Yagi","Hexbeam","Whip","Other"];
    public static readonly string[] Options = ["Nearby", "Regional", "DX", "Custom"];
    public static readonly string[] Countries = ["Unconfirmed", "Canada", "United States",
        ..TownLookup.Countries.Values.Except(["Canada","United States"]).Order(StringComparer.Ordinal), "Other"];
    public static string[] Classes(string country) => country switch
    {
        "Canada" => ["Listen only", "Basic", "Basic with Honours", "Basic + 5 wpm", "Basic + Advanced", "Basic before Apr 2002"],
        "United States" => ["Listen only", "Novice", "Technician", "General", "Advanced", "Amateur Extra"],
        _ => ["Listen only"]
    };
    public (string Name, Point Site) Target()
    {
        var home = Point.Grid(Grid);
        return Destination switch
        {
            "Nearby" => ("Nearby • east", home.Offset(Math.Min(DistanceKm, 80), 90)),
            "Regional" => ("Regional • west", home.Offset(DistanceKm, 270)),
            "Custom" => (CustomName, Point.Grid(CustomGrid)),
            _ => ("London, UK", new(51.51, -0.13))
        };
    }
}

public readonly record struct Point(double Lat, double Lon)
{
    private const double Rad = Math.PI / 180;
    public static Point Grid(string locator)
    {
        var s = locator.Trim().ToUpperInvariant();
        if (s.Length is not (4 or 6) || s[0] is < 'A' or > 'R' || s[1] is < 'A' or > 'R'
            || !char.IsAsciiDigit(s[2]) || !char.IsAsciiDigit(s[3])
            || s.Skip(4).Any(c => c is < 'A' or > 'X'))
            throw new FormatException("Enter a 4 or 6 character grid, for example FN84 or FN84tl.");
        double x = s.Length == 4 ? .5 : (s[4] - 'A' + .5) / 24;
        double y = s.Length == 4 ? .5 : (s[5] - 'A' + .5) / 24;
        return new(-90 + 10*(s[1]-'A') + (s[3]-'0') + y,
                   -180 + 20*(s[0]-'A') + 2*(s[2]-'0'+x));
    }

    public Point Offset(double km, double heading)
    {
        double a = Lat*Rad, b = heading*Rad, d = km/6371;
        double lat = Math.Asin(Math.Sin(a)*Math.Cos(d)+Math.Cos(a)*Math.Sin(d)*Math.Cos(b));
        double shift = Math.Atan2(Math.Sin(b)*Math.Sin(d)*Math.Cos(a), Math.Cos(d)-Math.Sin(a)*Math.Sin(lat));
        return new(lat/Rad, (Lon+shift/Rad+540)%360-180);
    }

    public (double Km, double? Bearing) To(Point other)
    {
        double a = Lat*Rad, b = other.Lat*Rad, d = (other.Lon-Lon)*Rad;
        double x = Math.Cos(a)*Math.Sin(b)-Math.Sin(a)*Math.Cos(b)*Math.Cos(d);
        double y = Math.Sin(d)*Math.Cos(b);
        double h = Math.Sqrt(x*x+y*y);
        var km = 6371*Math.Atan2(h, Math.Sin(a)*Math.Sin(b)+Math.Cos(a)*Math.Cos(b)*Math.Cos(d));
        return (km, h < 1e-10 ? null : (Math.Atan2(y,x)/Rad+360)%360);
    }
    public static string Direction(double? bearing) => bearing is double b
        ? new[]{"N","NE","E","SE","S","SW","W","NW"}[(int)((b+22.5)/45)%8] + $"  {Math.Round(b)%360:0}° true"
        : "No unique bearing";
}

public static class CountryHint
{
    // Each two-degree by one-degree block stores either a uniform result or 24x24 subsquares.
    private static readonly Lazy<(byte[] Map,int[] Blocks)> Data=new(Load);
    private static (byte[],int[]) Load()
    {
        using var source=typeof(CountryHint).Assembly.GetManifestResourceStream("BandForecast.GridHints")!;
        using var zip=new System.IO.Compression.GZipStream(source,System.IO.Compression.CompressionMode.Decompress);
        using var buffer=new MemoryStream();
        zip.CopyTo(buffer);
        var map=buffer.ToArray();
        var blocks=new int[180*180];
        if(!map.AsSpan().StartsWith("BF01"u8))throw new InvalidDataException("Unknown grid hint format");
        int offset=4;
        for(int i=0;i<blocks.Length;i++)
        {
            blocks[i]=offset;
            offset+=map[offset]>=128?577:1;
        }
        if(offset!=map.Length)throw new InvalidDataException("Unexpected grid hint length");
        return (map,blocks);
    }

    public static string For(string grid)
    {
        var s=grid.Trim().ToUpperInvariant();
        try { Point.Grid(s); }
        catch(FormatException) { return "Enter a valid grid to check the country."; }
        var (map,blocks)=Data.Value;
        int x=(s[0]-'A')*10+s[2]-'0',y=(s[1]-'A')*10+s[3]-'0';
        int block=blocks[180*y+x];
        var code=map[block];
        if(s.Length==6 && code>=128)code=map[block+1+24*(s[5]-'A')+s[4]-'A'];
        return (code&127) switch
        {
            1=>"Likely Canada • confirm below.",
            2=>"Likely United States • confirm below.",
            3=>"Border cell • Canada / US. Choose your operating country.",
            4=>"Near a coast or boundary. Choose your country or enter a more precise grid.",
            _=>"No country suggestion for this grid. Choose manually."
        };
    }
}
