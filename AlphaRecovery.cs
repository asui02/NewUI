using System.IO;
using System.Security.Cryptography;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace NewUI;

// Keep one signed, known-good full package outside Velopack's package cleanup.
internal static class AlphaRecovery
{
    static string Folder(IVelopackLocator locator)=>Path.Combine(locator.PackagesDir!,"NewUIRecovery");
    static bool Matches(string path,VelopackAsset asset)
    {
        if(!File.Exists(path)) return false;
        using var file=File.OpenRead(path);
        return file.Length==asset.Size && Convert.ToHexString(SHA256.HashData(file))
            .Equals(asset.SHA256,StringComparison.OrdinalIgnoreCase);
    }

    internal static Task Backup(int build)=>Task.Run(async ()=>{
        var locator=VelopackLocator.Current;
        var folder=Folder(locator);
        Directory.CreateDirectory(folder);
        var index=await AlphaSource.Index(build);
        var asset=AlphaSource.Verify(index[0],index[1],build).Assets.Single(a=>a.Type==VelopackAssetType.Full && a.Version.Patch==build);
        var local=Path.Combine(locator.PackagesDir!,asset.FileName);
        var backup=Path.Combine(folder,"previous.pkg");
        if(!Matches(backup,asset))
        {
            if(Matches(local,asset)) File.Copy(local,backup,true);
            else
            {
                var source=new SimpleWebSource(AlphaSource.BaseUrl(build));
                await source.DownloadReleaseEntry(locator.Log,asset,backup+".tmp",_=>{},CancellationToken.None);
                File.Move(backup+".tmp",backup,true);
            }
            if(!Matches(backup,asset)) throw new InvalidDataException();
        }
        File.WriteAllBytes(Path.Combine(folder,"index.json"),index[0]);
        File.WriteAllBytes(Path.Combine(folder,"index.sig"),index[1]);
    });

    internal static void Arm(int target)=>File.WriteAllText(Path.Combine(Folder(VelopackLocator.Current),"pending"),target.ToString());

    // Called by the existing shell guard, only during a user-initiated session.
    internal static void Finish(bool crashed)
    {
        try
        {
            var locator=VelopackLocator.CreateDefaultForPlatform();
            if(locator.CurrentlyInstalledVersion==null || locator.PackagesDir==null) return;
            var folder=Folder(locator);
            var marker=Path.Combine(folder,"pending");
            if(!File.Exists(marker) || File.ReadAllText(marker)!=locator.CurrentlyInstalledVersion.Patch.ToString()) return;
            if(crashed)
            {
                var feed=AlphaSource.Verify(File.ReadAllBytes(Path.Combine(folder,"index.json")),File.ReadAllBytes(Path.Combine(folder,"index.sig")));
                var old=feed.Assets.Where(a=>a.Type==VelopackAssetType.Full).MaxBy(a=>a.Version.Patch)!;
                if(old.Version.Patch>=locator.CurrentlyInstalledVersion.Patch) return;
                var package=Path.Combine(locator.PackagesDir,old.FileName);
                File.Copy(Path.Combine(folder,"previous.pkg"),package,true);
                if(!Matches(package,old)) { File.Delete(package); return; }
                var manager=new UpdateManager(new AlphaSource(),new UpdateOptions{ExplicitChannel="alpha",AllowVersionDowngrade=true},locator);
                manager.WaitExitThenApplyUpdates(old,silent:false,restart:false);
            }
            File.Delete(marker);
        }
        catch(Exception) { /* Recovery must never interfere with restoring Explorer. */ }
    }
}
