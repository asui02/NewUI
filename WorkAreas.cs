using System.Runtime.InteropServices;

namespace NewUI;

// Work in physical pixels throughout, including on monitors with negative origins.
internal sealed class WorkAreas
{
    internal const int RailDip=32;
    [StructLayout(LayoutKind.Sequential)]
    internal record struct Box(int Left,int Top,int Right,int Bottom);
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Box Screen,Work; public int Flags; }
    delegate bool MonitorCallback(nint monitor,nint dc,ref Box bounds,nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Box rect);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action,uint param,ref Box area,uint flags);
    delegate bool WindowCallback(nint hwnd,nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window,int index);
    [DllImport("user32.dll")] static extern nint GetWindow(nint window,int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]
    static extern int Frame(nint hwnd,int attribute,out Box rect,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]
    static extern int Cloaked(nint hwnd,int attribute,out int value,int size);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint hwnd,uint msg,nint w,nint l,uint flags,uint timeout,out nint result);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor,int kind,out uint x,out uint y);

    record Reservation(Box Screen,Box Before,Box Applied);
    readonly Dictionary<nint,Reservation> changes=new();
    readonly Dictionary<nint,(int Pid,Box Before,Box Applied)> adjusted=new();
    readonly Dictionary<nint,Box> attempted=new();

    internal static int RailPixels(nint monitor)
    {
        uint dpi=GetDpiForMonitor(monitor,0,out uint x,out _)==0 ? x : 96;
        return (int)Math.Round(RailDip*dpi/96.0);
    }

    static Dictionary<nint,MonitorInfo> Read()
    {
        var screens=new Dictionary<nint,MonitorInfo>();
        EnumDisplayMonitors(0,0,(nint monitor,nint dc,ref Box rect,nint data)=>{
            var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
            if(GetMonitorInfoW(monitor,ref info)) screens[monitor]=info;
            return true;
        },0);
        return screens;
    }

    internal void Update(IEnumerable<nint> trays,bool apply=true,int owner=0)
    {
        var screens=Read();
        bool changed=false;
        foreach(var old in changes.Keys.Except(screens.Keys).ToArray()) changes.Remove(old);
        foreach(var (monitor,info) in screens)
        {
            bool known=changes.TryGetValue(monitor,out var last) && last.Screen==info.Screen;
            bool ours=known && info.Work==last!.Applied;
            var before=ours ? last!.Before : info.Work;
            var area=before;
            // Release only an inset attributable to Explorer's own bottom taskbar.
            foreach(var tray in trays)
            {
                if(MonitorFromWindow(tray,2)!=monitor || !GetWindowRect(tray,out var bar)) continue;
                if(bar.Right-bar.Left<=bar.Bottom-bar.Top || Math.Abs(bar.Bottom-info.Screen.Bottom)>2) continue;
                if(Math.Abs(bar.Top-before.Bottom)<=2) area.Bottom=info.Screen.Bottom;
            }
            if(ours) area.Bottom=last!.Applied.Bottom;
            if(owner==0 || ShellGuard.RailVisible(monitor,owner))
                area.Left=Math.Max(before.Left,info.Screen.Left+RailPixels(monitor));
            if(area.Right<=area.Left || area.Bottom<=area.Top) continue;
            if(ours && last!.Applied.Left==area.Left) continue;
            if(known && !ours && info.Work.Left==last!.Applied.Left && info.Work.Left!=last.Before.Left)
                before.Left=last.Before.Left;
            changes[monitor]=new(info.Screen,before,area);
            if(apply && info.Work!=area) changed|=Set(area);
            if(apply && ours && area.Left<last!.Applied.Left) RestoreWindows(monitor);
        }
        if(changed) Notify();
    }

    static bool Set(Box rect)
    {
        // Apply all monitors before notifying clients. SPIF_SENDCHANGE can block
        // indefinitely on another application's message pump during recovery.
        return SystemParametersInfoW(0x2F,0,ref rect,0);
    }

    static bool Covers(Box bounds,Box screen)=>bounds.Left<=screen.Left+2 && bounds.Top<=screen.Top+2 &&
        bounds.Right>=screen.Right-2 && bounds.Bottom>=screen.Bottom-2;

    [StructLayout(LayoutKind.Sequential)]
    struct Placement { public int Size,Flags,Show,MinX,MinY,MaxX,MaxY; public Box Normal; }
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(nint hwnd,ref Placement placement);

    internal static bool AnimationBounds(nint hwnd,nint monitor,bool restoring,out Box bounds)
    {
        bounds=default;
        var m=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfoW(monitor,ref m)) return false;
        if(!restoring)
        {
            if(Frame(hwnd,9,out bounds,16)!=0) return false;
        }
        else
        {
            var p=new Placement{Size=Marshal.SizeOf<Placement>()};
            if(!GetWindowPlacement(hwnd,ref p)) return false;
            // WPF_RESTORETOMAXIMIZED; normal placement is in workspace coordinates.
            int x=m.Work.Left-m.Screen.Left,y=m.Work.Top-m.Screen.Top;
            var r=p.Normal;
            bounds=(p.Flags&2)!=0 ? m.Work : new(r.Left+x,r.Top+y,r.Right+x,r.Bottom+y);
        }
        return !Covers(bounds,m.Screen) && bounds.Right>bounds.Left && bounds.Bottom>bounds.Top &&
            bounds.Right>m.Screen.Left && bounds.Left<m.Screen.Right && bounds.Bottom>m.Screen.Top && bounds.Top<m.Screen.Bottom;
    }

    internal static bool Fullscreen(nint hwnd,nint monitor)
    {
        if(hwnd==0 || !IsWindowVisible(hwnd) || IsIconic(hwnd) || (GetWindowLongW(hwnd,-20)&0x08000000)!=0) return false;
        if(Cloaked(hwnd,14,out var hidden,4)==0 && hidden!=0) return false;
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        return GetMonitorInfoW(monitor,ref info) && CoversMonitor(hwnd,info.Screen);
    }

    static bool CoversMonitor(nint hwnd,Box screen)
    {
        // Compare with the whole monitor, not rcWork. Maximized windows leave the rail inset.
        if(Frame(hwnd,9,out var frame,16)==0 && Covers(frame,screen)) return true;
        // DWM may keep a scaled or stale frame during fullscreen transitions.
        return GetWindowRect(hwnd,out var rect) && Covers(rect,screen);
    }

    // Work areas constrain maximization and Snap, but do not constrain free dragging.
    // Only adjust ordinary frames resting on the rail; leave multi-monitor spans alone.
    internal void FitWindows(int owner)
    {
        if(GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0) return;
        var seen=new HashSet<nint>();
        EnumWindows((hwnd,unused)=>{
            if(!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsZoomed(hwnd) || GetWindow(hwnd,4)!=0) return true;
            ShellGuard.GetWindowThreadProcessId(hwnd,out int pid);
            if(pid==owner || pid==0 || (GetWindowLongW(hwnd,-20)&0x08000080)!=0) return true;
            int style=GetWindowLongW(hwnd,-16);
            const int caption=0xC00000,resizable=0x40000;
            if((style&(caption|resizable))==0 || (style&0x40000000)!=0) return true;
            if(!changes.TryGetValue(MonitorFromWindow(hwnd,2),out var m)) return true;
            if(Cloaked(hwnd,14,out var hidden,4)==0 && hidden!=0) return true;
            if(Frame(hwnd,9,out var frame,16)!=0 || !GetWindowRect(hwnd,out var rect)) return true;
            seen.Add(hwnd);
            int gap=m.Applied.Left-frame.Left;
            if(gap<=0 || frame.Left<m.Screen.Left-2 || frame.Right>m.Screen.Right+2 || CoversMonitor(hwnd,m.Screen) ||
               frame.Right<=m.Applied.Left || frame.Bottom<=frame.Top)
            {
                attempted.Remove(hwnd);
                return true;
            }
            if(attempted.TryGetValue(hwnd,out var last) && last==rect) return true;
            attempted[hwnd]=rect;
            int room=m.Applied.Right-frame.Right;
            if(room<gap && (style&resizable)==0) return true;
            var target=rect with {Left=rect.Left+gap,Right=rect.Right+Math.Min(gap,room)};
            if(Move(hwnd,target)) adjusted[hwnd]=(pid,rect,target);
            return true;
        },0);
        foreach(var hwnd in attempted.Keys.Where(h=>!seen.Contains(h)).ToArray()) attempted.Remove(hwnd);
        foreach(var hwnd in adjusted.Keys.Where(h=>!seen.Contains(h)).ToArray()) adjusted.Remove(hwnd);
    }

    static bool Move(nint hwnd,Box bounds)=>SetWindowPos(hwnd,0,bounds.Left,bounds.Top,
        bounds.Right-bounds.Left,bounds.Bottom-bounds.Top,0x4014); // async, no activation or z-order changes

    static void Notify()
    {
        var clients=new List<nint>();
        EnumWindows((hwnd,_)=>{
            if(IsWindowVisible(hwnd)) clients.Add(hwnd);
            return true;
        },0);
        Parallel.ForEach(clients,new ParallelOptions{MaxDegreeOfParallelism=8},hwnd=>
            SendMessageTimeoutW(hwnd,0x1A,0x2F,0,2,50,out _));
    }

    internal void Restore()
    {
        bool changed=false;
        foreach(var (monitor,info) in Read())
            if(changes.TryGetValue(monitor,out var entry) && info.Screen==entry.Screen &&
                (info.Work==entry.Applied || info.Work==entry.Applied with {Left=entry.Before.Left}) && info.Work!=entry.Before)
                changed|=Set(entry.Before);
        changes.Clear();
        RestoreWindows(0);
        if(changed) Notify();
    }

    void RestoreWindows(nint monitor)
    {
        foreach(var (hwnd,move) in adjusted.ToArray())
        {
            if(monitor!=0 && MonitorFromWindow(hwnd,2)!=monitor) continue;
            adjusted.Remove(hwnd);
            attempted.Remove(hwnd);
            ShellGuard.GetWindowThreadProcessId(hwnd,out int pid);
            if(pid==move.Pid && !IsIconic(hwnd) && !IsZoomed(hwnd) &&
               GetWindowRect(hwnd,out var rect) && rect==move.Applied)
                Move(hwnd,move.Before);
        }
    }
}
