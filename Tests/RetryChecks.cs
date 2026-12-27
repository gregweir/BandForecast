using BandForecast.Core;

internal static class RetryChecks
{
    public static void Run(Action<bool,string> check)
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var now=new DateTimeOffset(2026,11,1,4,0,0,TimeSpan.Zero);
        RetryReminder[] sleeping=[new(40,"London",now,false),new(40,"London",now,false),
            new(20,"Paris",now.AddMinutes(1),false),new(10,"Berlin",now.AddHours(-1),false)];
        var firstWake=RetryReminder.Poll(sleeping,now.AddMinutes(40),now.AddMinutes(-1));
        var nextWake=RetryReminder.Poll(firstWake.Remaining,now.AddMinutes(41),now.AddMinutes(-1));
        check(firstWake.Due is [{Metres:40}] && nextWake.Due is [{Metres:20}] &&
            nextWake.Remaining.Length==0 && RetryReminder.Poll(sleeping,now.AddMinutes(40)).Due.Length==0,
            "sleeping reminders delivered once per destination, excluding expired items from earlier sessions");
        var home=new Station{Destination="Custom",CustomName="Halifax",CustomGrid="FN84",DistanceKm=900};
        var savedPlaces=Favourite.Normalize([null,new("Invalid"),new("Regional",Km:-1),new("Custom","Invalid","ZZ99"),
            Favourite.From(home),new("Custom"," halifax ","fn84"),new("Custom","Halifax","IO93"),
            new("Custom","Dartmouth","FN84"),new("Regional",Km:800),new("DX"),Favourite.From(home with {Destination="Nearby"})]);
        check(savedPlaces.Length==6 && savedPlaces[1].Apply(home)==(home with {CustomGrid="IO93"}) &&
            savedPlaces[3].Apply(home)==(home with {Destination="Regional",DistanceKm=800}) &&
            savedPlaces[4].Apply(home)==(home with {Destination="DX"}) &&
            savedPlaces[5].Apply(home)==(home with {Destination="Nearby"}),
            "favourites ignore invalid entries and duplicates, preserve distinct towns and unrelated settings");
        var london=TownLookup.Find(" london ");
        check(london[0] is { Country:"United Kingdom",SuggestedZone:"Europe/London" } &&
            london.Any(t=>t is { Country:"Canada",SuggestedZone:"America/Toronto" }) &&
            london.Any(t=>t is { Country:"United States",SuggestedZone:"America/New_York" }) &&
            Station.Countries.Contains("United Kingdom") && Station.Classes("United Kingdom").SequenceEqual(["Listen only"]),
            "town country and time zone are independent of the computer and do not grant privileges");
        check((london[0] with {Zone="Unknown/Invalid"}).SuggestedZone==null &&
            TownLookup.Find("Altamirano").Where(t=>t.Grid=="EK36").Select(t=>t.Zone).Distinct().Count()==2,
            "unknown time zones require manual choice and same-grid zone alternatives survive");
        check(london[0].Grid=="IO91" && london.Any(t=>t.Region=="Ontario, Canada" && t.Grid=="EN92") &&
            london.Any(t=>t.Region=="Ohio, United States"),"same-name cities across countries");
        check(TownLookup.Find("Montreal").First().Grid=="FN35" &&
            TownLookup.Find("MONTRÉAL").First().Grid=="FN35" &&
            TownLookup.Find("Halifax").First().Grid=="FN84" &&
            TownLookup.Find("Sydney").First().Grid=="QF56","offline accented names and hemisphere conversion");
        check(TownLookup.Find("...").Count==0 && TownLookup.Find("xyznonexistenttown").Count==0,
            "unknown places never supply a default grid");
        check(FirstListening.TryGrid(" fn84tl ",out var clean) && clean=="FN84TL" &&
            FirstListening.TryGrid("FN02",out _) && !FirstListening.TryGrid("ZZ12",out _) &&
            !FirstListening.TryGrid("FN84XY",out _) && !FirstListening.TryGrid("",out _),
            "first setup accepts only valid four or six character grids");
        check(FirstListening.FirstRoute(new Station(),now)?.Destination=="DX" &&
            FirstListening.FirstRoute(new Station{Grid="IO91wm"},now)?.Destination=="Regional" &&
            FirstListening.FirstRoute(new Station{Grid="QF56"},now)?.Destination=="Regional" &&
            FirstListening.FirstRoute(new Station{Grid="EQ00"},now)==null,
            "setup offers supported London or regional path and respects latitude limits");
        check(FirstListening.Clock(zone.Id,now.AddHours(1)).Contains("01:00   •   UTC-04:00") &&
            FirstListening.Clock(zone.Id,now.AddHours(2)).Contains("01:00   •   UTC-05:00"),
            "setup local time preview distinguishes repeated hours");
        ExperimentalPlan Make(DateTimeOffset start)
        {
            var hours=Enumerable.Range(0,24).Select(i=>new Hour(TimeZoneInfo.ConvertTime(start.AddHours(i),zone),
                [Outlook.First,Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak])).ToArray();
            var readings=hours.Select(h=>new MonthlyHour(h.Local.UtcDateTime.Hour,new double[7],[0,0,0,0,0,0,70])).ToArray();
            return new(hours,readings,50);
        }
        var plan=Make(now);
        var destination=Make(now);
        check(RetryWindow.ForDestination(destination,now)==null,"no favourite retry needed when promising now");
        foreach(var reading in destination.Readings)reading.SnrDb[6]=25;
        destination.Readings[3].SnrDb[1]=24;
        check(RetryWindow.ForDestination(destination,now)==null &&
            RetryWindow.ForDestination(null,now)==null,"no favourite retry for a flat route or sample data");
        destination.Readings[23].SnrDb[6]=39;
        check(RetryWindow.ForDestination(destination,now)==new RetryWindow(0,23,24,true),
            "weak favourite offers a strictly stronger hour up to the end of the plan");
        void FirstAt(int index,int row,double level)
        {
            destination.Readings[index].SnrDb[ExperimentalPlan.Column(row)]=level;
            destination.Hours[index].Values[0]=Outlook.Weak;
            destination.Hours[index].Values[row]=Outlook.First;
        }
        FirstAt(1,5,ExperimentalPlan.ReferenceDb);
        FirstAt(4,4,65);
        var firstOpening=RetryWindow.ForDestination(destination,now.AddMinutes(55));
        var target=new Station{Destination="Custom",CustomGrid="IO93",CustomName="Halifax"};
        var favourite=RetryReminder.ForFavourite(target,"Halifax (IO93)",destination,now.AddMinutes(55),out var suggested)!;
        check(suggested==firstOpening && favourite is {Metres:40,Weak:false} &&
            favourite.DueUtc==now.AddHours(1) && favourite.DueUtc.Offset==TimeSpan.Zero &&
            favourite.Route==ReceptionRoute.For(target) && RetryReminder.ForFavourite(target,"Halifax (IO93)",
                destination,now.AddHours(1),out _)==null,
            "favourite reminder follows the proposed band, saved route and exact UTC window across DST");
        check(RetryReminder.Normalize([favourite,favourite,favourite with {Route=ReceptionRoute.For(home)}]).Length==2 &&
            RetryReminder.Poll([favourite],favourite.DueUtc.AddMinutes(15)).Due.Length==0,
            "favourite reminders deduplicate per route and expire after 15 minutes");
        check(firstOpening==new RetryWindow(5,1,2,false) &&
            firstOpening.TimeLabel(destination,zone).Contains("-04:00") &&
            firstOpening.TimeLabel(destination,zone).Contains("-05:00"),
            "favourite uses earliest promising band before a later peak and disambiguates repeated hours");
        FirstAt(2,5,50);
        check(RetryWindow.ForDestination(destination,now)==new RetryWindow(5,1,3,false) &&
            RetryWindow.ForDestination(destination,now.AddHours(1))==null &&
            RetryWindow.ForDestination(destination,now.AddMinutes(-1))==null,
            "favourite window ends at first gap and expired or future plans provide no time");
        var col=ExperimentalPlan.Column(4);
        plan.Readings[1].SnrDb[col]=ExperimentalPlan.ReferenceDb;
        plan.Readings[5].SnrDb[col]=60;
        var hit=RetryWindow.Find(plan,20,now.AddMinutes(50))!;
        check(hit==new RetryWindow(4,1,2,false),"retry picks first eligible hour for missed band, independent of overall winner");
        var time=hit.TimeLabel(plan,zone);
        check(time.Contains("-04:00") && time.Contains("-05:00"),"retry distinguishes repeated local hour");
        var spring=new DateTimeOffset(2026,3,8,5,0,0,TimeSpan.Zero);
        var springText=hit.TimeLabel(Make(spring),zone);
        check(springText.Contains("01:00") && springText.Contains("03:00"),"retry skips nonexistent local hour");
        var missed=new AlertEntry(now.AddDays(-1),20,"London, UK","FT8",true,false);
        var reminder=RetryReminder.Create(missed,new Station(),plan,now)!;
        check(reminder.DueUtc==now.AddHours(1) && reminder.DueUtc.Offset==TimeSpan.Zero &&
            RetryReminder.Create(missed,new Station{Destination="Regional"},plan,now)==null &&
            RetryReminder.Create(missed,new Station(),null,now)==null,"reminder uses exact UTC hour, same destination and experimental plan");
        check(reminder.Countdown(now)=="Next reminder in 1 hr" &&
            reminder.Countdown(now.AddSeconds(-1))=="Next reminder in 1 hr 1 min" &&
            reminder.Countdown(now.AddMinutes(59))=="Next reminder in 1 min" &&
            reminder.Countdown(now.AddMinutes(59).AddSeconds(1))=="Reminder in under a minute" &&
            reminder.Countdown(reminder.DueUtc)=="Reminder due now" &&
            reminder.Countdown(reminder.DueUtc.AddSeconds(5))=="Reminder due now",
            "countdown rounds up, handles the final minute and never goes negative");
        foreach(var transition in new[]{now,spring})
        {
            var localStart=TimeZoneInfo.ConvertTime(transition.AddHours(1),zone);
            var localEnd=TimeZoneInfo.ConvertTime(transition.AddHours(2),zone);
            check((reminder with {DueUtc=localEnd}).Countdown(localStart)=="Next reminder in 1 hr",
                "countdown uses elapsed time across daylight saving transitions");
        }
        var second=reminder with {Metres=40};
        var other=reminder with {Destination="Other"};
        var later=reminder with {Metres=15,DueUtc=now.AddHours(2)};
        var saved=RetryReminder.Normalize([reminder,reminder,reminder with {DueUtc=now.AddHours(3)},second,other,later]);
        var early=RetryReminder.Poll(saved,now.AddMinutes(59));
        var first=RetryReminder.Poll(early.Remaining,reminder.DueUtc);
        var next=RetryReminder.Poll(first.Remaining,reminder.DueUtc.AddMinutes(1));
        check(saved.Length==4 && early.Due.Length==0 && first.Due.SequenceEqual([reminder,second]) &&
            next.Due.SequenceEqual([other]) && next.Remaining.SequenceEqual([later]),
            "reminders group simultaneous bands, suppress duplicate entries and keep distinct routes");
        var late=RetryReminder.Poll(saved,reminder.DueUtc.AddMinutes(15));
        check(late.Due.Length==0 && late.Remaining.SequenceEqual([later]) &&
            RetryReminder.Poll(first.Remaining,reminder.DueUtc.AddHours(1)).Due.SequenceEqual([later]),
            "late reminders expire and repeated local hour stays distinct");
        plan.Readings[0].SnrDb[col]=57;
        check(RetryReminder.Create(missed,new Station(),plan,now)==null,"no reminder for a window already underway");
        check(RetryWindow.Find(plan,20,now)==new RetryWindow(4,0,2,false),"ongoing window starts now and stops at first gap");
        check(RetryWindow.Find(plan,10,now)==new RetryWindow(0,0,24,false),"window stops at planner horizon");
        check(RetryWindow.Find(plan,40,now)==null,"flat weak band gets no invented improvement");
        plan.Readings[23].SnrDb[1]=15;
        check(RetryWindow.Find(plan,40,now)==new RetryWindow(5,23,24,true),"weaker last hour stays qualified");
        check(RetryWindow.Find(plan,20,now.AddHours(1))==null && RetryWindow.Find(plan,20,now.AddSeconds(-1))==null &&
            RetryWindow.Find(null,20,now)==null && RetryWindow.Find(plan,60,now)==null,
            "no stale, sample or unsupported retry times");
        var past=new AlertEntry(now.AddDays(-5),20,"London, UK","FT8",true,false);
        check(past.SameLabel(new()) && !past.SameLabel(new Station{Destination="Regional"}),
            "different destination cannot borrow current plan");
    }
}
