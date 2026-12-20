using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace NewUI;

internal static class AppIcons
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct ShellInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string Type;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern nint SHGetFileInfoW(string path,uint attributes,out ShellInfo info,uint size,uint flags);
    [DllImport("comctl32.dll")] static extern nint ImageList_GetIcon(nint list,int index,uint style);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);

    public static BitmapSource? Read(string path)
    {
        const uint SHGFI_SYSICONINDEX=0x4000;
        var list=SHGetFileInfoW(path,0,out var info,(uint)Marshal.SizeOf<ShellInfo>(),SHGFI_SYSICONINDEX);
        if(list==0) return null;
        var icon=ImageList_GetIcon(list,info.Index,1);
        if(icon==0) return null;
        try
        {
            var source=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch(Exception ex) when(ex is ArgumentException or COMException or InvalidOperationException)
        {
            return null;
        }
        finally { DestroyIcon(icon); }
    }
}
