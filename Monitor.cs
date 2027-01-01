using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.Win32;

[assembly:System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
namespace WMMT;

internal record PageFile(string Path,long Bytes,long Used,long Peak);
internal record Row(string Name,int Id,long Start,int Session,long Resident,long Private,int Handles,int Threads,
    double? Cores,double? Read,double? Write,double? Other,double? Gpu,double? Local,double? Shared,
    uint Class,string State,long Quiet,long Growth,int HandleGrowth,double? Dedicated,double? GpuCommit,bool Flag,
    double? DownMbps,double? UpMbps)
{
    public double? Cpu=>Cores*100/Environment.ProcessorCount;
    public string Priority=>Class==0 ? "—" : ((ProcessPriorityClass)Class).ToString();
    public double RamMiB=>Resident/1048576d;
    public double PrivateMiB=>Private/1048576d;
    public double? VramMiB=>Local/1048576;
    public double? SharedMiB=>Shared/1048576;
    public double? DedicatedMiB=>Dedicated/1048576;
    public double? GpuCommitMiB=>GpuCommit/1048576;
    public int? ParentId {get;init;}
    public string? ParentName {get;init;}
    public int ChildCount {get;init;}
    [JsonIgnore] public int GroupSize {get;init;}
    [JsonIgnore] public bool Expanded {get;init;}
    [JsonIgnore] public bool Nested {get;init;}
    [JsonIgnore] public bool Group=>GroupSize>1;
    [JsonIgnore] public int? Pid=>Group?null:Id;
    [JsonIgnore] public int? SessionNumber=>Group?null:Session;
    [JsonIgnore] public int? Children=>Group?null:ChildCount;
    [JsonIgnore] public string Parent=>ParentId==null?"—":$"{ParentName??"Unavailable"}  ·  {ParentId}";
    [JsonIgnore] public string Label=>(Group?(Expanded?"▾  ":"▸  "):Nested?"       ":"")+
        (Flag?"!  ":"")+Name+(Group?$"  ({GroupSize})":"");
    [JsonIgnore] public string Hint=>Group?$"{Name}.exe  ·  {GroupSize} processes. Click to expand or collapse.":
        $"{Name}  ·  PID {Id}\nParent   {Parent}\nChildren   {ChildCount}";
    public double? ReadMiB=>Read/1048576;
    public double? WriteMiB=>Write/1048576;
    public double GrowthMiB=>Growth/1048576d;
    public string Since=>Start==0?"—":DateTime.FromFileTime(Start).ToString("MMM d HH:mm");
    public bool Candidate=>State=="Minimized" && Quiet>=60 && Resident>=64*1048576 && Controls.Allowed(this);
    public string Activity=>Candidate?"Quiet 60s+":State;
}
internal record Frame(DateTimeOffset Time,long Total,long Available,long Commit,long Limit,long Peak,
    long Paged,long Nonpaged,int Handles,int Threads,double? Standby,List<PageFile>? Files,string Policy,
    double? Cpu,double? Dpc,double? DiskMs,double? PagesIn,double? PagesOut,string Foreground,double? ProbeMs,
    Gpu Gpu,List<Row> Rows,NetworkSample Network)
{
    public double? FileUsed=>Files?.Sum(x=>(double)x.Used);
    public double? FileSize=>Files?.Sum(x=>(double)x.Bytes);
}
internal class Sampler : IDisposable
{
    record Raw(long Start,long Ticks,Native.Io? Io,long Quiet,long BasePrivate,int BaseHandles);
    Dictionary<int,Raw> prior=new();
    readonly Counters c=new();
    readonly GpuReader gpu=new();
    readonly NetworkMeter network=new();
    long last;
    static string Policy()
    {
        try
        {
            var data=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
                "PagingFiles",null) as string[];
            if(data?.Length>0) return string.Join("  •  ",data.Select(x=>x.EndsWith(" 0 0")?"System managed":x+" MiB (initial / max)"));
        }
        catch(Exception) { }
        return "Policy unavailable";
    }

    public Frame Sample()
    {
        var m=Native.Memory();
        var now=Environment.TickCount64;
        double seconds=(now-last)/1000d;
        var net=network.Read(now,seconds,out var traffic);
        var active=Native.GetForegroundWindow();
        var fg=Native.Pid(active);
        var probe=Native.Probe(active);
        var windows=Native.Windows();
        var valid=c.Collect();
        double? Rate(string key)=>valid && last!=0 ? c.Read(key):null;
        var card=gpu.Sample(valid?c:null);
        var next=new Dictionary<int,Raw>();
        var rows=new List<Row>();
        var parents=ProcessList.Parents();
        foreach(var p in Process.GetProcesses())
        using(p)
        {
            try
            {
                var id=p.Id;
                if(id==0) continue;
                using var h=Native.OpenProcess(0x1000,false,id);
                long start=0, ticks=0;
                Native.Io? io=null;
                uint priority=0;
                if(!h.IsInvalid && Native.GetProcessTimes(h,out start,out _,out long kernel,out long user))
                {
                    ticks=kernel+user;
                    priority=Native.GetPriorityClass(h);
                    if(Native.GetProcessIoCounters(h,out var data)) io=data;
                }
                var state=fg==id?"Active":windows.TryGetValue(id,out bool min)?min?"Minimized":"Open":"Background";
                double? cpu=null,read=null,write=null,other=null;
                long quiet=now,basePrivate=p.PrivateMemorySize64;
                int baseHandles=p.HandleCount;
                if(start!=0 && prior.TryGetValue(id,out var old) && old.Start==start)
                {
                    basePrivate=old.BasePrivate;
                    baseHandles=old.BaseHandles;
                    if(seconds is >0 and <15)
                    {
                        cpu=Math.Max(0,(ticks-old.Ticks)/10_000_000d/seconds);
                        if(io is {} i && old.Io is {} prev)
                        {
                            read=Math.Max(0,((double)i.ReadBytes-prev.ReadBytes)/seconds);
                            write=Math.Max(0,((double)i.WriteBytes-prev.WriteBytes)/seconds);
                            other=Math.Max(0,((double)i.Other-prev.Other)/seconds);
                        }
                        if(state=="Minimized" && cpu<0.01 && read+write<65536 && other<100 &&
                            gpu.Usage.GetValueOrDefault(id)<1)
                            quiet=old.Quiet;
                    }
                }
                next[id]=new(start,ticks,io,quiet,basePrivate,baseHandles);
                double? Get(Dictionary<int,double> dict)=>dict.TryGetValue(id,out var v)?v:null;
                var local=Get(gpu.Local);
                var dedicated=Get(gpu.Dedicated);
                var bytes=traffic.GetValueOrDefault(id);
                bool measured=network.Available && last!=0 && seconds is >0 and <30 &&
                    (!prior.TryGetValue(id,out var past) || past.Start==start);
                rows.Add(new(p.ProcessName,id,start,p.SessionId,p.WorkingSet64,p.PrivateMemorySize64,p.HandleCount,p.Threads.Count,
                    cpu,read,write,other,Get(gpu.Usage),local,Get(gpu.Shared),priority,state,(now-quiet)/1000,
                    p.PrivateMemorySize64-basePrivate,p.HandleCount-baseHandles,dedicated,Get(gpu.Commit),
                    dedicated>card.Capacity || local>card.Capacity,
                    measured?bytes.Down*8d/network.Seconds/1e6:null,measured?bytes.Up*8d/network.Seconds/1e6:null));
            }
            catch(Exception e) when(e is Win32Exception or InvalidOperationException or NotSupportedException) { }
        }
        ProcessList.Link(rows,parents);
        prior=next;
        long s=m.PageSize;
        var result=new Frame(DateTimeOffset.Now,m.Total*s,m.Available*s,m.Commit*s,m.Limit*s,m.Peak*s,
            m.Paged*s,m.Nonpaged*s,m.Handles,m.Threads,valid?c.Read("standby")+c.Read("core")+c.Read("reserve"):null,
            Native.Files(),Policy(),Rate("cpu"),Rate("dpc"),Rate("disk")*1000,Rate("in"),Rate("out"),
            rows.FirstOrDefault(x=>x.Id==fg)?.Name??"—",probe,card,rows,net);
        last=now;
        return result;
    }
    public void Dispose(){ network.Dispose();c.Dispose();gpu.Dispose(); }
}

internal static class Controls
{
    static readonly int session=Process.GetCurrentProcess().SessionId;
    static readonly HashSet<string> excluded=new(StringComparer.OrdinalIgnoreCase) {
        "explorer","dwm","wininit","csrss","winlogon","svchost","lsass","services","fontdrvhost","ctfmon",
        "sihost","taskhostw","audiodg","RuntimeBroker","SearchHost","ShellExperienceHost","StartMenuExperienceHost",
        "TextInputHost","ApplicationFrameHost","SecurityHealthSystray","conhost","WMMT","System","Registry"
    };
    public static bool Allowed(Row r)=>r.Start!=0 && r.Session==session && session>0 && r.Id!=Environment.ProcessId
        && r.Id>4 && !excluded.Contains(r.Name);
    public static string Apply(Row row,bool trim)
    {
        if(!Allowed(row) || (trim && !row.Candidate)) throw new InvalidOperationException("Select a qualifying personal app.");
        using var h=Native.OpenProcess(trim?0x1100u:0x1200u,false,row.Id);
        if(h.IsInvalid || !Native.GetProcessTimes(h,out var created,out _,out _,out _) || created!=row.Start ||
           !Native.OwnProcess(h) || !Native.IsProcessCritical(h,out var critical) || critical ||
           Native.Pid(Native.GetForegroundWindow())==row.Id)
            throw new InvalidOperationException("Process changed, is protected, or is in use.");
        using var process=Process.GetProcessById(row.Id);
        var path=process.MainModule?.FileName;
        if(path==null || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Windows components are excluded.");
        if(trim)
        {
            if(!Native.Windows().GetValueOrDefault(row.Id)) throw new InvalidOperationException("The app must remain minimized.");
            long before=process.WorkingSet64;
            if(!Native.EmptyWorkingSet(h)) throw new Win32Exception();
            process.Refresh();
            return $"{row.Name} resident memory   {before/1048576:N0} → {process.WorkingSet64/1048576:N0} MiB. Commit is unchanged.";
        }
        uint current=Native.GetPriorityClass(h);
        if(current!=row.Class || current is not (32 or 16384)) throw new InvalidOperationException("Priority changed or unsupported.");
        uint target=current==32?16384u:32u;
        if(!Native.SetPriorityClass(h,target)) throw new Win32Exception();
        return $"{row.Name}  ·  PID {row.Id}  ·  priority set to {(ProcessPriorityClass)target}";
    }
}
