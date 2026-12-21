using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using static NewUI.DwmThumbnails;

namespace NewUI;

public partial class MainWindow
{
    void MotionChanged(object sender,RoutedEventArgs e)
    {
        if(WindowMotion.IsChecked==TaskMotion.Enabled) return;
        try { TaskMotion.SetEnabled(WindowMotion.IsChecked==true); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            WindowMotion.IsChecked=TaskMotion.Enabled;
            MessageBox.Show("Не удалось сохранить настройку анимации окон.","NewUI");
        }
    }
}

internal sealed class TaskMotion : IDisposable
{
    const int Duration=260,TransitionsForcedDisabled=3,FreezeRepresentation=15;
    [DllImport("dcomp.dll")] static extern uint DCompositionWaitForCompositorClock(uint count,nint handles,uint timeout);
    const string Marker="NewUI.Motion.Owner",Frozen="NewUI.Motion.Frozen";
    delegate bool Callback(nint hwnd,nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback,nint data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern nint GetPropW(nint hwnd,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern nint RemovePropW(nint hwnd,string name);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(nint hwnd,out uint affinity);
    static readonly string DisabledFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NewUI",Environment.GetCommandLineArgs().Contains("--desktop-test") ? "motion.test" : "motion.off");
    internal static bool Enabled {get;private set;}=!File.Exists(DisabledFile);
    internal static void SetEnabled(bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DisabledFile)!);
        if(enabled) File.Delete(DisabledFile);
        else File.WriteAllText(DisabledFile,"");
        Enabled=enabled;
    }

    static TaskMotion? current;
    readonly TaskWindow task;
    readonly bool restoring;
    readonly WorkAreas.Box frame;
    readonly Point icon;
    nint foreground=WindowCatalog.GetForegroundWindow();
    readonly Stopwatch clock=new();
    readonly HwndSource host;
    nint thumbnail;
    bool requested,disposed;
    double requestedAt,settledAt=-1;

    internal static void Switch(TaskWindow task,bool minimize,TaskButton button)
    {
        Stop();
        if(!WindowCatalog.Valid(task)) return;
        bool restore=WindowCatalog.IsIconic(task.Handle);
        if(Enabled && SystemParameters.ClientAreaAnimation &&
           (restore || minimize) &&
           WorkAreas.AnimationBounds(task.Handle,task.Monitor,restore,out var frame) &&
           !(GetWindowDisplayAffinity(task.Handle,out var affinity) && affinity!=0))
        {
            var origin=button.PointToScreen(new(button.ActualWidth/2,button.ActualHeight/2));
            try
            {
                current=new(task,restore,frame,origin);
                if(current.Start()) return;
            }
            catch(Exception e) when(e is System.ComponentModel.Win32Exception or COMException) { }
            Stop();
        }
        WindowCatalog.Switch(task,minimize);
    }

    TaskMotion(TaskWindow task,bool restoring,WorkAreas.Box frame,Point icon)
    {
        this.task=task;
        this.restoring=restoring;
        this.frame=frame;
        this.icon=icon;
        // WS_POPUP, WS_EX_NOACTIVATE | TOOLWINDOW | TRANSPARENT. Never move the app itself.
        host=new HwndSource(new HwndSourceParameters("NewUI.TaskMotion",1,1){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x080000A0,
            PositionX=(int)icon.X,PositionY=(int)icon.Y
        });
    }

    bool Start()
    {
        if(DwmRegisterThumbnail(host.Handle,task.Handle,out thumbnail)!=0 ||
           DwmQueryThumbnailSourceSize(thumbnail,out var size)!=0 || size.Width<=0 || size.Height<=0) return false;
        int one=1;
        DwmSetWindowAttribute(host.Handle,TransitionsForcedDisabled,ref one,4);
        if(!Draw(0)) return false;
        clock.Start();
        if(!restoring) Request();
        RunFrames();
        return true;
    }

    // Wait off the UI thread, with at most one frame in flight. A timer drifts
    // relative to the compositor and can skip every other refresh on fast displays.
    async void RunFrames()
    {
        var dispatcher=host.Dispatcher;
        try
        {
            await Task.Run(async ()=>{
                while(true)
                {
                    if(DCompositionWaitForCompositorClock(0,0,40)==uint.MaxValue)
                        await Task.Delay(10).ConfigureAwait(false);
                    if(!await dispatcher.InvokeAsync(()=>{
                        if(!disposed) Tick();
                        return !disposed;
                    },DispatcherPriority.Render).Task.ConfigureAwait(false)) break;
                }
            });
        }
        catch(EntryPointNotFoundException)
        {
            if(!disposed && !requested) WindowCatalog.Switch(task,false);
        }
        catch(OperationCanceledException) { }
        finally { Dispose(); }
    }

    bool Draw(double progress)
    {
        // Zero velocity at both ends, with no sudden jump away from the icon.
        double eased=progress*progress*(3-2*progress);
        double t=restoring ? eased : 1-eased;
        double scale=t+(1-t)*Math.Min(1,24.0/Math.Max(frame.Right-frame.Left,frame.Bottom-frame.Top));
        int width=Math.Max(1,(int)Math.Round((frame.Right-frame.Left)*scale));
        int height=Math.Max(1,(int)Math.Round((frame.Bottom-frame.Top)*scale));
        int x=(int)Math.Round((1-t)*icon.X+t*(frame.Left+frame.Right)/2-width/2.0);
        int y=(int)Math.Round((1-t)*icon.Y+t*(frame.Top+frame.Bottom)/2-height/2.0);
        var props=new Properties{Flags=1|8,Visible=1,Destination=new Bounds{R=width,B=height}};
        return DwmUpdateThumbnailProperties(thumbnail,ref props)==0 &&
            SetWindowPos(host.Handle,-1,x,y,width,height,progress==0 ? 0x50u : 0x414u); // NOACTIVATE | NOZORDER | NOSENDCHANGING
    }

    void Request()
    {
        requested=true;
        requestedAt=clock.Elapsed.TotalMilliseconds;
        // Limit suppression to the individual ShowWindowAsync request, never change SPI settings.
        int one=1;
        if(ShellGuard.SetProp(task.Handle,Marker,Environment.ProcessId))
        {
            if(DwmSetWindowAttribute(task.Handle,TransitionsForcedDisabled,ref one,4)!=0)
                RemovePropW(task.Handle,Marker);
            else if(restoring && ShellGuard.SetProp(task.Handle,Frozen,Environment.ProcessId) &&
                    DwmSetWindowAttribute(task.Handle,FreezeRepresentation,ref one,4)!=0)
                RemovePropW(task.Handle,Frozen);
        }
        WindowCatalog.Switch(task,!restoring);
    }

    void Tick()
    {
        if(!WindowCatalog.Valid(task)) { Dispose(); return; }
        double elapsed=clock.Elapsed.TotalMilliseconds;
        bool minimized=WindowCatalog.IsIconic(task.Handle);
        if(requested && restoring)
        {
            // Explorer may briefly redraw only its title bar. Keep the final thumbnail
            // over it until the application has had time to paint the client area.
            if(!minimized && settledAt<0) settledAt=elapsed;
            if(elapsed-requestedAt>=400 || settledAt>=0 && elapsed-settledAt>=90) Dispose();
            return;
        }
        if(requested && !minimized && elapsed-requestedAt>=400) { Dispose(); return; }
        if(restoring && !requested)
        {
            if(!minimized) { Dispose(); return; }
            // Closing the launcher may briefly clear focus before returning it to the previous app.
            var active=WindowCatalog.GetForegroundWindow();
            if(active!=0 && active!=foreground)
            {
                ShellGuard.GetWindowThreadProcessId(foreground,out var pid);
                if(foreground!=0 && pid!=Environment.ProcessId) { Dispose(); return; }
                foreground=active;
            }
        }
        if(elapsed<Duration && Draw(elapsed/Duration)) return;
        if(!requested) { Draw(1); Request(); }
        else if(!restoring && minimized) Dispose();
    }

    static void Reset(nint hwnd,int owner)
    {
        if(GetPropW(hwnd,Marker)!=owner) return;
        int zero=0;
        if(GetPropW(hwnd,Frozen)==owner)
        {
            DwmSetWindowAttribute(hwnd,FreezeRepresentation,ref zero,4);
            RemovePropW(hwnd,Frozen);
        }
        DwmSetWindowAttribute(hwnd,TransitionsForcedDisabled,ref zero,4);
        RemovePropW(hwnd,Marker);
    }

    internal static void Recover(int owner)=>EnumWindows((hwnd,_)=>{Reset(hwnd,owner);return true;},0);
    internal static void Stop()=>current?.Dispose();
    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        current=null;
        Reset(task.Handle,Environment.ProcessId);
        if(thumbnail!=0) DwmUnregisterThumbnail(thumbnail);
        host.Dispose();
    }
}
