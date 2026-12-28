using Avalonia.Controls;
using Avalonia.Layout;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private sealed record Request(Station Station,long UtcHour,int Sunspots);
    private Request? requested;
    private ExperimentalPlan? plan;
    private CancellationTokenSource? calculation;
    private string? modelProblem;
    private bool showDetails;
    private bool retryModel;

    private void ChangeSource(bool experimental)
    {
        if(experimental && prefs.NeedsSetup)
        {
            historyOpen=activityOpen=confirmClear=false;
            setupOpen=true;
            RenderPage();
            return;
        }
        prefs=prefs with {Experimental=experimental};
        showDetails=false;
        ResetTime();
        Save();
        RenderPage();
    }

    private void PrepareForecast()
    {
        Request? wanted=prefs.Experimental?new(Station,start.ToUnixTimeSeconds()/3600,prefs.Sunspots):null;
        if(wanted==requested)return;
        favouriteScan?.Cancel();
        favouritePicks.Clear();
        failedPicks.Clear();
        calculation?.Cancel();
        calculation=null;
        requested=wanted;
        plan=null;
        modelProblem=null;
        if(wanted!=null)
        {
            calculation=new CancellationTokenSource();
            _=CalculateForecast(wanted,calculation);
        }
    }

    private Task<ExperimentalPlan> RunPrediction(Request request,CancellationToken token)
    {
        var engine=Model();
        return Task.Run(()=>ExperimentalPlan.Create(engine,request.Station,
            DateTimeOffset.FromUnixTimeSeconds(request.UtcHour*3600),request.Sunspots,token),token);
    }

    private static bool PredictionFailure(Exception ex)=>ex is IOException or InvalidDataException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or FormatException or System.ComponentModel.Win32Exception
        or PlatformNotSupportedException or OperationCanceledException or System.Security.Cryptography.CryptographicException
        or System.Text.Json.JsonException or OverflowException;

    private async Task CalculateForecast(Request request,CancellationTokenSource source)
    {
        using(source)
        {
            var token=source.Token;
            try
            {
                var result=await RunPrediction(request,token);
                if(!token.IsCancellationRequested)plan=result;
            }
            catch(Exception ex) when(PredictionFailure(ex))
            {
                if(token.IsCancellationRequested)return;
                retryModel=ex is not ArgumentException;
                modelProblem=!retryModel?ex.Message:installation!=null?
                    "Check your VOACAPL program and data in Settings, or choose Use sample. No prediction is shown.":
                    "The local model is missing or could not be checked. No prediction is shown.";
            }
            if(token.IsCancellationRequested)return;
            calculation=null;
            if(!editing && !rulesOpen && !guideOpen && !weatherOpen && IsVisible)
                RenderPage(keepHeader:routeChooser!=null && !historyOpen && !activityOpen);
        }
    }

    private Control ForecastSwitch()
    {
        if(prefs.NeedsSetup)
            return Pair(Text("Sample  •  Practice only",12,Muted,true),Btn(HasModel?"Set up predictions":"Finish setup",()=>ChangeSource(true),true));
        if(!HasModel && !prefs.Experimental)return Text(SampleMessage,13,Muted,true);
        var action=prefs.Experimental?"Use sample":"Use predictions";
        return Pair(Text(prefs.Experimental?"Predictions  •  Experimental":"Sample  •  Practice only",
                12,Dark?Paint("FFD496"):Paint("884609"),true),
            Hint(Btn(action,()=>ChangeSource(!prefs.Experimental),!prefs.Experimental),
                prefs.Experimental?"Show made-up examples to explore the planner.":"Use VOACAPL on this device for this route and the next 24 hours. It models a typical month."));
    }

    private Control ForecastDetails(int row)
    {
        var panel=Stack(6);
        panel.Children.Add(Btn(showDetails?"Hide technical details":"Technical details",()=>{
            showDetails=!showDetails;RenderPage();
            if(showDetails && Content is Border {Child:DockPanel layout} &&
                layout.Children.Last() is ScrollViewer scroll)
                Avalonia.Threading.Dispatcher.UIThread.Post(scroll.ScrollToEnd,Avalonia.Threading.DispatcherPriority.Loaded);
        }));
        if(!showDetails || plan==null)return panel;
        int col=ExperimentalPlan.Column(row);
        var reading=plan.Readings[selected];
        var utc=plan.Hours[selected].Local.UtcDateTime;
        var detail=Stack(7);
        detail.Children.Add(Text(Range(ExperimentalPlan.Bands[row]),14,Accent,true));
        detail.Children.Add(Text("This is the band range. Check Band rules for your transmit privileges.",13,Muted));
        detail.Children.Add(Text($"VOACAPL 0.7.7   •   {utc:dd MMM yyyy HH:mm} UTC",14,Accent,true));
#if LINUX_STATIC_FORTRAN
        detail.Children.Add(Text("GNU runtime and other licences are listed in LICENSING.md and model/GNU-supplement.txt.",12,Muted));
#elif SHARED_MODEL_RUNTIME
        detail.Children.Add(Text(OperatingSystem.IsWindows()
            ? "GNU libquadmath © Free Software Foundation and contributors. LGPL 2.1 terms and source in model/COPYING.LIB and model/quadmath-source.zip."
            : "GNU C Library © Free Software Foundation and contributors. See model/LGPL-2.1 and the system library notices.",12,Muted));
#endif
        detail.Children.Add(Text($"The model tests {MonthlyPath.Frequencies[col]:0.##} MHz. The dial above is a listening example for {PlannerMode}. Changing mode changes the dial only.",13));
        detail.Children.Add(Text($"Median signal above noise (SNR): {reading.SnrDb[col]:0} dB in 1 Hz. The star marks the highest modelled SNR, even during weak hours. On a tie we prefer 20 m, then chart order.",13));
        int pct=(int)(5*Math.Round(reading.Reliability[col]*20,MidpointRounding.AwayFromZero));
        string rounded=pct==0?"under 5%":pct==100?"over 95%":$"about {pct}%";
        detail.Children.Add(Text($"The model expects this band to reach its 44.8 dB reference on {rounded} of days at this hour. That percentage cannot tell you how likely you are to hear someone.",13));
        var rx=Station.Pattern();
        detail.Children.Add(Text(rx.Describe(Station.HeightInFeet),14,Accent,true));
        detail.Children.Add(Text(rx.Assumption,13));
        if(rx.Active && (rx.Vertical || rx.Heading!=null))
            detail.Children.Add(Text("The shaded outline compares reception around your wire for signals arriving 5° to 30° above the horizon. It scales to the strongest direction on this band. Real signals can arrive at other angles. The outline does not measure distance.",13,Muted));
        if(rx.Active)detail.Children.Add(Text("Height changes the angles you hear best. The model assumes flat, perfectly reflecting ground and no losses. Slopes, soil, matching and nearby objects can change the result.",13,Muted));
        detail.Children.Add(Text($"Short path toward your grid • {Station.Watts} W remote • ideal remote antenna • fixed noise −145 dBW at 3 MHz • Method 30 / W • CCIR.",12,Muted));
        var choices=new[]{10,50,100,150,200};
        var sun=new ComboBox{ItemsSource=choices,SelectedItem=prefs.Sunspots,MinWidth=86};
        sun.SelectionChanged+=(_,_)=>
        {
            if(sun.SelectedItem is not int ssn || ssn==prefs.Sunspots)return;
            prefs=prefs with {Sunspots=ssn};
            Save();RenderPage();
        };
        detail.Children.Add(Pair(Text("Assumed sunspot number",13,Ink,true),sun));
        detail.Children.Add(Text("This long-term solar activity assumption starts at 50. It is a scenario, not a current reading. NOAA updates do not change it.",13,Muted));
        detail.Children.Add(Text("Beacon studies showed only modest agreement. Local noise, weather in space and stations on the air can change what you hear. The model does not rate 160, 60, 30 or 6 m here.",13,Muted));
        detail.Children.Add(Btn("Explore other months",()=>_=OpenExperiment()));
        panel.Children.Add(Card(detail));
        return panel;
    }
}
