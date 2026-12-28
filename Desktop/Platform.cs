using Avalonia;
using Avalonia.Controls;
using BandForecast.Core;
using System.Text.Json;

namespace BandForecast;

// No tray or login startup in this build.
// Native implementations belong here, outside the portable models.
internal interface ITrayAdapter : IDisposable { void Show(Action restore); }
internal interface IStartupAdapter { void Enable(bool enabled); }

internal record Bounds(double Width = 410, double Height = 615, int? X = null, int? Y = null);
internal interface IPlacement
{
    void Restore(Window window, Bounds bounds);
    Bounds Capture(Window window);
}

internal class ScreenPlacement : IPlacement
{
    public virtual void Restore(Window w, Bounds saved)
    {
        var screen = saved.X is int x && saved.Y is int y
            ? w.Screens.ScreenFromPoint(new PixelPoint(x,y)) : w.Screens.Primary;
        screen ??= w.Screens.Primary;
        w.Width = Math.Max(w.MinWidth, saved.Width);
        w.Height = Math.Max(w.MinHeight, saved.Height);
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (screen is null) return;
        var rect = screen.WorkingArea;
        double scale = screen.Scaling;
        w.Width = Math.Max(w.MinWidth,Math.Min(w.Width, rect.Width/scale-20));
        w.Height = Math.Max(w.MinHeight,Math.Min(w.Height,rect.Height/scale-60));
        if (saved.X is null || saved.Y is null) return;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(
            Math.Clamp(saved.X.Value,rect.X,Math.Max(rect.X,rect.Right-(int)(w.Width*scale)-12)),
            Math.Clamp(saved.Y.Value,rect.Y,Math.Max(rect.Y,rect.Bottom-(int)(w.Height*scale)-50)));
    }
    public virtual Bounds Capture(Window w) => new(w.Bounds.Width,w.Bounds.Height,w.Position.X,w.Position.Y);
}

// A Wayland compositor can own absolute positioning.
internal sealed class CompositorPlacement : ScreenPlacement
{
    public override void Restore(Window w, Bounds b) => base.Restore(w,b with { X=null,Y=null });
    public override Bounds Capture(Window w) => new(w.Bounds.Width,w.Bounds.Height);
}

internal record Preferences(Station Station, Bounds Size, string Theme="System", bool Pin=false, bool Expanded=false, bool Noaa=false,bool Experimental=false,int Sunspots=50,bool Rbn=false,bool Ft8=false,bool RouteOnly=false,bool Alerts=false,DateTimeOffset? LastAlertUtc=null,AlertEntry[]? History=null,RetryReminder[]? Reminders=null,RouteSelection? PreviousRoute=null,bool NeedsSetup=false,Favourite[]? Favourites=null,
    bool AlertFavourites=false,FavouriteEpisode[]? FavouriteEpisodes=null,bool FavouriteModeOnly=false,
    bool RouteModeOnly=false,bool LargerText=false,string? SharedFt8Area=null)
{
    // Legacy profiles opted in to a feed which did not send a grid.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ft8Allowed=>Ft8 && !NeedsSetup && SharedFt8Area==new Ft8Area(Station.Grid).Code;
    public Preferences CheckFt8Consent()=>Ft8Allowed ? this : this with {Ft8=false,SharedFt8Area=null};
}

internal sealed class ProfileStore(string root)
{
    // A restored or migrated station profile cannot authorize program execution.
    private readonly string modelFile=Path.Combine(root,"local-voacapl.json");
    private LocalInstallation? sessionModel;
    internal LocalInstallation? ReadModel()=>session!=null?sessionModel:LocalInstallation.Load(modelFile);
    internal void RememberModel(LocalInstallation? value)
    {
        if(unreadable)throw new IOException("Settings unavailable");
        if(session!=null){sessionModel=value;return;}
        if(value==null){File.Delete(modelFile);return;}
        Directory.CreateDirectory(root);
        File.WriteAllText(modelFile+".tmp",JsonSerializer.Serialize(value));
        File.Move(modelFile+".tmp",modelFile,true);
    }
    // Manual usability sessions always start blank and bypass profile migration.
    private Preferences? session;
    internal static ProfileStore ForUsabilityTest() =>
        new(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()))
        {session=new(new Station(),new Bounds(),NeedsSetup:true)};

    // Import once. Never write to the former app's folder or replace a newer profile.
    internal static ProfileStore Open(string parent)
    {
        var folder=Path.Combine(parent,"BandForecast");
        var old=Path.Combine(parent,"BandWatch");
        var store=new ProfileStore(folder);
        if(Directory.Exists(folder) || !File.Exists(Path.Combine(old,"profile-v1.json")))return store;
        try
        {
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(old,"profile-v1.json"),store.file);
            foreach(var feed in Enum.GetValues<Feed>())
            {
                string name=feed+"-v1.json",source=Path.Combine(old,"swpc",name);
                if(!File.Exists(source))continue;
                Directory.CreateDirectory(store.WeatherDirectory);
                File.Copy(source,Path.Combine(store.WeatherDirectory,name));
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            store.Warning="Could not import all earlier settings or weather data. Check Settings.";
        }
        return store;
    }
    internal string TableDirectory => Path.Combine(root,"ntia-080121");
    public string WeatherDirectory => Path.Combine(root,"swpc");
    public FileStream AcquireRbn()
    {
        Directory.CreateDirectory(root);
        return new(Path.Combine(root,"rbn.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    private readonly string rbnFile=Path.Combine(root,"rbn-delay.json");
    public RbnSchedule ReadRbnDelay()=>File.Exists(rbnFile)
        ? JsonSerializer.Deserialize<RbnSchedule>(File.ReadAllText(rbnFile)) ?? throw new InvalidDataException()
        : new(DateTimeOffset.MinValue,0);
    public void SaveRbnDelay(RbnSchedule schedule)
    {
        File.WriteAllText(rbnFile+".tmp",JsonSerializer.Serialize(schedule));
        File.Move(rbnFile+".tmp",rbnFile,true);
    }
    // One listener per local profile, even across multiple app windows.
    public FileStream AcquireFt8()
    {
        Directory.CreateDirectory(root);
        return new(Path.Combine(root,"ft8.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    private readonly string file = Path.Combine(root,"profile-v1.json");
    private bool unreadable;
    public string? Warning { get; private set; }
    public Preferences Read()
    {
        if(session!=null)return session;
        try
        {
            if (File.Exists(file))
            {
                var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file));
                if (p?.Station is not { Grid: not null, CustomGrid: not null, Zone: not null } s || p.Size is null
                    || !Station.Options.Contains(s.Destination) || !Station.Classes(s.Country).Contains(s.Qualification)
                    || s.DistanceKm is < 1 or > 10000 || s.Watts is < 1 or > 10000)
                    throw new FormatException();
                _ = BandForecast.Core.Point.Grid(s.Grid);
                _ = BandForecast.Core.Point.Grid(s.CustomGrid);
                _ = TimeZoneInfo.FindSystemTimeZoneById(s.Zone);
                if(!Station.Antennas.Contains(s.Antenna))s=s with {Antenna="Isotropic"};
                static bool BadAxis(int? a,int limit)=>a is int degrees && (degrees<0 || degrees>=limit || degrees%45!=0);
                if(BadAxis(s.DipoleAxis,180) || BadAxis(s.LoopAxis,180) || BadAxis(s.BeamHeading,360))
                    throw new FormatException();
                if(!Enum.IsDefined(s.EfHwShape) || s.EfHwDegrees is int az && (az<0 || az>=360 || az%45!=0))
                    throw new FormatException();
                try{s.Pattern().Validate();}
                catch(ArgumentException ex){throw new FormatException("Invalid antenna setup",ex);}
                var mode=Listening.Canonical(s.Mode);
                if(p.Favourites!=null)p=p with {Favourites=Favourite.Normalize(p.Favourites)};
                if(p.FavouriteEpisodes!=null)p=p with {FavouriteEpisodes=p.FavouriteEpisodes
                    .Where(e=>e?.Route!=null && ExperimentalPlan.Bands.Any(b=>b.Metres==e.Metres)).Distinct().ToArray()};
                var history=p.History?.Where(a=>a!=null && a.ValidHistoryItem())
                    .Take(AlertEntry.Limit).ToArray();
                return p with {PreviousRoute=p.PreviousRoute?.IsValid()==true?p.PreviousRoute:null,Reminders=p.Reminders==null?null:RetryReminder.Normalize(p.Reminders),History=history,Sunspots=p.Sunspots is 10 or 50 or 100 or 150 or 200?p.Sunspots:50,Station=s with {Mode=Listening.Modes.Contains(mode)?mode:"SSB voice"}};
            }
        }
        catch(Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Closing the fallback dashboard must never overwrite a damaged backup.
            unreadable=true;
            Warning = "Settings could not be read. Saving is paused. Close the app and restore your profile from a backup.";
        }
        return new(new Station(),new Bounds(),NeedsSetup:!File.Exists(file));
    }
    public void Write(Preferences p)
    {
        if(unreadable)return;
        if(session!=null){session=p;return;}
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(p));
            File.Move(file+".tmp",file,true);
            Warning = null;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = "Could not save on this device.";
        }
    }
}
