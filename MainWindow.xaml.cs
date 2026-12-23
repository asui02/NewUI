using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace NewUI;

public partial class MainWindow : Window
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--guard",var pid] && int.TryParse(pid,out int owner)) return ShellGuard.Run(owner);
        if(args.Contains("--restore")) return ShellGuard.RequestExit();
        bool installerLaunch=false;
        Velopack.VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnFirstRun(_=>installerLaunch=true)
            .OnRestarted(_=>installerLaunch=true)
            .Run();
        if(installerLaunch) return 0;
        if(args is ["--verify-feed",var path]) return AlphaSource.VerifyFile(path);
        if(args is ["--verify-previous",var previous]) return AlphaSource.VerifyFile(previous,true);
        if(args.Contains("--smoke") || args.Contains("--preview")) return new Application().Run(new MainWindow());
        return DesktopSession.Run();
    }

    internal DesktopSession? Session { get; set; }

    readonly CancellationTokenSource stopSampling = new();
    readonly DispatcherTimer hover = new(){Interval=TimeSpan.FromMilliseconds(300)};
    readonly List<(System.Windows.Shapes.Ellipse Arc, TextBlock Value)> rings = [];
    Entry[] apps = [];
    readonly Dictionary<Entry,Button> rows = new();
    bool full, warm;
    static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    static readonly Lazy<Geometry> Logo=new(()=>
    {
        using var stream=Application.GetResourceStream(new Uri("logo.svg",UriKind.Relative)).Stream;
        var path=XDocument.Load(stream).Descendants(XName.Get("path","http://www.w3.org/2000/svg")).Single();
        var geometry=Geometry.Parse(path.Attribute("d")!.Value);
        geometry.Freeze();
        return geometry;
    });

    public MainWindow()
    {
        InitializeComponent();
        MenuLogo.Data=Logo.Value;
        InitRailCommands();
        InitPreviews();
        InitWeather();
        InitUpdates();
        if(Environment.GetCommandLineArgs().Contains("--smoke")) DesktopBackground.Child=new Landscape();
        UpdateGlow();
        foreach(var (name,color) in new[]{("CPU","#FF7242"),("GPU","#26DFB3"),("RAM","#F8E74D"),("Диск","#85A8FF")})
            AddGauge(name,color);
        hover.Tick += (_,_) => { hover.Stop(); SetIsland(Edge.IsMouseOver); };
        Loaded += async (_,_) =>
        {
            DesktopRoot.Focus();
            if(Session==null && DesktopBackground.Child==Wallpaper)
                RefreshWallpaper();
            CachePanels(VisualTreeHelper.GetDpi(this).DpiScaleX);
            _ = SampleAsync(stopSampling.Token);
            try { apps = await Task.Run(Catalog.Scan); }
            catch(COMException)
            {
                Message.Text="Windows не удалось прочитать ярлыки приложений.";
                Error.Visibility=Visibility.Visible;
            }
            Populate();
            LoadIcons();
            if(Environment.GetCommandLineArgs().Contains("--smoke")) await Smoke();
        };
        DpiChanged+=(_,e)=>CachePanels(e.NewDpi.DpiScaleX);
        Closed += (_,_) => { stopSampling.Cancel(); hover.Stop(); };
    }

    void CachePanels(double scale)
    {
        foreach(var panel in new FrameworkElement[]{MenuContent,Settings,SystemPanel,Gauges})
            panel.CacheMode=new BitmapCache(scale){SnapsToDevicePixels=false};
    }

    async Task SampleAsync(CancellationToken token)
    {
        using var metrics=await Task.Run(()=>new Metrics());
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                var (online,samples)=await Task.Run(()=>(NetworkInterface.GetIsNetworkAvailable(),metrics.Sample()),token);
                if(token.IsCancellationRequested) return;
                Update(online,samples);
            } while(await timer.WaitForNextTickAsync(token));
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
    }

    void AddGauge(string name,string color)
    {
        var cell = new Grid {Width=40, Height=40};
        var arc = new System.Windows.Shapes.Ellipse {
            Stroke=(Brush)new BrushConverter().ConvertFromString(color)!, StrokeThickness=2.5,
            RenderTransformOrigin=new Point(.5,.5), RenderTransform=new RotateTransform(-90),
            StrokeDashArray=new DoubleCollection{0,60}
        };
        cell.Children.Add(new System.Windows.Shapes.Ellipse{Stroke=Brushes.DarkSlateGray,StrokeThickness=arc.StrokeThickness});
        cell.Children.Add(arc);
        cell.Children.Add(new TextBlock{Text=name,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center});
        if(Gauges.Children.Count>0) cell.Margin=new Thickness(0,6,0,0);
        var value = new TextBlock{Text="…",FontSize=13,LineHeight=16,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            Margin=new Thickness(0,2,0,0),TextAlignment=TextAlignment.Center};
        Gauges.Children.Add(cell);
        Gauges.Children.Add(value);
        rings.Add((arc,value));
    }
    void Update(bool online,double?[] samples)
    {
        Clock.Text = DateTime.Now.ToString("ddd, d MMM   HH:mm",Russian);
        MenuClock.Text=DateTime.Now.ToString("HH:mm",Russian);
        Indicators.Text = (online ? "\uE839" : "\uE871")+"    \uE767";
        Connection.Content = online ? "Сеть доступна   ↗" : "Нет подключения   ↗";
        for(int i=0;i<rings.Count;i++)
        {
            var (arc,value) = rings[i];
            var p = samples[i];
            var diameter=((Grid)arc.Parent).Width-arc.StrokeThickness;
            arc.StrokeDashArray = new DoubleCollection{(p??0)*Math.PI*diameter/(100*arc.StrokeThickness),60};
            value.Text = p.HasValue ? $"{p:0}%" : "—";
            value.ToolTip = p.HasValue ? null : "Нет данных";
        }
    }
    UIElement? activePanel;
    bool islandOpen;

    static void Animate<T>(T target, DependencyProperty property, double start, double end,
        Action? finished=null, bool soft=false,int milliseconds=210) where T:DependencyObject,IAnimatable
    {
        target.BeginAnimation(property,null);
        if(!SystemParameters.ClientAreaAnimation || Math.Abs(start-end)<.0001)
        {
            target.SetValue(property,end);
            finished?.Invoke();
            return;
        }
        // WPF reads the base value until the animation clock's first tick.
        target.SetValue(property,start);
        var duration=TimeSpan.FromMilliseconds(milliseconds);
        var curve=soft ? new KeySpline(.38,0,.30,1) : new KeySpline(.32,0,.28,1);
        var animation=new DoubleAnimationUsingKeyFrames { Duration=duration };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(start,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(end,KeyTime.FromTimeSpan(duration),curve));
        if(finished!=null) animation.Completed+=(_,_)=>finished();
        target.BeginAnimation(property,animation);
    }

    void Transition(UIElement panel,bool open,double offset,Action? closed=null)
    {
        bool hidden=panel.Visibility!=Visibility.Visible;
        if(hidden && !open) { closed?.Invoke(); return; }
        int duration=panel==RailCommands ? (open ? 150 : 100) : panel==Drawer && !open ? 100 : panel==Settings && !open ? 145 : 210;
        if(panel.RenderTransform is not TranslateTransform shift)
            panel.RenderTransform=shift=new TranslateTransform();
        panel.Visibility=Visibility.Visible;
        panel.IsHitTestVisible=open;
        if(!open && panel.IsKeyboardFocusWithin && Window.GetWindow(panel)?.Content is UIElement root) root.Focus();
        if(panel==RailCommands || panel==Settings)
            Animate(panel,OpacityProperty,hidden ? 0 : panel.Opacity,open ? 1 : 0,milliseconds:duration);
        if(panel==Drawer)
        {
            // The surface moves 300 DIP; the content only travels the last 16 DIP.
            // Counter-translate inside the clipped surface, keeping the rail stationary.
            Animate(ContentShift,TranslateTransform.XProperty,hidden ? 284 : ContentShift.X,open ? 0 : 284,milliseconds:duration);
            Animate(MenuContent,OpacityProperty,hidden ? 0 : MenuContent.Opacity,open ? 1 : 0,milliseconds:duration);
            double scale=open ? 1.25 : 1;
            Animate(RailScale,ScaleTransform.ScaleXProperty,RailScale.ScaleX,scale,milliseconds:duration);
            Animate(RailScale,ScaleTransform.ScaleYProperty,RailScale.ScaleY,scale,milliseconds:duration);
            var brush=GlowFade.OpacityMask as SolidColorBrush;
            if(brush==null) GlowFade.OpacityMask=brush=new SolidColorBrush(Colors.White);
            Animate(brush,Brush.OpacityProperty,hidden ? 0 : brush.Opacity,open ? 1 : 0,milliseconds:duration);
        }
        Animate(shift,TranslateTransform.XProperty,hidden ? offset : shift.X,open ? 0 : offset,()=>
        {
            if(open || panel.IsHitTestVisible) return;
            panel.Visibility=Visibility.Hidden;
            if(panel==Island) HoverZone.Width=32;
            closed?.Invoke();
        },milliseconds:duration);
    }
    void SetIsland(bool open)
    {
        hover.Stop();
        Handle.Visibility=full ? Visibility.Hidden : Visibility.Visible;
        if(islandOpen==open) return;
        islandOpen=open;
        Animate(HandleBrush,Brush.OpacityProperty,HandleBrush.Opacity,open ? 0 : 1,soft:true);
        if(open) HoverZone.Width=Island.Width;
        Animate(IslandScale,ScaleTransform.ScaleYProperty,
            Island.IsVisible ? IslandScale.ScaleY : .5,open ? 1 : .5);
        Transition(Island,open,Island.Width);
    }
    void EnterEdge(object sender,MouseEventArgs e)
    {
        hover.Stop();
        if(!islandOpen) hover.Start();
    }
    void LeaveEdge(object sender,MouseEventArgs e)
    {
        hover.Stop();
        if(islandOpen) hover.Start();
    }
    void ShowStats(object sender,RoutedEventArgs e)
    {
        if(!islandOpen) Session?.RaiseStats(this);
        else if(activePanel==null) Session?.ReturnToDesktop(this);
        SetIsland(!islandOpen);
    }
    double PanelOffset(UIElement panel) => panel==RailCommands ? -8 : panel==Drawer ? -300 : panel==SystemPanel ? 318 : -24;
    void ClosePanels(bool returnToDesktop=true)
    {
        HidePreview();
        var closing=activePanel;
        activePanel=null;
        SetIsland(false);
        if(IsActive && (Rail.IsKeyboardFocusWithin || StatusBar.IsKeyboardFocusWithin))
            DesktopRoot.Focus();
        if((closing==Drawer || closing==Settings) && returnToDesktop)
        {
            // Keep the host alive through the last frame, including a reversal on a second click.
            Transition(closing,false,PanelOffset(closing),()=>{
                if(activePanel==null && !islandOpen) Session?.ReturnToDesktop(this);
            });
        }
        else
        {
            if(closing!=null) Transition(closing,false,PanelOffset(closing));
            if(returnToDesktop && (closing!=null || !Drawer.IsVisible && !Settings.IsVisible)) Session?.ReturnToDesktop(this);
        }
        Error.Visibility=Visibility.Collapsed;
        StatusBar.Visibility=full ? Visibility.Collapsed : Visibility.Visible;
        Rail.Visibility=full || !railVisible ? Visibility.Collapsed : Visibility.Visible;
        StatusBar.Foreground=full || DesktopBackground.Child==Wallpaper ? Brushes.White : Brushes.Black;
    }
    void Toggle(UIElement panel)
    {
        bool wasOpen=panel==activePanel;
        ClosePanels(wasOpen);
        if(wasOpen) return;
        if(panel==Settings) WindowMotion.IsChecked=TaskMotion.Enabled;
        if(panel==Drawer || panel==Settings || panel==RailCommands) Session?.RaiseMenu(this,panel!=Settings);
        StatusBar.Visibility=Visibility.Visible;
        Rail.Visibility=railVisible ? Visibility.Visible : Visibility.Collapsed;
        activePanel=panel;
        Transition(panel,true,PanelOffset(panel));
        if(panel!=Drawer) return;
        RenderWeather();
        if(Query.Text.Length==0) ResetSelection();
        else Query.Clear();
        Query.Focus();
    }
    void MenuClick(object sender,RoutedEventArgs e) => Toggle(Drawer);
    void Preferences(object sender,RoutedEventArgs e) => Toggle(Settings);
    void Quick(object sender,RoutedEventArgs e) => Toggle(SystemPanel);
    void Dismiss(object sender,MouseButtonEventArgs e) => ClosePanels();
    void Exit(object sender,RoutedEventArgs e)
    {
        if(Session!=null) Session.Exit();
        else Close();
    }
    internal void OpenStart()
    {
        if(activePanel!=Drawer) Toggle(Drawer);
        Query.Focus();
    }
    internal void ToggleStart()
    {
        if(activePanel==Drawer) ClosePanels();
        else OpenStart();
    }
    internal void DismissStart() => ClosePanels();
    void Simulate(object sender,RoutedEventArgs e)
    {
        full=!full;
        Mock.Visibility=full ? Visibility.Visible : Visibility.Collapsed;
        ClosePanels();
    }
    internal void KeyPressed(object sender,KeyEventArgs e)
    {
        if(dragging && e.Key==Key.Escape) { FinishDrag(false); e.Handled=true; return; }
        if(e.IsRepeat) return;
        switch(e.Key)
        {
            case Key.F1: Toggle(Drawer); break;
            case Key.F2 when Session==null: Simulate(sender,e); break;
            case Key.Escape when activePanel==Settings && (CitySettings.IsVisible || UpdatePage.IsVisible): BackSettings(sender,e); break;
            case Key.Escape: ClosePanels(); break;
            default: return;
        }
        e.Handled=true;
    }
    void Intensity(object sender,RoutedPropertyChangedEventArgs<double> e) => Glow.Opacity=e.NewValue;
    void UpdateGlow()
    {
        var tint=warm ? Colors.Coral : Color.FromRgb(255,131,198);
        // Premultiplied source-over: RGBout = RGBsrc + RGBdst * (1 - Asrc).
        // Zero alpha leaves the backdrop intact, adding only emitted RGB.
        const int width=128;
        var pixels=new byte[width*4];
        for(int i=0;i<width;i++)
        {
            double x=(i+.5)*32/width;
            double amount=.58*Math.Pow(Math.Clamp((32-x)/22,0,1),2);
            pixels[i*4]=(byte)(tint.B*amount);
            pixels[i*4+1]=(byte)(tint.G*amount);
            pixels[i*4+2]=(byte)(tint.R*amount);
        }
        Glow.Source=BitmapSource.Create(width,1,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
    }
    void Tint(object sender,RoutedEventArgs e)
    {
        warm=!warm;
        UpdateGlow();
        Toggle(Drawer);
    }
    void LoadIcons()
    {
        var token=stopSampling.Token;
        var thread=new Thread(()=>
        {
            foreach(var batch in apps.Chunk(12))
            {
                if(token.IsCancellationRequested) return;
                var images=batch.Select(a=>(app:a,icon:AppIcons.Read(a.Path))).ToArray();
                Dispatcher.InvokeAsync(()=>
                {
                    foreach(var (app,icon) in images)
                        if(icon!=null && rows.TryGetValue(app,out var row))
                        {
                            var content=(DockPanel)row.Content;
                            content.Children.RemoveAt(0);
                            content.Children.Insert(0,new Image{Source=icon,Width=22,Height=22,Margin=new Thickness(0,0,12,0)});
                        }
                },DispatcherPriority.Background);
            }
        }){IsBackground=true,Name="NewUI Shell icons"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    int selectedResult=-1;

    void SelectResult(int index)
    {
        if(selectedResult>=0) Selector.SetIsSelected(Results.Children[selectedResult],false);
        selectedResult=index;
        if(index>=0) Selector.SetIsSelected(Results.Children[index],true);
    }

    void ResetSelection()
    {
        SelectResult(Results.Children.Count==0 ? -1 : 0);
        ResultScroll.ScrollToTop();
    }

    void Search(object sender,TextChangedEventArgs e) => Populate();
    void Populate()
    {
        var term=Query.Text.Trim();
        SelectResult(-1);
        Results.Children.Clear();
        foreach(var app in apps)
        {
            if(!rows.TryGetValue(app,out var row))
            {
                var content=new DockPanel();
                content.Children.Add(new TextBlock{Text="\uECAA",FontFamily=new FontFamily("Segoe Fluent Icons"),
                    FontSize=18,Width=22,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)});
                content.Children.Add(new TextBlock{Text=app.Name,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                row=new Button{Content=content,ToolTip=app.Path,Tag=app.Path,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                System.Windows.Automation.AutomationProperties.SetName(row,app.Name);
                row.Click+=RunPinned;
                rows.Add(app,row);
            }
            if(app.Name.Contains(term,StringComparison.CurrentCultureIgnoreCase)) Results.Children.Add(row);
        }
        ResultsLabel.Text=Results.Children.Count==0 ? "Ничего не найдено" :
            term.Length==0 ? "Поиск по приложениям" : $"Результаты · {Results.Children.Count}";
        ResultsLabel.Visibility=term.Length==0 && Results.Children.Count>0 ? Visibility.Collapsed : Visibility.Visible;
        ResetSelection();
    }
    void SearchKey(object sender,KeyEventArgs e)
    {
        if(selectedResult<0 || Keyboard.Modifiers!=ModifierKeys.None) return;
        if(e.Key is Key.Up or Key.Down)
        {
            e.Handled=true;
            int step=e.Key==Key.Down ? 1 : -1;
            SelectResult(Math.Clamp(selectedResult+step,0,Results.Children.Count-1));
            ((Button)Results.Children[selectedResult]).BringIntoView();
        }
        else if(e.Key==Key.Enter)
        {
            e.Handled=true;
            if(!e.IsRepeat) RunPinned(Results.Children[selectedResult],e);
        }
    }
    void RunPinned(object sender,RoutedEventArgs e) => Launch((string)((Button)sender).Tag);
    void Folder(object sender,RoutedEventArgs e)
    {
        string tag=(string)((Button)sender).Tag;
        Launch(tag=="Downloads" ? "shell:Downloads" : Environment.GetFolderPath(Enum.Parse<Environment.SpecialFolder>(tag)));
    }
    void Launch(string target)
    {
        ClosePanels();
        try
        {
            if(string.IsNullOrEmpty(target)) throw new DirectoryNotFoundException("Папка недоступна");
            // A child inheriting NewUI's "current" directory can block Velopack's rename on exit.
            Process.Start(new ProcessStartInfo(target){
                UseShellExecute=true,
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            })?.Dispose();
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Message.Text=ex.Message;
            Error.Visibility=Visibility.Visible;
        }
    }
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd,uint msg,nint wParam,nint lParam);
    void Volume(object sender,RoutedEventArgs e)
    {
        nint hwnd=new WindowInteropHelper(this).Handle;
        int command=int.Parse((string)((Button)sender).Tag);
        SendMessageW(hwnd,0x0319,hwnd,command<<16);
    }
}
