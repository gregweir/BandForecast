using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Media;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool setupOpen;
    private Action? updateSetupClock;
    private Border? setupBrand;
    // Fluent updates its controls automatically. Keep our colours live on the same
    // form so a theme change never replaces a focused field or an active town search.
    private readonly Dictionary<(string Light,string Dark),SolidColorBrush> setupBrushes=new();
    private IBrush ThemeBrush(string light,string dark)
    {
        if(!setupOpen)return Paint(Dark?dark:light);
        if(!setupBrushes.TryGetValue((light,dark),out var brush))
            setupBrushes[(light,dark)]=brush=new SolidColorBrush(Color.Parse("#"+(Dark?dark:light)));
        return brush;
    }
    private void RefreshSetupTheme()
    {
        foreach(var (pair,brush) in setupBrushes)
            brush.Color=Color.Parse("#"+(Dark?pair.Dark:pair.Light));
        if(setupBrand!=null)setupBrand.Child=Brand(compact:prefs.LargerText);
    }
    // Exploring the sample must neither save nor discard a partially completed form.
    private sealed record SetupDraft(string? Grid,Town? Town,string? Country,string? Zone,string ManualZone,
        LocalInstallation? PreviousModel,LocalInstallation? DraftModel);
    private SetupDraft? setupDraft;

    private static string ZoneId(TimeZoneInfo zone)=>
        TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id,out var id)?id:zone.Id;

    private static string[] ZoneChoices(string current)
    {
        var choices=new List<string>{current,"UTC","America/St_Johns","America/Halifax","America/Toronto",
            "America/New_York","America/Chicago","America/Denver","America/Vancouver","America/Los_Angeles"};
        choices.AddRange(TimeZoneInfo.GetSystemTimeZones().Select(ZoneId));
        return choices.Distinct().ToArray();
    }

    private void ShowSetup(bool restoreTextFocus=false)
    {
        Title="BandForecast — First listening setup";
        Background=ThemeBrush("EEF3F0","11262B");
        var page=Stack(7);
        var root=Stack(0);
        root.Children.Add(page);
        var scroll=new ScrollViewer{Content=root,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        page.Margin=new Thickness(14,12,19,6);
        // Keep the final actions visible as hints wrap or the form scrolls.
        var actions=new WrapPanel{ItemSpacing=7,LineSpacing=5,Margin=new Thickness(14,6,14,10)};
        setupBrand=new Border{Child=Brand(compact:prefs.LargerText)};
        page.Children.Add(new Border{Height=3,Background=ThemeBrush("C59031","DEB75B")});
        page.Children.Add(Text("Where are you listening?",21,Ink,true));
        page.Children.Add(Text("Find your town offline or enter a grid you know. No callsign needed.",13,Muted));
        var form=Stack(5);
        void Field(string label,Control input)
        {
            AutomationProperties.SetName(input,label);
            form.Children.Add(Text(label,14,Ink,true));
            form.Children.Add(input);
        }
        Town? chosen=null;
        var grid=new TextBox{PlaceholderText="Example only — FN84 or FN84tl",FontSize=14*FontScale};
        Field("Location code (Maidenhead grid)",grid);
        var hint=Text("",13,Muted);
        form.Children.Add(hint);
        var country=new ComboBox{ItemsSource=Station.Countries.Skip(1).ToArray(),MaxDropDownHeight=250,FontSize=14*FontScale,
            PlaceholderText="Choose your country",HorizontalAlignment=HorizontalAlignment.Stretch};
        Field("Your country",country);
        var local=ZoneId(TimeZoneInfo.Local);
        var manualZone=local;
        var zone=new ComboBox{ItemsSource=ZoneChoices(local),SelectedItem=local,MaxDropDownHeight=250,FontSize=14*FontScale,
            PlaceholderText="Choose your time zone",
            HorizontalAlignment=HorizontalAlignment.Stretch};
        Field("Time zone",zone);
        var clock=Text("",14,Accent,true);
        form.Children.Add(clock);
        const string confirmation="My country and local time are correct";
        var confirm=new CheckBox{Content=Text(confirmation)};
        AutomationProperties.SetName(confirm,confirmation);
        updateSetupClock=()=>
        {
            var now=SessionNow;
            clock.Text=zone.SelectedItem is string id?"Local time  •  "+FirstListening.Clock(id,now):"Choose a time zone.";
            var spokenClock=clock.Text;
            if(OperatingSystem.IsLinux() && zone.SelectedItem is string selectedId)
            {
                var selectedZone=TimeZoneInfo.FindSystemTimeZoneById(selectedId);
                var local=TimeZoneInfo.ConvertTime(now,selectedZone);
                spokenClock="Local time. "+local.ToString("d MMMM, ",System.Globalization.CultureInfo.InvariantCulture)
                    +SpokenTime(local,selectedZone,includeOffset:true);
            }
            AutomationProperties.SetHelpText(confirm,$"{country.SelectedItem}. {zone.SelectedItem}. {spokenClock}. Press Space to confirm.");
        };
        form.Children.Add(confirm);
        page.Children.Add(Card(form));
        var note=Text("",13,Ink);
        AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
        page.Children.Add(note);
        var error=Text("",13,Accent,true);
        error.IsVisible=false;
        page.Children.Add(error);
        void ShowError(string message)
        {
            error.Text=message;
            error.IsVisible=true;
            Dispatcher.UIThread.Post(()=>error.BringIntoView(),DispatcherPriority.Loaded);
        }

        var chosenModel=setupDraft is {} savedForm && savedForm.PreviousModel==installation
            ?savedForm.DraftModel:installation;
        var engine=chosenModel!=null || Bundled;
        Station? target=null;
        bool predict=false;
        var startButton=Btn("Show my prediction",()=>{
            if(target==null || confirm.IsChecked!=true || country.SelectedItem is not string selectedCountry ||
                zone.SelectedItem is not string selectedZone)return;
            var station=target with {Country=selectedCountry,Zone=selectedZone,Qualification="Listen only"};
            try{ApplyModel(chosenModel);}
            catch(FormatException ex){ShowError(ex.Message);return;}
            var updated=prefs with {Station=station,NeedsSetup=false,Experimental=predict,
                Size=placement.Capture(this)};
            store.Write(updated);
            if(store.Warning!=null){ShowError(store.Warning);return;}
            prefs=updated;
            setupOpen=false;
            focusFirstDial=FocusManager?.GetFocusedElement() is Button;
            ResetTime();RenderPage();
        },true);
        var findTown=Btn("Find my town or city",()=>{},true);
        findTown.Click+=(_,_)=>OpenPicker();
        form.Children.Insert(0,findTown);
        void Refresh()
        {
            updateSetupClock?.Invoke();
            bool valid=FirstListening.TryGrid(grid.Text,out var code);
            findTown.Classes.Set("accent",!valid);
            hint.Text=chosen!=null?$"Approximate location near {chosen.Name}, {chosen.Region}.":
                valid?CountryHint.For(code):code.Length==0?"":
                "Use two letters A–R, two digits and optionally two letters A–X.";
            hint.IsVisible=hint.Text.Length>0;
            var station=Station with {Grid=code};
            var route=valid?FirstListening.FirstRoute(station,SessionNow):null;
            target=valid?route??station:null;
            predict=engine && route!=null;
            confirm.IsEnabled=valid && country.SelectedItem!=null && zone.SelectedItem!=null;
            startButton.IsEnabled=confirm.IsEnabled && confirm.IsChecked==true;
            startButton.Content=engine && (!valid || route!=null)?"Show my prediction":"Save and use sample";
            note.Text=!valid?(engine?"Get an experimental prediction or practise with made-up conditions.":PracticeMessage):
                country.SelectedItem==null?"Choose your country above to continue.":
                zone.SelectedItem==null?"Choose the time zone for your listening location.":
                !confirm.IsChecked.GetValueOrDefault()?"Check the country and clock, then tick the box above.":
                !engine?PracticeMessage:
                route==null?"No supported prediction for this grid. Sample shows practice examples only.":
                $"Listen for signals from {(route.Destination=="DX"?"London, UK":$"{route.DistanceKm} km west of you")}. This experimental prediction uses typical monthly conditions.";
        }
        void OpenPicker()
        {
            actions.IsVisible=false;
            page.IsVisible=false;
            void Close(Town? place)
            {
                root.Children.RemoveAt(1);
                page.IsVisible=true;
                actions.IsVisible=true;
                scroll.Offset=default;
                if(place!=null)
                {
                    grid.Text=place.Grid;
                    chosen=place;
                    confirm.IsChecked=false;
                    country.SelectedItem=place.Country;
                    var suggestion=place.SuggestedZone;
                    if(suggestion!=null && !zone.Items.Contains(suggestion))
                        zone.ItemsSource=ZoneChoices(suggestion);
                    zone.SelectedItem=suggestion;
                    Refresh();
                    FocusReading(country);
                }
                else FocusReading(findTown);
            }
            var picker=TownPicker(Close,out var search);
            root.Children.Add(picker);
            scroll.Offset=default;
            FocusReading(search,NavigationMethod.Unspecified);
        }
        grid.TextChanging+=(_,_)=>
        {
            if(chosen!=null)
            {
                zone.ItemsSource=ZoneChoices(manualZone);
                zone.SelectedItem=manualZone;
                chosen=null;
            }
            country.SelectedIndex=-1;
            confirm.IsChecked=false;
            Refresh();
        };
        country.SelectionChanged+=(_,_)=>{confirm.IsChecked=false;Refresh();};
        zone.SelectionChanged+=(_,_)=>
        {
            if(chosen==null && zone.SelectedItem is string id)manualZone=id;
            confirm.IsChecked=false;
            Refresh();
        };
        confirm.IsCheckedChanged+=(_,_)=>
        {
            Refresh();
            if(confirm.IsChecked==true)
                Dispatcher.UIThread.Post(()=>{
                    if(confirm.IsChecked==true && note.IsEffectivelyVisible && TopLevel.GetTopLevel(note)==this)
                        note.BringIntoView();
                },DispatcherPriority.Loaded);
        };
        void KeepDraft()=>setupDraft=new(grid.Text,chosen,country.SelectedItem as string,zone.SelectedItem as string,manualZone,
            installation,chosenModel);
        var textSize=Btn(prefs.LargerText?"Standard text":"Larger text",()=>{
            KeepDraft();
            prefs=prefs with {LargerText=!prefs.LargerText};
            ShowSetup(restoreTextFocus:true);
        });
        page.Children.Insert(0,Pair(setupBrand,textSize));
        if(setupDraft is {} draft)
        {
            setupDraft=null;
            grid.Text=draft.Grid;
            chosen=draft.Town;
            manualZone=draft.ManualZone;
            country.SelectedItem=draft.Country;
            if(draft.Zone is {} saved && !zone.Items.Contains(saved))zone.ItemsSource=ZoneChoices(saved);
            zone.SelectedItem=draft.Zone;
            confirm.IsChecked=false;
        }
        if(NtiaTables.Enabled)
            page.Children.Insert(4,PredictionDataControl(()=>{engine=Bundled;Refresh();}));
        else if(Voacap.Included)
            page.Children.Insert(4,Text(Bundled?"VOACAPL is included. Predictions run offline.":RestoreEngine+" You can still explore the sample.",13,Muted));
        else if(!Bundled || installation!=null)
        {
            var options=Stack(4);
            ModelChoice(options,chosenModel,value=>{
                chosenModel=value;
                engine=chosenModel!=null || Bundled;
                Refresh();
            });
            if(options.Children.Count>0)page.Children.Insert(4,options);
        }
        Refresh();
        actions.Children.Add(startButton);
        actions.Children.Add(Btn("Explore sample",()=>{
            KeepDraft();
            setupOpen=false;
            prefs=prefs with {Experimental=false};
            focusFirstDial=FocusManager?.GetFocusedElement() is Button;
            ResetTime();RenderPage();
        }));
        var layout=new Grid{RowDefinitions=new RowDefinitions("*,Auto")};
        Grid.SetRow(actions,1);
        layout.Children.Add(scroll);
        layout.Children.Add(actions);
        Content=new Border{Background=Background,Child=layout};
        if(restoreTextFocus)Dispatcher.UIThread.Post(()=>
        {
            // The new scroll viewer has to attach its children first. Respect
            // any navigation that has already happened on the replacement form.
            if(TopLevel.GetTopLevel(textSize)==this && !scroll.IsKeyboardFocusWithin)
                textSize.Focus(NavigationMethod.Tab);
        },DispatcherPriority.Loaded);
    }
}
