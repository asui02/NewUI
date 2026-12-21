param([switch]$Crash,[switch]$StartMenu,[switch]$SettingsExit,[switch]$Tasks,[switch]$Monitors,[switch]$Commands,[switch]$Drag,
      [string]$exe=(Join-Path $PSScriptRoot '..\bin\Debug\net10.0-windows\NewUI.exe'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class DesktopCheck {
    public delegate bool Callback(IntPtr h, IntPtr p);
    [DllImport("user32")] static extern bool EnumWindows(Callback f,IntPtr p);
    [DllImport("user32")] static extern int GetClassName(IntPtr h,StringBuilder s,int n);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern IntPtr FindWindow(string c,string s);
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr GetProp(IntPtr hwnd,string key);
    public static int MotionWidth(bool sample=false){
        var h=FindWindow(null,"NewUI.TaskMotion");
        RECT r;
        if(!IsWindowVisible(h) || !GetWindowRect(h,out r))return 0;
        if(sample) {
            var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
            GetWindowRect(h,out r);
            bool red=RedAt((r.l+r.r)/2,(r.t+r.b)/2);
            SetThreadDpiAwarenessContext(old);
            return red ? 1 : 0;
        }
        return r.r-r.l;
    }
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetPhysicalCursorPos(int x,int y);
    [DllImport("user32")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,IntPtr extra);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
    public static bool RedAt(int x,int y){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        var dc=GetDC(IntPtr.Zero);
        uint c=GetPixel(dc,x,y);
        ReleaseDC(IntPtr.Zero,dc);
        SetThreadDpiAwarenessContext(old);
        Console.WriteLine("Test window preview pixel: {0:X}",c);
        return (c&255)>200 && (c>>8)<0x4040;
    }
    public static bool Active(int pid){
        uint id;
        GetWindowThreadProcessId(GetForegroundWindow(),out id);
        Console.WriteLine("Foreground hwnd={0}, pid={1}",GetForegroundWindow(),id);
        return id==pid;
    }
    [DllImport("user32")] public static extern void keybd_event(byte key,byte scan,uint flags,IntPtr extra);
    struct RECT { public int l,t,r,b; }
    struct Monitor {public int size;public RECT screen,work;public int flags;}
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flag);
    [DllImport("user32")] static extern IntPtr MonitorFromRect(ref RECT bounds,int flag);
    public static IntPtr At(int x,int y){
        var r=new RECT{l=x,t=y,r=x+1,b=y+1};
        return FindWindow(null,"NewUI.Rail."+MonitorFromRect(ref r,2));
    }
    [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr mon,ref Monitor info);
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static int[] PhysicalScreen(IntPtr hwnd){
        var m=new Monitor{size=40};
        GetMonitorInfo(MonitorFromWindow(hwnd,2),ref m);
        return new[]{m.screen.l,m.screen.t,m.screen.r-m.screen.l,m.screen.b-m.screen.t};
    }
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out RECT rect,int size);
    [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
    public static bool Fits(IntPtr hwnd){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var m=new Monitor{size=40};
            GetMonitorInfo(MonitorFromWindow(hwnd,2),ref m);
            RECT r; DwmGetWindowAttribute(hwnd,9,out r,16);
            Console.WriteLine("Maximized insets: {0},{1},{2},{3}",r.l-m.screen.l,r.t-m.screen.t,m.screen.r-r.r,m.screen.b-r.b);
            return Math.Abs(r.l-m.work.l)<=1 && Math.Abs(r.b-m.work.b)<=1;
        }finally{SetThreadDpiAwarenessContext(old);}
    }
    public static bool ClearsRail(IntPtr hwnd){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var m=new Monitor{size=40};
            GetMonitorInfo(MonitorFromWindow(hwnd,2),ref m);
            RECT r; DwmGetWindowAttribute(hwnd,9,out r,16);
            return r.l>=m.work.l;
        }finally{SetThreadDpiAwarenessContext(old);}
    }
    public static IntPtr Menu(IntPtr desktop){
        return FindWindow(null,"NewUI.Menu."+MonitorFromWindow(desktop,2));
    }
    [DllImport("user32")] static extern IntPtr WindowFromPoint(long point);
    static IntPtr Hit(int x,int y){return WindowFromPoint(((long)y<<32)|(uint)x);}
    public static bool LeftEdge(IntPtr app,bool fullscreen){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var m=new Monitor{size=40};
            GetMonitorInfo(MonitorFromWindow(app,2),ref m);
            int x=m.screen.l+10,y=(m.screen.t+m.screen.b)/2;
            var hit=Hit(x,y);
            RECT fr; DwmGetWindowAttribute(app,9,out fr,16);
            RECT raw; GetWindowRect(app,out raw);
            Console.WriteLine("Raw: {0},{1}-{2},{3}, screen={4}x{5}",raw.l,raw.t,raw.r,raw.b,m.screen.r,m.screen.b);
            Console.WriteLine("Frame: {0},{1}-{2},{3}, maximized={4}",fr.l,fr.t,fr.r,fr.b,IsZoomed(app));
            Console.WriteLine("Fullscreen={0}, app={1}, rail={2}, edge={3}, focus={4}",fullscreen,app,Rail(app),hit,GetForegroundWindow());
            return m.work.l>m.screen.l && (fullscreen ? hit==app && RedAt(x,y) : hit==Rail(app));
        } finally { SetThreadDpiAwarenessContext(old); }
    }
    public static bool PassThrough(IntPtr app){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var m=new Monitor{size=40};
            GetMonitorInfo(MonitorFromWindow(app,2),ref m);
            return Hit(m.screen.l+200,(m.screen.t+m.screen.b)/2)==app;
        } finally {SetThreadDpiAwarenessContext(old);}
    }
    public static bool Overlay(IntPtr app,IntPtr menu){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            var m=new Monitor{size=40};
            GetMonitorInfo(MonitorFromWindow(app,2),ref m);
            int y=(m.screen.t+m.screen.b)/2,x=m.screen.r-100;
            var rail=Rail(app);
            Console.WriteLine("Overlay hit test: rail={0}, menu={1}, app={2}",Hit(m.screen.l+10,y)==rail,Hit(m.screen.l+200,y)==menu,Hit(x,y)==app);
            return menu==rail && RedAt(x,y) && Hit(m.screen.l+10,y)==rail && Hit(m.screen.l+200,y)==menu && Hit(x,y)==app;
        } finally {SetThreadDpiAwarenessContext(old);}
    }
    public static IntPtr Rail(IntPtr desktop){
        return FindWindow(null,"NewUI.Rail."+MonitorFromWindow(desktop,2));
    }
    public static string Area(IntPtr hwnd){
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        var m=new Monitor{size=40};
        GetMonitorInfo(MonitorFromWindow(hwnd,2),ref m);
        SetThreadDpiAwarenessContext(old);
        return string.Format("{0},{1},{2},{3}",m.work.l-m.screen.l,m.work.t-m.screen.t,m.screen.r-m.work.r,m.screen.b-m.work.b);
    }
    public static IntPtr Inspect(int owner){
        IntPtr found=IntPtr.Zero;
        EnumWindows((h,p)=>{
            if(!IsWindowVisible(h)) return true;
            if(IsZoomed(h)) Fits(h);
            uint id; GetWindowThreadProcessId(h,out id);
            var s=new StringBuilder(256); GetClassName(h,s,256);
            if(id==owner || s.ToString()=="Progman" || s.ToString()=="WorkerW" || h==GetForegroundWindow()){
                RECT r; GetWindowRect(h,out r);
                Console.WriteLine("{0} pid={1} {2},{3}-{4},{5} foreground={6}",s,id,r.l,r.t,r.r,r.b,h==GetForegroundWindow());
                if(id==owner && r.r-r.l>600)found=h;
            }
            return true;
        },IntPtr.Zero);
        return found;
    }
}
'@
if(Get-Process NewUI -ErrorAction SilentlyContinue){throw 'Close existing NewUI before this test.'}
if($Monitors){Remove-Item "$env:LOCALAPPDATA\NewUI\monitor.test" -ErrorAction SilentlyContinue}
$bar=[DesktopCheck]::FindWindow('Shell_TrayWnd',$null)
if(![DesktopCheck]::IsWindowVisible($bar)){throw 'Taskbar not initially visible'}
$before=[DesktopCheck]::Area($bar)
$ui=Start-Process $exe '--desktop-test' -PassThru
try {
    Start-Sleep -Milliseconds 2200
    $hwnd=[DesktopCheck]::Inspect($ui.Id)
    if($hwnd -eq 0 -or [DesktopCheck]::IsWindowVisible($bar)){throw 'Desktop or taskbar failure'}
    Write-Output "Work margins: $before -> $([DesktopCheck]::Area($bar)), other: $([DesktopCheck]::Area($hwnd))"
    if([DesktopCheck]::Area($bar) -notmatch '^[1-9]\d*,0,0,0$' -or [DesktopCheck]::Area($hwnd) -notmatch '^[1-9]\d*,0,0,0$'){throw 'Incorrect work margins'}
    $rail=[DesktopCheck]::Rail($hwnd)
    $overlay=[DesktopCheck]::Menu($hwnd)
    if(!$rail){throw 'Missing rail'}
    if($Drag){
        $root=[Windows.Automation.AutomationElement]::FromHandle($rail)
        $oldCursor=[Windows.Forms.Cursor]::Position
        $find=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
        function DragIcon($from,$to){
            $a=$from.Current.BoundingRectangle
            $b=$to.Current.BoundingRectangle
            $x=[int]($a.Left+$a.Width/2)
            $y=[int]($a.Top+$a.Height/2)
            [void][DesktopCheck]::SetPhysicalCursorPos($x,$y)
            Start-Sleep -Milliseconds 80
            [DesktopCheck]::mouse_event(2,0,0,0,0)
            try{
                foreach($step in 1..8){
                    [void][DesktopCheck]::SetPhysicalCursorPos($x,[int]($y+($b.Top-$a.Top)*$step/8))
                    Start-Sleep -Milliseconds 35
                }
            }finally{[DesktopCheck]::mouse_event(4,0,0,0,0)}
            Start-Sleep -Milliseconds 850
            if([Math]::Abs($from.Current.BoundingRectangle.Top-$b.Top) -gt 2){throw 'Icon did not move'}
        }
        $icons=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,$find) | Where-Object {!$_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Width -gt 0} | Sort-Object {$_.Current.BoundingRectangle.Top})
        DragIcon $icons[1] $icons[2]
        $tasksOnRail=@($icons | Where-Object {$_.Current.AutomationId -like 'Task_*'})
        if($tasksOnRail.Count -ge 2){DragIcon $tasksOnRail[0] $tasksOnRail[1]}
        Get-Content "$env:LOCALAPPDATA\NewUI\order.$($ui.Id).test" | ConvertFrom-Json | ForEach-Object {"Saved order for $($_.Count) icons"}
        [Windows.Forms.Cursor]::Position=$oldCursor
    }
    if($Commands){
        $root=[Windows.Automation.AutomationElement]::FromHandle($rail)
        $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),'SettingsButton'
        $bounds=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition).Current.BoundingRectangle
        $oldCursor=[Windows.Forms.Cursor]::Position
        [void][DesktopCheck]::SetPhysicalCursorPos([int]($bounds.Left+10),[int]($bounds.Top+10))
        function ClickGear {
            [DesktopCheck]::mouse_event(2,0,0,0,0)
            Start-Sleep -Milliseconds 35
            [DesktopCheck]::mouse_event(4,0,0,0,0)
        }
        Start-Sleep -Milliseconds 100
        ClickGear
        Start-Sleep -Milliseconds 350
        if(![DesktopCheck]::IsWindowVisible($overlay)){throw 'Gear failed to open settings'}
        ClickGear
        Start-Sleep -Milliseconds 45
        if(![DesktopCheck]::IsWindowVisible($overlay)){throw 'Settings closed without animation'}
        Start-Sleep -Milliseconds 300
        if([DesktopCheck]::IsWindowVisible($overlay)){throw 'Gear reopened settings instead of closing'}
        ClickGear
        Start-Sleep -Milliseconds 90
        ClickGear
        Start-Sleep -Milliseconds 50
        ClickGear
        Start-Sleep -Milliseconds 350
        if(![DesktopCheck]::IsWindowVisible($overlay)){throw 'Rapid settings toggle failed'}
        ClickGear
        Start-Sleep -Milliseconds 300
        if([DesktopCheck]::IsWindowVisible($overlay)){throw 'Settings stayed open'}
        'Settings click, animated close and reversal passed'
        [DesktopCheck]::mouse_event(8,0,0,0,0)
        [DesktopCheck]::mouse_event(16,0,0,0,0)
        Start-Sleep -Milliseconds 450
        foreach($id in 'Control','Settings','PowerShell','PowerShellAdmin','Cmd','CmdAdmin','MinimizeAll','TaskManager'){
            $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),("RailCommand_"+$id)
            $item=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
            if(!$item -or $item.Current.IsOffscreen -or $item.Current.BoundingRectangle.Bottom -gt $root.Current.BoundingRectangle.Bottom){throw "Missing command $id"}
        }
        [void][DesktopCheck]::PostMessage($rail,0x100,27,1)
        [void][DesktopCheck]::PostMessage($rail,0x101,27,1)
        Start-Sleep -Milliseconds 300
        if(!$item.Current.IsOffscreen){throw 'Commands did not close'}
        [Windows.Forms.Cursor]::Position=$oldCursor
        'Rail context menu: eight commands and Escape passed'
    }
    if($Monitors){
        function Choose($handle,$id){
            $root=[Windows.Automation.AutomationElement]::FromHandle($handle)
            $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),$id
            $button=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
            if(!$button){throw "Missing $id"}
            $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 750
        }
        Choose $rail 'SettingsButton'
        $screens=[Windows.Forms.Screen]::AllScreens
        foreach($screen in $screens){
            Choose $overlay ('RailOnly'+($screen.DeviceName -replace '\D',''))
            foreach($item in $screens){
                $h=[DesktopCheck]::At(($item.Bounds.X+5),($item.Bounds.Y+5))
                $enabled=$item.DeviceName -eq $screen.DeviceName
                $area=[DesktopCheck]::Area($h)
                Write-Output "$($item.DeviceName): $area visible=$([DesktopCheck]::IsWindowVisible($h))"
                if([DesktopCheck]::IsWindowVisible($h) -ne $enabled -or ($area -ne '0,0,0,0') -ne $enabled){throw 'Incorrect single-screen layout'}
            }
        }
        Choose $overlay 'RailAll'
        if(![DesktopCheck]::IsWindowVisible($rail) -or [DesktopCheck]::Area($bar) -eq '0,0,0,0'){throw 'All screens not restored'}
        Choose $rail 'SettingsButton'
    }
    if($Tasks){
        Add-Type -AssemblyName System.Windows.Forms,UIAutomationClient,UIAutomationTypes
        $root=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Write-Output $root.Current.ItemStatus
        if(!$root.Current.ItemStatus){throw 'Wallpaper not ready'}
        $root=[Windows.Automation.AutomationElement]::FromHandle($rail)
        $rect=[Windows.Forms.Screen]::FromHandle($hwnd).Bounds
        $form=New-Object Windows.Forms.Form
        $form.StartPosition='Manual'
        $form.Left=[int]($rect.X+1)
        $form.Top=[int]($rect.Y+100)
        $form.Text='NewUI task test'
        $form.BackColor=[Drawing.Color]::Red
        $form.Show()
        $id='Task_'+$form.Handle.ToInt64()
        $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),$id
        function Pump {for($j=0;$j -lt 55;$j++){[Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20}}
        Pump
        if(![DesktopCheck]::ClearsRail($form.Handle)){throw 'Window overlaps rail'}
        $button=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        if(!$button -or $button.Current.Name -ne $form.Text){
            Write-Output "$rect $id $($form.Bounds)"
            $root.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.AutomationId} | Where-Object {$_ -like 'Task_*'}
            throw 'Missing window button'
        }
        $form.WindowState='Maximized'
        Pump
        if(![DesktopCheck]::Fits($form.Handle)){throw 'Maximized frame does not fit'}
        $form.WindowState='Minimized'
        Pump
        $oldCursor=[Windows.Forms.Cursor]::Position
        function CheckMotion($restore,$animate=$true){
            $b=$button.Current.BoundingRectangle
            [void][DesktopCheck]::SetPhysicalCursorPos([int]($b.Left+10),[int]($b.Top+10))
            Start-Sleep -Milliseconds 50
            [DesktopCheck]::mouse_event(2,0,0,0,0)
            [DesktopCheck]::mouse_event(4,0,0,0,0)
            [Windows.Forms.Cursor]::Position=$oldCursor
            $painted=$false
            $widths=for($j=0;$j -lt 65;$j++){
                [Windows.Forms.Application]::DoEvents()
                $w=[DesktopCheck]::MotionWidth($false)
                if(!$painted -and $w -gt 300){$painted=[DesktopCheck]::MotionWidth($true) -eq 1}
                if($w -gt 0){$w}
                Start-Sleep -Milliseconds 8
            }
            Write-Host "Restore=$restore widths=$widths state=$($form.WindowState) foreground=$([DesktopCheck]::GetForegroundWindow()) form=$($form.Handle)"
            if($animate){
                if(($widths | Sort-Object -Unique).Count -lt 5 -or ($widths[-1] -gt $widths[0]) -ne $restore){throw 'Incorrect transition'}
                if(!$painted){throw 'Missing DWM transition content'}
            }elseif($widths.Count){throw 'Animation still enabled'}
            if([DesktopCheck]::MotionWidth($false) -or [DesktopCheck]::GetProp($form.Handle,'NewUI.Motion.Owner').ToInt64()){throw 'Motion cleanup failed'}
            if([DesktopCheck]::GetProp($form.Handle,'NewUI.Motion.Frozen').ToInt64()){throw 'Thumbnail stayed frozen'}
            if(($form.WindowState -eq 'Minimized') -eq $restore){throw 'Unexpected window state'}
        }
        CheckMotion $true
        $form.Activate()
        [Windows.Forms.Application]::DoEvents()
        CheckMotion $false
        CheckMotion $true
        function ToggleMotion {
            $settingsCondition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),'SettingsButton'
            $settings=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$settingsCondition)
            $settings.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Pump
            $options=[Windows.Automation.AutomationElement]::FromHandle($overlay)
            $motionCondition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),'WindowMotion'
            $toggle=$options.FindFirst([Windows.Automation.TreeScope]::Descendants,$motionCondition)
            $toggle.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
            Pump
            [void][DesktopCheck]::PostMessage($overlay,0x100,27,1)
            [void][DesktopCheck]::PostMessage($overlay,0x101,27,1)
            Pump
        }
        ToggleMotion
        $form.WindowState='Minimized'
        Pump
        CheckMotion $true $false
        ToggleMotion
        if(Test-Path "$env:LOCALAPPDATA\NewUI\motion.test"){throw 'Motion preference not restored'}
        $other=New-Object Windows.Forms.Form
        $other.StartPosition='Manual'
        $other.Left=[int]($rect.X+450)
        $other.Top=[int]($rect.Y+250)
        $other.Text='NewUI group test'
        $other.BackColor=[Drawing.Color]::Red
        $other.Show()
        Pump
        if($button.Current.Name -notlike '*2'){throw 'Expected a group of two'}
        $oldCursor=[Windows.Forms.Cursor]::Position
        $bounds=$button.Current.BoundingRectangle
        [void][DesktopCheck]::SetPhysicalCursorPos([int]($bounds.Left+10),[int]($bounds.Top+10))
        Pump
        function PreviewButton($id){
            $find=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),$id
            $pidCondition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty),$ui.Id
            foreach($window in [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$pidCondition)){
                $match=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,$find)
                if($match){return $match}
            }
            [DesktopCheck]::Inspect($ui.Id) | Out-Host
            Write-Host "Cursor $([Windows.Forms.Cursor]::Position), button $($button.Current.BoundingRectangle)"
            throw "Missing $id"
        }
        $card=PreviewButton ('Preview_'+$other.Handle.ToInt64())
        $firstCard=PreviewButton ('Preview_'+$form.Handle.ToInt64())
        if($firstCard.Current.ItemStatus -and $card.Current.ItemStatus){throw 'Both cards marked active'}
        $bounds=$card.Current.BoundingRectangle
        if(![DesktopCheck]::RedAt([int]($bounds.X+$bounds.Width/2),[int]($bounds.Y+$bounds.Height/2))){throw 'Missing DWM image'}
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Pump
        $close=PreviewButton ('Close_'+$other.Handle.ToInt64())
        $close.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Pump
        if(!$other.IsDisposed -or $button.Current.Name -ne $form.Text){throw 'Closing a group member failed'}
        $card=PreviewButton ('Preview_'+$form.Handle.ToInt64())
        $card.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Pump
        $previewGone=$false
        try { $previewGone=$card.Current.IsOffscreen -or !$card.Current.AutomationId }
        catch [Windows.Automation.ElementNotAvailableException] { $previewGone=$true }
        if(!$previewGone){throw 'Preview stayed open after selection'}
        $active=[DesktopCheck]::GetForegroundWindow() -eq $form.Handle
        if([bool]$button.Current.ItemStatus -ne $active){throw 'Focus marker mismatch'}
        Write-Output "Selected test window focused: $active"
        [Windows.Forms.Cursor]::Position=$oldCursor
        'Grouped windows, hover thumbnail, close and selection passed'
        function TaskCommand($target,$action){
            $bounds=$target.Current.BoundingRectangle
            [void][DesktopCheck]::SetPhysicalCursorPos([int]($bounds.Left+10),[int]($bounds.Top+10))
            [DesktopCheck]::mouse_event(8,0,0,0,0)
            [DesktopCheck]::mouse_event(16,0,0,0,0)
            Pump
            $find=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),("TaskCommand_"+$action)
            $entry=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$find)
            if(!$entry -or $entry.Current.IsOffscreen -or !$entry.Current.IsEnabled){throw "No task action: $action"}
            $entry.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Pump
        }
        TaskCommand $button 'Pin'
        if(!(Test-Path "$env:LOCALAPPDATA\NewUI\pins.$($ui.Id).test")){throw 'No pin saved'}
        $button=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        if($button.Current.Name -ne $form.Text){throw 'Wrong target for close'}
        TaskCommand $button 'Close'
        if(!$form.IsDisposed){throw 'Task menu did not close the selected window'}
        $saved=Get-Content "$env:LOCALAPPDATA\NewUI\pins.$($ui.Id).test" -Raw | ConvertFrom-Json
        $pinId=@($saved)[0].Id
        Write-Output "Saved pin: $pinId"
        $pinCondition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),("Pinned_"+$pinId)
        $pinned=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$pinCondition)
        if(!$pinned){throw 'Pin disappeared after close'}
        TaskCommand $pinned 'Unpin'
        if($root.FindFirst([Windows.Automation.TreeScope]::Descendants,$pinCondition)){throw 'Unpin failed'}
        'Pin, close and unpin passed'
        if($root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)){throw 'Stale window button'}
        'Window listed, restored and removed'
    }
    if($StartMenu){
        Add-Type -AssemblyName System.Windows.Forms
        $oldDpi=[DesktopCheck]::SetThreadDpiAwarenessContext([IntPtr](-4))
        $form=New-Object Windows.Forms.Form
        $form.Text='NewUI test'
        $bounds=[DesktopCheck]::PhysicalScreen([DesktopCheck]::GetForegroundWindow())
        $screenBounds=New-Object Drawing.Rectangle $bounds[0],$bounds[1],$bounds[2],$bounds[3]
        $form.StartPosition='Manual'
        $form.Location=New-Object Drawing.Point ($screenBounds.X+100),($screenBounds.Y+100)
        $form.BackColor=[Drawing.Color]::Red
        $form.TopMost=$true
        $form.Show()
        $form.WindowState='Maximized'
        $form.Activate()
        [Windows.Forms.Application]::DoEvents()
        $null=[DesktopCheck]::Active($ui.Id)
        [DesktopCheck]::keybd_event(91,91,1,0)
        Start-Sleep -Milliseconds 100
        [DesktopCheck]::keybd_event(91,91,3,0)
        for($i=0;$i -lt 55;$i++){[Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20}
        $null=[DesktopCheck]::Inspect($ui.Id)
        if(![DesktopCheck]::Active($ui.Id)){throw 'Start redirection failed'}
        $menu=[DesktopCheck]::GetForegroundWindow()
        if(![DesktopCheck]::Overlay($form.Handle,$menu)){throw 'Overlay obscures application or loses topmost position'}
        [void][DesktopCheck]::PostMessage($menu,0x100,27,1)
        [void][DesktopCheck]::PostMessage($menu,0x101,27,1)
        for($i=0;$i -lt 15;$i++){[Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20}
        if([DesktopCheck]::GetForegroundWindow() -eq $menu){throw 'Menu did not release focus after Escape'}
        if(![DesktopCheck]::PassThrough($form.Handle)){throw 'Closed menu blocks application'}
        function FocusPump {for($j=0;$j -lt 35;$j++){[Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20}}
        if([DesktopCheck]::GetForegroundWindow() -ne $form.Handle){
            [DesktopCheck]::keybd_event(91,91,1,0)
            Start-Sleep -Milliseconds 80
            [DesktopCheck]::keybd_event(91,91,3,0)
            FocusPump
            $testRoot=[Windows.Automation.AutomationElement]::FromHandle([DesktopCheck]::Rail($form.Handle))
            $testCond=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),("Task_"+$form.Handle.ToInt64())
            $item=$testRoot.FindFirst([Windows.Automation.TreeScope]::Descendants,$testCond)
            $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            FocusPump
        }
        if([DesktopCheck]::GetForegroundWindow() -ne $form.Handle){throw 'Could not focus test window'}
        if(![DesktopCheck]::LeftEdge($form.Handle,$false)){throw 'Maximized app hid the rail'}
        $form.WindowState='Normal'
        $form.FormBorderStyle='None'
        $form.Bounds=$screenBounds
        $form.Activate()
        FocusPump
        if(![DesktopCheck]::LeftEdge($form.Handle,$true)){throw 'Fullscreen app did not cover rail'}
        [DesktopCheck]::keybd_event(91,91,1,0)
        Start-Sleep -Milliseconds 80
        [DesktopCheck]::keybd_event(91,91,3,0)
        FocusPump
        if([DesktopCheck]::GetForegroundWindow() -ne $menu -or ![DesktopCheck]::LeftEdge($form.Handle,$false) -or [DesktopCheck]::PassThrough($form.Handle)){throw 'Win did not reveal menu over fullscreen'}
        [void][DesktopCheck]::PostMessage($menu,0x100,27,1)
        [void][DesktopCheck]::PostMessage($menu,0x101,27,1)
        FocusPump
        if(![DesktopCheck]::LeftEdge($form.Handle,$true)){throw 'Rail remained after closing menu'}
        $form.Width=$form.Width-150
        $form.Left=$screenBounds.X+80
        FocusPump
        if(![DesktopCheck]::LeftEdge($form.Handle,$false)){throw 'Rail not restored after fullscreen'}
        $form.Close()
        [void][DesktopCheck]::SetThreadDpiAwarenessContext($oldDpi)
        $oldDpi=$null
    }
    if($SettingsExit){
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $root=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        foreach($id in 'SettingsButton','ExitButton'){
            $target=if($id -eq 'SettingsButton'){$rail}else{$overlay}
            $root=[Windows.Automation.AutomationElement]::FromHandle($target)
            $condition=New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),$id
            $button=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
            $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 400
        }
    }
    elseif($Crash){$ui.Kill()}
    else {[void][DesktopCheck]::PostMessage($hwnd,16,0,0)}
    if(!$ui.WaitForExit(4000)){throw 'Exit timed out'}
    Start-Sleep -Milliseconds 600
    if(![DesktopCheck]::IsWindowVisible($bar)){throw 'Restore failed'}
    if([DesktopCheck]::Area($bar) -ne $before){throw "Work area not restored: $([DesktopCheck]::Area($bar))"}
    'Taskbar restored'
} finally {
    Remove-Item "$env:LOCALAPPDATA\NewUI\pins.$($ui.Id).test" -ErrorAction SilentlyContinue
    Remove-Item "$env:LOCALAPPDATA\NewUI\order.$($ui.Id).test" -ErrorAction SilentlyContinue
    if($oldCursor){[Windows.Forms.Cursor]::Position=$oldCursor}
    if($other){$other.Dispose()}
    if($form){$form.Dispose()}
    if($oldDpi){[void][DesktopCheck]::SetThreadDpiAwarenessContext($oldDpi)}
    if($Monitors){Remove-Item "$env:LOCALAPPDATA\NewUI\monitor.test" -ErrorAction SilentlyContinue}
    if($Tasks){Remove-Item "$env:LOCALAPPDATA\NewUI\motion.test" -ErrorAction SilentlyContinue}
    if(!$ui.HasExited -or ![DesktopCheck]::IsWindowVisible($bar)){Start-Process $exe '--restore' -Wait}
}
