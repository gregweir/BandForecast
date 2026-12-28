using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private static string RestoreEngine=>OperatingSystem.IsLinux()
        ? "Extract the entire BandForecast .tar.gz into a new folder, then start ./BandForecast there."
        : "Extract the complete BandForecast ZIP to restore predictions.";

    private static string SampleMessage=>NtiaTables.Enabled && EnginePresent
        ?"Sample only. Get prediction data in Settings to use experimental predictions."
        :NtiaTables.Enabled || Voacap.Included
        ?"Sample only. "+RestoreEngine
        :LocalInstallation.Supported
        ?"Sample only. Made-up conditions. Connect VOACAPL in Settings for experimental predictions."
        :PracticeMessage;

    private void ApplyModel(LocalInstallation? next)
    {
        if(installation==next)return;
        try{store.RememberModel(next);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {throw new FormatException("Cannot save the VOACAPL choice on this device.");}
        StopComparing();
        StopFavouriteScan();
        calculation?.Cancel();
        calculation=null;
        requested=null;
        plan=null;
        modelProblem=null;
        favouritePicks.Clear();
        failedPicks.Clear();
        installation=next;
        prefs=prefs with {Experimental=next!=null && !prefs.NeedsSetup};
    }

    // Changes remain drafts until the form is submitted.
    private void ModelChoice(StackPanel host,LocalInstallation? draft,Action<LocalInstallation?> changed)
    {
        if(!LocalInstallation.Supported)return;
        var status=Text("",13,Muted);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var select=Btn("Connect VOACAPL…",()=>{});
        var forget=Btn("Disconnect",()=>{});
        forget.Click+=(_,_)=>{
            draft=null;
            changed(null);
            Describe();
            select.Focus();
        };
        void Describe()
        {
            select.Content=draft==null?"Connect VOACAPL…":"Check or change VOACAPL…";
            forget.IsVisible=draft!=null;
            status.Text=draft==null?(installation!=null?"Save to disconnect. Your files stay in place.":
                OperatingSystem.IsWindows()?"Optional • Choose Connect VOACAPL for a free Windows download guide and experimental predictions.":"Optional • Use your own installation for experimental predictions."):
                draft==installation?"Local VOACAPL selected. Predictions are experimental.":
                setupOpen?"Check passed. Finish setup to use experimental predictions.":
                "Check passed. Choose Save on device to use experimental predictions.";
        }
        select.Click+=async (_,_)=>{
            var result=await ChooseInstallation(draft);
            if(result==null){select.Focus();return;}
            draft=result;
            changed(draft);
            Describe();
            select.Focus();
        };
        Describe();
        host.Children.Add(Actions(select,forget));
        host.Children.Add(status);
    }

    private async Task<LocalInstallation?> ChooseInstallation(LocalInstallation? existing)
    {
        var dialog=new Window{Title="Connect VOACAPL",Width=490,Height=560,MinWidth=320,MinHeight=300,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,
            RequestedThemeVariant=ActualThemeVariant};
        var page=Stack(9);
        var binLabel=new TextBox{Text=existing?.ProgramPath,PlaceholderText="Choose or paste the full path to "+LocalInstallation.FileName};
        var dataLabel=new TextBox{Text=existing?.DataPath,PlaceholderText="Automatic, or choose a folder"};
        AutomationProperties.SetName(binLabel,"VOACAPL program path");
        AutomationProperties.SetName(dataLabel,"VOACAPL data folder");
        static string ReadPath(TextBox box)=>(box.Text??"").Trim().Trim('"');
        var state=Text("",14,Accent,true);
        AutomationProperties.SetLiveSetting(state,AutomationLiveSetting.Polite);
        var choose=Btn("Choose program…",()=>{});
        var browse=Btn("Choose data folder…",()=>{});
        var check=Btn("Trust and test locally",()=>{},true);
        var cancel=Btn("Cancel",()=>dialog.Close());
        using var lifetime=new CancellationTokenSource();
        dialog.Closed+=(_,_)=>lifetime.Cancel();
        var token=lifetime.Token;
        var manual=Stack(9);
        var guide=Stack(6);
        guide.IsVisible=false;
        var folder=new TextBox{PlaceholderText="Choose or paste the extracted folder"};
        AutomationProperties.SetName(folder,"Extracted LogX_AI folder");
        var pick=Btn("Choose extracted folder…",()=>{});
        var switchView=Btn("Get VOACAPL for Windows…",()=>{});
        var download=Btn("Download free ZIP from GitHub ↗",()=>{});
        var fallback=new TextBox{Text=LocalInstallation.LogXZip,IsReadOnly=true,IsVisible=false,
            TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        AutomationProperties.SetName(fallback,"Copy this link into your browser");
        bool busy=false;
        void Update()
        {
            check.IsEnabled=!busy && ReadPath(guide.IsVisible?folder:binLabel).Length>0;
            state.Text="";
        }
        switchView.Click+=(_,_)=>{
            guide.IsVisible=!guide.IsVisible;
            manual.IsVisible=!guide.IsVisible;
            switchView.Content=guide.IsVisible?"Use an installed program":"Get VOACAPL for Windows…";
            Update();
            if(guide.IsVisible)download.Focus();else choose.Focus();
        };
        download.Click+=async (_,_)=>{
            try {if(await dialog.Launcher.LaunchUriAsync(new Uri(LocalInstallation.LogXZip)))return;}
            catch(Exception) { /* Offer the same fixed address for manual use. */ }
            if(token.IsCancellationRequested)return;
            fallback.IsVisible=true;
            state.Text="Copy the link into your browser to download the ZIP.";
            fallback.Focus();
            fallback.SelectAll();
        };
        folder.TextChanging+=(_,_)=>Update();
        pick.Click+=async (_,_)=>{
            try
            {
                var folders=await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{
                    Title="Choose the extracted LogX_AI folder",AllowMultiple=false});
                if(folders.Count==0 || token.IsCancellationRequested)return;
                folder.Text=folders[0].TryGetLocalPath()??throw new InvalidDataException();
                Update();
                check.Focus();
            }
            catch(Exception e) when(PredictionFailure(e) || e is NotSupportedException)
            {state.Text="Choose the extracted folder on this computer.";state.BringIntoView();}
        };
        binLabel.TextChanging+=(_,_)=>{dataLabel.Text=null;Update();};
        dataLabel.TextChanging+=(_,_)=>Update();
        choose.Click+=async (_,_)=>{
            try
            {
                var selection=await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                    Title="Choose "+LocalInstallation.FileName,AllowMultiple=false});
                if(selection.Count==0 || token.IsCancellationRequested)return;
                var path=selection[0].TryGetLocalPath()??throw new InvalidDataException();
                var found=LocalInstallation.FindData(path);
                binLabel.Text=path;
                dataLabel.Text=found;
                Update();
            }
            catch(Exception e) when(PredictionFailure(e) || e is NotSupportedException)
            {state.Text="Choose "+LocalInstallation.FileName+" on this computer.";}
        };
        browse.Click+=async (_,_)=>{
            try
            {
                var folders=await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{
                    Title="Choose the VOACAPL data folder",AllowMultiple=false});
                if(folders.Count==0 || token.IsCancellationRequested)return;
                dataLabel.Text=folders[0].TryGetLocalPath()??throw new InvalidDataException();
                Update();
            }
            catch(Exception e) when(PredictionFailure(e) || e is NotSupportedException)
            {state.Text="Choose a local data folder.";}
        };
        check.Click+=async (_,_)=>{
            if(busy)return;
            busy=true;
            var guided=guide.IsVisible;
            var extracted=ReadPath(folder);
            var program=ReadPath(binLabel);
            var data=ReadPath(dataLabel);
            guide.IsEnabled=switchView.IsEnabled=manual.IsEnabled=check.IsEnabled=false;
            state.Text="Checking files and two sample predictions…";
            state.BringIntoView();
            try
            {
                var candidate=await Task.Run(async ()=>{
                    var value=guided?LocalInstallation.InspectLogX(extracted):
                        LocalInstallation.Inspect(program,data.Length>0?data:LocalInstallation.FindData(program)??throw new DirectoryNotFoundException());
                    await new Voacap(value).CheckInstallation(token);
                    return value;
                },token);
                if(!token.IsCancellationRequested)dialog.Close(candidate);
            }
            catch(Exception e) when(PredictionFailure(e) || e is NotSupportedException)
            {
                if(token.IsCancellationRequested)return;
                busy=false;
                guide.IsEnabled=switchView.IsEnabled=manual.IsEnabled=check.IsEnabled=true;
                state.Text=guided
                    ?(e is FileNotFoundException or DirectoryNotFoundException || extracted.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)
                        ?"Choose the folder created by Extract All. Keep the files together. You can also choose the win64 folder inside."
                        :"Check failed. Use the unchanged LogX_AI v1.2-beta12 download. If Windows blocks it, leave protections on and use Sample.")
                    :e is FileNotFoundException or DirectoryNotFoundException
                    ?"Files are missing. Check the program and the folder containing coeffs, antennas and database."
                    :"Check failed. Use a trusted VOACAPL 0.7.7 installation with matching 16.1207W data. You can still use samples.";
                state.BringIntoView();
            }
        };
        if(OperatingSystem.IsWindows())
        {
            page.Children.Add(switchView);
            guide.Children.Add(Text("1. Get the free Windows copy",17,Ink,true));
            guide.Children.Add(Text("LogX_AI v1.2-beta12 includes an unsigned program for experimental predictions. If unsure, choose Cancel and use Sample.",14));
            guide.Children.Add(download);
            guide.Children.Add(fallback);
            guide.Children.Add(Text("Your browser contacts GitHub. BandForecast sends no station details.",13,Muted));
            guide.Children.Add(Text("2. Extract the ZIP",17,Ink,true));
            guide.Children.Add(Text("In Downloads, right-click LogX_AI-1.2-beta12.zip and choose Extract All. Save it somewhere permanent. No need to open LogX_AI.",14));
            guide.Children.Add(Text("3. Connect the folder",17,Ink,true));
            guide.Children.Add(pick);
            guide.Children.Add(folder);
            guide.Children.Add(Text("Only continue if you trust the source. We check the program matches the tested copy, then run it with your permissions.",13,Muted));
            page.Children.Add(guide);
        }
        manual.Children.Add(Text("Use an installed copy",19,Ink,true));
        manual.Children.Add(Text("Choose VOACAPL 0.7.7. We’ll look for its data nearby.",14));
        manual.Children.Add(choose);
        manual.Children.Add(binLabel);
        manual.Children.Add(browse);
        manual.Children.Add(dataLabel);
        manual.Children.Add(Text("The data folder contains coeffs, antennas and database.",13,Muted));
        manual.Children.Add(Text("Only continue if you trust this program. It runs with your permissions, first on a test route and then for predictions after saving. The check cannot verify who made it.",13,Muted));
        page.Children.Add(manual);
        page.Children.Add(Actions(cancel,check));
        page.Children.Add(state);
        Update();
        page.Margin=new Thickness(16,14,24,14);
        dialog.Content=new ScrollViewer{Content=page,Background=Background};
        // Setup shares its live brushes with this dialog. Keep the Fluent controls in sync.
        void FollowSetupTheme(object? sender,EventArgs e)=>dialog.RequestedThemeVariant=ActualThemeVariant;
        if(setupOpen)ActualThemeVariantChanged+=FollowSetupTheme;
        try{return await dialog.ShowDialog<LocalInstallation?>(this);}
        finally{ActualThemeVariantChanged-=FollowSetupTheme;}
    }
}
