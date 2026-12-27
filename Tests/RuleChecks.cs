using BandForecast.Core;
using static BandForecast.Core.Emission;

static class RuleChecks
{
    public static void Run(Action<bool,string> check)
    {
        Station US(string q)=>new(){Country="United States",Qualification=q,Grid="FN02"};
        Station CA(string q)=>new(){Country="Canada",Qualification=q};
        string Range(string q,int m,Emission mode)=>Privileges.For(US(q),m,mode,true).MHz;
        check(Station.Antennas.Contains("EFHW") && Station.Antennas.Distinct().Count()==Station.Antennas.Length,"antenna preferences");
        check(new[]{new Station(),CA("General"),US("Basic"),US("Listen only"),CA("Listen only"),US("General") with{Country="Other"}}
            .All(s=>Privileges.Bands.All(m=>Privileges.For(s,m,Morse,true).Empty)) &&
            Privileges.For(US("General"),20,Morse).Empty && Privileges.For(CA("Basic + Advanced"),20,(Emission)99).Empty &&
            Privileges.For(CA("Basic + Advanced"),2,Morse).Empty,"unconfirmed, out of scope, invalid and listener profiles");
        foreach(var country in new[]{"Canada","United States"})
        foreach(var q in Station.Classes(country))
        foreach(var mode in Enum.GetValues<Emission>())
        foreach(var m in Privileges.Bands)
        {
            var s=country=="Canada"?CA(q):US(q);
            var limits=Privileges.For(s,m,mode,true);
            var edges=Privileges.Allocation(m);
            bool hf=q is not ("Listen only" or "Basic" or "Technician" or "Novice");
            if(limits.Ranges.Any(r=>r.LowHz>=r.HighHz || !edges.Ranges.Any(a=>a.LowHz<=r.LowHz && a.HighHz>=r.HighHz))
                || (m!=60 && limits.CentresHz.Count!=0)
                || (m==60 && (hf? !limits.CentresHz.SequenceEqual([5332000,5348000,5373000,5405000]) ||
                    !limits.Ranges.SequenceEqual([new Segment(5351500,5366500)]):!limits.Empty))
                || (m==30 && mode==Voice && !limits.Empty)
                || (q=="Basic" && (m==6)==limits.Empty))
                throw new Exception($"{country} {q} {m} {mode}");
        }
        check(true,"all 11 bands, classes, 60 m channel centres and segment, 30 m voice");
        check(Privileges.For(CA("Basic before Apr 2002"),20,Voice).MHz=="14.000–14.350" &&
            Privileges.For(CA("Basic with Honours"),40,Data).MHz=="7.000–7.300","Canadian equivalence and bandwidth rules");
        check(Privileges.For(US("General"),40,Voice,true,true).MHz=="7.075–7.100 • 7.175–7.300" &&
            Privileges.For(US("Technician"),40,Voice,true,true).Empty && Range("General",40,Voice)=="7.175–7.300","40 m geographic exception requires explicit confirmation");
        check(Range("General",80,Morse)=="3.525–3.600 • 3.800–4.000" &&
            Range("General",40,Morse)=="7.025–7.125 • 7.175–7.300" &&
            Range("General",20,Voice)=="14.225–14.350" && Range("General",15,Voice)=="21.275–21.450","General gaps");
        check(Range("Advanced",20,Morse)=="14.025–14.150 • 14.175–14.350" &&
            Range("Advanced",15,Voice)=="21.225–21.450" && Range("Advanced",80,Voice)=="3.700–4.000" &&
            Range("Advanced",40,Morse)=="7.025–7.300","Advanced gaps");
        check(Range("Amateur Extra",20,Data)=="14.000–14.150" && Range("General",17,Voice)=="18.110–18.168" &&
            Range("General",12,Data)=="24.890–24.930" && Range("Amateur Extra",160,Voice)=="1.800–2.000","US emission boundaries");
        check(Range("Novice",6,Morse)=="" && Range("Technician",6,Data)=="50.100–54.000" &&
            Range("Technician",40,Data)=="" && Range("Novice",15,Morse)=="21.025–21.200" &&
            Range("Technician",10,Voice)=="28.300–28.500" && Range("Novice",10,Data)=="28.000–28.300" &&
            Range("Technician",20,Morse)=="","Novice and Technician restrictions");
    }
}
