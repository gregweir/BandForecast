using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using BandForecast.Core;

namespace BandForecast;

internal sealed class App : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(Voacap.PracticeOnly && args.Any(a=>a is "--installation-check" or "--model-check" or "--test-model" or "--access-check" or "--history-check" or "--returns-check" or "--live-check" or "--layout-check"))
        {
            Console.Error.WriteLine("This check requires the private model build. Use --smoke for the practice build.");
            return 2;
        }
        if(args is ["--installation-check",string lab])
        {
            Voacap.CheckExternal(Path.GetFullPath(lab)).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--model-check",string directory])
        {
            new Voacap(Path.Combine(directory,"runtime")).CheckReferences(directory).GetAwaiter().GetResult();
            return 0;
        }
        if (args.Contains("--check"))
        {
            if(OperatingSystem.IsLinux())
            {
                var zone=TimeZoneInfo.FindSystemTimeZoneById("America/Halifax");
                var day=new DateTimeOffset(2026,11,1,0,0,0,TimeSpan.FromHours(-3));
                foreach(var (hour,minute,expected) in new[]{
                    (0,0,"midnight"),(12,0,"noon"),(11,0,"11 AM"),(12,5,"12 oh 5 PM"),(18,30,"6 30 PM")})
                {
                    var time=day.AddHours(hour).AddMinutes(minute);
                    if(Widget.SpokenTime(time,zone)!="Sunday "+expected)return 1;
                }
                var first=day.AddHours(1);
                if(Widget.SpokenTime(first,zone)!="Sunday 1 AM, UTC minus 3 hours" ||
                   Widget.SpokenTime(first.AddHours(1).ToOffset(TimeSpan.FromHours(-4)),zone)!="Sunday 1 AM, UTC minus 4 hours")return 1;
                Console.WriteLine("PASS Linux spoken clocks and repeated station hours");
            }
            var root=Directory.CreateTempSubdirectory("forecast-check-").FullName;
            var test = new ProfileStore(Path.Combine(root,"BandWatch"));
            if(!test.Read().NeedsSetup)return 1;
            var p = test.Read() with { Pin=true, Theme="Dark",NeedsSetup=false };
            var old=p with {Ft8=true,Station=p.Station with {Grid="FN84TL"}};
            var consent=old with {SharedFt8Area="FN84"};
            test.Write(consent);
            if(old.CheckFt8Consent().Ft8 || !test.Read().Ft8Allowed ||
               !(consent with {Station=old.Station with {Grid="fn84aa"}}).Ft8Allowed ||
               (consent with {Station=old.Station with {Grid="FN85"}}).CheckFt8Consent().Ft8 ||
               (consent with {NeedsSetup=true}).Ft8Allowed)return 1;
            using(test.AcquireFt8())
            {
                try {using var duplicate=test.AcquireFt8();return 1;}catch(IOException){}
            }
            using(test.AcquireFt8()){}
            Console.WriteLine("PASS FT8 consent, migration, area change and single listener");
            var cooldown=RbnSchedule.AfterCheck(DateTimeOffset.UtcNow,17);
            using(test.AcquireRbn())
            {
                test.SaveRbnDelay(cooldown);
                try {using var other=test.AcquireRbn();return 1;}catch(IOException){}
            }
            var restarted=new ProfileStore(Path.Combine(root,"BandWatch"));
            using(restarted.AcquireRbn())
            {
                if(restarted.ReadRbnDelay()!=cooldown)return 1;
                var blocked=cooldown.Failed(cooldown.Next,new RbnResponseError(System.Net.HttpStatusCode.TooManyRequests,new(TimeSpan.FromHours(2))),10);
                restarted.SaveRbnDelay(blocked);
                if(test.ReadRbnDelay()!=blocked || blocked.Next<cooldown.Next.AddHours(2))return 1;
            }
            Console.WriteLine("PASS HamQTH single owner and durable cooldown across restarts");
            var session=ProfileStore.ForUsabilityTest();
            if(!session.Read().NeedsSetup || session.Read().Experimental)return 1;
            session.Write(p);
            if(session.Read()!=p || Directory.Exists(Path.GetDirectoryName(session.WeatherDirectory)) ||
                !ProfileStore.ForUsabilityTest().Read().NeedsSetup)return 1;
            Console.WriteLine("PASS isolated manual sessions forget setup on restart");
            test.Write(p);
            var legacyFile=Path.Combine(root,"BandWatch","profile-v1.json");
            var legacy=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacyFile))!.AsObject();
            legacy.Remove("NeedsSetup");
            File.WriteAllText(legacyFile,legacy.ToJsonString());
            if (test.Read()!=p || new SampleForecast().Hours(DateTimeOffset.UtcNow,p.Station).Count!=24)
                return 1;
            Directory.CreateDirectory(test.WeatherDirectory);
            var cache=Enum.GetValues<Feed>()[0]+"-v1.json";
            File.WriteAllText(Path.Combine(test.WeatherDirectory,cache),"fixture");
            var migrated=ProfileStore.Open(root);
            if(migrated.Read()!=p || File.ReadAllText(Path.Combine(migrated.WeatherDirectory,cache))!="fixture")return 1;
            migrated.Write(p with {Pin=false});
            if(ProfileStore.Open(root).Read().Pin || !test.Read().Pin)return 1;
            Console.WriteLine("PASS fresh setup and existing profile bypass, one-time profile and cache import");
            var saved=p with {
                Station=p.Station with {Grid="FN03",Country="Canada",Qualification="Basic with Honours"},
                Favourites=[new("Custom","Paris","JN18")],
                Reminders=[new(40,"Paris",DateTimeOffset.UtcNow.AddHours(1),false)],
                History=[new(DateTimeOffset.UtcNow,20,"London","RBN",true,false,AlertOutcome.Dismissed)]
            };
            migrated.Write(saved);
            var current=Path.Combine(root,"BandForecast","profile-v1.json");
            var backup=Path.Combine(root,"backup.json");
            File.Copy(current,backup);
            migrated.Write(p);
            File.Copy(backup,current,true);
            var restored=ProfileStore.Open(root).Read();
            if(restored.Station!=saved.Station || restored.Favourites is not [{Grid:"JN18"}] ||
               restored.Reminders is not [var reminder] || reminder!=saved.Reminders[0] ||
               restored.History is not [{Metres:20,Outcome:AlertOutcome.Dismissed}] ||
               restored.Ft8 || restored.Rbn || restored.Noaa || test.Read()!=p)return 1;
            Console.WriteLine("PASS separate backup restore, qualification, favourites, history, reminders and feed choices");
            File.WriteAllText(current,"{broken");
            var damaged=ProfileStore.Open(root);
            damaged.Write(damaged.Read());
            if(damaged.Warning==null || File.ReadAllText(current)!="{broken")return 1;
            File.Copy(backup,current,true);
            if(ProfileStore.Open(root).Read().Station!=saved.Station)return 1;
            Console.WriteLine("PASS damaged settings survive fallback save and recovery on restart");
            Console.WriteLine("PASS Desktop settings and forecast integration (no GUI)");
            return 0;
        }
        int result=AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        return result!=0 ? result : Environment.ExitCode;
    }

    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            bool smoke = desktop.Args?.Contains("--smoke")==true;
            bool access=desktop.Args?.Contains("--access-check")==true;
            bool returns=desktop.Args?.Contains("--returns-check")==true;
            bool history=returns || desktop.Args?.Contains("--history-check")==true;
            bool live=desktop.Args?.Contains("--live-check")==true;
            var store=access || history || live || desktop.Args?.Any(a=>a is "--usability-test" or "--layout-check")==true ? ProfileStore.ForUsabilityTest()
                : smoke ? new ProfileStore(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()))
                : Voacap.PracticeOnly ? new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BandForecast-Practice"))
                : Voacap.Included ? new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BandForecast-Preview"))
                : Voacap.ExternalOnly ? new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BandForecast-Local"))
                : ProfileStore.Open(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Tartanleaf"));
            IPlacement placement = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") != null
                ? new CompositorPlacement() : new ScreenPlacement();
            if(access || history)
            {
                var station=new Station{Country="Canada"};
                var now=DateTimeOffset.UtcNow;
                var watch=new ReturnWatch(ReceptionRoute.For(station),now,true,station.Destination);
                var example=new AlertEntry(now,20,AlertEntry.DestinationLabel(station),"FT8",false,false,ReminderBands:[40],Watch:watch);
                var profile=store.Read() with {Station=station,Experimental=true,NeedsSetup=false,History=[example]};
                if(returns)
                {
                    var paris=new Favourite("Custom","Paris, France","JN18").Apply(station);
                    var berlin=new Favourite("Custom","Berlin, Germany","JO62").Apply(station);
                    var tokyo=new Favourite("Custom","Tokyo, Japan","PM95").Apply(station);
                    var missed=AlertEntry.BandReturn(now.AddHours(-1),paris,40,"FT8",20) with {Outcome=AlertOutcome.TimedOut};
                    AlertEntry Any(Station target,int age)=>new(now.AddHours(-age),20,AlertEntry.DestinationLabel(target),"RBN",false,false,
                        AlertOutcome.Dismissed,ReminderBands:[40],Returned:new ReturnNotice(now.AddHours(1-age),"RBN",
                            PreferredMode:"CW",ModeMatched:true,Route:ReceptionRoute.For(target)));
                    profile=profile with {History=[Any(berlin,3),Any(tokyo,5),missed]};
                }
                else if(history)
                {
                    var paris=new Favourite("Custom","Paris, France","JN18");
                    var saved=new AlertEntry(now.AddHours(-1),17,"Paris, France (JN18)","FT8",true,false,
                        AlertOutcome.TimedOut,FavouriteRoute:ReceptionRoute.For(paris.Apply(station)),
                        ListeningMode:station.Mode,ModeMatched:false);
                    var due=DateTimeOffset.FromUnixTimeSeconds((now.ToUnixTimeSeconds()/3600+2)*3600);
                    profile=profile with {History=[saved,example],Favourites=[paris],
                        Reminders=[new(40,example.Destination,due,false,watch.Route)]};
                }
                store.Write(profile);
            }
            if(live)store.Write(store.Read() with {Station=new Station{Country="Canada"},Experimental=true,NeedsSetup=false,
                Favourites=[new("Custom","Paris","JN18"),new("Custom","Atlanta","EM74"),new("DX")]});
            desktop.MainWindow = new Widget(store,placement,new SampleForecast(),smoke,access,history,live);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
