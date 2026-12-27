using Avalonia.Controls;
using Avalonia.LogicalTree;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool wakeSpeechCheck;
    private int wakeSpeechAttempts;

    // Only reachable via --smoke, with an isolated profile and no feed subscriptions.
    private async Task CheckWakeDelivery()
    {
        var physical=Environment.GetCommandLineArgs().Contains("--physical");
        wakeSpeechCheck=OperatingSystem.IsWindows() &&
            Environment.GetCommandLineArgs().Contains("--wake-speech");
        var background=wakeSpeechCheck && Environment.GetCommandLineArgs().Contains("--wake-background");
        var lostBackground=false;
        var checkingFocus=false;
        using var session=OperatingSystem.IsWindows()?new WindowsNoticeSession(this):null;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
        async Task Until(Func<bool> condition)
        {
            while(!condition())await Task.Delay(150,timeout.Token);
        }
        void Log(string message)=>Console.WriteLine($"{DateTimeOffset.UtcNow:O} {message}");
        Title="BandForecast — local wake test";
        testAlert=true;
        if(wakeSpeechCheck)
        {
            var instruction=physical?"Press Win+L when ready.":"Simulated wake. Stay signed in.";
            var focus=background?"Keep the separate Background test window in front.":"Keep this window in front.";
            Content=new TextBlock{Text=$"Screen reader test  •  Local examples only\n\n{focus} {instruction}\nListen for an alert and a reminder.\n\nPredictions are experimental.",
                Margin=new Avalonia.Thickness(24),TextWrapping=Avalonia.Media.TextWrapping.Wrap};
            if(background)
            {
                Activated+=(_,_)=>{
                    if(checkingFocus)lostBackground=true;
                    Log("BandForecast activated");
                };
                Deactivated+=(_,_)=>Log("BandForecast deactivated");
            }
            if(!background)Activate();
        }
        if(session!=null)
        {
            await Until(session.Ready);
            if(background)
            {
                WindowState=WindowState.Minimized;
                await Until(()=>!IsActive && WindowState==WindowState.Minimized);
                Log("Minimized for background check");
            }
            Log("Windows display and session ready");
        }
        bool available=false;
        if(physical && session==null)throw new PlatformNotSupportedException();
        StartNoticeSession(()=>physical?session!.Ready():available);
        if(physical)await Until(()=>!session!.Ready());
        Log("Holding test notifications");
        checkingFocus=background;
        var now=SessionNow;
        ShowPopup("Try 20 m now • FT8","Simulated reception. Predictions are experimental.",false,null,
            returned:new BandActivity(20,now,null));
        if(!SaveReminders([new RetryReminder(40,"Test destination",now,false)]))
            throw new InvalidOperationException("Test reminder save failed");
        CheckReminders(now);
        CheckReminders(now);
        if(notice!=null || wakeNotices.Count!=2 || Pending.Length!=0)
            throw new InvalidOperationException("Wrong number of held notifications");
        if(physical)await Until(session!.Ready);
        else
        {
            await Task.Delay(13000);
            if(notice!=null || wakeNotices.Count!=2)throw new InvalidOperationException("Early delivery");
            available=true;
        }
        Log($"Desktop ready for delivery, active={IsActive}");
        foreach(var kind in new[]{"alert","reminder"})
        {
            await Until(()=>notice!=null);
            var popup=notice!;
            if(background && (IsActive || popup.IsActive || WindowState!=WindowState.Minimized))
                lostBackground=true;
            if(!popup.IsVisible || popup.Title!="BandForecast "+kind ||
               !popup.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("station time")==true))
                throw new InvalidOperationException("Wrong wake popup");
            Log($"Visible {kind}, queued={wakeNotices.Count}, active={IsActive}, state={WindowState}");
            if(!physical && !wakeSpeechCheck && kind=="alert")
            {
                available=false;
                ((TestSessionClock)sessionClock).AdvanceHour();
                await Task.Delay(13000);
                if(notice!=popup)throw new InvalidOperationException("Alert expired during second lock");
                available=true;
            }
            if(!physical && !wakeSpeechCheck)
            {
                var labels=popup.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text??"").ToArray();
                if(!labels.Any(t=>t.Contains("Conditions may have changed")) ||
                   labels.Any(t=>t.Contains("Try ") || t.Contains("last 15 min")))
                    throw new InvalidOperationException("Outdated advice after a long sleep");
                Log("Earlier message verified for "+kind);
            }
            await Until(()=>notice!=popup);
            Log("Closed "+kind);
            if(background)Log($"After {kind}, active={IsActive}, speech pending={pendingSpeech.Count>0}, attempts={wakeSpeechAttempts}");
        }
        checkingFocus=false;
        await Task.Delay(2200);
        CheckReminders(SessionNow);
        if(notice!=null || wakeNotices.Count!=0 || wakeTimer.IsEnabled || Pending.Length!=0)
            throw new InvalidOperationException("Duplicate delivery");
        Log("PASS visual popups only: one alert, one reminder, no replay");
        if(background)
        {
            if(lostBackground || wakeSpeechAttempts!=2 || pendingSpeech.Count!=0)
                throw new InvalidOperationException("Expected two background events with focus unchanged");
            Log($"Return to BandForecast now, active={IsActive}, attempts={wakeSpeechAttempts}");
            // For the physical check the operator chooses when to come back.
            if(!physical)
            {
                await Task.Delay(800);
                WindowState=WindowState.Normal;
                Activate();
            }
            await Until(()=>IsActive);
            Log("Foreground restored");
            await Task.Delay(23000);
        }
        if(wakeSpeechCheck)
        {
            await Task.Delay(4000);
            Log($"Notification attempts={wakeSpeechAttempts}, speech pending={pendingSpeech.Count>0}. Verify reader output separately.");
            if(background && (wakeSpeechAttempts!=2 || pendingSpeech.Count!=0))
                throw new InvalidOperationException("Background events repeated on return");
        }
        Close();
    }
}
