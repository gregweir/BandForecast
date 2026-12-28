using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.Layout;
using BandForecast.Core;
using Geo = BandForecast.Core.Point;

namespace BandForecast;

internal sealed partial class Widget
{
    // The two comparison columns and the saved station share the same controls.
    private Func<Station,Station> AntennaFields(StackPanel form,Station s,
        Func<string,Control,Control> Field,Action? edited=null)
    {
        TextBox Input(string value)
        {
            var box=new TextBox{Text=value,MaxLength=64,FontSize=14*FontScale};
            box.TextChanged+=(_,_)=>edited?.Invoke();
            return box;
        }
        ComboBox Select(string[] options,string chosen)
        {
            var box=new ComboBox
            {
                ItemsSource=options,SelectedItem=chosen,HorizontalAlignment=HorizontalAlignment.Stretch,
                MaxDropDownHeight=285,FontSize=14*FontScale
            };
            box.SelectionChanged+=(_,_)=>edited?.Invoke();
            return box;
        }
        string Value(ComboBox box) => box.SelectedItem as string ?? "";
        string Read(TextBox input) => input.Text?.Trim()??"";

        var choices=edited==null?Station.Antennas:Station.Antennas.Where(k=>new ReceivePattern(k).Active || k=="Isotropic").ToArray();
        var antenna=Select(choices,s.Antenna);
        Field("Antenna",antenna);
        var height=Input(s.AntennaHeight.ToString());
        var units=Select(["m","ft"],s.HeightInFeet?"ft":"m");
        Avalonia.Automation.AutomationProperties.SetName(height,"Antenna height");
        Avalonia.Automation.AutomationProperties.SetName(units,"Height unit");
        var shapes=Enum.GetValues<WireShape>().Select(x=>new ReceivePattern{Shape=x}.ShapeName).ToArray();
        var shape=Select(shapes,shapes[(int)s.EfHwShape]);
        var shapeRow=Field("Wire shape",shape);
        string[] directions=["Unsure • average","North (0°)","NE (45°)","East (90°)","SE (135°)",
            "South (180°)","SW (225°)","West (270°)","NW (315°)"];
        var direction=Select(directions,directions[s.EfHwDegrees is int az?1+az/45:0]);
        var directionRow=Field("Wire runs to",direction);
        string[] axes=["Unsure • average","North–South","NE–SW","East–West","SE–NW"];
        ComboBox Axis(int? az)=>Select(axes,axes[az.HasValue?1+az.Value/45:0]);
        var dipole=Axis(s.DipoleAxis);
        var dipoleRow=Field("Wire axis",dipole);
        var loop=Axis(s.LoopAxis);
        var loopRow=Field("Loop plane",loop);
        string[] headings=["Toward target","North","NE","East","SE","South","SW","West","NW"];
        var beam=Select(headings,headings[s.BeamHeading is int front?1+front/45:0]);
        var beamRow=Field("Beam points",beam);
        static int? Degrees(ComboBox b)=>b.SelectedIndex>0?(b.SelectedIndex-1)*45:null;
        var heightRow=Field("Height",Pair(height,units,"*,78"));
        var low=Input(s.EfHwLow.ToString());
        var lowUnit=Text(Value(units),13,Muted);
        var lowRow=Field("Low end",Pair(low,lowUnit,"*,78"));
        Avalonia.Automation.AutomationProperties.SetName(low,"Lower wire height");
        var lowest=Select(ReceivePattern.WireBands.Select(b=>$"{b} m").ToArray(),$"{s.EfHwBand} m");
        var bandRow=Field("Lowest band",lowest);
        var note=Text("",13,Muted);
        form.Children.Add(note);
        void Describe()
        {
            if(shape.SelectedIndex<0)return;
            var profile=new ReceivePattern(Value(antenna)){Shape=(WireShape)shape.SelectedIndex};
            shapeRow.IsVisible=directionRow.IsVisible=profile.EndFed;
            lowRow.IsVisible=profile.Raised;
            dipoleRow.IsVisible=profile.Dipole;
            loopRow.IsVisible=profile.Loop;
            beamRow.IsVisible=profile.Beam;
            lowUnit.Text=Value(units);
            bool vee=profile.Shape==WireShape.InvertedV;
            ((TextBlock)((Panel)heightRow).Children[0]).Text=profile.Raised?(vee?"Peak height":"High end"):"Height";
            ((TextBlock)((Panel)lowRow).Children[0]).Text=vee?"Both ends":"Low end";
            heightRow.IsVisible=profile.Active;
            bandRow.IsVisible=profile.EndFed;
            if(profile.EndFed)
            {
                var tip=profile.Shape switch
                {
                    WireShape.SloperUp=>"The cable connects at the low end.",
                    WireShape.SloperDown=>"The cable connects at the high end.",
                    WireShape.InvertedV=>"We assume equal ends and a peak halfway along the wire.",
                    _=>"Both ends are at the same height."
                };
                note.Text=tip+" Pick the direction from the cable connection toward the far end, or leave Unsure. Measure above ground. For a 40–10 m EFHW, choose 40 m.";
            }
            else if(profile.Dipole)note.Text="Choose the line between the two ends. A dipole usually hears better off its sides. Unsure averages all directions.";
            else if(profile.Loop)note.Text="For an upright magnetic loop, choose the line across its width. The model favours directions along that line. Unsure averages all directions.";
            else if(profile.Beam)note.Text="Pick the direction the front faces. Toward target assumes you turn it for each destination. The experiment uses a generic beam without extra gain.";
            else if(profile.Vertical)note.Text="No heading needed. An upright antenna over flat ground hears about equally in every compass direction.";
            else note.Text=(profile.Active?"Estimate the centre height above ground. ":"")+profile.Assumption;
        }
        shape.SelectionChanged+=(_,_)=>Describe();
        units.SelectionChanged+=(_,_)=>Describe();
        antenna.SelectionChanged+=(_,_)=>Describe();
        Describe();

        return basis=>
        {
            var feet=units.SelectedIndex==1;
            if(!heightRow.IsVisible)
            {
                feet=s.HeightInFeet;
                height.Text=s.AntennaHeight.ToString();
            }
            if(!int.TryParse(Read(height),out int h) || (feet?h is <4 or >196:h is <1 or >60))
                throw new FormatException("Use a whole height of 1–60 metres or 4–196 feet.");
            int bottom=s.EfHwLow;
            if(lowRow.IsVisible && !int.TryParse(Read(low),out bottom))
                throw new FormatException("Enter the lower height in whole metres or feet.");
            return basis with
            {
                Antenna=Value(antenna),
                EfHwShape=(WireShape)shape.SelectedIndex,EfHwLow=bottom,
                EfHwDegrees=Degrees(direction),DipoleAxis=Degrees(dipole),
                LoopAxis=Degrees(loop),BeamHeading=Degrees(beam),
                AntennaHeight=h,HeightInFeet=feet,EfHwBand=ReceivePattern.WireBands[lowest.SelectedIndex]
            };
        };
    }

    private Control Settings()
    {
        var form=Stack(9);
        var s=Station;
        void TitleRow(string title) => form.Children.Add(Text(title,16,Accent,true));
        TextBox Input(string value) => new(){Text=value,MaxLength=64,FontSize=14*FontScale};
        ComboBox Select(string[] options,string chosen) => new()
        {
            ItemsSource=options,SelectedItem=chosen,HorizontalAlignment=HorizontalAlignment.Stretch,
            MaxDropDownHeight=285,FontSize=14*FontScale
        };
        string Value(ComboBox box) => box.SelectedItem as string ?? "";
        string Read(TextBox input) => input.Text?.Trim()??"";
        Control Field(string label,Control item)
        {
            Avalonia.Automation.AutomationProperties.SetName(item,label);
            Control row;
            if(prefs.LargerText)
            {
                var fields=Stack(3);
                fields.Children.Add(Hint(Text(label,13,Muted),FieldHelp(label)));
                fields.Children.Add(Hint(item,FieldHelp(label)));
                row=fields;
            }
            else row=Pair(Hint(Text(label,13,Muted),FieldHelp(label)),Hint(item,FieldHelp(label)),"120,*");
            form.Children.Add(row);
            return row;
        }

        void PickTown(TownUse use,Control anchor,Action<Town> select)
        {
            var previous=Content;
            var picker=TownPicker(place=>{
                Content=previous;
                if(place!=null)select(place);
                Dispatcher.UIThread.Post(()=>
                {
                    anchor.Focus();
                    anchor.BringIntoView(new Avalonia.Rect(0,-80,anchor.Bounds.Width,365));
                },DispatcherPriority.Loaded);
            },out var search,use);
            Content=new ScrollViewer{Content=picker,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            search.Focus();
        }

        var chosenModel=installation;
        if(LocalInstallation.Supported)
        {
            TitleRow("Experimental predictions");
            if(NtiaTables.Enabled)
                form.Children.Add(PredictionDataControl(()=>{}));
            else if(Voacap.Included)
                form.Children.Add(Text(Bundled?"VOACAPL is included. Predictions run on this computer.":RestoreEngine));
            else ModelChoice(form,chosenModel,value=>chosenModel=value);
        }
        TitleRow("NOAA space weather");
        var online=new CheckBox{Content=Text("Show NOAA updates on the dashboard"),IsChecked=prefs.Noaa};
        form.Children.Add(online);
        form.Children.Add(Text("Optional global readings and bulletins. NOAA receives your IP address. No station details are sent. Checks pause when minimized. Switching off stops requests and keeps saved readings.",13,Muted));
        TitleRow("Station  /  stored on this device");
        var grid=Input(s.Grid);
        var call=Input(s.Callsign);
        var country=Select(Station.Countries,s.Country);
        var qualification=Select(Station.Classes(s.Country),s.Qualification);
        var zoneChoice=Select(ZoneChoices(s.Zone),s.Zone);
        zoneChoice.PlaceholderText="Choose time zone";
        var manualZone=s.Zone;
        var confirm=new CheckBox{Content="My country and local time are correct",IsVisible=false};
        var clock=Text("",13,Accent,true);
        updateSetupClock=()=>clock.Text=zoneChoice.SelectedItem is string id?
            FirstListening.Clock(id,SessionNow):"Choose a time zone.";
        updateSetupClock();
        var hint=Text(CountryHint.For(s.Grid),13,Accent);
        // Reattaching Settings after the town picker can repeat change notifications.
        // Only a different value invalidates the country or qualification.
        var lastGrid=Read(grid);
        var lastCountry=Value(country);
        grid.TextChanging+=(_,_)=>
        {
            if(string.Equals(Read(grid),lastGrid,StringComparison.OrdinalIgnoreCase))return;
            lastGrid=Read(grid);
            hint.Text=CountryHint.For(Read(grid));
            if(confirm.IsVisible)
            {
                zoneChoice.ItemsSource=ZoneChoices(manualZone);
                zoneChoice.SelectedItem=manualZone;
                confirm.IsVisible=false;
            }
            country.SelectedIndex=0;
        };
        country.SelectionChanged+=(_,_)=>
        {
            confirm.IsChecked=false;
            var selected=Value(country);
            if(selected==lastCountry)return;
            lastCountry=selected;
            qualification.ItemsSource=Station.Classes(selected);
            qualification.SelectedIndex=0;
        };
        zoneChoice.SelectionChanged+=(_,_)=>
        {
            confirm.IsChecked=false;
            updateSetupClock?.Invoke();
        };
        form.Children.Add(Btn("Find my grid by town or city",()=>PickTown(TownUse.Station,grid,place=>{
            if(!confirm.IsVisible)manualZone=Value(zoneChoice);
            lastGrid=place.Grid;
            grid.Text=place.Grid;
            confirm.IsVisible=true;
            confirm.IsChecked=false;
            var suggested=place.Country??"Unconfirmed";
            if(Value(country)!=suggested)country.SelectedItem=suggested;
            var zone=place.SuggestedZone;
            if(zone!=null && !zoneChoice.Items.Contains(zone))zoneChoice.ItemsSource=ZoneChoices(zone);
            zoneChoice.SelectedItem=zone;
            hint.Text=$"Near {place.Name}, {place.Region} • approximate grid. Check the suggestions below.";
        })));
        Field("Grid",grid);
        if(prefs.Ft8)form.Children.Add(Text("Moving to a different four-character area turns FT8 reports off. You can share the new area in Heard recently.",13,Muted));
        form.Children.Add(hint);
        Field("Confirm country",country);
        Field("Time zone",zoneChoice);
        form.Children.Add(clock);
        form.Children.Add(confirm);
        Field("Qualification",qualification);
        Field("Callsign (optional)",call);
        form.Children.Add(Text("Choose where you operate. Band rules uses your country and qualification. Listening suggestions stay the same.",12,Muted));

        TitleRow("Destination");
        var destination=Select(Station.Options,s.Destination);
        var distance=Input(s.DistanceKm.ToString());
        var target=Input(s.CustomGrid);
        string TargetGrid()=>Read(target).ToUpperInvariant();
        var namedGrid=TargetGrid();
        var label=s.CustomName.Equals(namedGrid,StringComparison.OrdinalIgnoreCase)?"":s.CustomName;
        var name=Input(label);
        name.PlaceholderText="Optional";
        string TargetName()=>Read(name) is {Length:>0} text?text:TargetGrid();
        var targetHint=Text("",13,Accent);
        targetHint.IsVisible=false;
        void ClearTown()=>targetHint.IsVisible=false;
        // Keep the label tied to the grid it was entered for, even through
        // partial edits and undo. Only a deliberate name edit changes that pair.
        bool updatingName=false;
        target.TextChanging+=(_,_)=>{
            ClearTown();
            updatingName=true;
            try{name.Text=TargetGrid()==namedGrid?label:"";}
            finally{updatingName=false;}
        };
        name.TextChanging+=(_,_)=>{
            if(updatingName)return;
            ClearTown();
            namedGrid=TargetGrid();
            label=name.Text??"";
        };
        destination.SelectionChanged+=(_,_)=>ClearTown();
        form.Children.Add(Btn("Find destination by town or city",()=>PickTown(TownUse.Destination,destination,place=>{
            destination.SelectedItem="Custom";
            target.Text=place.Grid;
            name.Text=place.Name;
            targetHint.Text=$"{place.Name}, {place.Region} • approximate grid. You can edit the name and grid.";
            targetHint.IsVisible=true;
        })));
        Field("Preferred route",destination);
        form.Children.Add(targetHint);
        Field("Regional km",distance);
        Field("Custom grid",target);
        Field("Custom name",name);
        form.Children.Add(Text("Changing the grid clears the old name. Leave the name blank to show the grid.",13,Muted));
        form.Children.Add(Text("Nearby uses up to 80 km east. Regional uses the selected distance west. DX uses London, UK.",12,Muted));

        TitleRow("Listening assumptions");
        var mode=Select(Listening.Modes,s.Mode);
        var watts=Input(s.Watts.ToString());
        Field("Mode",mode);
        var applyAntenna=AntennaFields(form,s,Field);
        Field("Remote watts",watts);
        form.Children.Add(Text("Only experimental forecasts use these antenna and power estimates. The distant station uses an ideal antenna.",12,Muted));
        TitleRow("Appearance");
        var theme=Select(["System","Light","Dark"],prefs.Theme);
        Field("Theme",theme);
        var textSize=Select(["Standard","Larger (125%)"],prefs.LargerText?"Larger (125%)":"Standard");
        Field("Text size",textSize);
        var routeChanges=Stack(3);
        form.Children.Add(routeChanges);
        void PreviewSettings()
        {
            routeChanges.IsVisible=false;
            if(!HasWatches || !int.TryParse(Read(distance),out int km) || km is <1 or >10000 ||
                !Station.Options.Contains(Value(destination)))return;
            try
            {
                _=Geo.Grid(Read(grid));
                _=Geo.Grid(Read(target));
            }
            catch(FormatException){return;}
            ShowRouteChanges(routeChanges,s with {Grid=Read(grid),Destination=Value(destination),
                DistanceKm=km,CustomGrid=TargetGrid(),CustomName=TargetName()});
        }
        refreshRoutePreview+=PreviewSettings;
        foreach(var field in new[]{grid,distance,name,target})field.TextChanged+=(_,_)=>PreviewSettings();
        destination.SelectionChanged+=(_,_)=>PreviewSettings();
        var error=Text("",14,Accent,true);
        form.Children.Add(error);
        form.Children.Add(Btn("Save on device",()=>
        {
            try
            {
                if(confirm.IsVisible && (confirm.IsChecked!=true || country.SelectedIndex<=0 || zoneChoice.SelectedItem==null))
                {
                    confirm.BringIntoView();
                    throw new FormatException("Check your country and local time before saving.");
                }
                error.Text="";
                _=Geo.Grid(Read(grid));
                _=Geo.Grid(Read(target));
                if(!int.TryParse(Read(distance),out int km) || km is <1 or >10000)
                    throw new FormatException("Regional distance must be 1 to 10,000 km.");
                if(!int.TryParse(Read(watts),out int power) || power is <1 or >10000)
                    throw new FormatException("Use 1 to 10,000 watts for the remote station.");
                var updated=new Station
                {
                    Grid=Read(grid).ToUpperInvariant(),Callsign=Read(call),Country=Value(country),
                    Qualification=Value(qualification),Zone=Value(zoneChoice),DistanceKm=km,
                    Destination=Value(destination),CustomGrid=TargetGrid(),CustomName=TargetName(),
                    Mode=Value(mode),Watts=power
                };
                updated=applyAntenna(updated);
                try{updated.Pattern().Validate();}
                catch(ArgumentException ex){throw new FormatException(ex.Message);}
                var enablingNoaa=!prefs.Noaa && online.IsChecked==true;
                ApplyModel(chosenModel);
                prefs=prefs with {Noaa=online.IsChecked==true,Theme=Value(theme),Station=updated,LargerText=textSize.SelectedIndex==1,
                    NeedsSetup=prefs.NeedsSetup && updated.Country=="Unconfirmed",
                    PreviousRoute=RouteSelection.Changed(Station,updated)?null:prefs.PreviousRoute};
                if(prefs.Ft8 && !prefs.Ft8Allowed)
                {
                    StopFt8();
                    prefs=prefs.CheckFt8Consent();
                }
                ApplyTheme();Save();editing=false;ResetTime();
                QueueSavedListening(s,updated);
                RenderPage();
                if(!prefs.Noaa) pending?.Cancel();
                else if(enablingNoaa)_=UpdateWeather(true);
            }
            catch(FormatException e){error.Text=e.Message;}
        },true));
        form.Children.Add(AboutButton());
        return Card(form);
    }
}
