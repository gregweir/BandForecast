using BandForecast.Core;

static class ComparisonChecks
{
    sealed class FixedModel : IMonthlyModel
    {
        internal readonly List<MonthlyPath> Calls=[];
        public Task<MonthlyHour[]> Evaluate(MonthlyPath path,CancellationToken token)
        {
            Calls.Add(path);
            double gain=path.Receive.HeightMetres;
            return Task.FromResult(Enumerable.Range(0,24).Select(h=>new MonthlyHour(h,new double[7],
                Enumerable.Range(0,7).Select(i=>gain+10*i+h).ToArray()){ReceiveGainDb=Enumerable.Repeat(gain,7).ToArray()}).ToArray());
        }
    }
    public static async Task Run(Action<bool,string> check)
    {
        var model=new FixedModel();
        var a=new Station{Antenna="Dipole",AntennaHeight=5};
        var b=a with {AntennaHeight=10};
        var date=new DateTimeOffset(2026,12,31,22,0,0,TimeSpan.FromHours(-4));
        Task<AntennaComparison> Compare(Station x,Station y,int m=20)=>
            AntennaComparison.Run(model,x,y,date,m,50,default);
        var result=await Compare(a,b);
        check(result.A.Snr==27 && result.B.Snr==32 && result.Title.Contains("B") &&
            result.Explanation.Contains("Height") && result.Explanation.Contains("Both are below") &&
            model.Calls.All(p=>p.Month==1 && p.Year==2027 && p.Sunspots==50) &&
            (model.Calls[0] with {Receive=model.Calls[1].Receive})==model.Calls[1],
            "paired comparison locks route, time, band and power across year boundary");
        var reverse=await Compare(b,a,10);
        check(reverse.A.Snr==72 && reverse.Title.Contains("A") && !reverse.Explanation.Contains("Both are below"),"reverse order and change band");
        check((await Compare(a,a with{AntennaHeight=7})).Title=="Too close to call" &&
            (await Compare(a,a)).Title=="Too close to call","close and identical antenna comparisons");
        foreach(var other in new[]{b with{Destination="Regional"},b with{Watts=75},b with{Antenna="Other"}})
        {
            try{await Compare(a,other);throw new Exception("Unfair comparison");}catch(ArgumentException){}
        }
        try{await Compare(a,b,60);throw new Exception("Unsupported band");}catch(ArgumentException){}
        try{await AntennaComparison.Run(new TestMonthly(true),a,b,date,20,50,default);throw new Exception("Missing hours");}catch(InvalidDataException){}
        try{await AntennaComparison.Run(model,a,b,date,20,50,new CancellationToken(true));throw new Exception("Not cancelled");}catch(OperationCanceledException){}
        check(true,"comparison rejects mismatches, unsupported bands, missing data and cancellation");
    }
}
