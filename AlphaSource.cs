using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace NewUI;

// Verify the exact bytes before Velopack sees any file names or checksums.
internal sealed class AlphaSource : IUpdateSource
{
    const string PublicKey="MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEzPqWpFfTp57YJ8RygA8ctJ5YKhtXoAWoba9/+g1GpWkE7eILUlThxIaHkfU6g4gTxoNdPXUb7dWZO2sV7kumEg==";
    const string Api="https://api.github.com/repos/asui02/NewUI/releases?per_page=30";
    internal const string Releases="https://github.com/asui02/NewUI/releases";
    internal static readonly int Build=typeof(AlphaSource).Assembly.GetName().Version!.Build;
    internal static string Display(int build)=>$"v0.{build:D3}";
    internal static string BaseUrl(int build)=>$"{Releases}/download/{Display(build)}/";
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=4*1024*1024};
    static AlphaSource()=>Http.DefaultRequestHeaders.UserAgent.ParseAdd("NewUI-Alpha/"+Build);
    SimpleWebSource? download;

    internal static VelopackAssetFeed Verify(byte[] data,byte[] signature,int? build=null)
    {
        using var key=ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey),out _);
        if(!key.VerifyData(data,signature,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException("Invalid Alpha feed signature");
        var feed=VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(data));
        if(feed?.Assets is not {Length:>0}) throw new InvalidDataException();
        foreach(var asset in feed.Assets)
        {
            if(asset.PackageId!="NewUI.Alpha" || !Regex.IsMatch(asset.Version.ToString(),@"^0\.0\.\d+-alpha$") ||
               !Regex.IsMatch(asset.FileName,@"^NewUI\.Alpha-[a-zA-Z0-9.-]+\.nupkg$") ||
               !Regex.IsMatch(asset.SHA256??"", "^[A-Fa-f0-9]{64}$") || asset.Size<=0)
                throw new InvalidDataException();
        }
        var latest=feed.Assets.Where(a=>a.Type==VelopackAssetType.Full).Max(a=>a.Version.Patch);
        if(build!=null && latest!=build) throw new InvalidDataException();
        return feed;
    }

    internal static int VerifyFile(string path,bool previous=false)
    {
        try
        {
            var feed=Verify(File.ReadAllBytes(path),File.ReadAllBytes(path+".sig"),previous ? null : Build);
            if(previous && feed.Assets.Max(a=>a.Version.Patch)>=Build) return 3;
            foreach(var asset in feed.Assets.Where(a=>!previous || a.Type==VelopackAssetType.Full))
            {
                using var file=File.OpenRead(Path.Combine(Path.GetDirectoryName(path)!,asset.FileName));
                if(file.Length!=asset.Size || !Convert.ToHexString(SHA256.HashData(file)).Equals(asset.SHA256,StringComparison.OrdinalIgnoreCase))
                    return 2;
            }
            return 0;
        }
        catch(Exception) { return 1; }
    }

    internal async Task<VelopackAssetFeed> Fetch()
    {
        using var json=JsonDocument.Parse(await Http.GetByteArrayAsync(Api).ConfigureAwait(false));
        var latest=json.RootElement.EnumerateArray()
            .Where(r=>!r.GetProperty("draft").GetBoolean() && r.GetProperty("prerelease").GetBoolean())
            .Select(r=>r.GetProperty("tag_name").GetString()??"")
            .Where(t=>Regex.IsMatch(t,@"^v0\.\d{3,8}$"))
            .Select(t=>int.Parse(t[3..])).DefaultIfEmpty().Max();
        if(latest==0) throw new InvalidDataException("No Alpha releases");
        var files=await Index(latest).ConfigureAwait(false);
        var feed=Verify(files[0],files[1],latest);
        // Delta reconstruction may change ZIP metadata. Download the exact archive
        // whose SHA-256 is covered by the signed manifest.
        feed.Assets=feed.Assets.Where(a=>a.Type==VelopackAssetType.Full).ToArray();
        download=new SimpleWebSource(BaseUrl(latest));
        return feed;
    }

    internal static Task<byte[][]> Index(int build)=>Task.WhenAll(
        Http.GetByteArrayAsync(BaseUrl(build)+"releases.alpha.json"),
        Http.GetByteArrayAsync(BaseUrl(build)+"releases.alpha.json.sig"));

    public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger,string? appId,string channel,Guid? stagingId,VelopackAsset? latestLocalRelease)
        =>channel=="alpha" ? Fetch() : throw new InvalidOperationException();
    public Task DownloadReleaseEntry(IVelopackLogger logger,VelopackAsset releaseEntry,string localFile,Action<int> progress,CancellationToken cancelToken)
        =>(download??throw new InvalidOperationException()).DownloadReleaseEntry(logger,releaseEntry,localFile,progress,cancelToken);
}
