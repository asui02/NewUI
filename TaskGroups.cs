using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NewUI;

internal sealed class TaskButton : Button
{
    static readonly Brush Accent=new SolidColorBrush(Color.FromRgb(112,202,255));
    static readonly Brush Highlight=new SolidColorBrush(Color.FromRgb(52,57,67));
    readonly Border marker=new(){HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2),Width=3};
    readonly Border stack=new(){Width=16,Height=3,VerticalAlignment=VerticalAlignment.Bottom,
        CornerRadius=new CornerRadius(2),Background=Brushes.SlateGray,Margin=new Thickness(0,0,0,2)};
    readonly Image icon=new(){Width=19,Height=19};
    readonly TextBlock fallback=new(){Text="\uE737",HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center};
    internal TaskWindow[] Items {get;private set;}=[];
    internal PinnedApp? Pin {get;private set;}

    internal TaskButton(Style style)
    {
        Style=style;
        Focusable=false;
        Content=new Grid {Width=32,Height=36,Children={stack,icon,fallback,marker}};
    }

    internal void Update(TaskWindow[] tasks,nint active,PinnedApp? pin)
    {
        if(Pin!=pin || !Items.SequenceEqual(tasks))
        {
            Pin=pin;
            Items=tasks;
            icon.Source=tasks.Select(t=>t.Icon).FirstOrDefault(i=>i!=null)??pin?.Icon;
            fallback.Visibility=icon.Source==null ? Visibility.Visible : Visibility.Hidden;
            stack.Visibility=tasks.Length>1 ? Visibility.Visible : Visibility.Hidden;
            bool running=tasks.Length>0;
            marker.Visibility=running ? Visibility.Visible : Visibility.Hidden;
            icon.Opacity=running && tasks.All(t=>t.Minimized) ? .65 : 1;
            ToolTip=running ? null : pin?.Name;
            AutomationProperties.SetAutomationId(this,running ? $"Task_{tasks[0].Handle}" : $"Pinned_{pin!.Id}");
            AutomationProperties.SetName(this,!running ? pin!.Name : tasks.Length==1 ? tasks[0].Title : $"{tasks[0].Title} · Окон: {tasks.Length}");
        }
        Mark(active);
    }

    internal void Mark(nint active)
    {
        bool selected=Items.Any(t=>t.Handle==active);
        marker.Height=selected ? 21 : 6;
        marker.Background=selected ? Accent : Brushes.Gray;
        Background=selected ? Highlight : Brushes.Transparent;
        AutomationProperties.SetItemStatus(this,selected ? "В фокусе" : "");
    }
}

public partial class MainWindow
{
    readonly Dictionary<string,TaskButton> taskButtons=new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer previewDelay=new();
    TaskButton? pendingButton;
    TaskPreview? preview;
    nint focusedTask;

    internal void SuspendRail()
    {
        FinishDrag(false);
        HidePreview(true);
    }

    void InitPreviews()
    {
        InitRailDrag();
        previewDelay.Tick+=(_,_)=>{
            previewDelay.Stop();
            if(pendingButton is {IsMouseOver:true} button) ShowPreview(button);
            else if(preview is {IsMouseOver:false} && !preview.Anchor.IsMouseOver) HidePreview();
        };
        Closed+=(_,_)=>HidePreview(true);
        RailBody.IsVisibleChanged+=(_,_)=>{ if(!RailBody.IsVisible) HidePreview(true); };
    }

    internal void ShowWindows(IEnumerable<TaskWindow> windows,nint active)
    {
        focusedTask=active;
        if(dragging) return;
        var groups=windows.ToLookup(w=>w.AppId,StringComparer.OrdinalIgnoreCase);
        var pins=PinnedApps.Items.ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
        foreach(var key in pins.Keys.Union(groups.Select(g=>g.Key),StringComparer.OrdinalIgnoreCase))
        {
            if(!taskButtons.TryGetValue(key,out var button))
            {
                button=new TaskButton((Style)FindResource("Icon")){Tag=key};
                button.MouseEnter+=(_,_)=>SchedulePreview(button);
                button.MouseLeave+=(_,_)=>SchedulePreview(null);
                nint pressedTask=0;
                button.PreviewMouseLeftButtonDown+=(_,_)=>pressedTask=focusedTask;
                button.LostMouseCapture+=(_,_)=>Dispatcher.InvokeAsync(()=>pressedTask=0);
                button.Click+=(_,_)=>{
                    if(button.Items.Length==0 && button.Pin!=null) LaunchPin(button.Pin);
                    else if(button.Items.Length>1) ShowPreview(button);
                    else SelectTask(button.Items[0],activePanel==null &&
                        (pressedTask!=0 ? pressedTask : focusedTask)==button.Items[0].Handle);
                };
                taskButtons.Add(key,button);
                if(pins.ContainsKey(key)) Tasks.Children.Insert(Math.Min(pins.Count-1,Tasks.Children.Count),button);
                else Tasks.Children.Add(button);
            }
            pins.TryGetValue(key,out var pin);
            // EnumWindows returns z-order. Keep cards stationary while focus changes.
            button.Update(groups[key].OrderBy(t=>t.Handle).ToArray(),active,pin);
            if(button.Items.Length==0 && (preview?.Anchor==button || pendingButton==button)) HidePreview(true);
        }
        foreach(var key in taskButtons.Keys.Where(k=>!groups.Contains(k) && !pins.ContainsKey(k)).ToArray())
        {
            var button=taskButtons[key];
            if(preview?.Anchor==button || pendingButton==button) HidePreview(true);
            Tasks.Children.Remove(button);
            taskButtons.Remove(key);
        }
        ApplyRailOrder();
        TaskSection.Visibility=taskButtons.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        preview?.Refresh(active);
    }

    internal void MarkFocusedWindow(nint active)
    {
        focusedTask=active;
        foreach(var button in taskButtons.Values) button.Mark(active);
        preview?.Refresh(active);
    }

    void SchedulePreview(TaskButton? button)
    {
        if(activePanel==RailCommands || dragIcon!=null) return;
        previewDelay.Stop();
        pendingButton=button;
        if(button!=null && preview?.Anchor==button)
        {
            preview.Resume(focusedTask);
            return;
        }
        if(button==null && preview==null) return;
        previewDelay.Interval=TimeSpan.FromMilliseconds(button==null ? 270 : preview==null ? 320 : 100);
        previewDelay.Start();
    }

    void ShowPreview(TaskButton button)
    {
        previewDelay.Stop();
        pendingButton=null;
        if(!button.IsVisible || button.Items.Length==0) return;
        if(preview?.Anchor==button)
        {
            preview.Resume(focusedTask);
            return;
        }
        HidePreview(true);
        preview=new TaskPreview(button,this,task=>SelectTask(task,false));
        preview.Closed+=(sender,_)=>{ if(sender==preview) preview=null; };
        preview.MouseEnter+=(sender,_)=>{
            if(sender!=preview) return;
            previewDelay.Stop();
            preview?.Resume(focusedTask);
        };
        preview.MouseLeave+=(_,_)=>SchedulePreview(null);
        preview.Refresh(focusedTask);
    }

    void HidePreview(bool immediate=false)
    {
        if(immediate) preview?.Close();
        else preview?.Dismiss();
        pendingButton=null;
        previewDelay.Stop();
    }

    void SelectTask(TaskWindow task,bool minimize)
    {
        ClosePanels();
        if(Session!=null && taskButtons.TryGetValue(task.AppId,out var button) && button.IsVisible)
            TaskMotion.Switch(task,minimize,button);
        else WindowCatalog.Switch(task,minimize);
    }
}
