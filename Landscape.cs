using System.Windows;
using System.Windows.Media;

namespace NewUI;

// Static vector wallpaper, independent of the metric refresh timer.
public sealed class Landscape : FrameworkElement
{
    static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush Ink(string hex) => new(Hex(hex));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var sky = new LinearGradientBrush(Hex("#93B4C4"), Hex("#FFDEB5"), 90);
        sky.GradientStops.Add(new(Hex("#E1D2C7"), .39));
        sky.GradientStops.Add(new(Hex("#FFBD91"), .65));
        dc.DrawRectangle(sky, null, new Rect(0,0,w,h));
        double r = .082 * Math.Min(w,h);
        Point sun = new(.645*w, .415*h);
        dc.DrawEllipse(new RadialGradientBrush(Hex("#FFFFEAB0"), Hex("#00FFDFAE")), null, sun, r*4, r*4);
        dc.DrawEllipse(Ink("#FFF2D4"), null, sun, r,r);
        dc.PushTransform(new ScaleTransform(w/1200,h/740));
        void Layer(string color, string data) => dc.DrawGeometry(Ink(color), null, Geometry.Parse(data));
        Layer("#D19989","M0,332 Q180,372 240,346 T490,371 Q620,415 753,409 Q834,405 951,351 T1200,310 V740 H0 Z");
        Layer("#A27C80","M0,245 C252,251 284,404 546,416 S840,485 1022,394 Q1156,337 1200,359 V740 H0 Z");
        Layer("#695F74","M0,304 C190,313 227,410 395,429 S580,470 700,479 Q876,485 997,412 Q1120,352 1200,373 V740 H0 Z");
        dc.DrawRectangle(new LinearGradientBrush(Hex("#FAB792"),Hex("#576580"),90),null,new Rect(0,465,1200,275));
        var rng = new Random(231);
        for(int i=0;i<180;i++)
        {
            double y = rng.NextDouble()*190;
            dc.DrawRoundedRectangle(Ink("#50FFE1AE"), null,
                new Rect(774+(rng.NextDouble()-.5)*(100+y)-20,465+y,rng.Next(4,58),1.2),1,1);
        }
        Layer("#47465D","M0,372 C118,379 273,468 365,475 Q454,482 554,524 L290,539 L0,578 Z");
        Layer("#2E394D","M1200,414 Q1130,423 1048,475 T843,545 Q905,556 991,551 L1200,570 Z");
        Layer("#1B2A3F","M0,472 Q138,484 275,566 T598,656 Q854,696 1200,549 V740 H0 Z");
        Layer("#101E2B","M0,588 C230,578 339,756 675,702 S928,597 1200,571 V740 H0 Z");
        dc.Pop();
    }
}
