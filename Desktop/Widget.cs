using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BandForecast.Core;
using Geo = BandForecast.Core.Point;
using static BandForecast.Core.SampleForecast;

namespace BandForecast;

internal sealed partial class Widget : Window
{
    private readonly ProfileStore store;
    private readonly IPlacement placement;
    private readonly IForecastProvider forecast;
    private Preferences prefs;
    private readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromSeconds(30) };
    private DateTimeOffset start;
    private readonly TimeProvider sessionClock;
    private DateTimeOffset SessionNow=>sessionClock.GetUtcNow();
    private int selected;
    private int? band;
    private bool editing, weatherOpen;
    private Border? brandHost;
    private TextBlock? chartReadout;

    private Station Station => prefs.Station;
    private bool Dark => ActualThemeVariant == ThemeVariant.Dark;
    private static IBrush Paint(string s) => Brush.Parse("#"+s);
    private IBrush Ink => ThemeBrush("15363A","EDF6F4");
    private IBrush Muted => ThemeBrush("48646B","AAC3C4");
    private IBrush Accent => ThemeBrush("00665C","81E5C5");
    private IBrush Surface => ThemeBrush("FFFFFF","20373D");
    private static StackPanel Stack(double spacing=8) => new(){Spacing=spacing};
    private double FontScale=>prefs.LargerText?1.25:1;
    private TextBlock Text(string value,double size=14,IBrush? color=null,bool bold=false,bool reading=false)
    {
        var line=reading?new ReadingText():new TextBlock();
        line.Text=value;line.FontSize=size*FontScale;line.Foreground=color??Ink;
        line.TextWrapping=TextWrapping.Wrap;
        line.FontWeight=bold?FontWeight.SemiBold:FontWeight.Normal;
        line.VerticalAlignment=VerticalAlignment.Center;
        return line;
    }
    private Button Btn(string label,Action click,bool primary=false)
    {
        var b = new Button{Content=label,Padding=new Thickness(10,6),CornerRadius=new CornerRadius(7),
            HorizontalContentAlignment=HorizontalAlignment.Center,FontSize=13*FontScale};
        if(primary) b.Classes.Add("accent");
        b.Click+=(_,_)=>click();
        string help=label switch
        {
            "Pin"=>"Keep BandForecast above other windows.",
            "Unpin"=>"Return to normal window stacking.",
            "Settings"=>"Set your location, mode, time zone, theme and optional NOAA connection.",
            "24 hours"=>"Explore the next 24 hours of listening suggestions in your chosen time zone.",
            "NOAA weather"=>"Open separate space weather observations and warnings. Updates are optional.",
            "Modes & help"=>"Compare FT8, FT4, WSPR, voice and Morse receiver dials, or read the quick guide.",
            "Now"=>"Return to the current hour of the chart.",
            "Refresh"=>"Check the public NOAA feeds again. No station details are sent.",
            _=>""
        };
        return help==""?b:Hint(b,help);
    }
    private static Grid Pair(Control left, Control right,string columns="*,Auto")
    {
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions(columns),ColumnSpacing=7};
        Grid.SetColumn(right,1);
        row.Children.Add(left);row.Children.Add(right);
        return row;
    }
    private Border Card(Control child, IBrush? background=null) => new()
    {
        Background=background??Surface,CornerRadius=new CornerRadius(12),Padding=new Thickness(14),Child=child
    };
    private void Save()
    {
        if (IsVisible && WindowState==WindowState.Normal) prefs=prefs with {Size=placement.Capture(this)};
        store.Write(prefs);
    }
    private ComboBox? routeChooser;
    private readonly bool accessCheck;
    private readonly bool automatedRun;
    private readonly bool historyCheck;
    private readonly bool liveCheck;
    public Widget(ProfileStore storage,IPlacement adapter,IForecastProvider provider,bool smoke,bool access=false,bool history=false,bool live=false)
    {
        accessCheck=access;
        historyCheck=history;
        liveCheck=live;
        automatedRun=smoke;
        sessionClock=smoke || Environment.GetCommandLineArgs().Contains("--layout-check")
            ? new TestSessionClock() : TimeProvider.System;
        start=SessionNow;
        Activated+=AnnounceOnReturn;
        Deactivated+=(_,_)=>CancelSavedListening();
        Closed+=(_,_)=>CancelSavedListening();
        AddHandler(KeyDownEvent,(_,_)=>CancelSavedListening(),Avalonia.Interactivity.RoutingStrategies.Tunnel,true);
        AddHandler(PointerPressedEvent,(_,_)=>CancelSavedListening(),Avalonia.Interactivity.RoutingStrategies.Tunnel,true);
        AddHandler(PointerWheelChangedEvent,(_,_)=>CancelSavedListening(),Avalonia.Interactivity.RoutingStrategies.Tunnel,true);
        store=storage;placement=adapter;forecast=provider;prefs=store.Read();
        if(NtiaTables.Enabled && EnginePresent)tablesReady=NtiaTables.Ready(store.TableDirectory);
        if(LocalInstallation.Supported && !Voacap.Included)installation=store.ReadModel();
        prefs=prefs.CheckFt8Consent();
        if(!HasModel)prefs=prefs with {Experimental=false};
        setupOpen=prefs.NeedsSetup;
        weather=new WeatherClient(http,store.WeatherDirectory,TimeProvider.System);
        weather.Load();
        PropertyChanged+=(_,change)=>{
            if(change.Property==WindowStateProperty && WindowState==WindowState.Minimized)pending?.Cancel();
        };
        Title=AppName+" — Sample planner";
        var iconUri=new Uri("avares://BandForecast/BandForecast.ico");
        if(Avalonia.Platform.AssetLoader.Exists(iconUri))Icon=new WindowIcon(Avalonia.Platform.AssetLoader.Open(iconUri));
        MinWidth=354; MinHeight=330;CanResize=true;
        Topmost=prefs.Pin;
        ApplyTheme();
        placement.Restore(this,prefs.Size);
        ScalingChanged+=(_,_)=>
        {
            // Fractional DPI changes can round a row past the scroll viewport.
            // Keep the current keyboard target visible without rebuilding the page.
            Dispatcher.UIThread.Post(()=>
            {
                if(FocusManager?.GetFocusedElement() is Control focus && focus!=this &&
                    TopLevel.GetTopLevel(focus)==this)
                    focus.BringIntoView(new Rect(0,-2,focus.Bounds.Width,focus.Bounds.Height+4));
            },DispatcherPriority.Loaded);
        };
        SizeChanged+=(_,change)=>
        {
            if(!prefs.LargerText && brandHost!=null && (change.PreviousSize.Height<=400)!=(change.NewSize.Height<=400))
                brandHost.Child=Brand(change.NewSize.Height<=400);
            if(IsVisible && !editing && !rulesOpen && !guideOpen && !weatherOpen &&
               Station.Pattern().Active && (change.PreviousSize.Height<500)!=(change.NewSize.Height<500))
                RenderPage();
        };
        ActualThemeVariantChanged+=(_,_)=>
        {
            if(setupOpen)RefreshSetupTheme();
            else if(!editing && IsVisible)RenderPage();
        };
        Closing+=(_,_)=>{if(!setupOpen)Save();};
        alertTimer.Tick+=(_,_)=>CheckAlerts();
        spotTimer.Tick+=(_,_)=>{UpdateReports();_=PollFeed();};
        Closed+=(_,_)=>{StopFavouriteScan();StopComparing();alertTimer.Stop();notice?.Close();StopFt8();StopReports();timer.Stop();calculation?.Cancel();pending?.Cancel();http.Dispose();rbnHttp.Dispose();};
        void RefreshClock()
        {
            var now=SessionNow;
            updateSetupClock?.Invoke();
            if(setupOpen)return;
            CheckReminders(now);
            UpdateCountdown(now);
            _=UpdateWeather(false);
            if(editing || rulesOpen || guideOpen || now.ToUnixTimeSeconds()/3600==start.ToUnixTimeSeconds()/3600)return;
            ResetTime();RenderPage();
        }
        timer.Tick+=(_,_)=>RefreshClock();
        Opened+=async (_,_)=>{
            if(smoke && Environment.GetCommandLineArgs().Contains("--outage-check")){await CheckOutage(RefreshClock);return;}
            if(Environment.GetCommandLineArgs().Contains("--layout-check")){await CheckLayout();return;}
            if(smoke && Environment.GetCommandLineArgs().Contains("--wake-check")){await CheckWakeDelivery();return;}
            if(OperatingSystem.IsWindows() && !automatedRun)
            {
                var session=new WindowsNoticeSession(this);
                Closed+=(_,_)=>session.Dispose();
                StartNoticeSession(session.Ready);
            }
            if(prefs.Ft8)StartFt8();RenderPage();timer.Start();CheckReminders(SessionNow);if(prefs.Rbn){spotTimer.Start();_=PollFeed();}await UpdateWeather(false);if(smoke) await Smoke();};
    }
    private void ApplyTheme() => RequestedThemeVariant=prefs.Theme switch
    {
        "Light"=>ThemeVariant.Light,"Dark"=>ThemeVariant.Dark,_=>ThemeVariant.Default
    };
    private void ResetTime(){start=SessionNow;selected=0;band=null;alertTune=null;}
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(e.Handled)return;
        if(e.KeyModifiers==KeyModifiers.None && e.Key==Key.F5 && (routeChooser!=null || reportHeading!=null))
        {
            e.Handled=true;
            OpenReports();
            return;
        }
        if(e.KeyModifiers==KeyModifiers.None && e.Key==Key.F9 && HasModel && (routeChooser!=null || activityOpen && !historyOpen))
        {
            e.Handled=true;
            OpenHistory();
            return;
        }
        if(e.KeyModifiers==KeyModifiers.None && e.Key==Key.F7)
        {
            e.Handled=ReadNotification();
            return;
        }
        if(e.KeyModifiers==KeyModifiers.None && e.Key==Key.F8 && routeChooser?.IsEffectivelyVisible==true)
        {
            e.Handled=routeChooser.Focus(NavigationMethod.Tab);
            routeChooser.BringIntoView();
            return;
        }
        if(!e.Handled && e.Key==Key.F6 && e.KeyModifiers==KeyModifiers.None && listeningDial?.IsEffectivelyVisible==true)
        {
            e.Handled=listeningDial.Focus(NavigationMethod.Tab);
            listeningDial.BringIntoView();
            return;
        }
        // Header buttons sit outside the scrolling content. Allow reading the cards
        // without tabbing past them, leaving editors and drop-down keys alone.
        if(e.Handled || e.KeyModifiers!=KeyModifiers.None || e.Key is not (Key.PageDown or Key.PageUp) ||
            e.Source is TextBox or ComboBox || Content is not Border {Child:DockPanel panel} ||
            panel.Children.Last() is not ScrollViewer page)return;
        if(e.Key==Key.PageDown)page.PageDown();else page.PageUp();
        e.Handled=true;
    }
    private void TogglePlanner()
    {
        prefs=prefs with {Expanded=!prefs.Expanded};
        if(WindowState==WindowState.Normal)
        {
            var screen=Screens.ScreenFromWindow(this);
            double available=(screen?.WorkingArea.Width??1000)/(screen?.Scaling??1);
            Width=prefs.Expanded?Math.Max(Width,Math.Min(860,available*.9)):410;
            var availableHeight=Math.Max(MinHeight,(screen?.WorkingArea.Height??960)/(screen?.Scaling??1)-65);
            Height=prefs.Expanded?Math.Max(Height,Math.Min(895,availableHeight)):
                Math.Min(prefs.Noaa?740:615,availableHeight);
            if(screen!=null && Position.X+Width*screen.Scaling>screen.WorkingArea.Right)
                placement.Restore(this,new Bounds(Width,Height,Position.X,Position.Y));
        }
        if(alertTune==null)ResetTime();
        ShowPlannerSelection(openChart:prefs.Expanded);
    }
    private Button? chartEntry;
    private bool openingPlanner;

    private static void FocusPlannerCell(Button entry,string? announcement,string? hint,NavigationMethod navigation)
    {
        // Set the name before focus. Never replay it on a background report refresh.
        var name=Avalonia.Automation.AutomationProperties.GetName(entry);
        var help=Avalonia.Automation.AutomationProperties.GetHelpText(entry);
        void Restore(object? sender,Avalonia.Interactivity.RoutedEventArgs e)
        {
            entry.LostFocus-=Restore;
            Avalonia.Automation.AutomationProperties.SetName(entry,name);
            Avalonia.Automation.AutomationProperties.SetHelpText(entry,help);
        }
        entry.LostFocus+=Restore;
        Avalonia.Automation.AutomationProperties.SetName(entry,announcement);
        Avalonia.Automation.AutomationProperties.SetHelpText(entry,hint);
        if(!entry.Focus(navigation))Restore(null,new Avalonia.Interactivity.RoutedEventArgs());
    }
    private void RenderPage()=>RenderPage(keepHeader:false);
    private void RenderPage(bool keepHeader)
    {
        if(pickingFavourite)return;
        listeningDial=null;
        plannerSummary=null;
        routeChooser=null;
        StopComparing();
        if(editing || historyOpen || activityOpen || rulesOpen || guideOpen || weatherOpen)
        {
            favouritesOpen=false;
            favouritePreview=null;
        }
        // A late forecast or size change must not rebuild the active form or
        // detach the town picker. Only an explicit text-size change rebuilds it.
        if(setupOpen)
        {
            if(updateSetupClock==null)ShowSetup();
            else updateSetupClock();
            return;
        }
        updateSetupClock=null;
        setupBrushes.Clear();
        setupBrand=null;
        if(start.ToUnixTimeSeconds()/3600!=SessionNow.ToUnixTimeSeconds()/3600)ResetTime();
        PrepareForecast();
        SyncAlerts();
        Title=AppName+(prefs.Experimental?" — Predictions (experimental)":" — Sample planner");
        if(accessCheck)Title="Keyboard test — "+Title;
        if(historyCheck)Title="History test — "+Title;
        if(liveCheck)Title="Live feed check — "+Title;
        Background=Paint(Dark?"11262B":"EEF3F0");
        // Fluent scrollbars expand over the viewport. Give the thumb its own strip
        // inside the right edge, including when the pointer is over the scrollbar.
        const int gutter=16;
        // The forecast finishes after Save. Replacing the header here would
        // discard keyboard focus if the operator has already pressed Tab.
        var existing=keepHeader && Content is Border {Child:DockPanel panel} &&
            panel.Children.Count==2 && panel.Children[0] is StackPanel ?panel:null;
        var outer=existing??new DockPanel { Margin=new Thickness(14,8,3,8) };
        if(existing!=null)outer.Children.RemoveAt(1);
        var header=existing==null?PageHeader(outer,gutter):(StackPanel)outer.Children[0];
        historyBody=null;historyButton=null;historyChecks.Clear();returnChecks.Clear();anyModeChecks.Clear();pendingStatuses.Clear();
        if(!historyOpen)matchesOnly=false;
        if(!historyOpen || matchesOnly)missedReturnsOnly=false;
        matchListStatus=null;viewMatches=null;
        dashboardWeather=null;dashboardPending=null;reminderCountdown=pendingMatches=pendingReasons=null;refreshRoutePreview=null;
        adviceCard=null;displayedAdvice=null;alertSupport=originalBandStatus=alternativeSource=noAlternative=null;alertAlternative=null;
        routeLines=null;reportColumn.Clear();
        activitySummary=null;reportRows=null;ft8Summary=null;ft8Details=null;
        reportHeading=rbnHeading=null;
        ft8Switch=rbnSwitch=null;
        if(chartReadout!=null)header.Children.Remove(chartReadout);
        chartReadout=null;chartEntry=null;
        var page=editing?Settings():historyOpen?HistoryPage():activityOpen?ActivityPage():rulesOpen?BandRules():guideOpen?ListeningGuide():weatherOpen?WeatherPage():Dashboard();
        if(chartReadout!=null)header.Children.Add(chartReadout);
        outer.Children.Add(new ScrollViewer {
            Content=new Border{Padding=new Thickness(0,0,gutter,0),Child=page},
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        if(existing==null)Content=new Border{Background=Background,Child=outer};
        AnnounceSavedListening();
        // Opening or closing the chart can start a new prediction at an hour boundary.
        if(focusPlannerSummary && calculation==null)
        {
            var entry=openingPlanner?chartEntry:null;
            openingPlanner=false;
            focusPlannerSummary=false;
            if(plannerSummary is {} summary)
                Dispatcher.UIThread.Post(()=>{
                    if(summary==plannerSummary && FocusManager?.GetFocusedElement() is null or Window)
                    {
                        if(entry!=null)
                        {
                            FocusPlannerCell(entry,Avalonia.Automation.AutomationProperties.GetName(summary),
                                "Use arrow keys to explore.",NavigationMethod.Tab);
                            return;
                        }
                        summary.Focus(NavigationMethod.Tab);
                        summary.BringIntoView();
                    }
                },DispatcherPriority.Loaded);
        }
        if(focusFirstDial && (listeningDial!=null || calculation==null || editing || historyOpen || activityOpen || rulesOpen || guideOpen || weatherOpen))
        {
            focusFirstDial=false;
            if(listeningDial is {} dial)
                Dispatcher.UIThread.Post(()=>{
                    if(dial==listeningDial && FocusManager?.GetFocusedElement() is null or Window)
                        dial.Focus(NavigationMethod.Tab);
                },DispatcherPriority.Loaded);
        }

    }
    private StackPanel PageHeader(DockPanel outer,int gutter)
    {
        var header=Stack(4);
        var controls=new StackPanel {Orientation=Orientation.Horizontal,Spacing=6};
        if(!editing)controls.Children.Add(Btn(prefs.Pin?"Unpin":"Pin",()=>{
            Topmost=!Topmost;prefs=prefs with{Pin=Topmost};Save();RenderPage();
        }));
        controls.Children.Add(Btn(editing?"Cancel":"Settings",()=>{editing=!editing;ResetTime();RenderPage();}));
        brandHost=new Border{Child=Brand(compact:prefs.LargerText || Bounds.Height<=400)};
        header.Children.Add(Pair(brandHost,controls));
        header.Children.Add(new Border{Height=3,Background=Paint(Dark?"DEB75B":"C59031")});
        if(!editing && !rulesOpen && !guideOpen && !weatherOpen && !activityOpen && !historyOpen)header.Children.Add(ForecastSwitch());
        else header.Children.Add(Text(editing?"SETTINGS  /  LOCAL PROFILE":historyOpen?"REMINDERS & ALERTS":activityOpen?"RECEPTION REPORTS   /   LAST 15 MIN":rulesOpen?"BAND RULES   /   OFFLINE REFERENCE":guideOpen?"FREQUENCY GUIDE   /   LISTEN ONLY":"NOAA SWPC   /   GLOBAL SPACE WEATHER",12,Dark?Paint("FFD496"):Paint("884609"),true));
        if(store.Warning!=null) header.Children.Add(Text(store.Warning,12));
        header.Margin=new Thickness(0,0,gutter,6);
        DockPanel.SetDock(header,Dock.Top);outer.Children.Add(header);
        return header;
    }
    private Control Dashboard()
    {
        var body=Stack(9);
        var destination=new ComboBox{ItemsSource=Station.Options,SelectedItem=Station.Destination,MinWidth=108,FontSize=14*FontScale};
        routeChooser=destination;
        Avalonia.Automation.AutomationProperties.SetName(destination,"Listening destination");
        if(historyCheck && prefs.History?.FirstOrDefault(e=>e.OriginalReturn!=null && e.ListeningMode=="FT8") is {} exampleCard &&
            exampleCard.OriginalReturn?.Restore(exampleCard,Station) is {} exampleRoute && exampleRoute!=Station)
            body.Children.Add(Btn("Test saved route alert",()=>{
                testAlert=true;
                ShowPopup($"Test return to {exampleRoute.Target().Name}","Simulated FT8 report for this keyboard check.",false,null,
                    returned:new(exampleCard.Metres,SessionNow,null),
                    returnLink:new(exampleCard,exampleRoute,new AlertTune(exampleCard.Metres,"FT8"),null,true));
            }));
        if(accessCheck)
        {
            void Later(Action fire)=>DispatcherTimer.RunOnce(()=>{
                if(IsVisible && notice==null)fire();
            },TimeSpan.FromSeconds(3));
            body.Children.Add(Pair(Btn("Test alert in 3 seconds",()=>Later(()=>ShowNotice(new(ListeningCue.FirstHeard,20,"",""){Sources="FT8",ModeMatched=Station.Mode=="FT8"},true))),
                Btn("Test reminder in 3 seconds",()=>Later(()=>{
                    if(notice!=null)return;
                    var now=SessionNow;
                    var hour=DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()/3600*3600);
                    if(SaveReminders([new(40,Station.Target().Name,hour,false,ReceptionRoute.For(Station))]))CheckReminders(hour);
                }))));
        }
        destination.ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>(
            (item,_)=>new TextBlock{Text=item=="DX"?"Distant":item});
        var (name,site)=Station.Target();
        var (km,bearing)=Geo.Grid(Station.Grid).To(site);
        var route=Stack(2);
        route.Children.Add(Text($"Listen for {name}",prefs.LargerText?14:17,Ink,true));
        var home=prefs.NeedsSetup?"Example grid":"Your grid";
        route.Children.Add(Hint(Text($"{home}  •  {Station.Grid.ToUpperInvariant()}",13,Muted),
            prefs.NeedsSetup?(HasModel?"Choose Set up predictions to use your own location.":"Choose Finish setup to use your own location."):"Change your listening location in Settings."));
        route.Children.Add(Hint(Text($"{Geo.Direction(bearing)}  •  {km:N0} km",13,Muted),
            "Direction and distance from your grid centre to the destination. Degrees are measured clockwise from true north."));
        var back=prefs.PreviousRoute is {} previous?BackToRoute(previous):null;
        var preview=ManualRoutePreview(destination,back,out var choose);
        var actions=Stack(4);
        actions.Children.Add(Hint(destination,FieldHelp("Preferred route")+" Press F8 for destinations and F6 for the frequency."));
        var favourites=FavouriteList(actions,choose);
        body.Children.Add(Pair(route,actions));
        body.Children.Add(preview);
        body.Children.Add(favourites);
        if(alertTune is {} pick && (band==null || prefs.Experimental && plan==null))
        {
            var info=Stack(3);
            var example=ListeningDial(pick.Metres,pick.Mode,$"{pick.Label}  •  {pick.Metres} m",reading:true);
            info.Children.Add(example);
            // Wait for the real dial during calculation. Keep a keyboard stop when
            // only the saved receiver setting can be shown.
            if(calculation==null)
            {
                listeningDial=example;
                var reason=band==null?"This band is outside the planner.":modelProblem;
                var time="";
                if(focusPlannerSummary)
                {
                    plannerSummary=example;
                    var zone=TimeZoneInfo.FindSystemTimeZoneById(Station.Zone);
                    var hour=DateTimeOffset.FromUnixTimeSeconds(start.ToUnixTimeSeconds()/3600*3600);
                    time=$"This hour. {SpokenTime(TimeZoneInfo.ConvertTime(hour,zone),zone)} station time. Listening example. ";
                }
                var spoken=time+SpokenNotice($"{example.Text}. From {name}. Prediction unavailable. {reason}").Replace("MHz","megahertz");
                ReadingStop(example,focusPlannerSummary?WithPlannerEvidence(spoken,pick.Metres,pick.Mode):spoken);
            }
            info.Children.Add(AlertReportLine(onBlue:false));
            if(band==null)info.Children.Add(Text("This band is outside the planner. Use the listening example above.",13,Muted));
            body.Children.Add(Card(info));
        }
        dashboardPending=Card(Stack());
        dashboardPending.Padding=new Thickness(11,8);
        RefreshDashboardPending();
        bool compactCompass=Station.Pattern().Active && Bounds.Height<500;
        if(prefs.Experimental && plan==null)
        {
            if(Station.Pattern().Active && !compactCompass)body.Children.Add(Compass(bearing));
            var state=Stack();
            state.Children.Add(Text(modelProblem==null?"Calculating on this device…":"Forecast unavailable",17,Accent,true));
            state.Children.Add(Text(modelProblem??"Checking each hour against a typical month with VOACAPL.",14));
            if(modelProblem!=null && retryModel)
                state.Children.Add(Btn("Try again",()=>{requested=null;RenderPage();}));
            body.Children.Add(Card(state));
            if(back!=null)body.Children.Add(back);
            body.Children.Add(dashboardPending);
            AddActivity(body);
            body.Children.Add(ActivityButton());
            if(compactCompass)body.Children.Add(Compass(bearing));
            body.Children.Add(Btn("Compare antennas",()=>_=CompareAntennas(20,start)));
            body.Children.Add(RulesButton());
            body.Children.Add(Btn("Modes & help",()=>{guideOpen=true;RenderPage();}));
            body.Children.Add(WeatherButton());
            if(prefs.Noaa)body.Children.Add(WeatherCard());
            return body;
        }
        var bands=plan==null?Bands:ExperimentalPlan.Bands;
        IReadOnlyList<Hour> hours=plan==null?forecast.Hours(start,Station):plan.Hours;
        var rx=Station.Pattern();
        bool PoorMatch(Band b)=>plan!=null && rx.EndFed &&
            !rx.NearHarmonic(MonthlyPath.Frequencies[ExperimentalPlan.Column(Array.IndexOf(bands,b))]);
        var current=hours[selected];
        int best=band??Array.IndexOf(current.Values,Outlook.First);
        int metres=alertTune?.Metres??(best>=0?bands[best].Metres:0);
        var choice=best>=0?bands[best]:null;
        if(alertTune==null || band!=null)
            body.Children.Add(ListeningPanel(current,choice,best,choice!=null && PoorMatch(choice)));
        if(back!=null && alertTune!=null)body.Children.Add(back);
        if((alertTune==null || band!=null) && NextListen(hours,bands,PoorMatch) is {} later)body.Children.Add(later);
        // While following an alert, offer only same-mode alternatives in its card.
        if(alertTune==null && ShowRouteActivity && prefs.Experimental && plan!=null && selected==0 &&
            (band==null || current.Values[best]==Outlook.First))
        {
            adviceCard=Card(Stack());
            adviceCard.IsVisible=false;
            body.Children.Add(adviceCard);
        }
        if(back!=null && alertTune==null)body.Children.Add(back);
        body.Children.Add(dashboardPending);
        body.Children.Add(Actions(Btn(prefs.Expanded?"Compact":"24 hours",TogglePlanner,true),
            Btn("Modes & help",()=>{guideOpen=true;RenderPage();}),ActivityButton()));
        if(prefs.Expanded)body.Children.Add(Chart(hours,bands));
        if(prefs.Noaa)body.Children.Add(WeatherCard());
        if(rx.Active)body.Children.Add(Compass(bearing,metres));
        AddActivity(body,metres);
        AddTools(body,metres,current.Local);
        if(plan!=null && (alertTune==null || band!=null))body.Children.Add(ForecastDetails(best));
        return body;
    }
    private string Range(Band b) => Station.Country switch
    {
        "Canada"=>"Canada   "+b.Range+" MHz",
        "United States"=>"US Region 2   "+b.Range+" MHz",
        _=>"CA / US Region 2 example   "+b.Range+" MHz"
    };

    private static string ModelLabel(Outlook value)=>value switch
    {
        Outlook.First=>"Try first",Outlook.Possible=>"Also worth trying",_=>"Weaker"
    };

    private void ShowPlannerSelection(bool openChart=false)
    {
        CancelSavedListening();
        focusFirstDial=false;
        openingPlanner=openChart;
        focusPlannerSummary=true;
        RenderPage();
    }
    private Control Chart(IReadOnlyList<Hour> hours,Band[] bands)
    {
        var panel=Stack(7);
        panel.Children.Add(Pair(Text($"Select an hour and band   •   {Station.Zone}",15,Ink,true),Btn("Now",()=>{
            ResetTime();ShowPlannerSelection();
        })));
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions((ShowRouteActivity?(prefs.LargerText?"58,112,":"44,88,"):"52,")+string.Join(",",Enumerable.Repeat("*",24))),
            RowDefinitions=new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto"),MinWidth=720*FontScale,ColumnSpacing=2,RowSpacing=2};
        var cells=new Button[24,bands.Length];
        var zone=TimeZoneInfo.FindSystemTimeZoneById(Station.Zone);
        Button? tabStop=null;
        const string keys="Use arrow keys to explore. Press Enter to select.";
        var readout=chartReadout=Text("",13,Accent,true);
        readout.IsVisible=false;
        void Cell(Control item,int x,int y){item.MinHeight=(y==0?26:30)*FontScale;Grid.SetColumn(item,x);Grid.SetRow(item,y);grid.Children.Add(item);}
        int firstHour=ShowRouteActivity?2:1;
        if(ShowRouteActivity)Cell(Text("Heard",12,Accent,true),1,0);
        for(int r=0;r<bands.Length;r++)
        {
            int m=bands[r].Metres;
            Cell(Text(m+" m",13,Ink,true),0,r+1);
            if(!ShowRouteActivity)continue;
            var report=reportColumn[m]=Text("–",12,Muted,true);
            Cell(Hint(report,"Reports on your route in the last 15 minutes. A dash means no available match."),1,r+1);
        }
        if(ShowRouteActivity)
        {
            panel.Children.Add(Text((demoReports?"TEST REPORTS":"Heard on my route")+"  •  Last 15 min    /    Forecast  •  Hourly squares",13,Accent,true));
            panel.Children.Add(Text("A dash means no matching reports are available. The band may still be open.",12,Muted));
        }
        for(int i=0;i<24;i++)
        {
            var h=hours[i];
            var spokenHour=SpokenTime(h.Local,zone);
            Cell(Text(h.Local.ToString("HH"),12,i==selected?Accent:Muted,i==selected),i+firstHour,0);
            for(int j=0;j<bands.Length;j++)
            {
                int col=i,row=j;
                var value=h.Values[j];
                var cell=Btn(value switch {Outlook.First=>"★",Outlook.Possible=>"+",Outlook.Weak=>"·",_=>"–"},
                    ()=>{
                        alertTune=null;selected=col;band=row;ShowPlannerSelection();
                    });
                cell.Padding=new Thickness(0);cell.MinWidth=0;cell.MinHeight=0;
                cell.HorizontalAlignment=HorizontalAlignment.Stretch;cell.VerticalAlignment=VerticalAlignment.Stretch;
                cell.Background=value switch {Outlook.First=>Paint("007564"),Outlook.Possible=>Paint("ACE1CF"),_=>Paint("E2E9E6")};
                cell.Foreground=value==Outlook.First?Brushes.White:Paint("143638");
                cell.CornerRadius=new CornerRadius(4);
                if(i==selected && (band==j || band is null && alertTune==null && value==Outlook.First))
                {cell.BorderBrush=Paint("DD8B25");cell.BorderThickness=new Thickness(2);}
                var description=$"{h.Local:ddd dd MMM HH:mm zzz} • {bands[j].Metres} m • {(plan==null?value.ToString():ModelLabel(value))}";
                Hint(cell,description+"\n"+(plan==null?bands[j].Reason+"\nSample only.":plan.Explain(i,j)+"\nExperimental monthly estimate."));
                var rating=value==Outlook.Unrated?"Unrated":ModelLabel(value);
                // Enter clears a temporary alert tune, so preview the dial Enter will select.
                var tuning=SpokenBandDial(bands[j],Station.Mode);
                Avalonia.Automation.AutomationProperties.SetName(cell,$"{bands[j].Metres} metres. {spokenHour}. {tuning}. {rating}.");
                var source=plan==null?"Sample only.":"Experimental prediction.";
                Avalonia.Automation.AutomationProperties.SetHelpText(cell,source+" Press Enter to select.");
                cells[col,row]=cell;
                cell.IsTabStop=false;
                if(col==selected && (band==row || band==null && value==Outlook.First))tabStop=cell;
                cell.GotFocus+=(_,_)=>
                {
                    if(tabStop!=null)tabStop.IsTabStop=false;
                    (tabStop=cell).IsTabStop=true;
                    cell.BorderBrush=value==Outlook.First?Paint("FFDB73"):Paint("123751");
                    cell.BorderThickness=new Thickness(3);
                    readout.Text=$"{bands[row].Metres} m  •  {h.Local:ddd HH:mm}  •  {(value==Outlook.Unrated?"Unrated":ModelLabel(value))}";
                    readout.IsVisible=true;
                    Dispatcher.UIThread.Post(()=>{if(cell.IsFocused)cell.BringIntoView();},DispatcherPriority.Loaded);
                };
                cell.LostFocus+=(_,_)=>
                {
                    readout.IsVisible=false;
                    cell.BorderBrush=Paint("DD8B25");
                    cell.BorderThickness=new Thickness(col==selected && (band==row ||
                        band==null && alertTune==null && value==Outlook.First)?2:0);
                };
                cell.KeyDown+=(_,e)=>
                {
                    if(e.KeyModifiers!=KeyModifiers.None)return;
                    var (x,y)=e.Key switch
                    {
                        Key.Left=>(col-1,row), Key.Right=>(col+1,row),
                        Key.Up=>(col,row-1), Key.Down=>(col,row+1),
                        Key.Home=>(0,row), Key.End=>(23,row), _=>(-1,-1)
                    };
                    if(x<0 || x>=24 || y<0 || y>=bands.Length)return;
                    e.Handled=true;
                    var target=cells[x,y];
                    if(!ShowRouteActivity)
                    {
                        target.Focus(NavigationMethod.Directional);
                        return;
                    }
                    var label=Avalonia.Automation.AutomationProperties.GetName(target)!;
                    FocusPlannerCell(target,WithPlannerEvidence(label,bands[y].Metres,Station.Mode),
                        Avalonia.Automation.AutomationProperties.GetHelpText(target),NavigationMethod.Directional);
                };
                Cell(cell,i+firstHour,j+1);
            }
        }
        // A fallback cell allows Tab navigation but is not a recommended band.
        chartEntry=alertTune!=null && band==null?null:tabStop;
        (tabStop??=cells[selected,0]).IsTabStop=true;
        var legend=plan==null?"★ First    + Possible    · Less likely    – Unrated":"★ Try first    + Also worth trying    · Weaker   •   Even a star can be quiet";
        panel.Children.Add(Text($"{legend}    /    {hours[0].Local:dd MMM} – {hours[23].Local:dd MMM}",12,Muted));
        panel.Children.Add(Text(keys,13,Accent,true));
        panel.Children.Add(new ScrollViewer{Content=grid,Padding=new Thickness(0,0,0,16),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        return panel;
    }

    private async Task Smoke()
    {
        async Task Snap(string file)
        {
            await Task.Delay(650);
            var root=(Control)Content!;
            if(root is Border {Child:DockPanel layout} && layout.Children.Last() is ScrollViewer scroller &&
                scroller.Content is Border {Child:Control page})
            {
                var edge=page.TranslatePoint(new Avalonia.Point(page.Bounds.Width,0),scroller);
                if(edge==null || scroller.Bounds.Width-edge.Value.X<15)
                    throw new InvalidOperationException("Scrollbar overlaps page in "+file);
            }
            using var bitmap=new RenderTargetBitmap(new PixelSize((int)root.Bounds.Width,(int)root.Bounds.Height));
            bitmap.Render(root);bitmap.Save(file+".png",PngBitmapEncoderOptions.Default);
        }
        RequestedThemeVariant=ThemeVariant.Light;
        void Click(string label)
        {
            if(label is "NOAA weather" or "Band rules" && !showTools &&
                this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="More tools"))
                Click("More tools");
            var button=this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b=>b.Content as string==label)
                ??throw new InvalidOperationException("Missing smoke control: "+label);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        void ClickNamed(string label)
        {
            var button=this.GetVisualDescendants().OfType<Button>().Single(b=>
                b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)==label);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        if(!setupOpen)throw new InvalidOperationException("Setup skipped on a fresh profile");
        RenderPage();
        async Task CheckSetupTheme(ThemeVariant theme, Control focus, TextBlock label, string snapshot)
        {
            if(!focus.Focus(NavigationMethod.Tab))throw new InvalidOperationException("Cannot focus setup control");
            await Task.Delay(100);
            RequestedThemeVariant=theme;
            await Snap(snapshot);
            bool dark=theme==ThemeVariant.Dark;
            if(ActualThemeVariant!=theme || Content is not Border root ||
                root.Background is not ISolidColorBrush background ||
                background.Color!=Color.Parse(dark?"#11262B":"#EEF3F0") ||
                label.Foreground is not ISolidColorBrush ink || ink.Color!=Color.Parse(dark?"#EDF6F4":"#15363A"))
                throw new InvalidOperationException("Setup palette did not follow "+theme);
            if(FocusManager?.GetFocusedElement()!=focus || !label.IsEffectivelyVisible || TopLevel.GetTopLevel(label)!=this)
                throw new InvalidOperationException("Theme switch replaced the active setup controls");
        }
        await Snap("first-setup");
        Click("Larger text");
        await Task.Delay(200);
        var largeButton=this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Standard text");
        var setupHeading=this.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text=="Where are you listening?");
        await CheckSetupTheme(ThemeVariant.Dark,largeButton,setupHeading,"large-setup-dark");
        await CheckSetupTheme(ThemeVariant.Light,largeButton,setupHeading,"large-setup-light");
        if(LocalInstallation.Supported && !Voacap.Included && !Bundled)
        {
            var pendingPicker=ChooseInstallation(null);
            await Task.Delay(250);
            var picker=OwnedWindows.Single(w=>w.Title=="Connect VOACAPL");
            var path=picker.GetVisualDescendants().OfType<TextBox>().First(t=>t.IsEffectivelyVisible);
            path.Text="Example";
            path.Focus(NavigationMethod.Tab);
            foreach(var theme in new[]{ThemeVariant.Dark,ThemeVariant.Light})
            {
                RequestedThemeVariant=theme;
                await Task.Delay(200);
                if(picker.ActualThemeVariant!=theme || picker.Background is not ISolidColorBrush bg ||
                    bg.Color!=Color.Parse(theme==ThemeVariant.Dark?"#11262B":"#EEF3F0") ||
                    path.Text!="Example" || !path.IsFocused)
                    throw new InvalidOperationException("Theme switch disrupted model setup");
            }
            picker.Close();
            await pendingPicker;
        }
        Click("Standard text");
        await Task.Delay(200);
        void CheckPracticeFocus()
        {
            if(listeningDial==null || FocusManager?.GetFocusedElement()!=listeningDial ||
                Avalonia.Automation.AutomationProperties.GetName(listeningDial)?.Contains("Sample only. Made-up conditions.")!=true)
                throw new InvalidOperationException("Practice dial lost focus or its spoken sample warning");
        }
        this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Explore sample").Focus(NavigationMethod.Tab);
        Click("Explore sample");await Snap("widget");
        CheckPracticeFocus();
        bool HasLabel(string label)=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==label);
        if(!HasLabel($"Example grid  •  {Station.Grid.ToUpperInvariant()}"))
            throw new InvalidOperationException("Sample location must be identified");
        if(!prefs.NeedsSetup || prefs.Experimental || plan!=null)throw new InvalidOperationException("Sample bypass");
        if(Environment.GetCommandLineArgs().Contains("--test-model"))await OpenExperiment(true);
        Click(HasModel?"Set up predictions":"Finish setup");await Task.Delay(250);
        var setupGrid=this.GetVisualDescendants().OfType<TextBox>()
            .Single(t=>Avalonia.Automation.AutomationProperties.GetName(t)=="Location code (Maidenhead grid)");
        var setupBoxes=this.GetVisualDescendants().OfType<ComboBox>();
        var setupCountry=setupBoxes.Single(c=>c.Items.Contains("Canada"));
        var setupZone=setupBoxes.Single(c=>c.Items.Contains("America/Halifax"));
        var verified=this.GetVisualDescendants().OfType<CheckBox>().Single();
        var submit=this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string is "Show my prediction" or "Save and use sample");
        if(submit.IsEnabled || verified.IsEnabled || !string.IsNullOrEmpty(setupGrid.Text) || setupCountry.SelectedIndex!=-1)
            throw new InvalidOperationException("Preconfirmed setup");
        setupGrid.Text="FN02";await Task.Delay(220);
        if(setupCountry.SelectedIndex!=-1 || !this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith("Border cell")==true))
            throw new InvalidOperationException("Border cell requires manual country");
        setupCountry.SelectedItem="United States";
        verified.IsChecked=true;
        var confirmation=(TextBlock)verified.Content!;
        await CheckSetupTheme(ThemeVariant.Dark,verified,confirmation,"confirmed-dark");
        await CheckSetupTheme(ThemeVariant.Light,verified,confirmation,"confirmed-light");
        if(setupGrid.Text!="FN02" || setupCountry.SelectedItem as string!="United States" ||
            verified.IsChecked!=true || !submit.IsEnabled)
            throw new InvalidOperationException("Theme switch changed setup choices");
        Click("Find my town or city");await Task.Delay(200);
        Click("Back to setup");
        if(setupGrid.Text!="FN02" || verified.IsChecked!=true)throw new InvalidOperationException("Cancelled search changed setup");
        setupZone.SelectedItem="UTC";
        Click("Find my town or city");await Task.Delay(200);
        var townQuery=this.GetVisualDescendants().OfType<TextBox>()
            .Single(t=>Avalonia.Automation.AutomationProperties.GetName(t)=="Town or city");
        townQuery.Text="Halifax";
        Click("Search");
        Button? Halifax()=>this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Halifax, Nova Scotia, Canada, grid FN84");
        for(int i=0;i<100 && Halifax()==null;i++)await Task.Delay(100);
        var result=Halifax()??throw new InvalidOperationException("Missing Halifax");
        await CheckSetupTheme(ThemeVariant.Dark,result,(TextBlock)result.Content!,"town-dark");
        await CheckSetupTheme(ThemeVariant.Light,result,(TextBlock)result.Content!,"town-light");
        if(townQuery.Text!="Halifax" || Halifax()!=result || setupZone.SelectedItem as string!="UTC")
            throw new InvalidOperationException("Theme switch lost town search or manual time zone");
        await Snap("town-search");
        (Halifax()??throw new InvalidOperationException("Missing Halifax")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Snap("town-grid");
        if(setupGrid.Text!="FN84" || submit.IsEnabled || !verified.IsEnabled || verified.IsChecked==true ||
            !HasLabel("Check the country and clock, then tick the box above.") ||
            setupCountry.SelectedItem as string!="Canada" || setupZone.SelectedItem as string!="America/Halifax")
            throw new InvalidOperationException("Town selection must require confirmation");
        verified.IsChecked=true;
        if(!submit.IsEnabled)throw new InvalidOperationException("Confirmed town blocked");
        setupCountry.SelectedItem="United States";
        if(submit.IsEnabled || verified.IsChecked==true)throw new InvalidOperationException("Country correction retained confirmation");
        verified.IsChecked=true;
        setupZone.SelectedItem="America/New_York";
        if(submit.IsEnabled || verified.IsChecked==true || setupCountry.SelectedItem as string!="United States")
            throw new InvalidOperationException("Town correction lost or retained confirmation");
        verified.IsChecked=true;
        setupGrid.Text="FN84xx9";await Task.Delay(220);
        if(submit.IsEnabled || verified.IsChecked==true || setupCountry.SelectedIndex!=-1 || setupZone.SelectedItem as string!="UTC")
            throw new InvalidOperationException("Invalid grid retained confirmation");
        setupGrid.Text="fn84tl";await Task.Delay(220);
        setupCountry.SelectedItem="Canada";
        setupZone.SelectedItem="UTC";
        verified.IsChecked=true;
        setupZone.SelectedItem="America/Halifax";await Task.Delay(200);
        if(submit.IsEnabled || verified.IsChecked==true)throw new InvalidOperationException("Time zone change kept confirmation");
        verified.IsChecked=true;await Snap("setup-ready");
        if(!submit.IsEnabled)throw new InvalidOperationException("Ready setup blocked");
        var beforePractice=prefs.Station;
        Click("Explore sample");await Task.Delay(250);
        if(!prefs.NeedsSetup || prefs.Station!=beforePractice || setupDraft?.Grid!="fn84tl")
            throw new InvalidOperationException("Practice must leave setup unfinished");
        Click(HasModel?"Set up predictions":"Finish setup");await Task.Delay(250);
        verified=this.GetVisualDescendants().OfType<CheckBox>().Single();
        submit=this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string is "Show my prediction" or "Save and use sample");
        if(submit.IsEnabled || verified.IsChecked==true || !verified.IsEnabled ||
            this.GetVisualDescendants().OfType<TextBox>().Single(t=>
                Avalonia.Automation.AutomationProperties.GetName(t)=="Location code (Maidenhead grid)").Text!="fn84tl" ||
            !this.GetVisualDescendants().OfType<ComboBox>().Any(c=>c.SelectedItem as string=="America/Halifax"))
            throw new InvalidOperationException("Restore setup draft without implicit confirmation");
        verified.IsChecked=true;
        if(!HasModel)submit.Focus(NavigationMethod.Tab);
        Click((string)submit.Content!);await Task.Delay(200);
        var firstProfile=store.Read();
        if(setupOpen || firstProfile.NeedsSetup || firstProfile.Station is not
            {Grid:"FN84TL",Country:"Canada",Zone:"America/Halifax",Qualification:"Listen only",Callsign:""} ||
            firstProfile.Noaa || firstProfile.Ft8 || firstProfile.Rbn || firstProfile.Alerts ||
            firstProfile.Experimental!=HasModel)
            throw new InvalidOperationException("First profile validation");
        if(!HasModel)
        {
            if(plan!=null || calculation!=null || prefs.Experimental || !HasLabel(SampleMessage) ||
                this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string is "Use predictions" or "Compare antennas"))
                throw new InvalidOperationException("Practice build offered model controls.");
            await Snap("missing-model");
            CheckPracticeFocus();
            Click("Heard recently");await Task.Delay(160);
            if(this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string is "Turn on alerts" or "Preview alert"))
                throw new InvalidOperationException("Practice build offered forecast alerts.");
            Click("‹  Planner");await Task.Delay(150);
        }
        if(Environment.GetCommandLineArgs().Contains("--test-model"))
        {
            async Task Ready()
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
                while(calculation!=null)await Task.Delay(30,timeout.Token);
                if(plan?.Hours.Length!=24 || !store.Read().Experimental)
                    throw new InvalidOperationException(modelProblem??"No model forecast.");
            }
            await Ready();await Snap("forecast");
            if(!HasLabel("Your grid  •  FN84TL") || !HasLabel("Listen for London, UK") || !HasLabel("Distant"))
                throw new InvalidOperationException("First dashboard needs a receiving location and destination");
            void CheckDial(string mode)
            {
                var pick=band??Array.IndexOf(plan!.Hours[selected].Values,Outlook.First);
                var dial=ExperimentalPlan.Bands[pick].Dial(mode);
                var labels=this.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text).ToArray();
                if(!labels.Contains(dial.Replace(" "," MHz ")) || !labels.Contains(Listening.TuningTip(mode,dial)) ||
                    !labels.Contains("Predictions  •  Experimental") || labels.Contains(Range(ExperimentalPlan.Bands[pick])))
                    throw new InvalidOperationException("Listening summary and mode instructions");
            }
            CheckDial(Station.Mode);
            Click("More tools");await Snap("tools");
            Click("Hide tools");await Task.Delay(180);
            var initialPlan=plan!;
            var savedPreferences=prefs;
            demoReports=true;
            prefs=prefs with {Rbn=true,Ft8=true,RouteOnly=true};
            RenderPage();
            var stamp=SessionNow;
            BandActivity[] examples=[new(20,stamp.AddMinutes(-4),stamp.AddMinutes(-2)),new(40,stamp.AddMinutes(-1),null),new(15,null,stamp.AddMinutes(-7))];
            DrawRouteActivity(examples,true,"",true);
            await Snap("bands-example");
            int top=ExperimentalPlan.Bands[Array.IndexOf(initialPlan.Hours[0].Values,Outlook.First)].Metres;
            var other=top==20?40:20;
            DrawRouteActivity([new(top,stamp.AddMinutes(-3),stamp.AddMinutes(-2))],true,"",true);
            await Snap("agreement");
            if(displayedAdvice?.Cue!=ListeningCue.FirstHeard || plan!=initialPlan)throw new InvalidOperationException("Band match");
            DrawRouteActivity([new(other,stamp.AddMinutes(-1),null)],true,"",true);
            await Snap("alternative");
            if(displayedAdvice?.Metres!=other || plan!=initialPlan)throw new InvalidOperationException("Other band");
            DrawRouteActivity([],true,"",true);
            if(displayedAdvice?.Cue!=ListeningCue.NoReports)throw new InvalidOperationException("Empty route");
            DrawRouteActivity([],false,"",true);
            if(adviceCard!.IsVisible || displayedAdvice!=null)throw new InvalidOperationException("Unavailable feeds");
            TogglePlanner();
            selected=4;RenderPage();
            DrawRouteActivity(examples,true,"",true);
            await Snap("bands-planner");
            if(displayedAdvice!=null)throw new InvalidOperationException("Future advice");
            if(reportColumn[20].Text!="FT8 + RBN" || reportColumn[40].Text!="FT8" ||
                reportColumn[15].Text!="RBN" || plan!=initialPlan)throw new InvalidOperationException("Observed band markers");
            DrawRouteActivity([],true,"",true);
            if(reportColumn.Values.Any(v=>v.Text!="–"))throw new InvalidOperationException("Stale route marker");
            demoReports=false;
            TogglePlanner();prefs=savedPreferences;Save();RenderPage();await Task.Delay(250);
            Click("Heard recently");await Snap("activity");
            if(store.Read().Alerts || alertTimer.IsEnabled)throw new InvalidOperationException("Alerts require opt-in");
            Click("Preview alert");await Task.Delay(650);
            if(notice?.Content is not Control noticeBody || notice.ShowActivated || !previewing || store.Read().LastAlertUtc!=null)
                throw new InvalidOperationException("Alert preview");
            var previewLabels=noticeBody.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text).ToArray();
            void CheckSpeech(Control body,string kind)
            {
                var stop=body.GetVisualDescendants().OfType<ReadingText>().First(t=>t.Focusable);
                var name=Avalonia.Automation.AutomationProperties.GetName(stop)??"";
                if(readNotice==null || !name.Contains(kind) || !name.Contains("megahertz") || name.Contains("MHz") ||
                   !name.Contains("Experimental") || !name.Contains("Escape to dismiss"))
                    throw new InvalidOperationException("Missing keyboard notice details: "+name);
            }
            CheckSpeech(noticeBody,"Preview. Alert.");
            if(SpokenNotice("Try 20 m now  •  SSB voice",true)!="Try 20 metres, SSB voice" ||
                SpokenNotice("Try 20 m now  •  SSB voice")!="Try 20 metres now, SSB voice")
                throw new InvalidOperationException("Expired speech must distinguish earlier advice");
            if(!previewLabels.Contains(Listening.ExampleDial(20,Station.Mode)) ||
                !previewLabels.Any(t=>t?.Contains("Example report via FT8.")==true && t.Contains("Band only")) ||
                !previewLabels.Any(t=>t?.Contains("Experimental forecast")==true))
                throw new InvalidOperationException("Preview needs a listening dial, mode caveat and forecast label");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)noticeBody.Bounds.Width,(int)noticeBody.Bounds.Height)))
            {
                bitmap.Render(noticeBody);bitmap.Save("alert-preview.png",PngBitmapEncoderOptions.Default);
            }
            void DismissAlert()
            {
                var dismiss=notice!.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Dismiss");
                dismiss.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            DismissAlert();
            if(store.Read().History!=null)throw new InvalidOperationException("Preview entered history");
            Click("Turn on alerts");await Snap("alerts");
            if(!store.Read().Alerts || prefs.RouteModeOnly || alertTimer.IsEnabled || prefs.Ft8 || prefs.Rbn)
                throw new InvalidOperationException("Alert enabled a feed");
            var routeFilter=this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Content as string=="Only when my mode is heard");
            void ToggleRouteFilter()
            {
                routeFilter.IsChecked=routeFilter.IsChecked!=true;
                routeFilter.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            ToggleRouteFilter();
            if(!store.Read().RouteModeOnly || prefs.FavouriteModeOnly || prefs.Ft8 || prefs.Rbn ||
                ForecastAlertsEnabled || alertState?.Text?.Contains("Only FT8 and CW")!=true)
                throw new InvalidOperationException("Route filter failed to pause independently");
            routeFilter.BringIntoView();await Snap("route-mode-filter");
            ToggleRouteFilter();
            if(store.Read().RouteModeOnly || !ForecastAlertsEnabled)
                throw new InvalidOperationException("Current route did not return to band alerts");
            testAlert=true;
            var utcNow=SessionNow;
            int khz=Privileges.Allocation(top).Ranges[0].LowHz/1000+10;
            var packet=System.Text.Json.JsonSerializer.Serialize(new {
                locations=new[]{new {call="TX",source="callbook",grid="IO91"},new {call="RX",source="skimmer",grid="FN84"}},
                spots=new[]{new {dxcall="TX",mode="CW",band=$"{top}M",freq=khz,age=3,skimmers=new[]{new {call="RX"}}}}
            });
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),utcNow,utcNow);
            prefs=prefs with {Rbn=true};
            RenderPage();
            CheckAlerts();
            await Task.Delay(500);
            if(notice==null || previewing || store.Read().LastAlertUtc==null || plan!=initialPlan)
                throw new InvalidOperationException("Simulated match must alert without changing forecast");
            DismissAlert();
            CheckAlerts();
            if(notice!=null)throw new InvalidOperationException("Duplicate alert after dismissal");
            var savedAlert=store.Read();
            if(savedAlert.History is not [{Outcome:AlertOutcome.Dismissed,Sources:"RBN",First:true}] ||
                savedAlert.History[0].Metres!=top || savedAlert.History[0].When!=savedAlert.LastAlertUtc)
                throw new InvalidOperationException("Dismissed alert history");
            var earlier=new AlertEntry(savedAlert.History[0].When.AddHours(-1),other,"London, UK","FT8",false,false);
            prefs=prefs with {History=[savedAlert.History[0],earlier]};
            ShowNotice(new(ListeningCue.AlternativeHeard,other,$"Another forecast pick  •  {other} m heard via FT8",
                "This example checks the automatic timeout."){Sources="FT8"},false,earlier.When);
            Click("Alert history");
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                while(notice!=null)await Task.Delay(150,limit.Token);
            await Snap("history");
            if(store.Read().History is not [{Outcome:AlertOutcome.Dismissed},{Outcome:AlertOutcome.TimedOut}])
                throw new InvalidOperationException("Automatic timeout history");
            var retry=store.Read().History!.Select(a=>RetryWindow.Find(initialPlan,a.Metres,SessionNow))
                .LastOrDefault(w=>w!=null);
            if(retry!=null)
            {
                var view=this.GetVisualDescendants().OfType<Button>().Last(b=>b.Content as string=="View");
                snapshot=null;
                view.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Snap("retry-planner");
                if(selected!=retry.Start || band!=retry.Row || !prefs.Expanded || plan!=initialPlan ||
                    store.Read().LastAlertUtc!=savedAlert.LastAlertUtc)
                    throw new InvalidOperationException("Retry planner navigation");
                TogglePlanner();await Task.Delay(250);
                Click("Heard recently");await Task.Delay(250);Click("Alert history");await Task.Delay(250);
            }
            // Force a future retry in the isolated profile, independent of time of day.
            var simulated=initialPlan.Readings.Select((r,i)=>{
                var levels=(double[])r.SnrDb.Clone();
                levels[ExperimentalPlan.Column(Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other))]=i==2?55:10;
                return r with {SnrDb=levels};
            }).ToArray();
            plan=initialPlan with {Readings=simulated};
            DrawHistory();await Task.Delay(250);
            void ScheduleLast()=>this.GetVisualDescendants().OfType<Button>().Last(b=>b.Content as string=="Remind me")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            ScheduleLast();await Snap("reminder");
            var scheduled=store.Read().Reminders!.Single();
            if(scheduled.Metres!=other || scheduled.DueUtc!=plan.Hours[2].Local)throw new InvalidOperationException("Wrong reminder");
            Click("Cancel reminder");await Task.Delay(250);
            if(store.Read().Reminders!=null)throw new InvalidOperationException("Reminder cancellation");
            ScheduleLast();
            CheckReminders(scheduled.DueUtc.AddSeconds(-1));
            if(notice!=null)throw new InvalidOperationException("Early reminder");
            if(scheduled.Route!=ReceptionRoute.For(Station))throw new InvalidOperationException("Missing saved route");
            var testSignal=System.Text.Json.JsonSerializer.Serialize(new {
                locations=new[]{new {call="TX",source="callbook",grid="IO91"},new {call="RX",source="skimmer",grid="FN84"}},
                spots=new[]{new {dxcall="TX",mode="CW",band=$"{other}M",
                    freq=Privileges.Allocation(other).Ranges[0].LowHz/1000+10,age=5,skimmers=new[]{new {call="RX"}}}}
            });
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal),scheduled.DueUtc,scheduled.DueUtc);
            CheckReminders(scheduled.DueUtc);
            await Task.Delay(450);
            if(!showingReminder || notice?.Content is not Control reminderBody || store.Read().Reminders!=null)
                throw new InvalidOperationException("Scheduled reminder missing");
            CheckSpeech(reminderBody,"Reminder.");
            using(var picture=new RenderTargetBitmap(new PixelSize((int)reminderBody.Bounds.Width,(int)reminderBody.Bounds.Height)))
            {
                bool Has(string value)=>notice!.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains(value)==true);
                if(store.Read().History?.Length!=2 || !Has($"Reports support {other} m  •  RBN"))throw new InvalidOperationException("Reminder route evidence");
                picture.Render(reminderBody);picture.Save("reminder-popup.png",PngBitmapEncoderOptions.Default);
                var otherTime=SessionNow;
                snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),otherTime,otherTime);
                await Task.Delay(2200);
                if(!Has($"If quiet, try {top} m") || !Has("via RBN") || Has("Reports support") || !Has("Band only • SSB voice unconfirmed") ||
                    !Has(Listening.ExampleDial(top,Station.Mode)) || notice?.Content!=reminderBody)
                    throw new InvalidOperationException("Other-band reminder suggestion");
                picture.Render(reminderBody);picture.Save("reminder-alternative.png",PngBitmapEncoderOptions.Default);
                snapshot=new HamQth(SessionNow,[]);
                await Task.Delay(2200);
                if(!Has("No matching reports") || Has("Reports support") || Has("If quiet, try") || Has("Band only") || Has("Band and mode match"))throw new InvalidOperationException("Stale reminder evidence");
                picture.Render(reminderBody);picture.Save("reminder-quiet.png",PngBitmapEncoderOptions.Default);
                snapshot=null;
            }
            DismissAlert();
            CheckReminders(scheduled.DueUtc.AddSeconds(1));
            if(notice!=null || store.Read().LastAlertUtc!=savedAlert.LastAlertUtc || store.Read().History is not
                [{ReminderBands:[var originalBand],Metres:var suggested,Sources:"RBN",Outcome:AlertOutcome.Dismissed},_,_] ||
                originalBand!=other || suggested!=top)
                throw new InvalidOperationException("Missing or repeated suggestion, or changed alert cooldown");
            var check=historyChecks.Single();
            if(check.Status.Text!="Waiting for recent reports")throw new InvalidOperationException("Offline history");
            await Snap("suggestion-history");
            var profileBefore=System.Text.Json.JsonSerializer.Serialize(store.Read());
            var reportTime=SessionNow;
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),reportTime,reportTime);
            UpdateReports();
            if(check.Status.Text!=$"Try {top} m now  •  RBN in the last 15 min")
                throw new InvalidOperationException("Missing fresh suggestion check");
            await Snap("suggestion-now");
            snapshot=new HamQth(SessionNow,[]);
            UpdateReports();
            if(check.Status.Text!=$"No {top} m reports in the last 15 min" ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=profileBefore)
                throw new InvalidOperationException("Suggestion check retained old evidence or rewrote history");
            await Snap("suggestion-quiet");
            prefs=prefs with {Alerts=false};
            SyncAlertTimer();
            var beforeModeWatch=prefs;
            prefs=prefs with {Station=Station with {Mode="CW"}};
            DrawHistory();await Task.Delay(150);
            var cwOnly=this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Content as string=="Only when CW is heard");
            cwOnly.IsChecked=true;
            cwOnly.BringIntoView();await Snap("return-mode-filter");
            Click("Alert me once");await Task.Delay(200);
            ComboBox ModeSelector()=>this.GetVisualDescendants().OfType<ComboBox>().Single(c=>
                Avalonia.Automation.AutomationProperties.GetName(c)==$"Alert mode for {top} metres from London, UK");
            var savedCw=store.Read();
            if(ModeSelector().SelectedItem as string!="CW")throw new InvalidOperationException("Missing pending CW mode");
            ModeSelector().SelectedItem="FT8";await Task.Delay(200);
            var pausedFt8=store.Read();
            if(pausedFt8.History![0].Watch is not {RequiredMode:"FT8",WaitingForGap:true} ||
                pausedFt8.History[0].Watch!.Route!=savedCw.History![0].Watch!.Route ||
                pausedFt8.LastAlertUtc!=savedCw.LastAlertUtc || pausedFt8.Station!=savedCw.Station ||
                pausedFt8.Ft8 || pendingStatuses.Single().Status.Text!="Paused. Turn on FT8.")
                throw new InvalidOperationException("Editing pending mode changed station, route, feed or cooldown");
            ModeSelector().SelectedItem="Any mode";await Task.Delay(180);
            if(store.Read().History![0].Watch is not {RequiredMode:null,WaitingForGap:false})
                throw new InvalidOperationException("Pending mode did not return to any report");
            ModeSelector().SelectedItem="CW";await Task.Delay(180);
            ModeSelector().BringIntoView();await Snap("pending-mode");
            prefs=store.Read() with {Station=beforeModeWatch.Station};
            if(prefs.History![0].Watch is not {RequiredMode:"CW",WaitingForGap:false})
                throw new InvalidOperationException("Saved CW watch lost its mode");
            var waitingProfile=prefs;
            var savedBeforePreview=System.Text.Json.JsonSerializer.Serialize(store.Read());
            var checkAt=SessionNow;
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet.Replace("CW","RTTY")),checkAt,checkAt);
            RefreshRouteActivity();
            var pendingRow=pendingStatuses.Single();
            if(pendingRow.Evidence.Text!="Band only • no CW report")
                throw new InvalidOperationException("RTTY looked like a pending CW match");
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),checkAt,checkAt);
            var detection=snapshot.Signals.Single();
            snapshot=snapshot with {Signals=[detection with {Utc=waitingProfile.History[0].Watch!.After}]};
            RefreshRouteActivity();
            if(pendingRow.Evidence.Text!="Match • CW via RBN" || pendingRow.Status.Text?.Contains("too old")!=true)
                throw new InvalidOperationException("Earlier CW report shown as eligible");
            snapshot=snapshot with {Signals=[detection with {Utc=checkAt}]};
            RefreshRouteActivity();
            if(pendingRow.Status.Text?.Contains("quiet until")!=true || pendingRow.Evidence.Text!="Match • CW via RBN")
                throw new InvalidOperationException("Missing quiet period for pending CW match");
            pendingRow.Status.BringIntoView();await Snap("pending-reports");
            prefs=prefs with {Station=Station with {Destination="Custom",CustomGrid="JN18",CustomName="Paris"}};
            RefreshRouteActivity();
            if(pendingRow.Evidence.Text!="Match • CW via RBN" || pendingRow.Status.Text!="Paused until you return to this route.")
                throw new InvalidOperationException("Pending evidence followed the dashboard route");
            prefs=waitingProfile;
            snapshot=snapshot with {AsOf=checkAt.AddMinutes(-4)};
            RefreshRouteActivity();
            if(pendingRow.Evidence.Text!="RBN unavailable" || notice!=null ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=savedBeforePreview)
                throw new InvalidOperationException("Pending preview retained stale reports or changed the alert");
            var futureReport=SessionNow.AddMinutes(31);
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet.Replace("CW","RTTY")),futureReport,futureReport);
            if(CheckReturns(futureReport))throw new InvalidOperationException("RTTY triggered a CW-only alert");
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),futureReport,futureReport);
            if(!CheckReturns(futureReport) || store.Read().History![0] is not {Watch:null,Returned.Mode:"CW"})
                throw new InvalidOperationException("Filtered one-time alert missed CW");
            DismissAlert();
            if(CheckReturns(futureReport.AddSeconds(1)))throw new InvalidOperationException("Repeated CW alert");
            prefs=beforeModeWatch;Save();snapshot=new HamQth(SessionNow,[]);
            DrawHistory();await Task.Delay(150);
            Click("Alert me once");await Snap("return-watch");
            ScheduleLast();await Snap("pending");
            if(HistoryLabel()!="Alert history  •  2 pending" || pendingStatuses.Count!=1 ||
                !pendingStatuses[0].Status.Text!.Contains("quiet until") || Pending.Length!=1)
                throw new InvalidOperationException("Combined pending items or quiet period");
            var pendingProfile=prefs;
            if(ModeSelector().SelectedItem as string!="Any mode")throw new InvalidOperationException("Missing unfiltered pending mode");
            prefs=prefs with {Rbn=false};
            RefreshRouteActivity();
            if(pendingStatuses[0].Status.Text!="Paused. Turn on FT8 or RBN.")
                throw new InvalidOperationException("Pending alert needs an enabled feed");
            prefs=pendingProfile with {Station=Station with {Grid="QF56"}};
            RefreshRouteActivity();
            if(pendingStatuses[0].Status.Text!="Paused until you return to this route.")
                throw new InvalidOperationException("Pending alert on another route");
            prefs=pendingProfile;
            RefreshRouteActivity();
            Click("‹  Heard recently");await Task.Delay(250);
            Click("‹  Planner");await Snap("dashboard-pending");
            var why=this.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text=="Why this band?");
            var whyBottom=why.TranslatePoint(new Avalonia.Point(0,why.Bounds.Height),this)!.Value.Y;
            if(whyBottom>Bounds.Height || dashboardPending!.TranslatePoint(default,this)!.Value.Y<whyBottom)
                throw new InvalidOperationException("Pending items displaced the listening guidance");
            bool InSummary(string value)=>dashboardPending?.GetVisualDescendants().OfType<TextBlock>()
                .Any(t=>t.Text==value)==true;
            if(!InSummary($"{other} m  •  {scheduled.Destination}") ||
                !InSummary(ReminderTime(scheduled)) || !InSummary("1 one-time alert  •  None paused"))
                throw new InvalidOperationException("Missing dashboard pending summary");
            var manageButton=dashboardPending!.GetVisualDescendants().OfType<Button>().Single(b=>b.IsVisible);
            UpdateCountdown(scheduled.DueUtc.AddMinutes(-75));
            if(!InSummary("Next reminder in 1 hr 15 min"))throw new InvalidOperationException("Countdown hours");
            UpdateCountdown(scheduled.DueUtc.AddSeconds(-20));
            if(!InSummary("Reminder in under a minute") ||
                dashboardPending?.GetVisualDescendants().OfType<Button>().Single(b=>b.IsVisible)!=manageButton)
                throw new InvalidOperationException("Countdown refresh replaced controls");
            var demoProfile=prefs;
            prefs=prefs with {Rbn=false};
            RefreshDashboardPending();await Task.Delay(150);
            if(!InSummary("1 one-time alert  •  1 paused") || !InSummary("Live reports are off. Turn on FT8 or RBN."))
                throw new InvalidOperationException("Disabled feeds pause dashboard alerts");
            var otherRoute=demoProfile.History![0] with {Destination="Sydney, Australia",
                Watch=demoProfile.History[0].Watch! with {DestinationMode="Custom",CustomGrid="QF56",
                    Route=ReceptionRoute.For(Station with {Destination="Custom",CustomGrid="QF56"})}};
            prefs=demoProfile with {History=[otherRoute,..demoProfile.History]};
            RefreshDashboardPending();await Snap("dashboard-paused");
            if(!InSummary("2 one-time alerts  •  1 paused") || !InSummary("Switch back to the saved route to resume."))
                throw new InvalidOperationException("Mixed dashboard pause count");
            var mixedProfile=prefs;
            var summaryBefore=System.Text.Json.JsonSerializer.Serialize(store.Read());
            var matchStamp=SessionNow;
            var londonSignal=detection with {Utc=matchStamp};
            var sydneySignal=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet.Replace("IO91","QF56")),
                matchStamp,matchStamp).Signals.Single() with {Utc=matchStamp};
            var cwSydney=otherRoute with {Watch=otherRoute.Watch! with {RequiredMode="CW"}};
            prefs=demoProfile with {History=[cwSydney,..demoProfile.History]};
            snapshot=new HamQth(matchStamp,[londonSignal,londonSignal,sydneySignal with {Mode="RTTY"}]);
            RefreshDashboardPending();await Task.Delay(150);
            if(!InSummary("1 of 2 matched • last 15 min") || pendingReasons?.Text?.Contains("quiet until")!=true)
                throw new InvalidOperationException("Dashboard counted duplicate reports or the wrong mode");
            var stableSummary=dashboardPending!.Child;
            snapshot=new HamQth(matchStamp,[londonSignal,sydneySignal]);
            UpdateReports();await Snap("dashboard-pending-reports");
            if(!InSummary("2 of 2 matched • last 15 min") || pendingReasons?.Text?.Contains("1 on another route")!=true ||
                pendingReasons.Text?.Contains("1 quiet until")!=true || dashboardPending.Child!=stableSummary || viewMatches?.IsVisible!=true)
                throw new InvalidOperationException("Dashboard missed a paused match or replaced pending controls");
            Click("View matches");await Snap("matching-alerts");
            if(!matchesOnly || matchListStatus?.Text!="2 of 2 matched" || historyChecks.Count!=0 ||
                pendingStatuses.Count(x=>x.Row.IsEffectivelyVisible)!=2 ||
                this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string is "Cancel reminder" or "Clear history"))
                throw new InvalidOperationException("Matching alerts included history or missed a paused route");
            snapshot=new HamQth(matchStamp,[londonSignal,sydneySignal with {Mode="RTTY"}]);
            UpdateReports();await Task.Delay(150);
            if(matchListStatus.Text!="1 of 2 matched" ||
                pendingStatuses.Single(x=>x.Row.IsEffectivelyVisible).Entry.Destination!="London, UK")
                throw new InvalidOperationException("Matching list retained the wrong mode");
            snapshot=new HamQth(matchStamp,[]);
            UpdateReports();
            if(matchListStatus.Text!="No recent matches." || pendingStatuses.Any(x=>x.Row.IsVisible))
                throw new InvalidOperationException("Matching list retained expired reports");
            snapshot=new HamQth(matchStamp,[sydneySignal]);
            UpdateReports();await Task.Delay(150);
            if(pendingStatuses.Single(x=>x.Row.IsEffectivelyVisible).Entry!=cwSydney)
                throw new InvalidOperationException("Paused match did not reappear");
            snapshot=snapshot with {AsOf=matchStamp.AddMinutes(-4)};
            UpdateReports();
            if(matchListStatus.Text!="Matching reports unavailable." || pendingStatuses.Any(x=>x.Row.IsVisible))
                throw new InvalidOperationException("Matching list retained stale reports");
            Click("Show all");await Task.Delay(150);
            if(matchesOnly || historyChecks.Count==0 || pendingStatuses.Count(x=>x.Row.IsEffectivelyVisible)!=2)
                throw new InvalidOperationException("Show all did not restore pending alerts and history");
            Click("‹  Dashboard");await Task.Delay(180);
            snapshot=snapshot with {AsOf=matchStamp.AddMinutes(-4)};
            UpdateReports();
            if(!InSummary("Matching reports unavailable") || pendingReasons?.IsVisible!=false || viewMatches?.IsVisible!=false || notice!=null ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=summaryBefore)
                throw new InvalidOperationException("Dashboard retained stale reports or consumed an alert");
            var savedRetryPlan=plan;
            var matchedParis=cwSydney with {Destination="Paris, France",Watch=cwSydney.Watch! with {
                CustomGrid="JN18",Route=ReceptionRoute.For(Station with {Destination="Custom",CustomGrid="JN18"})}};
            var parisMatch=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet.Replace("IO91","JN18")),
                matchStamp,matchStamp).Signals.Single() with {Utc=matchStamp};
            prefs=demoProfile with {History=[matchedParis,..demoProfile.History]};
            snapshot=new HamQth(matchStamp,[londonSignal,parisMatch]);
            RefreshDashboardPending();await Task.Delay(150);
            Click("View matches");await Snap("matching-route");
            if(!PreviewLine($"Try  •  {Listening.ExampleDial(top,"CW")}") ||
                !PreviewLine($"Try  •  {Station.Mode}  •  {Listening.ExampleDial(top,Station.Mode)}") ||
                !PreviewLine($"RBN • Band only • {Station.Mode} unconfirmed") ||
                ListeningDial(40,"FT8","Try").Text!="Try  •  FT8  •  7.074 MHz USB" ||
                ListeningDial(60,"FT8","Try").Text!.Contains("MHz"))
                throw new InvalidOperationException("Matching alert dial, mode evidence or missing frequency fallback");
            if(!PreviewLine($"Will pause  •  {top} m from London, UK") ||
                !PreviewLine($"Will resume  •  {top} m CW from Paris, France (JN18)"))
                throw new InvalidOperationException("Missing matching alert switch preview");
            var switchParisMatch=$"Switch route to Paris, France (JN18) for {top} m";
            snapshot=snapshot with {AsOf=matchStamp.AddMinutes(-4)};
            ClickNamed(switchParisMatch);await Task.Delay(150);
            if(!matchesOnly || pendingStatuses.Any(x=>x.Row.IsVisible) ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=summaryBefore)
                throw new InvalidOperationException("Switched on a stale match");
            snapshot=new HamQth(matchStamp,[londonSignal,parisMatch]);
            UpdateReports();await Task.Delay(180);
            var originalPick=band;
            band=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other);
            ClickNamed(switchParisMatch);await Ready();await Snap("matching-selection");
            var matchSwitch=store.Read();
            var liveLine=alertSupport;
            bool CwConfirmed(int metres)=>alertSupport?.IsEffectivelyVisible==true &&
                alertSupport.Text?.StartsWith($"TEST • Band and mode match • CW heard\n{metres} m via RBN • ")==true;
            if(!CwConfirmed(top))
                throw new InvalidOperationException("Missing selected alert mode evidence");
            snapshot=new HamQth(matchStamp,[londonSignal,parisMatch with {Mode="RTTY"}]);
            UpdateReports();
            if(alertSupport?.Text!=$"TEST • Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Wrong mode or another route confirmed CW");
            var parisOther=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal.Replace("IO91","JN18")),
                matchStamp,matchStamp).Signals.Single() with {Utc=matchStamp};
            var activeAlertPlan=plan;
            snapshot=new HamQth(matchStamp,[londonSignal,parisMatch with {Mode="RTTY"},parisOther]);
            UpdateReports();await Snap("matching-alternative");
            var tryOther=$"Try {other} m in CW on this route";
            if(!PreviewLine($"CW heard on {other} m instead") || !PreviewLine(Listening.ExampleDial(other,"CW")) ||
                alertTune!=new AlertTune(top,"CW") || plan!=activeAlertPlan || adviceCard!=null)
                throw new InvalidOperationException("Missing same-mode alternative or selection changed");
            snapshot=new HamQth(matchStamp,[parisMatch,parisOther]);
            ClickNamed(tryOther);
            if(alertAlternative?.IsVisible!=false || alertTune?.Metres!=top)
                throw new InvalidOperationException("Alternative outlasted original band's recovery");
            snapshot=new HamQth(matchStamp,[parisOther]);
            UpdateReports();
            if(alertAlternative?.IsVisible!=true)throw new InvalidOperationException("Missing alternative on quiet band");
            await Task.Delay(150);
            snapshot=new HamQth(matchStamp,[parisOther with {Utc=matchStamp.AddMinutes(-16)}]);
            ClickNamed(tryOther);
            if(alertAlternative?.IsVisible!=false || alertSupport?.Text!=$"TEST • Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Expired match still supports selected band");
            snapshot=new HamQth(matchStamp.AddMinutes(-4),[parisMatch]);
            UpdateReports();
            if(alertSupport?.Text!="TEST • Last 15 min • Reports unavailable")
                throw new InvalidOperationException("Stale feed shown as current");
            snapshot=new HamQth(matchStamp,[londonSignal,parisMatch]);
            UpdateReports();
            if(liveLine!=alertSupport || !CwConfirmed(top))
                throw new InvalidOperationException("Selected alert evidence did not recover in place");
            if(band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) || PlannerMode!="CW" ||
                matchSwitch.Station.Mode!=demoProfile.Station.Mode ||
                !PreviewLine($"From alert   •   {top} m   •   CW") || !PreviewLine(Listening.ExampleDial(top,"CW")) ||
                MatchingTune(demoProfile.History[0]).Mode!=demoProfile.Station.Mode ||
                MatchingTune(matchedParis with {Watch=matchedParis.Watch! with {RequiredMode="FT8"}}).Mode!="FT8")
                throw new InvalidOperationException("Matching alert failed to select its listening band and mode");
            TogglePlanner();await Task.Delay(180);
            if(!PreviewLine($"From alert   •   {top} m   •   CW") || plannerSummary==null ||
                Avalonia.Automation.AutomationProperties.GetName(plannerSummary)?.EndsWith("R B N. Band and mode match.")!=true)
                throw new InvalidOperationException("Lost matching alert selection when resizing planner");
            TogglePlanner();await Task.Delay(180);
            if(plannerSummary==null || Avalonia.Automation.AutomationProperties.GetName(plannerSummary) is not {} compactSpeech ||
                !compactSpeech.StartsWith($"This hour. From alert. {top} metres. ") ||
                !compactSpeech.EndsWith("R B N. Band and mode match.") ||
                !compactSpeech.Contains(Listening.ExampleDial(top,"CW").Replace("MHz","megahertz").Replace(" CW",", Morse code")))
                throw new InvalidOperationException("Compact did not announce the retained alert band and mode");
            if(historyOpen || matchesOnly || selected!=0 || Station.CustomGrid!="JN18" ||
                Station.Mode!=demoProfile.Station.Mode || matchSwitch.PreviousRoute!=RouteSelection.From(demoProfile.Station) ||
                matchSwitch.LastAlertUtc!=demoProfile.LastAlertUtc || matchSwitch.History![0].Watch!=matchedParis.Watch)
                throw new InvalidOperationException("Matching alert switch changed monitoring or missed the destination");
            var beforeBandChange=System.Text.Json.JsonSerializer.Serialize(store.Read());
            snapshot=new HamQth(matchStamp,[parisOther]);
            UpdateReports();await Task.Delay(180);
            ClickNamed(tryOther);await Snap("matching-band-switch");
            if(!PreviewLine($"From reports   •   {other} m   •   CW") ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) ||
                !CwConfirmed(other) ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other) || selected!=0 ||
                alertAlternative?.IsVisible!=false || plan!=activeAlertPlan || Station!=matchSwitch.Station ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=beforeBandChange)
                throw new InvalidOperationException("Alternative band button changed route, settings or forecast, or missed the dial");
            var backBand=$"Back to {top} m in CW on this route";
            if(originalAlertButton?.IsVisible!=false || originalAlertNote?.Text!=$"One-time alert already set for {top} m CW.")
                throw new InvalidOperationException("Duplicate original-band opt-in for saved watch");
            var originalLine=originalBandStatus;
            if(originalLine?.Text!=$"Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Original band borrowed the alternative's match");
            snapshot=new HamQth(matchStamp,[parisOther,londonSignal,parisMatch with {Mode="RTTY"}]);
            UpdateReports();
            if(originalLine.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Wrong route or mode confirmed the original band");
            snapshot=new HamQth(matchStamp,[parisOther,parisMatch]);
            UpdateReports();await Snap("original-band-reports");
            if(originalLine!=originalBandStatus || originalLine.Text?.StartsWith($"Band and mode match • CW heard\n{top} m via RBN • ")!=true ||
                !PreviewLine($"Original  •  {Listening.ExampleDial(top,"CW")}") ||
                !CwConfirmed(other))
                throw new InvalidOperationException("Both bands should show evidence alongside the original dial");
            snapshot=new HamQth(matchStamp,[parisOther,parisMatch with {Utc=matchStamp.AddMinutes(-16)}]);
            UpdateReports();
            if(originalLine.Text!=$"Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Original band kept expired evidence");
            snapshot=new HamQth(matchStamp,[parisMatch]);
            UpdateReports();await Task.Delay(150);
            if(alertAlternative?.IsVisible!=false || originalLine.Text?.StartsWith($"Band and mode match • CW heard\n{top} m via RBN • ")!=true)
                throw new InvalidOperationException("Original band recovery needs one return action");
            ClickNamed(backBand);await Snap("matching-band-return");
            if(!PreviewLine($"From alert   •   {top} m   •   CW") || !PreviewLine(Listening.ExampleDial(top,"CW")) ||
                originalBandStatus!=null || alertTune!=new AlertTune(top,"CW") || plan!=activeAlertPlan ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) || Station!=matchSwitch.Station)
                throw new InvalidOperationException("Back to original band lost the route, mode or dial");
            snapshot=new HamQth(matchStamp,[parisOther]);
            UpdateReports();await Task.Delay(180);
            ClickNamed(tryOther);await Task.Delay(180);
            int thirdBand=top==15?17:15;
            snapshot=new HamQth(matchStamp,[parisOther with {Band=thirdBand,Hz=Privileges.Allocation(thirdBand).Ranges[0].LowHz+10000}]);
            UpdateReports();await Task.Delay(180);
            ClickNamed($"Try {thirdBand} m in CW on this route");await Task.Delay(180);
            snapshot=new HamQth(matchStamp.AddMinutes(-4),[]);
            UpdateReports();
            if(alertTune!=new AlertTune(thirdBand,"CW",top) || alertSupport?.Text!="TEST • Last 15 min • Reports unavailable" ||
                originalBandStatus?.Text!="Last 15 min • Reports unavailable")
                throw new InvalidOperationException("Second alternative forgot the original band");
            ClickNamed(backBand);await Task.Delay(180);
            if(alertTune!=new AlertTune(top,"CW") || originalBandStatus!=null || selected!=0 ||
                plan!=activeAlertPlan || Station!=matchSwitch.Station ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=beforeBandChange)
                throw new InvalidOperationException("Offline band return changed the route, prediction or saved settings");
            // The saved request has finished. Only the temporary opt-in can now notify.
            var savedBeforeOriginal=prefs;
            prefs=prefs with {LastAlertUtc=null,History=[],Alerts=false};
            snapshot=new HamQth(matchStamp,[parisOther]);
            SelectListeningBand(new AlertTune(other,"CW",top));
            RenderPage();await Snap("original-alert-choice");
            var armOriginal=$"Alert once when {top} m CW returns";
            if(originalWatch!=null || alertTimer.IsEnabled)throw new InvalidOperationException("Original alert enabled by default");
            Click(armOriginal);
            if(!alertTimer.IsEnabled || originalWatch is not {RequiredMode:"CW",WaitingForGap:false})
                throw new InvalidOperationException("Original alert failed to start");
            Click($"Cancel {top} m CW alert");
            if(originalWatch!=null || alertTimer.IsEnabled)throw new InvalidOperationException("Original alert cancellation failed");
            Click(armOriginal);
            SelectListeningBand(alertTune!.TryBand(thirdBand));
            RenderPage();await Snap("original-alert-armed");
            var originalAt=SessionNow;
            snapshot=new HamQth(originalAt,[parisMatch with {Mode="RTTY",Utc=originalAt}]);
            if(CheckOriginalAlert(originalAt) || originalWatch==null)throw new InvalidOperationException("Original alert accepted RTTY or lost the first band");
            snapshot=new HamQth(originalAt,[parisMatch with {Utc=originalAt}]);
            CheckAlerts();await Task.Delay(200);
            if(!showingReturn || notice==null || originalWatch!=null || alertTimer.IsEnabled ||
                store.Read().LastAlertUtc==null || !notice.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==$"CW heard again on {top} m"))
                throw new InvalidOperationException("Missing one-time original band notice");
            Button PopupBack()
            {
                var mode=alertTune!.Mode;
                var dial=Listening.ExampleDial(top,mode);
                var button=notice!.GetVisualDescendants().OfType<Button>().Single(b=>b.IsEffectivelyVisible &&
                    Avalonia.Automation.AutomationProperties.GetName(b)==$"Back to {top} m in {mode} on this route, {dial}");
                var labels=button.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible).ToArray();
                if(!labels.Any(t=>t.Text==$"Back to {top} m {mode}") || !labels.Any(t=>t.Text==dial && t.FontSize>=20))
                    throw new InvalidOperationException("Original band and frequency must share one shortcut");
                CheckReturnDial(dial);
                return button;
            }
            void CheckReturnDial(string expected)
            {
                var lines=notice!.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t=>t.IsEffectivelyVisible && t.Text?.Contains("MHz")==true).ToArray();
                if(lines.Length!=1 || lines[0].Text!=expected)
                    throw new InvalidOperationException("Expected one listening example on the popup: "+expected);
            }
            void CheckAnyMode(string expected)
            {
                var lines=notice!.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t=>t.IsEffectivelyVisible && (t.Text?.StartsWith("Band only •")==true ||
                        t.Text?.StartsWith("Band and mode match •")==true)).ToArray();
                if(lines.Length!=1 || lines[0].Text!=expected)
                    throw new InvalidOperationException("Expected preferred mode evidence on one-time alert: "+expected);
            }
            void PressBack(Button button)=>button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var originalPopup=(Control)notice.Content!;
            using(var image=new RenderTargetBitmap(new PixelSize((int)originalPopup.Bounds.Width,(int)originalPopup.Bounds.Height)))
            {
                image.Render(originalPopup);image.Save("original-alert-popup.png",PngBitmapEncoderOptions.Default);
            }
            var shownReturn=store.Read();
            if(shownReturn.History is not [{OriginalReturn:not null,ListeningMode:"CW",Outcome:AlertOutcome.Shown}] ||
                shownReturn.History[0].AlternativeMetres!=thirdBand)
                throw new InvalidOperationException("Original return missing from local history");
            var beforePopupReturn=System.Text.Json.JsonSerializer.Serialize(shownReturn with {
                History=[shownReturn.History[0] with {Outcome=AlertOutcome.Opened}]});
            var popupBack=PopupBack();
            PressBack(popupBack);await Task.Delay(180);
            if(notice!=null || alertTune!=new AlertTune(top,"CW") || selected!=0 ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) || Station!=matchSwitch.Station || plan!=activeAlertPlan ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=beforePopupReturn)
                throw new InvalidOperationException("Original alert shortcut changed route, saved settings or dial");
            if(CheckOriginalAlert(originalAt.AddSeconds(5)) || notice!=null)
                throw new InvalidOperationException("Repeated original band notification");
            SelectListeningBand(new AlertTune(other,"CW",top));
            RenderPage();await Task.Delay(160);
            PressBack(popupBack);
            if(alertTune?.Metres!=other)throw new InvalidOperationException("Closed popup changed a newer selection");
            Click(armOriginal);
            if(originalWatch?.WaitingForGap!=true)throw new InvalidOperationException("Existing activity must wait for a gap");
            ClickNamed(backBand);await Task.Delay(160);
            if(originalWatch!=null || alertTimer.IsEnabled)throw new InvalidOperationException("Original watch survived return");
            // One matching report satisfies a saved watch and the temporary alert.
            // Miss the pop-up, reload the profile, then reopen from another route.
            var returnTime=SessionNow;
            var savedAny=matchedParis with {Watch=matchedParis.Watch! with {
                After=returnTime.AddMinutes(-1),RequiredMode=null,WaitingForGap=false}};
            prefs=prefs with {History=[savedAny],LastAlertUtc=null};
            snapshot=new HamQth(returnTime,[parisOther]);
            SelectListeningBand(new AlertTune(other,"CW",top));
            RenderPage();await Task.Delay(160);
            Click(armOriginal);
            var sharedAt=SessionNow.AddSeconds(1);
            snapshot=new HamQth(sharedAt,[parisMatch with {Utc=sharedAt}]);
            if(!CheckReturns(sharedAt) || originalWatch!=null || notice==null)
                throw new InvalidOperationException("Shared original return did not fire");
            await Task.Delay(180);
            CheckAnyMode($"Band only • {Station.Mode} unconfirmed");
            PopupBack();
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                while(notice!=null)await Task.Delay(100,limit.Token);
            var missedReturn=store.Read();
            if(missedReturn.History is not [{OriginalReturn:not null,Outcome:AlertOutcome.TimedOut,ListeningMode:"CW",Sources:"RBN",
                    AnyModeAtReturn:{PreferredMode:"SSB voice",ModeMatched:false}},
                {Watch:null,Returned:not null}] || missedReturn.LastAlertUtc!=sharedAt ||
                missedReturn.History[0].AlternativeMetres!=other)
                throw new InvalidOperationException("Shared return was duplicated or lost its timeout");
            prefs=missedReturn with {Station=demoProfile.Station,PreviousRoute=null};
            ResetTime();band=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other);
            historyOpen=true;RenderPage();await Ready();await Snap("original-return-history");
            Click("Missed returns  •  1");await Task.Delay(180);
            if(!missedReturnsOnly || returnChecks.Single().Entry!=missedReturn.History[0] || pendingStatuses.Count!=0 ||
                !PreviewLine($"While you tried {other} m, nearby receivers heard CW from Paris, France via RBN."))
                throw new InvalidOperationException("Missed returns did not isolate the saved timeout");
            await Snap("saved-original-history");
            Click("Show all");await Task.Delay(180);
            var savedBack=HistoryTuneName("Back to",top,"CW","Paris, France");
            if(HistoryTuneName("Back to",40,"FT8","Paris")!="Back to 40 metres F T 8 from Paris. 7.074 megahertz USB.")
                throw new InvalidOperationException("Missing spoken history receiver setting");
            var historyArm=$"Alert once for {top} m CW from Paris, France";
            var armButton=this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==historyArm);
            armButton.BringIntoView();await Snap("history-alert-choice");
            ClickNamed(historyArm);PressBack(armButton);await Snap("history-alert-pending");
            var armedSaved=store.Read();
            if(armedSaved.History![0].Watch is not {RequiredMode:"CW",WaitingForGap:true} ||
                PendingAlerts.Count()!=1 || PauseReason(PendingAlerts.Single())!=null || Station!=demoProfile.Station)
                throw new InvalidOperationException("History watch did not keep the saved CW route");
            matchesOnly=true;DrawHistory();await Task.Delay(180);
            if(!PreviewLine($"Replaces your custom destination ({Station.CustomName}, {Station.CustomGrid}).") ||
                PreviewLine($"Will resume  •  {top} m CW from Paris, France (JN18)"))
                throw new InvalidOperationException("Missing destination warning or false resume for background watch");
            matchesOnly=false;DrawHistory();await Task.Delay(180);
            Click("Cancel alert");await Task.Delay(180);
            if(store.Read().History!.Any(e=>e.Watch!=null))throw new InvalidOperationException("History watch cancellation");
            Click("Missed returns  •  1");await Snap("missed-alert-choice");
            var missedArm=this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==historyArm);
            PressBack(missedArm);PressBack(missedArm);await Snap("missed-alert-set");
            if(!missedReturnsOnly || PendingAlerts.Count()!=1 || Station!=demoProfile.Station ||
                !PreviewLine("Watching for a 15-minute gap, then a new matching report."))
                throw new InvalidOperationException("Missed return failed to set a single alert on the saved route");
            var missedCancel=$"Cancel {top} m CW alert from Paris, France";
            ClickNamed(missedCancel);await Task.Delay(160);
            if(PendingAlerts.Any() || store.Read().History![0] is not {Watch:null,Outcome:AlertOutcome.TimedOut})
                throw new InvalidOperationException("Missed return cancellation changed the original history");
            ClickNamed(historyArm);prefs=store.Read();DrawHistory();await Task.Delay(180);
            if(returnChecks.Single().WatchStatus==null || PendingAlerts.Single().Watch?.RequiredMode!="CW")
                throw new InvalidOperationException("Missed return lost the one-time alert after reload");
            var historyAt=SessionNow.AddSeconds(3);
            snapshot=new HamQth(historyAt.AddMinutes(-4),[]);
            if(CheckReturns(historyAt) || !PendingAlerts.Single().Watch!.WaitingForGap)
                throw new InvalidOperationException("An outage cleared a history watch gap");
            snapshot=new HamQth(historyAt,[londonSignal with {Utc=historyAt},parisMatch with {Mode="RTTY",Utc=historyAt}]);
            if(CheckReturns(historyAt) || PendingAlerts.Single().Watch!.WaitingForGap)
                throw new InvalidOperationException("Wrong mode or destination matched a history watch");
            var historySignalAt=historyAt.AddSeconds(3);
            snapshot=new HamQth(historySignalAt,[parisMatch with {Utc=historySignalAt}]);
            if(CheckReturns(historySignalAt))throw new InvalidOperationException("History watch ignored quiet time");
            var historyDeliveryAt=historyAt.AddMinutes(31);
            snapshot=new HamQth(historyDeliveryAt,[parisMatch with {Utc=historyDeliveryAt}]);
            if(!CheckReturns(historyDeliveryAt) || notice==null || PendingAlerts.Any() || Station!=demoProfile.Station ||
                returnChecks.Single().WatchStatus!=null ||
                store.Read().History is not [{ListeningMode:"CW",OriginalReturn:not null,Watch:null},{Outcome:AlertOutcome.TimedOut,Watch:null},_])
                throw new InvalidOperationException("Background history return was lost or changed the active route");
            await Task.Delay(240);
            var historyButtonBack=notice.GetVisualDescendants().OfType<Button>().Single(b=>
                b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)==$"Open {top} m CW from Paris, France");
            if(historyButtonBack.Content is not TextBlock missedCaption ||
                missedCaption.Text!=$"Switch to Paris, France  •  {top} m CW" || historyButtonBack.Bounds.Width<300)
                throw new InvalidOperationException("Missed return shortcut omitted the destination, band or mode");
            CheckSavedPopupDial("CW","saved-return-popup.png");
            var reopenedAt=SessionNow;
            var otherMode=parisMatch with {Utc=reopenedAt,Mode="RTTY"};
            snapshot=new HamQth(reopenedAt,[parisMatch with {Utc=reopenedAt.AddMinutes(-4)},otherMode]);
            PressBack(historyButtonBack);await Ready();await Task.Delay(180);
            if(notice!=null || Station!=matchSwitch.Station || historyOpen || activityOpen || selected!=0 ||
                alertTune!=new AlertTune(top,"CW") || band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) || prefs.PreviousRoute!=RouteSelection.From(demoProfile.Station) ||
                store.Read().History is not [{Outcome:AlertOutcome.Opened},{Outcome:AlertOutcome.TimedOut},_] ||
                Station.Mode!=demoProfile.Station.Mode || prefs.LastAlertUtc!=historyDeliveryAt)
                throw new InvalidOperationException("One-time popup missed saved route, mode, band or outcome");
            await Snap("saved-return-open");
            var reopenedLine=alertSupport??throw new InvalidOperationException("Missing saved alert evidence");
            var reopenedPlan=plan;
            var spokenCw=Listening.ExampleDial(top,"CW").Replace("MHz","megahertz").Replace(" CW",", Morse code");
            if(SavedListeningMessage()!=$"Paris, France. Experimental prediction. Try {spokenCw}.")
                throw new InvalidOperationException("Alert announcement lost the saved destination or Morse dial");
            var reopenedProfile=System.Text.Json.JsonSerializer.Serialize(store.Read());
            if(!PreviewLine("Nearby reports on this route") || !CwConfirmed(top) ||
                reopenedLine.Text!=$"TEST • Band and mode match • CW heard\n{top} m via RBN • 4 min ago")
                throw new InvalidOperationException("Saved alert used the wrong mode or report age");
            snapshot=new HamQth(reopenedAt,[otherMode,londonSignal with {Utc=reopenedAt},
                parisMatch with {Utc=reopenedAt.AddMinutes(-15)}]);
            UpdateReports();await Snap("saved-return-band-only");
            if(reopenedLine.Text!=$"TEST • Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Wrong mode, previous route or expired report confirmed CW");
            var reopenedOther=parisOther with {Utc=reopenedAt.AddMinutes(-3)};
            var offRouteOther=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal),reopenedAt,reopenedAt)
                .Signals.Single() with {Utc=reopenedAt};
            snapshot=new HamQth(reopenedAt,[offRouteOther,parisOther with {Mode="RTTY",Utc=reopenedAt}]);
            UpdateReports();
            if(alertAlternative?.IsVisible!=false || noAlternative?.IsVisible!=true)
                throw new InvalidOperationException("Wrong route or mode suggested a band after Missed returns");
            snapshot=new HamQth(reopenedAt,[otherMode,reopenedOther,parisOther with {Mode="RTTY",Utc=reopenedAt}]);
            UpdateReports();await Snap("saved-return-alternative");
            if(!PreviewLine($"CW heard on {other} m instead") || !PreviewLine("RBN • 3 min ago") ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || noAlternative.IsVisible ||
                alertTune!=new AlertTune(top,"CW") || plan!=reopenedPlan)
                throw new InvalidOperationException("Missed returns alternative used the wrong dial, time or selection");
            snapshot=new HamQth(reopenedAt,[reopenedOther,parisMatch with {Utc=reopenedAt}]);
            ClickNamed(tryOther);
            if(alertAlternative.IsVisible || !CwConfirmed(top) || alertTune!=new AlertTune(top,"CW"))
                throw new InvalidOperationException("Missed returns suggestion outlasted a recovered band");
            snapshot=new HamQth(reopenedAt,[]);UpdateReports();
            if(reopenedLine.Text!=$"TEST • Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Saved alert retained a match without reports");
            snapshot=new HamQth(reopenedAt.AddMinutes(-4),[parisMatch]);UpdateReports();
            if(reopenedLine.Text!="TEST • Last 15 min • Reports unavailable" || noAlternative.IsVisible || alertAlternative.IsVisible)
                throw new InvalidOperationException("Saved alert showed stale data");
            snapshot=new HamQth(reopenedAt,[parisMatch with {Utc=reopenedAt}]);UpdateReports();
            if(reopenedLine!=alertSupport || !CwConfirmed(top) || plan!=reopenedPlan || notice!=null ||
                alertTune!=new AlertTune(top,"CW") || System.Text.Json.JsonSerializer.Serialize(store.Read())!=reopenedProfile)
                throw new InvalidOperationException("Report recovery changed the saved return or forecast");
            snapshot=new HamQth(reopenedAt,[reopenedOther]);UpdateReports();await Task.Delay(160);
            Click($"Try {other} m CW");await Task.Delay(180);
            if(alertTune!=new AlertTune(other,"CW",top) || Station!=matchSwitch.Station || plan!=reopenedPlan ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || prefs.LastAlertUtc!=historyDeliveryAt)
                throw new InvalidOperationException("Trying the alternative lost the saved Missed returns selection");
            var savedOriginal=originalBandStatus??throw new InvalidOperationException("Missing original band before switching back");
            if(savedOriginal.Text!=$"Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Alternative activity counted toward the original band");
            snapshot=new HamQth(reopenedAt,[reopenedOther,otherMode,londonSignal with {Utc=reopenedAt},
                parisMatch with {Utc=reopenedAt.AddMinutes(-15)}]);
            UpdateReports();await Snap("saved-original-band-only");
            if(savedOriginal.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Wrong mode, destination or expired report confirmed original CW");
            snapshot=new HamQth(reopenedAt,[reopenedOther,otherMode,parisMatch with {Utc=reopenedAt.AddMinutes(-2)}]);
            UpdateReports();await Snap("saved-original-match");
            if(savedOriginal!=originalBandStatus || !savedOriginal.IsEffectivelyVisible ||
                savedOriginal.Text!=$"Band and mode match • CW heard\n{top} m via RBN • 2 min ago" ||
                alertSupport?.Text!=$"TEST • Band and mode match • CW heard\n{other} m via RBN • 3 min ago" ||
                alertTune!=new AlertTune(other,"CW",top) || plan!=reopenedPlan || notice!=null ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=reopenedProfile)
                throw new InvalidOperationException("The two band reports lost their independent ages or changed the selection");
            snapshot=new HamQth(reopenedAt.AddMinutes(-4),[parisMatch]);UpdateReports();
            if(savedOriginal.Text!="Last 15 min • Reports unavailable")
                throw new InvalidOperationException("Stale original-band match after Missed returns");
            // Follow a Missed returns shortcut, try the alternative and opt in for one more match.
            var beforeFollow=prefs;
            var followStart=SessionNow;
            prefs=prefs with {LastAlertUtc=followStart.AddMinutes(-20)};
            snapshot=new HamQth(followStart,[reopenedOther with {Utc=followStart}]);UpdateReports();
            if(originalWatch!=null || originalAlertState?.IsVisible!=false)
                throw new InvalidOperationException("Missed returns automatically enabled another alert");
            Click(armOriginal);await Snap("saved-original-watching");
            if(!PreviewLine("Alert set") || originalWatch is not {RequiredMode:"CW",WaitingForGap:false} ||
                !alertTimer.IsEnabled || originalAlertNote?.Text?.Contains("quiet until")!=true)
                throw new InvalidOperationException("Missing original watch or quiet time on the alternative");
            Click($"Cancel {top} m CW alert");
            if(originalWatch!=null || originalAlertTarget!=null || originalAlertState.IsVisible)
                throw new InvalidOperationException("Cancelled original watch remained active");
            Click(armOriginal);
            var followEarly=followStart.AddMinutes(1);
            snapshot=new HamQth(followEarly,[parisMatch with {Utc=followEarly}]);
            if(CheckOriginalAlert(followEarly))throw new InvalidOperationException("Missed return ignored quiet time");
            var followDue=followStart.AddMinutes(20);
            snapshot=new HamQth(followDue,[parisMatch with {Utc=followEarly},otherMode with {Utc=followDue},
                londonSignal with {Utc=followDue},reopenedOther with {Utc=followDue}]);
            if(CheckOriginalAlert(followDue) || originalWatch==null)
                throw new InvalidOperationException("Wrong band, route, mode or expired evidence triggered a follow-up");
            snapshot=new HamQth(followDue,[parisMatch with {Utc=followDue}]);
            if(!CheckOriginalAlert(followDue) || notice==null || originalWatch!=null || !PreviewLine("Alert sent") ||
                alertTune!=new AlertTune(other,"CW",top) || plan!=reopenedPlan ||
                store.Read().History![0] is not {ListeningMode:"CW",Sources:"RBN",OriginalReturn:not null} followEntry ||
                followEntry.AlternativeMetres!=other)
                throw new InvalidOperationException("Original band follow-up missed its match or changed selection");
            await Task.Delay(180);
            var followButton=PopupBack();
            var followPopup=(Control)notice.Content!;
            using(var image=new RenderTargetBitmap(new PixelSize((int)followPopup.Bounds.Width,(int)followPopup.Bounds.Height)))
            {
                image.Render(followPopup);image.Save("saved-original-popup.png",PngBitmapEncoderOptions.Default);
            }
            snapshot=new HamQth(SessionNow,[parisMatch with {Utc=reopenedAt}]);
            PressBack(followButton);await Task.Delay(180);
            if(notice!=null || alertTune!=new AlertTune(top,"CW") || selected!=0 || originalAlertTarget!=null ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) || plan!=reopenedPlan || Station!=beforeFollow.Station ||
                prefs.PreviousRoute!=beforeFollow.PreviousRoute || store.Read().History![0].Outcome!=AlertOutcome.Opened)
                throw new InvalidOperationException("Missed returns follow-up shortcut lost the original selection");
            await Snap("saved-original-back");
            var nextReport=followDue.AddMinutes(31);
            snapshot=new HamQth(nextReport,[parisMatch with {Utc=nextReport}]);
            if(CheckOriginalAlert(nextReport) || notice!=null || store.Read().LastAlertUtc!=followDue)
                throw new InvalidOperationException("Follow-up repeated after the quiet period");
            prefs=beforeFollow;store.Write(beforeFollow);SyncAlertTimer();
            snapshot=new HamQth(reopenedAt.AddMinutes(-4),[parisMatch]);UpdateReports();
            Click("Switch back");await Ready();await Task.Delay(160);
            PressBack(followButton);
            PressBack(historyButtonBack);
            if(Station!=demoProfile.Station || prefs.PreviousRoute!=null || alertTune!=null ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other))
                throw new InvalidOperationException("Closed one-time popup overrode switch back");
            var missedFt8Card=AlertEntry.BandReturn(SessionNow,matchSwitch.Station,top,"FT8");
            ShowPopup($"Try {top} m again  •  FT8","Nearby receivers heard FT8 from Paris, France. Your reception may differ.",
                false,null,returned:new(top,SessionNow,null),
                returnLink:new(missedFt8Card,matchSwitch.Station,new AlertTune(top,"FT8"),null,true));
            await Task.Delay(180);
            CheckSavedPopupDial("FT8","saved-return-ft8.png");
            DismissAlert();
            if(Station!=demoProfile.Station || alertTune!=null)
                throw new InvalidOperationException("Viewing the FT8 dial switched the planner");
            historyOpen=true;RenderPage();await Task.Delay(180);
            if(CheckReturns(historyDeliveryAt.AddSeconds(5)) || notice!=null)
                throw new InvalidOperationException("Repeated history return");
            Click("Missed returns  •  1");await Task.Delay(180);
            if(returnChecks.Single().Entry.Outcome!=AlertOutcome.TimedOut)
                throw new InvalidOperationException("Opened return counted as missed");
            Click("Show all");await Task.Delay(180);
            store.Write(missedReturn);prefs=missedReturn with {Station=demoProfile.Station,PreviousRoute=null};
            var returnCheckAt=SessionNow;
            snapshot=new HamQth(returnCheckAt,[parisMatch with {Utc=returnCheckAt.AddMinutes(-4)},
                parisMatch with {Utc=returnCheckAt,Mode="RTTY"},londonSignal with {Utc=returnCheckAt}]);
            SyncAlertTimer();DrawHistory();await Task.Delay(180);
            var savedStatus=returnChecks.Single().Status;
            var beforeReturnChecks=System.Text.Json.JsonSerializer.Serialize(store.Read());
            if(savedStatus.Text!=$"Band and mode match • CW heard\n{top} m via RBN • 4 min ago" || !savedStatus.IsEffectivelyVisible ||
                !PreviewLine($"Now • Paris, France • {top} m CW"))
                throw new InvalidOperationException("Missing evidence for saved Paris return while on London route");
            this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==savedBack).BringIntoView();
            await Snap("return-history-match");
            snapshot=new HamQth(returnCheckAt,[londonSignal,parisOther,parisMatch with {Mode="RTTY"}]);
            UpdateReports();await Task.Delay(180);
            var historyTry=$"Try {other} m in CW from Paris, France";
            var suggestionPanel=returnChecks.Single().Alternative;
            this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==savedBack).BringIntoView();
            await Snap("return-history-alternative");
            if(savedStatus.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via RBN" ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) ||
                !returnChecks.Single().Evidence.Text!.StartsWith($"CW heard on {other} m instead\nRBN • "))
                throw new InvalidOperationException("Another route, band or mode confirmed the saved return");
            snapshot=new HamQth(returnCheckAt,[parisOther,parisMatch]);
            ClickNamed(historyTry);
            if(!historyOpen || suggestionPanel.IsVisible || Station!=demoProfile.Station)
                throw new InvalidOperationException("Recovered original band left a history alternative active");
            snapshot=new HamQth(returnCheckAt,[londonSignal,parisMatch with {Utc=returnCheckAt.AddMinutes(-16)}]);
            UpdateReports();
            if(savedStatus.Text!=$"Last 15 min • No reports on {top} m" || suggestionPanel.IsVisible)
                throw new InvalidOperationException("Expired report stayed in return history");
            snapshot=new HamQth(returnCheckAt,[parisOther]);
            UpdateReports();await Task.Delay(160);
            snapshot=new HamQth(returnCheckAt.AddMinutes(-4),[parisMatch]);
            ClickNamed(historyTry);
            if(!historyOpen || suggestionPanel.IsVisible || savedStatus.Text!="Last 15 min • Reports unavailable" ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=beforeReturnChecks)
                throw new InvalidOperationException("Stale feed confirmed the return or changed saved history");
            snapshot=new HamQth(returnCheckAt,[parisOther]);
            UpdateReports();await Task.Delay(160);
            ClickNamed(historyTry);await Ready();await Task.Delay(180);
            if(historyOpen || Station!=matchSwitch.Station || alertTune!=new AlertTune(other,"CW",top) ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || prefs.LastAlertUtc!=sharedAt ||
                prefs.PreviousRoute!=RouteSelection.From(demoProfile.Station) ||
                store.Read().History![0].Outcome!=AlertOutcome.TimedOut)
                throw new InvalidOperationException("Saved alternative missed route, mode, dial or original alert");
            ClickNamed(backBand);await Task.Delay(160);
            if(alertTune!=new AlertTune(top,"CW"))throw new InvalidOperationException("History alternative lost original band");
            Click("Switch back");await Ready();
            historyOpen=true;RenderPage();await Task.Delay(180);
            var altAt=SessionNow;
            var missedOther=parisOther with {Utc=altAt.AddMinutes(-3)};
            snapshot=new HamQth(altAt,[missedOther,parisOther with {Mode="RTTY",Utc=altAt}]);
            Click("Missed returns  •  1");await Snap("missed-returns");
            var missedOption=returnChecks.Single();
            if(!Equals(missedOption.Alternative.Tag,other) ||
                !PreviewLine($"CW heard on {other} m instead\nRBN • 3 min ago") ||
                !PreviewLine(Listening.ExampleDial(other,"CW")))
                throw new InvalidOperationException("Missed alternative lost its dial or used the newest unrelated mode");
            snapshot=new HamQth(altAt,[missedOther,parisMatch with {Utc=altAt}]);
            ClickNamed(historyTry);
            if(!historyOpen || missedOption.Alternative.IsVisible || missedOption.Evidence?.IsVisible!=false)
                throw new InvalidOperationException("Missed suggestion ignored a recovered original band");
            snapshot=new HamQth(altAt,[missedOther,parisMatch with {Mode="RTTY",Utc=altAt}]);
            UpdateReports();await Snap("missed-alternative");
            ClickNamed(historyTry);await Ready();await Task.Delay(180);
            if(historyOpen || Station!=matchSwitch.Station || alertTune!=new AlertTune(other,"CW",top) ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || prefs.LastAlertUtc!=sharedAt ||
                store.Read().History![0].Outcome!=AlertOutcome.TimedOut)
                throw new InvalidOperationException("Missed alternative changed saved history or lost the original selection");
            ClickNamed(backBand);await Task.Delay(160);
            if(alertTune!=new AlertTune(top,"CW"))throw new InvalidOperationException("Cannot return from missed alternative");
            Click("Switch back");await Ready();
            historyOpen=true;RenderPage();await Task.Delay(180);
            Click("Missed returns  •  1");await Task.Delay(160);
            var missedStatus=returnChecks.Single().Status;
            var missedAt=SessionNow;
            var newerRtty=parisMatch with {Mode="RTTY",Utc=missedAt};
            snapshot=new HamQth(missedAt,[londonSignal with {Utc=missedAt},newerRtty,
                parisMatch with {Utc=missedAt.AddMinutes(-15)}]);
            UpdateReports();await Snap("missed-band-only");
            if(missedStatus.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Expired Morse report or current route confirmed a missed return");
            snapshot=new HamQth(missedAt.AddMinutes(-4),[parisMatch]);UpdateReports();
            if(missedStatus.Text!="Last 15 min • Reports unavailable")
                throw new InvalidOperationException("Missed return retained stale evidence");
            snapshot=new HamQth(missedAt,[parisMatch with {Utc=missedAt.AddMinutes(-4)},newerRtty]);
            UpdateReports();await Snap("missed-mode-match");
            if(missedStatus.Text!=$"Band and mode match • CW heard\n{top} m via RBN • 4 min ago" ||
                returnChecks.Single().Status!=missedStatus || Station!=demoProfile.Station ||
                store.Read().History![0].Outcome!=AlertOutcome.TimedOut)
                throw new InvalidOperationException("Missed return used the wrong report age or changed saved state");
            ClickNamed(savedBack);await Ready();await Task.Delay(200);
            if(historyOpen || missedReturnsOnly || Station!=matchSwitch.Station || alertTune!=new AlertTune(top,"CW") ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) || prefs.LastAlertUtc!=sharedAt ||
                prefs.PreviousRoute!=RouteSelection.From(demoProfile.Station) ||
                store.Read().History![0].Outcome!=AlertOutcome.TimedOut)
                throw new InvalidOperationException("History failed to restore the original band and route");
            SelectListeningBand(new AlertTune(other,"CW",top));
            snapshot=new HamQth(SessionNow,[parisMatch]);
            historyOpen=activityOpen=true;RenderPage();await Task.Delay(180);
            if(returnChecks.Single().Status.Text?.StartsWith($"Band and mode match • CW heard\n{top} m via RBN • ")!=true)
                throw new InvalidOperationException("Return history did not recover on the active route");
            var cwHistory=prefs;
            var savedFt8Return=AlertEntry.BandReturn(returnCheckAt,Station,top,"FT8");
            prefs=prefs with {History=[savedFt8Return with {Outcome=AlertOutcome.TimedOut},
                missedReturn.History[0] with {Outcome=AlertOutcome.Dismissed}]};
            DrawHistory();await Task.Delay(160);
            Click("Missed returns  •  1");await Task.Delay(160);
            if(returnChecks.Single().Entry.ListeningMode!="FT8" || !PreviewLine($"Back to {top} m FT8") ||
                !PreviewLine(Listening.ExampleDial(top,"FT8")))
                throw new InvalidOperationException("Missed FT8 return lost its dial or included a dismissal");
            var ftMissed=returnChecks.Single().Status;
            RefreshHistoryChecks(new CurrentRouteReports(Station,ReportState.Available,
                [new(top,null,returnCheckAt,returnCheckAt),new(other,returnCheckAt.AddMinutes(-2),null)],true,true),returnCheckAt);
            if(returnChecks.Single().Evidence?.Text!=$"FT8 heard on {other} m instead\nPSK Reporter • 2 min ago" ||
                !Equals(returnChecks.Single().Alternative.Tag,other))
                throw new InvalidOperationException("Missed FT8 alternative used another mode or source");
            RefreshHistoryChecks(new CurrentRouteReports(Station,ReportState.Available,
                [new(top,returnCheckAt.AddMinutes(-3),returnCheckAt,returnCheckAt)],true,true),returnCheckAt);
            if(ftMissed.Text!=$"Band and mode match • FT8 heard\n{top} m via PSK Reporter • 3 min ago")
                throw new InvalidOperationException("Missed FT8 return used the wrong source or time");
            RefreshHistoryChecks(new CurrentRouteReports(Station,ReportState.Disabled,[],false,false),returnCheckAt);
            if(ftMissed.Text!="Last 15 min • Reports off" || returnChecks.Single().Alternative.IsVisible ||
                returnChecks.Single().Evidence?.IsVisible!=false)
                throw new InvalidOperationException("Disabled reports left a missed FT8 match visible");
            ClickNamed($"Alert once for {top} m FT8 from Paris, France");await Task.Delay(160);
            if(store.Read().History![0].Watch?.RequiredMode!="FT8" || prefs.Ft8 ||
                !PreviewLine("Paused. Turn on FT8 in Heard recently."))
                throw new InvalidOperationException("Missed FT8 alert used the wrong mode or enabled a feed");
            ClickNamed($"Cancel {top} m FT8 alert from Paris, France");await Task.Delay(160);
            if(PendingAlerts.Any())throw new InvalidOperationException("Missed FT8 cancellation failed");
            store.Write(cwHistory);
            Click("Show all");
            prefs=prefs with {History=[savedFt8Return,missedReturn.History[0]]};
            DrawHistory();
            var returnReading=new CurrentRouteReports(Station,ReportState.Available,
                [new(top,returnCheckAt.AddMinutes(-3),null)],true,true);
            RefreshHistoryChecks(returnReading,returnCheckAt);
            if(returnChecks[0].Status.Text!=$"Band and mode match • FT8 heard\n{top} m via PSK Reporter • 3 min ago" ||
                returnChecks[1].Status.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via FT8")
                throw new InvalidOperationException("Saved modes were mixed on a shared history route");
            RefreshHistoryChecks(returnReading with {Bands=[new(other,returnCheckAt,null)]},returnCheckAt);
            if(!Equals(returnChecks[0].Alternative.Tag,other) || returnChecks[1].Alternative.IsVisible)
                throw new InvalidOperationException("FT8 alternative crossed into a CW history entry");
            RefreshHistoryChecks(returnReading with {State=ReportState.Disabled,Bands=[],Ft8Available=false,RbnAvailable=false},returnCheckAt);
            if(returnChecks.Any(item=>item.Status.Text!="Last 15 min • Reports off" || item.Alternative.IsVisible))
                throw new InvalidOperationException("Disabled reports retained return evidence");
            prefs=cwHistory;DrawHistory();await Task.Delay(160);
            ClickNamed(savedBack);await Task.Delay(180);
            if(historyOpen || activityOpen || alertTune!=new AlertTune(top,"CW") ||
                prefs.PreviousRoute!=RouteSelection.From(demoProfile.Station))
                throw new InvalidOperationException("Same-route return overwrote previous destination");
            prefs=savedBeforeOriginal;store.Write(prefs);
            SelectListeningBand(new AlertTune(other,"FT8",top));
            RenderPage();await Task.Delay(180);
            var bothFt8=new CurrentRouteReports(Station,ReportState.Available,
                [new(other,matchStamp,null),new(top,matchStamp.AddMinutes(-5),matchStamp,matchStamp)],true,true);
            RefreshAlertSupport(bothFt8,matchStamp);
            if(originalBandStatus?.Text!=$"Band and mode match • FT8 heard\n{top} m via PSK Reporter • 5 min ago" ||
                !PreviewLine($"Original  •  FT8  •  {Listening.ExampleDial(top,"FT8")}") ||
                alertSupport?.Text!=$"TEST • Band and mode match • FT8 heard\n{other} m via PSK Reporter • less than a minute ago")
                throw new InvalidOperationException("Original FT8 status used the saved station mode");
            RefreshAlertSupport(bothFt8 with {Bands=[new(top,null,matchStamp,matchStamp)],Ft8Available=false,RbnAvailable=true});
            if(originalBandStatus.Text!=$"Last 15 min • RBN on {top} m • No FT8 data")
                throw new InvalidOperationException("Missing FT8 feed was treated as a mode match");
            Click($"Alert once when {top} m FT8 returns");
            if(originalWatch?.RequiredMode!="FT8" || originalAlertNote?.Text!="Paused. Turn on FT8 in Heard recently." || prefs.Ft8)
                throw new InvalidOperationException("FT8 alert failed to explain its paused state");
            Click($"Cancel {top} m FT8 alert");
            ShowPopup("Test","Different mode",false,null,returned:new(top,null,matchStamp,matchStamp));
            await Task.Delay(160);
            if(notice!.GetVisualDescendants().OfType<Button>().Any(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith($"Back to {top} m")==true))
                throw new InvalidOperationException("Wrong mode offered an original band shortcut");
            DismissAlert();
            ShowPopup("Test","FT8",false,null,returned:new(top,matchStamp,null));
            await Task.Delay(160);
            var staleBack=PopupBack();
            SelectListeningBand(alertTune!.TryBand(thirdBand));RenderPage();
            PressBack(staleBack);
            if(notice!=null || alertTune?.Metres!=thirdBand)throw new InvalidOperationException("Superseded return popup stayed active");
            ShowPopup("Test","FT8",false,null,returned:new(top,matchStamp,null));
            await Task.Delay(160);
            PressBack(PopupBack());
            await Task.Delay(180);
            if(notice!=null || alertTune!=new AlertTune(top,"FT8") || !PreviewLine(Listening.ExampleDial(top,"FT8")))
                throw new InvalidOperationException("FT8 popup did not restore the original listening frequency");
            if(!SavedListeningMessage().EndsWith(Listening.ExampleDial(top,"FT8").Replace("MHz","megahertz")+", F T 8."))
                throw new InvalidOperationException("Alert announcement lost the FT8 dial or mode");
            Click("Switch back");await Ready();await Task.Delay(180);
            if(Station!=demoProfile.Station || prefs.PreviousRoute!=null || alertTune!=null || alertSupport!=null || alertAlternative!=null ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other) || PlannerMode!=Station.Mode)
                throw new InvalidOperationException("Could not return from matching alert");
            var restoredDial=Listening.ExampleDial(other,Station.Mode).Replace("MHz","megahertz").Replace(" CW",", Morse code");
            if(restoredDial.Length==0 || !SavedListeningMessage().StartsWith($"London, UK. Experimental prediction. Try {restoredDial}"))
                throw new InvalidOperationException("Switch back did not announce the restored London dial");
            band=originalPick;
            plan=savedRetryPlan;
            prefs=mixedProfile;snapshot=new HamQth(SessionNow,[]);
            RefreshDashboardPending();await Task.Delay(150);
            if(!InSummary("0 of 2 matched • last 15 min"))throw new InvalidOperationException("Missing zero-match count");
            Click("Resume…");await Snap("resume-route");
            if(!InSummary($"Will pause  •  {top} m from London, UK") ||
                !InSummary($"Will resume  •  {top} m from Sydney, Australia (QF56)"))
                throw new InvalidOperationException("Missing route preview");
            // Simulate a different dashboard destination while keeping the model fixture.
            prefs=demoProfile with {Station=Station with {Destination="Nearby"},Rbn=false};
            RefreshDashboardPending();await Task.Delay(200);
            if(!InSummary($"Stays paused  •  {top} m from London, UK"))
                throw new InvalidOperationException("Reports off must not promise a resumed alert");
            Click("Switch route");await Task.Delay(300);
            var switched=store.Read();
            if(switched.Station!=demoProfile.Station || switched.Rbn || switched.Ft8 ||
                switched.History![0].Watch!=demoProfile.History[0].Watch ||
                switched.LastAlertUtc!=demoProfile.LastAlertUtc || !resumeOpen)
                throw new InvalidOperationException("Route switch altered saved watch or enabled a feed");
            await Snap("resume-reports");
            prefs=demoProfile;
            resumeOpen=false;
            RenderPage();await Task.Delay(250);
            Click("View or cancel");await Task.Delay(250);
            if(historyHeading==null || Avalonia.Automation.AutomationProperties.GetName(historyHeading)?.Contains("2 items pending")!=true)
                throw new InvalidOperationException("History must announce both pending items");
            Click("Cancel reminder");await Task.Delay(300);
            bool CancellationResult(string action,string count)=>historyBody!.Children.OfType<ReadingText>().Any(line=>
                line.Focusable && Avalonia.Automation.AutomationProperties.GetName(line) is {} speech &&
                speech.Contains(action+" cancelled.") && speech.Contains(count));
            if(!CancellationResult("Reminder","One item pending"))throw new InvalidOperationException("Missing reminder cancellation summary");
            if(store.Read().Reminders!=null || HistoryLabel()!="Alert history  •  1 pending")
                throw new InvalidOperationException("Cancelled reminder still pending");
            Click("‹  Dashboard");await Task.Delay(250);
            if(!InSummary("1 one-time alert  •  None paused") || InSummary(ReminderTime(scheduled)))
                throw new InvalidOperationException("Cancelled reminder still on dashboard");
            Click("View or cancel");await Task.Delay(250);
            ScheduleLast();await Task.Delay(300);
            if(!alertTimer.IsEnabled || store.Read().History![0].Watch is not {WaitingForGap:false})
                throw new InvalidOperationException("One-time opt in");
            // The forecast hour may have advanced since the first scheduling test.
            // Cancellation must preserve the reminder that was just scheduled.
            var beforeCancel=store.Read().Reminders!.Single();
            Click("Cancel alert");await Task.Delay(250);
            if(!CancellationResult("Alert","One item pending"))throw new InvalidOperationException("Missing alert cancellation summary");
            if(alertTimer.IsEnabled || store.Read().History![0].Watch!=null)
                throw new InvalidOperationException("One-time cancellation");
            if(store.Read().Reminders is not [var retained] || retained!=beforeCancel ||
                store.Read().History?.Length!=3 || store.Read().LastAlertUtc!=savedAlert.LastAlertUtc)
                throw new InvalidOperationException("Cancelling alert changed reminder, history or quiet period");
            Click("‹  Dashboard");await Task.Delay(250);
            if(InSummary("No one-time alerts pending") || !InSummary(ReminderTime(beforeCancel)))
                throw new InvalidOperationException("Dashboard reminder-only display");
            Click("View or cancel");await Task.Delay(250);
            Click("Cancel reminder");await Task.Delay(250);
            if(HistoryLabel()!="Alert history" || pendingStatuses.Count!=0 ||
                !this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="No pending reminders or one-time alerts."))
                throw new InvalidOperationException("Pending list did not clear");
            Click("Alert me once");await Task.Delay(250);
            Click("‹  Dashboard");await Task.Delay(250);
            prefs=store.Read();
            var backAt=SessionNow.AddMinutes(31);
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),backAt,backAt);
            var anyProfile=prefs;
            var anySnapshot=snapshot;
            foreach(var heardMode in new[]{"RTTY","CW"})
            {
                prefs=anyProfile with {Station=anyProfile.Station with {Mode="CW"}};
                snapshot=new HamQth(backAt,[anySnapshot.Signals.Single() with {Mode=heardMode}]);
                if(!CheckReturns(backAt) || notice?.Content is not Control modePopup)
                    throw new InvalidOperationException("Any mode alert was filtered by the preferred mode");
                await Task.Delay(200);
                CheckAnyMode(heardMode=="CW"?"Band and mode match • CW heard":"Band only • CW unconfirmed");
                CheckReturnDial($"Your mode  •  {Listening.ExampleDial(top,"CW")}");
                var savedAnyResult=store.Read().History![0].Returned;
                if(savedAnyResult?.PreferredMode!="CW" || savedAnyResult.ModeMatched!=(heardMode=="CW"))
                    throw new InvalidOperationException("Saved result disagrees with the Any mode popup");
                if(heardMode=="CW")
                {
                    using var image=new RenderTargetBitmap(new PixelSize((int)modePopup.Bounds.Width,(int)modePopup.Bounds.Height));
                    image.Render(modePopup);image.Save("return-mode-match.png",PngBitmapEncoderOptions.Default);
                }
                DismissAlert();
            }
            // Reopen the stored card after switching preferences and losing the report.
            prefs=store.Read() with {Station=anyProfile.Station};
            snapshot=null;historyOpen=true;RenderPage();await Task.Delay(220);
            const string pastCw="Then • Band and mode match • CW heard";
            if(!PreviewLine(pastCw))throw new InvalidOperationException("Any mode history followed the current mode or feed");
            var savedModeLine=anyModeChecks.Single().Status;
            var beforeModeRead=System.Text.Json.JsonSerializer.Serialize(store.Read());
            if(savedModeLine.Text!="Now • Reports unavailable" ||
                anyModeChecks.Single().Route!=ReceptionRoute.For(Station))
                throw new InvalidOperationException("Missing saved route or offline state for Any mode history");
            var modeAt=SessionNow;
            var currentCw=anySnapshot.Signals.Single() with {Utc=modeAt};
            snapshot=new HamQth(modeAt,[currentCw]);UpdateReports();
            if(savedModeLine.Text!=$"Now • CW heard on {top} m via RBN")
                throw new InvalidOperationException("Saved CW mode was replaced by the current voice preference");
            this.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Text==pastCw).BringIntoView();
            await Snap("return-history-mode-match");
            snapshot=new HamQth(modeAt,[currentCw with {Mode="RTTY"},parisMatch with {Utc=modeAt}]);UpdateReports();
            if(savedModeLine.Text!=$"Now • RBN on {top} m • CW unconfirmed")
                throw new InvalidOperationException("Another route or RTTY confirmed saved CW");
            await Snap("return-history-mode-changed");
            snapshot=new HamQth(modeAt,[currentCw with {Utc=modeAt.AddMinutes(-16)}]);UpdateReports();
            if(savedModeLine.Text!=$"Now • No reports on {top} m")
                throw new InvalidOperationException("Expired CW report remained in Any mode history");
            snapshot=new HamQth(modeAt,[currentCw]);
            var historyStation=Station;
            prefs=prefs with {Station=historyStation with {Destination="Custom",CustomName="Paris",CustomGrid="JN18"}};
            UpdateReports();
            if(savedModeLine.Text!=$"Now • CW heard on {top} m via RBN")
                throw new InvalidOperationException("History check followed the dashboard destination");
            prefs=prefs with {Station=historyStation with {Grid="AA00aa"}};UpdateReports();
            if(savedModeLine.Text!="Now • Different home location")
                throw new InvalidOperationException("Old home reports used at a new location");
            prefs=prefs with {Station=historyStation};
            snapshot=new HamQth(modeAt.AddMinutes(-4),[currentCw]);UpdateReports();
            if(savedModeLine.Text!="Now • Reports unavailable" || !PreviewLine(pastCw) ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=beforeModeRead)
                throw new InvalidOperationException("Stale feed or history refresh changed the saved result");
            var openAny=HistoryTuneName("Any mode alert. Open saved",top,"CW","London, UK");
            var beforeAnySwitch=prefs;
            var parisStation=historyStation with {Destination="Custom",CustomGrid="JN18",CustomName="Paris"};
            prefs=prefs with {Station=parisStation,PreviousRoute=null};
            snapshot=new HamQth(SessionNow,[currentCw]);
            DrawHistory();await Task.Delay(200);
            var armSavedMode=$"Alert once for {top} m CW from London, UK";
            var savedModeButton=this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==armSavedMode);
            savedModeButton.BringIntoView();await Snap("any-history-alert");
            var watchProfile=prefs;
            PressBack(savedModeButton);PressBack(savedModeButton);await Task.Delay(180);
            if(PendingAlerts.Count()!=1 || PauseReason(PendingAlerts.Single())!=null ||
                store.Read().History![0].Watch is not {RequiredMode:"CW",FromAnyModeHistory:true,WaitingForGap:true})
                throw new InvalidOperationException("Saved CW alert duplicated, paused or used the current preference");
            Click("Cancel alert");await Task.Delay(180);
            if(store.Read().History![0].Watch!=null)throw new InvalidOperationException("Any mode watch cancellation");
            ClickNamed(armSavedMode);prefs=store.Read();DrawHistory();await Task.Delay(180);
            var savedCheck=backAt.AddMinutes(31);
            snapshot=new HamQth(savedCheck.AddMinutes(-4),[]);
            if(CheckReturns(savedCheck) || !PendingAlerts.Single().Watch!.WaitingForGap)
                throw new InvalidOperationException("Offline gap accepted for saved CW");
            snapshot=new HamQth(savedCheck,[currentCw with {Utc=savedCheck,Mode="RTTY"},parisMatch with {Utc=savedCheck}]);
            if(CheckReturns(savedCheck) || PendingAlerts.Single().Watch!.WaitingForGap)
                throw new InvalidOperationException("Other route or RTTY triggered saved CW");
            var savedHeard=savedCheck.AddSeconds(5);
            snapshot=new HamQth(savedHeard,[currentCw with {Utc=savedHeard}]);
            if(!CheckReturns(savedHeard) || notice==null || PendingAlerts.Any() || Station!=parisStation ||
                store.Read().History![0] is not {OriginalReturn:not null,ListeningMode:"CW",Destination:"London, UK"} ||
                store.Read().History![1].Returned!=watchProfile.History![0].Returned)
                throw new InvalidOperationException("Saved mode alert altered the old result or missed the new one");
            await Task.Delay(200);
            Button SavedPopupAction(string mode)=>notice!.GetVisualDescendants().OfType<Button>().Single(b=>
                b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)==$"Open {top} m {mode} from London, UK");
            var savedPopupSwitch=SavedPopupAction("CW");
            if(savedPopupSwitch.Content is not TextBlock caption || caption.Text!=$"Switch to London, UK  •  {top} m CW")
                throw new InvalidOperationException("Saved popup omitted the destination or mode");
            void CheckSavedPopupDial(string mode,string filename)
            {
                var dial=Listening.ExampleDial(top,mode);
                CheckReturnDial(dial);
                var savedPopupBody=(Control)notice!.Content!;
                var lines=savedPopupBody.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible).ToArray();
                var heading=lines.Single(t=>t.Text==$"Try {mode} on {top} m");
                var frequency=lines.Single(t=>t.Text==dial);
                var tip=lines.Single(t=>t.Text==Listening.TuningTip(mode,dial));
                var action=savedPopupBody.GetVisualDescendants().OfType<Button>().Single(b=>b.Content is TextBlock);
                double Y(Control c)=>c.TranslatePoint(default,savedPopupBody)!.Value.Y;
                if(frequency.FontSize<20 || Y(heading)<0 || Y(heading)>=Y(frequency) || Y(frequency)>=Y(tip) ||
                    Y(tip)>=Y(action) || Y(action)+action.Bounds.Height>savedPopupBody.Bounds.Height)
                    throw new InvalidOperationException("The saved dial and tuning tip must be visible above the shortcut");
                using var image=new RenderTargetBitmap(new PixelSize((int)savedPopupBody.Bounds.Width,(int)savedPopupBody.Bounds.Height));
                image.Render(savedPopupBody);image.Save(filename,PngBitmapEncoderOptions.Default);
            }
            CheckSavedPopupDial("CW","any-watch-popup.png");
            snapshot=new HamQth(SessionNow,[currentCw]);
            PressBack(savedPopupSwitch);await Ready();await Task.Delay(180);
            var afterPopup=store.Read();
            if(historyOpen || activityOpen || notice!=null || selected!=0 || Station!=parisStation with {Destination="DX"} ||
                afterPopup.Station!=Station || alertTune!=new AlertTune(top,"CW") ||
                band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) || !PreviewLine(Listening.ExampleDial(top,"CW")) ||
                afterPopup.PreviousRoute!=RouteSelection.From(parisStation) || afterPopup.LastAlertUtc!=savedHeard ||
                afterPopup.History![0].Outcome!=AlertOutcome.Opened || afterPopup.History[1].Returned!=watchProfile.History![0].Returned)
                throw new InvalidOperationException("Any mode popup did not restore the saved route, band and mode");
            await Snap("any-watch-open");
            var switchedLine=alertSupport??throw new InvalidOperationException("Missing switched alert status");
            var switchedPlan=plan;
            var switchedAt=SessionNow;
            if(!CwConfirmed(top))
                throw new InvalidOperationException("Returned CW did not confirm the saved mode after switching");
            snapshot=new HamQth(switchedAt,[currentCw with {Utc=switchedAt,Mode="RTTY"},parisMatch with {Utc=switchedAt}]);
            UpdateReports();await Snap("any-watch-band-only");
            if(switchedLine.Text!=$"TEST • Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Other route or RBN mode confirmed the saved CW alert");
            var switchedOther=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal),switchedAt,switchedAt)
                .Signals.Single() with {Utc=switchedAt.AddMinutes(-2)};
            snapshot=new HamQth(switchedAt,[switchedOther with {Mode="RTTY"},parisOther with {Utc=switchedAt}]);
            UpdateReports();
            if(alertAlternative?.IsVisible!=false)throw new InvalidOperationException("Wrong route or mode suggested after popup");
            snapshot=new HamQth(switchedAt,[currentCw with {Utc=switchedAt,Mode="RTTY"},switchedOther,
                switchedOther with {Utc=switchedAt,Mode="RTTY"}]);
            UpdateReports();await Snap("any-watch-alternative");
            if(!PreviewLine($"CW heard on {other} m instead") || !PreviewLine(Listening.ExampleDial(other,"CW")) ||
                !PreviewLine("RBN • 2 min ago") || alertTune!=new AlertTune(top,"CW"))
                throw new InvalidOperationException("Missing same-mode alternative or incorrect report age after popup");
            snapshot=new HamQth(switchedAt,[currentCw with {Utc=switchedAt},switchedOther]);
            ClickNamed(tryOther);
            if(alertAlternative?.IsVisible!=false || alertTune!=new AlertTune(top,"CW"))
                throw new InvalidOperationException("Recovered alert band still offered an alternative");
            snapshot=new HamQth(switchedAt,[switchedOther]);UpdateReports();await Task.Delay(150);
            ClickNamed(tryOther);await Task.Delay(180);
            if(alertTune!=new AlertTune(other,"CW",top) || Station!=afterPopup.Station ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || plan!=switchedPlan)
                throw new InvalidOperationException("Trying a CW alternative changed the route, mode or forecast");
            var beforeGoingBack=originalBandStatus??throw new InvalidOperationException("Original alert missing");
            if(beforeGoingBack.Text!=$"Last 15 min • No reports on {top} m")
                throw new InvalidOperationException("Alternative report counted on the original alert band");
            var beforeWatch=prefs;
            var followAt=SessionNow;
            prefs=prefs with {LastAlertUtc=followAt.AddMinutes(-20)};
            if(originalWatch!=null)throw new InvalidOperationException("Alternative started a watch without consent");
            Click(armOriginal);
            var quietEnd=TimeZoneInfo.ConvertTime(followAt.AddMinutes(10),TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            if(originalWatch is not {RequiredMode:"CW",WaitingForGap:false} || !alertTimer.IsEnabled ||
                originalAlertNote?.Text?.Contains($"quiet until {quietEnd:HH:mm:ss}")!=true)
                throw new InvalidOperationException("Missing quiet period after the one-time alert");
            await Snap("any-watch-original-armed");
            snapshot=new HamQth(switchedAt,[switchedOther,currentCw with {Mode="RTTY",Utc=switchedAt},
                parisMatch with {Utc=switchedAt}]);
            UpdateReports();await Snap("any-watch-original-band-only");
            if(beforeGoingBack.Text!=$"Band only • CW unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("Wrong mode or route confirmed the original alert band");
            snapshot=new HamQth(switchedAt,[switchedOther,currentCw with {Utc=switchedAt}]);
            UpdateReports();await Snap("any-watch-original-match");
            if(beforeGoingBack!=originalBandStatus || !beforeGoingBack.IsEffectivelyVisible ||
                beforeGoingBack.Text!=$"Band and mode match • CW heard\n{top} m via RBN • less than a minute ago" ||
                alertTune!=new AlertTune(other,"CW",top) || plan!=switchedPlan || notice!=null)
                throw new InvalidOperationException("Original recovery changed selection or failed to refresh");
            var early=followAt.AddMinutes(1);
            snapshot=new HamQth(early,[currentCw with {Utc=early}]);
            if(CheckOriginalAlert(early))throw new InvalidOperationException("Original alert bypassed quiet time");
            var later=followAt.AddMinutes(31);
            snapshot=new HamQth(later,[currentCw with {Utc=early},currentCw with {Utc=later,Mode="RTTY"},parisMatch with {Utc=later}]);
            if(CheckOriginalAlert(later) || originalWatch==null)
                throw new InvalidOperationException("Expired, wrong-mode or off-route report triggered an alert");
            var sentAt=later.AddMinutes(1);
            snapshot=new HamQth(sentAt,[currentCw with {Utc=sentAt}]);
            if(!CheckOriginalAlert(sentAt) || originalWatch!=null || notice==null ||
                store.Read().LastAlertUtc!=sentAt || alertTune!=new AlertTune(other,"CW",top) || plan!=switchedPlan)
                throw new InvalidOperationException("Missing return alert or automatic band change");
            await Task.Delay(180);
            var returnButton=PopupBack();
            if(returnButton.Bounds.Width<300 || !notice.GetVisualDescendants().OfType<TextBlock>()
                .Any(t=>t.Text?.Contains("Tune your radio manually.")==true))
                throw new InvalidOperationException("Missing direct return guidance");
            PressBack(returnButton);await Task.Delay(180);
            if(notice!=null || alertTune!=new AlertTune(top,"CW") || selected!=0 ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) || Station!=afterPopup.Station ||
                plan!=switchedPlan || store.Read().History?[0].Outcome!=AlertOutcome.Opened)
                throw new InvalidOperationException("One-time alert did not reopen the original band and mode");
            var repeatAt=sentAt.AddMinutes(31);
            snapshot=new HamQth(repeatAt,[currentCw with {Utc=repeatAt}]);
            if(CheckOriginalAlert(repeatAt))throw new InvalidOperationException("One-time return alert repeated");
            prefs=beforeWatch;store.Write(afterPopup);
            snapshot=new HamQth(switchedAt,[switchedOther,currentCw with {Utc=switchedAt}]);
            SyncAlertTimer();UpdateReports();
            switchedLine=alertSupport!;
            snapshot=new HamQth(switchedAt,[currentCw with {Utc=switchedAt.AddMinutes(-16)}]);UpdateReports();
            if(switchedLine.Text!=$"TEST • Last 15 min • No reports on {top} m" || alertAlternative?.IsVisible!=false)
                throw new InvalidOperationException("Expired CW report remained after switching");
            snapshot=new HamQth(switchedAt.AddMinutes(-4),[currentCw]);UpdateReports();
            if(switchedLine.Text!="TEST • Last 15 min • Reports unavailable" || switchedLine!=alertSupport ||
                plan!=switchedPlan || notice!=null ||
                System.Text.Json.JsonSerializer.Serialize(store.Read())!=System.Text.Json.JsonSerializer.Serialize(afterPopup))
                throw new InvalidOperationException("Feed loss changed the saved alert, forecast or planner");
            // The saved shortcut must still work if a temporary alternative is already selected on this route.
            var ftPopupEntry=AlertEntry.BandReturn(SessionNow,Station,top,"FT8");
            prefs=prefs with {History=ftPopupEntry.Prepend(prefs.History)};
            SelectListeningBand(new AlertTune(other,"FT8",top));RenderPage();
            ShowPopup($"Try {top} m again  •  FT8","Nearby receivers heard FT8 from London, UK. Your reception may differ.",
                false,null,returned:new(top,SessionNow,null),
                returnLink:new(ftPopupEntry,Station,new AlertTune(top,"FT8"),null,true));
            await Task.Delay(180);
            CheckSavedPopupDial("FT8","any-watch-ft8.png");
            var sameRouteAction=SavedPopupAction("FT8");
            if(sameRouteAction.Content is not TextBlock openCaption || openCaption.Text!=$"Open London, UK  •  {top} m FT8")
                throw new InvalidOperationException("Same-route shortcut omitted the saved FT8 selection");
            PressBack(sameRouteAction);await Task.Delay(180);
            if(notice!=null || alertTune!=new AlertTune(top,"FT8") || !PreviewLine(Listening.ExampleDial(top,"FT8")) ||
                prefs.PreviousRoute!=afterPopup.PreviousRoute || Station.Mode!=parisStation.Mode)
                throw new InvalidOperationException("Same-route FT8 shortcut lost the previous route or saved mode");
            var ftSwitched=new CurrentRouteReports(Station,ReportState.Available,[new(top,switchedAt.AddMinutes(-2),switchedAt,switchedAt)],true,true);
            RefreshAlertSupport(ftSwitched,switchedAt);
            if(alertSupport?.Text!=$"TEST • Band and mode match • FT8 heard\n{top} m via PSK Reporter • 2 min ago")
                throw new InvalidOperationException("Saved FT8 mode was not checked after the popup");
            RefreshAlertSupport(ftSwitched with {Bands=[new(top,null,switchedAt,switchedAt)],RbnAvailable=true});
            if(alertSupport.Text!=$"TEST • Band only • FT8 unconfirmed\nLast 15 min • {top} m via RBN")
                throw new InvalidOperationException("RBN wrongly confirmed FT8 after switching");
            RefreshAlertSupport(ftSwitched with {Bands=[new(other,switchedAt.AddMinutes(-4),switchedAt,switchedAt)]},switchedAt);
            if(!Equals(alertAlternative?.Tag,other) || alternativeSource?.Text!="PSK Reporter • 4 min ago" ||
                noAlternative?.IsVisible!=false || !PreviewLine(Listening.ExampleDial(other,"FT8")))
                throw new InvalidOperationException("Saved FT8 alert missed a recent FT8 alternative");
            RefreshAlertSupport(ftSwitched with {Ft8Available=false,Bands=[new(other,switchedAt,null)]});
            if(alertAlternative?.IsVisible!=false)throw new InvalidOperationException("Offline FT8 suggestion remained visible");
            prefs=afterPopup;
            Click("Switch back");await Ready();await Task.Delay(160);
            PressBack(savedPopupSwitch);
            if(Station!=parisStation || prefs.PreviousRoute!=null)throw new InvalidOperationException("Closed popup changed route");
            prefs=store.Read();
            if(CheckReturns(savedHeard.AddMinutes(31)) || PendingAlerts.Any() || notice!=null)
                throw new InvalidOperationException("Saved mode alert repeated after reload");
            prefs=watchProfile;store.Write(prefs);SyncAlertTimer();
            snapshot=new HamQth(SessionNow,[currentCw]);historyOpen=true;RenderPage();await Task.Delay(180);
            var anyShortcut=this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==openAny);
            anyShortcut.BringIntoView();await Snap("any-history-switch");
            var savedCwDial=$"Try  •  {Listening.ExampleDial(top,"CW")}";
            if(!PreviewLine("Switch route to London, UK") || !PreviewLine(savedCwDial))
                throw new InvalidOperationException("Saved destination or CW listening example missing");
            prefs=prefs with {Station=parisStation with {Grid="AA00aa"}};
            PressBack(anyShortcut);
            if(!historyOpen || Station.Grid!="AA00aa")throw new InvalidOperationException("Stale saved alert changed home");
            prefs=prefs with {Station=parisStation};
            snapshot=null;UpdateReports();
            if(!PreviewLine(savedCwDial))throw new InvalidOperationException("Offline history lost its listening example");
            ClickNamed(openAny);await Ready();await Task.Delay(200);
            var restoredAny=store.Read();
            if(historyOpen || activityOpen || Station!=parisStation with {Destination="DX"} ||
                restoredAny.Station!=Station || restoredAny.PreviousRoute!=RouteSelection.From(parisStation) ||
                restoredAny.LastAlertUtc!=beforeAnySwitch.LastAlertUtc || selected!=0 ||
                alertTune!=new AlertTune(top,"CW") || band!=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==top) ||
                !PreviewLine(Listening.ExampleDial(top,"CW")) ||
                System.Text.Json.JsonSerializer.Serialize(restoredAny.History)!=System.Text.Json.JsonSerializer.Serialize(beforeAnySwitch.History))
                throw new InvalidOperationException("Saved Any mode shortcut changed history, mode preference or selected the wrong route");
            await Snap("any-history-open");
            historyOpen=true;RenderPage();await Task.Delay(180);
            if(!PreviewLine(savedCwDial))throw new InvalidOperationException("Same route lost the saved mode dial");
            ClickNamed(openAny);await Task.Delay(180);
            if(historyOpen || prefs.PreviousRoute!=RouteSelection.From(parisStation) || alertTune!=new AlertTune(top,"CW"))
                throw new InvalidOperationException("Same-route Any mode shortcut lost the previous route");
            Click("Switch back");await Ready();
            PressBack(anyShortcut);
            if(Station!=parisStation || prefs.PreviousRoute!=null)throw new InvalidOperationException("Old Any mode button changed route");
            var anyAt=SessionNow;
            var londonOther=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal),anyAt,anyAt).Signals.Single();
            var anyTry=$"Try {other} m in CW from London, UK";
            var otherText=$"{other} m • {Listening.ExampleDial(other,"CW")}\nCW heard via RBN.";
            snapshot=new HamQth(anyAt,[parisOther with {Utc=anyAt},londonOther with {Mode="RTTY"}]);
            historyOpen=true;RenderPage();await Task.Delay(180);
            if(PreviewLine(otherText))throw new InvalidOperationException("Wrong route or mode suggested in Any mode history");
            snapshot=new HamQth(anyAt,[londonOther,currentCw with {Mode="RTTY",Utc=anyAt}]);
            UpdateReports();await Task.Delay(180);
            var trySaved=this.GetVisualDescendants().OfType<Button>().Single(b=>
                Avalonia.Automation.AutomationProperties.GetName(b)==anyTry);
            trySaved.BringIntoView();await Snap("any-history-alternative");
            if(!PreviewLine(otherText) || !PreviewLine(pastCw) || !PreviewLine(savedCwDial))
                throw new InvalidOperationException("Missing alternative or saved history dial");
            snapshot=new HamQth(anyAt,[londonOther,currentCw with {Utc=anyAt}]);
            PressBack(trySaved);
            if(!historyOpen || Station!=parisStation || PreviewLine(otherText))
                throw new InvalidOperationException("Original band recovered before alternative click");
            snapshot=new HamQth(anyAt,[londonOther]);UpdateReports();await Task.Delay(180);
            snapshot=new HamQth(anyAt.AddMinutes(-4),[londonOther]);ClickNamed(anyTry);
            if(!historyOpen || PreviewLine(otherText))throw new InvalidOperationException("Stale Any mode alternative");
            snapshot=new HamQth(anyAt,[londonOther]);UpdateReports();await Task.Delay(180);
            ClickNamed(anyTry);await Ready();await Task.Delay(180);
            if(historyOpen || Station!=restoredAny.Station || alertTune!=new AlertTune(other,"CW",top) ||
                !PreviewLine(Listening.ExampleDial(other,"CW")) || prefs.LastAlertUtc!=restoredAny.LastAlertUtc ||
                System.Text.Json.JsonSerializer.Serialize(store.Read().History)!=System.Text.Json.JsonSerializer.Serialize(restoredAny.History))
                throw new InvalidOperationException("Any mode alternative changed saved alert or missed route, band or mode");
            ClickNamed(backBand);await Task.Delay(180);
            if(alertTune!=new AlertTune(top,"CW"))throw new InvalidOperationException("Any mode alternative lost original band");
            Click("Switch back");await Ready();
            prefs=beforeAnySwitch;store.Write(prefs);ResetTime();
            historyOpen=false;RenderPage();await Task.Delay(180);
            prefs=anyProfile with {Station=anyProfile.Station with {Mode="FT8"}};
            var digitalMatch=new BandActivity(top,backAt,backAt);
            ShowPopup("Test","Both sources",false,null,returned:digitalMatch,
                returnLink:new(prefs.History![0],Station,new AlertTune(top,"FT8"),digitalMatch));
            await Task.Delay(180);
            CheckAnyMode("Band and mode match • FT8 heard");
            CheckReturnDial($"Your mode  •  FT8  •  {Listening.ExampleDial(top,"FT8")}");
            DismissAlert();
            prefs=anyProfile;snapshot=anySnapshot;store.Write(prefs);SyncAlertTimer();
            if(!CheckReturns(backAt) || !showingReturn || alertTimer.IsEnabled ||
                store.Read().History![0] is not {Watch:null,Returned.Sources:"RBN"} ||
                notice?.Content is not Control returnedBody)
                throw new InvalidOperationException("Saved one-time alert did not fire");
            await Task.Delay(400);
            using(var image=new RenderTargetBitmap(new PixelSize((int)returnedBody.Bounds.Width,(int)returnedBody.Bounds.Height)))
            {
                image.Render(returnedBody);image.Save("return-popup.png",PngBitmapEncoderOptions.Default);
            }
            var anyButton=notice!.GetVisualDescendants().OfType<Button>().Single(b=>
                b.IsEffectivelyVisible && b.Content as string==$"Open {top} m {Station.Mode}");
            CheckReturnDial($"Your mode  •  {Station.Mode}  •  {Listening.ExampleDial(top,Station.Mode)}");
            CheckAnyMode($"Band only • {Station.Mode} unconfirmed");
            var beforeDismiss=(Station,band,alertTune);
            DismissAlert();PressBack(anyButton);
            if(beforeDismiss!=(Station,band,alertTune))throw new InvalidOperationException("Dismissed alert changed the planner");
            if(dashboardPending is not {IsVisible:false,Child:null})
                throw new InvalidOperationException("Completed alert still on dashboard");
            Click("Heard recently");await Task.Delay(250);Click("Alert history");await Task.Delay(250);
            var pastBandOnly=$"Then • Band only • {Station.Mode} unconfirmed";
            snapshot=new HamQth(SessionNow,[currentCw]);UpdateReports();
            if(anyModeChecks.Single().Status.Text!=$"Now • RBN on {top} m • {Station.Mode} unconfirmed")
                throw new InvalidOperationException("Voice mode cannot be confirmed by CW");
            if(!PreviewLine(pastBandOnly) || store.Read().History![0].Returned?.ModeMatched!=false)
                throw new InvalidOperationException("Missing band-only result from saved alert history");
            if(!PreviewLine($"Try  •  {Station.Mode}  •  {Listening.ExampleDial(top,Station.Mode)}"))
                throw new InvalidOperationException("Band-only alert lost the saved voice dial");
            this.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Text==pastBandOnly).BringIntoView();
            await Snap("return-history-band-only");
            var dialProfile=prefs;
            var voiceCard=prefs.History![0];
            var ftCard=voiceCard with {Metres=40,Returned=voiceCard.Returned! with {PreferredMode="FT8"}};
            prefs=prefs with {History=[ftCard]};DrawHistory();await Task.Delay(180);
            if(!PreviewLine("Try  •  FT8  •  7.074 MHz USB"))
                throw new InvalidOperationException("Saved FT8 history used the current voice preference");
            await Snap("any-history-ft8");
            var ftAlternative=new CurrentRouteReports(Station,ReportState.Available,[new(20,modeAt,null)],true,false);
            RefreshHistoryChecks(ftAlternative,modeAt);await Task.Delay(100);
            const string ftOtherText="20 m • 14.074 MHz USB\nFT8 heard via PSK Reporter.";
            if(!PreviewLine(ftOtherText))throw new InvalidOperationException("Saved FT8 alternative missing");
            RefreshHistoryChecks(ftAlternative with {Bands=[new(20,modeAt,null),new(40,modeAt,null)]},modeAt);
            if(PreviewLine(ftOtherText))throw new InvalidOperationException("FT8 alternative stayed after recovery");
            prefs=prefs with {History=[ftCard with {Returned=new(backAt,"RBN")}]};
            DrawHistory();await Task.Delay(180);
            if(this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text?.StartsWith("Try  •  ")==true))
                throw new InvalidOperationException("An older alert without a saved mode guessed a frequency");
            prefs=dialProfile;DrawHistory();await Task.Delay(180);
            if(CheckReturns(backAt.AddSeconds(5)) || notice!=null || store.Read().LastAlertUtc!=backAt)
                throw new InvalidOperationException("Repeated return alert");
            prefs=prefs with {Alerts=true};
            SyncAlertTimer();
            Click("Alert me once");await Task.Delay(300);
            snapshot=null;
            ScheduleLast();await Task.Delay(250);
            plan=initialPlan;
            Click("Clear history");await Task.Delay(250);Click("Keep history");await Task.Delay(250);
            if(store.Read().History?.Length!=3)throw new InvalidOperationException("Unexpected history removal");
            Click("Clear history");await Task.Delay(250);Click("Delete all");await Task.Delay(250);
            var cleared=store.Read();
            if(cleared.Reminders!=null || cleared.History!=null || cleared.LastAlertUtc!=backAt || !cleared.Alerts)
                throw new InvalidOperationException("Clearing history reset alerts");
            testAlert=false;
            Click("‹  Heard recently");await Task.Delay(300);
            snapshot=null;
            prefs=prefs with {Rbn=false};
            Click("Turn off alerts");await Task.Delay(250);
            if(store.Read().Alerts || alertTimer.IsEnabled || notice!=null)throw new InvalidOperationException("Alerts remained on");
            async Task ResumeSource(string button)
            {
                Click("‹  Planner");await Task.Delay(250);
                testAlert=true;
                prefs=prefs with {History=[demoProfile.History![0]]};
                RefreshDashboardPending();await Task.Delay(180);
                Click("Resume…");await Task.Delay(180);
                if(prefs.Ft8 || prefs.Rbn || ft8!=null || feedRequest!=null)
                    throw new InvalidOperationException("Opening choices started a feed");
                Click(button);await Task.Delay(200);
                if(button=="Turn on FT8")
                {
                    if(prefs.Ft8 || ft8!=null)throw new InvalidOperationException("FT8 connected before consent");
                    Click($"Share {new Ft8Area(Station.Grid).Code} for FT8");await Task.Delay(200);
                }
                var resumed=store.Read();
                if(resumed.Ft8!=(button=="Turn on FT8") || resumed.Rbn!=(button=="Turn on RBN") ||
                    resumed.LastAlertUtc!=backAt || resumed.Alerts ||
                    resumed.History![0].Watch!=demoProfile.History[0].Watch ||
                    !InSummary("1 one-time alert  •  None paused"))
                    throw new InvalidOperationException("Dashboard feed opt-in");
                testAlert=false;
                prefs=prefs with {History=null};
                store.Write(prefs);
                Click("Heard recently");await Task.Delay(300);
            }
            checkingLiveFeeds=true;
            if(Environment.GetCommandLineArgs().Contains("--test-ft8"))
            {
                await ResumeSource("Turn on FT8");
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(50));
                while(ft8?.Current==null)await Task.Delay(250,limit.Token);
                RefreshFt8();await Snap("ft8-live");
                if(reportHeading==null || ft8Switch==null || !ReportOverview().Contains("F T 8") ||
                    !ReadFeed(true,DateTimeOffset.UtcNow,true).Contains("PSK Reporter"))
                    throw new InvalidOperationException("FT8 reading summary");
                Click("Show my route");await Snap("ft8-route");
                if(!store.Read().RouteOnly || !ft8Details!.Text!.Contains("report"))throw new InvalidOperationException("FT8 route");
                Click("Show all destinations");await Task.Delay(300);
                Click("‹  Planner");await Snap("ft8-dashboard");
                if(plan!=initialPlan || !store.Read().Ft8 || ft8Summary==null)throw new InvalidOperationException("FT8 isolation");
                Click("Heard recently");await Task.Delay(300);
                Click("Turn off FT8");await Task.Delay(300);
                if(store.Read().Ft8 || ft8!=null || ft8Timer.IsEnabled)throw new InvalidOperationException("FT8 still enabled");
            }
            if(Environment.GetCommandLineArgs().Contains("--test-rbn"))
            {
                await ResumeSource("Turn on RBN");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(23));
                while(feedRequest!=null)await Task.Delay(80,timeout.Token);
                await Snap("hamqth");
                if(snapshot==null || !store.Read().Rbn || plan!=initialPlan)throw new InvalidOperationException("RBN unavailable or changed plan");
                if(rbnHeading==null || rbnSwitch==null || ReadFeed(false,snapshot.AsOf.AddMinutes(3),false)!="R B N Reports unavailable. Retrying.")
                    throw new InvalidOperationException("Stale RBN reading summary");
                Click("Show my route");await Task.Delay(300);
                Click("‹  Planner");await Snap("route-dashboard");
                if(routeLines?.Children.OfType<TextBlock>().Any(t=>t.Text==RouteName)!=true || plan!=initialPlan)throw new InvalidOperationException("RBN filter isolation");
                Click("Heard recently");await Task.Delay(300);
                Click("Show all destinations");await Task.Delay(300);
                Click("‹  Planner");await Snap("hamqth-dashboard");
                Click("Heard recently");await Task.Delay(300);
                Click("Turn off RBN");await Task.Delay(300);
                if(store.Read().Rbn || snapshot!=null || spotTimer.IsEnabled)throw new InvalidOperationException("Feed still active");
                if(!ReportOverview().Contains("Online reports are off"))throw new InvalidOperationException("Offline reading summary");
            }
            checkingLiveFeeds=false;
            var testFile=Path.GetTempFileName();
            try
            {
                fixture=true;
                Follow(testFile);
                var utc=DateTimeOffset.UtcNow;
                File.AppendAllText(testFile,$"DX de TEST1-#: 14025.0 TEST2 CW 10 dB {utc:HHmm}Z\nDX de TEST3-#: 7074.1 TEST4 FT8 -8 dB {utc.AddMinutes(-2):HHmm}Z\n");
                UpdateReports();
                await Snap("activity-test");
                Click("‹  Planner");await Snap("activity-dashboard");
                if(activitySummary?.Text?.Contains("20 m × 1")!=true || plan!=initialPlan)
                    throw new InvalidOperationException("Reception and prediction separation");
                Click("Heard recently");await Task.Delay(200);
                Click("Stop following");await Task.Delay(200);
                Click("‹  Planner");await Task.Delay(200);
            }
            finally { StopReports();File.Delete(testFile); }
            var beforeResume=prefs;
            testAlert=true;
            var paris=otherRoute with {Destination="Paris, France",Metres=6,
                Watch=otherRoute.Watch! with {CustomGrid="JN18",
                    Route=ReceptionRoute.For(Station with {Destination="Custom",CustomGrid="JN18"})}};
            prefs=prefs with {History=[paris,demoProfile.History![0]],Rbn=true};
            RenderPage();await Task.Delay(250);
            Click("Resume…");await Task.Delay(200);
            if(!InSummary("Recent reports unavailable."))throw new InvalidOperationException("Unavailable preview");
            var observedAt=SessionNow;
            var londonReport=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(packet),observedAt,observedAt);
            snapshot=londonReport;
            UpdateReports();
            if(!InSummary("No match in the last 15 min  •  6 m"))throw new InvalidOperationException("Wrong preview route");
            var parisReport=HamQth.Parse("""
                {"locations":[{"call":"TX","grid":"JN18","source":"callbook"},{"call":"RX","grid":"FN84","source":"skimmer"}],
                "spots":[{"dxcall":"TX","band":"6M","freq":50090,"mode":"CW","age":80,"skimmers":[{"call":"RX"}]}]}
                """u8.ToArray(),observedAt,observedAt);
            snapshot=new HamQth(observedAt,[..parisReport.Signals,..londonReport.Signals]);
            UpdateReports();await Snap("alert-preview-route");
            if(!InSummary("Heard in the last 15 min  •  6 m via RBN") || Station!=beforeResume.Station ||
                prefs.LastAlertUtc!=beforeResume.LastAlertUtc || prefs.History![0]!=paris || notice!=null)
                throw new InvalidOperationException("Preview reports missing or changed watch state");
            if(!InSummary("Will resume  •  6 m from Paris, France (JN18)") ||
                !InSummary($"Will pause  •  {top} m from London, UK"))
                throw new InvalidOperationException("Forward preview");
            Click("Switch route");await Ready();await Snap("switch-back");
            prefs=store.Read();
            bool PreviewLine(string value)=>this.GetVisualDescendants().OfType<TextBlock>()
                .Any(t=>t.IsEffectivelyVisible && t.Text==value);
            if(!PreviewLine("Will pause  •  6 m from Paris, France (JN18)") ||
                !PreviewLine($"Heard in the last 15 min  •  {top} m via RBN") ||
                !PreviewLine($"Will resume  •  {top} m from London, UK"))
                throw new InvalidOperationException("Switch back preview");
            snapshot=snapshot! with {AsOf=observedAt.AddMinutes(-4)};
            UpdateReports();
            if(!PreviewLine("Recent reports unavailable.") ||
                PreviewLine($"Heard in the last 15 min  •  {top} m via RBN"))
                throw new InvalidOperationException("Stale switch back evidence");
            snapshot=londonReport;UpdateReports();
            var previewPlan=plan;
            prefs=prefs with {Favourites=[Favourite.From(Station),new Favourite("DX")]};
            Click("Favourites");await WaitForPicks();
            var heardLondon=$"Heard on {top} m • RBN";
            const string voiceEvidence="Band only • SSB voice unconfirmed";
            var londonSupport=$"{heardLondon}\n{voiceEvidence}";
            var londonBadge=initialPlan.FirstWeak?"Worth a try • heard, but weak":"Try first • predicted and heard";
            if(!PreviewLine(londonBadge) || PreviewLine("Try first • prediction only") ||
                !PreviewLine(londonSupport) || !PreviewLine($"No report on {previewPlan!.FirstMetres()} m yet"))
                throw new InvalidOperationException("Favourite evidence crossed routes or missed the predicted band");
            await Snap("favourite-support");
            snapshot=londonReport with {AsOf=observedAt.AddMinutes(-4)};
            UpdateReports();
            if(PreviewLine(londonSupport) || PreviewLine(londonBadge) || !PreviewLine("Reports unavailable") ||
               PreviewLine("Try first • prediction only")!=(!initialPlan.FirstWeak || !previewPlan.FirstWeak))
                throw new InvalidOperationException("Stale favourite report remained visible");
            snapshot=londonReport;UpdateReports();
            if(!PreviewLine(londonBadge) || !PreviewLine(londonSupport) || comparingFavourites!=null || plan!=previewPlan ||
                prefs.LastAlertUtc!=beforeResume.LastAlertUtc || notice!=null)
                throw new InvalidOperationException("Favourite report refresh changed predictions or alerts");
            var beforeFavouriteAlerts=prefs;
            // Two reports on the respective predicted bands. Only Paris has the selected CW mode.
            prefs=prefs with {Station=Station with {Mode="CW"}};
            RenderPage();await WaitForPicks();
            var parisBand=plan!.FirstMetres();
            var parisCw=parisReport.Signals.Single() with {Band=parisBand,
                Hz=Privileges.Allocation(parisBand).Ranges[0].LowHz+10000};
            var londonRtty=londonReport.Signals.Single() with {Mode="RTTY"};
            snapshot=new HamQth(observedAt,[parisCw,londonRtty]);
            UpdateReports();
            var modeBadge=plan.FirstWeak?"Mode heard • weak prediction":"Try first • your mode heard";
            if(!PreviewLine(modeBadge) || PreviewLine(londonBadge) ||
                !PreviewLine($"Heard on {parisBand} m • RBN\nBand and mode match • CW heard") ||
                !PreviewLine($"{heardLondon}\nBand only • CW unconfirmed"))
                throw new InvalidOperationException("Dashboard did not prioritise the mode match");
            await Snap("favourite-mode-priority");
            snapshot=new HamQth(observedAt,[londonRtty]);
            UpdateReports();
            if(PreviewLine(modeBadge) || !PreviewLine(londonBadge) || notice!=null)
                throw new InvalidOperationException("Dashboard retained an expired mode highlight");
            prefs=prefs with {Alerts=false,History=null,LastAlertUtc=null};
            ToggleFavouriteAlerts();
            ToggleFavouriteAlerts("Only when my mode is heard");
            if(!store.Read().FavouriteModeOnly || !WatchingFavourites)throw new InvalidOperationException("CW filter not saved");
            await Snap("favourite-mode-filter");
            var filteredKey=new Request(Station with {Destination="DX"},start.ToUnixTimeSeconds()/3600,prefs.Sunspots);
            favouritePicks[filteredKey]=favouritePicks[filteredKey] with {Weak=false};
            await CheckFavouriteAlerts();
            if(notice!=null || prefs.LastAlertUtc!=null || prefs.History!=null)
                throw new InvalidOperationException("Band-only favourite triggered a filtered alert");
            snapshot=londonReport;
            await CheckFavouriteAlerts();await Task.Delay(200);
            if(!showingFavourite || store.Read().History is not [{ModeMatched:true,ListeningMode:"CW"}])
                throw new InvalidOperationException("Filtered favourite missed the later CW report");
            DismissAlert();
            prefs=beforeFavouriteAlerts;Save();
            RenderPage();await WaitForPicks();previewPlan=plan;
            void ToggleFavouriteAlerts(string label="Alert me for favourites")
            {
                var control=this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Content as string==label);
                control.IsChecked=control.IsChecked!=true;
                control.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            if(prefs.AlertFavourites || prefs.FavouriteModeOnly)throw new InvalidOperationException("Favourite notifications must be opt-in");
            var londonKey=new Request(Station with {Destination="DX"},start.ToUnixTimeSeconds()/3600,prefs.Sunspots);
            var originalLondon=favouritePicks[londonKey];
            prefs=prefs with {LastAlertUtc=null,Alerts=false,History=null};
            ToggleFavouriteAlerts();
            if(!store.Read().AlertFavourites || !alertTimer.IsEnabled)throw new InvalidOperationException("Favourite opt-in not saved");
            ToggleFavouriteAlerts("Only when my mode is heard");
            if(WatchingFavourites || !PreviewLine("Paused. Only FT8 and CW can be confirmed. Change mode or untick the mode filter."))
                throw new InvalidOperationException("Unsupported mode must explain paused alerts");
            ToggleFavouriteAlerts("Only when my mode is heard");
            Click("Favourites");
            // Exercise both outcomes independent of the real hourly model result.
            favouritePicks[londonKey]=originalLondon with {Weak=true};
            await CheckFavouriteAlerts();
            if(notice!=null || prefs.LastAlertUtc!=null)throw new InvalidOperationException("Weak favourite alerted");
            favouritePicks[londonKey]=originalLondon with {Weak=false};
            await CheckFavouriteAlerts();await Task.Delay(400);
            var alertTuning=$"{Station.Mode}  •  {Listening.ExampleDial(top,Station.Mode)}";
            if(!showingFavourite || notice?.Content is not Control favouriteBody ||
                !favouriteBody.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains(voiceEvidence)==true) ||
                !favouriteBody.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Listen  •  "+alertTuning && ToolTip.GetTip(t)!=null) ||
                store.Read().History is not [{FavouriteRoute:not null,Sources:"RBN",Destination:"London, UK",ModeMatched:false}] ||
                plan!=previewPlan || Station!=beforeFavouriteAlerts.Station || favouritesOpen)
                throw new InvalidOperationException("Background favourite notification failed");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)favouriteBody.Bounds.Width,(int)favouriteBody.Bounds.Height)))
            {
                bitmap.Render(favouriteBody);bitmap.Save("favourite-alert.png",PngBitmapEncoderOptions.Default);
            }
            var shortcut=favouriteBody.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Switch to favourite");
            shortcut.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Ready();await Task.Delay(180);
            if(notice!=null || store.Read().Station!=londonKey.Station || selected!=0 ||
                prefs.PreviousRoute!=RouteSelection.From(beforeFavouriteAlerts.Station))
                throw new InvalidOperationException("Favourite popup shortcut failed");
            Click("Switch back");await Ready();await Task.Delay(180);
            prefs=store.Read() with {LastAlertUtc=observedAt.AddHours(-1)};
            await CheckFavouriteAlerts();
            if(notice!=null || prefs.History is not [{Outcome:AlertOutcome.Opened}])
                throw new InvalidOperationException("Continuing favourite match repeated");
            Click("Favourites");await Task.Delay(180);
            ToggleFavouriteAlerts();
            if(store.Read().AlertFavourites || alertTimer.IsEnabled)throw new InvalidOperationException("Favourite alerts still enabled");
            var favouriteEntry=prefs.History![0];
            if(favouriteEntry.ListeningMode!=Station.Mode ||
                FavouriteDial(favouriteEntry with {ListeningMode="FT8",Metres=40},true).Text!="Suggested then  •  FT8  •  7.074 MHz USB" ||
                FavouriteDial(favouriteEntry with {ListeningMode=null},true).Text!="Using your current mode  •  "+alertTuning)
                throw new InvalidOperationException("Favourite alert tuning history");
            if(AlertDestination(favouriteEntry with {Destination="Other town"})!=null ||
                AlertDestination(favouriteEntry with {FavouriteRoute=ReceptionRoute.For(Station)})!=null)
                throw new InvalidOperationException("Alert accepted a different favourite");
            prefs=prefs with {Favourites=null};
            if(AlertDestination(favouriteEntry)!=null)throw new InvalidOperationException("Removed favourite still switchable");
            prefs=beforeFavouriteAlerts with {History=favouriteEntry.Prepend(beforeFavouriteAlerts.History)};
            Save();RenderPage();await Task.Delay(150);
            var historyPlan=plan;
            Click("Heard recently");await Task.Delay(200);Click(HistoryLabel());await WaitForPicks();
            var currentEvidence=$"{heardLondon} • last 15 min\n{voiceEvidence}";
            bool ShowsLater()=>originalLondon.Later is {} text && PreviewLine(text);
            if(ShowsLater()!=originalLondon.Weak)
                throw new InvalidOperationException("Missing or unexpected favourite retry");
            if(!PreviewLine("Suggested then  •  "+alertTuning) || !PreviewLine(currentEvidence) || !PreviewLine($"{Station.Mode} • {originalLondon.Dial}") ||
               !PreviewLine(originalLondon.Weak?"Worth a try now • heard, but weak":"Worth trying now • predicted and heard"))
                throw new InvalidOperationException("Missing current evidence on historical favourite");
            snapshot=londonReport with {AsOf=observedAt.AddMinutes(-5)};
            UpdateReports();
            if(ShowsLater()!=originalLondon.Weak || PreviewLine(currentEvidence) || !PreviewLine(voiceEvidence) || !PreviewLine("Reports unavailable") ||
               !PreviewLine(originalLondon.Weak?"May be hard to hear now":"Promising now • prediction only"))
                throw new InvalidOperationException("Favourite history reused stale evidence");
            snapshot=londonReport;UpdateReports();
            var originalHistory=prefs.History;
            prefs=prefs with {History=(favouriteEntry with {Metres=other}).Prepend(originalHistory)};
            DrawHistory();await WaitForPicks();
            if(!PreviewLine($"Band changed • {Station.Mode} • {originalLondon.Dial}") ||
               !PreviewLine(currentEvidence) || Station!=beforeFavouriteAlerts.Station || plan!=historyPlan ||
               store.Read().History![0]!=favouriteEntry || notice!=null)
                throw new InvalidOperationException("History comparison changed the saved alert, route or current plan");
            prefs=prefs with {History=originalHistory};
            // Exercise a different band from the original alert even in a strong hour.
            var retryRow=Array.FindIndex(ExperimentalPlan.Bands,b=>b.Metres==other);
            var retryReadings=initialPlan.Readings.Select((reading,i)=>{
                var levels=new double[7];
                levels[ExperimentalPlan.Column(retryRow)]=i==2?55:10;
                return reading with {SnrDb=levels};
            }).ToArray();
            var retryHours=initialPlan.Hours.Select(h=>{
                var values=Enumerable.Repeat(Outlook.Weak,7).ToArray();
                values[retryRow]=Outlook.First;
                return h with {Values=values};
            }).ToArray();
            var retryPick=FavouritePick.From(initialPlan with {Hours=retryHours,Readings=retryReadings},londonKey.Station);
            favouritePicks[londonKey]=retryPick;
            DrawHistory();await WaitForPicks();
            var remindLabel=$"Remind me about {other} metres from London, UK. {SpokenReminderTime(retryPick.Reminder!)}.";
            this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Switch to favourite").BringIntoView();
            await Snap("favourite-reminder");
            ClickNamed(remindLabel);await WaitForPicks();
            var savedFavourite=store.Read().Reminders!.Single();
            if(savedFavourite!=retryPick.Reminder || savedFavourite.Route!=favouriteEntry.FavouriteRoute ||
                savedFavourite.DueUtc!=retryHours[2].Local || savedFavourite.Metres!=other ||
                historyPlan!=plan || Station!=beforeFavouriteAlerts.Station ||
                this.GetVisualDescendants().OfType<Button>().Any(b=>Avalonia.Automation.AutomationProperties.GetName(b)==remindLabel))
                throw new InvalidOperationException("Favourite reminder saved incorrectly or duplicate offered");
            Click("Cancel reminder");await WaitForPicks();
            if(store.Read().Reminders!=null)throw new InvalidOperationException("Favourite reminder cancellation");
            ClickNamed(remindLabel);await WaitForPicks();
            prefs=store.Read();
            var previousSnapshot=snapshot;
            if(ReminderDial(40,"Digital",false).Text!="Listen  •  FT8  •  7.074 MHz USB" ||
                ReminderDial(40,"CW",true).Text!=$"40 m  •  {Listening.ExampleDial(40,"CW")}" ||
                ReminderDial(20,"FT4",true).Text!="20 m  •  FT4  •  14.080 MHz USB" ||
                ReminderDial(40,"WSPR",false).Text!="Listen  •  WSPR  •  7.0386 MHz USB" ||
                ReminderDial(30,"SSB voice",false).Text?.Contains("Modes & help")!=true)
                throw new InvalidOperationException("Reminder dial formatting");
            snapshot=HamQth.Parse(System.Text.Encoding.UTF8.GetBytes(testSignal),savedFavourite.DueUtc,savedFavourite.DueUtc);
            var cwEvidence=Stack(5);
            DrawReminderEvidence(cwEvidence,[savedFavourite],savedFavourite.DueUtc,"CW");
            if(!cwEvidence.Children.OfType<TextBlock>().Any(t=>t.Text=="Band and mode match • CW heard") ||
                ReportMode(new BandActivity(other,savedFavourite.DueUtc,null),"FT8").Text!="Band and mode match • FT8 heard")
                throw new InvalidOperationException("Favourite reminder missed explicit mode evidence");
            CheckReminders(savedFavourite.DueUtc);await Task.Delay(400);
            bool ReminderLine(string value)=>notice!.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains(value)==true);
            var expectedDial=$"Listen  •  {Station.Mode}  •  {Listening.ExampleDial(other,Station.Mode)}";
            if(!showingReminder || store.Read().Reminders!=null || Station!=beforeFavouriteAlerts.Station ||
                notice?.Content is not Control favouriteReminderBody || !ReminderLine("London, UK") || !ReminderLine(expectedDial) ||
                !ReminderLine("Saved prediction  •  Experimental") || !ReminderLine($"Reports support {other} m  •  RBN") ||
                !ReminderLine(voiceEvidence) || ReminderLine("Band and mode match"))
                throw new InvalidOperationException("Favourite reminder popup missing or changed route");
            using(var picture=new RenderTargetBitmap(new PixelSize((int)favouriteReminderBody.Bounds.Width,(int)favouriteReminderBody.Bounds.Height)))
            {
                picture.Render(favouriteReminderBody);picture.Save("favourite-reminder-reports.png",PngBitmapEncoderOptions.Default);
            }
            snapshot=snapshot with {AsOf=SessionNow.AddMinutes(-5)};
            await Task.Delay(2200);
            if(notice?.Content!=favouriteReminderBody || !ReminderLine(expectedDial) || ReminderLine("Reports support") ||
                ReminderLine(voiceEvidence) || ReminderLine("Band and mode match") || !ReminderLine("Recent reports are unavailable"))
                throw new InvalidOperationException("Favourite reminder retained stale reports");
            snapshot=previousSnapshot;
            var reminderShortcut=favouriteReminderBody.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Switch to favourite");
            reminderShortcut.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(200);
            if(notice!=null || historyOpen || Station!=beforeFavouriteAlerts.Station ||
                !PreviewLine("Will pause  •  6 m from Paris, France (JN18)") ||
                !PreviewLine($"Will resume  •  {top} m from London, UK"))
                throw new InvalidOperationException("Reminder skipped route preview");
            Click("Switch route");await Ready();await Task.Delay(180);
            if(store.Read().Station!=londonKey.Station || selected!=0 ||
                prefs.PreviousRoute!=RouteSelection.From(beforeFavouriteAlerts.Station))
                throw new InvalidOperationException("Reminder shortcut failed");
            Click("Switch back");await Ready();await Task.Delay(180);
            CheckReminders(savedFavourite.DueUtc.AddSeconds(1));
            if(notice!=null)throw new InvalidOperationException("Favourite reminder replayed");
            Click("Heard recently");await Task.Delay(200);Click(HistoryLabel());await WaitForPicks();
            favouritePicks[londonKey]=originalLondon;
            DrawHistory();await WaitForPicks();
            this.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Switch to favourite").BringIntoView();
            await Snap("favourite-history");
            Click("Switch to favourite");await Snap("favourite-preview");
            if(historyOpen || activityOpen || Station!=beforeFavouriteAlerts.Station ||
                !PreviewLine("Will pause  •  6 m from Paris, France (JN18)") ||
                !PreviewLine($"Will resume  •  {top} m from London, UK"))
                throw new InvalidOperationException("History shortcut bypassed the alert preview");
            Click("Switch route");await Ready();await Task.Delay(180);
            if(store.Read().Station!=londonKey.Station || prefs.PreviousRoute!=RouteSelection.From(beforeFavouriteAlerts.Station))
                throw new InvalidOperationException("History switch failed");
            Click("Switch back");await Ready();
            previewPlan=plan;
            prefs=beforeFavouriteAlerts;Save();favouritesOpen=true;RenderPage();await WaitForPicks();
            ClickNamed("Switch to London, UK");await Task.Delay(200);
            if(!PreviewLine("Will pause  •  6 m from Paris, France (JN18)") ||
                !PreviewLine($"Will resume  •  {top} m from London, UK") || Station.Destination!="Custom" || plan!=previewPlan)
                throw new InvalidOperationException("Favourite skipped route preview");
            Click("Keep route");await Task.Delay(150);
            prefs=prefs with {Favourites=null};
            this.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.ItemsSource==Station.Options).SelectedItem="Regional";
            await Task.Delay(250);
            if(Station.Destination!="Custom" || plan!=previewPlan || store.Read().Station!=Station ||
                !PreviewLine("Switch to "+RouteLabel(Station with {Destination="Regional"})+"?"))
                throw new InvalidOperationException("Manual preview changed route");
            Click("Keep route");await Task.Delay(180);
            Click("Settings");await Task.Delay(250);
            this.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.ItemsSource==Station.Options).SelectedItem="DX";
            await Task.Delay(180);
            if(!PreviewLine($"Will resume  •  {top} m from London, UK") ||
                !PreviewLine($"Heard in the last 15 min  •  {top} m via RBN") || Station.Destination!="Custom")
                throw new InvalidOperationException("Settings alert preview");
            Click("Cancel");await Task.Delay(250);
            if(prefs.PreviousRoute!=RouteSelection.From(beforeResume.Station) || Station.CustomGrid!="JN18" ||
                !paris.Watch!.OnRoute(paris,Station))
                throw new InvalidOperationException("Missing previous route after resuming custom alert");
            // The shortcut remains available after the alert is removed and settings are reloaded.
            prefs=prefs with {History=null};
            DrawHistory();await Task.Delay(250);
            if(PreviewLine("Will pause  •  6 m from Paris, France (JN18)"))
                throw new InvalidOperationException("Removed alert remained in preview");
            Click("Switch back");await Ready();
            var restoredRoute=store.Read();
            if(restoredRoute.Station!=beforeResume.Station || !restoredRoute.Rbn || restoredRoute.PreviousRoute!=null ||
                restoredRoute.LastAlertUtc!=beforeResume.LastAlertUtc || selected!=0 ||
                this.GetVisualDescendants().OfType<Button>().Any(b=>b.Content as string=="Switch back"))
                throw new InvalidOperationException("Switch back changed unrelated settings or did not restore destination");
            testAlert=false;
            snapshot=null;
            prefs=beforeResume;Save();RenderPage();await Task.Delay(200);
            Click("Settings");await Task.Delay(200);
            var selectors=this.GetVisualDescendants().OfType<ComboBox>();
            selectors.Single(b=>b.ItemsSource==Station.Antennas).SelectedItem="EFHW";
            await Task.Delay(150);
            selectors.Single(b=>b.Items.Contains("ft")).SelectedItem="ft";
            selectors.Single(b=>b.Items.Contains("80 m")).SelectedItem="80 m";
            var wireHeight=this.GetVisualDescendants().OfType<TextBox>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Antenna height");
            wireHeight.Text="0";
            Click("Save on device");
            if(!editing)throw new InvalidOperationException("Zero height accepted");
            wireHeight.Text="35";
            selectors.Single(b=>b.Items.Contains("Inverted V") && b.Items.Contains("Horizontal")).SelectedItem="Sloper (feed low)";
            selectors.Single(b=>b.Items.Contains("NE (45°)")).SelectedItem="NE (45°)";
            await Task.Delay(150);
            var bottom=this.GetVisualDescendants().OfType<TextBox>().Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Lower wire height");
            bottom.Text="36";
            Click("Save on device");
            if(!editing)throw new InvalidOperationException("Impossible sloper accepted");
            bottom.Text="10";
            bottom.BringIntoView();
            await Snap("antenna");
            Click("Save on device");await Ready();await Snap("efhw");
            if(!this.GetVisualDescendants().OfType<Dial>().Any())throw new InvalidOperationException("Missing EFHW compass");
            RequestedThemeVariant=ThemeVariant.Light;await Snap("compass-light");
            RequestedThemeVariant=ThemeVariant.Dark;await Snap("compass-dark");
            var saved=store.Read().Station.Pattern();
            if(saved.Shape!=WireShape.SloperUp || saved.WireDegrees!=45 || saved.Fundamental!=80 ||
                saved.HeightMetres!=35*.3048 || saved.LowMetres!=10*.3048 ||
                initialPlan.Readings.SelectMany(h=>h.SnrDb).SequenceEqual(plan!.Readings.SelectMany(h=>h.SnrDb)))
                throw new InvalidOperationException("EFHW update");
            var sloperPlan=plan!;
            Click("Settings");await Task.Delay(200);
            selectors.Single(b=>b.Items.Contains("Horizontal")).SelectedItem="Inverted V";
            await Task.Delay(150);
            selectors.Single(b=>b.Items.Contains("Horizontal")).BringIntoView();
            await Snap("inverted-v");
            Click("Save on device");await Ready();await Snap("vee-forecast");
            if(store.Read().Station.EfHwShape!=WireShape.InvertedV ||
                sloperPlan.Readings.SelectMany(h=>h.SnrDb).SequenceEqual(plan!.Readings.SelectMany(h=>h.SnrDb)))
                throw new InvalidOperationException("V update");
            Click("Use sample");await Task.Delay(150);
            if(prefs.Experimental || plan!=null)throw new InvalidOperationException("Return to sample");
            Click("Use predictions");await Ready();
            TogglePlanner();await Snap("forecast-chart");
            Click("★");await Task.Delay(150);
            if(band==null || plan!.Hours[selected].Values[band.Value]!=Outlook.First)
                throw new InvalidOperationException("Model selection mismatch");
            foreach(int m in new[]{80,20})
            {
                var cell=this.GetVisualDescendants().OfType<Button>().First(b=>
                    Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith($"{m} metres.",StringComparison.Ordinal)==true);
                cell.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Snap($"pattern-{m}");
                if(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.StartsWith($"{m} m pattern")==true))
                    throw new InvalidOperationException("Compass selection");
            }
            await CompareAntennas(20,plan!.Hours[selected].Local,true);
            Click("Technical details");await Snap("forecast-details");
            var detailBand=band??Array.IndexOf(plan!.Hours[selected].Values,Outlook.First);
            if(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==Range(ExperimentalPlan.Bands[detailBand])))
                throw new InvalidOperationException("Band range missing from expanded details");
            var assumption=this.GetVisualDescendants().OfType<ComboBox>().Single(b=>b.SelectedItem is int);
            assumption.SelectedItem=100;
            await Ready();await Task.Delay(100);
            if(plan!.Sunspots!=100 || store.Read().Sunspots!=100)throw new InvalidOperationException("Scenario update");
            Click("Hide technical details");await Task.Delay(200);
            Click("Modes & help");await Task.Delay(150);Click("FT8");await Task.Delay(150);
            Click("‹  Planner");await Ready();await Snap("forecast-ft8");
            CheckDial("FT8");
            if(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("FT8 decoder")==true))
                throw new InvalidOperationException("Experimental dial missing");
            TogglePlanner();await Task.Delay(170);
            void Route(string value)=>this.GetVisualDescendants().OfType<ComboBox>()
                .Single(b=>b.SelectedItem is string).SelectedItem=value;
            prefs=prefs with {PreviousRoute=RouteSelection.From(Station with {Destination="Regional"})};
            Route("Nearby");await Task.Delay(400);
            if(store.Read().PreviousRoute!=null)throw new InvalidOperationException("Manual route change kept old shortcut");
            if(plan!=null || modelProblem==null)throw new InvalidOperationException("Nearby fallback");
            await Snap("forecast-unavailable");
            Route("Regional");ChangeSource(false);await Task.Delay(180);
            if(plan!=null || store.Read().Experimental)throw new InvalidOperationException("Late result");
            Route("DX");await Task.Delay(150);
            var beforeCompass=prefs;
            prefs=prefs with {Station=Station with {EfHwDegrees=null}};
            RenderPage();await Snap("compass-unsure");
            prefs=prefs with {Station=Station with {Destination="Regional",EfHwDegrees=0,EfHwShape=WireShape.Horizontal}};
            RenderPage();await Snap("compass-side");
            prefs=prefs with {Station=Station with {Destination="Custom",CustomGrid=Station.Grid}};
            RenderPage();await Snap("compass-no-bearing");
            prefs=beforeCompass;RenderPage();await Task.Delay(150);
            foreach(var (kind,value,file) in new[]{("Dipole","North–South","dipole"),("Vertical","","vertical"),
                ("Yagi","East","beam"),("Magnetic loop","NE–SW","loop")})
            {
                Click("Settings");await Task.Delay(180);
                selectors.Single(b=>b.ItemsSource==Station.Antennas).SelectedItem=kind;
                await Task.Delay(180);
                if(value!="")selectors.Single(b=>b.IsVisible && b.IsEffectivelyVisible && b.Items.Contains(value)).SelectedItem=value;
                Click("Save on device");await Task.Delay(180);
                if(store.Read().Station.Antenna!=kind || Station.Pattern().PatternFor(20)==null ||
                    !this.GetVisualDescendants().OfType<Dial>().Any())throw new InvalidOperationException("Antenna compass "+kind);
                RequestedThemeVariant=file is "dipole" or "loop"?ThemeVariant.Light:ThemeVariant.Dark;
                await Snap("pattern-"+file);
            }
            if(Station.DipoleAxis!=0 || Station.BeamHeading!=90 || Station.LoopAxis!=45 || Station.EfHwDegrees!=45)
                throw new InvalidOperationException("Independent orientations");
            prefs=beforeCompass;Save();RenderPage();await Task.Delay(180);
        }
        Click("Modes & help");await Task.Delay(230);
        var ft8Button=this.GetVisualDescendants().OfType<Button>().First(b=>b.Content as string=="FT8");
        if(ToolTip.GetTip(ft8Button)==null || string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetHelpText(ft8Button)))
            throw new InvalidOperationException("Missing mode help");
        Click("FT8");Height=850;await Snap("modes");
        Height=615;
        Click("‹  Planner");await Snap("ft8");
        if(store.Read().Station.Mode!="FT8")throw new InvalidOperationException("Mode persistence");
        Click("Pin");
        if(!Topmost || !store.Read().Pin)throw new InvalidOperationException("Pin");
        await Task.Delay(120);
        Click("Unpin");
        TogglePlanner();await Snap("chart");
        Click("★");
        if(band is null)throw new InvalidOperationException("Chart selection");
        await Task.Delay(150);
        if(plannerSummary==null || Avalonia.Automation.AutomationProperties.GetName(plannerSummary) is not {} cellSpeech ||
            listeningDial?.Text is not {} cellDial || !cellSpeech.Contains(cellDial.Replace("MHz","megahertz")+", F T 8.") ||
            !cellSpeech.Contains(prefs.Experimental?"Experimental prediction.":"Practice sample.") ||
            ShowRouteActivity!=cellSpeech.Contains("route",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Selected planner cell lost its FT8 dial or source");
        Click("Now");await Task.Delay(150);
        if(selected!=0 || band!=null || plannerSummary==null || listeningDial?.Text is not {} currentDial ||
            Avalonia.Automation.AutomationProperties.GetName(plannerSummary) is not {} nowSpeech ||
            !nowSpeech.StartsWith("This hour. ") || !nowSpeech.Contains(currentDial.Replace("MHz","megahertz")+", F T 8.") ||
            !nowSpeech.Contains(prefs.Experimental?"Experimental prediction.":"Practice sample.") ||
            ShowRouteActivity!=nowSpeech.Contains("route",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Now lost its current FT8 frequency or forecast source");
        Click("Settings");await Snap("settings");
        var inputs=this.GetVisualDescendants().OfType<TextBox>().ToArray();
        var choices=this.GetVisualDescendants().OfType<ComboBox>();
        choices.Single(b=>b.ItemsSource==Station.Antennas).SelectedItem="EFHW";
        inputs[0].Text="FN02";
        await Task.Delay(120);
        Click("Save on device");
        if(store.Read().Station.Antenna!="EFHW" || store.Read().Station.Grid!="FN02" || editing)throw new InvalidOperationException("Grid save");
        TogglePlanner();RequestedThemeVariant=ThemeVariant.Dark;await Snap("dark");
        Width=MinWidth;Height=MinHeight;await Snap("minimum");
        Height=780;Width=460;
        Click("NOAA weather");await Snap("offline");
        if(Environment.GetCommandLineArgs().Contains("--test-noaa"))
        {
            Click("Settings");await Task.Delay(200);
            this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.IsVisible).IsChecked=true;
            Click("Save on device");
            while(pending!=null)await Task.Delay(100);
            await Snap("noaa");
            foreach(var feed in Enum.GetValues<Feed>())
            {
                Console.WriteLine($"{feed}: {Label(feed)} {weather.Problem(feed)}");
                if(weather[feed]==null)Environment.ExitCode=2;
            }
            var reload=new WeatherClient(http,store.WeatherDirectory,TimeProvider.System);
            reload.Load();
            if(Enum.GetValues<Feed>().Any(f=>reload[f]?.FromDisk!=true))Environment.ExitCode=2;
            Click("‹  Planner");await Snap("weather-sample");
            if(shownWeather==null || plan!=null)throw new InvalidOperationException("Sample weather card");
            if(Environment.GetCommandLineArgs().Contains("--test-model"))
            {
                Click("Use predictions");
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(35));
                while(calculation!=null)await Task.Delay(30,limit.Token);
                if(plan==null || shownWeather==null)throw new InvalidOperationException("Model weather card");
                var original=plan;
                Width=410;RequestedThemeVariant=ThemeVariant.Light;
                TogglePlanner();await Snap("weather-planner");
                Click("★");await Task.Delay(150);
                await UpdateWeather(true);
                if(plan!=original || shownWeather==null)throw new InvalidOperationException("Planner isolation");
                TogglePlanner();await Snap("weather-compact");
            }
            Click("NOAA weather");await Task.Delay(180);
            Click("Settings");await Task.Delay(200);
            this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.IsVisible).IsChecked=false;
            Click("Save on device");await Snap("cached");
            Click("‹  Planner");await Snap("weather-disabled");
            if(dashboardWeather!=null || prefs.Noaa)throw new InvalidOperationException("Weather off");
        }
        if(weatherOpen){Click("‹  Planner");await Task.Delay(200);}
        Width=410;Height=780;
        Click("Band rules");await Task.Delay(180);
        Click("Settings");await Task.Delay(180);
        var fields=this.GetVisualDescendants().OfType<ComboBox>().ToArray();
        fields.Single(b=>b.ItemsSource==Station.Countries).SelectedItem="United States";
        fields.Single(b=>b.Items.Contains("General")).SelectedItem="General";
        Click("Save on device");await Task.Delay(200);
        this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.IsVisible).IsChecked=true;
        this.GetVisualDescendants().OfType<ComboBox>().First(b=>b.Items.Contains("60 m")).SelectedItem="60 m";
        await Snap("rules-60");
        if(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("9.15 W")==true))
            throw new InvalidOperationException("US 60 m");
        Click("Settings");await Task.Delay(180);
        fields=this.GetVisualDescendants().OfType<ComboBox>().ToArray();
        fields.Single(b=>b.ItemsSource==Station.Countries).SelectedItem="Canada";
        fields.Single(b=>b.Items.Contains("Basic")).SelectedItem="Basic with Honours";
        Click("Save on device");await Snap("rules-canada");
        if(!this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Canada limits")==true))
            throw new InvalidOperationException("Canada 60 m");
        Click("‹  Planner");await Task.Delay(200);
        var beforeTowns=store.Read().Station;
        async Task SelectTown(string button,string label,string query="Halifax")
        {
            Click(button);await Task.Delay(160);
            this.GetVisualDescendants().OfType<TextBox>().Single(t=>
                Avalonia.Automation.AutomationProperties.GetName(t)=="Town or city").Text=query;
            Click("Search");
            Button? Match()=>this.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b=>Avalonia.Automation.AutomationProperties.GetName(b)==label);
            for(int i=0;i<100 && Match()==null;i++)await Task.Delay(80);
            (Match()??throw new InvalidOperationException("No match "+label))
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            // Wait for the settings form to be reattached before checking its fields.
            for(int i=0;i<100 && !this.GetVisualDescendants().OfType<ComboBox>()
                .Any(b=>b.ItemsSource==Station.Countries && b.IsLoaded);i++)await Task.Delay(40);
            await Task.Delay(220);
        }
        const string findTarget="Find destination by town or city";
        const string england="Halifax, England, United Kingdom, grid IO93";
        Click("Settings");await Task.Delay(200);
        await SelectTown(findTarget,england);
        Click("Cancel");await Task.Delay(180);
        if(store.Read().Station!=beforeTowns || Station!=beforeTowns)throw new InvalidOperationException("Cancelled destination saved");
        Click("Settings");await Task.Delay(200);
        await SelectTown("Find my grid by town or city","Toronto, Ontario, Canada, grid FN03","Toronto");
        CheckBox Confirmation()=>this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Content as string=="My country and local time are correct");
        string? QualificationChoice()=>this.GetVisualDescendants().OfType<ComboBox>()
            .Single(b=>Avalonia.Automation.AutomationProperties.GetName(b)=="Qualification").SelectedItem as string;
        if(QualificationChoice()!="Basic with Honours")
            throw new InvalidOperationException("Same-country town lost qualification");
        if(!Confirmation().IsVisible || Confirmation().IsChecked==true)
            throw new InvalidOperationException("Same-country move silently confirmed");
        Click("Save on device");
        if(!editing || store.Read().Station!=beforeTowns)throw new InvalidOperationException("Unconfirmed Canadian move saved");
        Confirmation().IsChecked=true;
        await SelectTown("Find my grid by town or city","Halifax, Massachusetts, United States, grid FN41");
        if(!Confirmation().IsVisible || Confirmation().IsChecked==true)
            throw new InvalidOperationException("Previous confirmation carried into another country");
        if(QualificationChoice()!="Listen only")throw new InvalidOperationException("Country change retained operator privileges");
        await Snap("settings-station");
        Click("Save on device");
        if(!editing || store.Read().Station!=beforeTowns)throw new InvalidOperationException("Town saved without confirmation");
        var townConfirm=this.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Content as string=="My country and local time are correct");
        townConfirm.IsChecked=true;
        Click(findTarget);await Task.Delay(150);Click("Back to Settings");await Task.Delay(170);
        await SelectTown(findTarget,england);
        await Snap("settings-destination");
        if(townConfirm.IsChecked!=true || store.Read().Station!=beforeTowns)throw new InvalidOperationException("Lost draft station");
        Click("Save on device");await Task.Delay(200);
        if(editing || store.Read().Station is not {Grid:"FN41",Country:"United States",Qualification:"Listen only",
            Zone:"America/New_York",Destination:"Custom",CustomName:"Halifax",CustomGrid:"IO93"})
            throw new InvalidOperationException("Station or destination town not saved correctly");
        var beforeFavourite=Station;
        Click("Favourites");await Task.Delay(150);
        Click("Save current");await Task.Delay(150);
        RenderPage();await Task.Delay(220);
        await SelectTown("Add a town","Halifax, Nova Scotia, Canada, grid FN84");
        await SelectTown("Add a town",england);
        if(store.Read().Favourites is not [{Region:"England, United Kingdom"},{Region:"Nova Scotia, Canada"}] ||
            beforeFavourite!=Station)throw new InvalidOperationException("Favourite save or duplicate");
        Click("Favourites");Click("Favourites");
        async Task WaitForPicks()
        {
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(40));
            while(comparingFavourites!=null || calculation!=null)await Task.Delay(50,limit.Token);
            await Task.Delay(150);
        }
        await WaitForPicks();
        FavouritePick? otherPick=null;
        if(prefs.Experimental)
        {
            var key=new Request(Station with {CustomGrid="FN84"},start.ToUnixTimeSeconds()/3600,prefs.Sunspots);
            if(plan==null || !favouritePicks.TryGetValue(key,out otherPick))throw new InvalidOperationException("Missing favourite prediction");
            var activePlan=plan;
            var savedList=prefs.Favourites!;
            prefs=prefs with {Favourites=[new Favourite("Nearby",Km:80),..savedList]};
            selected=5;
            RenderPage();await WaitForPicks();
            bool VisiblePick(string value)=>this.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible && t.Text==value);
            if(!ShowRouteActivity && this.GetVisualDescendants().OfType<TextBlock>()
                .Count(t=>t.IsEffectivelyVisible && t.Text=="Try first • prediction only")!=
                (activePlan.FirstWeak?0:1)+(otherPick.Weak?0:1))
                throw new InvalidOperationException("Forecast-only highlights or ties");
            if(!VisiblePick("Too close • under 500 km") || !VisiblePick(otherPick.Dial) ||
               !VisiblePick(activePlan.FirstListen(Station.Mode)) || plan!=activePlan || selected!=5 ||
               Station!=beforeFavourite || store.Read().Station!=beforeFavourite)
                throw new InvalidOperationException("Favourite predictions changed planner or missed a route");
            prefs=prefs with {Favourites=savedList};
            selected=0;
            RenderPage();await WaitForPicks();
        }
        else if(favouritePicks.Count!=0 || !this.GetVisualDescendants().OfType<TextBlock>()
            .Any(t=>t.Text==(HasModel?"Choose Use predictions to compare bands.":SampleMessage)))
            throw new InvalidOperationException("Sample favourite rankings");
        await Snap("favourites");
        ClickNamed("Switch to Halifax (FN84)");await Task.Delay(200);
        await WaitForPicks();
        if(otherPick!=null && plan?.FirstListen(Station.Mode)!=otherPick.Dial)
            throw new InvalidOperationException("Favourite and dashboard picks differ");
        if(!ListeningChanged(beforeFavourite,Station) ||
            !SavedListeningMessage().StartsWith("Halifax, grid F N 8 4. ") ||
            listeningDial?.Text is not {} favouriteDial ||
            !SavedListeningMessage().Contains(favouriteDial.Replace("MHz","megahertz")))
            throw new InvalidOperationException("Favourite announcement did not identify the selected Halifax and dial");
        if(store.Read().Station!=(beforeFavourite with {CustomGrid="FN84"}) || selected!=0)
            throw new InvalidOperationException("Favourite changed station");
        Click("Favourites");await Task.Delay(150);
        ClickNamed("Remove Halifax (FN84) from favourites");await Task.Delay(160);
        if(store.Read().Favourites?.Length!=1 || Station.CustomGrid!="FN84")throw new InvalidOperationException("Favourite removal");
        ClickNamed("Switch to Halifax (IO93)");await Task.Delay(200);
        if(store.Read().Station!=beforeFavourite)throw new InvalidOperationException("Favourite return");
        async Task CheckDropdown(string choice,string destination)
        {
            var before=Station;
            var selector=routeChooser??throw new InvalidOperationException("Missing dashboard destination");
            selector.SelectedItem=choice;
            await WaitForPicks();
            var source=prefs.Experimental?"Experimental prediction":"Practice sample";
            if(Station.Destination!=choice || !ListeningChanged(before,Station) || selected!=0 ||
                listeningDial?.Text is not {Length:>0} dial ||
                !SavedListeningMessage().StartsWith($"{destination}. {source}. Try {dial.Replace("MHz","megahertz")}"))
                throw new InvalidOperationException($"Dropdown announcement for {choice} did not match the dashboard");
        }
        await CheckDropdown("Regional","Regional, west");
        await CheckDropdown("Custom","Halifax");
        TextBox CustomField(string field)=>this.GetVisualDescendants().OfType<TextBox>().Single(t=>
            Avalonia.Automation.AutomationProperties.GetName(t)==field);
        Click("Settings");await Task.Delay(180);
        var destGrid=CustomField("Custom grid");
        var destName=CustomField("Custom name");
        destGrid.Text=" io93 ";
        if(destName.Text!="Halifax")throw new InvalidOperationException("Grid formatting lost name");
        destGrid.Text="EM";
        if(!string.IsNullOrEmpty(destName.Text))throw new InvalidOperationException("Old town remained");
        destGrid.Text="IO93";
        if(destName.Text!="Halifax")throw new InvalidOperationException("Grid undo lost name");
        destGrid.Text="em74";
        Click("Save on device");await Task.Delay(200);
        if(editing || store.Read().Station!=(beforeFavourite with {CustomName="EM74",CustomGrid="EM74"}) ||
            RouteLabel(Station)!="EM74" || !RouteName.StartsWith("From EM74 to receivers"))
            throw new InvalidOperationException("Grid-only destination label");
        await WaitForPicks();
        if(!ListeningChanged(beforeFavourite,Station) || ListeningChanged(Station,Station) ||
            !SavedListeningMessage().StartsWith("E M 7 4. ") ||
            !SavedListeningMessage().Contains(prefs.Experimental?"Experimental prediction":"Practice sample"))
            throw new InvalidOperationException("Saved grid announcement");
        Click("Settings");await Task.Delay(180);
        if(!string.IsNullOrEmpty(CustomField("Custom name").Text))throw new InvalidOperationException("Grid became a typed name");
        CustomField("Custom name").Text="Atlanta area";
        Click("Save on device");await Task.Delay(200);
        if(RouteLabel(Station)!="Atlanta area (EM74)")throw new InvalidOperationException("Explicit destination label");
        await WaitForPicks();
        if(!ListeningChanged(Station with {CustomName="EM74"},Station) || listeningDial?.Text is not {} savedDial ||
            !SavedListeningMessage().StartsWith("Atlanta area. ") ||
            !SavedListeningMessage().Contains(savedDial.Replace("MHz","megahertz")))
            throw new InvalidOperationException("Saved announcement differs from dashboard");
        foreach(bool large in new[]{false,true})
        {
            prefs=prefs with {LargerText=large};
            RequestedThemeVariant=large?ThemeVariant.Dark:ThemeVariant.Light;
            showTools=false;
            RenderPage();
            await Task.Delay(200);
            Click(large?"Settings":"More tools");
            await Task.Delay(200);
            Click("About");
            await Task.Delay(350);
            if(Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                throw new InvalidOperationException("About check needs a desktop window");
            var about=desktop.Windows.Single(w=>w.Title=="About BandForecast");
            var labels=about.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text).ToArray();
            var version=typeof(Widget).Assembly.GetName().Version!.ToString(3);
            var close=about.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Close");
            foreach(var caption in new[]{"Learn more in RadioBook","Check for a new version"})
            {
                var link=about.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==caption);
                if(!link.IsTabStop || !link.IsEnabled || string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetHelpText(link)))
                    throw new InvalidOperationException("Inaccessible About link: "+caption);
            }
            if(!labels.Contains("Greg Weir, VA1GW") || !labels.Contains("Tartanleaf.com Inc.") ||
                !labels.Contains("MIT licence") || !labels.Contains($"Version {version}  •  Experimental predictions") ||
                !close.IsCancel || !close.IsEffectivelyVisible || about.ActualThemeVariant!=ActualThemeVariant)
                throw new InvalidOperationException("About dialog content or theme");
            var content=(Control)about.Content!;
            using var shot=new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width,(int)content.Bounds.Height));
            shot.Render(content);
            shot.Save(large?"about-dark-large.png":"about-light.png",PngBitmapEncoderOptions.Default);
            if(large)
            {
                about.Width=about.MinWidth;
                about.Height=about.MinHeight;
                await Task.Delay(250);
                var scroll=about.GetVisualDescendants().OfType<ScrollViewer>().First();
                var edge=close.TranslatePoint(new Avalonia.Point(0,close.Bounds.Height),content);
                if(edge==null || edge.Value.Y>content.Bounds.Height || scroll.Extent.Height<=scroll.Viewport.Height)
                    throw new InvalidOperationException("About needs scrolling text and a visible Close button");
                close.RaiseEvent(new KeyEventArgs{RoutedEvent=KeyDownEvent,Key=Key.Escape});
            }
            else close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(200);
            if(about.IsVisible || editing!=large)throw new InvalidOperationException("About did not return to its caller");
        }
        Close();
    }
}

