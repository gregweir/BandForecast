using BandForecast.Core;

internal static class AdviceChecks
{
    public static void Run(Action<bool,string> check)
    {
        var hour=new DateTimeOffset(2026,11,1,1,0,0,TimeSpan.FromHours(-4));
        var now=hour.AddMinutes(10);
        var values=new[]{Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.Weak,Outlook.First,Outlook.Possible,Outlook.Weak};
        double[] snr=[10,46,53,22,33,7,8];
        var plan=new ExperimentalPlan([new(hour,values)],[new(5,new double[7],snr)],50);
        BandActivity twenty=new(20,now,null),forty=new(40,null,now),fifteen=new(15,now,now);
        ListeningAdvice Advice(params BandActivity[] reports)=>
            ListeningAdvice.Compare(plan,0,now,reports,true,"SSB voice")!;
        check(!Advice(twenty).ModeMatched &&
            ListeningAdvice.Compare(plan,0,now,[twenty],true,"FT8")?.ModeMatched==true &&
            ListeningAdvice.Compare(plan,0,now,[forty],true,"CW")?.ModeMatched==false &&
            ListeningAdvice.Compare(plan,0,now,[forty with {Cw=now}],true,"CW")?.ModeMatched==true,
            "Route advice requires evidence for the selected mode on the suggested band");
        check(Advice(forty,twenty,fifteen) is {Cue:ListeningCue.FirstHeard,Metres:20} first &&
            first.Tip.Contains("Voice") && first.Title.Contains("FT8"),"first band overlap respects mode uncertainty");
        check(Advice(fifteen,forty) is {Cue:ListeningCue.AlternativeHeard,Metres:40} alt &&
            alt.Tip.Contains("7.180 MHz LSB") && alt.Title.Contains("RBN"),"forecast alternative precedes lower-ranked reports");
        check(ListeningAdvice.Compare(plan,0,now,[fifteen],true,"FT8") is {Cue:ListeningCue.OtherHeard} weak &&
            weak.Tip.Contains("21.074 MHz USB") && weak.Title.Contains("FT8 + RBN"),"weak band second listen uses selected mode");
        check(Advice(new BandActivity(60,null,now)) is {Cue:ListeningCue.OtherHeard} outside &&
            !outside.Tip.Contains("MHz") && outside.Title.Contains("outside"),"no unsupported dial outside model");
        check(Advice().Cue==ListeningCue.NoReports && Advice().Tip.Contains("still be open"),"silence is inconclusive");
        check(ListeningAdvice.Compare(null,0,now,[twenty],true,"CW")==null &&
            ListeningAdvice.Compare(plan,1,now,[twenty],true,"CW")==null &&
            ListeningAdvice.Compare(plan,0,now,[twenty],false,"CW")==null &&
            ListeningAdvice.Compare(plan,0,hour.AddHours(1),[twenty],true,"CW")==null &&
            ListeningAdvice.Compare(plan,0,hour.AddSeconds(-1),[twenty],true,"CW")==null,
            "no comparison for sample, future, disconnected or expired forecast hours");
        check(values[4]==Outlook.First && values[5]==Outlook.Possible && snr[2]==53,"forecast remains unchanged");
        snr[1]=snr[2]=25;
        snr[4]=15;
        check(Advice(forty).Cue==ListeningCue.FirstHeard && Advice(forty).Tip.Contains("weak"),"weak tied first stays qualified");
    }
}
