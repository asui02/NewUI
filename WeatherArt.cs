using System.Windows;
using System.Windows.Media;

namespace NewUI;

public class WeatherArt : FrameworkElement
{
    private protected Sky sky;
    protected bool night;
    internal void Set(Sky condition,bool dark)
    {
        if(sky==condition && night==dark) return;
        sky=condition;
        night=dark;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<=0 || ActualHeight<=0) return;
        dc.PushTransform(new ScaleTransform(ActualWidth/268,ActualHeight/98));
        dc.PushClip(new RectangleGeometry(new Rect(0,0,268,98),14,14));
        var (top,bottom)=night ? ("#121935","#535387") : sky switch {
            Sky.Clear or Sky.Partly=>("#185B9A","#6AB3CD"),
            Sky.Storm=>("#302C49","#716084"),
            Sky.Snow or Sky.Fog=>("#455E79","#9BAFBD"),
            _=>("#26374F","#62889C")};
        dc.DrawRectangle(new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),
            (Color)ColorConverter.ConvertFromString(bottom),72),null,new Rect(0,0,268,98));
        var halo=new RadialGradientBrush(Color.FromArgb(72,213,234,255),Color.FromArgb(0,213,234,255));
        dc.DrawEllipse(halo,null,new Point(231,36),95,72);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(70,23,41,69)),null,
            Geometry.Parse("M0 75 Q35 57 74 79 T163 76 Q193 57 217 67 T268 57 V98 H0Z"));
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(104,14,30,51)),null,
            Geometry.Parse("M0 79 Q36 68 90 86 T200 83 Q239 66 268 78 V98 H0Z"));
        var random=new Random(31);
        var mist=new SolidColorBrush(Color.FromArgb(49,235,248,255));
        var rain=new Pen(mist,.8);
        for(int i=0;i<78;i++)
        {
            var p=new Point(random.Next(268),random.Next(98));
            if(sky is Sky.Rain or Sky.Drizzle or Sky.Sleet or Sky.Storm)
                dc.DrawLine(rain,p,new Point(p.X-3,p.Y+random.Next(5,14)));
            else if(sky==Sky.Snow || night) dc.DrawEllipse(mist,null,p,1,1);
        }
        dc.Pop();
        dc.Pop();
    }
}

public sealed class WeatherSymbol : WeatherArt
{
    protected override void OnRender(DrawingContext dc)
    {
        bool clear=sky==Sky.Clear;
        if(clear || sky==Sky.Partly)
        {
            if(!clear) dc.PushTransform(new MatrixTransform(.75,0,0,.75,10,-3));
            if(night) dc.DrawGeometry(Brushes.LemonChiffon,null,
                Geometry.Parse("M25 5 A17 17 0 1 0 39 27 A15 15 0 0 1 25 5Z"));
            else
            {
                dc.DrawEllipse(Brushes.Gold,null,new Point(22,22),11,11);
                for(int i=0;i<8;i++)
                {
                    dc.PushTransform(new RotateTransform(i*45,22,22));
                    dc.DrawRoundedRectangle(Brushes.Gold,null,new Rect(20.5,2,3,5),1.5,1.5);
                    dc.Pop();
                }
            }
            if(clear) return;
            dc.Pop();
        }
        bool dry=sky is Sky.Partly or Sky.Clouds;
        if(dry) dc.PushTransform(new TranslateTransform(0,6));
        dc.DrawGeometry(new LinearGradientBrush(Colors.White,Colors.LightSteelBlue,90),null,
            Geometry.Parse("M10 28 A8 8 0 0 1 10 12 A12 12 0 0 1 33 14 A7 7 0 0 1 34 28Z"));
        if(dry) { dc.Pop(); return; }
        if(sky==Sky.Storm)
            dc.DrawGeometry(Brushes.Gold,null,Geometry.Parse("M21 21 H29 L23 30 H28 L16 43 L19 33 H14Z"));
        else if(sky==Sky.Fog)
            for(int y=31;y<=37;y+=6) dc.DrawRoundedRectangle(Brushes.White,null,new Rect(8,y,28,2),1,1);
        else for(int x=12;x<=32;x+=10)
        {
            if(sky==Sky.Snow || sky==Sky.Sleet && x==22)
                dc.DrawEllipse(Brushes.White,null,new Point(x,35),2.3,2.3);
            else dc.DrawLine(new Pen(Brushes.LightSkyBlue,3),new Point(x,32),new Point(x-3,sky==Sky.Drizzle ? 36 : 40));
        }
    }
}
