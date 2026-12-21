using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static NewUI.DwmThumbnails;

namespace NewUI;

internal static class DwmThumbnails
{
    [StructLayout(LayoutKind.Sequential)] internal struct NativeSize { public int Width,Height; }
    [StructLayout(LayoutKind.Sequential)] internal struct Bounds { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Properties
    {
        public uint Flags;
        public Bounds Destination,Source;
        public byte Opacity;
        public int Visible,ClientOnly;
    }
    [DllImport("dwmapi.dll")] internal static extern int DwmRegisterThumbnail(nint destination,nint source,out nint thumbnail);
    [DllImport("dwmapi.dll")] internal static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] internal static extern int DwmQueryThumbnailSourceSize(nint thumbnail,out NativeSize size);
    [DllImport("dwmapi.dll")] internal static extern int DwmUpdateThumbnailProperties(nint thumbnail,ref Properties properties);
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
}

// An opaque, non-activating top-level window is a DWM thumbnail destination.
internal sealed class TaskPreview : Window
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Bounds rect);

    readonly MainWindow desktop;
    readonly Action<TaskWindow> select;
    const int OuterInset=3,CardInset=3,CardHeight=160;
    readonly StackPanel cards=new(){Margin=new Thickness(OuterInset)};
    readonly KeySpline revealCurve=new(.32,0,.28,1);
    TimeSpan? revealStart;
    double startOpacity;
    bool disappearing;
    int targetX,targetY,slide;
    readonly List<(TaskWindow Task,Border Card,Border Slot,TextBlock Title,nint Thumbnail)> live=new();
    readonly nint handle;
    readonly int capacity;
    readonly Style buttonStyle;
    TaskWindow[] items=[];
    int page;
    nint active;
    internal TaskButton Anchor {get;}

    internal TaskPreview(TaskButton anchor,MainWindow view,Action<TaskWindow> choose)
    {
        desktop=view;
        Anchor=anchor;
        select=choose;
        buttonStyle=(Style)view.FindResource(typeof(Button));
        Title="NewUI · Окна";
        Width=264;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        ShowActivated=false;
        ShowInTaskbar=false;
        Topmost=true;
        FontFamily=view.FontFamily;
        FontSize=12;
        Foreground=Brushes.White;
        Background=new SolidColorBrush(Color.FromRgb(22,23,27));
        Content=cards;
        capacity=Math.Clamp((int)((view.ActualHeight-76)/CardHeight),1,5);
        handle=new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(handle)!.AddHook(NoActivate);
        int round=2;
        DwmSetWindowAttribute(handle,33,ref round,sizeof(int));
        PreviewMouseWheel+=(_,e)=>ChangePage(e.Delta>0 ? -1 : 1);
        Closing+=(_,_)=>{
            CompositionTarget.Rendering-=RevealFrame;
            ReleaseThumbnails();
        };
        ContentRendered+=(_,_)=>{ if(IsVisible) LayoutThumbnails(); };
    }

    static nint NoActivate(nint hwnd,int msg,nint w,nint l,ref bool handled)
    {
        if(msg!=0x21) return 0;
        handled=true;
        return 3;
    }

    void ReleaseThumbnails()
    {
        foreach(var entry in live)
            if(entry.Thumbnail!=0) DwmUnregisterThumbnail(entry.Thumbnail);
        live.Clear();
    }

    internal void Refresh(nint focus)
    {
        if(disappearing) return;
        active=focus;
        if(!items.Select(t=>(t.Handle,t.Pid)).SequenceEqual(Anchor.Items.Select(t=>(t.Handle,t.Pid))))
        {
            items=Anchor.Items;
            page=Math.Min(page,(items.Length-1)/capacity);
            Rebuild();
        }
        else
        {
            if(items!=Anchor.Items)
            {
                items=Anchor.Items;
                for(int i=0;i<live.Count;i++)
                {
                    var current=items[page*capacity+i];
                    var entry=live[i];
                    entry.Title.Text=current.Title;
                    var buttons=(Grid)entry.Card.Child;
                    AutomationProperties.SetName(buttons.Children[0],current.Title);
                    AutomationProperties.SetName(buttons.Children[1],"Закрыть "+current.Title);
                }
                LayoutThumbnails();
            }
            Highlight();
        }
    }

    static readonly Brush FocusColor=new SolidColorBrush(Color.FromRgb(112,202,255));
    void Highlight()
    {
        foreach(var entry in live)
        {
            entry.Card.BorderBrush=entry.Task.Handle==active ? FocusColor : Brushes.Transparent;
            AutomationProperties.SetItemStatus(((Grid)entry.Card.Child).Children[0],entry.Task.Handle==active ? "В фокусе" : "");
        }
    }

    Button Control(string caption,string hint,Action click)
    {
        var button=new Button{Style=buttonStyle,Content=caption,MinHeight=0,Width=28,Height=26,
            Padding=new Thickness(0),FontSize=16,Focusable=false,HorizontalContentAlignment=HorizontalAlignment.Center};
        AutomationProperties.SetName(button,hint);
        button.Click+=(_,_)=>click();
        return button;
    }

    void AddCard(TaskWindow task)
    {
        var slot=new Border{Height=122,Background=new SolidColorBrush(Color.FromRgb(13,14,17)),CornerRadius=new CornerRadius(6),
            Child=new Image{Source=task.Icon,Width=32,Height=32,Opacity=.65}};
        var heading=new DockPanel{Height=28,Margin=new Thickness(2,0,29,2)};
        if(task.Icon!=null) heading.Children.Add(new Image{Source=task.Icon,Width=16,Height=16,Margin=new Thickness(0,0,7,0)});
        var title=new TextBlock{Text=task.Title,FontSize=12,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
        heading.Children.Add(title);
        var open=new Button{Style=buttonStyle,Padding=new Thickness(CardInset),Focusable=false,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=new StackPanel{Children={heading,slot}}};
        AutomationProperties.SetName(open,task.Title);
        AutomationProperties.SetAutomationId(open,$"Preview_{task.Handle}");
        open.Click+=(_,_)=>select(task);
        var close=Control("×","Закрыть "+task.Title,()=>WindowCatalog.RequestClose(task));
        AutomationProperties.SetAutomationId(close,$"Close_{task.Handle}");
        close.HorizontalAlignment=HorizontalAlignment.Right;
        close.VerticalAlignment=VerticalAlignment.Top;
        close.Margin=new Thickness(0,CardInset,CardInset,0);
        var card=new Border{Height=CardHeight,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),
            Child=new Grid{Children={open,close}}};
        cards.Children.Add(card);
        nint thumb=0;
        if(WindowCatalog.Valid(task) && DwmRegisterThumbnail(handle,task.Handle,out thumb)!=0) thumb=0;
        live.Add((task,card,slot,title,thumb));
    }

    int Pages=>(items.Length+capacity-1)/capacity;
    void ChangePage(int delta)
    {
        if(page+delta<0 || page+delta>=Pages) return;
        page+=delta;
        Rebuild();
    }

    void Rebuild()
    {
        ReleaseThumbnails();
        cards.Children.Clear();
        foreach(var item in items.Skip(page*capacity).Take(capacity)) AddCard(item);
        if(Pages>1)
        {
            var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Height=32};
            footer.Children.Add(Control("‹","Назад",()=>ChangePage(-1)));
            footer.Children.Add(new TextBlock{Text=$"{page+1} / {Pages}",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,12,0)});
            footer.Children.Add(Control("›","Далее",()=>ChangePage(1)));
            cards.Children.Add(footer);
        }
        Highlight();
        Height=2*OuterInset+live.Count*CardHeight+(Pages>1 ? 32 : 0);
        GetWindowRect(new WindowInteropHelper(desktop).Handle,out var screen);
        var point=Anchor.PointToScreen(new Point(Anchor.ActualWidth,Anchor.ActualHeight/2));
        var dpi=VisualTreeHelper.GetDpi(Anchor);
        int w=(int)Math.Ceiling(Width*dpi.DpiScaleX),h=(int)Math.Ceiling(Height*dpi.DpiScaleY);
        targetX=(int)Math.Round(point.X+3*dpi.DpiScaleX);
        targetY=Math.Clamp((int)point.Y-h/2,screen.T+6,Math.Max(screen.T+6,screen.B-h-6));
        bool animate=!IsVisible && SystemParameters.ClientAreaAnimation;
        slide=(int)Math.Round(12*dpi.DpiScaleY);
        if(targetY+h+slide>screen.B) slide=-slide;
        if(animate) cards.Opacity=0;
        SetWindowPos(handle,-1,targetX,targetY+(int)Math.Round(slide*(1-cards.Opacity)),w,h,0x10);
        if(!IsVisible) Show();
        LayoutThumbnails();
        if(animate) BeginTransition(false);
    }

    internal void Dismiss()
    {
        if(disappearing) return;
        if(!SystemParameters.ClientAreaAnimation || cards.Opacity<=0) Close();
        else BeginTransition(true);
    }

    internal void Resume(nint focus)
    {
        if(!disappearing) return;
        BeginTransition(false);
        Refresh(focus);
    }

    void BeginTransition(bool hide)
    {
        disappearing=hide;
        startOpacity=cards.Opacity;
        revealStart=null;
        CompositionTarget.Rendering-=RevealFrame;
        CompositionTarget.Rendering+=RevealFrame;
    }

    void RevealFrame(object? sender,EventArgs args)
    {
        var now=((RenderingEventArgs)args).RenderingTime;
        revealStart??=now;
        double end=disappearing ? 0 : 1;
        double duration=Math.Max(60,(disappearing ? 170 : 210)*Math.Abs(end-startOpacity));
        double progress=Math.Clamp((now-revealStart.Value).TotalMilliseconds/duration,0,1);
        double opacity=startOpacity+(end-startOpacity)*revealCurve.GetSplineProgress(progress);
        cards.Opacity=opacity;
        // DWM composites live thumbnails separately from WPF's visual tree.
        var props=new Properties{Flags=4,Opacity=(byte)Math.Round(255*opacity)};
        foreach(var entry in live)
            if(entry.Thumbnail!=0) DwmUpdateThumbnailProperties(entry.Thumbnail,ref props);
        int y=targetY+(int)Math.Round(slide*(1-opacity));
        SetWindowPos(handle,0,targetX,y,0,0,0x15); // keep size, stacking order and focus
        if(progress>=1)
        {
            CompositionTarget.Rendering-=RevealFrame;
            if(disappearing) Close();
        }
    }

    void LayoutThumbnails()
    {
        UpdateLayout();
        var dpi=VisualTreeHelper.GetDpi(this);
        foreach(var (_,_,slot,_,thumb) in live)
        {
            if(thumb==0 || DwmQueryThumbnailSourceSize(thumb,out var size)!=0 || size.Width<=0 || size.Height<=0) continue;
            var p=slot.TranslatePoint(new Point(),this);
            double width=slot.ActualWidth*dpi.DpiScaleX,height=slot.ActualHeight*dpi.DpiScaleY;
            double fit=Math.Min(width/size.Width,height/size.Height);
            int w=(int)(fit*size.Width),h=(int)(fit*size.Height);
            int x=(int)(p.X*dpi.DpiScaleX+(width-w)/2),y=(int)(p.Y*dpi.DpiScaleY+(height-h)/2);
            var props=new Properties{Flags=1|4|8,Visible=1,Opacity=(byte)Math.Round(cards.Opacity*255),
                Destination=new Bounds{L=x,T=y,R=x+w,B=y+h}};
            if(DwmUpdateThumbnailProperties(thumb,ref props)==0) slot.Child.Visibility=Visibility.Hidden;
        }
    }
}
