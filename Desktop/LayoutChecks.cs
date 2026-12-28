using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    // Keep the actual forecast month and hour, but leave ample time for the isolated run.
    // Live network requests and freshness checks use real UTC.
    private sealed class TestSessionClock : TimeProvider
    {
        private readonly long started=TimeProvider.System.GetTimestamp();
        private DateTimeOffset epoch=DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()/3600*3600+600);
        public override DateTimeOffset GetUtcNow()=>epoch+TimeProvider.System.GetElapsedTime(started);
        public void Advance(TimeSpan delta)=>epoch+=delta;
        public void AdvanceHour()=>Advance(TimeSpan.FromHours(1));
    }

    // Exercise the actual controls with routed keyboard events and an isolated profile.
    private async Task CheckLayout()
    {
        Width=MinWidth;Height=MinHeight;
        await Task.Delay(250);
        await WindowsLayoutProbe.Apply(this);
        Width=MinWidth;Height=MinHeight;
        var scale=RenderScaling;
        bool move=OperatingSystem.IsWindows() && Environment.GetCommandLineArgs().Contains("--move-check");
        var atlantic=TimeZoneInfo.FindSystemTimeZoneById("America/Halifax");
        var repeated=new DateTimeOffset(2026,11,1,1,0,0,TimeSpan.FromHours(-3));
        if(SpokenTime(repeated,atlantic)==SpokenTime(repeated.AddHours(1).ToOffset(TimeSpan.FromHours(-4)),atlantic))
            throw new InvalidOperationException("Repeated station hour must have distinct spoken times");
        var twenty=SampleForecast.Bands.Single(b=>b.Metres==20);
        if(SpokenBandDial(twenty,"SSB voice")!="14.250 megahertz USB, SSB voice" ||
            SpokenBandDial(twenty,"CW")!="14.040 megahertz, Morse code" ||
            SpokenBandDial(twenty,"FT8")!="14.074 megahertz USB, F T 8" ||
            SpokenBandDial(twenty,"FT4")!="14.080 megahertz USB, F T 4" ||
            SpokenBandDial(twenty,"WSPR")!="14.0956 megahertz USB, Whisper" ||
            SpokenBandDial(SampleForecast.Bands.Single(b=>b.Metres==60),"SSB voice")!="No listening frequency suggested")
            throw new InvalidOperationException("Incorrect spoken listening mode or dial");
        IEnumerable<T> Find<T>() where T:Control=>this.GetVisualDescendants().OfType<T>().Where(c=>c.IsEffectivelyVisible);
        Button ButtonNamed(string name)=>Find<Button>().First(b=>b.Content as string==name);
        var stress=Environment.GetCommandLineArgs().Contains("--slow-layout");
        var lastKey="initialization";
        var stage="start";
        int delayed=0;
        Control Focused([System.Runtime.CompilerServices.CallerLineNumber]int line=0)=>
            FocusManager?.GetFocusedElement() as Control??throw new InvalidOperationException(
                $"Focus lost at LayoutChecks.cs:{line}, stage={stage}, last={lastKey}, active={IsActive}, summary={plannerSummary!=null}, calculating={calculation!=null}");
        async Task KeyPress(Key key,KeyModifiers mods=KeyModifiers.None)
        {
            var target=Focused();
            lastKey=$"{mods}+{key} on {target.GetType().Name}";
            target.RaiseEvent(new KeyEventArgs{RoutedEvent=KeyDownEvent,Key=key,KeyModifiers=mods});
            target.RaiseEvent(new KeyEventArgs{RoutedEvent=KeyUpEvent,Key=key,KeyModifiers=mods});
            if(stress && (key is Key.Enter or Key.Space) && plannerSummary!=null && TopLevel.GetTopLevel(target)==null)
            {
                // Simulate a busy UI queue after the old page detaches, before Loaded focus runs.
                delayed++;
                Dispatcher.UIThread.Post(()=>Thread.Sleep(160),DispatcherPriority.Send);
            }
            // Replaced controls lose focus until the Loaded callback runs. A timer
            // continuation can overtake it when the UI is busy. Queue behind
            // layout and input without assigning focus or retrying a missed key.
            await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
        }
        async Task TabTo(Control goal,bool reverse=false)
        {
            for(int i=0;i<12 && Focused()!=goal;i++)await KeyPress(Key.Tab,reverse?KeyModifiers.Shift:KeyModifiers.None);
            if(Focused()!=goal)throw new InvalidOperationException($"Tab missed {goal}");
            await Task.Delay(150);
            var pos=goal.TranslatePoint(default,this)
                ?? throw new InvalidOperationException($"Tab target detached: {goal}, current focus: {Focused()}");
            if(pos.Y<0 || pos.Y+goal.Bounds.Height>Bounds.Height+1 || pos.X<0 || pos.X+goal.Bounds.Width>Bounds.Width+1)
                throw new InvalidOperationException($"Focus outside window {goal} {pos}");
        }
        foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark})
        foreach(var large in new[]{false,true})
        {
            string prefix=$"{(theme==ThemeVariant.Dark?"dark":"light")}-{(large?125:100)}";
            stage=prefix;
            async Task Snap(string view)
            {
                stage=$"{prefix}-{view}";
                await Task.Delay(250);
                var root=(Control)Content!;
                if(Math.Abs(Bounds.Width-MinWidth)>1 || Math.Abs(Bounds.Height-MinHeight)>1)
                    throw new InvalidOperationException($"Expected minimum size, got {Bounds}");
                if(Math.Abs(scale-RenderScaling)>.001)throw new InvalidOperationException("Scale changed during test");
                using var bmp=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(root.Bounds.Width*scale),
                    (int)Math.Ceiling(root.Bounds.Height*scale)),new Vector(96*scale,96*scale));
                bmp.Render(root);bmp.Save($"{prefix}-{view}.png",PngBitmapEncoderOptions.Default);
            }
            setupOpen=true;editing=false;setupDraft=null;
            prefs=new(new Station(),new Bounds(),NeedsSetup:true,Theme:theme==ThemeVariant.Dark?"Dark":"Light");
            RequestedThemeVariant=theme;
            ShowSetup();
            await Task.Delay(175);
            if(large)
            {
                ButtonNamed("Larger text").Focus(NavigationMethod.Tab);
                await KeyPress(Key.Enter);
                if(FocusManager?.GetFocusedElement()!=ButtonNamed("Standard text"))throw new InvalidOperationException("Text size lost focus");
            }
            await Snap("setup");
            if(prefs.LargerText!=large || Dark!=(theme==ThemeVariant.Dark))throw new InvalidOperationException("Appearance");
            var townButton=ButtonNamed("Find my town or city");
            if(large)await TabTo(townButton);
            else townButton.Focus(NavigationMethod.Tab);
            await KeyPress(Key.Enter);
            await TabTo(ButtonNamed("Back to setup"),true);
            await KeyPress(Key.Enter);
            if(Focused()!=townButton)throw new InvalidOperationException("Cancel lost town button");
            await KeyPress(Key.Enter);
            var input=Focused() as TextBox??throw new InvalidOperationException("Search focus");
            if(Avalonia.Automation.AutomationProperties.GetName(input)!="Town or city")
                throw new InvalidOperationException("Town picker didn't focus the search field");
            if(large)
            {
                input.Text="London";
                await KeyPress(Key.Enter);
                using var pagingTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while(!Find<Button>().Any(b=>b.Content as string=="More places"))await Task.Delay(40,pagingTimeout.Token);
                await TabTo(ButtonNamed("More places"));
                await KeyPress(Key.Enter);
                if(Focused() is not Button result || TopLevel.GetTopLevel(result)!=this ||
                    Avalonia.Automation.AutomationProperties.GetName(result)?.Contains("grid ")!=true)
                    throw new InvalidOperationException("Paging lost the first town result");
                await TabTo(input,true);
            }
            input.Text="Halifax";
            if(large)await TabTo(ButtonNamed("Search"));
            await KeyPress(Key.Enter);
            // A delayed dashboard refresh can arrive during lookup or confirmation.
            RenderPage();
            if(TopLevel.GetTopLevel(input)!=this || input.Text!="Halifax")
                throw new InvalidOperationException("Refresh replaced the active town lookup");
            if(Focused()!=input)throw new InvalidOperationException("Search lost keyboard focus");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
            Button? Match()=>Find<Button>().FirstOrDefault(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Halifax, Nova Scotia, Canada, grid FN84");
            while(Match()==null)
            {
                if(TopLevel.GetTopLevel(input)!=this || timeout.IsCancellationRequested)
                    throw new InvalidOperationException($"Town lookup failed in {prefix}, attached={TopLevel.GetTopLevel(input)==this}, active={IsActive}");
                await Task.Delay(50);
            }
            await TabTo(Match()!);
            await Snap("town");
            await KeyPress(Key.Enter);
            if(Focused() is not ComboBox {SelectedItem:"Canada"})throw new InvalidOperationException("Country focus");
            var confirm=Find<CheckBox>().Single();
            await TabTo(confirm);
            await KeyPress(Key.Space);
            RenderPage();
            if(Focused()!=confirm || confirm.IsChecked!=true || TopLevel.GetTopLevel(confirm)!=this)
                throw new InvalidOperationException("Refresh lost confirmation or focus");
            var submit=ButtonNamed("Show my prediction");
            await TabTo(submit);
            await TabTo(confirm,true);
            await TabTo(submit);
            await Snap("ready");
            await KeyPress(Key.Enter);
            while(calculation!=null)await Task.Delay(50,timeout.Token);
            if(plan==null || !prefs.Experimental || store.Read().LargerText!=large)
                throw new InvalidOperationException(modelProblem??"Missing experimental prediction");
            await Snap("dashboard");
            var dial=Find<TextBlock>().First(t=>t.Text==Listening.ExampleDial(plan.FirstMetres(),Station.Mode));
            if(dial.TranslatePoint(default,this)!.Value.Y+dial.Bounds.Height>Bounds.Height)
                throw new InvalidOperationException("Dial hidden at minimum size");
            ButtonNamed("Pin").Focus(NavigationMethod.Tab);
            await KeyPress(Key.F6);
            if(Focused()!=dial || Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(dial)?.GetName() is not {} spoken ||
                !spoken.Contains("Experimental prediction") || !spoken.Contains("megahertz") || !spoken.Contains("London, UK"))
                throw new InvalidOperationException("Missing F6 listening summary");
            await Snap("focus");
            async Task CheckMove(string view,Control focus)
            {
                if(!move || !large)return;
                var before=scale;
                var prediction=plan;
                var reading=Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(focus)!.GetName();
                await WindowsLayoutProbe.MoveCheck(this,async name=>
                {
                    scale=RenderScaling;
                    await Snap($"{view}-{name}");
                    var pos=focus.TranslatePoint(default,this)!.Value;
                    foreach(var viewport in focus.GetVisualAncestors().OfType<ScrollViewer>())
                    {
                        var point=focus.TranslatePoint(default,viewport)!.Value;
                        if(point.X< -1 || point.Y< -1 || point.X+focus.Bounds.Width>viewport.Bounds.Width+1 ||
                            point.Y+focus.Bounds.Height>viewport.Bounds.Height+1)
                            throw new InvalidOperationException($"Clipped focus in {view} {name} at {point} in {viewport.Bounds}");
                    }
                    if(plan!=prediction || Focused()!=focus || pos.X< -1 || pos.Y< -1 ||
                        pos.X+focus.Bounds.Width>Bounds.Width+1 || pos.Y+focus.Bounds.Height>Bounds.Height+1 ||
                        Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(focus)!.GetName()!=reading)
                        throw new InvalidOperationException($"Focus or prediction changed during {view} {name} at {pos}");
                });
                scale=before;
            }
            await CheckMove("dial",dial);
            ButtonNamed("Pin").Focus(NavigationMethod.Tab);
            await KeyPress(Key.PageDown);
            await Snap("reading");
            if(dial.TranslatePoint(default,this)!.Value.Y>=Bounds.Height/2)
                throw new InvalidOperationException("Page Down did not scroll the forecast");
            await KeyPress(Key.PageUp);
            await TabTo(ButtonNamed("Settings"));
            await KeyPress(Key.Enter);
            var size=Find<ComboBox>().Single(c=>c.Items.Contains("Larger (125%)"));
            if(size.SelectedIndex!=(large?1:0))throw new InvalidOperationException("Incorrect text size");
            size.Focus(NavigationMethod.Tab);
            await TabTo(ButtonNamed("Save on device"));
            await Snap("settings");
            await KeyPress(Key.Enter);
            while(calculation!=null)await Task.Delay(50,timeout.Token);
            if(editing || prefs.LargerText!=large)throw new InvalidOperationException("Keyboard save failed");
            if(Dark!=(theme==ThemeVariant.Dark))throw new InvalidOperationException("Theme changed on save");
            prefs=prefs with {Expanded=true};
            RenderPage();await Task.Delay(150);
            var chart=Find<Grid>().Single(g=>g.Children.OfType<Button>().Count()==168);
            var buttons=chart.Children.OfType<Button>().ToArray();
            var initial=buttons.Single(b=>b.IsTabStop);
            ButtonNamed("Now").Focus(NavigationMethod.Tab);
            await TabTo(initial);
            await KeyPress(Key.End);
            await KeyPress(Key.Left);
            await KeyPress(Key.Right);
            for(int j=Grid.GetRow(initial);j<7;j++)await KeyPress(Key.Down);
            var last=(Button)Focused();
            if(Grid.GetColumn(last)!=24 || Grid.GetRow(last)!=7 || buttons.Count(b=>b.IsTabStop)!=1)throw new InvalidOperationException("Chart navigation");
            await Snap("chart");
            var cellName=Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(last)!.GetName()!;
            if(!cellName.Contains("80 metres") || !cellName.Contains(Listening.ExampleDial(80,Station.Mode).Replace("MHz","megahertz")) || cellName.Contains('•') ||
                Avalonia.Automation.AutomationProperties.GetHelpText(last)?.Contains(cellName)==true)
                throw new InvalidOperationException("Chart speech contains symbols or repeats its label");
            await CheckMove("chart",last);
            await KeyPress(Key.Tab);
            if(buttons.Contains(Focused()))throw new InvalidOperationException("Chart traps Tab");
            await TabTo(last,true);
            await KeyPress(Key.Enter);
            if(selected!=23 || plannerSummary==null || Focused()!=plannerSummary || plannerSummary.IsTabStop ||
                Avalonia.Automation.AutomationProperties.GetName(plannerSummary) is not {} summary ||
                !summary.StartsWith($"80 metres. {SpokenTime(plan!.Hours[23].Local,atlantic)} station time.") ||
                !summary.Contains(listeningDial!.Text!.Replace("MHz","megahertz")) || !summary.EndsWith("Experimental prediction."))
                throw new InvalidOperationException("Chart selection did not read the chosen band, time and dial");
            await KeyPress(Key.F6);
            if(Focused()!=listeningDial)throw new InvalidOperationException("Chart selection lost F6 details");
            ButtonNamed("Now").Focus(NavigationMethod.Tab);
            await KeyPress(Key.Enter);
            if(selected!=0 || band!=null || alertTune!=null || plannerSummary==null || Focused()!=plannerSummary ||
                plannerSummary.IsTabStop || Avalonia.Automation.AutomationProperties.GetName(plannerSummary) is not {} nowSpeech ||
                !nowSpeech.StartsWith($"This hour. {plan!.FirstMetres()} metres. {SpokenTime(plan.Hours[0].Local,atlantic)} station time.") ||
                !nowSpeech.Contains(Listening.ExampleDial(plan.FirstMetres(),Station.Mode).Replace("MHz","megahertz")) ||
                !nowSpeech.EndsWith("Experimental prediction."))
                throw new InvalidOperationException("Now did not read the current recommendation and station hour");
            await KeyPress(Key.F6);
            if(Focused()!=listeningDial)throw new InvalidOperationException("Now lost F6 details");
            ButtonNamed("Now").Focus(NavigationMethod.Tab);
            await KeyPress(Key.Tab);
            await KeyPress(Key.End);
            await KeyPress(Key.Enter);
            if(selected!=23)throw new InvalidOperationException("Could not select a later hour before Compact");
            ButtonNamed("Compact").Focus(NavigationMethod.Tab);
            await KeyPress(Key.Space);
            if(prefs.Expanded || selected!=0 || band!=null || plannerSummary==null || Focused()!=plannerSummary ||
                Avalonia.Automation.AutomationProperties.GetName(plannerSummary)!=nowSpeech)
                throw new InvalidOperationException("Compact did not restore the current hour and recommended dial");
            await KeyPress(Key.F6);
            if(Focused()!=listeningDial)throw new InvalidOperationException("Compact lost F6 details");
            ButtonNamed("24 hours").Focus(NavigationMethod.Tab);
            await KeyPress(Key.Enter);
            if(!prefs.Expanded || chartEntry is not {} entry || Focused()!=entry ||
                Avalonia.Automation.AutomationProperties.GetName(entry)!=nowSpeech)
                throw new InvalidOperationException("Planner opening did not read this hour on the current band");
            await KeyPress(Key.Right);
            if(Focused() is not Button next || Grid.GetColumn(next)!=Grid.GetColumn(entry)+1 ||
                Grid.GetRow(next)!=Grid.GetRow(entry) || Avalonia.Automation.AutomationProperties.GetName(entry)==nowSpeech)
                throw new InvalidOperationException("Planner opening lost arrow navigation or repeated its summary");
            await KeyPress(Key.Left);
            var preview=SpokenBandDial(ExperimentalPlan.Bands.Single(b=>b.Metres==plan.FirstMetres()),Station.Mode);
            if(Focused()!=entry || selected!=0 || band!=null ||
                Avalonia.Automation.AutomationProperties.GetName(next)?.Contains(preview)!=true ||
                Avalonia.Automation.AutomationProperties.GetName(entry)?.Contains(preview)!=true)
                throw new InvalidOperationException("Arrow keys must preview the listening dial without selecting a cell");
            await KeyPress(Key.F6);
            if(Focused()!=listeningDial)throw new InvalidOperationException("Planner opening lost F6 details");
            if(!large && !move)
            {
                var normal=prefs;
                var now=SessionNow;
                var digital=new Ft8Window();
                digital.Add(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
                    md="FT8",sq=1,f=14074000,t=now.ToUnixTimeSeconds(),sl="IO91",rl="FN84"
                }),now);
                var ft=CurrentRouteReports.Read(Station with {Mode="FT8"},now,true,digital,false,null);
                if(!PlannerEvidence(ft,20).Contains("F T 8. Band and mode match.") ||
                    !PlannerEvidence(ft with {Station=Station with {Mode="SSB voice"}},20).Contains("Mode unconfirmed.") ||
                    !PlannerEvidence(ft,40).StartsWith("No reports"))
                    throw new InvalidOperationException("Planner confused FT8 with another band or mode");
                prefs=prefs with {Rbn=true,Station=Station with {Mode="CW"}};
                snapshot=HamQth.Parse(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
                    locations=new[]{new {call="TX",source="callbook",grid="IO91"},new {call="RX",source="skimmer",grid="FN84"}},
                    spots=new[]{new {dxcall="TX",mode="CW",band="20M",freq=14040,age=3,skimmers=new[]{new {call="RX"}}}}
                }),now,now);
                var signal=snapshot.Signals.Single();
                RenderPage();
                while(calculation!=null)await Task.Delay(50,timeout.Token);
                await Task.Delay(150);
                var twentyRow=Find<Button>().Single(b=>Grid.GetColumn(b)==2 &&
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("20 metres.")==true);
                twentyRow.Focus(NavigationMethod.Tab);
                string Preview()=>Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(Focused())!.GetName()!;
                await KeyPress(Key.Right);
                if(!Preview().Contains("R B N. Band and mode match.") || selected!=0 || band!=null)
                    throw new InvalidOperationException("Missing recent CW evidence when exploring a future hour");
                snapshot=new(now,[signal with {Mode="RTTY"}]);
                await KeyPress(Key.Left);
                if(!Preview().Contains("Mode unconfirmed."))throw new InvalidOperationException("RTTY confirmed CW");
                snapshot=new(now,[signal with {Utc=now.AddMinutes(-15)}]);
                await KeyPress(Key.Right);
                if(!Preview().Contains("No reports"))throw new InvalidOperationException("Expired reception announced");
                snapshot=null;
                await KeyPress(Key.Left);
                if(!Preview().Contains("Route reports unavailable.") || Preview().Contains("Mode unconfirmed."))
                    throw new InvalidOperationException("Planner reused old route evidence");
                snapshot=new(now,[signal]);
                await KeyPress(Key.Right);
                if(!Preview().Contains("Band and mode match."))throw new InvalidOperationException("Missing preview match");
                snapshot=new(now,[signal with {Mode="RTTY"}]);
                await KeyPress(Key.Enter);
                if(Focused()!=plannerSummary || selected!=1 || !Preview().Contains("Experimental prediction. Last 15 minutes on your route. R B N. Band heard. Mode unconfirmed.") ||
                    Preview().Contains("Band and mode match."))
                    throw new InvalidOperationException("Planner selection repeated a superseded mode match");
                var selectedCell=Find<Grid>().Single(g=>g.Children.OfType<Button>().Count()==168)
                    .Children.OfType<Button>().Single(b=>b.IsTabStop);
                selectedCell.Focus(NavigationMethod.Tab);
                snapshot=new(now,[signal]);
                await KeyPress(Key.Space);
                if(Focused()!=plannerSummary || !Preview().EndsWith("R B N. Band and mode match."))
                    throw new InvalidOperationException("Space missed a new CW report");
                var currentBand=plan!.FirstMetres();
                var currentSignal=signal with {Band=currentBand};
                async Task CheckNow(Key key,string result)
                {
                    ButtonNamed("Now").Focus(NavigationMethod.Tab);
                    await KeyPress(key);
                    if(selected!=0 || band!=null || alertTune!=null || Focused()!=plannerSummary ||
                        !Preview().StartsWith($"This hour. {currentBand} metres.") ||
                        !Preview().Contains("Experimental prediction.") || !Preview().EndsWith(result))
                        throw new InvalidOperationException($"Now did not refresh reports for {currentBand} metres: {Preview()}");
                }
                snapshot=new(now,[currentSignal with {Mode="RTTY"}]);
                await CheckNow(Key.Enter,"R B N. Band heard. Mode unconfirmed.");
                snapshot=new(now,[currentSignal]);
                await CheckNow(Key.Space,"R B N. Band and mode match.");
                snapshot=new(now,[currentSignal with {Utc=now.AddMinutes(-15)}]);
                await CheckNow(Key.Enter,"No reports for this band on your route in the last 15 minutes.");
                snapshot=null;
                await CheckNow(Key.Space,"Route reports unavailable.");
                await KeyPress(Key.F6);
                if(Focused()!=listeningDial)throw new InvalidOperationException("Now report lost F6 details");
                snapshot=new(now,[currentSignal]);
                ButtonNamed("Compact").Focus(NavigationMethod.Tab);
                await KeyPress(Key.Enter);
                if(prefs.Expanded || Focused()!=plannerSummary || !Preview().EndsWith("R B N. Band and mode match."))
                    throw new InvalidOperationException("Compact missed a new current-band report");
                snapshot=new(now,[currentSignal with {Mode="RTTY"}]);
                ButtonNamed("24 hours").Focus(NavigationMethod.Tab);
                await KeyPress(Key.Space);
                if(!prefs.Expanded || Focused()!=chartEntry || !Preview().EndsWith("Band heard. Mode unconfirmed."))
                    throw new InvalidOperationException("Opening the chart reused the previous mode match");
                snapshot=null;
                await KeyPress(Key.Right);
                if(!Preview().EndsWith("Route reports unavailable.") || Preview().Contains("This hour."))
                    throw new InvalidOperationException("Chart focus retained opening evidence");
                prefs=normal;
                OpenReports();await Task.Delay(150);
                ButtonNamed("Turn on FT8").Focus(NavigationMethod.Tab);
                await KeyPress(Key.Enter);
                if(ft8!=null || prefs.Ft8 || Focused()!=ButtonNamed("Keep off"))
                    throw new InvalidOperationException("FT8 disclosure or default focus");
                await KeyPress(Key.Space);
                if(ft8!=null || prefs.Ft8 || Focused()!=ft8Switch)throw new InvalidOperationException("FT8 cancel");
                ButtonNamed("‹  Planner").Focus(NavigationMethod.Tab);
                await KeyPress(Key.Enter);
            }
            // Opening the planner expands the window. Restore the minimum client
            // area using the simulated DPI too, since Windows still draws the
            // frame at the host monitor's real scale.
            Width=MinWidth;Height=MinHeight;
            await Task.Delay(150);
            await WindowsLayoutProbe.Apply(this);
            ResetTime();
            Console.WriteLine($"PASS {prefix} minimum setup, prediction and keyboard navigation");
        }
        // Cross a real forecast boundary explicitly, independent of the host clock.
        var oldHour=start.ToUnixTimeSeconds()/3600;
        selected=23;
        ((TestSessionClock)sessionClock).AdvanceHour();
        RenderPage();
        using var rolloverTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        while(calculation!=null)await Task.Delay(50,rolloverTimeout.Token);
        if(selected!=0 || plan==null || plan.Hours[0].Local.ToUnixTimeSeconds()/3600!=oldHour+1)
            throw new InvalidOperationException("Planner failed to advance to the new forecast hour");
        if(stress && delayed==0)throw new InvalidOperationException("Slow planner focus path was not exercised");
        if(stress)Console.WriteLine($"PASS {delayed} delayed planner transitions");
        Console.WriteLine("PASS simulated forecast rollover");
        Close();
    }
}
