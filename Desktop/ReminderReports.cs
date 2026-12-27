using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private TextBlock ReminderDial(int metres,string selectedMode,bool grouped)=>
        ListeningDial(metres,selectedMode,grouped?$"{metres} m":"Listen");

    private TextBlock FavouriteDial(AlertEntry entry,bool history)
    {
        var saved=entry.ListeningMode is {} mode && Listening.Modes.Contains(mode);
        return ListeningDial(entry.Metres,saved?entry.ListeningMode!:Station.Mode,
            !history?"Listen":saved?"Suggested then":"Using your current mode",history?14:16);
    }

    private TextBlock ListeningDial(int metres,string selectedMode,string label,int size=16,bool reading=false)
    {
        var mode=Listening.Canonical(selectedMode);
        var dial=Listening.ExampleDial(metres,mode);
        if(dial.Length==0)return Text($"{label}  •  No {mode} example. See Modes & help.",14,Muted,reading:reading);
        // The CW dial already includes the receiver mode.
        var tuning=mode=="CW"?dial:$"{mode}  •  {dial}";
        return Hint(Text($"{label}  •  {tuning}",size,Accent,true,reading),Listening.TuningTip(mode,dial));
    }

    private TextBlock ReportMode(BandActivity report,string mode)
    {
        var matched=report.MatchesMode(mode);
        return Hint(Text(BandActivity.ModeSummary(mode,matched),14,matched?Accent:Ink,true),
            matched?"A nearby receiver heard this mode on the band. The exact frequency may differ.":
            "These reports can confirm FT8 or CW. You may still hear your selected mode.");
    }

    private BandActivity? DrawReminderEvidence(StackPanel panel,RetryReminder[] due,DateTimeOffset now,string mode)
    {
        var evidence=ReminderEvidence.Read(due,now,prefs.Ft8,ft8?.Current,prefs.Rbn,snapshot);
        var lines=panel.Children;
        lines.Clear();
        lines.Add(Text("SAVED ROUTE   /   LAST 15 MIN",12,Accent,true));
        if(evidence.State!=ReportState.Available)
        {
            lines.Add(Text(evidence.State switch
            {
                ReportState.Disabled=>"Live reports are off.",
                ReportState.MissingRoute=>"This older reminder has no saved route to check.",
                _=>"Recent reports are unavailable."
            },15,Ink,true));
            lines.Add(Text("This time came from your saved forecast. Try listening for a few minutes.",13,Muted));
        }
        else
        {
            foreach(var item in due)
            {
                var match=evidence.Matches.FirstOrDefault(m=>m.Metres==item.Metres);
                lines.Add(Text(match==null?$"No matching reports for {item.Metres} m yet":
                    $"Reports support {item.Metres} m  •  {match.Sources}",
                    15,match==null?Ink:Accent,true));
                if(match!=null)lines.Add(ReportMode(match,mode));
            }
            if(evidence.Alternative is {} other)
            {
                lines.Add(Text($"If quiet, try {other.Metres} m",16,Dark?Paint("FFD496"):Paint("854807"),true));
                lines.Add(Text($"Nearby receivers reported {other.Metres} m via {other.Sources}.",13,Ink));
                lines.Add(ReportMode(other,mode));
                lines.Add(ListeningDial(other.Metres,mode,"Listen",14));
            }
            else
            {
                lines.Add(Text(evidence.Matches.Length>0?
                    "Nearby receivers heard signals from that area. Your reception may differ.":
                    "You may still hear signals. Try listening for a few minutes.",13,Muted));
            }
            var sources=new List<string>();
            if(prefs.Ft8)sources.Add(evidence.Ft8Available?"PSK Reporter in your grid area":"FT8 unavailable");
            if(prefs.Rbn)sources.Add(evidence.RbnAvailable?"RBN groups via HamQTH.com":"RBN unavailable");
            lines.Add(Text(string.Join("  •  ",sources),12,Muted));
        }
        if(due.Any(d=>d.Weak))
            lines.Add(Text("The saved prediction suggested weak signals on "+
                string.Join(", ",due.Where(d=>d.Weak).Select(d=>$"{d.Metres} m"))+".",13,Ink));
        return evidence.Alternative;
    }
}
