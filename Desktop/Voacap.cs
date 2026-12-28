using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BandForecast.Core;
using Geo = BandForecast.Core.Point;

namespace BandForecast;

// Use only a verified private bundle or an explicitly selected local installation.
internal sealed class Voacap(string root,string? tableDirectory) : IMonthlyModel
{
    private readonly LocalInstallation? installed;
    internal Voacap(string root):this(root,null) {}
    internal Voacap(LocalInstallation installation):this(installation.DataPath)
    {
        installation.CheckPaths();
        installed=installation;
    }
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
#if INCLUDED_MODEL && (EXTERNAL_ONLY || PRACTICE_ONLY || !SHARED_MODEL_RUNTIME)
#error The included model requires the reviewed shared runtime and a prediction build.
#endif
    internal static bool Included =>
#if INCLUDED_MODEL
        true;
#else
        false;
#endif
    private const string Manifest="84fc79b3379601dc69f66f550bc53c3e7712f8585f84385907ceabba839b4481";
#if SHARED_MODEL_RUNTIME
    // Private evaluation only. Pin the engine, but permit a compatible LGPL DLL replacement.
    private const string Windows="e24bb2ce543e7fd61c41761d3e02bd2e1cb454f9dd34064592f4b3ba6193c99d";
#else
    private const string Windows="258e30e7e0de36080694d3bd61be5caf25c54c160c1989bfeeacf2dc38b8f7ea";
#endif
#if SHARED_MODEL_RUNTIME && !LINUX_STATIC_FORTRAN
    private const string Linux="645ad4c3ba34497c50dd93b22b29f00cff385341758c6729cc18fd9260fb3ede";
#else
    private const string Linux="423c39cd5f716e2513eed704dc80efad1d754bfd582553240344d3d6df9a12b3";
#endif
    public static bool PracticeOnly =>
#if PRACTICE_ONLY
        true;
#else
        false;
#endif
    internal static bool ExternalOnly =>
#if EXTERNAL_ONLY
        true;
#else
        false;
#endif
    private string Binary => installed?.ProgramPath??Path.GetFullPath(Path.Combine(root,LocalInstallation.FileName));
    private IEnumerable<(string Name,string Hash)> BundleFiles()
    {
        // Only the scientific tables come from the included data folder.
        if(Included)
        {
            foreach(var item in LocalInstallation.Files)
                if(item.Name.StartsWith("coeffs/",StringComparison.Ordinal))yield return item;
            yield break;
        }
        var list=Path.Combine(root,"manifest.json");
        Verify(list,Manifest);
        using var manifest=JsonDocument.Parse(File.ReadAllBytes(list));
        foreach(var row in manifest.RootElement.EnumerateArray())
            yield return (row.GetProperty("path").GetString()!,row.GetProperty("sha256").GetString()!);
    }

    internal async Task CheckInstallation(CancellationToken token)
    {
        var example=new MonthlyPath(new(41.88,-87.63),new(52.52,13.40),2026,7,50,100);
        var raw=await Run(Cards(example),token);
        var baseline=Parse(raw);
        var signature=Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join('\n',Rows(raw)))));
        if(signature!="986ED4E072278B386838754363DACF1E975026E02B81D8C8D436B186BE0BD983")
            throw new InvalidDataException("The reference prediction differs.");
        var antenna=await Evaluate(example with {Receive=new ReceivePattern("Dipole",12)},token);
        if(antenna.SelectMany(h=>h.SnrDb).SequenceEqual(baseline.SelectMany(h=>h.SnrDb)))
            throw new InvalidDataException("Antenna response missing.");
    }
    private static readonly string[] Fields=["FREQ","MODE","TANGLE","S DBW","N DBW","SNR","REL","SNRxx"];
    private static string[] Rows(string raw) => raw.Split('\n').Select(x=>x.Trim())
        .Where(x=>Fields.Any(f=>x.EndsWith(" "+f,StringComparison.Ordinal))).ToArray();
    private static void Verify(string path,string expected,string? alternate=null)
    {
        using var stream=File.OpenRead(path);
        var actual=Convert.ToHexString(SHA256.HashData(stream));
        if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase) && actual!=alternate)
            throw new InvalidDataException("Unverified model or data. Calculation stopped.");
    }

    internal static string Cards(MonthlyPath path)
    {
        path.Validate();
        string Coord(Geo p, int width) =>
            Math.Abs(p.Lat).ToString("F2",Inv).PadLeft(width)+(p.Lat<0?"S":"N")+
            Math.Abs(p.Lon).ToString("F2",Inv).PadLeft(9)+(p.Lon<0?"W":"E");
        return string.Join('\n',new[]{
            "COMMENT   BandForecast EXPERIMENTAL monthly scenario",
            "LINEMAX      55","COEFFS    CCIR","TIME          1   24    1    1",
            FormattableString.Invariant($"MONTH     {path.Year,5}{path.Month,5:F2}"),
            FormattableString.Invariant($"SUNSPOT   {path.Sunspots,5:F1}"),
            "LABEL     REMOTE TX           LISTENER RX",
            "CIRCUIT   "+Coord(path.Transmitter,5)+Coord(path.Receiver,9)+"  S     0",
            "SYSTEM       1. 145. 0.10  90. 44.8 3.00 0.10",
            "FPROB      1.00 1.00 1.00 0.00",
            "ANTENNA       1    1    2   30     0.000[default/isotrope     ]  0.0"+(path.Watts/1000m).ToString("F4",Inv).PadLeft(10),
            "ANTENNA       2    2    2   30     0.000["+(path.Receive.Active?"default/bw.14":"default/isotrope").PadRight(21)+"]  0.0    0.0000",
            "FREQUENCY "+string.Concat(MonthlyPath.Frequencies.Select(f=>f.ToString("F2",Inv).PadLeft(5)))+" 0.00 0.00 0.00 0.00",
            "METHOD       30    0","EXECUTE","QUIT",""});
    }

    // VOACAPL readant.for type 14, fixed-width efficiency (0 dB loss) and 91 elevations.
    private static string Table(ReceivePattern pattern,CancellationToken token)
    {
        var data=new StringBuilder("BandForecast experimental RX\n3\n0\n14\n10\n");
        for(int f=1;f<=30;f++)
        {
            token.ThrowIfCancellationRequested();
            data.Append(f.ToString(Inv).PadLeft(2)).Append("   0.0 ");
            var gains=pattern.GainDb(f);
            for(int e=0;e<=90;e++)
            {
                if(e>0 && e%10==0)data.Append("\n         ");
                data.Append(gains[e].ToString("F3",Inv).PadLeft(7));
            }
            data.Append('\n');
        }
        return data.ToString();
    }

    private async Task<string> Run(string cards,CancellationToken token,string? testAntenna=null,ReceivePattern? receive=null)
    {
        if(PracticeOnly)throw new InvalidOperationException("This practice build cannot run an external model.");
        if(ExternalOnly && installed==null)throw new InvalidOperationException("Choose an installed model first.");
        if(!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            throw new PlatformNotSupportedException("This build has no verified native model.");
        token.ThrowIfCancellationRequested();
        if(installed==null)Verify(Binary,OperatingSystem.IsWindows()?Windows:Linux);
#if SHARED_MODEL_RUNTIME
        if(installed==null && OperatingSystem.IsWindows())
        {
            // Require both libraries beside the executable instead of relying on PATH.
            if(!File.Exists(Path.Combine(root,"libquadmath-0.dll")))
                throw new InvalidDataException("The model needs its math library. Restore the complete model folder.");
            Verify(Path.Combine(root,"libwinpthread-1.dll"),"2512e8e9ceecd1c47d894a3cd38b895e1f40f3d42d0ccebc2a1521ee2fe496a9");
        }
#endif
        var workspace=Directory.CreateTempSubdirectory("bw-model-");
        try
        {
            string Local(string p)=>Path.Combine(workspace.FullName,p);
            foreach(var (name,digest) in installed==null?BundleFiles():LocalInstallation.Files)
            {
                token.ThrowIfCancellationRequested();
                string dest=Local("data/"+name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var source=Path.Combine(installed?.DataPath??tableDirectory??Path.Combine(root,"data"),name);
                if(installed!=null && new FileInfo(source).Length>1_000_000)
                    throw new InvalidDataException("Unexpected data size.");
                File.Copy(source,dest);
                // Two external text inputs also ship with LF instead of CRLF.
                // Pin the exact bytes of each variant. Binary tables stay unchanged.
                Verify(dest,digest,installed==null?null:name switch
                {
                    "antennas/default/isotrope"=>"466371C7D15C593537819336B8CA5C18AB1888D5C7C1070A5694D8EB6C80E1A5",
                    "database/north_pole.txt"=>"3DBF69B88C9FE083ED4FFDE1E921D39A54B8C411BAAB2933D58179AA9B463E4B",
                    _=>null
                });
            }
            if(Included && installed==null)
            {
                // VOACAPL 16.1207W reads just these fields. Keep correspondence and
                // explanatory material from the upstream examples out of the bundle.
                Directory.CreateDirectory(Local("data/antennas/default"));
                Directory.CreateDirectory(Local("data/database"));
                File.WriteAllText(Local("data/antennas/default/isotrope"),"BandForecast reference antenna\n2\n0.0\n0\n",Encoding.ASCII);
                File.WriteAllText(Local("data/database/north_pole.txt"),"79.500 -69.000\n",Encoding.ASCII);
                File.WriteAllText(Local("data/database/version.w32"),"        16.1207W\n",Encoding.ASCII);
            }
            if(receive?.Active==true)
                File.WriteAllText(Local("data/antennas/default/bw.14"),Table(receive,token),Encoding.ASCII);
            if(testAntenna!=null)
            {
                Directory.CreateDirectory(Local("data/antennas/samples"));
                File.Copy(testAntenna,Local("data/antennas/samples/retune.23"));
                Verify(Local("data/antennas/samples/retune.23"),"9f052c57349de01950d777d0bf45273092a56ad02a97bd970169ece852863617");
            }
            File.Copy(Local("data/database/north_pole.txt"),Local("north_pole.txt"));
            File.WriteAllText(Local("input.dat"),cards,Encoding.ASCII);
            var info=new ProcessStartInfo(Binary)
            {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=workspace.FullName,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                ArgumentList={"--absorption-mode=W","--run-dir=.","data","input.dat","output.out"}
            };
            token.ThrowIfCancellationRequested();
            if(installed!=null)Verify(Binary,installed.Digest);
            using var child=Process.Start(info)??throw new IOException("Model did not start.");
            child.StandardInput.Close();
            var stdout=child.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            var stderr=child.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try{await child.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException)
            {
                if(!child.HasExited)child.Kill(true);
                await child.WaitForExitAsync();
                throw;
            }
            await Task.WhenAll(stdout,stderr);
            var output=Local("output.out");
            if(child.ExitCode!=0 || !File.Exists(output) || new FileInfo(output).Length>1_000_000)
                throw new InvalidDataException("Model run failed.");
            string raw=File.ReadAllText(output,Encoding.ASCII).ReplaceLineEndings("\n");
            if(!raw.Contains("*****END OF RUN*****") || !raw.Contains("REQ. SNR = 44.8 dB")
                || !raw.Contains("3 MHz NOISE = -145.0 dBW") || !raw.Contains("CCIR Coefficients")
                || !cards.Split('\n',StringSplitOptions.RemoveEmptyEntries).All(line=>raw.Contains(line.TrimEnd(),StringComparison.Ordinal)))
                throw new InvalidDataException("Unexpected assumptions or incomplete output.");
            if(receive?.Active==true && !raw.Contains("RCVR  2-30 2-D P-to-P[default/bw.14"))
                throw new InvalidDataException("Receiver antenna table was not confirmed.");
            return raw;
        }
        finally{workspace.Delete(true);}
    }

    private static MonthlyHour[] Parse(string raw)
    {
        var gainRows=raw.Split('\n').Select(x=>x.Trim()).Where(x=>x.EndsWith(" RGAIN",StringComparison.Ordinal)).ToArray();
        var rows=Rows(raw);
        if(rows.Length!=192)throw new InvalidDataException("Expected 192 rows.");
        var result=new MonthlyHour[24];
        for(int i=0;i<24;i++)
        {
            var group=rows.Skip(8*i).Take(8).ToArray();
            string[] Tokens(string key)
            {
                string row=group.Single(x=>x.EndsWith(" "+key,StringComparison.Ordinal));
                return row[..^key.Length].Split(' ',StringSplitOptions.RemoveEmptyEntries);
            }
            double[] Numbers(string key)
            {
                var values=Tokens(key).Skip(key=="FREQ"?2:1).Take(7).Select(v=>double.Parse(v,Inv)).ToArray();
                if(values.Length!=7 || !values.All(double.IsFinite))throw new InvalidDataException("Incomplete model columns.");
                return values;
            }
            if(double.Parse(Tokens("FREQ")[0],Inv)!=i+1 ||
               !Numbers("FREQ").SequenceEqual(MonthlyPath.Frequencies.Select(f=>(double)f)))
                throw new InvalidDataException("Hour or frequency mismatch.");
            var rel=Numbers("REL");
            if(rel.Any(r=>r<0 || r>1))throw new InvalidDataException("Invalid reliability.");
            int hour=(i+1)%24;
            double[]? gain=null;
            if(gainRows.Length==24)
            {
                var values=gainRows[i].Split(' ',StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(7).ToArray();
                if(values.Length==7 && values.All(x=>double.TryParse(x,NumberStyles.Float,Inv,out var v) && double.IsFinite(v)))
                    gain=values.Select(x=>double.Parse(x,Inv)).ToArray();
            }
            result[hour]=new MonthlyHour(hour,rel,Numbers("SNR")){ReceiveGainDb=gain};
        }
        return result;
    }

    public async Task<MonthlyHour[]> Evaluate(MonthlyPath scenario,CancellationToken token) =>
        Parse(await Run(Cards(scenario),token,receive:scenario.Receive));

    internal static async Task CheckExternal(string lab)
    {
        var tmp=Directory.CreateTempSubdirectory("BandForecast installation Montréal ");
        try
        {
            var exe=Path.Combine(tmp.FullName,"bin",LocalInstallation.FileName);
            var data=Path.Combine(tmp.FullName,"share","voacapl","itshfbc");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.Copy(Path.Combine(lab,"runtime",LocalInstallation.FileName),exe);
            // Test arguments must never authorize an arbitrary executable.
            Verify(exe,OperatingSystem.IsWindows()?Windows:Linux);
            foreach(var (name,hash) in LocalInstallation.Files)
            {
                var dest=Path.Combine(data,name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(lab,"runtime","data",name),dest);
                Verify(dest,hash);
            }
            if(LocalInstallation.FindData(exe)!=data)throw new InvalidDataException("Discovery");
            var install=LocalInstallation.Inspect(exe,data);
            var engine=new Voacap(install);
            await engine.CheckInstallation(CancellationToken.None);
            Console.WriteLine("PASS separate program, standard share layout, 16 inputs, no manifest, route and antenna");
            var profile=new ProfileStore(tmp.FullName);
            profile.RememberModel(install);
            if(new ProfileStore(tmp.FullName).ReadModel()!=install || ProfileStore.ForUsabilityTest().ReadModel()!=null)
                throw new InvalidOperationException("Installation persistence");
            profile.RememberModel(null);
            if(profile.ReadModel()!=null || !File.Exists(exe))throw new InvalidOperationException("Disconnect");
            Console.WriteLine("PASS remember, isolated session and disconnect");
            await engine.CheckReferences(lab);
            async Task Rejected(string reason)
            {
                try{await engine.CheckInstallation(CancellationToken.None);}
                catch(Exception e) when(e is FileNotFoundException or InvalidDataException)
                {Console.WriteLine("PASS rejected "+reason);return;}
                throw new InvalidOperationException(reason);
            }
            var coeff=Path.Combine(data,"coeffs","coeff12w.bin");
            File.AppendAllText(coeff,"test");
            await Rejected("changed data");
            File.Delete(coeff);
            await Rejected("missing month");
            File.Copy(Path.Combine(lab,"runtime/data/coeffs/coeff12w.bin"),coeff);
            File.AppendAllText(exe,"test");
            await Rejected("changed executable");
        }
        finally{tmp.Delete(true);}
    }

    internal async Task CheckReferences(string directory)
    {
        var checks=Path.Combine(directory,"INPUT-SHA256SUMS");
        Verify(checks,"c495a698dd1e00fe441ddeabb02bc00e0a0bbb2815f5940878d1b24d31db0079");
        foreach(string line in File.ReadLines(checks))
        {
            var fields=line.Split("  ");
            if(fields[1].StartsWith("fixtures/"))Verify(Path.Combine(directory,fields[1]),fields[0]);
        }
        foreach(int number in new[]{1,2,3,4,6})
        {
            string id=$"bp-{number:000}";
            string file=Path.Combine(directory,"fixtures",id,id);
            var raw=await Run(File.ReadAllText(file+".dat"),CancellationToken.None,
                number==6?Path.Combine(directory,"fixtures/antennas/retune.23"):null);
            if(!Rows(raw).SequenceEqual(Rows(File.ReadAllText(file+".out"))))
                throw new InvalidDataException(id+" differs.");
            _=Parse(raw);
            Console.WriteLine($"PASS {id} 192 exact rows through BandForecast adapter");
        }
        var example=new MonthlyPath(new(41.88,-87.63),new(52.52,13.40),2026,7,50,100);
        var generated=await Run(Cards(example),CancellationToken.None);
        var parsed=Parse(generated);
        if(parsed[0].UtcHour!=0 || parsed[1].Reliability[2]!=0.02 || parsed[1].SnrDb[2]!=21)
            throw new InvalidDataException("Unexpected MUF offset or hour indexing.");
        if(!Rows(generated).SequenceEqual(Rows(File.ReadAllText(Path.Combine(directory,"fixtures/bp-001/bp-001.out")))))
            throw new InvalidDataException("Generated scenario mismatch.");
        Console.WriteLine("PASS generated bp-001 cards and 24 UTC hours");
        var baseline=parsed.SelectMany(h=>h.SnrDb).ToArray();
        var previous=baseline;
        var proof=new StringBuilder();
        var wire=new ReceivePattern("EFHW",10){WireDegrees=0,SourceDegrees=example.Receiver.To(example.Transmitter).Bearing};
        foreach(var antenna in new ReceivePattern[]{new("EFHW",5),new("EFHW",12),new("EFHW",12,80),new("Dipole",12),new("Vertical",12),new("Magnetic loop",12),new("Yagi",12),
            wire,wire with {WireDegrees=90},wire with {Shape=WireShape.SloperUp},
            wire with {Shape=WireShape.SloperDown},wire with {Shape=WireShape.InvertedV},
            wire with {Shape=WireShape.InvertedV,WireDegrees=null,SourceDegrees=null},
            wire with {Kind="Dipole"},wire with {Kind="Magnetic loop"},
            wire with {Kind="Yagi"},wire with {Kind="Yagi",WireDegrees=180}})
        {
            var rows=await Evaluate(example with {Receive=antenna},CancellationToken.None);
            var levels=rows.SelectMany(h=>h.SnrDb).ToArray();
            if(levels.SequenceEqual(baseline) || levels.SequenceEqual(previous))
                throw new InvalidDataException("No antenna response.");
            previous=levels;
            // Optional cross-platform comparison of the fixed test cases only.
            if(Environment.GetEnvironmentVariable("BANDFORECAST_COMPARE")=="1")
            {
                var bytes=Encoding.ASCII.GetBytes(Table(antenna,CancellationToken.None));
                Console.WriteLine("CASE "+JsonSerializer.Serialize(new
                {
                    TableHash=Convert.ToHexString(SHA256.HashData(bytes)),Rows=rows
                }));
            }
            foreach(var row in rows)
                foreach(var value in row.SnrDb.Concat(row.Reliability))
                    proof.Append(value.ToString("R",Inv)).Append(',');
            Console.WriteLine($"PASS RX {antenna.Summary} UTC 01 SNR {string.Join(',',rows[1].SnrDb)}");
        }
        Console.WriteLine("RX comparison "+Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(proof.ToString()))));
        foreach(var bad in new[]{generated.Replace("24.0 15.7  3.5","23.0 15.7  3.5"),generated[..(generated.Length/2)]})
        {
            try{Parse(bad);}
            catch(InvalidDataException){continue;}
            throw new InvalidDataException("Invalid hour data accepted.");
        }
        Console.WriteLine("PASS duplicate and incomplete hours rejected");
    }
}
