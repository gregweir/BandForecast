using Avalonia.Controls;
using Avalonia.VisualTree;
using BandForecast.Core;
using System.Text;

namespace BandForecast;

internal sealed partial class Widget
{
    // --smoke --outage-check. No network listeners, power transitions or OS clock changes.
    private async Task CheckOutage(Action refreshClock)
    {
        var clock=(TestSessionClock)sessionClock;
        clock.Advance(TimeSpan.FromMinutes(38));
        bool unlocked=true;
        testAlert=true;
        StartNoticeSession(()=>unlocked);
        setupOpen=false;
        prefs=prefs with {Station=new Station{Mode="CW"},NeedsSetup=false,Expanded=true};
        ResetTime();
        RenderPage();
        await Task.Delay(500);
        var before=SessionNow;
        var next=DateTimeOffset.FromUnixTimeSeconds((before.ToUnixTimeSeconds()/3600+1)*3600);
        void Verify(bool result,string label)
        {
            if(!result)throw new InvalidOperationException(label);
            Console.WriteLine($"PASS simulated UTC {SessionNow:HH:mm:ss} {label}");
        }
        string Heading()=>this.GetVisualDescendants().OfType<TextBlock>()
            .Single(t=>t.Text?.StartsWith("THIS HOUR   /")==true).Text!;
        var firstHeading=Heading();
        Console.WriteLine(firstHeading);
        void Dismiss()
        {
            var button=notice!.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Dismiss");
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        var ftStation=Station with {Mode="FT8"};
        var ftAlerts=new MatchAlerts();
        Ft8Window Digital()
        {
            var data=new Ft8Window();
            var payload=Encoding.UTF8.GetBytes($$$"""{"sq":90,"md":"FT8","f":14075000,"t":{{{SessionNow.ToUnixTimeSeconds()}}},"sl":"IO91","rl":"FN84"}""");
            if(!data.Add(payload,SessionNow))throw new InvalidOperationException("Missing test FT8 report");
            return data;
        }
        HamQth Beacon()=>HamQth.Parse("""
            {"locations":[{"call":"TX","grid":"IO91","source":"callbook"},{"call":"RX","grid":"FN84","source":"skimmer"}],
             "spots":[{"dxcall":"TX","band":"20M","freq":14017,"mode":"CW","age":2,"skimmers":[{"call":"RX"}]}]}
            """u8.ToArray(),SessionNow,SessionNow);
        ExperimentalPlan Forecast()=>new([new(DateTimeOffset.FromUnixTimeSeconds(SessionNow.ToUnixTimeSeconds()/3600*3600),
            [Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak,
            Outlook.First,Outlook.Possible,Outlook.Weak])],[new(SessionNow.Hour,new double[7],[9,48,55,20,15,8,12])],50);
        bool FtMatch(Ft8Window? digital)=>ftAlerts.Check(SessionNow,before,ftStation,Forecast(),0,digital,null,true)!=null;
        void Feed(HamQth? reading)
        {
            // Enable the injected snapshot only for the synchronous route decision.
            snapshot=reading;
            plan=Forecast();
            prefs=prefs with {Rbn=true,RouteModeOnly=true};
            CheckCurrentRoute(SessionNow);
            prefs=prefs with {Rbn=false};
            plan=null;
        }
        var oldFt=Digital();
        var oldRbn=Beacon();
        Feed(oldRbn);
        await Task.Delay(350);
        Verify(notice is {IsVisible:true} && prefs.History is [{Metres:20}],"initial 20 m CW popup and history");
        Verify(ftAlerts.Check(SessionNow,null,ftStation,Forecast(),0,oldFt,null,true)!=null,"initial FT8 match");
        Dismiss();
        var reminder=new RetryReminder(40,"Test destination",next,false);
        Verify(SaveReminders([reminder,reminder]),"duplicate reminder input saved");
        selected=3;
        RenderPage();
        unlocked=false;
        Feed(null);
        FtMatch(null);
        clock.Advance(TimeSpan.FromMinutes(36));
        refreshClock();
        refreshClock();
        await Task.Delay(1200);
        var heading=Heading();
        Console.WriteLine(heading);
        var local=TimeZoneInfo.ConvertTime(next,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
        Verify(heading!=firstHeading && heading.Contains($"{local:ddd HH:mm}") && selected==0 &&
            start.ToUnixTimeSeconds()/3600==next.ToUnixTimeSeconds()/3600,"planner rolled to the correct station hour");
        Verify(notice==null && wakeNotices.Count==1 && Pending.Length==0,"one reminder held while locked");
        Feed(oldRbn);
        Verify(!oldRbn.IsFresh(SessionNow) && oldFt.Recent(SessionNow).Length==0 && !FtMatch(oldFt) &&
            notice==null && wakeNotices.Count==1 && prefs.History?.Length==1,"old reports expired and no stale popup");
        unlocked=true;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while(notice==null)await Task.Delay(100,timeout.Token);
        Verify(showingReminder && notice.IsVisible && wakeNotices.Count==0 &&
            notice.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("Conditions may have changed")==true),
            "one overdue reminder labelled as earlier after unlock");
        Dismiss();
        refreshClock();
        Feed(new HamQth(SessionNow,[]));
        Verify(!FtMatch(new Ft8Window()) && notice==null && !MatchAlerts.IsQuiet(SessionNow,prefs.LastAlertUtc),
            "empty reconnect after cooldown without replay");
        var recovered=Beacon();
        var digital=Digital();
        Verify(new MatchAlerts().Check(SessionNow,null,ftStation,Forecast(),0,digital,null,true)!=null &&
            new MatchAlerts().Check(SessionNow,null,Station,Forecast(),0,null,recovered,true)!=null,
            "fresh FT8 and CW reports both match independent controls");
        for(int i=0;i<6;i++)
        {
            Feed(recovered);
            if(FtMatch(digital) || notice!=null)throw new InvalidOperationException("Repeated opening");
            clock.Advance(TimeSpan.FromSeconds(5));
        }
        Verify(prefs.History?.Length==1 && wakeNotices.Count==0 && Pending.Length==0,
            "six reconnect checks with no duplicate alert or reminder");
        for(int i=0;i<61;i++)
        {
            Feed(new HamQth(SessionNow,[]));
            if(FtMatch(new Ft8Window()) || notice!=null)throw new InvalidOperationException("Quiet feed alert");
            clock.Advance(TimeSpan.FromSeconds(15));
        }
        Feed(Beacon());
        await Task.Delay(350);
        Verify(FtMatch(Digital()) && notice is {IsVisible:true} && prefs.History?.Length==2,
            "new opening alerts after monitored quiet interval");
        Dismiss();
        Close();
    }
}
