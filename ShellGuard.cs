using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NewUI;

// Only this child owns the taskbar visibility changes. It never writes shell settings.
internal static class ShellGuard
{
    internal const string StopName=@"Local\NewUI.Desktop.Restore";
    internal static string PulseName(int pid)=>$@"Local\NewUI.Desktop.Pulse.{pid}";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern nint FindWindowEx(nint parent,nint after,string? cls,string? title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint window,int command);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(nint window,StringBuilder name,int length);

    static IEnumerable<(nint Window,int Pid)> Taskbars()
    {
        foreach(var cls in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"})
        {
            nint hwnd=0;
            while((hwnd=FindWindowEx(0,hwnd,cls,null))!=0)
            {
                GetWindowThreadProcessId(hwnd,out int pid);
                yield return (hwnd,pid);
            }
        }
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint GetProp(nint hwnd,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern bool SetProp(nint hwnd,string name,nint value);
    internal const string RailEnabled="NewUI.Rail.Enabled";
    internal static bool RailVisible(nint monitor,int owner)
    {
        var rail=FindWindowEx(0,0,null,$"NewUI.Rail.{monitor}");
        if(rail==0) return false;
        GetWindowThreadProcessId(rail,out int pid);
        if(pid!=owner) return false;
        var enabled=GetProp(rail,RailEnabled);
        return enabled==0 ? IsWindowVisible(rail) : enabled==1;
    }

    internal static bool OwnedBy(int pid,string name)
    {
        try
        {
            using var process=Process.GetProcessById(pid);
            return string.Equals(process.ProcessName,name,StringComparison.OrdinalIgnoreCase);
        }
        catch(ArgumentException) { return false; }
        catch(InvalidOperationException) { return false; }
        catch(System.ComponentModel.Win32Exception) { return false; }
    }

    internal static void EmergencyShow()
    {
        foreach(var (hwnd,pid) in Taskbars())
            if(OwnedBy(pid,"explorer")) ShowWindowAsync(hwnd,8); // SW_SHOWNA
    }

    internal static WorkAreas Snapshot()
    {
        var backup=new WorkAreas();
        backup.Update(Taskbars().Where(t=>OwnedBy(t.Pid,"explorer")).Select(t=>t.Window).ToArray(),false);
        return backup;
    }

    internal static int RequestExit()
    {
        if(EventWaitHandle.TryOpenExisting(StopName,out var stop))
        {
            using(stop) stop.Set();
        }
        else EmergencyShow();
        return 0;
    }

    internal static int Run(int pid)
    {
        if(!EventWaitHandle.TryOpenExisting(PulseName(pid),out var pulse)) return 1;
        using var owner=Process.GetProcessById(pid);
        using var stop=EventWaitHandle.OpenExisting(StopName);
        using var heartbeat=pulse;
        var hidden=new HashSet<(nint Window,int Pid)>();
        var areas=new WorkAreas();
        int tick=0;
        var elapsed=Stopwatch.StartNew();
        var startup=Stopwatch.StartNew();
        bool confirmed=false;
        try
        {
            while(!owner.HasExited && !stop.WaitOne(0))
            {
                if(heartbeat.WaitOne(0)) elapsed.Restart();
                if(elapsed.Elapsed.TotalSeconds>8) return 2;
                if(!confirmed && startup.Elapsed.TotalSeconds>=10)
                {
                    confirmed=true;
                    AlphaRecovery.Finish(false);
                }
                var bars=Taskbars().ToArray();
                foreach(var bar in bars)
                {
                    if(!IsWindowVisible(bar.Window) || !OwnedBy(bar.Pid,"explorer")) continue;
                    hidden.Add(bar);
                    ShowWindowAsync(bar.Window,0); // SW_HIDE
                }
                areas.Update(bars.Where(hidden.Contains).Select(t=>t.Window).ToArray(),owner:pid);
                if(++tick%2==0) areas.FitWindows(pid);
                if(stop.WaitOne(200)) break;
            }
            return 0;
        }
        finally
        {
            TaskMotion.Recover(pid);
            foreach(var (hwnd,originalPid) in hidden)
            {
                GetWindowThreadProcessId(hwnd,out int current);
                var name=new StringBuilder(128);
                GetClassName(hwnd,name,name.Capacity);
                if(current==originalPid && name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                    ShowWindowAsync(hwnd,8);
            }
            areas.Restore();
            if(!confirmed && owner.HasExited && !stop.WaitOne(0)) AlphaRecovery.Finish(true);
        }
    }
}
