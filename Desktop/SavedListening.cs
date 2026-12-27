using Avalonia.Controls;
using Avalonia.Threading;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private Station? savedListening;
    private bool returningFromPopup;
    private IDisposable? savedDelay;

    private void QueueSavedListening(Station before,Station after,bool activating=false)
    {
        CancelSavedListening();
        returningFromPopup=activating;
        if(!automatedRun && OperatingSystem.IsWindows() && (IsActive || activating) && store.Warning==null &&
            ListeningChanged(before,after))savedListening=after;
    }

    private static bool ListeningChanged(Station before,Station after)=>
        before.Destination!=after.Destination || before.Mode!=after.Mode ||
        !string.Equals(before.Grid,after.Grid,StringComparison.OrdinalIgnoreCase) ||
        before.Target()!=after.Target();

    private void CancelSavedListening()
    {
        focusPlannerSummary=false;
        openingPlanner=false;
        savedListening=null;
        savedDelay?.Dispose();
        savedDelay=null;
    }

    private string SavedListeningMessage()
    {
        var destination=Station.Target().Name.Replace(" • ",", ");
        if(Station.Destination=="Custom")
        {
            var grid=string.Join(" ",Station.CustomGrid.ToUpperInvariant().ToCharArray());
            if(destination.Equals(Station.CustomGrid,StringComparison.OrdinalIgnoreCase))destination=grid;
            else if(prefs.Favourites?.Any(f=>f.Kind=="Custom" &&
                string.Equals(f.Name,Station.CustomName,StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(f.Grid,Station.CustomGrid,StringComparison.OrdinalIgnoreCase))==true)
                destination+=", grid "+grid;
        }
        var source=prefs.Experimental?"Experimental prediction":"Practice sample";
        if(alertTune is {} pick && (band==null || prefs.Experimental && plan==null))
        {
            var example=Listening.ExampleDial(pick.Metres,pick.Mode);
            var setting=example.Length==0?"No listening frequency suggested":
                $"Listening example. {SpokenDial(example)}";
            return $"{destination}. {source} unavailable. {setting}.";
        }
        if(listeningDial?.Text is not {Length:>0} dial)
            return $"{destination}. {source} unavailable. No listening frequency suggested.";
        return $"{destination}. {source}. Try {SpokenDial(dial)}.";
    }

    private string SpokenDial(string dial)=>SpokenDial(dial,PlannerMode);

    private static string SpokenBandDial(Band? choice,string mode)
    {
        var dial=choice?.Dial(mode);
        return string.IsNullOrEmpty(dial)?"No listening frequency suggested":SpokenDial(dial.Replace(" "," MHz "),mode);
    }

    private static string SpokenDial(string dial,string mode)
    {
        var label=mode switch {"FT8"=>"F T 8","FT4"=>"F T 4","WSPR"=>"Whisper",_=>mode};
        var frequency=dial.Replace("MHz","megahertz");
        return mode=="CW"?frequency.Replace(" CW",", Morse code"):$"{frequency}, {label}";
    }

    // Route changes can render a busy panel before the real dial.
    // Never move focus or replay a route update on return from another app.
    private void AnnounceSavedListening()
    {
        if(savedListening==null)return;
        if(routeChooser==null || savedListening!=Station || focusFirstDial)
        {
            CancelSavedListening();
            return;
        }
        if(calculation!=null || savedDelay!=null)return;
        savedDelay=DispatcherTimer.RunOnce(()=>{
            var expected=savedListening;
            CancelSavedListening();
            if(expected!=Station || !IsActive || routeChooser==null || calculation!=null ||
                selected!=0 || FocusManager?.GetFocusedElement() is not (null or Window))return;
            // Narrator can miss UIA notifications when the focused popup closes.
            // Restore keyboard focus to the dial once, with a short first reading.
            if(returningFromPopup && listeningDial is {} dial)
            {
                var detail=Avalonia.Automation.AutomationProperties.GetName(dial);
                Avalonia.Automation.AutomationProperties.SetName(dial,SavedListeningMessage());
                if(dial.Focus(Avalonia.Input.NavigationMethod.Tab))
                {
                    dial.LostFocus+=(_,_)=>Avalonia.Automation.AutomationProperties.SetName(dial,detail);
                    dial.BringIntoView();
                    return;
                }
                Avalonia.Automation.AutomationProperties.SetName(dial,detail);
            }
            WindowsAnnouncements.Send(this,SavedListeningMessage(),"BandForecast.Route");
        },TimeSpan.FromMilliseconds(450));
    }
}
