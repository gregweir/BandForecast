using BandForecast.Core;

static class AntennaChecks
{
    public static void Run(Action<bool,string> check)
    {
        check(new WireView(0,359).Angle==1 && new WireView(315,45).Angle==90 &&
            new WireView(45,225).Angle==0 && new WireView(0,135).Angle==45 &&
            new WireView(90,180).Explain(WireShape.Horizontal).StartsWith("Across") &&
            new WireView(45,57).Explain(WireShape.InvertedV).StartsWith("Almost"),"compass wrap, opposite ends and side views");
        check(new WireView(null,50).Angle==null && new WireView(90,null).Angle==null &&
            new WireView(null,50).Explain(WireShape.Horizontal).Contains("Settings") &&
            new WireView(90,null).Explain(WireShape.Horizontal).Contains("No unique"),"missing wire and destination bearings");
        var station=new Station{Antenna="EFHW",AntennaHeight=35,HeightInFeet=true,EfHwBand=40};
        var rx=MonthlyPath.Incoming(station,2026,7,50).Receive;
        check(Math.Abs(rx.HeightMetres-10.668)<1e-8 && rx.EndFed && rx.Fundamental==40,"feet to metres on monthly receive path");
        check(rx.NearHarmonic(14) && !rx.NearHarmonic(3.5m) && !rx.NearHarmonic(18.1m),"wire mismatch reminders");
        rx=rx with {HeightMetres=6};
        var east=station with {Grid="JJ00",Destination="Custom",CustomGrid="KJ00",EfHwDegrees=0};
        var north=east with {CustomGrid="JK00"};
        var broad=MonthlyPath.Incoming(east,2026,7,50).Receive;
        var end=MonthlyPath.Incoming(north,2026,7,50).Receive;
        check(Math.Abs(broad.SourceDegrees!.Value-90)<1 && end.SourceDegrees==0 &&
            broad.GainDb(7)[10]>end.GainDb(7)[10]+10,"incoming bearing and horizontal broadside");
        check(station.Pattern().GainDb(14).SequenceEqual((station with{Destination="Regional"}).Pattern().GainDb(14)),
            "legacy direction average stays independent of destination");
        var fundamental=broad.PatternFor(40)!;
        var harmonic=broad.PatternFor(20)!;
        check(fundamental.MHz==7 && harmonic.MHz==14 && fundamental.RelativePower[90]>.99 &&
            fundamental.RelativePower[0]<.2 && harmonic.RelativePower[90]<.001 &&
            fundamental.Guide().Contains("east or west"),"band pattern broadside lobes and harmonic null");
        check(station.Pattern().PatternFor(40)==null && new ReceivePattern("Dipole").PatternFor(40)==null &&
            broad.PatternFor(60)==null,"no invented direction or unsupported pattern");
        var slope=broad with {Shape=WireShape.SloperUp,LowMetres=3};
        var vee=slope with {Shape=WireShape.InvertedV};
        static bool Same(double[] x,double[] y)=>x.Zip(y).All(p=>Math.Abs(p.First-p.Second)<1e-6);
        foreach(var shape in new[]{slope,vee,slope with{Shape=WireShape.SloperDown}})
        {
            foreach(var band in ExperimentalPlan.Bands)
            {
                var p=shape.PatternFor(band.Metres)!;
                var rotatedCut=(shape with {WireDegrees=90}).PatternFor(band.Metres)!;
                check(p.RelativePower.Length==360 && p.RelativePower.Max()==1 && p.RelativePower.All(x=>x>=0 && x<=1)
                    && !p.Guide().Contains("toward .") && Enumerable.Range(0,360).All(a=>
                        Math.Abs(p.RelativePower[a]-rotatedCut.RelativePower[(a+90)%360])<1e-9),
                    $"{band.Metres} m {shape.Shape} normalized compass rotation");
            }
            var flat=shape with {LowMetres=shape.HeightMetres-1e-9};
            check(Same(flat.GainDb(18),broad.GainDb(18)) && Same(flat.GainDb(7),broad.GainDb(7)),
                shape.Shape+" approaches analytic wire at zero tilt");
            var rotated=shape with {WireDegrees=90,SourceDegrees=shape.SourceDegrees+90};
            check(Same(rotated.GainDb(14),shape.GainDb(14)) &&
                !Same(shape.GainDb(14),(shape with {WireDegrees=90}).GainDb(14)),shape.Shape+" rotation and direction");
            var average=(shape with {WireDegrees=null}).GainDb(7);
            var total=average.Select((g,i)=>Math.Pow(10,g/10)*Math.Cos(i*Math.PI/180)*(i==0?.5:1)).Sum()*Math.PI/360;
            check(Math.Abs(total-1)<.001,shape.Shape+" integrated power");
        }
        check(!Same(slope.GainDb(14),vee.GainDb(14)) &&
            Same(slope.GainDb(7),(slope with {Shape=WireShape.SloperDown,WireDegrees=180}).GainDb(7)),
            "distinct installations and reciprocal feed at resonance");
        foreach(var bad in new[]{slope with {LowMetres=0},vee with{LowMetres=12},slope with{HeightMetres=35},
            vee with{HeightMetres=15},slope with{WireDegrees=360},vee with{SourceDegrees=double.NaN}})
        {
            try{bad.Validate();throw new Exception("Invalid geometry accepted");}catch(ArgumentException){}
        }
        check(true,"impossible geometry and invalid angles rejected");
        var dipole=new ReceivePattern("Dipole",rx.HeightMetres);
        check(rx.GainDb(7).SequenceEqual(dipole.GainDb(7)) && rx.GainDb(14)[90]==-30 &&
            dipole.GainDb(14)[90]>-30,"half-wave agreement and full-wave overhead null");
        foreach(var kind in new[]{"Dipole","Off-centre fed dipole","Inverted V","Magnetic loop",
            "Vertical","Ground plane","Whip","Beam","Yagi","Hexbeam"})
        {
            var selected=east with{Antenna=kind,DipoleAxis=0,BeamHeading=0,LoopAxis=0};
            var model=MonthlyPath.Incoming(selected,2026,7,50).Receive;
            foreach(var band in ExperimentalPlan.Bands)
            {
                var cut=model.PatternFor(band.Metres)!.RelativePower;
                if(cut.Length!=360 || cut.Any(x=>!double.IsFinite(x)||x<0||x>1) ||
                    (model.Vertical && cut.Any(x=>x!=1)) ||
                    (model.Beam && !(cut[0]>.99 && cut[180]<.05 && cut[90]<.25)) ||
                    (model.Dipole && !(cut[90]>.99 && cut[270]>.99 && cut[0]<.25)) ||
                    (model.Loop && !(cut[0]>.99 && cut[180]>.99 && cut[90]<.25)))
                    throw new Exception($"Unexpected pattern {kind} {band.Metres}");
            }
            var eastGain=model.GainDb(14)[10];
            var northGain=(model with{SourceDegrees=0}).GainDb(14)[10];
            check(model.Vertical?eastGain==northGain:model.Dipole?eastGain>northGain:northGain>eastGain,
                kind+" compass and receive direction");
        }
        var auto=(east with{Antenna="Beam"}).Pattern();
        check(auto.Heading==auto.SourceDegrees && auto.PatternFor(20)!.RelativePower[90]>.99 &&
            Same(auto.GainDb(14),new ReceivePattern("Beam",auto.HeightMetres).GainDb(14)) &&
            (north with {Antenna="Beam",BeamHeading=90}).Pattern().Heading==90,"target tracking versus fixed beam");
        check((east with {Antenna="Dipole"}).Pattern().PatternFor(20)==null &&
            (east with {Antenna="Magnetic loop"}).Pattern().PatternFor(20)==null &&
            (east with {Antenna="Other"}).Pattern().PatternFor(20)==null,"no inherited EFHW orientation or unsupported drawing");
        var quarter=new ReceivePattern("EFHW",299.792458/28);
        check(quarter.GainDb(7)[90]>0 && quarter.GainDb(7)[0]==-30 &&
            (quarter with{HeightMetres=quarter.HeightMetres*2}).GainDb(7)[90]==-30,"height changes skyward lobe and null");
        foreach(var kind in Station.Antennas)
        foreach(var h in new[]{1,60})
        foreach(var f in new[]{2,7,18,30})
        {
            var model=new ReceivePattern(kind,h,80);
            var gains=model.GainDb(f);
            if(gains.Length!=91 || gains.Any(x=>!double.IsFinite(x)||x< -30 || x>30) ||
                !model.Active && gains.Any(x=>x!=0))throw new Exception(kind);
            if(model.Active && kind is not ("Beam" or "Yagi" or "Hexbeam"))
            {
                double total=gains.Select((g,i)=>Math.Pow(10,g/10)*Math.Cos(i*Math.PI/180)*(i==0?.5:1)).Sum()*Math.PI/360;
                if(Math.Abs(total-1)>.001)throw new Exception("Power normalization "+kind);
            }
        }
        check(true,"pattern limits, integrated power and ideal fallback");
        foreach(var bad in new[]{rx with{HeightMetres=double.NaN},rx with{HeightMetres=0},rx with{HeightMetres=61},
            rx with{Fundamental=60},rx with{Kind="unrecognized"}})
        {
            try{bad.Validate();throw new Exception("Invalid antenna accepted");}catch(ArgumentException){}
        }
        check(true,"invalid heights, band and antenna rejected");
    }
}
