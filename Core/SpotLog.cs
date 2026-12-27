using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BandForecast.Core;

public readonly record struct SpotReport(int Band,string Mode,int Hz,DateTimeOffset Utc)
{
    internal ReceptionSites? Sites {get;init;}
}

// Personal display of new DX cluster lines. The file has no date, so never replay its history.
public sealed class SpotLog : IDisposable
{
    private readonly FileStream input;
    private readonly byte[] buffer=new byte[32768];
    private readonly StringBuilder line=new();
    private bool discard;
    private readonly Dictionary<(string Receiver,string Station,SpotReport Spot),SpotReport> reports=new();
    private static readonly Regex Format=new(
        @"^DX de ([A-Z0-9/#-]{2,24}):\s+([0-9]{4,5}(?:\.[0-9]{1,3})?)\s+([A-Z0-9/]{2,20})\s+(CW|FT8|RTTY|FT4)\b.*?\s([0-9]{4})Z\s*$",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);

    public SpotLog(string path)
    {
        input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1);
        try
        {
            if(!input.CanSeek)throw new IOException();
            if(input.Length>0)
            {
                input.Seek(-1,SeekOrigin.End);
                discard=input.ReadByte()!=10;
            }
        }
        catch { input.Dispose(); throw; }
    }

    public IReadOnlyList<SpotReport> Poll(DateTimeOffset now)
    {
        now=now.ToUniversalTime();
        var pending=input.Length-input.Position;
        if(pending<0 || pending>buffer.Length)throw new IOException("Log changed or fell behind");
        var count=input.Read(buffer,0,(int)pending);
        foreach(var key in reports.Where(p=>!Recent(p.Value.Utc,now)).Select(p=>p.Key).ToArray())
            reports.Remove(key);
        for(int i=0;i<count;i++)
        {
            var b=buffer[i];
            if(b==10)
            {
                if(!discard)Accept(line.ToString(),now);
                discard=false;
                line.Clear();
            }
            else if(b!=13 && !discard)
            {
                if(line.Length>=256 || b>126 || (b<32 && b!=9 && b!=7))discard=true;
                else line.Append(b==7?' ':(char)b);
            }
        }
        return reports.Values.OrderByDescending(r=>r.Utc).ToArray();
    }

    private static bool Recent(DateTimeOffset time,DateTimeOffset now)=>
        time<=now && now-time<TimeSpan.FromMinutes(15);

    private void Accept(string text,DateTimeOffset now)
    {
        var g=Format.Match(text).Groups;
        if(!TimeOnly.TryParseExact(g[5].Value,"HHmm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var clock)
            || !decimal.TryParse(g[2].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var khz))return;
        var time=new DateTimeOffset(now.UtcDateTime.Date+clock.ToTimeSpan(),TimeSpan.Zero);
        if(time>now)time=time.AddDays(-1);
        if(!Recent(time,now))return;
        int hz=(int)(khz*1000);
        int band=Privileges.Bands.FirstOrDefault(m=>{
            var allocation=Privileges.Allocation(m);
            return allocation.CentresHz.Contains(hz) || allocation.Ranges.Any(r=>hz>=r.LowHz && hz<=r.HighHz);
        });
        if(band==0)return;
        var spot=new SpotReport(band,g[4].Value.ToUpperInvariant(),hz,time);
        if(reports.Count>=4096)throw new IOException("Report limit reached");
        reports.TryAdd((g[1].Value.ToUpperInvariant(),g[3].Value.ToUpperInvariant(),spot),spot);
    }

    public void Dispose()
    {
        input.Dispose();
        reports.Clear();
        line.Clear();
        Array.Clear(buffer);
    }
}
