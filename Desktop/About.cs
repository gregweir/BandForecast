using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using System.Reflection;

namespace BandForecast;

internal sealed partial class Widget
{
    private Button AboutButton()
    {
        var button=Hint(Btn("About",()=>{}),"Show the BandForecast version, developer, publisher and licence.");
        AutomationProperties.SetName(button,"About BandForecast");
        button.Click+=async (_,_)=>{
            await AboutDialog().ShowDialog(this);
            if(button.IsEffectivelyVisible)button.Focus(NavigationMethod.Tab);
        };
        return button;
    }

    private Window AboutDialog()
    {
        var assembly=typeof(Widget).Assembly;
        var version=assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version!.ToString(3);
        var dialog=new Window
        {
            Title="About BandForecast",RequestedThemeVariant=ActualThemeVariant,Background=Background,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Width=440,Height=prefs.LargerText?470:390,MinWidth=310,MinHeight=240
        };
        var panel=Stack(12);
        panel.Children.Add(Text("BandForecast",24,Ink,true));
        panel.Children.Add(Text($"Version {version}  •  Experimental predictions",14,Accent,true));
        panel.Children.Add(new Border{Height=3,Background=Paint(Dark?"DEB75B":"C59031")});
        var credits=Stack(6);
        void Row(string label,string value)
        {
            credits.Children.Add(Pair(Text(label,13,Muted),Text(value,15,Ink,true),"2*,5*"));
        }
        Row("Developer","Greg Weir, VA1GW");
        Row("Publisher","Tartanleaf.com Inc.");
        Row("Licence","MIT licence");
        panel.Children.Add(Card(credits));
        panel.Children.Add(Text("Developed for Tartanleaf. The MIT licence covers the original BandForecast code. Branding and third-party materials have separate terms."));
        panel.Children.Add(Text("See LICENSE, LICENSING.md and the Notices folder beside the app.",13,Muted));

        var close=Btn("Close",dialog.Close,true);
        close.IsCancel=true;
        close.HorizontalAlignment=HorizontalAlignment.Right;
        var layout=new Grid{RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=12};
        layout.Children.Add(new ScrollViewer{
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content=new Border{Padding=new Thickness(0,0,16,0),Child=panel}
        });
        Grid.SetRow(close,1);
        layout.Children.Add(close);
        dialog.Content=new Border{Background=Background,Padding=new Thickness(18),Child=layout};
        dialog.Opened+=(_,_)=>close.Focus(NavigationMethod.Tab);
        return dialog;
    }
}
