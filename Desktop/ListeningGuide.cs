using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool guideOpen;
    private static readonly Uri LeafUri = new("avares://BandForecast/Tartanleaf.png");
    private static readonly Bitmap? Leaf = AssetLoader.Exists(LeafUri)?new Bitmap(AssetLoader.Open(LeafUri)):null;
    private static string AppName => Leaf is null?"BandForecast":"RadioBook BandForecast";
    private static T Hint<T>(T item,string help) where T:Control
    {
        ToolTip.SetTip(item,new TextBlock{Text=help,TextWrapping=TextWrapping.Wrap,MaxWidth=280});
        AutomationProperties.SetHelpText(item,help);
        return item;
    }
    private Control Brand(bool compact=false)
    {
        if(Leaf is null)return Text("BandForecast",compact?14:21,Ink,true);
        var words=Stack(0);
        if(!compact)words.Children.Add(Text("TARTANLEAF  /  RADIOBOOK",10,Accent,true));
        words.Children.Add(Text("BandForecast",compact?14:21,Ink,true));
        int size=compact?28:42;
        var leaf=new Image{Source=Leaf,Width=size,Height=size};
        RenderOptions.SetBitmapInterpolationMode(leaf,BitmapInterpolationMode.HighQuality);
        Control mark=leaf;
        if(Dark)
        {
            leaf.Width=leaf.Height=size-6;
            mark=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(8),
                Background=Paint("EEF3F0"),Child=leaf,VerticalAlignment=VerticalAlignment.Center};
        }
        return Hint(Pair(mark,words,"Auto,*"),"Tartanleaf RadioBook BandForecast • Local listening planner");
    }

    private static string FieldHelp(string label)=>label switch
    {
        "Grid"=>"A Maidenhead grid locates a small area. Use four or six characters, for example FN84 or FN84tl. More characters give a finer location.",
        "Custom grid"=>"Enter four or six characters, like FN84 or FN84tl. Changing the grid clears the old name. Tab to add a new one.",
        "Confirm country"=>"Where the receiving station is located. A grid can cross borders. Choose the country yourself.",
        "Qualification"=>"Your operator certificate or licence class. Used in Band rules only. Choose Listen only if unsure.",
        "Callsign (optional)"=>"An identifier for a radio station. Leave blank if you prefer. Stored on this device.",
        "Preferred route"=>"Distant (DX) listens for London, UK. Choose Custom to use the destination you set in Settings.",
        "Regional km"=>"Great-circle distance to an example destination west of your grid centre.",
        "Custom name"=>"Optional. Leave blank to show the grid. The grid sets the location.",
        "Mode"=>"Choose what to listen for. Open Modes & help for a comparison of receiver settings.",
        "Antenna"=>"Choose your receiving antenna. The description below explains the experimental approximation.",
        "Wire axis"=>"Choose the line between the wire ends, using true north. Either end gives the same axis.",
        "Loop plane"=>"Picture the upright loop from above. Choose the line you see, running along its width.",
        "Beam points"=>"Use the direction the beam faces, measured from true north. Toward target changes with your destination.",
        "Wire shape"=>"EFHW means end-fed half-wave. A sloper has one end higher. An inverted V has a high centre.",
        "Wire runs to"=>"Look along the wire from the end connected to your radio cable. Pick the nearest compass point using true north. Unsure averages directions.",
        "Low end"=>"Height above ground at the low end, or at both ends of an inverted V. Use the same unit as the top.",
        "Height"=>"For a sloper or inverted V use the highest point. Otherwise use the centre height. Enter whole metres or feet above ground.",
        "Lowest band"=>"For a 40–10 m end-fed half-wave (EFHW), choose 40 m. This sets the wire length in the model.",
        "Remote watts"=>"Assumed power of the station you hope to hear. Only the experimental model uses this value.",
        "Time zone"=>"The planner uses your chosen local time. NOAA and the advanced model table use UTC.",
        _=>"System follows your desktop appearance. Light and Dark override it."
    };

    private Control ListeningGuide()
    {
        var page=Stack(10);
        page.Children.Add(Pair(Text("Receiver dial guide",18,Ink,true),Btn("‹  Planner",()=>{guideOpen=false;RenderPage();})));
        var guide=Stack(6);
        guide.Children.Add(Text("Sample uses made-up activity to show how the planner works. Predictions use your route and antenna to estimate a typical month. They remain experimental. Neither detects signals.",13));
        guide.Children.Add(Text("NOAA updates in Settings show recent space weather separately. Check the time on the card. Only your receiver can confirm what you hear here.",13));
        guide.Children.Add(Text("The dial shows where to start listening. It says nothing about your licence. Confirm your country and qualification in Settings, then open Band rules for transmit limits. BandForecast cannot key a radio.",13));
        page.Children.Add(new Expander{Header="Sample, predictions and listening",Content=guide,HorizontalAlignment=HorizontalAlignment.Stretch});
        page.Children.Add(Text("Choose a mode to save it for the planner.",13,Muted));
        var choices=new WrapPanel{ItemSpacing=5,LineSpacing=5};
        foreach(var mode in Listening.Modes)
        {
            var button=Btn(mode,()=>{
                alertTune=null;
                prefs=prefs with {Station=Station with{Mode=mode}};
                Save();RenderPage();
            },mode==Station.Mode);
            choices.Children.Add(Hint(button,Listening.Explain(mode)));
        }
        page.Children.Add(choices);
        var note=Stack(5);
        note.Children.Add(Text(Station.Mode+"   /   Listening only",16,Paint("A0F0D1"),true));
        note.Children.Add(Text(Listening.Explain(Station.Mode),14,Brushes.White));
        page.Children.Add(Card(note,Paint("153952")));
        page.Children.Add(Text("Digital dial frequencies   /   MHz USB",15,Accent,true));
        page.Children.Add(Text("Use upper sideband. Enter the MHz value as shown, without adding the audio offset.",13,Muted));

        var table=Stack(2);
        Control Row(string[] entries,bool title=false)
        {
            var g=new Grid{ColumnDefinitions=new ColumnDefinitions("1*,1.2*,1.2*,1.2*")};
            for(int i=0;i<entries.Length;i++)
            {
                var value=Text(entries[i],13,title?Brushes.White:Ink,title||i==0);
                value.HorizontalAlignment=HorizontalAlignment.Center;
                var cell=new Border{Child=value,Padding=new Thickness(1,5),Background=title?Paint("196456"):
                    i>0 && Station.Mode==Listening.Modes[i+1]?Paint(Dark?"254F51":"CCEBDD"):Surface};
                Grid.SetColumn(cell,i);
                g.Children.Add(cell);
            }
            return g;
        }
        table.Children.Add(Row(["Band","FT8","FT4","WSPR"],true));
        foreach(int m in Listening.GuideBands)
        {
            string F(string mode)=>Listening.DigitalDial(m,mode) is {Length:>0} f?f:"—";
            table.Children.Add(Row([m+" m",F("FT8"),F("FT4"),F("WSPR")]));
        }
        page.Children.Add(table);
        page.Children.Add(Text("Voice & Morse   /   example starting points",15,Accent,true));
        foreach(var b in ExperimentalPlan.Bands)
            page.Children.Add(Text($"{b.Metres} m     {b.Voice.Replace(" "," MHz ")}     /     {b.CW.Replace(" "," MHz ")}",14));
        page.Children.Add(Text("The guide omits 60 m because it mixes channels and a continuous segment. A dash means no example. These are listening conventions, not evidence of activity or permission to transmit.",13,Muted));
        page.Children.Add(Text("Quick help",16,Accent,true));
        foreach(var item in new[]{
            "Band names such as 20 m refer to wavelength. MHz is the unit on your radio dial.",
            "DX means long distance. A bearing is measured clockwise from true north. East is 90° and south is 180°.",
            "UTC is a worldwide time standard. The planner uses your selected zone. The advanced table and NOAA use UTC.",
            "A spot means a receiver reported a signal. No report tells us nothing definite about reception.",
            "Kp indicates global magnetic disturbance. Solar flux measures solar radio output. Neither reading directly ranks a band.",
            "Predictions use typical conditions for the month. A star marks where to listen first. Even the best band can be quiet."
        })page.Children.Add(Text(item,13,Muted));
        page.Children.Add(Text("Dial references   /   WSJT-X and K7UV digital mode tables",12,Accent));
        return page;
    }
}
