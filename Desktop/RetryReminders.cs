using Avalonia.Controls;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private RetryReminder[] Pending=>prefs.Reminders??[];

    private bool SaveReminders(RetryReminder[] items)
    {
        var updated=prefs with {Reminders=items.Length==0?null:items};
        store.Write(updated);
        if(store.Warning==null)prefs=updated;
        confirmClear=false;
        DrawHistory();
        return store.Warning==null;
    }

    private void CheckReminders(DateTimeOffset now)
    {
        if(Pending.Length==0 || notice!=null)return;
        var (due,remaining)=RetryReminder.Poll(Pending,now,noticeSessionStart);
        if(remaining.Length==Pending.Length)return;
        // Commit before showing, so the next tick or restart cannot replay it.
        if(!SaveReminders(remaining) || due.Length==0)return;
        var bands=due.Length==1?$"{due[0].Metres} m":"these bands";
        var destination=due[0].Destination;
        if(destination.Length>36)destination=destination[..35]+"…";
        ShowPopup($"Try {bands} from {destination}","Saved prediction  •  Experimental",false,null,due,now);
    }

    private void AddReminderChoice(StackPanel row,AlertEntry entry,ExperimentalPlan current,DateTimeOffset now)
    {
        var choice=RetryReminder.Create(entry,Station,current,now);
        if(choice==null)return;
        AddReminderButton(row,choice,at=>plan==current && choice==RetryReminder.Create(entry,Station,plan,at));
    }

    private void AddReminderButton(StackPanel row,RetryReminder choice,Func<DateTimeOffset,bool> stillCurrent)
    {
        if(Pending.FirstOrDefault(choice.SameBand) is {} existing)
        {
            row.Children.Add(Text($"Reminder set • {existing.Metres} m • {ReminderTime(existing)}. Cancel in Pending.",13,Accent,true));
            return;
        }
        var button=Btn("Remind me",()=>{
            var now=SessionNow;
            if(!prefs.Experimental || choice.DueUtc<=now || !stillCurrent(now))
            {
                ResetTime();RenderPage();return;
            }
            if(Pending.Any(choice.SameBand))return;
            var saved=SaveReminders(RetryReminder.Normalize([..Pending,choice]));
            FocusHistory(saved?$"Reminder set. {choice.Metres} metres from {choice.Destination}. {SpokenReminderTime(choice)}.":
                $"Could not save reminder. {store.Warning}");
        });
        Avalonia.Automation.AutomationProperties.SetName(button,$"Remind me about {choice.Metres} metres from {choice.Destination}. {SpokenReminderTime(choice)}.");
        row.Children.Add(Hint(button,"Save this route locally for one silent reminder. Keep BandForecast open."));
    }
}
