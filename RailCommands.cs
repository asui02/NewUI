using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NewUI;

public partial class MainWindow
{
    record RailAction(string Id,string Label,string Icon,string? Target,bool Admin=false)
    {
        internal ProcessStartInfo StartInfo()
        {
            string path=Target=="ms-settings:" ? Target : Path.Combine(Environment.SystemDirectory,Target!);
            return new(path) {
                UseShellExecute=true,Verb=Admin ? "runas" : "open",
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
        }
    }

    void InitRailCommands()
    {
        const string powershell=@"WindowsPowerShell\v1.0\powershell.exe";
        RailAction?[] actions=[
            new("Control","Панель управления","\uE9F5","control.exe"),
            new("Settings","Настройки Windows","\uE713","ms-settings:"),
            null,
            new("PowerShell","PowerShell","\uE756",powershell),
            new("PowerShellAdmin","PowerShell","\uE756",powershell,true),
            new("Cmd","Командная строка","\uE756","cmd.exe"),
            new("CmdAdmin","Командная строка","\uE756","cmd.exe",true),
            null,
            new("MinimizeAll","Скрыть все окна","\uE7F4",null),
            new("TaskManager","Диспетчер задач","\uE9D9","Taskmgr.exe")
        ];
        var icons=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        foreach(var action in actions)
        {
            if(action==null)
            {
                CommandList.Children.Add(new Border {Height=1,Margin=new Thickness(10,4,10,4),
                    Background=new SolidColorBrush(Color.FromArgb(38,255,255,255))});
                continue;
            }
            var row=new DockPanel();
            row.Children.Add(new TextBlock {FontFamily=icons,FontSize=16,Width=28,
                VerticalAlignment=VerticalAlignment.Center,Text=action.Admin ? "\uEA18" : action.Icon,
                Foreground=action.Admin ? Brushes.LightSkyBlue : Brushes.White});
            var label=new StackPanel();
            label.Children.Add(new TextBlock {Text=action.Label,FontSize=13});
            if(action.Admin) label.Children.Add(new TextBlock {Text="От имени администратора",FontSize=11,
                Foreground=Brushes.LightGray,Margin=new Thickness(0,1,0,0)});
            row.Children.Add(label);
            var button=new Button {Content=row,Tag=action,MinHeight=36,Padding=new Thickness(10,5,8,5),
                HorizontalContentAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetAutomationId(button,"RailCommand_"+action.Id);
            AutomationProperties.SetName(button,action.Label+(action.Admin ? " от имени администратора" : ""));
            button.Click+=(_,_)=>RunRailAction(action);
            CommandList.Children.Add(button);
        }
    }

    void RailRightClick(object sender,MouseButtonEventArgs e)
    {
        e.Handled=true;
        ShowRailCommands(e.GetPosition(Window.GetWindow(RailBody)).Y,taskButtons.Values.FirstOrDefault(b=>b.IsMouseOver));
    }

    StackPanel TaskCommands(TaskButton task)
    {
        var commands=new StackPanel();
        void Add(string id,string glyph,string label,Action run,bool enabled=true)
        {
            var row=new DockPanel();
            row.Children.Add(new TextBlock{Text=glyph,Width=28,FontSize=16,VerticalAlignment=VerticalAlignment.Center,
                FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")});
            row.Children.Add(new TextBlock{Text=label,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
            var button=new Button{Content=row,MinHeight=36,Padding=new Thickness(10,5,8,5),
                IsEnabled=enabled,Opacity=enabled ? 1 : .45};
            AutomationProperties.SetAutomationId(button,"TaskCommand_"+id);
            AutomationProperties.SetName(button,label);
            button.Click+=(_,_)=>{ ClosePanels(); run(); };
            commands.Children.Add(button);
        }
        var windows=task.Items;
        if(task.Pin is {} pin)
            Add("Unpin","\uE77A","Открепить от панели задач",()=>ChangePin(pin.Id,null));
        else
        {
            var app=windows[0];
            Add("Pin","\uE718","Закрепить на панели задач",()=>ChangePin(app.AppId,app),PinnedApp.Supported(app.AppId));
        }
        if(windows.Length>0)
            Add("Close","\uE711",windows.Length==1 ? "Закрыть" : $"Закрыть все окна ({windows.Length})",()=>{
                foreach(var window in windows) WindowCatalog.RequestClose(window);
            });
        return commands;
    }

    void ChangePin(string id,TaskWindow? add)
    {
        try { PinnedApps.Change(id,add); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            MessageBox.Show("Не удалось сохранить закреплённые приложения: "+ex.Message,"NewUI");
        }
    }

    void LaunchPin(PinnedApp pin)
    {
        if(!pin.Id.StartsWith("app:")) { Launch(pin.Id); return; }
        ClosePanels();
        var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        try { Process.Start(explorer,@"shell:AppsFolder\"+pin.Id[4..])?.Dispose(); }
        catch(Win32Exception ex) { MessageBox.Show(ex.Message,"NewUI"); }
    }

    void ShowRailCommands(double y,TaskButton? task=null)
    {
        HidePreview(true);
        var commands=task==null ? CommandList : TaskCommands(task);
        RailCommands.Child=commands;
        RailCommands.Width=task==null ? 308 : 266;
        RailCommands.Margin=new Thickness(38,8,0,8);
        if(activePanel!=RailCommands) Toggle(RailCommands);
        RailCommands.UpdateLayout();
        double bottom=ActualHeight-RailCommands.ActualHeight-8;
        if(y-24>=bottom)
            RailCommands.VerticalAlignment=VerticalAlignment.Bottom;
        else
        {
            RailCommands.VerticalAlignment=VerticalAlignment.Top;
            RailCommands.Margin=new Thickness(38,Math.Max(y-24,8),0,8);
        }
        commands.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled)?.Focus();
    }

    void RunRailAction(RailAction action)
    {
        ClosePanels();
        if(action.Target==null) { WindowCatalog.MinimizeAll(); return; }
        try { Process.Start(action.StartInfo())?.Dispose(); }
        catch(Win32Exception ex) when(ex.NativeErrorCode==1223) { } // UAC cancelled
        catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException)
        {
            MessageBox.Show(action.Label+": "+ex.Message,"NewUI",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
