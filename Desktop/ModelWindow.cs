using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BandForecast.Core;
using Geo = BandForecast.Core.Point;

namespace BandForecast;

internal sealed partial class Widget
{
    private static string EngineRoot => Path.Combine(AppContext.BaseDirectory,"model");
    private static readonly bool EnginePresent=!Voacap.PracticeOnly && !Voacap.ExternalOnly &&
        File.Exists(Path.Combine(EngineRoot,LocalInstallation.FileName));
    private bool tablesReady;
    private bool Bundled=>EnginePresent && (!NtiaTables.Enabled || tablesReady);
    private LocalInstallation? installation;
    private bool HasModel=>installation!=null || Bundled;
    private Voacap Model()=>installation is {} selected?new Voacap(selected):new Voacap(EngineRoot,NtiaTables.Enabled?store.TableDirectory:null);
    private static string PracticeMessage=>LocalInstallation.Supported
        ?"Sample only. These conditions are made up.":"Practice only. This build uses made-up conditions.";
    private async Task OpenExperiment(bool smoke=false)
    {
        var station=Station;
        var utc=SessionNow;
        var window=new Window
        {
            Title="BandForecast   /   Experimental VOACAPL",Background=Background,RequestedThemeVariant=ActualThemeVariant,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=740,Height=740,MinWidth=365,MinHeight=400
        };
        var header=Stack(7);
        header.Children.Add(Text("EXPERIMENTAL    /    VOACAPL 0.7.7    /    MONTHLY",13,Accent,true));
        var target=station.Target();
        var (distance,bearing)=Geo.Grid(station.Grid).To(target.Site);
        header.Children.Add(Text($"{target.Name} to {station.Grid}",21,Ink,true));
        header.Children.Add(Text($"{distance:N0} km   •   Look {Geo.Direction(bearing)}   •   Remote {station.Watts} W",14));
        header.Children.Add(Hint(Text("Experimental only. Beacon comparisons showed weak agreement. These percentages cannot predict your chance of hearing a station.",13,Muted),"March and April 2019 RBN beacon reports showed weak signal-strength ranking. Missing reports were excluded. The model threshold percentages remain uncalibrated."));
        var month=new ComboBox{ItemsSource=Enumerable.Range(1,12).Select(m=>new DateTime(utc.Year,m,1).ToString("MMM yyyy")).ToList(),
            SelectedIndex=utc.Month-1,HorizontalAlignment=HorizontalAlignment.Stretch};
        var sunspots=new ComboBox{ItemsSource=new[]{10,50,100,150,200},SelectedItem=prefs.Sunspots,HorizontalAlignment=HorizontalAlignment.Stretch};
        var fields=Stack(4);
        fields.Children.Add(Pair(Text("Month",12,Muted),Text("Assumed smoothed sunspot number",12,Muted),"2*,3*"));
        fields.Children.Add(Pair(Hint(month,"Choose a typical month for this path. It does not use current weather."),Hint(sunspots,"A smoothed sunspot number represents long-term solar activity. These values are scenarios, not NOAA flux readings."),"2*,3*"));
        header.Children.Add(fields);
        var result=Stack(6);
        var button=Btn("Run locally",()=>{},true);
        var summary=Text("Separate scenario. Changes here leave the planner unchanged.",13,Muted);
        header.Children.Add(Pair(button,summary,"Auto,*"));
        var body=Stack(12);
        body.Children.Add(header);
        body.Children.Add(result);
        var scroll=new ScrollViewer{Content=body,Margin=new Thickness(18),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        window.Content=new Border{Background=Background,Child=scroll};
        using var lifetime=new CancellationTokenSource();
        window.Closed+=(_,_)=>lifetime.Cancel();
        void Invalidate()
        {
            result.Children.Clear();
            summary.Text="Run again for the new scenario.";
        }
        month.SelectionChanged+=(_,_)=>Invalidate();
        sunspots.SelectionChanged+=(_,_)=>Invalidate();
        async Task Calculate()
        {
            result.Children.Clear();
            month.IsEnabled=sunspots.IsEnabled=button.IsEnabled=false;
            summary.Text="Calculating locally…";
            try
            {
                var scenario=MonthlyPath.Incoming(station,utc.Year,month.SelectedIndex+1,(int)sunspots.SelectedItem!);
                IMonthlyModel engine=Model();
                var hours=await Task.Run(()=>engine.Evaluate(scenario,lifetime.Token),lifetime.Token);
                if(lifetime.IsCancellationRequested)return;
                summary.Text="Experimental   •   24 UTC hours";
                result.Children.Add(Text("How often might the signal meet the threshold?",16,Accent,true));
                result.Children.Add(Text("Each cell estimates the share of days in this month when the modelled signal meets the reference signal-to-noise threshold at that UTC hour. Darker teal means a larger share. Values are rounded to 5 percentage points.",13,Muted));
                result.Children.Add(Text(scenario.Receive.Describe(station.HeightInFeet)+" • "+scenario.Receive.Assumption,13));
                result.Children.Add(Text("Short path   •   Ideal remote antenna   •   Method 30 / W   •   CCIR\n44.8 dB SNR in 1 Hz   •   −145 dBW noise at 3 MHz   •   Experimental receive pattern. Mode does not affect estimates.",12,Muted));
                var grid=new Grid{MinWidth=570,ColumnDefinitions=new ColumnDefinitions("58,*,*,*,*,*,*,*"),ColumnSpacing=3,RowSpacing=3};
                for(int i=0;i<=24;i++)grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                void Cell(int r,int c,Control item)
                {
                    Grid.SetRow(item,r);Grid.SetColumn(item,c);grid.Children.Add(item);
                }
                Cell(0,0,Text("UTC",12,Accent,true));
                for(int i=0;i<7;i++)
                {
                    var label=Text(MonthlyPath.Frequencies[i].ToString("0.##")+" MHz",12,Ink,true);
                    label.HorizontalAlignment=HorizontalAlignment.Center;
                    Cell(0,i+1,label);
                }
                foreach(var hour in hours)
                {
                    int row=hour.UtcHour+1;
                    Cell(row,0,Text($"{hour.UtcHour:00}:00",13,Ink,true));
                    for(int i=0;i<7;i++)
                    {
                        var value=hour.Reliability[i];
                        var pct=5*Math.Round(value*20,MidpointRounding.AwayFromZero);
                        string display=pct==0?"<5%":pct==100?">95%":pct+"%";
                        var label=Text(display,13,value>=.5?Brushes.White:Paint("133C39"),true);
                        label.HorizontalAlignment=HorizontalAlignment.Center;
                        var box=new Border{Child=label,CornerRadius=new CornerRadius(4),Padding=new Thickness(3),
                            Background=Paint(value switch{>=.75=>"00544D",>=.5=>"087668",>=.25=>"84D1BD",>=.05=>"C1E5D9",_=>"E2EBE8"})};
                        Hint(box,$"Experimental   •   Median SNR {hour.SnrDb[i]} dB in 1 Hz. SNR compares signal strength with noise. This percentage is not your chance of hearing a station.");
                        Cell(row,i+1,box);
                    }
                }
                result.Children.Add(new ScrollViewer{Content=grid,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
                result.Children.Add(Text("Frequencies are model probes only. No transmit guidance. Hour 00 is the engine’s 24 UTC row.",12,Muted));
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                or ArgumentException or FormatException or System.ComponentModel.Win32Exception or PlatformNotSupportedException or OperationCanceledException)
            {
                summary.Text=ex is ArgumentException?ex.Message:"Model unavailable or output checks failed. No prediction shown.";
                if(smoke)throw;
            }
            finally{month.IsEnabled=sunspots.IsEnabled=button.IsEnabled=true;}
        }
        button.Click+=async (_,_)=>await Calculate();
        if(smoke)window.Opened+=async (_,_)=>{
            await Calculate();
            await Task.Delay(450);
            using var picture=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height));
            picture.Render((Control)window.Content!);
            picture.Save("experimental.png",Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close();
        };
        await window.ShowDialog(this);
    }
}
