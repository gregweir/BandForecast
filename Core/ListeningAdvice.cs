namespace BandForecast.Core;

public enum ListeningCue { FirstHeard, AlternativeHeard, OtherHeard, NoReports }

public sealed record ListeningAdvice(ListeningCue Cue,int Metres,string Title,string Tip)
{
    public string Sources {get;init;}="";
    public bool ModeMatched {get;init;}

    // Compare at band level only. Reception reports never modify the model or ranking.
    public static ListeningAdvice? Compare(ExperimentalPlan? plan,int selected,DateTimeOffset now,
        IReadOnlyList<BandActivity> matches,bool available,string mode)
    {
        if(!available || plan==null || selected!=0)return null;
        var hour=plan.Hours[0];
        if(now<hour.Local || now-hour.Local>=TimeSpan.FromHours(1))return null;
        var first=Array.IndexOf(hour.Values,Outlook.First);
        if(first<0)return null;
        var bands=ExperimentalPlan.Bands;
        int top=bands[first].Metres;
        var levels=plan.Readings[0].SnrDb;
        double Level(int index)=>levels[ExperimentalPlan.Column(index)];
        mode=Listening.Canonical(mode);
        string Caution(BandActivity report)=>mode switch
        {
            "SSB voice"=>"Voice may still be hard to hear.",
            "FT8" when report.Ft8!=null=>"Allow several FT8 cycles.",
            _=>$"Listen for {mode}. Reports can be for other modes."
        };

        // Prefer the first choice, then another forecast pick before a weaker band.
        var ranked=Enumerable.Range(0,bands.Length)
            .OrderByDescending(i=>i==first).ThenByDescending(Level);
        foreach(int i in ranked)
        {
            var band=bands[i];
            int m=band.Metres;
            var report=matches.FirstOrDefault(x=>x.Metres==m);
            if(report==null)continue;
            string heard=$"{m} m heard via {report.Sources}";
            if(i==first || Level(i)==Level(first))
            {
                string tip=Level(i)<ExperimentalPlan.ReferenceDb
                    ?$"Try {m} m first. The forecast still looks weak.":$"Start on {m} m.";
                return new(ListeningCue.FirstHeard,m,$"Band match  •  {heard}",$"{tip} {Caution(report)}")
                    {Sources=report.Sources,ModeMatched=report.MatchesMode(mode)};
            }
            string dial=band.Dial(mode);
            string tune=dial.Length==0?$"try {m} m":$"try {m} m at {dial.Replace(" "," MHz ")}";
            bool possible=hour.Values[i]==Outlook.Possible;
            string title=possible?$"Another forecast pick  •  {heard}":$"Another option  •  {heard}";
            string note=mode=="FT8" && report.Ft8!=null?"Allow several FT8 cycles.":
                mode=="SSB voice"?"Voice may be harder to hear.":"Reports can be for other modes.";
            return new(possible?ListeningCue.AlternativeHeard:ListeningCue.OtherHeard,m,title,
                $"The forecast favours {top} m. If it’s quiet, {tune} for {mode}. {note}")
                {Sources=report.Sources,ModeMatched=report.MatchesMode(mode)};
        }
        if(matches.Count!=0)
        {
            var other=matches[0];
            return new(ListeningCue.OtherHeard,other.Metres,$"{other.Metres} m heard outside the forecast",
                $"Start on {top} m. If quiet, check Modes & help for listening options on {other.Metres} m.");
        }
        return new(ListeningCue.NoReports,top,"No matching reports yet",
            $"Listen on {top} m for a few minutes. The band may still be open. If quiet, check the 24-hour planner.");
    }
}
