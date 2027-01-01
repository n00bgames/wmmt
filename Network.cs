using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace WMMT;
internal record Link(string Id,string Name,string Description,bool Up,bool Hardware,bool Wifi,double? RxSpeed,double? TxSpeed,
    double? Down,double? Upload,long Received,long Sent,long Errors,long Discards)
{
    public double? RxPct=>RxSpeed>0?100*Down/RxSpeed:null;
    public double? TxPct=>TxSpeed>0?100*Upload/TxSpeed:null;
}
internal record NetworkSample(List<Link> Links,string State)
{
    public Link? Ethernet=>Links.Where(l=>!l.Wifi && l.Hardware).OrderByDescending(l=>l.Up).ThenByDescending(l=>l.RxSpeed).FirstOrDefault();
    public Link? Wlan=>Links.Where(l=>l.Wifi && l.Hardware)
        .OrderByDescending(l=>l.Name.Equals("Wi-Fi",StringComparison.OrdinalIgnoreCase))
        .ThenByDescending(l=>l.Up).ThenBy(l=>l.Name.Length).FirstOrDefault();
    public double? Down=>Sum(x=>x.Down);
    public double? Upload=>Sum(x=>x.Upload);
    double? Sum(Func<Link,double?> fn)
    {
        var values=Links.Where(x=>x.Hardware && x.Up).Select(fn).ToArray();
        return values.Any(v=>v!=null)?values.Sum():null;
    }
}
internal sealed class NetworkMeter : IDisposable
{
    // MIB_IF_ROW2 layout from netioapi.h on Win64.
    [StructLayout(LayoutKind.Explicit,Size=1352)]
    struct InterfaceRow
    {
        [FieldOffset(8)]public uint Index;
        [FieldOffset(1152)]public byte Flags;
        [FieldOffset(1156)]public uint OperStatus;
        [FieldOffset(1192)]public ulong Tx;
        [FieldOffset(1200)]public ulong Rx;
        [FieldOffset(1208)]public long Received;
        [FieldOffset(1232)]public long InDropped;
        [FieldOffset(1240)]public long InErrors;
        [FieldOffset(1280)]public long Sent;
        [FieldOffset(1304)]public long OutDropped;
        [FieldOffset(1312)]public long OutErrors;
    }
    [DllImport("iphlpapi")]static extern uint GetIfEntry2(ref InterfaceRow row);
    record Adapter(string Id,string Name,string Description,bool Wifi,uint Index);
    readonly TrafficBridge traffic=new();
    List<Adapter> adapters=[];
    long refreshed;
    Dictionary<string,Link> previous=new();
    static double? Speed(ulong speed)=>speed is 0 or ulong.MaxValue?null:speed/1e6;
    internal static double? Rate(long value,long previous,double seconds)=>
        value>=previous && seconds is >0 and <30?(value-previous)*8d/seconds/1e6:null;

    public NetworkSample Read(long now,double seconds,out Dictionary<int,Traffic.Bytes> counts)
    {
        counts=traffic.Read();
        var links=new List<Link>();
        if(adapters.Count==0 || now-refreshed>=30000)
        {
            var found=new List<Adapter>();
            try
            {
                foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if(nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                    try
                    {
                        var ip=nic.GetIPProperties();
                        int index=nic.Supports(NetworkInterfaceComponent.IPv4)?ip.GetIPv4Properties().Index:ip.GetIPv6Properties().Index;
                        found.Add(new(nic.Id,nic.Name,nic.Description,nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211,(uint)index));
                    }
                    catch(Exception e) when(e is NetworkInformationException or NotSupportedException){}
                }
                adapters=found;refreshed=now;
            }
            catch(NetworkInformationException){}
        }
        foreach(var nic in adapters)
        {
            var row=new InterfaceRow{Index=nic.Index};
            if(GetIfEntry2(ref row)!=0){refreshed=0;continue;}
            bool up=row.OperStatus==1;
            bool hardware=(row.Flags&1)!=0;
            if(!hardware && !up)continue;
            double? down=null,upload=null;
            if(up && previous.TryGetValue(nic.Id,out var was) && was.Up)
            {
                down=Rate(row.Received,was.Received,seconds);
                upload=Rate(row.Sent,was.Sent,seconds);
            }
            links.Add(new(nic.Id,nic.Name,nic.Description,up,hardware,nic.Wifi,up?Speed(row.Rx):null,up?Speed(row.Tx):null,
                down,upload,row.Received,row.Sent,row.InErrors+row.OutErrors,row.InDropped+row.OutDropped));
        }
        previous=links.ToDictionary(x=>x.Id);
        return new(links,traffic.State);
    }
    public bool Available=>traffic.Available;
    public double Seconds=>traffic.Seconds;
    public void Dispose(){}
}
