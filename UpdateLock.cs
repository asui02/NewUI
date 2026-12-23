using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NewUI;

internal static class UpdateLock
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,nint security,uint mode,uint flags,nint template);
    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationFile(SafeFileHandle file,out IoStatus status,byte[] buffer,int length,int info);
    [StructLayout(LayoutKind.Sequential)]
    struct IoStatus { public nint Status,Information; }

    internal static string? Check(string folder,int? guard)
    {
        // Ask for DELETE access without renaming or modifying the directory.
        const uint directory=0x02000000,shareAll=7,openExisting=3;
        using var probe=CreateFile(folder,0x10000,shareAll,0,openExisting,directory,0);
        if(!probe.IsInvalid || Marshal.GetLastWin32Error()!=32) return null;

        // The shell and guard exit before Velopack renames current. Only report
        // other processes with handles to this directory; never terminate them.
        using var handle=CreateFile(folder,0x80,shareAll,0,openExisting,directory,0);
        var buffer=new byte[65536];
        const int fileProcessIdsUsingFileInformation=47;
        if(handle.IsInvalid || NtQueryInformationFile(handle,out _,buffer,buffer.Length,fileProcessIdsUsingFileInformation)!=0)
            return null;
        var names=new HashSet<string>();
        int count=Math.Min(BitConverter.ToInt32(buffer),buffer.Length/IntPtr.Size-1);
        for(int i=1;i<=count;i++)
        {
            int pid=BitConverter.ToInt32(buffer,i*IntPtr.Size);
            if(pid<=0 || pid==Environment.ProcessId || pid==guard) continue;
            try
            {
                using var process=Process.GetProcessById(pid);
                names.Add(process.ProcessName);
            }
            catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return names.Count==0 ? null : $"Папка NewUI занята. Закройте {string.Join(", ",names)} и повторите установку. Скачивать пакет заново не нужно.";
    }
}
