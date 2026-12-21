using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NewUI;

public partial class MainWindow
{
    [DllImport("user32.dll")]
    static extern bool PostMessageW(nint hwnd,uint message,nint key,nint data);

    async Task PressFunctionKey(int number)
    {
        var window=new WindowInteropHelper(this).Handle;
        int scan=((0x3A+number)<<16)|1;
        if(!PostMessageW(window,0x100,0x6F+number,scan) ||
           !PostMessageW(window,0x101,0x6F+number,scan|unchecked((int)0xC0000000)))
            throw new InvalidOperationException("Не удалось отправить клавишу");
        await Task.Delay(280);
    }

    async Task MeasureTransitions()
    {
        var frames=new List<double>();
        var watch=Stopwatch.StartNew();
        void Record(object? sender,EventArgs args) => frames.Add(watch.Elapsed.TotalMilliseconds);
        CompositionTarget.Rendering+=Record;
        for(int i=0;i<6;i++)
        {
            Toggle(Drawer);
            await Task.Delay(480);
        }
        CompositionTarget.Rendering-=Record;
        var times=frames.Zip(frames.Skip(1),(a,b)=>b-a).Order().ToArray();
        if(times.Length>0)
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"timing.txt"),
                $"WPF callbacks: {frames.Count}, median {times[times.Length/2]:F2} ms, p95 {times[times.Length*95/100]:F2} ms, max {times[^1]:F2} ms");
    }

    async Task Smoke()
    {
        static void Check(bool state)
        {
            if(!state) throw new InvalidOperationException("Ошибка проверки интерфейса");
        }
        Check(Catalog.IsUserApp("WinRAR",@"C:\Apps\WinRAR.exe",""));
        Check(Catalog.IsUserApp("Discord",@"C:\Apps\Update.exe","--processStart Discord.exe"));
        Check(!Catalog.IsUserApp("Справка WinRAR",@"C:\Apps\WinRAR.chm",""));
        Check(!Catalog.IsUserApp("Заказы",@"C:\Folders\Orders",""));
        Check(!Catalog.IsUserApp("Удалить игру",@"C:\Games\Launcher.exe",""));
        Check(!Catalog.IsUserApp("Game",@"C:\Games\Launcher.exe","/Uninstall"));
        Check(!Catalog.IsUserApp("Game",@"C:\Games\unins000.exe",""));
        Check(!Catalog.IsUserApp("Console",Path.Combine(Environment.SystemDirectory,"cmd.exe"),""));
        Check(StatusBar.ActualHeight==21);
        var commands=CommandList.Children.OfType<Button>().Select(b=>(RailAction)b.Tag).ToArray();
        Check(commands.Length==8 && commands.Count(c=>c.Admin)==2);
        foreach(var command in commands.Where(c=>c.Target!=null))
        {
            var start=command.StartInfo();
            Check(start.FileName=="ms-settings:" || File.Exists(start.FileName));
            Check((start.Verb=="runas")==command.Admin);
        }
        ShowRailCommands(ActualHeight-1);
        await Task.Delay(250);
        var last=CommandList.Children.OfType<Button>().Last();
        Check(RailCommands.IsVisible && last.TranslatePoint(new Point(0,last.ActualHeight),DesktopRoot).Y<=ActualHeight-8);
        Capture("rail-commands.png");
        ClosePanels();
        await Task.Delay(170);
        Check(!RailCommands.IsVisible);
        Check(SettingsButton.Template.FindName("Surface",SettingsButton) is Border {CornerRadius.TopLeft:0});
        Check(StatusBar.Template.FindName("Surface",StatusBar) is Border {CornerRadius.TopLeft:13});
        Check(new Typeface(Clock.FontFamily,Clock.FontStyle,Clock.FontWeight,Clock.FontStretch)
            .TryGetGlyphTypeface(out var face) && face.FontUri.ToString().Contains("Inter-SemiBold",StringComparison.OrdinalIgnoreCase));
        Check(new Typeface(Query.FontFamily,Query.FontStyle,Query.FontWeight,Query.FontStretch)
            .TryGetGlyphTypeface(out var regular) && regular.FontUri.ToString().Contains("Inter-Regular",StringComparison.OrdinalIgnoreCase));
        for(int i=0;i<2;i++)
        {
            await PressFunctionKey(1);
            Check(Query.IsKeyboardFocused && Drawer.IsVisible);
            Check(RailScale.ScaleX==1.25 && RailScale.ScaleY==1.25 && Drawer.Margin.Left==40);
            await PressFunctionKey(1);
            Check(!Drawer.IsVisible && IsKeyboardFocusWithin);
            Check(RailScale.ScaleX==1 && RailScale.ScaleY==1 && !Drawer.IsVisible);
            await PressFunctionKey(2);
            Check(full && !Rail.IsVisible);
            await PressFunctionKey(1);
            Check(Query.IsKeyboardFocused && Rail.IsVisible);
            await PressFunctionKey(2);
            Check(!full && !Drawer.IsVisible && Rail.IsVisible && IsKeyboardFocusWithin);
        }
        Toggle(Drawer);
        void Arrow(Key key)=>Query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(Query)!,Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        if(apps.Length>1)
        {
            Check(Selector.GetIsSelected(Results.Children[0]));
            Arrow(Key.Up);
            Check(selectedResult==0);
            Arrow(Key.Down);
            Check(selectedResult==1 && Selector.GetIsSelected(Results.Children[1]) &&
                !Selector.GetIsSelected(Results.Children[0]) && Query.IsKeyboardFocused);
            Arrow(Key.Up);
            Check(selectedResult==0);
            Arrow(Key.Down);
            Query.Text=apps[1].Name;
            Check(selectedResult==0 && Selector.GetIsSelected(Results.Children[0]));
        }
        Query.Text=Guid.NewGuid().ToString();
        Arrow(Key.Down);
        Check(Results.Children.Count==0 && selectedResult==-1);
        Query.Clear();
        Check(Results.Children.Count==apps.Length);
        Toggle(Settings);
        await Task.Delay(550);
        Check(Settings.IsVisible && !Drawer.IsVisible);
        OpenWeather(this,new RoutedEventArgs());
        Check(CitySettings.IsVisible && CityInput.IsKeyboardFocused);
        BackSettings(this,new RoutedEventArgs());
        Check(SettingsHome.IsVisible);
        ShowUpdates(this,new RoutedEventArgs());
        Check(UpdatePage.IsVisible && UpdateVersion.Text.Contains(AlphaSource.Display(AlphaSource.Build)) && UpdateAction.IsEnabled);
        BackSettings(this,new RoutedEventArgs());
        Simulate(this,new RoutedEventArgs());
        Check(!Rail.IsVisible && !StatusBar.IsVisible);
        Toggle(Drawer);
        Check(Drawer.IsVisible && Rail.IsVisible && StatusBar.IsVisible);
        Simulate(this,new RoutedEventArgs());
        Toggle(SystemPanel);
        Check(SystemPanel.IsVisible);
        SystemPanel.UpdateLayout();
        Check(Panel.GetZIndex(SystemPanel)>Panel.GetZIndex(Edge));
        Check(HoverZone.ActualWidth==32 && HoverZone.ActualHeight==460);
        ClosePanels();
        SetIsland(true);
        if(SystemParameters.ClientAreaAnimation) Check(IslandScale.ScaleY==.5);
        await Task.Delay(1250);
        Check(IslandScale.ScaleY==1 && Island.IsVisible);
        Check(GaugeClip.Transform==IslandScale);
        var inset=Gauges.TranslatePoint(new Point(),Island);
        Check(Math.Abs(inset.X-13)<.5 && Math.Abs(inset.Y-GaugeClip.Rect.Top-13)<.5);
        var desktop=Capture("preview.png");
        SetIsland(false);
        await Task.Delay(110);
        double scale=IslandScale.ScaleY;
        SetIsland(true);
        if(SystemParameters.ClientAreaAnimation) Check(Math.Abs(IslandScale.ScaleY-scale)<.001);
        await Task.Delay(550);
        Check(IslandScale.ScaleY==1 && Island.IsVisible);
        Toggle(Drawer);
        Query.Text="";
        await Task.Delay(550);
        Check(IslandScale.ScaleY==.5 && !Island.IsVisible);
        Check(HoverZone.ActualWidth==32 && HandleBrush.Opacity==1);
        var city=new City("Лондон","Англия",51.51,-.13,"Europe/London");
        var now=DateTimeOffset.UtcNow;
        var reading=new Conditions(7.2,Sky.Rain,true,now,"MET Norway");
        var cache=Path.Combine(AppContext.BaseDirectory,"smoke-weather.json");
        try
        {
            var service=new WeatherService(cache,(_,_)=>Task.FromResult<Conditions?>(reading));
            Check(service.Choose(city));
            var restarted=new WeatherService(cache,(_,_)=>Task.FromResult<Conditions?>(null));
            restarted.Tick();
            Check(restarted.Offline && restarted.Current==new WeatherService.Snapshot(city,reading));
            DisplayWeather(restarted.Current,true,now.AddHours(6).AddSeconds(-1));
            Check(!WeatherAge.IsVisible && WeatherData.IsVisible);
            DisplayWeather(restarted.Current,true,now.AddHours(6));
            Check(WeatherAge.IsVisible && WeatherAge.Text.Contains(city.Local(now).ToString("dd.MM.yyyy")));
            Check(restarted.Choose(city with {Name="Другой город"}) && restarted.Current?.Reading==null);
        }
        finally { File.Delete(cache); }
        if(Environment.GetCommandLineArgs().Contains("--weather-live"))
        {
            city=(await WeatherApi.Find("Лондон",default)).First(c=>c.Zone=="Europe/London");
            reading=await WeatherApi.Current(city,default)??throw new InvalidOperationException("Нет погоды");
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"weather-test.txt"),$"{city.Name}: {reading}");
        }
        DisplayWeather(new(city,reading),false,DateTimeOffset.UtcNow);
        var menu=Capture("menu.png");
        // Check the additive falloff against the unchanged background on the same scanline.
        byte[] Pixel(BitmapSource bitmap,int x)
        {
            byte[] pixel=new byte[4];
            bitmap.CopyPixels(new Int32Rect(x,bitmap.PixelHeight-12,1,1),pixel,4,0);
            return pixel;
        }
        var edge=(int)MenuBody.TranslatePoint(new Point(MenuBody.ActualWidth,0),DesktopRoot).X;
        var delta=Pixel(menu,edge+3).Zip(Pixel(desktop,edge+3),(a,b)=>a-b).ToArray();
        Check(delta[2]>delta[0] && delta[0]>delta[1] && delta[1]>0);
        Check(Pixel(menu,edge+23).SequenceEqual(Pixel(desktop,edge+23)));
        Toggle(Drawer);
        await Task.Delay(45);
        var shift=(TranslateTransform)Drawer.RenderTransform;
        var before=shift.X;
        Check(Math.Abs(before+ContentShift.X+16*(1-MenuContent.Opacity))<.1);
        Check(Math.Abs(RailScale.ScaleX-1-.25*MenuContent.Opacity)<.001);
        Toggle(Drawer);
        if(SystemParameters.ClientAreaAnimation) Check(Math.Abs(before-shift.X)<1);
        await Task.Delay(550);
        Check(Drawer.IsVisible && shift.X==0 && ContentShift.X==0 && MenuContent.Opacity==1 && GlowFade.OpacityMask.Opacity==1);
        ClosePanels();
        await Task.Delay(170);
        Check(RailScale.ScaleX==1 && RailScale.ScaleY==1);
        Check(!Drawer.IsVisible && GlowFade.OpacityMask.Opacity==0);
        if(Environment.GetCommandLineArgs().Contains("--timing")) await MeasureTransitions();
        Close();
    }

    BitmapSource Capture(string file)
    {
        UpdateLayout();
        var root=(FrameworkElement)Content;
        var frame=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        frame.Render(root);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(frame));
        using var output=File.Create(Path.Combine(AppContext.BaseDirectory,file));
        png.Save(output);
        return frame;
    }
}
