using System.Globalization;

namespace BandForecast.Core;

public enum Emission { Voice, Morse, Data }

public readonly record struct Segment(int LowHz,int HighHz)
{
    public string MHz => FormattableString.Invariant($"{LowHz/1e6:0.000#}–{HighHz/1e6:0.000#}");
}

public sealed record Spectrum(IReadOnlyList<Segment> Ranges, IReadOnlyList<int> CentresHz)
{
    public static readonly Spectrum None=new([],[]);
    public bool Empty => Ranges.Count==0 && CentresHz.Count==0;
    public string MHz => string.Join(" • ",Ranges.Select(r=>(r.LowHz,r.MHz))
        .Concat(CentresHz.Select(h=>(h,(h/1e6).ToString("0.000",CultureInfo.InvariantCulture))))
        .OrderBy(x=>x.Item1).Select(x=>x.Item2));
}

// ISED RBR-4 Schedule I and FCC Part 97, domestic stations only. See BandRules.md.
// Intervals describe occupied-spectrum boundaries. No dial or point authorization.
public static class Privileges
{
    public const string Revision="2026-12-21";
    public static IReadOnlyList<int> Bands {get;}=Array.AsReadOnly<int>([160,80,60,40,30,20,17,15,12,10,6]);
    private static Spectrum Span(int lo,int hi)=>new([new(lo*1000,hi*1000)],[]);
    public static Spectrum Allocation(int metres)=>metres switch
    {
        160=>Span(1800,2000), 80=>Span(3500,4000),
        60=>new([new(5351500,5366500)],[5332000,5348000,5373000,5405000]),
        40=>Span(7000,7300), 30=>Span(10100,10150), 20=>Span(14000,14350),
        17=>Span(18068,18168), 15=>Span(21000,21450), 12=>Span(24890,24990),
        10=>Span(28000,29700), 6=>Span(50000,54000), _=>Spectrum.None
    };

    public static Spectrum For(Station station,int metres,Emission mode,bool usRegion2=false,bool extra40PhoneArea=false)
    {
        var q=station.Qualification;
        var band=Allocation(metres);
        if(band.Empty || !Enum.IsDefined(mode) || q=="Listen only" ||
           !Station.Classes(station.Country).Contains(q))return Spectrum.None;
        if(station.Country=="Canada")
        {
            if(q=="Basic" && metres!=6)return Spectrum.None;
            // 1 kHz excludes conventional SSB voice.
            return metres==30 && mode==Emission.Voice ? Spectrum.None : band;
        }
        if(station.Country!="United States" || !usRegion2)return Spectrum.None;
        if(metres==6)return q=="Novice"?Spectrum.None:mode==Emission.Morse?band:Span(50100,54000);
        if(q is "Novice" or "Technician")
        {
            if(metres==10)return mode switch
            {
                Emission.Morse=>Span(28000,28500), Emission.Voice=>Span(28300,28500),
                _=>Span(28000,28300)
            };
            if(mode!=Emission.Morse)return Spectrum.None;
            return metres switch
            {
                80=>Span(3525,3600),40=>Span(7025,7125),15=>Span(21025,21200),_=>Spectrum.None
            };
        }
        if(metres is 160 or 60)return band;
        if(metres==30)return mode==Emission.Voice?Spectrum.None:band;

        if(metres==40 && mode==Emission.Voice && extra40PhoneArea)
            return new([new(7075000,7100000),new(q=="General"?7175000:7125000,7300000)],[]);

        // Data starts, data ends, and first phone frequencies in kHz.
        bool general=q=="General",extra=q=="Amateur Extra";
        var (lo,split,phone)=metres switch
        {
            80=>(extra?3500:3525,3600,extra?3600:general?3800:3700),
            40=>(extra?7000:7025,7125,general?7175:7125),
            20=>(extra?14000:14025,14150,extra?14150:general?14225:14175),
            17=>(18068,18110,18110),
            15=>(extra?21000:21025,21200,extra?21200:general?21275:21225),
            12=>(24890,24930,24930),
            10=>(28000,28300,28300),
            _=>throw new InvalidOperationException()
        };
        var high=band.Ranges.Single().HighHz/1000;
        return mode switch
        {
            Emission.Voice=>Span(phone,high),
            Emission.Data=>Span(lo,split),
            _ when split==phone=>Span(lo,high),
            _=>new([new(lo*1000,split*1000),new(phone*1000,high*1000)],[])
        };
    }
}
