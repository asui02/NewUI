using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NewUI;

internal record Entry(string Name, string Path);
internal static class Catalog
{
    static readonly string WindowsRoot=Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\";
    static readonly string UserInstaller=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Installer\");
    const RegexOptions Options=RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex MaintenanceName=new(
        @"\b(uninstall(er)?|uninst|remove|deinstall(er)?|repair|updater?|setup|install|recovery|error reporter|report a problem|help|manuals?|documentation|module docs|readme|release notes|license|configure display language|debugging information collecting tool|duplexing wizard|языковые параметры|удалить|удаление|деинсталляция|деинсталлировать|обновить|обновление|справка|руководство|установка|восстановление)\b|^Visual Studio Installer$",
        Options);
    static readonly Regex MaintenanceExe=new(
        @"(^|[-_. ])(unins(t(all(er)?)?)?|deinstall|setup|installer)\d*$|uninstall(er)?$|updater$|^(msiexec|setlang|wintoast|errorreporter|unitybugreporter|wmplayer|msedge|wsl|appcertui|appvlp)$",
        Options);
    static readonly Regex MaintenanceArgs=new(
        @"(?:^|\s)""?(?:--?|/)(?:uninstall|remove|repair|update|recovery|uninst|deinstall)(?:\b|$)|(?:^|\s)/x(?:\s|\{|$)",Options);

    internal static bool IsUserApp(string name,string target,string arguments)
    {
        if(!Path.IsPathFullyQualified(target) || MaintenanceName.IsMatch(name) ||
           MaintenanceArgs.IsMatch(arguments)) return false;
        // Advertised MSI shortcuts can point at a cached icon instead of the program.
        bool installerIcon=target.StartsWith(WindowsRoot+@"Installer\",StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(UserInstaller,StringComparison.OrdinalIgnoreCase);
        if(!installerIcon && (target.StartsWith(WindowsRoot,StringComparison.OrdinalIgnoreCase)
            || target.Contains(@"\Windows Kits\",StringComparison.OrdinalIgnoreCase))) return false;
        string extension=Path.GetExtension(target);
        if(!extension.Equals(".exe",StringComparison.OrdinalIgnoreCase) &&
           !(installerIcon && extension.Equals(".ico",StringComparison.OrdinalIgnoreCase))) return false;
        var executable=Path.GetFileNameWithoutExtension(target);
        if(executable.Equals("Update",StringComparison.OrdinalIgnoreCase))
            return arguments.Contains("--processStart",StringComparison.OrdinalIgnoreCase);
        return !MaintenanceExe.IsMatch(executable);
    }

    static bool Include(object shell,string file,string name)
    {
        object? link=null;
        try
        {
            // Read an existing shortcut only; never invoke its target or save changes.
            link=((dynamic)shell).CreateShortcut(file);
            string target=((dynamic)link).TargetPath;
            string args=((dynamic)link).Arguments;
            return IsUserApp(name,target,args);
        }
        catch(COMException) { return false; }
        finally { if(link!=null) Marshal.ReleaseComObject(link); }
    }

    internal static Entry[] Scan()
    {
        var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
        try { return ScanLinks(shell); }
        finally { Marshal.ReleaseComObject(shell); }
    }

    static Entry[] ScanLinks(object shell)
    {
        var files = new List<Entry>();
        var options = new EnumerationOptions { RecurseSubdirectories=true, IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.ReparsePoint | FileAttributes.Hidden };
        foreach(var folder in new[]{Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms})
        {
            try
            {
                var root = Environment.GetFolderPath(folder);
                if(!Directory.Exists(root)) continue;
                foreach(string file in Directory.EnumerateFiles(root,"*.lnk",options))
                {
                    if(Path.GetRelativePath(root,file).StartsWith(@"Startup\",StringComparison.OrdinalIgnoreCase)) continue;
                    string name=Path.GetFileNameWithoutExtension(file);
                    if(Include(shell,file,name)) files.Add(new(name,file));
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        }
        return files.DistinctBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
