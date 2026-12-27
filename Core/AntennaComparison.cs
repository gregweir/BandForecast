namespace BandForecast.Core;

public sealed record Reception(double Snr,double? Gain);
public sealed record AntennaComparison(Reception A,Reception B,string Title,string Explanation)
{
    // This is a display convention, not a calibrated uncertainty interval.
    public const int CloseDb=3;
    public static async Task<AntennaComparison> Run(IMonthlyModel model,Station a,Station b,
        DateTimeOffset when,int metres,int sunspots,CancellationToken token)
    {
        int row=Array.FindIndex(ExperimentalPlan.Bands,x=>x.Metres==metres);
        if(row<0)throw new ArgumentException("Choose a band covered by the experimental model.");
        int col=ExperimentalPlan.Column(row);
        var utc=when.UtcDateTime;
        var left=MonthlyPath.Incoming(a,utc.Year,utc.Month,sunspots);
        var right=MonthlyPath.Incoming(b,utc.Year,utc.Month,sunspots);
        if((left with {Receive=right.Receive})!=right)
            throw new ArgumentException("Use the same route and remote power on both sides.");
        foreach(var p in new[]{left.Receive,right.Receive})
            if(!p.Active && p.Kind!="Isotropic")throw new ArgumentException("Choose two modelled antennas.");
        async Task<Reception> Read(MonthlyPath path)
        {
            token.ThrowIfCancellationRequested();
            var hours=await model.Evaluate(path,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(hours.Length!=24 || hours.Where((h,i)=>h.UtcHour!=i || h.SnrDb.Length!=7 ||
               h.SnrDb.Any(v=>!double.IsFinite(v))).Any())throw new InvalidDataException("Incomplete comparison.");
            var h=hours[utc.Hour];
            return new(h.SnrDb[col],h.ReceiveGainDb is {Length:7} gain?gain[col]:null);
        }
        var first=await Read(left);
        var other=left==right?first:await Read(right);
        double difference=first.Snr-other.Snr;
        bool close=Math.Abs(difference)<CloseDb;
        string winner=difference>0?"A":"B";
        bool weak=Math.Max(first.Snr,other.Snr)<ExperimentalPlan.ReferenceDb;
        string title=close?"Too close to call":weak?$"Both look weak • {winner} looks stronger":$"Try setup {winner} first";
        string why=left==right?"Both setups use the same antenna model and settings.":
            close?"The model puts the signals within 3 dB of each other. Small differences can disappear in local noise.":
            $"With setup {winner}, the signal may be easier to pick out of the noise. The model estimates a difference of about {Math.Abs(difference):0} dB.";
        if(!close)
        {
            var x=left.Receive;var y=right.Receive;
            if(first.Gain is double ga && other.Gain is double gb && (ga-gb)*difference>0)
                why+=$" {winner} picks up more of the signal at the angle the model expects.";
            if((x with {HeightMetres=y.HeightMetres})==y)
                why+=" Height changes which arrival angles the antenna favours.";
            else if(x.Kind==y.Kind && x.Heading!=y.Heading)
                why+=" Turning the antenna changes how well it hears this direction.";
            else if(x.Vertical || y.Vertical)
                why+=" A vertical hears all around, but its sensitivity still depends on the signal’s angle above the horizon.";
        }
        if(weak)
            why+=" Both are below the model’s reference level. You may hear little on either.";
        if(new[]{left.Receive,right.Receive}.Any(p=>p.EndFed && !p.NearHarmonic(MonthlyPath.Frequencies[col])))
            why+=" The end-fed wire may be a poor match on this band.";
        return new(first,other,title,why);
    }
}
