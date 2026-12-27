using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using BandForecast.Core;

namespace BandForecast;

internal sealed partial class Widget
{
    private enum TownUse { Setup, Station, Destination, Favourite }

    private Control TownPicker(Action<Town?> close,out TextBox search,TownUse use=TownUse.Setup)
    {
        var page=Stack(9);
        page.Margin=new Thickness(14,12,19,12);
        page.Children.Add(Btn(use==TownUse.Setup?"Back to setup":use==TownUse.Favourite?"Back to favourites":"Back to Settings",()=>close(null)));
        page.Children.Add(Text(use==TownUse.Destination?"Find a destination":use==TownUse.Favourite?"Add a favourite":"Find my town or city",21,Ink,true));
        page.Children.Add(Text(use==TownUse.Favourite?
            "Choose a town to save its name and approximate grid on this device. Your current destination stays the same.":
            use==TownUse.Destination?
            "Search stays on this device. Choosing a town fills in its name and approximate grid. Your station stays the same.":
            "Enter just the town name. Search is offline. Your town name won’t be saved.",13,Muted));
        var input=search=new TextBox{PlaceholderText="Town or city name only",MaxLength=100,FontSize=14*FontScale};
        AutomationProperties.SetName(input,"Town or city");
        page.Children.Add(input);
        var status=Text("Choose a nearby town if yours isn’t listed. A town’s grid may differ from yours.",13,Muted);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var results=Stack(5);
        const int size=5;
        void Show(IReadOnlyList<Town> matches,int start)
        {
            var paging=results.IsKeyboardFocusWithin;
            results.Children.Clear();
            status.Text=matches.Count==0?"No matches. Try the first few letters or a nearby town.":
                $"Choose your area • {start+1}–{Math.Min(start+size,matches.Count)} of {matches.Count}";
            foreach(var town in matches.Skip(start).Take(size))
            {
                var label=$"{town.Name}, {town.Region}  •  {town.Grid}";
                bool includeZone=matches.Any(other=>other.Name==town.Name && other.Region==town.Region &&
                    other.Grid==town.Grid && other.Zone!=town.Zone);
                if(includeZone)label+=$"  •  {town.Zone}";
                var choice=Btn(label,()=>close(town));
                choice.Content=Text(label,14,Ink);
                AutomationProperties.SetName(choice,$"{town.Name}, {town.Region}, grid {town.Grid}"+
                    (includeZone?$", time zone {town.Zone}":""));
                choice.HorizontalAlignment=HorizontalAlignment.Stretch;
                choice.HorizontalContentAlignment=HorizontalAlignment.Left;
                results.Children.Add(choice);
            }
            var nav=new WrapPanel{ItemSpacing=6};
            if(start>0)nav.Children.Add(Btn("Previous",()=>Show(matches,start-size)));
            if(start+size<matches.Count)nav.Children.Add(Btn("More places",()=>Show(matches,start+size)));
            results.Children.Add(nav);
            if(paging && results.Children[0] is Button first)first.Focus(NavigationMethod.Tab);
        }
        int revision=0;
        var find=Btn("Search",()=>{},true);
        find.IsEnabled=false;
        input.TextChanging+=(_,_)=>{
            revision++;
            results.Children.Clear();
            status.Text="Press Enter or choose Search.";
            find.IsEnabled=input.Text?.Any(char.IsLetterOrDigit)==true;
        };
        async Task Search()
        {
            if(!find.IsEnabled)return;
            var current=revision;
            var query=input.Text!;
            // Move focus before disabling the button. Never move it on completion
            // if the operator has already left the search.
            if(find.IsFocused)input.Focus(NavigationMethod.Tab);
            find.IsEnabled=false;
            status.Text="Searching on this device…";
            try
            {
                var matches=await Task.Run(()=>TownLookup.Find(query));
                if(current==revision)Show(matches,0);
            }
            catch(Exception e) when(e is IOException or InvalidDataException)
            {
                if(current==revision)status.Text="Town list unavailable. Go back to enter a grid manually.";
            }
            finally {if(current==revision)find.IsEnabled=true;}
        }
        find.Click+=async (_,_)=>await Search();
        input.KeyDown+=async (_,e)=>{if(e.Key==Key.Enter){e.Handled=true;await Search();}};
        page.Children.Add(find);
        page.Children.Add(status);
        page.Children.Add(results);
        page.Children.Add(Text("Town data © GeoNames • CC BY 4.0",12,Muted));
        return page;
    }
}
