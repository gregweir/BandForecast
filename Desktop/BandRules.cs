using Avalonia.Controls;
using Avalonia.Layout;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private bool rulesOpen;
    private int ruleBand=20;
    private Button RulesButton()=>Hint(Btn("Band rules",()=>{rulesOpen=true;RenderPage();}),
        "Compare the national band edges with your licence and type of signal. Receiver settings stay the same.");

    private Control BandRules()
    {
        var page=Stack(10);
        page.Children.Add(Pair(Text("Band rules",19,Ink,true),Btn("‹  Planner",()=>{rulesOpen=false;ResetTime();RenderPage();})));
        var station=Station;
        bool us=station.Country=="United States";
        if(!us && station.Country!="Canada")
        {
            page.Children.Add(Card(Text("You can keep listening. To see local rules, confirm Canada or the United States in Settings. Your grid alone cannot tell which rules apply.")));
            return page;
        }
        var bands=new ComboBox{ItemsSource=Privileges.Bands.Select(m=>$"{m} m").ToArray(),
            SelectedIndex=Privileges.Bands.ToList().IndexOf(ruleBand),HorizontalAlignment=HorizontalAlignment.Stretch};
        var modes=new ComboBox{ItemsSource=new[]{"SSB voice","CW (Morse)","Digital data"},
            SelectedIndex=station.Mode switch{"SSB voice"=>0,"CW"=>1,_=>2},HorizontalAlignment=HorizontalAlignment.Stretch};
        Avalonia.Automation.AutomationProperties.SetName(bands,"Band");
        Avalonia.Automation.AutomationProperties.SetName(modes,"Signal type for rules only");
        page.Children.Add(Pair(bands,modes,"2*,3*"));
        var allocation=Stack(5);
        page.Children.Add(Card(allocation));
        var tx=Stack(7);
        var area=new CheckBox{Content="I’m in the 50 states, DC, PR or USVI"};
        if(us && station.Qualification!="Listen only")page.Children.Add(area);
        var special=new CheckBox{Content=Text("My station is west of 130° W or south of 20° N (§97.307(f)(11))",13),IsVisible=false};
        page.Children.Add(special);
        page.Children.Add(Card(tx));
        var details=Stack(8);
        page.Children.Add(new Expander{Header="Limits & official sources",Content=details,HorizontalAlignment=HorizontalAlignment.Stretch});
        var guidance=Stack(5);
        page.Children.Add(new Expander{Header="Voluntary band plans",Content=guidance,HorizontalAlignment=HorizontalAlignment.Stretch});
        void Update()
        {
            if(bands.SelectedIndex<0 || modes.SelectedIndex<0)return;
            int m=ruleBand=Privileges.Bands[bands.SelectedIndex];
            var mode=(Emission)modes.SelectedIndex;
            special.IsVisible=us && area.IsChecked==true && m==40 && mode==Emission.Voice &&
                station.Qualification is "General" or "Advanced" or "Amateur Extra";
            var limits=Privileges.For(station,m,mode,area.IsChecked==true,special.IsVisible && special.IsChecked==true);
            var national=Privileges.Allocation(m);
            allocation.Children.Clear();
            tx.Children.Clear();
            details.Children.Clear();
            guidance.Children.Clear();
            guidance.Children.Add(Text("These guides explain where operators usually meet. They cannot give you permission to transmit.",13));
            guidance.Children.Add(Text((us?"ARRL · United States":"RAC · Canada")+" · Reference checked 26 Dec 2026",13,Muted));
            var link=new TextBox{IsReadOnly=true,TextWrapping=Avalonia.Media.TextWrapping.Wrap,
                Text=us?"https://www.arrl.org/band-plan":m==6?"https://www.rac.ca/operating/bandplans/":
                    "https://www.rac.ca/rac-0-30-mhz-band-plan/"};
            Avalonia.Automation.AutomationProperties.SetName(link,"Voluntary band plan address to copy");
            guidance.Children.Add(link);
            allocation.Children.Add(Text((us?"US Region 2":"Canada")+"   /   Amateur allocation",14,Accent,true));
            if(m==60)
            {
                allocation.Children.Add(Text("Channel centres   •   kHz",13,Muted));
                allocation.Children.Add(Text(string.Join("   ·   ",national.CentresHz.Select(h=>h/1000)),17,Ink,true));
                var segment=national.Ranges.Single();
                allocation.Children.Add(Text(FormattableString.Invariant($"Continuous segment   •   {segment.LowHz/1000d:0.0}–{segment.HighHz/1000d:0.0} kHz"),14,Ink,true));
                allocation.Children.Add(Text("The gaps are outside the allocation. Channel centres can differ from your radio’s dial.",13,Muted));
            }
            else allocation.Children.Add(Text(national.MHz+" MHz",18,Ink,true));
            allocation.Children.Add(Text("For listening examples, open Modes & help. Those dials give no transmit permission.",13,Muted));
            tx.Children.Add(Text("Transmit privileges   /   "+station.Qualification,15,Accent,true));
            if(limits.Empty)
            {
                tx.Children.Add(Text(station.Qualification=="Listen only"?"Listening only. Select your qualification in Settings to check transmit limits.":
                    us && area.IsChecked!=true?"Confirm your location above to check privileges. Other US areas are outside this guide.":
                    !us && station.Qualification=="Basic" && m!=6?"Basic alone covers 6 m here. The lower frequencies require an HF qualification.":
                    m==30 && mode==Emission.Voice?(us?"US rules exclude voice on 30 m.":"Ordinary SSB voice is too wide for Canada’s 1 kHz limit here."):
                    "No transmit range for this class and signal type. You can still listen."));
            }
            else
            {
                if(m==60)
                {
                    tx.Children.Add(Text("Four channels and the segment above",15,Ink,true));
                    tx.Children.Add(Text(us?"Channels   •   100 W ERP maximum\nSegment   •   9.15 W ERP maximum":"Canada limits each channel to 100 W ERP (peak envelope). See C21 before using the segment."));
                    tx.Children.Add(Text("Keep the signal within 2.8 kHz. ERP means effective radiated power and depends on antenna gain. Give priority to primary users."));
                }
                else tx.Children.Add(Text(limits.MHz+" MHz",17,Ink,true));
                tx.Children.Add(Text("Keep your whole signal inside one allowed space. Check the limits below before transmitting.",13,Muted));
                if(mode==Emission.Data)tx.Children.Add(Text("Data category only. Verify the exact digital signal and control rules separately. No beacon or automatic operation is assumed.",13,Muted));
                if(m!=60)details.Children.Add(Text(PowerNote(station,m,mode),13));
            }
            if(m==60)details.Children.Add(Text(us?
                "On discrete channels, CW uses the centre. For the specified voice, data and RTTY emissions the carrier may be 1.5 kHz lower. Keep data and RTTY transmissions short. Keep antenna gain records for antennas other than half-wave dipoles. See §§97.303(h), 307(f)(14), 309 and 313(i).":
                "C21 specifies voice 2K80J3E, data 2K80J2D, RTTY 60H0J2B and Morse 150HA1A. Avoid interference to fixed and mobile users. The app does not calculate a segment transmitter setting.",13));
            if(us && m==6 && mode==Emission.Data)details.Children.Add(Text("Data bandwidth up to 20 kHz. Check code and symbol rate rules under §97.307(f)(5).",13));
            if(m==30)details.Children.Add(Text("Avoid interference to foreign fixed services. Stop if necessary.",13));
            if(m==40)details.Children.Add(Text("Protect international broadcasts intended for Regions 1 and 3 on 7.2–7.3 MHz.",13));
            details.Children.Add(Text(us?"FCC • 47 CFR §§97.301–313, Region 2. Domestic licences only.":
                "ISED • RBR-4 issue 3, §10 and Schedule I. RIC-3 covers Basic certificates issued before 1 April 2002 and verified Honours equivalence.",13));
            details.Children.Add(Text($"Offline rules • {Privileges.Revision}. Check current rules and local restrictions. Voluntary band plans are separate.",13,Muted));
        }
        bands.SelectionChanged+=(_,_)=>Update();
        modes.SelectionChanged+=(_,_)=>Update();
        special.IsCheckedChanged+=(_,_)=>Update();
        area.IsCheckedChanged+=(_,_)=>Update();
        Update();
        return page;
    }

    private static string PowerNote(Station s,int m,Emission mode)
    {
        if(s.Country=="Canada")
        {
            int width=m switch{30=>1,10=>20,6=>30,_=>6};
            var output=s.Qualification=="Basic + Advanced"?"2250 W peak envelope for single sideband or 750 W carrier for other emissions":"560 W peak envelope for single sideband or 190 W carrier for other emissions";
            return $"Maximum bandwidth {width} kHz. RF output ceiling under §10 is {output}.";
        }
        int watts=m==30 || (m!=6 && s.Qualification is "Technician" or "Novice")?200:1500;
        return $"Use the minimum power needed. Output ceiling {watts} W peak envelope."+
            (mode==Emission.Data && m!=6?" Data bandwidth up to 2.8 kHz. Check permitted codes under §97.309.":"")+
            (m==10 && mode==Emission.Voice && s.Qualification is "Technician" or "Novice"?" Only J3E or R3E phone.":"");
    }
}
