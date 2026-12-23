using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NewUI;

internal sealed class DesktopSession : IDisposable
{
    const uint NoActivate=0x10, NoSizeMove=3, NoZOrder=4;
    const int HotkeyId=0x41B;
    const int MenuId=0x41C;
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos { public nint Window,After; public int X,Y,Width,Height; public uint Flags; }
    delegate bool MonitorCallback(nint monitor,nint dc,ref Rect rect,nint data);
    delegate void ForegroundCallback(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint data);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first,uint last,nint module,ForegroundCallback callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd,uint message,nint w,nint l);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);

    readonly Application app=new(){ShutdownMode=ShutdownMode.OnExplicitShutdown};
    readonly Dictionary<nint,MainWindow> views=new();
    readonly Dictionary<nint,Window> rails=new();
    readonly Dictionary<MainWindow,Window> menus=new();
    string preferredMonitor=RailPreferences.Load();
    nint selectedMonitor;
    DisplayOption[] displays=[];
    WorkAreas? backup;
    readonly EventWaitHandle stop=new(false,EventResetMode.ManualReset,ShellGuard.StopName);
    readonly EventWaitHandle pulse=new(false,EventResetMode.AutoReset,ShellGuard.PulseName(Environment.ProcessId));
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    // F11 and video players can change bounds without changing the foreground HWND.
    readonly DispatcherTimer focusTimer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    readonly Dictionary<nint,nint> fullscreen=new();
    readonly ForegroundCallback foreground;
    readonly WindowCatalog windows=new();
    Process? guard;
    internal int? GuardId=>guard?.Id;
    StartShortcut? shortcut;
    nint hook,raised,hotkeyOwner,previous;
    bool exiting;
    DesktopSession() => foreground=ForegroundChanged;

    internal static int Run()
    {
        using var single=new Mutex(true,@"Local\NewUI.Desktop.Owner",out var first);
        if(!first) return 0;
        using var session=new DesktopSession();
        return session.Start();
    }

    int Start()
    {
        SyncMonitors();
        if(views.Count==0) return 1;
        hook=SetWinEventHook(3,3,0,foreground,0,0,0); // EVENT_SYSTEM_FOREGROUND
        shortcut=new StartShortcut();
        if(hook==0 || hotkeyOwner==0 || !shortcut.Active)
        {
            MessageBox.Show("Не удалось включить безопасный выход или отслеживание «Пуска». Панель задач оставлена на месте.","NewUI");
            return 1;
        }
        SystemEvents.DisplaySettingsChanged+=DisplayChanged;
        focusTimer.Tick+=(_,_)=>UpdateRailFocus(GetForegroundWindow());
        focusTimer.Start();
        timer.Tick+=(_,_)=>{
            if(guard?.HasExited==true || stop.WaitOne(0)) Exit();
            else
            {
                pulse.Set();
                RefreshWindows();
            }
        };
        app.Startup+=(_,_)=>app.Dispatcher.InvokeAsync(()=>
        {
            if(exiting) return;
            pulse.Set();
            backup=ShellGuard.Snapshot();
            guard=Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--guard {Environment.ProcessId}")
                {UseShellExecute=false});
            if(guard==null) Exit();
            else timer.Start();
        },DispatcherPriority.Loaded);
        return app.Run();
    }

    void DisplayChanged(object? sender,EventArgs args) => app.Dispatcher.InvokeAsync(SyncMonitors);
    static nint Handle(Window view)=>new WindowInteropHelper(view).Handle;

    Window CreateRail(MainWindow view,nint monitor)
    {
        view.Rail.Children.Remove(view.RailBody);
        view.DesktopRoot.Children.Remove(view.Drawer);
        view.DesktopRoot.Children.Remove(view.RailCommands);
        var root=new Grid {ClipToBounds=true,Focusable=true,FocusVisualStyle=null,Children={view.Drawer,view.RailBody,view.RailCommands}};
        var host=new Window {
            Title=$"NewUI.Rail.{monitor}",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStartupLocation=WindowStartupLocation.Manual,
            Content=root,Resources=view.Resources,AllowsTransparency=true,Background=System.Windows.Media.Brushes.Transparent,
            FontFamily=view.FontFamily,Foreground=view.Foreground,FontSize=view.FontSize
        };
        var hwnd=new WindowInteropHelper(host).EnsureHandle();
        HwndSource.FromHwnd(hwnd)!.AddHook(RailMessage);
        host.PreviewKeyDown+=view.KeyPressed;
        host.Deactivated+=(_,_)=>{ if(!exiting && raised==hwnd) view.DismissStart(); };
        host.Closing+=(_,e)=>{
            if(!exiting && raised==hwnd) { e.Cancel=true; view.DismissStart(); }
        };
        host.Closed+=(_,_)=>{ if(rails.ContainsKey(monitor)) Exit(); };
        return host;
    }

    static nint RailMessage(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        if(message!=0x21) return 0; // WM_MOUSEACTIVATE
        handled=true;
        return 3; // MA_NOACTIVATE: do not steal focus from the selected application.
    }

    Window CreateMenu(MainWindow view,nint monitor)
    {
        var root=new Grid {ClipToBounds=true,Focusable=true,FocusVisualStyle=null};
        var menu=new Window {
            Title=$"NewUI.Menu.{monitor}",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,Background=System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStartupLocation=WindowStartupLocation.Manual,
            Content=root,Resources=view.Resources,FontFamily=view.FontFamily,Foreground=view.Foreground,FontSize=view.FontSize
        };
        view.DesktopRoot.Children.Remove(view.Settings);
        root.Children.Add(view.Settings);
        menu.PreviewKeyDown+=view.KeyPressed;
        menu.Deactivated+=(_,_)=>{
            // A press on the gear is handled by its Click event on release.
            if(view.SettingsButton.IsMouseOver && System.Windows.Input.Mouse.LeftButton==System.Windows.Input.MouseButtonState.Pressed) return;
            if(!exiting && raised==Handle(menu)) view.DismissStart();
        };
        menu.Closing+=(_,e)=>{
            if(!exiting && menus.ContainsKey(view)) { e.Cancel=true; view.DismissStart(); }
        };
        new WindowInteropHelper(menu).EnsureHandle();
        return menu;
    }

    void SyncMonitors()
    {
        if(exiting) return;
        var screens=new Dictionary<nint,Rect>();
        EnumDisplayMonitors(0,0,(nint monitor,nint dc,ref Rect rect,nint data)=>{
            screens[monitor]=rect;
            return true;
        },0);
        if(screens.Count==0) return;
        foreach(var old in views.Keys.Except(screens.Keys).ToArray())
        {
            var view=views[old];
            fullscreen.Remove(old);
            ReturnToDesktop(view);
            if(menus.Remove(view,out var menu)) menu.Close();
            views.Remove(old);
            if(rails.Remove(old,out var host)) host.Close();
            if(Handle(view)==hotkeyOwner) hotkeyOwner=0;
            view.Close();
        }
        foreach(var (monitor,r) in screens)
        {
            if(!views.TryGetValue(monitor,out var view))
            {
                view=new MainWindow {
                    Session=this,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                    ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,
                    Title="NewUI · Рабочий стол",MinWidth=0,MinHeight=0
                };
                views.Add(monitor,view);
                view.PreviewTest.Visibility=Visibility.Collapsed;
                view.ExitButton.Content=new TextBlock {Text="Выйти из NewUI и вернуть рабочий стол Windows",
                    TextWrapping=TextWrapping.Wrap};
                view.ExitButton.ToolTip="Ctrl+Alt+Shift+F12";
                view.Closed+=(_,_)=>{ if(views.ContainsKey(monitor)) Exit(); };
                var hwnd=new WindowInteropHelper(view).EnsureHandle();
                HwndSource.FromHwnd(hwnd)!.AddHook(WindowMessage);
                view.Show();
                rails[monitor]=CreateRail(view,monitor);
                menus[view]=CreateMenu(view,monitor);
            }
            nint handle=Handle(view);
            if(hotkeyOwner==0 && RegisterHotKey(handle,HotkeyId,0x4007,0x7B))
            {
                if(RegisterHotKey(handle,MenuId,0x4008,StartShortcut.MenuKey)) hotkeyOwner=handle;
                else UnregisterHotKey(handle,HotkeyId);
            }
            SetWindowPos(handle,1,r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top,NoActivate);
            // Transparent pixels pass clicks through. Never resize the HWND during a transition.
            int width=(int)Math.Ceiling(354*WorkAreas.RailPixels(monitor)/(double)WorkAreas.RailDip);
            SetWindowPos(Handle(rails[monitor]),-1,r.Left,r.Top,width,r.Bottom-r.Top,NoActivate);
            SetWindowPos(Handle(menus[view]),-1,r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top,NoActivate);
            view.Dispatcher.InvokeAsync(view.RefreshWallpaper);
        }
        displays=screens.Keys.Select(DisplayOption.Read).OrderBy(d=>d.Number).ToArray();
        ApplyMonitorChoice();
    }

    internal void ChooseMonitor(string key)
    {
        if(!RailPreferences.Save(key))
        {
            MessageBox.Show("Не удалось сохранить выбор монитора. Проверьте доступ к папке настроек NewUI.","NewUI");
            return;
        }
        preferredMonitor=key;
        ApplyMonitorChoice();
    }

    void ApplyMonitorChoice()
    {
        var target=displays.FirstOrDefault(d=>string.Equals(d.Key,preferredMonitor,StringComparison.OrdinalIgnoreCase));
        bool fallback=preferredMonitor.Length!=0 && target==null;
        if(fallback) target=displays.FirstOrDefault(d=>d.Primary) ?? displays[0];
        selectedMonitor=target?.Monitor ?? 0;
        foreach(var (monitor,view) in views)
        {
            var host=rails[monitor];
            bool visible=selectedMonitor==0 || selectedMonitor==monitor;
            ShellGuard.SetProp(Handle(host),ShellGuard.RailEnabled,visible ? 1 : 2);
            if(visible && !host.IsVisible) host.Show();
            if(!visible && host.IsVisible) host.Hide();
            view.UpdateRailOptions(displays,selectedMonitor,monitor,fallback);
        }
        UpdateRailFocus(GetForegroundWindow());
        app.Dispatcher.InvokeAsync(RefreshWindows);
    }

    nint MenuMonitor(nint hwnd)=>selectedMonitor!=0 ? selectedMonitor : MonitorFromWindow(hwnd,2);

    bool scanning;
    async void RefreshWindows()
    {
        if(scanning || exiting) return;
        scanning=true;
        try
        {
            var items=await Task.Run(windows.Scan);
            if(exiting) return;
            var active=GetForegroundWindow();
            if(active==raised) active=previous;
            active=WindowCatalog.ActiveRoot(active);
            foreach(var (monitor,view) in views)
                view.ShowWindows(items.Where(item=>selectedMonitor==0 ? item.Monitor==monitor : selectedMonitor==monitor),active);
        }
        finally { scanning=false; }
    }

    nint WindowMessage(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        if(message==0x1A && (w==0x14 || w==0) || message==0x15 || message==0x31A)
        {
            foreach(var view in views.Values)
                if(Handle(view)==hwnd) view.Dispatcher.InvokeAsync(view.RefreshWallpaper);
        }
        if(message==0x312 && w==MenuId)
        {
            handled=true;
            ToggleStart();
        }
        if(message==0x312 && w==HotkeyId)
        {
            handled=true;
            app.Dispatcher.InvokeAsync(Exit);
        }
        if(message==0x46 && l!=0) // WM_WINDOWPOSCHANGING
        {
            var pos=Marshal.PtrToStructure<WindowPos>(l);
            if((pos.Flags&NoZOrder)==0 && pos.After!=1)
            {
                pos.After=1; // HWND_BOTTOM: desktop clicks must not cover other applications.
                Marshal.StructureToPtr(pos,l,false);
            }
        }
        return 0;
    }

    void UpdateRailFocus(nint foreground,bool changed=false)
    {
        if(exiting || foreground==0) return;
        ShellGuard.GetWindowThreadProcessId(foreground,out int pid);
        var monitor=MonitorFromWindow(foreground,2);
        bool external=pid!=0 && pid!=Environment.ProcessId;
        foreach(var (screen,rail) in rails)
        {
            if(selectedMonitor!=0 && selectedMonitor!=screen) continue;
            var view=views[screen];
            // A second display can continue playing fullscreen video while the user works elsewhere.
            var candidate=screen==monitor ? (external ? foreground : 0) : fullscreen.GetValueOrDefault(screen);
            bool covered=view!=activeView && candidate!=0 && WorkAreas.Fullscreen(candidate,screen);
            if(covered) fullscreen[screen]=candidate;
            else fullscreen.Remove(screen);
            bool wasCovered=!rail.IsVisible;
            if(covered==wasCovered && !(changed && external && !covered)) continue;
            // Leave the native host registered so maximized apps keep their work area.
            if(covered)
            {
                view.SuspendRail();
                rail.Hide();
            }
            else
            {
                if(!rail.IsVisible) rail.Show();
                SetWindowPos(Handle(rail),-1,0,0,0,0,NoSizeMove|NoActivate);
            }
        }
    }

    void ForegroundChanged(nint hookId,uint evt,nint hwnd,int obj,int child,uint thread,uint time)
    {
        if(exiting || hwnd==0 || GetForegroundWindow()!=hwnd) return;
        var active=WindowCatalog.ActiveRoot(hwnd==raised ? previous : hwnd);
        foreach(var desktop in views.Values) desktop.MarkFocusedWindow(active);
        UpdateRailFocus(hwnd,true);
        ShellGuard.GetWindowThreadProcessId(hwnd,out int pid);
        if(pid==Environment.ProcessId) return;
        if(!ShellGuard.OwnedBy(pid,"StartMenuExperienceHost")) return;
        if(views.TryGetValue(MenuMonitor(hwnd),out var view)) ActivateStart(view,hwnd);
    }

    void ToggleStart()
    {
        if(exiting) return;
        var current=GetForegroundWindow();
        if(!views.TryGetValue(MenuMonitor(current),out var view)) return;
        ShellGuard.GetWindowThreadProcessId(current,out int pid);
        if(ShellGuard.OwnedBy(pid,"SearchHost") || ShellGuard.OwnedBy(pid,"StartMenuExperienceHost"))
            ActivateStart(view,current);
        else view.ToggleStart();
    }

    async void ActivateStart(MainWindow view,nint flyout)
    {
        if(flyout!=GetForegroundWindow()) return;
        PostMessageW(flyout,0x100,27,1);
        PostMessageW(flyout,0x101,27,unchecked((int)0xC0000001));
        await Task.Delay(120);
        if(!exiting && view.IsVisible) view.OpenStart();
    }

    Window? activeHost;
    MainWindow? activeView;
    internal void RaiseMenu(MainWindow view,bool drawer=false)
    {
        var menu=drawer ? Window.GetWindow(view.RailBody)! : menus[view];
        if(activeHost==menu)
        {
            if(GetForegroundWindow()!=raised) SetForegroundWindow(raised);
            return;
        }
        if(activeView!=null && activeView!=view)
        {
            var old=activeView;
            old.DismissStart();
            ReturnToDesktop(old);
        }
        if(activeHost==null) previous=GetForegroundWindow();
        var oldHost=activeHost;
        activeView=view;
        activeHost=menu;
        raised=Handle(menu);
        UpdateRailFocus(GetForegroundWindow());
        if(oldHost==menus[view]) oldHost.Hide();
        if(!menu.IsVisible) menu.Show();
        SetWindowPos(raised,-1,0,0,0,0,NoSizeMove|NoActivate);
        SetForegroundWindow(raised);
        if(rails.TryGetValue(MonitorFromWindow(Handle(view),2),out var rail))
            SetWindowPos(Handle(rail),-1,0,0,0,0,NoSizeMove|NoActivate);
    }
    internal void ReturnToDesktop(MainWindow view)
    {
        if(activeView!=view) return;
        var menu=menus[view];
        var hwnd=raised;
        raised=0;
        activeView=null;
        activeHost=null;
        if(previous!=0 && previous!=hwnd && GetForegroundWindow()==hwnd)
            SetForegroundWindow(previous);
        if(menu.IsVisible) menu.Hide();
        if(view.Edge.Parent==menu.Content)
        {
            ((Grid)menu.Content).Children.Remove(view.Edge);
            view.DesktopRoot.Children.Add(view.Edge);
        }
        previous=0;
        UpdateRailFocus(GetForegroundWindow());
    }
    internal void RaiseStats(MainWindow view)
    {
        RaiseMenu(view);
        if(view.Edge.Parent!=view.DesktopRoot) return;
        view.DesktopRoot.Children.Remove(view.Edge);
        ((Grid)menus[view].Content).Children.Add(view.Edge);
    }
    internal void Exit()
    {
        if(exiting) return;
        exiting=true;
        stop.Set();
        app.Dispatcher.InvokeAsync(()=>app.Shutdown());
    }
    public void Dispose()
    {
        timer.Stop();
        focusTimer.Stop();
        TaskMotion.Stop();
        shortcut?.Dispose();
        SystemEvents.DisplaySettingsChanged-=DisplayChanged;
        if(hook!=0) UnhookWinEvent(hook);
        if(hotkeyOwner!=0)
        {
            UnregisterHotKey(hotkeyOwner,HotkeyId);
            UnregisterHotKey(hotkeyOwner,MenuId);
        }
        stop.Set();
        if(guard!=null)
        {
            if(!guard.WaitForExit(3000) || guard.ExitCode!=0)
            {
                backup?.Restore();
                ShellGuard.EmergencyShow();
            }
            guard.Dispose();
        }
        pulse.Dispose();
        stop.Dispose();
    }
}
