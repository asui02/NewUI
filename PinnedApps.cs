using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace NewUI;

internal sealed record PinnedApp(string Id,string Name,byte[]? Image)
{
    [JsonIgnore] internal BitmapSource? Icon {get;private set;}

    internal static bool Supported(string id)=>id.StartsWith("app:",StringComparison.Ordinal)
        ? id.Length>4 && id.IndexOfAny(['"','\\','/',' '])<0
        : Path.IsPathFullyQualified(id) && id.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);

    internal static PinnedApp From(TaskWindow task)
    {
        var id=task.AppId;
        var name=id.StartsWith("app:") ? id[4..].Split('!')[0].Split('_')[0] : Path.GetFileNameWithoutExtension(id);
        var icon=task.Icon??AppIcons.Read(id);
        using var output=new MemoryStream();
        if(icon!=null)
        {
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(icon));
            png.Save(output);
        }
        return new(id,name,icon==null ? null : output.ToArray()){Icon=icon};
    }

    internal void LoadIcon()
    {
        if(Image==null) return;
        using var stream=new MemoryStream(Image);
        Icon=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Icon.Freeze();
    }
}

internal static class PinnedApps
{
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NewUI",Environment.GetCommandLineArgs().Contains("--desktop-test") ? $"pins.{Environment.ProcessId}.test" : "pins.json");
    internal static IReadOnlyList<PinnedApp> Items {get;private set;}=Load();

    static IReadOnlyList<PinnedApp> Load()
    {
        if(!File.Exists(FileName)) return [];
        try
        {
            var saved=JsonSerializer.Deserialize<PinnedApp[]>(File.ReadAllText(FileName))??[];
            var pins=saved.Where(p=>p?.Id is {Length:>0} && PinnedApp.Supported(p.Id))
                .DistinctBy(p=>p.Id,StringComparer.OrdinalIgnoreCase).ToArray();
            foreach(var pin in pins)
                try { pin.LoadIcon(); }
                catch(Exception e) when(e is IOException or NotSupportedException or FormatException or ArgumentException) { }
            return pins;
        }
        catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    internal static void Change(string id,TaskWindow? add)
    {
        var list=Items.Where(p=>!string.Equals(id,p.Id,StringComparison.OrdinalIgnoreCase)).ToList();
        if(add!=null) list.Add(PinnedApp.From(add));
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(list));
        File.Move(FileName+".tmp",FileName,true);
        Items=Load();
    }
}
