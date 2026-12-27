using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BandForecast.Core;
using Geo=BandForecast.Core.Point;
using Pixel=Avalonia.Point;

namespace BandForecast;

internal sealed partial class Widget
{
    private Control Compass(double? bearing,int metres=0)
    {
        var rx=Station.Pattern();
        var view=new WireView(rx.WireDegrees,bearing);
        var pattern=rx.PatternFor(metres);
        var outline=Paint(Dark?"C9AEFF":"6840AB");
        var gold=Paint(Dark?"FFD496":"8A4E0D");
        var face=new Canvas{Width=102,Height=102,VerticalAlignment=VerticalAlignment.Center};
        var dial=new Dial(view,rx,Accent,gold,Paint(Dark?"537276":"ACC5BF"),Surface,pattern,outline,Paint(Dark?"5C477D":"E0D2FA"))
            {Width=102,Height=102};
        face.Children.Add(dial);
        foreach(var (label,x,y) in new[]{("N",51,7),("E",96,51),("S",51,95),("W",6,51)})
        {
            var mark=Text(label,11,label=="N"?Accent:Muted,true);
            mark.Measure(new Size(20,20));
            Canvas.SetLeft(mark,x-mark.DesiredSize.Width/2);
            Canvas.SetTop(mark,y-mark.DesiredSize.Height/2);
            face.Children.Add(mark);
        }
        string arrow=bearing.HasValue?"Target   "+Geo.Direction(bearing):"Destination direction unavailable";
        string line=view.Wire is int d?"Wire     "+Geo.Direction(d):"Wire direction unknown";
        string description=rx.EndFed?view.Explain(rx.Shape):rx.Assumption;
        if(rx.Vertical)line=rx.Kind+" • All directions";
        if(rx.Beam)line=rx.Heading is double heading
            ? (rx.WireDegrees==null?"Aimed at target":"Beam   "+Geo.Direction(heading)):"No beam heading";
        if(rx.Dipole || rx.Loop)
        {
            string[] axes=["N–S","NE–SW","E–W","SE–NW"];
            line=(rx.Loop?"Loop":"Wire")+"   "+(rx.WireDegrees is int axis?axes[axis/45]:"Axis unknown");
            if(rx.WireDegrees==null)description=rx.Loop?"Set Loop plane in Settings to see the pattern. Otherwise we average directions.":
                "Set Wire axis in Settings to see the pattern. Otherwise we average directions.";
        }
        string help="Top view, true north up. The arrow points toward the destination. The dot marks the cable end of the wire. Height and slope also affect reception.";
        if(!rx.EndFed)help="Top view, true north up. The arrow points toward the destination. "+rx.Assumption;
        if(pattern!=null)
        {
            description=rx.Vertical?"The circle means similar pickup in every direction. Local obstacles can change this.":
                rx.Beam?pattern.Guide()+" This is a generic beam estimate.":
                rx.Dipole?pattern.Guide()+" Pickup is strongest off the sides of the wire.":
                rx.Loop?pattern.Guide()+" Pickup is strongest along the loop’s plane.":
                pattern.Guide()+" Larger shaded areas mean stronger pickup.";
            help+=$" Experimental {rx.Kind} pattern at {pattern.MHz:0.##} MHz, averaged over arrival angles of 5° to 30°. It shows relative sensitivity, not range or live activity.";
        }
        AutomationProperties.SetName(face, $"{rx.Kind} compass. {arrow}. {line}. {description}");
        var labels=Stack(2);
        if(pattern!=null)labels.Children.Add(Text($"{metres} m pattern • Experimental",13,outline,true));
        labels.Children.Add(Text(arrow,13,Accent,true));
        labels.Children.Add(Text(line,13,gold,true));
        labels.Children.Add(Text(description,13,Ink));
        labels.VerticalAlignment=VerticalAlignment.Center;
        labels.Margin=new Thickness(0,0,7,0);
        Control display=pattern==null?face:new Viewbox{Child=face,Width=136,Height=136,VerticalAlignment=VerticalAlignment.Center};
        return Hint(Pair(display,labels,"Auto,*"),help);
    }

    private sealed class Dial(WireView view,ReceivePattern rx,IBrush arrow,IBrush wire,IBrush rim,IBrush fill,AzimuthPattern? pattern,IBrush outline,IBrush shade):Control
    {
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var centre=new Pixel(51,51);
            static Pixel At(double angle,double radius)
            {
                var (s,c)=Math.SinCos(angle*Math.PI/180);
                return new Pixel(51+radius*s,51-radius*c);
            }
            var edge=new Pen(rim,1);
            context.DrawEllipse(fill,edge,centre,36,36);
            for(int i=0;i<24;i++)
                context.DrawLine(edge,At(i*15,i%3==0?31:34),At(i*15,36));
            if(pattern!=null)
            {
                var path=new StreamGeometry();
                using(var g=path.Open())
                {
                    Pixel Edge(int a)=>At(a,32*Math.Sqrt(pattern.RelativePower[a]));
                    g.BeginFigure(Edge(0),true);
                    for(int a=1;a<360;a++)g.LineTo(Edge(a));
                    g.EndFigure(true);
                }
                context.DrawGeometry(shade,new Pen(outline,1.2),path);
            }
            if(rx.Beam && rx.Heading is double front)
            {
                // Short transverse elements distinguish the beam from the route arrow.
                var boom=new Pen(wire,4);
                context.DrawLine(boom,At(front,-12),At(front,24));
                foreach(double r in new[]{-9d,5d,19d})
                {
                    var mid=At(front,r);
                    var across=At(front+90,10-r*.18)-centre;
                    context.DrawLine(new Pen(wire,2.5),mid-across,mid+across);
                }
            }
            else if(view.Wire is int direction)
            {
                context.DrawLine(new Pen(wire,5),At(direction,-25),At(direction,26));
                if(rx.EndFed)context.DrawEllipse(fill,new Pen(wire,2.5),At(direction,-25),3.5,3.5);
            }
            if(view.Destination is double bearing)
            {
                // A narrower shaft and outlined head keep coincident bearings legible.
                foreach(var pen in new[]{new Pen(fill,4.5),new Pen(arrow,2.5)})
                {
                    context.DrawLine(pen,centre,At(bearing,33));
                    context.DrawLine(pen,At(bearing,33),At(bearing-12,24));
                    context.DrawLine(pen,At(bearing,33),At(bearing+12,24));
                }
                context.DrawEllipse(arrow,new Pen(fill,1),centre,3,3);
            }
        }
    }
}
