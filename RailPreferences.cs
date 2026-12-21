using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace NewUI;

internal sealed record DisplayOption(nint Monitor,string Key,string Number,string Label,bool Primary)
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public WorkAreas.Box Screen,Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Interface;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string RegistryKey;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool EnumDisplayDevicesW(string name,uint index,ref Device device,uint flags);

    internal static DisplayOption Read(nint monitor)
    {
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfoW(monitor,ref info)) return new(monitor,monitor.ToString(),"?", "Монитор",false);
        var device=new Device{Size=Marshal.SizeOf<Device>()};
        // The interface path survives changes to the DISPLAY number on reconnect.
        string key=info.Name;
        // Inactive panels can appear first under multiple display adapters.
        for(uint i=0;EnumDisplayDevicesW(info.Name,i,ref device,1);i++)
        {
            if((device.Flags&1)==0 || string.IsNullOrEmpty(device.Interface)) continue;
            key=device.Interface;
            break;
        }
        var number=info.Name.Replace(@"\\.\DISPLAY","",StringComparison.OrdinalIgnoreCase);
        var b=info.Screen;
        bool primary=(info.Flags&1)!=0;
        return new(monitor,key,number,$"Монитор {number} · {b.Right-b.Left}×{b.Bottom-b.Top}",primary);
    }
}

internal static class RailPreferences
{
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NewUI",Environment.GetCommandLineArgs().Contains("--desktop-test") ? "monitor.test" : "monitor.txt");

    internal static string Load()
    {
        try { return File.Exists(FileName) ? File.ReadAllText(FileName).Trim() : ""; }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return ""; }
    }

    internal static bool Save(string key)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName+".tmp",key);
            File.Move(FileName+".tmp",FileName,true);
            return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }
}

public partial class MainWindow
{
    bool railVisible=true;
    internal void UpdateRailOptions(DisplayOption[] screens,nint selected,nint here,bool fallback)
    {
        railVisible=selected==0 || selected==here;
        Rail.Visibility=railVisible ? Visibility.Visible : Visibility.Collapsed;
        MonitorSection.Visibility=Visibility.Visible;
        MonitorOptions.Children.Clear();
        void Option(string key,string id,string label,bool chosen)
        {
            var line=new DockPanel();
            line.Children.Add(new TextBlock{Text=chosen ? "✓" : "",Width=23,Foreground=Brushes.Plum});
            line.Children.Add(new TextBlock{Text=label,FontSize=13});
            var button=new Button{Content=line,Background=chosen ? new SolidColorBrush(Color.FromRgb(37,36,45)) : Brushes.Transparent};
            AutomationProperties.SetAutomationId(button,id);
            AutomationProperties.SetName(button,label+(chosen ? ", выбрано" : ""));
            button.Click+=(_,_)=>Session?.ChooseMonitor(key);
            MonitorOptions.Children.Add(button);
        }
        Option("","RailAll","На всех мониторах",selected==0);
        foreach(var screen in screens)
            Option(screen.Key,"RailOnly"+screen.Number,screen.Label+(screen.Monitor==here ? " · этот" : ""),screen.Monitor==selected);
        MonitorNote.Visibility=fallback ? Visibility.Visible : Visibility.Collapsed;
    }
}
