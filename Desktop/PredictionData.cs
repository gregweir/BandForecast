using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using System.Security.Cryptography;
using System.Text;

namespace BandForecast;

internal sealed partial class Widget
{
    private Control PredictionDataControl(Action updated)
    {
        if(!EnginePresent)return Text(RestoreEngine,13,Muted);
        var panel=Stack(5);
        var status=Text("",13,Muted);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var download=Btn("Get prediction data…",()=>{},true);
        void Refresh()
        {
            status.Text=Bundled
                ? setupOpen?"Prediction data ready. Experimental predictions work offline.":"Data ready. Save your settings, then choose Use predictions on the dashboard if you’re in Sample."
                : "For experimental predictions, get data once from NTIA (4.5 MB). You can also explore the sample offline.";
            download.IsVisible=!Bundled;
        }
        Refresh();
        download.Click+=async (_,_)=>{
            if(await DataConsent().ShowDialog<bool>(this))
            {
                tablesReady=NtiaTables.Ready(store.TableDirectory);
                Refresh();
                updated();
            }
            if(download.IsVisible)download.Focus(NavigationMethod.Tab);
        };
        panel.Children.Add(status);
        panel.Children.Add(download);
        return panel;
    }

    private Window DataConsent()
    {
        var dialog=new ListeningWindow{
            Title="Get prediction data",Background=Background,RequestedThemeVariant=ActualThemeVariant,
            Width=500,Height=460,MinWidth=310,MinHeight=310,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        var body=Stack(10);
        body.Children.Add(Text("One download from NTIA",19,Ink,true));
        const string privacy="If you download, NTIA sees your IP address. Your callsign, location and settings stay on this computer. No automatic updates.";
        var explanation=Text(privacy,15,Ink,true,reading:OperatingSystem.IsLinux());
        ReadingStop(explanation,privacy+" Press Tab to review the terms.");
        body.Children.Add(explanation);
        body.Children.Add(Text("VOACAPL uses 13 tables for experimental predictions. BandForecast checks the 4.5 MB download and saves only the tables. It never runs the installer inside."));
        var source=Btn("View NTIA’s download page",()=>{});
        var status=Text("",13,Accent,true);
        status.IsVisible=false;
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        void Report(string message){status.Text=message;status.IsVisible=true;}
        source.Click+=async (_,_)=>{
            try{if(await dialog.Launcher.LaunchUriAsync(new Uri(NtiaTables.Terms)))return;}
            catch(Exception){ }
            Report(NtiaTables.Terms);
        };
        string? terms=null;
        try
        {
            var bytes=File.ReadAllBytes(Path.Combine(EngineRoot,"NOTICE-NTIA.txt"));
            if(Convert.ToHexString(SHA256.HashData(bytes))=="2436BAEAB500C8EA43DC8B50E7BFC1218D491FBF645D8D0F365CBADC1913ABCC")
                terms=Encoding.UTF8.GetString(bytes);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
        if(terms!=null)
        {
            var read=Btn("Read NTIA terms",()=>{});
            read.Click+=async (_,_)=>{
                await TermsWindow(terms).ShowDialog(dialog);
                if(dialog.IsVisible)read.Focus(NavigationMethod.Tab);
            };
            body.Children.Add(read);
            body.Children.Add(Text("By choosing Agree and download, you confirm you have read and accept these terms, including keeping the notice with any copies.",13,Ink,true));
        }
        else
        {
            const string missing="NTIA’s notice is missing or has changed. Extract a fresh copy of BandForecast.";
            Report(missing);
            AutomationProperties.SetName(explanation,privacy+" "+missing);
        }
        body.Children.Add(source);
        var accept=Btn("Agree and download",()=>{},true);
        accept.IsEnabled=terms!=null;
        var cancel=Btn("Cancel",()=>dialog.Close(false));
        cancel.IsCancel=true;
        CancellationTokenSource? active=null;
        bool closed=false;
        dialog.Closed+=(_,_)=>{closed=true;active?.Cancel();};
        accept.Click+=async (_,_)=>{
            if(active!=null || terms==null)return;
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            active=limit;
            accept.IsEnabled=source.IsEnabled=false;
            Report("Downloading and checking prediction data…");
            try
            {
                await NtiaTables.Download(store.TableDirectory,limit.Token);
                active=null;
                if(!closed)dialog.Close(true);
                return;
            }
            catch(InvalidDataException){Report("The download didn’t match the verified NTIA files. Check for a newer BandForecast version or use Sample.");}
            catch(Exception e) when(e is HttpRequestException or OperationCanceledException or EndOfStreamException)
            {Report("Couldn’t finish the NTIA download. Try again later or cancel and explore Sample.");}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {Report("Couldn’t save the data. Check free space and folder access, or cancel and explore Sample.");}
            finally{active=null;}
            if(!closed)accept.IsEnabled=source.IsEnabled=true;
        };
        var actions=new WrapPanel{ItemSpacing=8,LineSpacing=5};
        actions.Children.Add(accept);actions.Children.Add(cancel);
        var footer=Stack(7);
        footer.Children.Add(status);footer.Children.Add(actions);
        var layout=new Grid{RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=10};
        layout.Children.Add(new ScrollViewer{Content=new Border{Padding=new Thickness(0,0,16,0),Child=body},
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Grid.SetRow(footer,1);layout.Children.Add(footer);
        dialog.Content=new Border{Padding=new Thickness(16),Child=layout,Background=Background};
        dialog.ReadOnOpen(explanation);
        return dialog;
    }

    private Window TermsWindow(string notice)
    {
        var window=new ListeningWindow{
            Title="NTIA terms",Background=Background,RequestedThemeVariant=ActualThemeVariant,
            Width=540,Height=580,MinWidth=310,MinHeight=310,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        var text=Stack(12);
        const string guide="Press Tab for the next sentence, Shift+Tab to go back, or Escape to close.";
        var intro=Text(guide,14,Ink,true,reading:OperatingSystem.IsLinux());
        ReadingStop(intro,guide);
        text.Children.Add(intro);
        // Keep every character of the verified notice, including sentence spacing.
        foreach(var sentence in System.Text.RegularExpressions.Regex.Split(notice,@"(?<=\. )(?=\S)"))
        {
            var line=Text(sentence,15,Ink,reading:OperatingSystem.IsLinux());
            ReadingStop(line,sentence);
            text.Children.Add(line);
        }
        var back=Btn("Back to download options",window.Close,true);
        back.IsCancel=true;
        var layout=new Grid{RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=12};
        layout.Children.Add(new ScrollViewer{
            Content=new Border{Padding=new Thickness(0,0,16,0),Child=text},
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
        });
        Grid.SetRow(back,1);
        layout.Children.Add(back);
        window.Content=new Border{Padding=new Thickness(16),Child=layout,Background=Background};
        window.ReadOnOpen(intro);
        return window;
    }
}
