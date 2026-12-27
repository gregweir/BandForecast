using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using BandForecast.Core;
using Geo=BandForecast.Core.Point;

namespace BandForecast;

internal sealed partial class Widget
{
    private async Task CompareAntennas(int metres,DateTimeOffset when,bool smoke=false)
    {
        var station=Station;
        var sunspots=prefs.Sunspots;
        var target=station.Target();
        var zone=TimeZoneInfo.FindSystemTimeZoneById(station.Zone);
        var window=new Window{Title="BandForecast • Compare antennas",RequestedThemeVariant=ActualThemeVariant,
            Background=Background,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=780,Height=800,MinWidth=620,MinHeight=410};
        var body=Stack(10);
        var scroll=new ScrollViewer{Content=body,Margin=new Thickness(16),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        window.Content=new Border{Background=Background,Child=scroll};
        body.Children.Add(Pair(Text("Compare antennas",21,Ink,true),Btn("Close",window.Close)));
        body.Children.Add(Text("EXPERIMENTAL   •   Typical month   •   Receive only",13,Accent,true));
        body.Children.Add(Text($"{target.Name} to {station.Grid}   •   {station.Watts} W remote   •   {station.Zone}",14));
        var bands=ExperimentalPlan.Bands;
        int index=Array.FindIndex(bands,b=>b.Metres==metres);
        var bandBox=new ComboBox{ItemsSource=bands.Select(b=>$"{b.Metres} m").ToArray(),
            SelectedIndex=index,PlaceholderText="Choose band",HorizontalAlignment=HorizontalAlignment.Stretch};
        var firstUtc=new DateTimeOffset(start.UtcDateTime.Date,TimeSpan.Zero).AddHours(start.UtcDateTime.Hour);
        var times=Enumerable.Range(0,24).Select(i=>TimeZoneInfo.ConvertTime(firstUtc.AddHours(i),zone)).ToArray();
        var timeBox=new ComboBox{ItemsSource=times.Select(t=>t.ToString("ddd d MMM HH:mm zzz")).ToArray(),
            SelectedIndex=Array.FindIndex(times,t=>t.ToUnixTimeSeconds()/3600==when.ToUnixTimeSeconds()/3600),
            HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(bandBox,"Band for both setups");
        AutomationProperties.SetName(timeBox,"Local hour for both setups");
        var result=Stack(4);
        var title=Text("",17,Accent,true);
        var explanation=Text("",14);
        var details=new Expander{Header="How to read this estimate",HorizontalAlignment=HorizontalAlignment.Stretch};
        var run=Btn("Compare",()=>{},true);
        var badges=new[]{Text("",14,Accent,true),Text("",14,Accent,true)};
        bool busy=false;
        void Reset()
        {
            if(busy)return;
            title.Text="Same band, same hour";
            explanation.Text="Change either setup and choose Compare. Your saved station stays the same.";
            foreach(var badge in badges)badge.IsVisible=false;
            details.IsVisible=false;
        }
        Reset();
        bandBox.SelectionChanged+=(_,_)=>Reset();
        timeBox.SelectionChanged+=(_,_)=>Reset();
        var inputs=Pair(bandBox,timeBox,"*,2*");
        body.Children.Add(Pair(inputs,run));
        result.Children.Add(title);result.Children.Add(explanation);
        body.Children.Add(Card(result));
        var panels=new StackPanel[2];
        var read=new Func<Station,Station>[2];
        var a=station.Pattern().Active?station:station with{Antenna="Dipole"};
        var b=station with{Antenna=a.Pattern().Vertical?"Dipole":"Vertical"};
        for(int i=0;i<2;i++)
        {
            var panel=panels[i]=Stack(7);
            string label=i==0?"A":"B";
            panel.Children.Add(Text($"Setup {label}",16,Ink,true));
            panel.Children.Add(badges[i]);
            Control Field(string name,Control item)
            {
                AutomationProperties.SetName(item,$"{label} {name}");
                var row=Pair(Hint(Text(name,13,Muted),FieldHelp(name)),Hint(item,FieldHelp(name)),"100,*");
                panel.Children.Add(row);
                return row;
            }
            read[i]=AntennaFields(panel,i==0?a:b,Field,Reset);
        }
        var columns=Pair(Card(panels[0]),Card(panels[1]),"*,*");
        body.Children.Add(columns);
        body.Children.Add(details);
        body.Children.Add(Text("Local VOACAPL calculation. Sample colours and NOAA observations are separate. Real noise, terrain and antenna losses can change the result.",13,Muted));
        using var lifetime=new CancellationTokenSource();
        window.Closed+=(_,_)=>lifetime.Cancel();
        async Task Calculate()
        {
            if(busy)return;
            Reset();
            if(bandBox.SelectedIndex<0 || timeBox.SelectedIndex<0)
            {
                title.Text="Choose a modelled band and hour";
                explanation.Text="Both antennas use the same selection.";
                return;
            }
            busy=true;
            columns.IsEnabled=inputs.IsEnabled=run.IsEnabled=false;
            title.Text="Comparing on this device…";explanation.Text="";
            try
            {
                Station Read(int i)
                {
                    try
                    {
                        var candidate=read[i](station);
                        candidate.Pattern().Validate();
                        return candidate;
                    }
                    catch(Exception ex) when(ex is FormatException or ArgumentException)
                    {throw new ArgumentException($"Setup {(i==0?"A":"B")} • {ex.Message}");}
                }
                var left=Read(0);var right=Read(1);
                int m=bands[bandBox.SelectedIndex].Metres;
                var t=times[timeBox.SelectedIndex];
                var token=lifetime.Token;
                var engine=Model();
                var result=await Task.Run(()=>AntennaComparison.Run(engine,left,right,t,m,sunspots,token),token);
                if(token.IsCancellationRequested)return;
                title.Text=result.Title;
                explanation.Text=result.Explanation;
                var readings=new[]{result.A,result.B};
                for(int i=0;i<2;i++)
                {
                    badges[i].Text=$"Signal vs noise   {readings[i].Snr:0} dB";
                    badges[i].IsVisible=true;
                }
                details.Content=Text($"Higher means the signal stands out more. Each number is the typical signal-to-noise ratio in a 1 Hz reference bandwidth, not a radio meter reading. We call a gap below 3 dB close as a guide, not a guarantee. The reference is {ExperimentalPlan.ReferenceDb} dB.\n\nSetup A • {left.Pattern().Assumption}\n\nSetup B • {right.Pattern().Assumption}\n\nBoth use {t.UtcDateTime:MMM yyyy HH}:00 UTC, an assumed sunspot number of {sunspots}, the same path and fixed noise. Antenna matching and losses are idealized.",13);
                details.IsVisible=true;
                scroll.ScrollToHome();
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException
                or UnauthorizedAccessException or FormatException or OperationCanceledException or PlatformNotSupportedException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or OverflowException)
            {
                if(lifetime.IsCancellationRequested)return;
                title.Text="No comparison available";
                explanation.Text=ex is ArgumentException?ex.Message:"The local model is unavailable or its results could not be verified. No sample values were used.";
                if(smoke)throw;
            }
            finally{busy=false;columns.IsEnabled=inputs.IsEnabled=run.IsEnabled=true;}
        }
        run.Click+=async (_,_)=>await Calculate();
        if(smoke)window.Opened+=async (_,_)=>{
            await Task.Delay(200);
            if(times[timeBox.SelectedIndex].UtcDateTime.Minute!=0 || times[timeBox.SelectedIndex]!=when)
                throw new InvalidOperationException("Comparison must start at the selected planner hour");
            await Calculate();
            await Task.Delay(350);
            if(!details.IsVisible || Station!=station)throw new InvalidOperationException("Comparison isolation");
            using var image=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height));
            image.Render((Control)window.Content!);
            image.Save("compare.png",Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            bandBox.SelectedIndex=(bandBox.SelectedIndex+1)%bands.Length;
            if(details.IsVisible || badges[0].IsVisible)throw new InvalidOperationException("Stale comparison");
            window.Close();
        };
        await window.ShowDialog(this);
    }
}
