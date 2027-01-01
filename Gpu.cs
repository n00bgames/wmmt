using System.Runtime.InteropServices;
using System.Text;

namespace WMMT;

internal record Gpu(string Name, string? Adapter, double? Used, double? Free, double? Capacity,
    double? Shared, double? Busy, double? MemoryBusy, double? ThreeD, double? Compute,
    double? Copy, double? Encode, double? Decode, double? Power, double? Temp, double? Clock,
    double? MemoryClock, double? Fan, Dictionary<string,double> Engines);

internal class GpuReader : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Mem { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)]
    struct Util { public uint Gpu, Memory; }
    const string Lib="nvml.dll";
    [DllImport(Lib)] static extern int nvmlInit_v2();
    [DllImport(Lib)] static extern int nvmlShutdown();
    [DllImport(Lib)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport(Lib)] static extern int nvmlDeviceGetName(nint device, StringBuilder name, uint length);
    [DllImport(Lib)] static extern int nvmlDeviceGetLuid(nint device, out ulong luid, out uint mask);
    [DllImport(Lib)] static extern int nvmlDeviceGetMemoryInfo(nint device, out Mem mem);
    [DllImport(Lib)] static extern int nvmlDeviceGetUtilizationRates(nint device, out Util rates);
    [DllImport(Lib)] static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint temp);
    [DllImport(Lib)] static extern int nvmlDeviceGetPowerUsage(nint device, out uint mw);
    [DllImport(Lib)] static extern int nvmlDeviceGetClockInfo(nint device, uint type, out uint mhz);
    [DllImport(Lib)] static extern int nvmlDeviceGetFanSpeed(nint device, out uint percent);
    [DllImport(Lib)] static extern int nvmlDeviceGetEncoderUtilization(nint device, out uint percent, out uint us);
    [DllImport(Lib)] static extern int nvmlDeviceGetDecoderUtilization(nint device, out uint percent, out uint us);

    bool loaded;
    nint device;
    string name="Windows GPU counters";
    string? luid;
    public GpuReader()
    {
        try
        {
            if(!(loaded=nvmlInit_v2()==0) || nvmlDeviceGetHandleByIndex_v2(0,out device)!=0) return;
            var n=new StringBuilder(128);
            if(nvmlDeviceGetName(device,n,128)==0) name=n.ToString();
            if(nvmlDeviceGetLuid(device,out ulong id,out _)==0)
                luid=$"luid_0x{id>>32:x8}_0x{(uint)id:x8}_phys_0";
        }
        catch (Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    public Dictionary<int,double> Local=new(), Shared=new(), Usage=new(), Dedicated=new(), Commit=new();
    public Gpu Sample(Counters? c)
    {
        var adapters=c?.ArrayFor("dedicated")??new();
        var adapter=luid ?? adapters.OrderByDescending(x=>x.Value).FirstOrDefault().Key;
        double? used=null,free=null,total=null,busy=null,memoryBusy=null,watts=null,temp=null,clock=null,mclock=null,fan=null,enc=null,dec=null;
        if(device!=0)
        {
            try
            {
                if(nvmlDeviceGetMemoryInfo(device,out var m)==0)
                    (used,free,total)=(m.Used,m.Free,m.Total);
                if(nvmlDeviceGetUtilizationRates(device,out var u)==0) (busy,memoryBusy)=(u.Gpu,u.Memory);
                if(nvmlDeviceGetTemperature(device,0,out var t)==0) temp=t;
                if(nvmlDeviceGetPowerUsage(device,out var p)==0) watts=p/1000.0;
                if(nvmlDeviceGetClockInfo(device,0,out var g)==0) clock=g;
                if(nvmlDeviceGetClockInfo(device,2,out var mc)==0) mclock=mc;
                if(nvmlDeviceGetFanSpeed(device,out var f)==0) fan=f;
                if(nvmlDeviceGetEncoderUtilization(device,out var e,out _)==0) enc=e;
                if(nvmlDeviceGetDecoderUtilization(device,out var d,out _)==0) dec=d;
            }
            catch(EntryPointNotFoundException) { }
        }
        double? shared=null;
        if(adapter!=null && adapters.TryGetValue(adapter,out var bytes)) used??=bytes;
        if(adapter!=null && c?.ArrayFor("shared").TryGetValue(adapter,out var sh)==true) shared=sh;
        Local.Clear(); Shared.Clear(); Usage.Clear(); Dedicated.Clear(); Commit.Clear();
        var engines=new Dictionary<string,double>();
        void Read(string key,Dictionary<int,double> dest)
        {
            if(adapter==null || c==null) return;
            foreach(var (instance,value) in c.ArrayFor(key))
            {
                int pos=instance.IndexOf("_luid_",StringComparison.Ordinal);
                if(pos<5 || !instance.AsSpan(pos+1).StartsWith(adapter) ||
                    !int.TryParse(instance.AsSpan(4,pos-4),out int pid)) continue;
                if(key!="engines") { dest[pid]=value; continue; }
                var engine=instance[(pos+1+adapter.Length)..];
                engines[engine]=Math.Min(100,engines.GetValueOrDefault(engine)+value);
                dest[pid]=Math.Max(dest.GetValueOrDefault(pid),Math.Min(100,value));
            }
        }
        Read("engines",Usage); Read("local",Local); Read("nonlocal",Shared);
        Read("processDedicated",Dedicated); Read("processCommit",Commit);
        double? Peak(params string[] types)=>engines.Where(x=>types.Any(t=>x.Key.Contains("_engtype_"+t)))
            .Select(x=>(double?)x.Value).Max();
        return new(name,adapter,used,free,total,shared,busy??engines.Values.Cast<double?>().Max(),memoryBusy,
            Peak("3d"),Peak("compute","cuda"),Peak("copy"),Peak("videoencode")??enc,Peak("videodecode")??dec,
            watts,temp,clock,mclock,fan,engines);
    }
    public void Dispose() { if(loaded) nvmlShutdown(); }
}
