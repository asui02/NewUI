using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Velopack;

namespace NewUI;

internal sealed class AlphaUpdates
{
    internal static readonly AlphaUpdates Shared=new();
    readonly AlphaSource source=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(12)};
    readonly string manualFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NewUI","manual-download");
    UpdateManager? manager;
    UpdateInfo? update;
    bool started,busy,ready;
    internal string Status {get;private set;}="Обновления ещё не проверялись.";
    internal string Notes {get;private set;}="";
    internal bool Auto=>!File.Exists(manualFile);
    internal bool Available {get;private set;}
    internal bool Busy=>busy;
    internal string Button=>busy ? "Подождите…" : ready ? "Обновить и выйти" :
        update!=null ? "Скачать обновление" : Available ? "Открыть GitHub Releases" : "Проверить обновления";
    internal event Action? Changed;

    internal void Start()
    {
        if(started) return;
        started=true;
        timer.Tick+=async (_,_)=>{
            timer.Interval=TimeSpan.FromHours(4);
            if(!busy && !ready) await Check();
        };
        timer.Start();
    }

    void Report(string message)
    {
        Status=message;
        Changed?.Invoke();
    }

    internal void SetAuto(bool value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(manualFile)!);
            if(value) File.Delete(manualFile);
            else File.WriteAllText(manualFile,"");
            Changed?.Invoke();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { Report("Не удалось сохранить настройку загрузки."); }
    }

    internal async Task Run(MainWindow view)
    {
        if(busy) return;
        if(update==null && !Available) { await Check(); return; }
        if(update==null) { view.OpenReleases(); return; }
        if(!ready) { await Download(); return; }
        busy=true;
        try
        {
            Report("Проверяем пакет перед установкой…");
            await VerifyDownloaded();
            var directory=Velopack.Locators.VelopackLocator.Current.AppContentDir;
            if(directory!=null && UpdateLock.Check(directory,view.Session?.GuardId) is string blocked)
            {
                busy=false;
                Report(blocked);
                return;
            }
            AlphaRecovery.Arm(update!.TargetFullRelease.Version.Patch);
            manager!.WaitExitThenApplyUpdates(update.TargetFullRelease,silent:false,restart:false);
            if(view.Session!=null) view.Session.Exit();
            else Application.Current.Shutdown();
        }
        catch(Exception)
        {
            ready=busy=false;
            Report("Не удалось применить обновление. Скачайте пакет повторно.");
        }
    }

    async Task Check()
    {
        busy=true;
        Available=false;
        update=null;
        Notes="";
        Report("Проверяем канал Alpha…");
        try
        {
            manager??=new UpdateManager(source,new UpdateOptions{ExplicitChannel="alpha",AllowVersionDowngrade=false});
            VelopackAsset? target;
            if(manager.IsInstalled)
            {
                var client=manager;
                update=await Task.Run(()=>client.CheckForUpdatesAsync());
                target=update?.TargetFullRelease;
            }
            else
            {
                var feed=await source.Fetch();
                target=feed.Assets.Where(a=>a.Type==VelopackAssetType.Full && a.Version.Patch>AlphaSource.Build)
                    .MaxBy(a=>a.Version.Patch);
            }
            Available=target!=null;
            Notes=target?.NotesMarkdown?.Trim()??"";
            if(target==null) Report($"Установлена последняя версия. Проверено в {DateTime.Now:HH:mm}.");
            else if(update==null) Report($"Доступна {AlphaSource.Display(target.Version.Patch)}. Для встроенной установки нужна сборка из Releases.");
            else Report($"Доступна {AlphaSource.Display(target.Version.Patch)} Alpha.");
        }
        catch(CryptographicException) { Report("Подпись обновления недействительна. Загрузка заблокирована."); }
        catch(Exception) { Report("Не удалось проверить обновления. Попробуйте позже."); }
        finally { busy=false; Changed?.Invoke(); }
        if(update!=null && Auto) await Download();
    }

    string PackagePath=>Path.Combine(Velopack.Locators.VelopackLocator.Current.PackagesDir!,update!.TargetFullRelease.FileName);

    async Task VerifyDownloaded()
    {
        var target=update!.TargetFullRelease;
        await using var file=File.OpenRead(PackagePath);
        if(file.Length!=target.Size || !Convert.ToHexString(await SHA256.HashDataAsync(file))
            .Equals(target.SHA256,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
    }

    async Task Download()
    {
        busy=true;
        Report("Подготовка загрузки…");
        try
        {
            IProgress<int> progress=new Progress<int>(p=>{ if(busy && !ready) Report($"Загрузка · {p}%"); });
            Report("Сохраняем текущую версию для отката…");
            await AlphaRecovery.Backup(manager!.CurrentVersion!.Patch);
            // Velopack may reuse a previously reconstructed archive with different ZIP metadata.
            if(File.Exists(PackagePath))
            {
                try { await VerifyDownloaded(); }
                catch(InvalidDataException) { File.Delete(PackagePath); }
            }
            await manager!.DownloadUpdatesAsync(update!,progress.Report);
            await VerifyDownloaded();
            ready=true;
            Report($"{AlphaSource.Display(update!.TargetFullRelease.Version.Patch)} готова. NewUI закроется и восстановит рабочий стол Windows. После установки запустите NewUI вручную.");
        }
        catch(InvalidDataException) { Report("Размер или контрольная сумма пакета не совпадает. Установка заблокирована."); }
        catch(CryptographicException) { Report("Подпись пакета для отката недействительна. Установка заблокирована."); }
        catch(UnauthorizedAccessException) { Report("Нет доступа к папке обновлений NewUI."); }
        catch(Exception) { Report("Не удалось скачать обновление или сохранить пакет для отката. Повторите попытку."); }
        finally { busy=false; Changed?.Invoke(); }
    }
}

public partial class MainWindow
{
    readonly AlphaUpdates updates=AlphaUpdates.Shared;
    void InitUpdates()
    {
        UpdateVersion.Text=$"NewUI {AlphaSource.Display(AlphaSource.Build)} · Alpha";
        Loaded+=(_,_)=>{
            updates.Changed+=RenderUpdates;
            RenderUpdates();
            if(Session!=null && !Environment.GetCommandLineArgs().Contains("--desktop-test")) updates.Start();
        };
        Closed+=(_,_)=>updates.Changed-=RenderUpdates;
    }
    void RenderUpdates()
    {
        UpdateStatus.Text=updates.Status;
        UpdateNotes.Text=updates.Notes;
        UpdateNotesBox.Visibility=updates.Notes.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateAction.Content=updates.Button;
        UpdateAction.IsEnabled=!updates.Busy;
        AutoDownload.IsChecked=updates.Auto;
        UpdateDot.Visibility=updates.Available ? Visibility.Visible : Visibility.Collapsed;
        UpdateSettings.Content=updates.Available ? "Обновления · Доступна версия  ›" : $"Обновления · {AlphaSource.Display(AlphaSource.Build)} Alpha  ›";
    }
    void ShowUpdates(object sender,RoutedEventArgs e)
    {
        SettingsHome.Visibility=Visibility.Collapsed;
        UpdatePage.Visibility=Visibility.Visible;
        RenderUpdates();
    }
    internal void OpenReleases()=>Launch(AlphaSource.Releases);
    async void UpdateClick(object sender,RoutedEventArgs e)=>await updates.Run(this);
    void AutoClick(object sender,RoutedEventArgs e)=>updates.SetAuto(AutoDownload.IsChecked==true);
}
