using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace WMMT;

// A session-only ETW collector publishes totals, never packet contents or endpoints.
// Standard users read this mapping. No commands, paths or filters are sent to the helper.
internal sealed class TrafficBridge
{
    const string Table=@"Local\WMMT.Net.Bytes.v1",StopName=@"Local\WMMT.Net.Stop.v1";
    const int Max=4096,Header=32,Stride=24,Size=Header+Max*Stride;
    static EventWaitHandle? stop;
    Dictionary<int,Traffic.Bytes>? prior;
    long last,epoch;
    public double Seconds {get;private set;}
    public bool Available {get;private set;}
    public string State {get;private set;}="App rates off";
    public static void Start()
    {
        stop??=new EventWaitHandle(false,EventResetMode.ManualReset,StopName);
        stop.Reset();
        using var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--traffic")
            {UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
    }
    public static void Stop()
    {
        if(EventWaitHandle.TryOpenExisting(StopName,out var e))using(e)e.Set();
    }
    public static int Run()
    {
        using var single=new Mutex(true,Table+".Owner",out var first);
        if(!first)return 0;
        using var end=new EventWaitHandle(false,EventResetMode.ManualReset,StopName);
        using var map=MemoryMappedFile.CreateNew(Table,Size);
        using var view=map.CreateViewAccessor();
        using var traffic=new Traffic();
        if(!traffic.Enabled)
        {
            view.Write(0,-1);
            end.WaitOne(10000);
            return 1;
        }
        var totals=new Dictionary<int,(Traffic.Bytes Bytes,long Seen)>();
        var start=Environment.TickCount64;
        int seq=0;
        while(!end.WaitOne(1000) && traffic.Enabled)
        {
            var now=Environment.TickCount64;
            bool Alive(string name){if(!Mutex.TryOpenExisting(name,out var m))return false;m.Dispose();return true;}
            if(!Alive(Recorder.Dashboard) && !Recorder.Active && now-start>15000)break;
            foreach(var (id,delta) in traffic.Take())
            {
                var total=totals.GetValueOrDefault(id).Bytes;
                total.Up+=delta.Up;total.Down+=delta.Down;totals[id]=(total,now);
            }
            foreach(var id in totals.Where(x=>now-x.Value.Seen>120000).Select(x=>x.Key).ToList()) totals.Remove(id);
            view.Write(0,++seq);
            Thread.MemoryBarrier();
            view.Write(8,start);view.Write(16,now);
            int n=0;
            foreach(var (pid,data) in totals)
            {
                if(n>=Max)break;
                int pos=Header+n++*Stride;
                view.Write(pos,pid);view.Write(pos+8,data.Bytes.Down);view.Write(pos+16,data.Bytes.Up);
            }
            view.Write(4,n);
            Thread.MemoryBarrier();
            view.Write(0,++seq);
        }
        return 0;
    }

    public Dictionary<int,Traffic.Bytes> Read()
    {
        Available=false;
        State="App rates off";
        var result=new Dictionary<int,Traffic.Bytes>();
        try
        {
            using var map=MemoryMappedFile.OpenExisting(Table,MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,Size,MemoryMappedFileAccess.Read);
            int seq=view.ReadInt32(0);
            if(seq<0){State="Windows denied app counters";return result;}
            State="Starting app rates…";
            if(seq==0 || (seq&1)!=0)return result;
            Thread.MemoryBarrier();
            long start=view.ReadInt64(8),now=view.ReadInt64(16);
            int n=view.ReadInt32(4);
            if(n is <0 or >Max || Math.Abs(Environment.TickCount64-now)>6000)return result;
            var current=new Dictionary<int,Traffic.Bytes>();
            for(int i=0;i<n;i++)
            {
                int pos=Header+i*Stride;
                current[view.ReadInt32(pos)]=new(){Down=view.ReadInt64(pos+8),Up=view.ReadInt64(pos+16)};
            }
            Thread.MemoryBarrier();
            if(view.ReadInt32(0)!=seq)return result;
            Seconds=(now-last)/1000d;
            if(prior!=null && epoch==start && Seconds is >0 and <30)
            {
                foreach(var (id,b) in current)
                {
                    var before=prior.GetValueOrDefault(id);
                    if(b.Down>=before.Down && b.Up>=before.Up)
                        result[id]=new(){Up=b.Up-before.Up,Down=b.Down-before.Down};
                }
                Available=true;State="TCP + UDP";
            }
            if(now!=last){prior=current;last=now;epoch=start;}
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){prior=null;}
        return result;
    }
}
