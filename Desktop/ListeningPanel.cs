using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Layout;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool showTools;
    private TextBlock? listeningDial;
    private TextBlock? plannerSummary;
    private bool focusPlannerSummary;
    private bool focusFirstDial;
    // A bare offset such as "-04:00" sounds like another time in NVDA.
    internal static string SpokenTime(DateTimeOffset time,TimeZoneInfo zone,bool includeOffset=false)
    {
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        var label=time.ToString("dddd h:mm tt",culture);
        if(OperatingSystem.IsLinux())
        {
            // Orca can read the punctuation in numeric clocks as "colon".
            var clock=(time.Hour,time.Minute) switch
            {
                (0,0)=>"midnight",
                (12,0)=>"noon",
                (_,0)=>time.ToString("h tt",culture),
                (_,<10)=>time.ToString("h 'oh' m tt",culture),
                _=>time.ToString("h mm tt",culture)
            };
            label=time.ToString("dddd ",culture)+clock;
        }
        if(!includeOffset && !zone.IsAmbiguousTime(time))return label;
        var offset=time.Offset.Duration();
        return label+$", UTC {(time.Offset<TimeSpan.Zero?"minus":"plus")} {offset.Hours} hours"+
            (offset.Minutes==0?"":$" {offset.Minutes} minutes");
    }
    // The standard TextBlock peer exposes only the printed text to Windows.
    private sealed class ReadingText : TextBlock
    {
        public Func<string>? CurrentName {get;set;}
        protected override AutomationPeer OnCreateAutomationPeer()=>new ReadingPeer(this);
        private sealed class ReadingPeer(ReadingText owner):ControlAutomationPeer(owner)
        {
            protected override string GetNameCore()=>((ReadingText)Owner).CurrentName?.Invoke()??AutomationProperties.GetName(Owner)??"";
            protected override AutomationControlType GetAutomationControlTypeCore()=>
                // These are standalone spoken summaries, not labels for input fields.
                OperatingSystem.IsLinux() && Owner.Focusable
                    ? AutomationControlType.Custom : AutomationControlType.Text;
        }
    }
    private static void ReadingStop(TextBlock line,string name)
    {
        line.Focusable=true;
        line.IsTabStop=true;
        AutomationProperties.SetName(line,name);
        line.GotFocus+=(_,_)=>line.TextDecorations=TextDecorations.Underline;
        line.LostFocus+=(_,_)=>line.TextDecorations=null;
    }
    private Control ListeningPanel(Hour hour,Band? choice,int row,bool poorMatch)
    {
        var main=Stack(5);
        var mint=Paint("99E9D2");
        var white=Brushes.White;
        var when=selected==0?"THIS HOUR":"SELECTED HOUR";
        var time=$"{hour.Local:ddd HH:mm}   •   {Station.Zone}";
        main.Children.Add(Hint(Text(prefs.LargerText?time:$"{when}   /   {time}",12,mint,true),
            $"Hour starting {hour.Local:ddd d MMM HH:mm} UTC{hour.Local:zzz} in your station time zone."));
        TextBlock BandHeading(string caption,int size)
        {
            if(!focusPlannerSummary)return Text(caption,size,white,true);
            var heading=Text(caption,size,white,true,reading:true);
            var timeLabel=SpokenTime(hour.Local,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            var source=plan==null?"Practice sample":"Experimental prediction";
            var setting=SpokenBandDial(choice,PlannerMode);
            var bandLabel=choice==null?"No band suggested":$"{choice.Metres} metres";
            var whenLabel=alertTune is {} pick?$"This hour. {pick.Label}. ":band==null?"This hour. ":"";
            var summary=$"{whenLabel}{bandLabel}. {timeLabel} station time. {setting}. {source}.";
            // A saved alert can temporarily override the listening mode in Settings.
            if(choice!=null)summary=WithPlannerEvidence(summary,choice.Metres,PlannerMode);
            ReadingStop(heading,summary);
            // A selection has a short summary. F6 and Tab still reach the full dial.
            heading.IsTabStop=false;
            plannerSummary=heading;
            return heading;
        }
        if(choice==null)
        {
            main.Children.Add(BandHeading("Nearby route",21));
            main.Children.Add(Text("This path is too short for a prediction. Use Modes & help for listening frequencies.",14,white));
        }
        else
        {
            var dial=choice.Dial(PlannerMode);
            bool first=hour.Values[row]==Outlook.First;
            var label=alertTune?.Label??(plan==null?"Practice":!first?"Selected band":selected==0?"Listen now":"Listen then");
            if(dial.Length>0)
            {
                var separator=prefs.LargerText?"  •  ":"   •   ";
                main.Children.Add(BandHeading($"{label}{separator}{choice.Metres} m{separator}{PlannerMode}",15));
                var frequency=dial.Replace(" "," MHz ");
                listeningDial=Text(frequency,28,Paint("FFDC86"),true,reading:true);
                var prediction=plan==null?"Sample only. Made-up conditions.":"Experimental prediction. Typical monthly conditions.";
                var why=hour.Values[row]==Outlook.Unrated?"No rating for this hour.":plan?.Explain(selected,row)??choice.Reason;
                var spokenMode=PlannerMode=="CW"?"Morse code":PlannerMode;
                ReadingStop(listeningDial,$"{label}. {frequency.Replace("MHz","megahertz")}. {spokenMode}, {choice.Metres} metres. "+
                    $"{prediction} From {Station.Target().Name.Replace(" • ",", ")}, {SpokenTime(hour.Local,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone))} station time. {Listening.TuningTip(PlannerMode,dial)} {SpokenNotice(why)}");
                main.Children.Add(Hint(listeningDial,Listening.Explain(PlannerMode)+" This is a receiver setting only. Press F6 to return to the frequency."));
                AutomationProperties.SetHelpText(listeningDial,"Press F6 to return to the frequency.");
                main.Children.Add(Text(Listening.TuningTip(PlannerMode,dial),13,white));
            }
            else
            {
                main.Children.Add(BandHeading($"{choice.Metres} m   •   {PlannerMode}",21));
                main.Children.Add(Text("No dial example for this choice. Open Modes & help to see other options.",14,white));
            }
            if(hour.Values[row]!=Outlook.Unrated)
            {
                main.Children.Add(Text("Why this band?",13,mint,true));
                main.Children.Add(Text(plan?.Explain(selected,row)??choice.Reason,14,white));
            }
            else main.Children.Add(Text("This band has no rating for this hour.",14,white));
            if(poorMatch)main.Children.Add(Text("Your wire may pick up less on this band.",13,mint));
        }
        main.Children.Add(Text(plan==null?"Sample only   •   Made-up listening conditions":
            "Experimental prediction   •   Typical conditions this month",12,mint,true));
        if(alertTune!=null)main.Children.Add(AlertReportLine(onBlue:true));
        var card=Card(main,Paint("153952"));
        if(prefs.LargerText)card.Padding=new Thickness(10,8);
        return card;
    }

    private Control? NextListen(IReadOnlyList<Hour> hours,Band[] bands,Func<Band,bool> poorMatch)
    {
        var later=Stack(3);
        int index;
        string timing;
        string spokenTiming;
        var zone=TimeZoneInfo.FindSystemTimeZoneById(Station.Zone);
        string? reason=null;
        if(plan?.StrongerHour(selected) is int peak)
        {
            index=peak;
            timing=$"Try again around {hours[index].Local:ddd HH:mm}";
            spokenTiming=$"Try again around {SpokenTime(hours[index].Local,zone)}";
            reason=plan.Readings[index].SnrDb.Max()<ExperimentalPlan.ReferenceDb?
                "Signals may improve but still be weak.":"Signals may be easier to hear then.";
        }
        else if(SampleForecast.Next(hours,selected) is {} next)
        {
            index=next.Index;
            var from=hours[index].Local;
            var until=TimeZoneInfo.ConvertTime(hours[next.End-1].Local.AddHours(1),zone);
            spokenTiming=$"Try from {SpokenTime(from,zone)} to {SpokenTime(until,zone)}";
            bool shift=from.Offset!=until.Offset;
            var end=until.ToString(shift?"ddd HH:mm zzz":from.Date!=until.Date?"ddd HH:mm":"HH:mm");
            timing=(plan==null?"Sample window":"Next band change")+"   •   "+from.ToString(shift?"ddd HH:mm zzz":"ddd HH:mm")+"–"+end;
        }
        else return selected>0 || plan!=null?Text(selected==23?"End of the 24-hour plan.":
            "The same band stays first for the rest of this plan.",13,Muted):null;
        var b=bands[Array.IndexOf(hours[index].Values,Outlook.First)];
        var dial=b.Dial(PlannerMode);
        var nextTime=Text(timing,14,Accent,true,reading:true);
        ReadingStop(nextTime,$"{spokenTiming} station time. {b.Metres} metres, {PlannerMode}. "+
            (dial.Length>0?dial.Replace(" "," megahertz "):"See Modes and help.")+
            $". {reason} {(plan==null?"Sample only.":"Experimental prediction.")}");
        later.Children.Add(Hint(nextTime,$"{Station.Zone}   •   UTC{hours[index].Local:zzz}"));
        AutomationProperties.SetHelpText(nextTime,Station.Zone);
        later.Children.Add(Text($"{b.Metres} m   •   {PlannerMode}   •   "+(dial.Length>0?dial.Replace(" "," MHz "):"See Modes & help"),15,Ink,true));
        if(reason!=null)later.Children.Add(Text(reason,13,Muted));
        if(poorMatch(b))later.Children.Add(Text("Your wire may pick up less on this band.",13,Muted));
        var card=Card(later);
        card.Padding=new Thickness(14,9);
        return card;
    }

    private WrapPanel Actions(params Control[] buttons)
    {
        var panel=new WrapPanel{ItemSpacing=6,LineSpacing=6};
        foreach(var item in buttons)
        {
            if(item is Button button)button.Padding=new Thickness(8,6);
            panel.Children.Add(item);
        }
        return panel;
    }

    private void AddTools(StackPanel body,int metres,DateTimeOffset time)
    {
        var tools=!HasModel?Actions(RulesButton(),WeatherButton()):Actions(RulesButton(),WeatherButton(),Hint(Btn("Compare antennas",
            ()=>_=CompareAntennas(metres,time)),"Compare two antenna setups for this band and time."));
        tools.Children.Add(AboutButton());
        tools.IsVisible=showTools;
        var toggle=Btn(showTools?"Hide tools":"More tools",()=>{});
        toggle.Click+=(_,_)=>{
            showTools=tools.IsVisible=!showTools;
            toggle.Content=showTools?"Hide tools":"More tools";
            if(showTools)tools.BringIntoView();
        };
        body.Children.Add(Pair(toggle,Text(HasModel?"Band rules, weather and antennas":"Band rules and weather",13,Muted),"Auto,*"));
        body.Children.Add(tools);
    }
}
