namespace BandForecast.Core;

public enum AlertOutcome { Shown, Dismissed, TimedOut, Opened }

// A local snapshot of the decision at notification time. No feed payload or callsign.
public sealed record AlertEntry(DateTimeOffset When,int Metres,string Destination,string Sources,
    bool First,bool Weak,AlertOutcome Outcome=AlertOutcome.Shown,int[]? ReminderBands=null,
    ReturnWatch? Watch=null,ReturnNotice? Returned=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ReceptionRoute? FavouriteRoute=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ListeningMode=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? ModeMatched=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    SavedDestination? OriginalReturn=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ReturnNotice? AnyModeAtReturn=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? AlternativeMetres=null)
{
    public string FavouriteModeSummary()=>ModeMatched is bool matched && ListeningMode is {} mode && Listening.Modes.Contains(mode)
        ? BandActivity.ModeSummary(mode,matched) : "Mode match not recorded";

    public const int Limit=30;

    public bool CanWatch()=>ReminderBands!=null || OriginalReturn!=null;

    public static string DestinationLabel(Station station)
    {
        var name=station.Target().Name;
        return string.IsNullOrWhiteSpace(name)?"Custom destination":name;
    }

    public bool SameLabel(Station station)=>FavouriteRoute!=null?FavouriteRoute==ReceptionRoute.For(station):
        string.Equals(Destination.Trim(),DestinationLabel(station).Trim(),
        StringComparison.OrdinalIgnoreCase);

    public static AlertEntry Capture(DateTimeOffset now,Station station,ExperimentalPlan plan,ListeningAdvice advice)
    {
        if(advice.Cue is not (ListeningCue.FirstHeard or ListeningCue.AlternativeHeard))
            throw new ArgumentException("Only matching alerts can be recorded.");
        var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(station.Zone));
        var name=DestinationLabel(station);
        return new(local,advice.Metres,name,advice.Sources,advice.Cue==ListeningCue.FirstHeard,
            plan.Readings[0].SnrDb.Max()<ExperimentalPlan.ReferenceDb);
    }

    public static AlertEntry Suggestion(DateTimeOffset local,RetryReminder[] due,BandActivity other)=>
        new(local,other.Metres,due[0].Destination,other.Sources,false,false,
            ReminderBands:due.Select(d=>d.Metres).ToArray());

    public static AlertEntry BandReturn(DateTimeOffset now,Station station,int metres,string mode,int? alternativeMetres=null)
    {
        var local=TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(station.Zone));
        return new(local,metres,DestinationLabel(station),mode=="CW"?"RBN":"FT8",false,false,
            ListeningMode:mode,OriginalReturn:SavedDestination.From(station),AlternativeMetres:alternativeMetres);
    }

    public bool ValidHistoryItem()
    {
        static bool ModelBand(int metres)=>ExperimentalPlan.Bands.Any(b=>b.Metres==metres);
        if(AlternativeMetres is int other && (OriginalReturn==null || other==Metres || !Privileges.Bands.Contains(other)))return false;
        if(OriginalReturn is {} saved)
            return !string.IsNullOrWhiteSpace(Destination) && Enum.IsDefined(Outcome) &&
                ReminderBands==null && FavouriteRoute==null &&
                (Watch==null || Watch.Route==saved.Route && Watch.RequiredMode is (null or "CW" or "FT8")) &&
                saved.Route!=null && Station.Options.Contains(saved.DestinationMode) &&
                (ListeningMode,Sources) is ("CW","RBN") or ("FT8","FT8") &&
                Privileges.Bands.Contains(Metres);
        return Destination!=null && Sources is "FT8" or "RBN" or "FT8 + RBN" && Enum.IsDefined(Outcome) &&
            (ReminderBands==null?ModelBand(Metres):
                ReminderBands.Length>0 && ReminderBands.Length<=ExperimentalPlan.Bands.Length &&
                ReminderBands.All(ModelBand) && !ReminderBands.Contains(Metres) && Privileges.Bands.Contains(Metres));
    }

    public AlertEntry[] Prepend(AlertEntry[]? previous)=>
        [this,..(previous??[]).Take(Limit-1)];

    public string Reason()=>OriginalReturn!=null
        ? (AlternativeMetres is int other?$"While you tried {other} m, nearby":"Nearby")+
          $" receivers heard {ListeningMode} from {Destination} via {(Sources=="RBN"?"RBN":"PSK Reporter")}."
        : ReminderBands!=null
        ? $"In the previous 15 minutes, nearby receivers reported {Metres} m from {Destination} via {Sources}. "+
          $"No reports matched {string.Join(", ",ReminderBands.Select(m=>$"{m} m"))} on that route."
        : First
        ? Weak?"The forecast ranked this band first, even though signals looked weak."
              :"The forecast ranked this band first."
        :"The forecast suggested this band as another place to listen.";
}
