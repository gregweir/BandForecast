namespace BandForecast.Core;

// Plan view only. Distances to the two ends of the wire axis are equivalent
// for describing the geometry, but the actual forecast keeps the feed direction.
public readonly record struct WireView(int? Wire,double? Destination)
{
    public double? Angle => Wire is int w && Destination is double d
        ? Math.Abs(Math.IEEERemainder(d-w,180)):null;

    public string Explain(WireShape shape)
    {
        if(Destination is null)return "No unique direction to this location. Choose a different destination.";
        if(Angle is not double a)return "Set the wire direction in Settings to compare. Otherwise the model averages directions.";
        string alignment=a switch
        {
            <=22.5=>"Almost along the wire.",
            >=67.5=>"Across the wire.",
            _=>"At an angle to the wire."
        };
        var effect=shape switch
        {
            WireShape.InvertedV=>"The two legs can pick up signals from different angles. The band matters too.",
            WireShape.SloperUp or WireShape.SloperDown=>"The slope can shift the best listening direction from one band to another.",
            _=>"On its lowest band, a level wire often hears better from the side."
        };
        return $"{alignment} {effect}";
    }
}
