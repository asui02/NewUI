using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NewUI;

internal static class SystemWallpaper
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds
    {
        public int Left,Top,Right,Bottom;
        public Rect Area=>new(Left,Top,Right-Left,Bottom-Top);
    }
    [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper(nint id,nint path);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id,[MarshalAs(UnmanagedType.LPWStr)] out string path);
        void GetMonitorDevicePathAt(uint index,[MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string id,out Bounds bounds);
        void SetBackgroundColor(uint color);
        void GetBackgroundColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
    }
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window,out Bounds rect);
    internal record Surface(Color Background,ImageBrush? Image);

    internal static Surface Read(nint window)
    {
        var type=Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"),true)!;
        var desktop=(IDesktopWallpaper)Activator.CreateInstance(type)!;
        string? path=null;
        var screen=Rect.Empty;
        var virtualArea=Rect.Empty;
        Color background;
        int mode;
        try
        {
            desktop.GetBackgroundColor(out uint rgb);
            background=Color.FromRgb((byte)rgb,(byte)(rgb>>8),(byte)(rgb>>16));
            desktop.GetPosition(out mode);
            desktop.GetMonitorDevicePathCount(out uint count);
            GetWindowRect(window,out var windowBounds);
            double best=-1;
            for(uint i=0;i<count;i++)
            {
                desktop.GetMonitorDevicePathAt(i,out var id);
                try
                {
                    desktop.GetMonitorRECT(id,out var bounds);
                    var area=bounds.Area;
                    if(area.Width<=0 || area.Height<=0) continue;
                    virtualArea.Union(area);
                    var overlap=Rect.Intersect(windowBounds.Area,area);
                    double size=overlap.IsEmpty ? 0 : overlap.Width*overlap.Height;
                    if(size<=best) continue;
                    desktop.GetWallpaper(id,out path);
                    screen=area;
                    best=size;
                }
                catch(COMException) { /* Disconnected display. */ }
            }
        }
        finally { Marshal.ReleaseComObject(desktop); }
        if(screen.IsEmpty || string.IsNullOrEmpty(path)) return new(background,null);
        if(!File.Exists(path))
            path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes\TranscodedWallpaper");
        if(!File.Exists(path)) return new(background,null);
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        int decodeWidth=0;
        if(mode>=2)
        {
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            var destination=mode==5 ? virtualArea : screen;
            double sx=destination.Width/frame.PixelWidth,sy=destination.Height/frame.PixelHeight;
            double scale=mode==3 ? Math.Min(sx,sy) : Math.Max(sx,sy);
            if(scale<1) decodeWidth=(int)Math.Ceiling(frame.PixelWidth*scale);
            stream.Position=0;
        }
        var image=new BitmapImage();
        image.BeginInit();
        image.DecodePixelWidth=decodeWidth;
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=stream;
        image.EndInit();
        image.Freeze();
        var brush=new ImageBrush(image) { Stretch=mode switch {
            3=>Stretch.Uniform,4 or 5=>Stretch.UniformToFill,_=>Stretch.Fill }};
        if(mode is 0 or 1)
        {
            double w=image.PixelWidth/screen.Width,h=image.PixelHeight/screen.Height;
            brush.Viewport=mode==0 ? new Rect((1-w)/2,(1-h)/2,w,h) : new Rect(0,0,w,h);
            if(mode==1) brush.TileMode=TileMode.Tile;
        }
        if(mode==5)
            brush.Viewport=new Rect((virtualArea.Left-screen.Left)/screen.Width,(virtualArea.Top-screen.Top)/screen.Height,
                virtualArea.Width/screen.Width,virtualArea.Height/screen.Height);
        brush.Freeze();
        return new(background,brush);
    }
}

public partial class MainWindow
{
    int wallpaperVersion;
    internal async void RefreshWallpaper()
    {
        int version=++wallpaperVersion;
        var handle=new WindowInteropHelper(this).Handle;
        if(handle==0) return;
        try
        {
            await Task.Delay(150);
            if(version!=wallpaperVersion || !IsVisible) return;
            var surface=await Task.Run(()=>SystemWallpaper.Read(handle));
            if(version!=wallpaperVersion || !IsVisible) return;
            DesktopBackground.Background=new SolidColorBrush(surface.Background);
            Wallpaper.Background=surface.Image;
            if(Environment.GetCommandLineArgs().Contains("--desktop-test"))
                System.Windows.Automation.AutomationProperties.SetItemStatus(this,
                    surface.Image==null ? "Solid" : $"Wallpaper {surface.Image.ImageSource.Width} x {surface.Image.ImageSource.Height}, {surface.Image.Stretch}");
            StatusBar.Foreground=Brushes.White;
            StatusBar.Background=new SolidColorBrush(Color.FromArgb(110,0,0,0));
        }
        catch(Exception ex) when(ex is COMException or IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            Message.Text="Не удалось загрузить системные обои.";
            Error.Visibility=Visibility.Visible;
        }
    }
}
