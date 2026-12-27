using BandForecast.Core;
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
var spotFile=Path.GetTempFileName();
try
{
    const string message="DX de TEST1-#: 14025.1 TEST2 CW 8 dB 23 WPM CQ 2359Z\n";
    File.WriteAllText(spotFile,message);
    using var log=new SpotLog(spotFile);
    var now=DateTimeOffset.Parse("2026-12-24T00:02:00Z");
    Check(log.Poll(now).Count==0,"skip old cluster log");
    File.AppendAllText(spotFile,message+message+"DX de TEST3-#: 7074.5 TEST4 FT8");
    var spot=log.Poll(now).Single();
    Check(spot.Utc==now.AddMinutes(-3) && spot.Band==20 && spot.Hz==14025100,"midnight, duplicates and partial line");
    File.AppendAllText(spotFile," -9 dB 0001Z\n"+message.Replace("2359","0003")+message.Replace("2359","2347")+
        message.Replace("14025","15000")+message.Replace("2359","2460")+new string('x',300)+message);
    var list=log.Poll(now.ToOffset(TimeSpan.FromHours(-5)));
    Check(list.Count==2 && list[0].Mode=="FT8" && list[0].Band==40,"UTC, stale, future, malformed and out of band");
    Check(log.Poll(now.AddMinutes(15)).Count==0,"silent log expires");
    File.WriteAllText(spotFile,"");
    try {log.Poll(now);throw new Exception("Truncation missed");}
    catch(IOException){Check(true,"truncated log stops");}
}
finally { File.Delete(spotFile); }
var sample=new Ft8Window();
var ftNow=DateTimeOffset.FromUnixTimeSeconds(1795388500);
var packet="""{"sq":75156832672,"f":14075528,"md":"FT8","t":1795388499,"t_tx":1795388475}"""u8.ToArray();
var area=new Ft8Area("fn84TL");
Check(area.Topic=="pskr/filter/v2/+/FT8/+/+/+/FN84/+/+" && new Ft8Area("FN84").Topic==area.Topic,"FT8 only shares the four-character receiver area");
foreach(var invalid in new[]{"","FN8+","FN84/#","FN84+#","AA##"})
    try { _=new Ft8Area(invalid);throw new Exception("Invalid FT8 scope accepted"); }catch(FormatException){}
var localFt=new Ft8Window(area);
Check(!localFt.Add(packet,ftNow),"Missing receiver location excluded");
foreach(var receiver in new[]{"FN85","FN84+","FN84","fn84tl","FN84TL27"})
{
    var body=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{rl=receiver,sl="IO91",sq=receiver.Length,f=7075000,md="FT8",t=1795388499});
    Check(localFt.Add(body,ftNow)==(receiver is "FN84" or "fn84tl" or "FN84TL27"),"Scoped FT8 receiver "+receiver);
}
Check(localFt.Recent(ftNow).Length==3 && localFt.Recent(ftNow.AddMinutes(15)).Length==0,"Scoped FT8 expiry");
Check(sample.Add(packet,ftNow) && !sample.Add(packet,ftNow),"FT8 duplicate sequence");
Check(sample.Recent(ftNow).Single()==new SpotReport(20,"FT8",14075528,ftNow.AddSeconds(-25)),"FT8 uses transmission timestamp");
Check(sample.Add("""{"sq":2,"f":7075000,"md":"FT8","t":1795388499}"""u8.ToArray(),ftNow),"FT8 receiver time fallback");
foreach(var badSpot in new[]{"{","[]","{}","""{"sq":3,"f":7075000,"md":"FT4","t":1795388499}""",
    """{"sq":4,"f":7075000,"md":"FT8","t":1795387600}""",
    """{"sq":5,"f":7075000,"md":"FT8","t":1795388501}""",
    """{"sq":6,"f":9999999,"md":"FT8","t":1795388499}"""})
    Check(!sample.Add(System.Text.Encoding.UTF8.GetBytes(badSpot),ftNow),"FT8 invalid, wrong mode, stale, future or outside bands");
Check(sample.Recent(ftNow.AddSeconds(875)).Length==1 && sample.Recent(ftNow.AddMinutes(15)).Length==0,"FT8 expiry");
RouteChecks.Run(Check);
AdviceChecks.Run(Check);
AlertChecks.Run(Check);
RetryChecks.Run(Check);
var rbnTime=new DateTimeOffset(2026,12,24,0,1,0,TimeSpan.Zero);
RbnChecks.Run(Check,rbnTime);
var rbnJson="""
{"spots":[
 {"band":"20M","freq":14025.1,"age":899,"mode":"CW"},
 {"band":"40M","freq":7012.5,"age":92,"mode":"CW","skimmers":[{"call":"TEST1"},{"call":"TEST2"}]},
 {"band":"20M","freq":14025.1,"age":900,"mode":"CW"},
 {"band":"20M","freq":14025.1,"age":-1,"mode":"CW"},
 {"band":"40M","freq":14025.1,"age":1,"mode":"CW"},
 {"band":"20M","freq":14025.1,"age":2,"mode":"bad"},null,{}]}
"""u8.ToArray();
var live=HamQth.Parse(rbnJson,rbnTime,rbnTime);
Check(live.Signals.Count==2 && live.Signals[0]==new SpotReport(40,"CW",7012500,rbnTime.AddSeconds(-92)),"HamQTH UTC, one signal across receivers, malformed and expired rows");
Check(live.Recent(rbnTime.AddSeconds(1)).Length==1 && live.Recent(rbnTime.AddMinutes(3)).Length==0,"HamQTH signal and snapshot expiry");
Check(HamQth.Parse("""{"spots":[]}"""u8.ToArray(),rbnTime,rbnTime).Signals.Count==0,"quiet feed");
foreach(var skew in new[]{-180,45})
{
    try {HamQth.Parse(rbnJson,rbnTime.AddSeconds(skew),rbnTime);throw new Exception("wrong server time accepted");}
    catch(InvalidDataException){Check(true,"reject old or future HamQTH response");}
}
RuleChecks.Run(Check);
await ComparisonChecks.Run(Check);
AntennaChecks.Run(Check);
var grid = Point.Grid("fn84TL");
Check(Math.Abs(grid.Lat-44.48)<0.01 && Math.Abs(grid.Lon+62.375)<.01,"grid centre");
Check(Point.Grid("AA00") == new Point(-89.5,-179),"4 character grid");
foreach(var bad in new[]{"","AA","AA0A","SS00","AA00YY","AA00a"})
{
    try { Point.Grid(bad); throw new Exception("Invalid locator accepted"); } catch(FormatException) {}
}
Check(new Point(0,179).To(new(0,-179)) is {Km: >221 and <223, Bearing:90},"date line");
Check(grid.To(grid).Bearing==null && new Point(0,0).To(new(0,180)).Bearing==null,"undefined bearings");
Check(Math.Abs(grid.To(grid.Offset(1000,270)).Km-1000)<.01,"regional distance");
Check(CountryHint.For("FN02").StartsWith("Border") && new Station().Country=="Unconfirmed","no automatic confirmation");
Check(CountryHint.For("FN25").StartsWith("Border") && CountryHint.For("DN48").StartsWith("Border"),"border and parallel touch");
Check(CountryHint.For("fn25dj").StartsWith("Likely Canada") && CountryHint.For("DO33").StartsWith("Likely Canada"),"Canadian inland cells");
Check(CountryHint.For("FN02aa").StartsWith("Likely United States") && CountryHint.For("DM79").StartsWith("Likely United States"),"US inland cells");
Check(CountryHint.For("FN84").StartsWith("Near") && CountryHint.For("CM87WK").StartsWith("Near"),"coast needs confirmation");
Check(CountryHint.For("IO91").StartsWith("No country") && CountryHint.For("FN").StartsWith("Enter"),"unknown and incomplete grids");
Check(!Station.Classes("Canada").Contains("General"),"country-dependent qualification");
var provider = new SampleForecast();
var s = new Station { Zone="America/New_York" };
var fall = provider.Hours(new DateTimeOffset(2026,11,1,4,33,0,TimeSpan.Zero),s);
Check(fall.Count==24 && fall[1].Local.Hour==1 && fall[2].Local.Hour==1 && fall[1].Local.Offset!=fall[2].Local.Offset,"DST repeat");
var spring = provider.Hours(new DateTimeOffset(2026,3,8,5,0,0,TimeSpan.Zero),s);
Check(spring[2].Local.Hour==3 && spring[23].Local-spring[0].Local==TimeSpan.FromHours(23),"DST skip");
Check(spring.All(h=>h.Values.Skip(4).All(v=>v==Outlook.Unrated)),"special bands never ranked");
Check(SampleForecast.Bands[4].Range.Split('•').Length==5,"60 m remains disjoint");
Check(provider.Hours(DateTimeOffset.UtcNow,s with {Destination="Nearby"}).All(h=>h.Values.All(v=>v==Outlook.Unrated)),"nearby unrated");
Check(SampleForecast.Next(fall,0) is {Index:5,End:8},"next window");
Check(SampleForecast.Next(fall,23)==null,"stop at chart horizon");
await WeatherTests.Run(Check);
var path=MonthlyPath.Incoming(new Station(),2026,7,50);
Check(path.Transmitter.Lon<0 && path.Transmitter.Lon> -1 && path.Receiver==Point.Grid(new Station().Grid),"incoming path uses remote transmitter");
foreach(var badPath in new[]{path with {Month=13},path with {Sunspots=251},path with {Watts=0},
    path with {Receiver=path.Transmitter},path with {Receiver=new Point(67,40)},path with {Receiver=new Point(double.NaN,1)}})
{
    try{badPath.Validate();throw new Exception("Out-of-scope path accepted");}catch(ArgumentException){}
}
Check(true,"scenario and geographic guards");
foreach(var (km,reason) in new[]{(499,"too short"),(10001,"too long")})
{
    var edge=path with {Transmitter=path.Receiver.Offset(km,90)};
    try{edge.Validate();throw new Exception("Out-of-range alert route accepted");}
    catch(ArgumentException e){Check(e.Message.Contains(reason),"explain saved route "+reason);}
}
Check(Listening.Canonical("Digital")=="FT8" && SampleForecast.Bands[1].Dial("Digital")=="14.074 USB","legacy digital preference");
Check(Listening.DigitalDial(40,"FT4")=="7.0475" && Listening.DigitalDial(20,"WSPR")=="14.0956","fractional kHz dials preserved");
Check(Listening.Modes.All(mode=>SampleForecast.Bands.Take(4).All(b=>b.Dial(mode)!="")),"five example modes per ranked band");
Check(Listening.Modes.All(mode=>SampleForecast.Bands.Single(b=>b.Metres==60).Dial(mode)=="") && Listening.DigitalDial(160,"FT4")=="","no unsupported frequency fallback");
Check(SampleForecast.Bands[1].Dial("unknown")=="" && Listening.DigitalDial(20,"CW")=="","unknown dial stays blank");
var fake=new TestMonthly();
var yearEnd=await ExperimentalPlan.Create(fake,s,new DateTimeOffset(2026,12,31,23,45,0,TimeSpan.Zero),50,default);
Check(fake.Paths.Select(p=>(p.Year,p.Month)).SequenceEqual(new[]{(2026,12),(2027,1)}) &&
    yearEnd.Readings[0].UtcHour==23 && yearEnd.Readings[1].UtcHour==0 && yearEnd.Readings[1].SnrDb[0]==51,
    "UTC year rollover loads both monthly predictions");
Check(yearEnd.Hours[0].Values[0]==Outlook.First && yearEnd.Hours[1].Values[6]==Outlook.First &&
    yearEnd.Hours[1].Values[5]==Outlook.Possible && SampleForecast.Next(yearEnd.Hours,0)==(1,2),
    "model columns map to chart and next window");
Check(yearEnd.StrongerHour(0)==2 && yearEnd.StrongerHour(2)==null && yearEnd.StrongerHour(23)==null,
    "suggest a later hour only when stronger");
Check(ExperimentalPlan.Bands.Select(b=>b.Metres).SequenceEqual(new[]{10,12,15,17,20,40,80}) &&
    ExperimentalPlan.Bands.All(b=>Listening.Modes.All(m=>b.Dial(m)!="")), "seven model bands with listening dials");
Check(yearEnd.Explain(0,0).Contains("weak") && yearEnd.Explain(1,1).Contains("80 m") &&
    yearEnd.Hours[2].Values[4]==Outlook.First && yearEnd.Explain(2,4).Contains("equally"),
    "weak path, selected alternative and tie explanations");
Check(yearEnd.FirstListen("FT8")=="10 m • 28.074 MHz USB • weak" &&
    (yearEnd with {Hours=yearEnd.Hours[1..],Readings=yearEnd.Readings[1..]}).FirstListen("CW").StartsWith("80 m • ") &&
    (yearEnd with {Hours=yearEnd.Hours[2..],Readings=yearEnd.Readings[2..]}).FirstListen("SSB voice")=="20 m • 14.250 MHz USB",
    "favourites use the first hour, weak warning, mode dial and 20 m tie break");
foreach(var transition in new[]{fall,spring})
{
    var dst=await ExperimentalPlan.Create(fake,s,transition[0].Local,100,default);
    Check(dst.Hours.Select(h=>h.Local.ToString("O")).SequenceEqual(transition.Select(h=>h.Local.ToString("O"))) &&
        dst.Readings.Select(h=>h.UtcHour).SequenceEqual(transition.Select(h=>h.Local.UtcDateTime.Hour)),
        "model uses elapsed UTC and local DST offsets");
}
try{await ExperimentalPlan.Create(new TestMonthly(true),s,fall[0].Local,50,default);throw new Exception("Missing cells accepted");}
catch(InvalidDataException){Check(true,"incomplete model rejected");}
try{await ExperimentalPlan.Create(fake,s,fall[0].Local,50,new CancellationToken(true));throw new Exception("Cancelled plan accepted");}
catch(OperationCanceledException){Check(true,"cancel before native calculation");}

sealed class TestMonthly(bool broken=false) : IMonthlyModel
{
    public List<MonthlyPath> Paths {get;}=[];
    public Task<MonthlyHour[]> Evaluate(MonthlyPath path,CancellationToken token)
    {
        Paths.Add(path);
        return Task.FromResult(Enumerable.Range(0,broken?23:24).Select(h=>
        {
            double[] snr=h switch
            {
                0=>[55,45,1,1,1,1,1],
                1=>[0,1,60,1,60,1,1],
                _=>[path.Month,0,0,0,0,0,30]
            };
            if(h==0 && path.Month==1)snr[0]=51;
            return new MonthlyHour(h,new double[7],snr);
        }).ToArray());
    }
}
