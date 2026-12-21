using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NewUI;

public partial class MainWindow
{
    static readonly string OrderFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NewUI",Environment.GetCommandLineArgs().Contains("--desktop-test") ? $"order.{Environment.ProcessId}.test" : "order.json");
    static List<string> railOrder=ReadOrder();
    readonly DispatcherTimer dragScroll=new(){Interval=TimeSpan.FromMilliseconds(35)};
    Button? dragIcon;
    Point dragStart;
    bool dragging;
    int dropIndex;

    static List<string> ReadOrder()
    {
        try
        {
            if(File.Exists(OrderFile)) return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(OrderFile))??[];
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    static string OrderKey(Button b)=>b is TaskButton ? "app:"+b.Tag : "quick:"+b.Content;

    void ApplyRailOrder()
    {
        if(dragIcon!=null || railOrder.Count==0) return;
        foreach(var panel in new[]{QuickIcons,Tasks})
        {
            int Rank(Button b)
            {
                int rank=railOrder.FindIndex(k=>string.Equals(k,OrderKey(b),StringComparison.OrdinalIgnoreCase));
                return rank<0 ? int.MaxValue : rank;
            }
            int i=0;
            foreach(var button in panel.Children.Cast<Button>().OrderBy(Rank).ToArray())
            {
                if(panel.Children[i]!=button)
                {
                    panel.Children.Remove(button);
                    panel.Children.Insert(i,button);
                }
                i++;
            }
        }
    }

    static void SaveOrder(StackPanel panel)
    {
        var visible=panel.Children.Cast<Button>().Select(OrderKey).ToArray();
        var ordered=new Queue<string>(visible);
        var keys=visible.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Keep slots for apps that are closed or currently on a different display.
        var next=railOrder.Where(k=>!string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(k=>keys.Contains(k) ? ordered.Dequeue() : k).ToList();
        next.AddRange(ordered);
        railOrder=next;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OrderFile)!);
            File.WriteAllText(OrderFile+".tmp",JsonSerializer.Serialize(next));
            File.Move(OrderFile+".tmp",OrderFile,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Не удалось сохранить порядок значков. Он сохранится только до выхода из NewUI.","NewUI");
        }
    }

    void InitRailDrag()
    {
        ApplyRailOrder();
        RailScroll.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.OriginalSource is not DependencyObject source) return;
            var button=QuickIcons.Children.Cast<Button>().Concat(Tasks.Children.Cast<Button>())
                .FirstOrDefault(b=>b==source || b.IsAncestorOf(source));
            if(button==null) return;
            HidePreview(true);
            dragIcon=button;
            dragStart=e.GetPosition(button);
        };
        RailScroll.PreviewMouseMove+=(_,e)=>{
            if(dragIcon==null || e.LeftButton!=MouseButtonState.Pressed) return;
            if(!dragging)
            {
                if(Math.Abs(e.GetPosition(dragIcon).Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance) return;
                dragging=true;
                if(!RailScroll.CaptureMouse()) { FinishDrag(false); return; }
                Panel.SetZIndex(dragIcon,1);
                dragIcon.Opacity=.82;
                RailScroll.Cursor=Cursors.SizeNS;
                dragScroll.Start();
            }
            PositionDrag();
            e.Handled=true;
        };
        RailScroll.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(dragIcon==null) return;
            if(dragging) { PositionDrag(); e.Handled=true; }
            FinishDrag(true);
        };
        RailScroll.LostMouseCapture+=(_,e)=>{
            if(e.OriginalSource==RailScroll || !dragging && e.OriginalSource==dragIcon) FinishDrag(false);
        };
        RailScroll.IsVisibleChanged+=(_,_)=>{ if(!RailScroll.IsVisible) FinishDrag(false); };
        dragScroll.Tick+=(_,_)=>{
            double y=Mouse.GetPosition(RailScroll).Y;
            if(y<18) RailScroll.ScrollToVerticalOffset(RailScroll.VerticalOffset-10);
            else if(y>RailScroll.ActualHeight-18) RailScroll.ScrollToVerticalOffset(RailScroll.VerticalOffset+10);
            else return;
            PositionDrag();
        };
    }

    void PositionDrag()
    {
        if(dragIcon?.Parent is not StackPanel panel) return;
        int from=panel.Children.IndexOf(dragIcon);
        double step=dragIcon.ActualHeight+dragIcon.Margin.Top+dragIcon.Margin.Bottom;
        double top=Math.Clamp(Mouse.GetPosition(panel).Y-dragStart.Y-dragIcon.Margin.Top,0,(panel.Children.Count-1)*step);
        dropIndex=(int)Math.Round(top/step);
        for(int i=0;i<panel.Children.Count;i++)
        {
            double offset=i==from ? top-from*step : i>from && i<=dropIndex ? -step : i<from && i>=dropIndex ? step : 0;
            panel.Children[i].RenderTransform=new TranslateTransform(0,offset);
        }
    }

    void FinishDrag(bool commit)
    {
        var button=dragIcon;
        dragIcon=null;
        if(!dragging || button==null) return;
        dragging=false;
        dragScroll.Stop();
        RailScroll.Cursor=null;
        RailScroll.ReleaseMouseCapture();
        Panel.SetZIndex(button,0);
        button.Opacity=1;
        if(button.Parent is not StackPanel panel) return;
        foreach(UIElement item in panel.Children) item.RenderTransform=Transform.Identity;
        if(!commit || panel.Children.IndexOf(button)==dropIndex) return;
        panel.Children.Remove(button);
        panel.Children.Insert(dropIndex,button);
        SaveOrder(panel);
    }
}
