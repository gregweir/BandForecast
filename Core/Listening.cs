namespace BandForecast.Core;

// Receive dial conventions only, never permissions. Preserve trailing kHz zeros.
public static class Listening
{
    public static readonly string[] Modes=["SSB voice","CW","FT8","FT4","WSPR"];
    public static readonly int[] GuideBands=[160,80,40,30,20,17,15,12,10,6];
    public static string Canonical(string mode)=>mode=="Digital"?"FT8":mode;
    public static string Explain(string mode)=>Canonical(mode) switch
    {
        "FT8"=>"Short digital exchanges in 15-second cycles. Use upper sideband and a decoder such as WSJT-X. Keep your computer clock accurate.",
        "FT4"=>"Fast digital exchanges in 7.5-second cycles. Select FT4 in your decoder and upper sideband on the receiver.",
        "WSPR"=>"Whisper is a weak-signal beacon mode. Select WSPR and upper sideband. Allow several two-minute cycles for decodes.",
        "CW"=>"Morse code. Choose CW on the receiver and tune slowly for a clear tone. This is an example starting point.",
        _=>"Single sideband voice. USB means upper sideband and LSB means lower sideband. Tune around this example to find speech."
    };

    public static string TuningTip(string mode,string dial)=>Canonical(mode) switch
    {
        "CW"=>"Select CW and tune slowly for Morse code.",
        "FT8"=>"Select USB and use an FT8 decoder. Listen for a few 15-second cycles.",
        "FT4"=>"Select USB and use an FT4 decoder.",
        "WSPR"=>"Select USB and let your WSPR decoder run for several minutes.",
        _=>dial.EndsWith("LSB",StringComparison.Ordinal)?
            "Choose lower sideband (LSB). Tune nearby for voices.":
            "Choose upper sideband (USB). Tune nearby for voices."
    };

    // A receiver example for the chosen mode, independent of the reported RF frequency.
    public static string ExampleDial(int metres,string mode)
    {
        mode=Canonical(mode);
        var band=ExperimentalPlan.Bands.FirstOrDefault(b=>b.Metres==metres);
        if(band!=null)return band.Dial(mode).Replace(" "," MHz ");
        var digital=DigitalDial(metres,mode);
        return digital==""?"":digital+" MHz USB";
    }

    public static string DigitalDial(int metres,string mode)
    {
        (string ft8,string ft4,string wspr) = metres switch
        {
            160=>("1.840","","1.8366"),
            80=>("3.573","3.575","3.5686"),
            40=>("7.074","7.0475","7.0386"),
            30=>("10.136","10.140","10.1387"),
            20=>("14.074","14.080","14.0956"),
            17=>("18.100","18.104","18.1046"),
            15=>("21.074","21.140","21.0946"),
            12=>("24.915","24.919","24.9246"),
            10=>("28.074","28.180","28.1246"),
            6=>("50.313","50.318","50.293"),
            _=>("","","")
        };
        return Canonical(mode) switch {"FT8"=>ft8,"FT4"=>ft4,"WSPR"=>wspr,_=>""};
    }
}
