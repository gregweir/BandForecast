using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    // This opt-in belongs to the temporary listening session, never to the saved route.
    private ReturnWatch? originalWatch;
    // Keep the target after delivery to show that this one-time request has finished.
    private (ReceptionRoute Route,int Metres,string Mode)? originalAlertTarget;
    private TextBlock? originalAlertState;
    private Button? originalAlertButton;
    private TextBlock? originalAlertNote;
    private AlertTune? noticeTune;

    private void ShowListeningDashboard()
    {
        historyOpen=activityOpen=matchesOnly=confirmClear=rulesOpen=weatherOpen=guideOpen=resumeOpen=favouritesOpen=false;
        favouritePreview=null;
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
    }

    private Button OriginalBandButton(AlertTune tune,int original,Window? popup=null,Action? opened=null)
    {
        var label=$"Back to {original} m";
        var back=Btn(popup==null?label:$"{label} {tune.Mode}",()=>{
            if(!ReferenceEquals(tune,alertTune) || tune.OriginalMetres!=original)return;
            if(popup!=null)
            {
                if(opened==null || popup!=notice || noticeRoute!=ReceptionRoute.For(Station) ||
                    editing || pickingFavourite || setupOpen)return;
                opened();
                ShowListeningDashboard();
            }
            SelectListeningBand(new AlertTune(original,tune.Mode));
            RenderPage();
        },true);
        var name=$"Back to {original} m in {tune.Mode} on this route";
        if(popup!=null && AddReturnDial(back,original,tune.Mode) is {} dial)name+=$", {dial}";
        Avalonia.Automation.AutomationProperties.SetName(back,name);
        return Hint(back,"Show the original band on the planner. Your destination and mode stay the same. Tune your receiver yourself.");
    }

    private static string? AddReturnDial(Button back,int metres,string mode)
    {
        back.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
        var dial=Listening.ExampleDial(metres,mode);
        if(dial.Length==0)return null;
        var action=Stack(2);
        action.Children.Add(new TextBlock{Text=$"Back to {metres} m {mode}",FontSize=15,
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Center});
        action.Children.Add(new TextBlock{Text=dial,FontSize=20,FontWeight=Avalonia.Media.FontWeight.SemiBold,
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Center});
        back.Content=action;
        return dial;
    }

    private bool AlreadyWatching(int metres,string mode)=>PendingAlerts.Any(e=>
        e.Metres==metres && e.Watch!.RequiredMode==mode && e.Watch.OnRoute(e,Station));

    private void SyncOriginalAlert()
    {
        if(noticeTune!=null && !ReferenceEquals(noticeTune,alertTune))notice?.Close();
        originalAlertButton=null;
        originalAlertNote=null;
        originalAlertState=null;
        if(originalAlertTarget is {} target && (alertTune?.OriginalMetres!=target.Metres ||
            target.Route!=ReceptionRoute.For(Station) || target.Mode!=PlannerMode ||
            AlreadyWatching(target.Metres,PlannerMode)))
        {
            originalWatch=null;
            originalAlertTarget=null;
        }
    }

    private void AddOriginalAlert(StackPanel lines,AlertTune tune,int original,bool onBlue)
    {
        if(tune.Mode is not ("FT8" or "CW"))return;
        var state=originalAlertState=Text("",14,onBlue?Paint("FFFFFF"):Ink,true);
        originalAlertNote=Text("",13,onBlue?Paint("FFFFFF"):Ink);
        originalAlertButton=Btn("",()=>{
            if(state!=originalAlertState || !ReferenceEquals(tune,alertTune) || AlreadyWatching(original,tune.Mode))return;
            var now=SessionNow;
            var reports=CurrentReports(now);
            originalWatch=originalWatch==null?ReturnWatch.ForOriginalBand(original,tune.Mode,reports,now):null;
            originalAlertTarget=originalWatch==null?null:(originalWatch.Route,original,tune.Mode);
            SyncAlertTimer();
            UpdateOriginalAlert(reports,now);
        },true);
        lines.Children.Add(Pair(Hint(originalAlertButton,"One silent pop-up while you try other bands on this route. Returning to the original band or ending this selection cancels it. Alerts are at least 30 minutes apart."),state));
        lines.Children.Add(originalAlertNote);
    }

    private void UpdateOriginalAlert(CurrentRouteReports reports,DateTimeOffset? checkedAt=null)
    {
        if(originalAlertButton==null || originalAlertNote==null || originalAlertState==null || alertTune?.OriginalMetres is not int original)return;
        var label=$"{original} m {PlannerMode}";
        bool saved=AlreadyWatching(original,PlannerMode);
        originalAlertButton.IsVisible=!saved;
        bool sent=originalAlertTarget!=null && originalWatch==null;
        originalAlertState.IsVisible=!saved && originalAlertTarget!=null;
        originalAlertState.Text=sent?"Alert sent":"Alert set";
        originalAlertButton.Content=originalWatch!=null?$"Cancel {label} alert":
            sent?$"Alert again for {label}":$"Alert once when {label} returns";
        string message=saved?$"One-time alert already set for {label}.":
            originalWatch==null?"":OriginalWatchStatus(originalWatch,reports,checkedAt??SessionNow);
        originalAlertNote.Text=message;
        originalAlertNote.IsVisible=message.Length>0;
    }

    private string OriginalWatchStatus(ReturnWatch watch,CurrentRouteReports reports,DateTimeOffset now)
    {
        var (enabled,source)=watch.RequiredMode=="FT8"?(prefs.Ft8,"FT8"):(prefs.Rbn,"RBN");
        if(!enabled)return $"Paused. Turn on {source} in Heard recently.";
        if(!watch.Ready(reports,true))return $"Waiting for {source} reports to reconnect.";
        if(watch.WaitingForGap)return "Watching for a 15-minute gap, then a new matching report.";
        if(prefs.LastAlertUtc is {} last && MatchAlerts.IsQuiet(now,last))
        {
            var until=TimeZoneInfo.ConvertTime(last+MatchAlerts.Quiet,TimeZoneInfo.FindSystemTimeZoneById(Station.Zone));
            return $"Watching this route. Alerts are quiet until {until:HH:mm:ss}. A match must still be recent then.";
        }
        return "Watching this route. One alert when a new report matches both band and mode.";
    }

    private bool CheckOriginalAlert(DateTimeOffset now)
    {
        if(originalWatch==null || alertTune?.OriginalMetres is not int original || notice!=null || demoReports)return false;
        var reports=CurrentReports(now);
        var (pending,signal)=originalWatch.CheckBand(original,reports,now,prefs.LastAlertUtc,true);
        if(signal==null)
        {
            originalWatch=pending;
            UpdateOriginalAlert(reports,now);
            return false;
        }
        var entry=AlertEntry.BandReturn(now,Station,original,PlannerMode,alertTune.Metres);
        var updated=prefs with {LastAlertUtc=now,History=entry.Prepend(prefs.History)};
        store.Write(updated);
        if(store.Warning!=null)
        {
            if(originalAlertNote!=null)originalAlertNote.Text=store.Warning;
            return true;
        }
        prefs=updated;
        originalWatch=null;
        confirmClear=false;
        DrawHistory();
        SyncAlertTimer();
        UpdateOriginalAlert(reports);
        ShowPopup($"{PlannerMode} heard again on {original} m",
            $"Nearby receivers heard signals from {Station.Target().Name}. Your reception may differ.",
            false,entry.When,returned:signal);
        return true;
    }
}
