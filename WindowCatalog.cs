using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace NewUI;

internal sealed record TaskWindow(nint Handle,int Pid,nint Monitor,string Title,bool Minimized,BitmapSource? Icon,string AppId);

internal sealed class WindowCatalog
{
    delegate bool Callback(nint hwnd,nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback,nint data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint hwnd,Callback callback,nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd,int command);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint hwnd,StringBuilder title,int count);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,StringBuilder name,int count);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern nint GetClassLongPtrW(nint hwnd,int index);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint hwnd,uint msg,nint w,nint l,uint flags,uint timeout,out nint value);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd,int state);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd,int attr,out int value,int size);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd,uint msg,nint w,nint l);
    [DllImport("kernel32.dll")] static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetApplicationUserModelId(Microsoft.Win32.SafeHandles.SafeProcessHandle process,ref uint length,StringBuilder id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,int flags,StringBuilder name,ref uint size);
    readonly Dictionary<(nint,int),(BitmapSource? Icon,string AppId)> cache=new();

    static string AppId(int pid,nint hwnd)
    {
        using var process=OpenProcess(0x1000,false,pid);
        if(process.IsInvalid) return $"pid:{pid}";
        var buffer=new StringBuilder(1024);
        uint size=(uint)buffer.Capacity;
        if(GetApplicationUserModelId(process,ref size,buffer)==0 && buffer.Length>0) return "app:"+buffer;
        size=(uint)buffer.Capacity;
        if(!QueryFullProcessImageName(process,0,buffer,ref size)) return $"pid:{pid}";
        var path=buffer.ToString();
        if(!path.EndsWith(@"\ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)) return path;
        // Packaged apps can run inside a shared ApplicationFrameHost frame.
        string identity=$"frame:{hwnd}";
        EnumChildWindows(hwnd,(child,_)=>{
            ShellGuard.GetWindowThreadProcessId(child,out int childPid);
            if(childPid==pid || childPid==0) return true;
            using var client=OpenProcess(0x1000,false,childPid);
            uint length=(uint)buffer.Capacity;
            if(client.IsInvalid || GetApplicationUserModelId(client,ref length,buffer)!=0 || buffer.Length==0) return true;
            identity="app:"+buffer;
            return false;
        },0);
        return identity;
    }

    static BitmapSource? ReadIcon(nint hwnd)
    {
        // WM_GETICON returns a borrowed HICON. Limit waits on unresponsive applications.
        SendMessageTimeoutW(hwnd,0x7F,1,0,2,40,out var icon);
        if(icon==0) icon=GetClassLongPtrW(hwnd,-14);
        if(icon==0) SendMessageTimeoutW(hwnd,0x7F,2,0,2,40,out icon);
        if(icon==0) icon=GetClassLongPtrW(hwnd,-34);
        if(icon==0) return null;
        try
        {
            var source=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or COMException) { return null; }
    }

    static void ForEachAppWindow(Action<nint,int,string> visit)
    {
        var text=new StringBuilder(1024);
        EnumWindows((hwnd,_)=>{
            if(!IsWindowVisible(hwnd)) return true;
            ShellGuard.GetWindowThreadProcessId(hwnd,out int pid);
            if(pid==Environment.ProcessId || pid==0) return true;
            int style=GetWindowLongW(hwnd,-20);
            const int toolWindow=0x80,noActivate=0x08000000,appWindow=0x40000;
            if((style&appWindow)==0 && ((style&(toolWindow|noActivate))!=0 || GetWindow(hwnd,4)!=0)) return true;
            if(DwmGetWindowAttribute(hwnd,14,out var cloaked,4)==0 && cloaked!=0) return true;
            GetClassName(hwnd,text,text.Capacity);
            if(text.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                or "Windows.UI.Core.CoreWindow" or "ApplicationManager_DesktopShellWindow") return true;
            if(GetWindowText(hwnd,text,text.Capacity)==0) return true;
            var title=text.ToString().Trim();
            if(title.Length==0) return true;
            visit(hwnd,pid,title);
            return true;
        },0);
    }

    internal static void MinimizeAll()=>ForEachAppWindow((hwnd,_,_)=>{
        if(!IsIconic(hwnd)) ShowWindowAsync(hwnd,6); // SW_MINIMIZE
    });

    internal List<TaskWindow> Scan()
    {
        var result=new List<TaskWindow>();
        var seen=new HashSet<(nint,int)>();
        ForEachAppWindow((hwnd,pid,title)=>{
            var key=(hwnd,pid);
            seen.Add(key);
            if(!cache.TryGetValue(key,out var app)) cache[key]=app=(ReadIcon(hwnd),AppId(pid,hwnd));
            result.Add(new(hwnd,pid,MonitorFromWindow(hwnd,2),title,IsIconic(hwnd),app.Icon,app.AppId));
        });
        foreach(var key in cache.Keys.Where(k=>!seen.Contains(k)).ToArray()) cache.Remove(key);
        return result;
    }

    internal static bool Valid(TaskWindow task)
    {
        ShellGuard.GetWindowThreadProcessId(task.Handle,out int pid);
        return pid==task.Pid && IsWindowVisible(task.Handle);
    }
    internal static void RequestClose(TaskWindow task)
    {
        if(Valid(task)) PostMessageW(task.Handle,0x10,0,0);
    }
    internal static nint ActiveRoot(nint hwnd)
    {
        for(int i=0;i<8;i++)
        {
            var owner=GetWindow(hwnd,4);
            if(owner==0 || !IsWindowVisible(owner) || (GetWindowLongW(hwnd,-20)&0x40000)!=0) break;
            hwnd=owner;
        }
        return hwnd;
    }
    internal static void Switch(TaskWindow task,bool minimize)
    {
        if(!Valid(task)) return;
        if(IsIconic(task.Handle)) ShowWindowAsync(task.Handle,9);
        else if(minimize && ActiveRoot(GetForegroundWindow())==task.Handle) { ShowWindowAsync(task.Handle,6); return; }
        SetForegroundWindow(task.Handle);
    }
}
