using System.Runtime.InteropServices;

namespace NewUI;

// A single PDH query collects all counters once per sample. English names
// keep counter lookup independent of the installed Windows display language.
internal sealed class Metrics : IDisposable
{
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(nint source, nuint user, out nint query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern uint PdhAddEnglishCounterW(nint query, string path, nuint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out Value result);
    [DllImport("pdh.dll", ExactSpelling=true)] static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bytes, out uint count, nint buffer);
    [StructLayout(LayoutKind.Sequential)] struct Item { public nint Name; public Value Value; }
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Status; public double Number; }
    [StructLayout(LayoutKind.Sequential, Size=64)] struct Memory { public uint Length, Load; }
    readonly nint query, cpu, idle, gpu;
    public Metrics()
    {
        if(PdhOpenQueryW(0,0,out query)!=0) return;
        PdhAddEnglishCounterW(query,@"\Processor(_Total)\% Processor Time",0,out cpu);
        PdhAddEnglishCounterW(query,@"\PhysicalDisk(_Total)\% Idle Time",0,out idle);
        PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out gpu);
        PdhCollectQueryData(query);
    }
    static double? Read(nint counter) =>
        counter!=0 && PdhGetFormattedCounterValue(counter,0x200,0,out var result)==0 && result.Status<=1
            ? Math.Clamp(result.Number,0,100) : null;
    // Sum processes sharing the same adapter and engine, then show the busiest engine.
    double? ReadGpu()
    {
        uint bytes=0;
        const uint MoreData=0x800007D2;
        if(gpu==0 || PdhGetFormattedCounterArrayW(gpu,0x200,ref bytes,out _,0)!=MoreData
            || bytes==0 || bytes>16*1024*1024) return null;
        var buffer=Marshal.AllocHGlobal((int)bytes);
        try
        {
            if(PdhGetFormattedCounterArrayW(gpu,0x200,ref bytes,out var count,buffer)!=0) return null;
            var totals=new Dictionary<string,double>();
            for(int i=0;i<count;i++)
            {
                var item=Marshal.PtrToStructure<Item>(buffer+i*Marshal.SizeOf<Item>());
                if(item.Value.Status>1 || item.Name==0) continue;
                string name=Marshal.PtrToStringUni(item.Name)!;
                int begin=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                int end=name.IndexOf("_engtype_",StringComparison.OrdinalIgnoreCase);
                if(begin<0 || end<=begin) continue;
                string key=name[begin..end];
                totals[key]=totals.GetValueOrDefault(key)+item.Value.Number;
            }
            return totals.Count==0 ? null : Math.Clamp(totals.Values.Max(),0,100);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    public double?[] Sample()
    {
        Memory m = new(){Length=64};
        double? ram = GlobalMemoryStatusEx(ref m) ? m.Load : null;
        bool ok = query!=0 && PdhCollectQueryData(query)==0;
        return [ok ? Read(cpu) : null, ok ? ReadGpu() : null, ram, ok ? 100-Read(idle) : null];
    }
    public void Dispose() { if(query!=0) PdhCloseQuery(query); }
}
